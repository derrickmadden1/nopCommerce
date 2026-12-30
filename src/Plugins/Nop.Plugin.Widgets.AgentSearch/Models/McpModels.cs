using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nop.Plugin.Widgets.AgentSearch.Models
{
    public static class McpProtocolConstants
    {
        public const string JsonRpcVersion = "2.0";
        public const string DefaultProtocolVersion = "2025-06-18";
        public const string ProtocolVersionHeader = "MCP-Protocol-Version";
        public const string SearchProductsToolName = "search_products";
        public const string ServerVersion = "1.0.0";

        public static readonly IReadOnlyList<string> SupportedProtocolVersions = new[]
        {
            "2025-11-25",
            "2025-06-18",
            "2025-03-26",
            "2024-11-05"
        };

        // Standard JSON-RPC 2.0 error codes
        public const int ParseError = -32700;
        public const int InvalidRequest = -32600;
        public const int MethodNotFound = -32601;
        public const int InvalidParams = -32602;
        public const int InternalError = -32603;
    }

    public class JsonRpcSuccessResponse
    {
        [JsonPropertyName("jsonrpc")]
        public string JsonRpc { get; set; } = McpProtocolConstants.JsonRpcVersion;

        [JsonPropertyName("id")]
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public JsonElement? Id { get; set; }

        [JsonPropertyName("result")]
        public object Result { get; set; } = new { };
    }

    public class JsonRpcErrorResponse
    {
        [JsonPropertyName("jsonrpc")]
        public string JsonRpc { get; set; } = McpProtocolConstants.JsonRpcVersion;

        [JsonPropertyName("id")]
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public JsonElement? Id { get; set; }

        [JsonPropertyName("error")]
        public JsonRpcError Error { get; set; } = new();
    }

    public class JsonRpcError
    {
        [JsonPropertyName("code")]
        public int Code { get; set; }

        [JsonPropertyName("message")]
        public string Message { get; set; } = string.Empty;

        [JsonPropertyName("data")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public object? Data { get; set; }
    }

    public class McpInitializeResult
    {
        [JsonPropertyName("protocolVersion")]
        public string ProtocolVersion { get; set; } = McpProtocolConstants.DefaultProtocolVersion;

        [JsonPropertyName("capabilities")]
        public McpServerCapabilities Capabilities { get; set; } = new();

        [JsonPropertyName("serverInfo")]
        public McpImplementationInfo ServerInfo { get; set; } = new();

        [JsonPropertyName("instructions")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Instructions { get; set; }
    }

    public class McpServerCapabilities
    {
        [JsonPropertyName("tools")]
        public McpToolsCapability Tools { get; set; } = new();
    }

    public class McpToolsCapability
    {
        [JsonPropertyName("listChanged")]
        public bool ListChanged { get; set; }
    }

    public class McpImplementationInfo
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("title")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Title { get; set; }

        [JsonPropertyName("version")]
        public string Version { get; set; } = McpProtocolConstants.ServerVersion;
    }

    public class McpListToolsResult
    {
        [JsonPropertyName("tools")]
        public List<McpToolDefinition> Tools { get; set; } = new();
    }

    public class McpToolDefinition
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("title")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Title { get; set; }

        [JsonPropertyName("description")]
        public string Description { get; set; } = string.Empty;

        [JsonPropertyName("inputSchema")]
        public Dictionary<string, object> InputSchema { get; set; } = new();

        [JsonPropertyName("outputSchema")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, object>? OutputSchema { get; set; }

        [JsonPropertyName("annotations")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public McpToolAnnotations? Annotations { get; set; }
    }

    public class McpToolAnnotations
    {
        [JsonPropertyName("title")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Title { get; set; }

        [JsonPropertyName("readOnlyHint")]
        public bool ReadOnlyHint { get; set; }

        [JsonPropertyName("destructiveHint")]
        public bool DestructiveHint { get; set; }

        [JsonPropertyName("idempotentHint")]
        public bool IdempotentHint { get; set; }

        [JsonPropertyName("openWorldHint")]
        public bool OpenWorldHint { get; set; }
    }

    public class McpCallToolResult
    {
        [JsonPropertyName("content")]
        public List<McpTextContent> Content { get; set; } = new();

        [JsonPropertyName("structuredContent")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public object? StructuredContent { get; set; }

        [JsonPropertyName("isError")]
        public bool IsError { get; set; }
    }

    public class McpTextContent
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = "text";

        [JsonPropertyName("text")]
        public string Text { get; set; } = string.Empty;
    }

    public class McpDispatchResult
    {
        /// <summary>
        /// JSON-RPC response payload (single object or batch array), or null when the incoming
        /// payload contained only notifications/responses (HTTP 202 Accepted).
        /// </summary>
        public object? ResponsePayload { get; set; }

        /// <summary>
        /// Negotiated MCP protocol version when handling an initialize request, if applicable.
        /// </summary>
        public string? NegotiatedProtocolVersion { get; set; }

        /// <summary>
        /// True if the request was invalid at the HTTP/JSON-RPC envelope level and should return HTTP 400.
        /// </summary>
        public bool IsBadRequest { get; set; }
    }
}
