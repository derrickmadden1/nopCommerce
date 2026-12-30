using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nop.Core;
using Nop.Plugin.Widgets.AgentSearch.Models;

namespace Nop.Plugin.Widgets.AgentSearch.Services
{
    public class McpSearchHandler : IMcpSearchHandler
    {
        private static readonly JsonSerializerOptions StructuredPayloadSerializerOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private readonly IAgentSearchService _agentSearchService;
        private readonly IStoreContext _storeContext;
        private readonly ILogger<McpSearchHandler> _logger;

        public McpSearchHandler(
            IAgentSearchService agentSearchService,
            IStoreContext storeContext,
            ILogger<McpSearchHandler> logger)
        {
            _agentSearchService = agentSearchService;
            _storeContext = storeContext;
            _logger = logger;
        }

        public async Task<McpDispatchResult> HandlePayloadAsync(JsonElement payload, AgentSearchSettings settings)
        {
            if (payload.ValueKind == JsonValueKind.Array)
            {
                if (payload.GetArrayLength() == 0)
                {
                    return new McpDispatchResult
                    {
                        IsBadRequest = true,
                        ResponsePayload = BuildError(null, McpProtocolConstants.InvalidRequest, "Invalid Request: batch array must not be empty.")
                    };
                }

                var responses = new List<object>();
                string? negotiatedVersion = null;

                foreach (var item in payload.EnumerateArray())
                {
                    var (response, version) = await HandleSingleMessageAsync(item, settings);
                    if (version != null)
                        negotiatedVersion = version;

                    if (response != null)
                        responses.Add(response);
                }

                return new McpDispatchResult
                {
                    ResponsePayload = responses.Count > 0 ? responses : null,
                    NegotiatedProtocolVersion = negotiatedVersion
                };
            }

            if (payload.ValueKind == JsonValueKind.Object)
            {
                var (response, version) = await HandleSingleMessageAsync(payload, settings);
                var isEnvelopeError = response is JsonRpcErrorResponse err && err.Error.Code == McpProtocolConstants.InvalidRequest;

                return new McpDispatchResult
                {
                    ResponsePayload = response,
                    NegotiatedProtocolVersion = version,
                    IsBadRequest = isEnvelopeError
                };
            }

            return new McpDispatchResult
            {
                IsBadRequest = true,
                ResponsePayload = BuildError(null, McpProtocolConstants.InvalidRequest, "Invalid Request: JSON-RPC payload must be an object or non-empty array.")
            };
        }

        private async Task<(object? Response, string? NegotiatedVersion)> HandleSingleMessageAsync(
            JsonElement message,
            AgentSearchSettings settings)
        {
            if (message.ValueKind != JsonValueKind.Object)
            {
                return (BuildError(null, McpProtocolConstants.InvalidRequest, "Invalid Request: message must be a JSON object."), null);
            }

            var hasId = message.TryGetProperty("id", out var idElement);
            JsonElement? responseId = hasId ? idElement.Clone() : null;

            if (hasId && idElement.ValueKind != JsonValueKind.String && idElement.ValueKind != JsonValueKind.Number && idElement.ValueKind != JsonValueKind.Null)
            {
                return (BuildError(null, McpProtocolConstants.InvalidRequest, "Invalid Request: 'id' must be a string, number, or null."), null);
            }

            if (!message.TryGetProperty("jsonrpc", out var jsonRpcElement) ||
                jsonRpcElement.ValueKind != JsonValueKind.String ||
                !string.Equals(jsonRpcElement.GetString(), McpProtocolConstants.JsonRpcVersion, StringComparison.Ordinal))
            {
                return (BuildError(responseId, McpProtocolConstants.InvalidRequest, "Invalid Request: 'jsonrpc' must be '2.0'."), null);
            }

            // A JSON-RPC response sent by a client (has result/error and no method) is accepted silently.
            if (!message.TryGetProperty("method", out var methodElement))
            {
                if (message.TryGetProperty("result", out _) || message.TryGetProperty("error", out _))
                {
                    return (null, null);
                }

                return (BuildError(responseId, McpProtocolConstants.InvalidRequest, "Invalid Request: 'method' is required."), null);
            }

            if (methodElement.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(methodElement.GetString()))
            {
                return (BuildError(responseId, McpProtocolConstants.InvalidRequest, "Invalid Request: 'method' must be a non-empty string."), null);
            }

            var method = methodElement.GetString()!;

            JsonElement? paramsElement = null;
            if (message.TryGetProperty("params", out var rawParams) && rawParams.ValueKind != JsonValueKind.Null && rawParams.ValueKind != JsonValueKind.Undefined)
            {
                if (rawParams.ValueKind != JsonValueKind.Object)
                {
                    if (!hasId)
                        return (null, null);

                    return (BuildError(responseId, McpProtocolConstants.InvalidParams, "Invalid params: 'params' must be a JSON object."), null);
                }

                paramsElement = rawParams;
            }

            // Notifications (no 'id' member) must not produce a JSON-RPC response.
            if (!hasId)
            {
                return (null, null);
            }

            switch (method)
            {
                case "initialize":
                {
                    var initResult = await HandleInitializeAsync(paramsElement);
                    return (BuildSuccess(responseId, initResult), initResult.ProtocolVersion);
                }

                case "ping":
                    return (BuildSuccess(responseId, new { }), null);

                case "tools/list":
                    return (BuildSuccess(responseId, BuildListToolsResult(settings)), null);

                case "tools/call":
                {
                    var callResponse = await HandleCallToolAsync(responseId, paramsElement, settings);
                    return (callResponse, null);
                }

                default:
                    return (BuildError(responseId, McpProtocolConstants.MethodNotFound, $"Method not found: '{method}'."), null);
            }
        }

