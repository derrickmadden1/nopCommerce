using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Nop.Plugin.Shipping.RoyalMail.Models;

namespace Nop.Plugin.Shipping.RoyalMail.Services;

/// <summary>
/// HTTP client implementation for Ship24 Tracking API v1
/// </summary>
public class Ship24ApiClient : IShip24ApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> QuotaErrorCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "quota_limit_reached",
        "no_active_subscription",
        "plan_limit_reached",
        "insufficient_credits"
    };

    private static readonly HashSet<string> AlreadyExistsErrorCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "tracker_already_exists",
        "client_tracker_id_already_exists",
        "duplicate_tracker"
    };

    private readonly IHttpClientFactory _httpClientFactory;

    public Ship24ApiClient(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    public async Task<Ship24ApiResult<Ship24TrackerInfo>> CreateTrackerAsync(
        Ship24CreateTrackerRequest request,
        string apiKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new Ship24ApiResult<Ship24TrackerInfo>
            {
                Success = false,
                StatusCode = 0,
                ErrorMessage = "Ship24 API key is not configured."
            };
        }

        try
        {
            var client = CreateClient(apiKey);
            var json = JsonSerializer.Serialize(request, JsonOptions);
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "trackers")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };

            using var response = await client.SendAsync(httpRequest, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                var parsed = TryDeserialize<Ship24CreateTrackerResponse>(body);
                var tracker = parsed?.Data?.Tracker ?? parsed?.Tracker;

                if (tracker != null && !string.IsNullOrWhiteSpace(tracker.TrackerId))
                {
                    return new Ship24ApiResult<Ship24TrackerInfo>
                    {
                        Success = true,
                        StatusCode = (int)response.StatusCode,
                        Data = tracker
                    };
                }

                return new Ship24ApiResult<Ship24TrackerInfo>
                {
                    Success = false,
                    StatusCode = (int)response.StatusCode,
                    ErrorMessage = "Ship24 returned a success status without a trackerId."
                };
            }

            return BuildErrorResult<Ship24TrackerInfo>(response, body);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new Ship24ApiResult<Ship24TrackerInfo>
            {
                Success = false,
                StatusCode = 0,
                ErrorMessage = $"Ship24 request failed: {ex.Message}"
            };
        }
    }

    public async Task<Ship24ApiResult<Ship24TrackingItem>> GetTrackerResultsAsync(
        string trackerId,
        string apiKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(trackerId))
        {
            return new Ship24ApiResult<Ship24TrackingItem>
            {
                Success = false,
                ErrorMessage = "Tracker ID is required."
            };
        }

        return await FetchTrackingResultsAsync(
            $"trackers/{Uri.EscapeDataString(trackerId.Trim())}/results",
            apiKey,
            cancellationToken);
    }

    public async Task<Ship24ApiResult<Ship24TrackingItem>> GetTrackingResultsByTrackingNumberAsync(
        string trackingNumber,
        string apiKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(trackingNumber))
        {
            return new Ship24ApiResult<Ship24TrackingItem>
            {
                Success = false,
                ErrorMessage = "Tracking number is required."
            };
        }

        return await FetchTrackingResultsAsync(
            $"trackers/search/{Uri.EscapeDataString(trackingNumber.Trim())}/results",
            apiKey,
            cancellationToken);
    }

    private async Task<Ship24ApiResult<Ship24TrackingItem>> FetchTrackingResultsAsync(
        string relativeUri,
        string apiKey,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new Ship24ApiResult<Ship24TrackingItem>
            {
                Success = false,
                StatusCode = 0,
                ErrorMessage = "Ship24 API key is not configured."
            };
        }

        try
        {
            var client = CreateClient(apiKey);
            using var response = await client.GetAsync(relativeUri, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                var parsed = TryDeserialize<Ship24TrackingResultsResponse>(body);
                var tracking = parsed?.Data?.Trackings?.FirstOrDefault();

                return new Ship24ApiResult<Ship24TrackingItem>
                {
                    Success = true,
                    StatusCode = (int)response.StatusCode,
                    Data = tracking
                };
            }

            return BuildErrorResult<Ship24TrackingItem>(response, body);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new Ship24ApiResult<Ship24TrackingItem>
            {
                Success = false,
                StatusCode = 0,
                ErrorMessage = $"Ship24 request failed: {ex.Message}"
            };
        }
    }

    private HttpClient CreateClient(string apiKey)
    {
        var client = _httpClientFactory.CreateClient(RoyalMailDefaults.Ship24HttpClientName);
        if (client.BaseAddress == null)
            client.BaseAddress = new Uri(RoyalMailDefaults.Ship24ApiBaseUrl);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        client.DefaultRequestHeaders.Accept.Clear();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    private static Ship24ApiResult<T> BuildErrorResult<T>(HttpResponseMessage response, string body)
    {
        var statusCode = (int)response.StatusCode;
        var parsedErrors = TryDeserialize<Ship24CreateTrackerResponse>(body)?.Errors;
        var firstError = parsedErrors?.FirstOrDefault();

        var errorCode = firstError?.Code;
        var errorMessage = !string.IsNullOrWhiteSpace(firstError?.Message)
            ? firstError.Message
            : $"HTTP {statusCode} ({response.ReasonPhrase})";

        var isQuotaExceeded =
            response.StatusCode == HttpStatusCode.PaymentRequired ||
            (!string.IsNullOrWhiteSpace(errorCode) && QuotaErrorCodes.Contains(errorCode)) ||
            (!string.IsNullOrWhiteSpace(errorMessage) &&
             errorMessage.Contains("quota", StringComparison.OrdinalIgnoreCase));

        var isRateLimited = response.StatusCode == HttpStatusCode.TooManyRequests;

        var isAlreadyExists =
            (!string.IsNullOrWhiteSpace(errorCode) && AlreadyExistsErrorCodes.Contains(errorCode)) ||
            (statusCode is 400 or 409 &&
             !string.IsNullOrWhiteSpace(errorMessage) &&
             errorMessage.Contains("already exists", StringComparison.OrdinalIgnoreCase));

        int? retryAfterSeconds = null;
        if (response.Headers.RetryAfter?.Delta is { } delta)
            retryAfterSeconds = (int)Math.Ceiling(delta.TotalSeconds);

        return new Ship24ApiResult<T>
        {
            Success = false,
            StatusCode = statusCode,
            IsQuotaExceeded = isQuotaExceeded,
            IsRateLimited = isRateLimited,
            IsAlreadyExists = isAlreadyExists,
            RetryAfterSeconds = retryAfterSeconds,
            ErrorCode = errorCode,
            ErrorMessage = errorMessage
        };
    }

    private static T TryDeserialize<T>(string json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }
}
