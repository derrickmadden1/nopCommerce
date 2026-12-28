using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using Newtonsoft.Json.Linq;

namespace Nop.Plugin.Misc.UniversalCommerce.Infrastructure
{
    public interface IUcpPlatformVersionResolver
    {
        /// <summary>
        /// Resolves the UCP protocol version (YYYY-MM-DD) declared by the calling platform's
        /// UCP-Agent header (e.g. <c>profile="https://..."</c>), or returns null if absent/unresolvable.
        /// </summary>
        Task<string?> ResolvePlatformVersionAsync(string? ucpAgentHeader, CancellationToken cancellationToken = default);
    }

    public class UcpPlatformVersionResolver : IUcpPlatformVersionResolver
    {
        public const string HttpClientName = "UcpAgentProfile";

        private const int MaxProfileBytes = 256 * 1024; // 256 KB safety cap
        private static readonly TimeSpan SuccessCacheTtl = TimeSpan.FromHours(1);
        private static readonly TimeSpan FailureCacheTtl = TimeSpan.FromMinutes(5);
        private static readonly Regex ProfileParamRegex = new(
            @"(?:^|[;,]\s*)profile\s*=\s*""(?<url>[^""]+)""",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex VersionDateRegex = new(
            @"\b(?<version>\d{4}-\d{2}-\d{2})\b",
            RegexOptions.Compiled);

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IMemoryCache _memoryCache;

        public UcpPlatformVersionResolver(
            IHttpClientFactory httpClientFactory,
            IMemoryCache memoryCache)
        {
            _httpClientFactory = httpClientFactory;
            _memoryCache = memoryCache;
        }

        public async Task<string?> ResolvePlatformVersionAsync(string? ucpAgentHeader, CancellationToken cancellationToken = default)
        {
            var profileUrl = ExtractProfileUrl(ucpAgentHeader);
            if (string.IsNullOrWhiteSpace(profileUrl))
                return null;

            var cacheKey = $"ucp:agent-profile-version:{profileUrl}";
            if (_memoryCache.TryGetValue(cacheKey, out string? cachedVersion))
                return string.IsNullOrEmpty(cachedVersion) ? null : cachedVersion;

            string? resolvedVersion = null;

            if (Uri.TryCreate(profileUrl, UriKind.Absolute, out var profileUri) &&
                string.Equals(profileUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                if (await IsSafePublicHostAsync(profileUri.Host, cancellationToken))
                {
                    resolvedVersion = await FetchProfileVersionAsync(profileUri, cancellationToken);
                }

                // Fallback: if the profile URL itself embeds a YYYY-MM-DD version segment (e.g. test/mock URLs)
                if (string.IsNullOrEmpty(resolvedVersion))
                {
                    resolvedVersion = ExtractVersionFromUrl(profileUri);
                }
            }

            _memoryCache.Set(
                cacheKey,
                resolvedVersion ?? string.Empty,
                string.IsNullOrEmpty(resolvedVersion) ? FailureCacheTtl : SuccessCacheTtl);

            return resolvedVersion;
        }

        public static string? ExtractProfileUrl(string? ucpAgentHeader)
        {
            if (string.IsNullOrWhiteSpace(ucpAgentHeader))
                return null;

            var match = ProfileParamRegex.Match(ucpAgentHeader);
            if (!match.Success)
                return null;

            return match.Groups["url"].Value.Trim();
        }

        private static string? ExtractVersionFromUrl(Uri uri)
        {
            var match = VersionDateRegex.Match(uri.AbsolutePath);
            return match.Success ? match.Groups["version"].Value : null;
        }

        private async Task<string?> FetchProfileVersionAsync(Uri profileUri, CancellationToken cancellationToken)
        {
            try
            {
                var client = _httpClientFactory.CreateClient(HttpClientName);
                using var request = new HttpRequestMessage(HttpMethod.Get, profileUri);
                request.Headers.Accept.ParseAdd("application/json");

                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (!response.IsSuccessStatusCode)
                    return null;

                if (response.Content.Headers.ContentLength.HasValue &&
                    response.Content.Headers.ContentLength.Value > MaxProfileBytes)
                    return null;

                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var ms = new MemoryStream();
                var buffer = new byte[8192];
                int read;
                while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    if (ms.Length + read > MaxProfileBytes)
                        return null;
                    ms.Write(buffer, 0, read);
                }

                var json = System.Text.Encoding.UTF8.GetString(ms.ToArray());
                var doc = JObject.Parse(json);
                var version = doc["ucp"]?["version"]?.Value<string>()?.Trim();
                if (!string.IsNullOrEmpty(version) && Regex.IsMatch(version, @"^\d{4}-\d{2}-\d{2}$"))
                    return version;

                return null;
            }
            catch
            {
                return null;
            }
        }

        private static async Task<bool> IsSafePublicHostAsync(string host, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(host) ||
                string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (IPAddress.TryParse(host, out var literalIp))
                return !IsPrivateOrReservedIp(literalIp);

            try
            {
                var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
                return addresses.Length > 0 && addresses.All(ip => !IsPrivateOrReservedIp(ip));
            }
            catch
            {
                return false;
            }
        }

        private static bool IsPrivateOrReservedIp(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();

            if (IPAddress.IsLoopback(ip))
                return true;

            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var bytes = ip.GetAddressBytes();
                return bytes[0] == 0 ||                                              // 0.0.0.0/8
                       bytes[0] == 10 ||                                             // 10.0.0.0/8
                       (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127) ||     // 100.64.0.0/10 CGNAT
                       bytes[0] == 127 ||                                            // 127.0.0.0/8
                       (bytes[0] == 169 && bytes[1] == 254) ||                       // 169.254.0.0/16 link-local / IMDS
                       (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||      // 172.16.0.0/12
                       (bytes[0] == 192 && bytes[1] == 168) ||                       // 192.168.0.0/16
                       bytes[0] >= 224;                                              // multicast / reserved
            }

            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var bytes = ip.GetAddressBytes();
                return ip.IsIPv6LinkLocal ||
                       ip.IsIPv6SiteLocal ||
                       ip.IsIPv6Multicast ||
                       (bytes[0] & 0xFE) == 0xFC; // fc00::/7 Unique Local Address
            }

            return true;
        }
    }
}