        private async Task<McpInitializeResult> HandleInitializeAsync(JsonElement? paramsElement)
        {
            var negotiatedVersion = McpProtocolConstants.DefaultProtocolVersion;

            if (paramsElement.HasValue &&
                paramsElement.Value.TryGetProperty("protocolVersion", out var requestedVersionEl) &&
                requestedVersionEl.ValueKind == JsonValueKind.String)
            {
                var requestedVersion = requestedVersionEl.GetString();
                if (!string.IsNullOrWhiteSpace(requestedVersion) &&
                    McpProtocolConstants.SupportedProtocolVersions.Contains(requestedVersion, StringComparer.Ordinal))
                {
                    negotiatedVersion = requestedVersion;
                }
            }

            var store = await _storeContext.GetCurrentStoreAsync();
            var storeName = !string.IsNullOrWhiteSpace(store?.Name) ? store.Name : "Rose Cottage Croft";

            return new McpInitializeResult
            {
                ProtocolVersion = negotiatedVersion,
                Capabilities = new McpServerCapabilities
                {
                    Tools = new McpToolsCapability
                    {
                        ListChanged = false
                    }
                },
                ServerInfo = new McpImplementationInfo
                {
                    Name = $"{storeName} Product Search MCP",
                    Title = $"{storeName} Product Search",
                    Version = McpProtocolConstants.ServerVersion
                },
                Instructions = $"Use the '{McpProtocolConstants.SearchProductsToolName}' tool to search the {storeName} product catalog using keywords or natural language, with optional price, category, stock, and shipping filters."
            };
        }

