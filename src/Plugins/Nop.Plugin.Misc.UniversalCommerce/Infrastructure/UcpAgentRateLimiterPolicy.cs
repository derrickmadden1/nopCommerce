using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.RateLimiting;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Nop.Plugin.Misc.UniversalCommerce.Domain;
using Nop.Plugin.Misc.UniversalCommerce.Models;

namespace Nop.Plugin.Misc.UniversalCommerce.Infrastructure
{
    public class UcpAgentRateLimiterPolicy : IRateLimiterPolicy<string>
    {
        public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => async (context, token) =>
        {
            var ucpSettings = context.HttpContext.RequestServices.GetService<UcpSettings>();
            var version = ucpSettings?.GetEffectiveProtocolVersion() ?? UcpSettings.DefaultProtocolVersion;
            var retryAfterSeconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                : (ucpSettings?.WindowInSeconds > 0 ? ucpSettings.WindowInSeconds : 60);

            context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.HttpContext.Response.ContentType = "application/json";
            context.HttpContext.Response.Headers["Retry-After"] = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

            var error = new UcpErrorResponse
            {
                Ucp = new UcpEnvelope
                {
                    Version = version,
                    Status = "error"
                },
                Messages = new List<UcpMessage>
                {
                    new()
                    {
                        Type = "error",
                        Code = "rate_limit_exceeded",
                        Content = "Too many requests. Please retry after the Retry-After interval.",
                        Severity = "recoverable"
                    }
                }
            };

            await context.HttpContext.Response.WriteAsync(
                JsonSerializer.Serialize(error),
                cancellationToken: token);
        };

        public RateLimitPartition<string> GetPartition(HttpContext httpContext)
        {
            var ucpSettings = httpContext.RequestServices.GetRequiredService<UcpSettings>();
            var clientIp = ResolveClientIp(httpContext);
            var isReadOnly = HttpMethods.IsGet(httpContext.Request.Method) || HttpMethods.IsHead(httpContext.Request.Method);
            var bucketKind = isReadOnly ? "read" : "write";
            var partitionKey = $"{bucketKind}:{clientIp}";

            var basePermitLimit = ucpSettings.PermitLimit > 0 ? ucpSettings.PermitLimit : 100;
            var permitLimit = isReadOnly ? Math.Max(basePermitLimit * 3, 300) : basePermitLimit;

            return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromSeconds(ucpSettings.WindowInSeconds > 0 ? ucpSettings.WindowInSeconds : 60),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = ucpSettings.QueueLimit >= 0 ? ucpSettings.QueueLimit : 0
            });
        }

        public static string ResolveClientIp(HttpContext httpContext)
        {
            if (httpContext.Request.Headers.TryGetValue("CF-Connecting-IP", out var cfIpRaw))
            {
                var cfIp = cfIpRaw.ToString().Trim();
                if (IPAddress.TryParse(cfIp, out var parsedCfIp))
                    return parsedCfIp.ToString();
            }

            return httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        }
    }
}
