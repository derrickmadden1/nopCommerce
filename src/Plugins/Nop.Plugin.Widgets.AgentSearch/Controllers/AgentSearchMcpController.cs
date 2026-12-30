using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Nop.Plugin.Widgets.AgentSearch.Infrastructure;
using Nop.Plugin.Widgets.AgentSearch.Models;
using Nop.Plugin.Widgets.AgentSearch.Services;
using Nop.Services.Configuration;

namespace Nop.Plugin.Widgets.AgentSearch.Controllers
{
    /// <summary>
    /// Stateless Streamable HTTP Model Context Protocol (MCP) endpoint wrapping the Agent Search API.
    /// Exposes JSON-RPC 2.0 over POST /mcp using the same AgentSearchSettings and API-key authentication
    /// as POST /api/agent/search.
    /// </summary>
    [ApiController]
    [Route("mcp")]
    [IgnoreAntiforgeryToken]
    public class AgentSearchMcpController : ControllerBase
    {
        private static readonly JsonSerializerOptions WireSerializerOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private readonly IMcpSearchHandler _mcpSearchHandler;
        private readonly ISettingService _settingService;

        public AgentSearchMcpController(
            IMcpSearchHandler mcpSearchHandler,
            ISettingService settingService)
        {
            _mcpSearchHandler = mcpSearchHandler;
            _settingService = settingService;
        }

        [HttpPost]
        [AgentApiKeyAuth("Search.Read")]
        public async Task<IActionResult> PostMessage()
        {
            ApplyCorsHeaders();

            var settings = await _settingService.LoadSettingAsync<AgentSearchSettings>();
            if (!settings.Enabled)
                return NotFound();

            var (protocolVersion, versionError) = ValidateProtocolVersionHeader();
            if (versionError != null)
            {
                Response.Headers[McpProtocolConstants.ProtocolVersionHeader] = McpProtocolConstants.DefaultProtocolVersion;
                return BuildJsonResult(StatusCodes.Status400BadRequest, versionError);
            }

            string rawBody;
            using (var reader = new StreamReader(Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true))
            {
                rawBody = await reader.ReadToEndAsync();
            }

            if (string.IsNullOrWhiteSpace(rawBody))
            {
                Response.Headers[McpProtocolConstants.ProtocolVersionHeader] = protocolVersion;
                var emptyError = new JsonRpcErrorResponse
                {
                    Id = null,
                    Error = new JsonRpcError
                    {
                        Code = McpProtocolConstants.ParseError,
                        Message = "Parse error: request body is empty."
                    }
                };
                return BuildJsonResult(StatusCodes.Status400BadRequest, emptyError);
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(rawBody);
            }
            catch (JsonException)
            {
                Response.Headers[McpProtocolConstants.ProtocolVersionHeader] = protocolVersion;
                var parseError = new JsonRpcErrorResponse
                {
                    Id = null,
                    Error = new JsonRpcError
                    {
                        Code = McpProtocolConstants.ParseError,
                        Message = "Parse error: malformed JSON payload."
                    }
                };
                return BuildJsonResult(StatusCodes.Status400BadRequest, parseError);
            }

            using (document)
            {
                var dispatch = await _mcpSearchHandler.HandlePayloadAsync(document.RootElement, settings);
                Response.Headers[McpProtocolConstants.ProtocolVersionHeader] = dispatch.NegotiatedProtocolVersion ?? protocolVersion;

                if (dispatch.ResponsePayload == null)
                    return StatusCode(StatusCodes.Status202Accepted);

                var statusCode = dispatch.IsBadRequest ? StatusCodes.Status400BadRequest : StatusCodes.Status200OK;
                return BuildJsonResult(statusCode, dispatch.ResponsePayload);
            }
        }

        /// <summary>
        /// Stateless Streamable HTTP servers that do not push server-initiated SSE events
        /// MUST return HTTP 405 Method Not Allowed on GET /mcp per the MCP specification.
        /// </summary>
        [HttpGet]
        [AgentApiKeyAuth("Search.Read")]
        public async Task<IActionResult> GetStream()
        {
            ApplyCorsHeaders();

            var settings = await _settingService.LoadSettingAsync<AgentSearchSettings>();
            if (!settings.Enabled)
                return NotFound();

            Response.Headers["Allow"] = "POST, OPTIONS";
            Response.Headers[McpProtocolConstants.ProtocolVersionHeader] = McpProtocolConstants.DefaultProtocolVersion;
            return StatusCode(StatusCodes.Status405MethodNotAllowed);
        }

        /// <summary>
        /// Stateless Streamable HTTP servers without session state return HTTP 405 Method Not Allowed on DELETE /mcp.
        /// </summary>
        [HttpDelete]
        [AgentApiKeyAuth("Search.Read")]
        public async Task<IActionResult> DeleteSession()
        {
            ApplyCorsHeaders();

            var settings = await _settingService.LoadSettingAsync<AgentSearchSettings>();
            if (!settings.Enabled)
                return NotFound();

            Response.Headers["Allow"] = "POST, OPTIONS";
            Response.Headers[McpProtocolConstants.ProtocolVersionHeader] = McpProtocolConstants.DefaultProtocolVersion;
            return StatusCode(StatusCodes.Status405MethodNotAllowed);
        }

        [HttpOptions]
        public async Task<IActionResult> Options()
        {
            var settings = await _settingService.LoadSettingAsync<AgentSearchSettings>();
            if (!settings.Enabled)
                return NotFound();

            ApplyCorsHeaders();
            return NoContent();
        }

        private (string EffectiveVersion, JsonRpcErrorResponse? Error) ValidateProtocolVersionHeader()
        {
            if (!Request.Headers.TryGetValue(McpProtocolConstants.ProtocolVersionHeader, out var headerValues) ||
                string.IsNullOrWhiteSpace(headerValues.ToString()))
            {
                return (McpProtocolConstants.DefaultProtocolVersion, null);
            }

            var requested = headerValues.ToString().Trim();
            if (McpProtocolConstants.SupportedProtocolVersions.Contains(requested, StringComparer.Ordinal))
            {
                return (requested, null);
            }

            var error = new JsonRpcErrorResponse
            {
                Id = null,
                Error = new JsonRpcError
                {
                    Code = McpProtocolConstants.InvalidRequest,
                    Message = $"Unsupported {McpProtocolConstants.ProtocolVersionHeader} header value '{requested}'.",
                    Data = new
                    {
                        supportedVersions = McpProtocolConstants.SupportedProtocolVersions
                    }
                }
            };

            return (McpProtocolConstants.DefaultProtocolVersion, error);
        }

        private void ApplyCorsHeaders()
        {
            Response.Headers["Access-Control-Allow-Origin"] = "*";
            Response.Headers["Access-Control-Allow-Methods"] = "POST, GET, DELETE, OPTIONS";
            Response.Headers["Access-Control-Allow-Headers"] = "Content-Type, Accept, Authorization, X-Api-Key, MCP-Protocol-Version, Mcp-Session-Id";
            Response.Headers["Access-Control-Expose-Headers"] = "MCP-Protocol-Version, Mcp-Session-Id";
            Response.Headers["Cache-Control"] = "no-store";
        }

        private static ContentResult BuildJsonResult(int statusCode, object payload)
        {
            var json = JsonSerializer.Serialize(payload, WireSerializerOptions);
            return new ContentResult
            {
                StatusCode = statusCode,
                ContentType = "application/json; charset=utf-8",
                Content = json
            };
        }
    }
}