        private static McpListToolsResult BuildListToolsResult(AgentSearchSettings settings)
        {
            var defaultMax = settings.MaxResultsDefault > 0 ? settings.MaxResultsDefault : 10;
            var capMax = settings.MaxResultsCap > 0 ? settings.MaxResultsCap : 25;

            var maxResultsSchema = new Dictionary<string, object>
            {
                ["type"] = "integer",
                ["minimum"] = 1,
                ["maximum"] = capMax,
                ["default"] = Math.Min(defaultMax, capMax),
                ["description"] = $"Maximum number of products to return (default {Math.Min(defaultMax, capMax)}, max {capMax})."
            };

            var inputSchema = new Dictionary<string, object>
            {
                ["type"] = "object",
                ["properties"] = new Dictionary<string, object>
                {
                    ["query"] = new Dictionary<string, object>
                    {
                        ["type"] = "string",
                        ["description"] = "Natural language or keyword search query (e.g. 'wool jumper under 60')."
                    },
                    ["max_results"] = maxResultsSchema,
                    ["min_price"] = new Dictionary<string, object>
                    {
                        ["type"] = "number",
                        ["minimum"] = 0,
                        ["description"] = "Optional minimum product price filter."
                    },
                    ["max_price"] = new Dictionary<string, object>
                    {
                        ["type"] = "number",
                        ["minimum"] = 0,
                        ["description"] = "Optional maximum product price filter."
                    },
                    ["category"] = new Dictionary<string, object>
                    {
                        ["type"] = "string",
                        ["description"] = "Optional category name filter."
                    },
                    ["in_stock"] = new Dictionary<string, object>
                    {
                        ["type"] = "boolean",
                        ["description"] = "Optional flag to restrict results to in-stock products."
                    },
                    ["ships_to"] = new Dictionary<string, object>
                    {
                        ["type"] = "string",
                        ["description"] = "Optional ISO 3166-1 alpha-2 country code (e.g. 'GB')."
                    }
                },
                ["required"] = new[] { "query" }
            };

            var outputSchema = new Dictionary<string, object>
            {
                ["type"] = "object",
                ["properties"] = new Dictionary<string, object>
                {
                    ["results"] = new Dictionary<string, object>
                    {
                        ["type"] = "array",
                        ["items"] = new Dictionary<string, object>
                        {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object>
                            {
                                ["id"] = new Dictionary<string, object> { ["type"] = "string" },
                                ["name"] = new Dictionary<string, object> { ["type"] = "string" },
                                ["description"] = new Dictionary<string, object> { ["type"] = "string" },
                                ["url"] = new Dictionary<string, object> { ["type"] = "string" },
                                ["image"] = new Dictionary<string, object> { ["type"] = "string" },
                                ["price"] = new Dictionary<string, object>
                                {
                                    ["type"] = "object",
                                    ["properties"] = new Dictionary<string, object>
                                    {
                                        ["amount"] = new Dictionary<string, object> { ["type"] = "number" },
                                        ["currency"] = new Dictionary<string, object> { ["type"] = "string" }
                                    }
                                },
                                ["availability"] = new Dictionary<string, object> { ["type"] = "string" },
                                ["categoryNames"] = new Dictionary<string, object>
                                {
                                    ["type"] = "array",
                                    ["items"] = new Dictionary<string, object> { ["type"] = "string" }
                                },
                                ["manufacturerNames"] = new Dictionary<string, object>
                                {
                                    ["type"] = "array",
                                    ["items"] = new Dictionary<string, object> { ["type"] = "string" }
                                },
                                ["shipsTo"] = new Dictionary<string, object>
                                {
                                    ["type"] = "array",
                                    ["items"] = new Dictionary<string, object> { ["type"] = "string" },
                                    ["description"] = "ISO 3166-1 alpha-2 country codes this product ships to (e.g. ['GB'])."
                                }
                            }
                        }
                    },
                    ["total"] = new Dictionary<string, object> { ["type"] = "integer" },
                    ["queryInterpreted"] = new Dictionary<string, object> { ["type"] = "string" }
                },
                ["required"] = new[] { "results", "total" }
            };

            return new McpListToolsResult
            {
                Tools = new List<McpToolDefinition>
                {
                    new McpToolDefinition
                    {
                        Name = McpProtocolConstants.SearchProductsToolName,
                        Title = "Search Products",
                        Description = "Search the store product catalog using keywords or natural language, with optional price, category, stock, and shipping filters. Returns enriched products including prices, descriptions, images, availability, and canonical URLs.",
                        InputSchema = inputSchema,
                        OutputSchema = outputSchema,
                        Annotations = new McpToolAnnotations
                        {
                            Title = "Search Products",
                            ReadOnlyHint = true,
                            DestructiveHint = false,
                            IdempotentHint = true,
                            OpenWorldHint = false
                        }
                    }
                }
            };
        }

