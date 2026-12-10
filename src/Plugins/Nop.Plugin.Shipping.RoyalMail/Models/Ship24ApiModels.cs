using System.Text.Json.Serialization;

namespace Nop.Plugin.Shipping.RoyalMail.Models;

/// <summary>
/// Request payload for POST /public/v1/trackers
/// </summary>
public class Ship24CreateTrackerRequest
{
    [JsonPropertyName("trackingNumber")]
    public string TrackingNumber { get; set; } = string.Empty;

    [JsonPropertyName("courierCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[] CourierCode { get; set; }

    [JsonPropertyName("originCountryCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string OriginCountryCode { get; set; }

    [JsonPropertyName("destinationCountryCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string DestinationCountryCode { get; set; }

    [JsonPropertyName("destinationPostCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string DestinationPostCode { get; set; }

    [JsonPropertyName("clientTrackerId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string ClientTrackerId { get; set; }

    [JsonPropertyName("shipmentReference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string ShipmentReference { get; set; }
}

/// <summary>
/// Response envelope for POST /public/v1/trackers
/// </summary>
public class Ship24CreateTrackerResponse
{
    [JsonPropertyName("data")]
    public Ship24CreateTrackerData Data { get; set; }

    /// <summary>
    /// Defensive fallback in case tracker is returned at top level
    /// </summary>
    [JsonPropertyName("tracker")]
    public Ship24TrackerInfo Tracker { get; set; }

    [JsonPropertyName("errors")]
    public List<Ship24ErrorItem> Errors { get; set; }
}

public class Ship24CreateTrackerData
{
    [JsonPropertyName("tracker")]
    public Ship24TrackerInfo Tracker { get; set; }
}

/// <summary>
/// Response envelope for GET /public/v1/trackers/{trackerId}/results and /trackers/search/{trackingNumber}/results
/// </summary>
public class Ship24TrackingResultsResponse
{
    [JsonPropertyName("data")]
    public Ship24TrackingResultsData Data { get; set; }

    [JsonPropertyName("errors")]
    public List<Ship24ErrorItem> Errors { get; set; }
}

public class Ship24TrackingResultsData
{
    [JsonPropertyName("trackings")]
    public List<Ship24TrackingItem> Trackings { get; set; }
}

/// <summary>
/// Incoming Ship24 webhook payload
/// </summary>
public class Ship24WebhookPayload
{
    [JsonPropertyName("trackings")]
    public List<Ship24TrackingItem> Trackings { get; set; }
}

public class Ship24TrackingItem
{
    [JsonPropertyName("metadata")]
    public Ship24MetadataInfo Metadata { get; set; }

    [JsonPropertyName("tracker")]
    public Ship24TrackerInfo Tracker { get; set; }

    [JsonPropertyName("shipment")]
    public Ship24ShipmentInfo Shipment { get; set; }

    [JsonPropertyName("events")]
    public List<Ship24EventInfo> Events { get; set; }

    [JsonPropertyName("statistics")]
    public Ship24StatisticsInfo Statistics { get; set; }
}

public class Ship24MetadataInfo
{
    [JsonPropertyName("generatedAt")]
    public string GeneratedAt { get; set; }

    [JsonPropertyName("messageId")]
    public string MessageId { get; set; }

    [JsonPropertyName("topic")]
    public string Topic { get; set; }
}

public class Ship24TrackerInfo
{
    [JsonPropertyName("trackerId")]
    public string TrackerId { get; set; }

    [JsonPropertyName("trackingNumber")]
    public string TrackingNumber { get; set; }

    [JsonPropertyName("clientTrackerId")]
    public string ClientTrackerId { get; set; }

    [JsonPropertyName("shipmentReference")]
    public string ShipmentReference { get; set; }

    [JsonPropertyName("isSubscribed")]
    public bool? IsSubscribed { get; set; }
}

public class Ship24ShipmentInfo
{
    [JsonPropertyName("shipmentId")]
    public string ShipmentId { get; set; }

    [JsonPropertyName("statusMilestone")]
    public string StatusMilestone { get; set; }

    [JsonPropertyName("originCountryCode")]
    public string OriginCountryCode { get; set; }

    [JsonPropertyName("destinationCountryCode")]
    public string DestinationCountryCode { get; set; }

    [JsonPropertyName("delivery")]
    public Ship24DeliveryInfo Delivery { get; set; }
}

public class Ship24DeliveryInfo
{
    [JsonPropertyName("estimatedDeliveryDate")]
    public string EstimatedDeliveryDate { get; set; }

    [JsonPropertyName("deliveredDate")]
    public string DeliveredDate { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; }

    [JsonPropertyName("statusCategory")]
    public string StatusCategory { get; set; }
}

public class Ship24EventInfo
{
    [JsonPropertyName("eventId")]
    public string EventId { get; set; }

    [JsonPropertyName("trackerEventId")]
    public string TrackerEventId { get; set; }

    [JsonPropertyName("trackingNumber")]
    public string TrackingNumber { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; }

    [JsonPropertyName("occurrenceDatetime")]
    public string OccurrenceDatetime { get; set; }

    [JsonPropertyName("datetime")]
    public string Datetime { get; set; }

    [JsonPropertyName("location")]
    public string Location { get; set; }

    [JsonPropertyName("courierCode")]
    public string CourierCode { get; set; }

    [JsonPropertyName("statusCode")]
    public string StatusCode { get; set; }

    [JsonPropertyName("statusCategory")]
    public string StatusCategory { get; set; }

    [JsonPropertyName("statusMilestone")]
    public string StatusMilestone { get; set; }
}

public class Ship24StatisticsInfo
{
    [JsonPropertyName("timestamps")]
    public Ship24TimestampsInfo Timestamps { get; set; }
}

public class Ship24TimestampsInfo
{
    [JsonPropertyName("infoReceivedDatetime")]
    public string InfoReceivedDatetime { get; set; }

    [JsonPropertyName("inTransitDatetime")]
    public string InTransitDatetime { get; set; }

    [JsonPropertyName("outForDeliveryDatetime")]
    public string OutForDeliveryDatetime { get; set; }

    [JsonPropertyName("deliveredDatetime")]
    public string DeliveredDatetime { get; set; }

    [JsonPropertyName("deliveryDateTime")]
    public string DeliveryDateTime { get; set; }
}

public class Ship24ErrorItem
{
    [JsonPropertyName("code")]
    public string Code { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; }
}

/// <summary>
/// Structured outcome of a Ship24 HTTP API request
/// </summary>
public class Ship24ApiResult<T>
{
    public bool Success { get; set; }
    public T Data { get; set; }
    public int StatusCode { get; set; }
    public bool IsQuotaExceeded { get; set; }
    public bool IsRateLimited { get; set; }
    public bool IsAlreadyExists { get; set; }
    public int? RetryAfterSeconds { get; set; }
    public string ErrorCode { get; set; }
    public string ErrorMessage { get; set; }
}

/// <summary>
/// Summary of Ship24 monthly free-tier quota usage
/// </summary>
public record Ship24QuotaUsage(
    string YearMonth,
    int TrackedThisMonth,
    int FallbackThisMonth,
    int MonthlyLimit)
{
    public bool IsUnlimited => MonthlyLimit <= 0;
    public bool IsQuotaExhausted => !IsUnlimited && TrackedThisMonth >= MonthlyLimit;
    public int Remaining => IsUnlimited ? int.MaxValue : Math.Max(0, MonthlyLimit - TrackedThisMonth);
}

/// <summary>
/// Outcome of webhook validation and processing
/// </summary>
public enum Ship24WebhookOutcome
{
    Ok,
    Unauthorized,
    BadRequest
}

/// <summary>
/// Summary returned by scheduled or manual Ship24 sync runs
/// </summary>
public record Ship24SyncSummary(
    int RetriedRegistrations,
    int PolledTrackers,
    int MarkedDelivered,
    bool StoppedEarlyDueToLimit);

/// <summary>
/// Outcome of attempting to register a shipment with Ship24
/// </summary>
public record Ship24RegistrationResult(
    bool Registered,
    string Status,
    string Message);