        private async Task<object> HandleCallToolAsync(
            JsonElement? responseId,
            JsonElement? paramsElement,
            AgentSearchSettings settings)
        {
            if (!paramsElement.HasValue)
            {
                return BuildError(responseId, McpProtocolConstants.InvalidParams, "Invalid params: 'params' object with 'name' is required.");
            }

            if (!paramsElement.Value.TryGetProperty("name", out var nameElement) ||
                nameElement.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(nameElement.GetString()))
            {
                return BuildError(responseId, McpProtocolConstants.InvalidParams, "Invalid params: tool 'name' is required.");
            }

            var toolName = nameElement.GetString()!;
            if (!string.Equals(toolName, McpProtocolConstants.SearchProductsToolName, StringComparison.Ordinal))
            {
                return BuildError(responseId, McpProtocolConstants.InvalidParams, $"Unknown tool: '{toolName}'.");
            }

            JsonElement? argumentsElement = null;
            if (paramsElement.Value.TryGetProperty("arguments", out var rawArgs) &&
                rawArgs.ValueKind != JsonValueKind.Null &&
                rawArgs.ValueKind != JsonValueKind.Undefined)
            {
                if (rawArgs.ValueKind != JsonValueKind.Object)
                {
                    return BuildError(responseId, McpProtocolConstants.InvalidParams, "Invalid params: 'arguments' must be a JSON object.");
                }

                argumentsElement = rawArgs;
            }

            var (searchRequest, validationError) = ParseSearchArguments(argumentsElement);
            if (validationError != null)
            {
                return BuildSuccess(responseId, BuildToolErrorResult(validationError));
            }

            try
            {
                var searchResponse = await _agentSearchService.SearchAsync(searchRequest!, settings);
                var serialized = JsonSerializer.Serialize(searchResponse, StructuredPayloadSerializerOptions);

                return BuildSuccess(responseId, new McpCallToolResult
                {
                    Content = new List<McpTextContent>
                    {
                        new McpTextContent
                        {
                            Type = "text",
                            Text = serialized
                        }
                    },
                    StructuredContent = searchResponse,
                    IsError = false
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "MCP tool '{ToolName}' failed for query '{Query}'.", toolName, searchRequest?.Query);
                return BuildSuccess(responseId, BuildToolErrorResult("Product search failed due to an internal error. Please try again later."));
            }
        }

        private static (AgentSearchRequest? Request, string? Error) ParseSearchArguments(JsonElement? arguments)
        {
            if (!arguments.HasValue)
            {
                return (null, "The 'query' argument is required.");
            }

            var args = arguments.Value;

            if (!TryGetStringProperty(args, out var query, out var queryError, "query"))
                return (null, queryError);

            if (string.IsNullOrWhiteSpace(query))
                return (null, "The 'query' argument is required and cannot be empty.");

            if (!TryGetIntProperty(args, out var maxResults, out var maxResultsError, "max_results", "maxResults"))
                return (null, maxResultsError);

            if (maxResults.HasValue && maxResults.Value < 1)
                return (null, "The 'max_results' argument must be at least 1.");

            JsonElement? nestedFilters = null;
            if (args.TryGetProperty("filters", out var filtersEl) &&
                filtersEl.ValueKind != JsonValueKind.Null &&
                filtersEl.ValueKind != JsonValueKind.Undefined)
            {
                if (filtersEl.ValueKind != JsonValueKind.Object)
                    return (null, "The 'filters' argument must be a JSON object.");

                nestedFilters = filtersEl;
            }

            if (!TryGetDecimalWithFallback(args, nestedFilters, out var minPrice, out var minPriceError, "min_price", "minPrice"))
                return (null, minPriceError);

            if (!TryGetDecimalWithFallback(args, nestedFilters, out var maxPrice, out var maxPriceError, "max_price", "maxPrice"))
                return (null, maxPriceError);

            if (minPrice.HasValue && minPrice.Value < 0)
                return (null, "The 'min_price' argument cannot be negative.");

            if (maxPrice.HasValue && maxPrice.Value < 0)
                return (null, "The 'max_price' argument cannot be negative.");

            if (minPrice.HasValue && maxPrice.HasValue && minPrice.Value > maxPrice.Value)
                return (null, "The 'min_price' argument cannot be greater than 'max_price'.");

            if (!TryGetStringWithFallback(args, nestedFilters, out var category, out var categoryError, "category"))
                return (null, categoryError);

            if (!TryGetBoolWithFallback(args, nestedFilters, out var inStock, out var inStockError, "in_stock", "inStock"))
                return (null, inStockError);

            if (!TryGetStringWithFallback(args, nestedFilters, out var shipsTo, out var shipsToError, "ships_to", "shipsTo"))
                return (null, shipsToError);

            var hasAnyFilter = minPrice.HasValue ||
                               maxPrice.HasValue ||
                               !string.IsNullOrWhiteSpace(category) ||
                               inStock.HasValue ||
                               !string.IsNullOrWhiteSpace(shipsTo);

            var request = new AgentSearchRequest
            {
                Query = query.Trim(),
                MaxResults = maxResults,
                Filters = hasAnyFilter
                    ? new AgentSearchFilters
                    {
                        MinPrice = minPrice,
                        MaxPrice = maxPrice,
                        Category = string.IsNullOrWhiteSpace(category) ? null : category.Trim(),
                        InStock = inStock,
                        ShipsTo = string.IsNullOrWhiteSpace(shipsTo) ? null : shipsTo.Trim().ToUpperInvariant()
                    }
                    : null
            };

            return (request, null);
        }

        private static bool TryFindProperty(JsonElement obj, out JsonElement value, out string matchedName, params string[] names)
        {
            foreach (var name in names)
            {
                if (obj.TryGetProperty(name, out value))
                {
                    matchedName = name;
                    return true;
                }
            }

            value = default;
            matchedName = names[0];
            return false;
        }

        private static bool TryGetStringProperty(JsonElement obj, out string? result, out string? error, params string[] names)
        {
            result = null;
            error = null;

            if (!TryFindProperty(obj, out var value, out var name, names) || value.ValueKind == JsonValueKind.Null)
                return true;

            if (value.ValueKind != JsonValueKind.String)
            {
                error = $"The '{name}' argument must be a string.";
                return false;
            }

            result = value.GetString();
            return true;
        }

        private static bool TryGetStringWithFallback(JsonElement primary, JsonElement? fallback, out string? result, out string? error, params string[] names)
        {
            if (TryFindProperty(primary, out _, out _, names))
                return TryGetStringProperty(primary, out result, out error, names);

            if (fallback.HasValue)
                return TryGetStringProperty(fallback.Value, out result, out error, names);

            result = null;
            error = null;
            return true;
        }

        private static bool TryGetIntProperty(JsonElement obj, out int? result, out string? error, params string[] names)
        {
            result = null;
            error = null;

            if (!TryFindProperty(obj, out var value, out var name, names) || value.ValueKind == JsonValueKind.Null)
                return true;

            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var intVal))
            {
                error = $"The '{name}' argument must be an integer.";
                return false;
            }

            result = intVal;
            return true;
        }

        private static bool TryGetDecimalProperty(JsonElement obj, out decimal? result, out string? error, params string[] names)
        {
            result = null;
            error = null;

            if (!TryFindProperty(obj, out var value, out var name, names) || value.ValueKind == JsonValueKind.Null)
                return true;

            if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var decVal))
            {
                result = decVal;
                return true;
            }

            if (value.ValueKind == JsonValueKind.String &&
                decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedDec))
            {
                result = parsedDec;
                return true;
            }

            error = $"The '{name}' argument must be a number.";
            return false;
        }

        private static bool TryGetDecimalWithFallback(JsonElement primary, JsonElement? fallback, out decimal? result, out string? error, params string[] names)
        {
            if (TryFindProperty(primary, out _, out _, names))
                return TryGetDecimalProperty(primary, out result, out error, names);

            if (fallback.HasValue)
                return TryGetDecimalProperty(fallback.Value, out result, out error, names);

            result = null;
            error = null;
            return true;
        }

        private static bool TryGetBoolProperty(JsonElement obj, out bool? result, out string? error, params string[] names)
        {
            result = null;
            error = null;

            if (!TryFindProperty(obj, out var value, out var name, names) || value.ValueKind == JsonValueKind.Null)
                return true;

            if (value.ValueKind == JsonValueKind.True)
            {
                result = true;
                return true;
            }

            if (value.ValueKind == JsonValueKind.False)
            {
                result = false;
                return true;
            }

            error = $"The '{name}' argument must be a boolean.";
            return false;
        }

        private static bool TryGetBoolWithFallback(JsonElement primary, JsonElement? fallback, out bool? result, out string? error, params string[] names)
        {
            if (TryFindProperty(primary, out _, out _, names))
                return TryGetBoolProperty(primary, out result, out error, names);

            if (fallback.HasValue)
                return TryGetBoolProperty(fallback.Value, out result, out error, names);

            result = null;
            error = null;
            return true;
        }

        private static JsonRpcSuccessResponse BuildSuccess(JsonElement? id, object result) => new()
        {
            JsonRpc = McpProtocolConstants.JsonRpcVersion,
            Id = id,
            Result = result
        };

        private static JsonRpcErrorResponse BuildError(JsonElement? id, int code, string message, object? data = null) => new()
        {
            JsonRpc = McpProtocolConstants.JsonRpcVersion,
            Id = id,
            Error = new JsonRpcError
            {
                Code = code,
                Message = message,
                Data = data
            }
        };

        private static McpCallToolResult BuildToolErrorResult(string message) => new()
        {
            Content = new List<McpTextContent>
            {
                new McpTextContent
                {
                    Type = "text",
                    Text = message
                }
            },
            IsError = true
        };
    }
}
