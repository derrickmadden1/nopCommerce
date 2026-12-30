using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using Nop.Core;
using Nop.Core.Domain.Stores;
using Nop.Plugin.Widgets.AgentSearch.Controllers;
using Nop.Plugin.Widgets.AgentSearch.Infrastructure;
using Nop.Plugin.Widgets.AgentSearch.Models;
using Nop.Plugin.Widgets.AgentSearch.Services;
using Nop.Services.Configuration;
using Xunit;

namespace Nop.Plugin.Widgets.AgentSearch.Tests
{
    public class AgentSearchMcpControllerTests
    {
        private readonly Mock<IAgentSearchService> _searchServiceMock;
        private readonly Mock<ISettingService> _settingServiceMock;
        private readonly Mock<IStoreContext> _storeContextMock;
        private readonly Mock<ILogger<McpSearchHandler>> _loggerMock;
        private readonly AgentSearchSettings _settings;
        private readonly McpSearchHandler _handler;
        private readonly AgentSearchMcpController _controller;

        public AgentSearchMcpControllerTests()
        {
            _searchServiceMock = new Mock<IAgentSearchService>();
            _settingServiceMock = new Mock<ISettingService>();
            _storeContextMock = new Mock<IStoreContext>();
            _loggerMock = new Mock<ILogger<McpSearchHandler>>();

            _settings = new AgentSearchSettings
            {
                Enabled = true,
                MaxResultsDefault = 10,
                MaxResultsCap = 25,
                RequireApiKey = false,
                ApiKey = string.Empty,
                UseQueryUnderstanding = false
            };

            _settingServiceMock
                .Setup(s => s.LoadSettingAsync<AgentSearchSettings>(It.IsAny<int>()))
                .ReturnsAsync(() => _settings);

            _storeContextMock
                .Setup(s => s.GetCurrentStoreAsync())
                .ReturnsAsync(new Store
                {
                    Id = 1,
                    Name = "Rose Cottage Croft",
                    Url = "https://rosecottagecroft.co.uk/"
                });

            _handler = new McpSearchHandler(
                _searchServiceMock.Object,
                _storeContextMock.Object,
                _loggerMock.Object);

            _controller = new AgentSearchMcpController(_handler, _settingServiceMock.Object);
            SetHttpContext(string.Empty);
        }

        private void SetHttpContext(string body, string? protocolVersionHeader = null)
        {
            var httpContext = new DefaultHttpContext();
            httpContext.Request.Scheme = "https";
            httpContext.Request.Host = new HostString("rosecottagecroft.co.uk");
            httpContext.Request.ContentType = "application/json";
            httpContext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));

            if (protocolVersionHeader != null)
            {
                httpContext.Request.Headers[McpProtocolConstants.ProtocolVersionHeader] = protocolVersionHeader;
            }

            _controller.ControllerContext = new ControllerContext
            {
                HttpContext = httpContext
            };
        }

        private static JsonDocument ParseContentResult(IActionResult actionResult, int expectedStatusCode = StatusCodes.Status200OK)
        {
            var contentResult = Assert.IsType<ContentResult>(actionResult);
            Assert.Equal(expectedStatusCode, contentResult.StatusCode);
            Assert.Equal("application/json; charset=utf-8", contentResult.ContentType);
            Assert.False(string.IsNullOrWhiteSpace(contentResult.Content));
            return JsonDocument.Parse(contentResult.Content!);
        }

        [Fact]
        public async Task Initialize_NegotiatesSupportedProtocolVersion_AndReturnsServerCapabilities()
        {
            SetHttpContext("""
                {
                  "jsonrpc": "2.0",
                  "id": 1,
                  "method": "initialize",
                  "params": {
                    "protocolVersion": "2025-03-26",
                    "capabilities": {},
                    "clientInfo": { "name": "test-client", "version": "1.0" }
                  }
                }
                """);

            var result = await _controller.PostMessage();

            using var doc = ParseContentResult(result);
            var root = doc.RootElement;
            Assert.Equal("2.0", root.GetProperty("jsonrpc").GetString());
            Assert.Equal(1, root.GetProperty("id").GetInt32());

            var init = root.GetProperty("result");
            Assert.Equal("2025-03-26", init.GetProperty("protocolVersion").GetString());
            Assert.Equal("2025-03-26", _controller.Response.Headers[McpProtocolConstants.ProtocolVersionHeader].ToString());
            Assert.False(init.GetProperty("capabilities").GetProperty("tools").GetProperty("listChanged").GetBoolean());
            Assert.Equal("Rose Cottage Croft Product Search MCP", init.GetProperty("serverInfo").GetProperty("name").GetString());
            Assert.Contains("search_products", init.GetProperty("instructions").GetString());
        }

        [Fact]
        public async Task Initialize_UnknownRequestedVersion_FallsBackToDefaultVersion()
        {
            SetHttpContext("""
                {
                  "jsonrpc": "2.0",
                  "id": "init-2",
                  "method": "initialize",
                  "params": { "protocolVersion": "2099-01-01" }
                }
                """);

            var result = await _controller.PostMessage();

            using var doc = ParseContentResult(result);
            Assert.Equal("init-2", doc.RootElement.GetProperty("id").GetString());
            Assert.Equal(
                McpProtocolConstants.DefaultProtocolVersion,
                doc.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString());
        }

        [Fact]
        public async Task NotificationsInitialized_Returns202AcceptedWithEmptyBody()
        {
            SetHttpContext("""{"jsonrpc":"2.0","method":"notifications/initialized"}""", "2025-06-18");

            var result = await _controller.PostMessage();

            var status = Assert.IsType<StatusCodeResult>(result);
            Assert.Equal(StatusCodes.Status202Accepted, status.StatusCode);
            Assert.Equal("2025-06-18", _controller.Response.Headers[McpProtocolConstants.ProtocolVersionHeader].ToString());
        }

        [Fact]
        public async Task Ping_ReturnsEmptyResultObject()
        {
            SetHttpContext("""{"jsonrpc":"2.0","id":"ping-1","method":"ping"}""");

            var result = await _controller.PostMessage();

            using var doc = ParseContentResult(result);
            Assert.Equal("ping-1", doc.RootElement.GetProperty("id").GetString());
            Assert.Equal(JsonValueKind.Object, doc.RootElement.GetProperty("result").ValueKind);
        }

        [Fact]
        public async Task ToolsList_ExposesOnlySearchProductsToolWithReadOnlyAnnotations()
        {
            _settings.MaxResultsDefault = 8;
            _settings.MaxResultsCap = 20;

            SetHttpContext("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");

            var result = await _controller.PostMessage();

            using var doc = ParseContentResult(result);
            var tools = doc.RootElement.GetProperty("result").GetProperty("tools");
            Assert.Equal(1, tools.GetArrayLength());

            var tool = tools[0];
            Assert.Equal("search_products", tool.GetProperty("name").GetString());

            var annotations = tool.GetProperty("annotations");
            Assert.True(annotations.GetProperty("readOnlyHint").GetBoolean());
            Assert.False(annotations.GetProperty("destructiveHint").GetBoolean());
            Assert.True(annotations.GetProperty("idempotentHint").GetBoolean());

            var inputSchema = tool.GetProperty("inputSchema");
            var props = inputSchema.GetProperty("properties");
            Assert.True(props.TryGetProperty("query", out _));
            Assert.True(props.TryGetProperty("max_results", out var maxResultsProp));
            Assert.Equal(8, maxResultsProp.GetProperty("default").GetInt32());
            Assert.Equal(20, maxResultsProp.GetProperty("maximum").GetInt32());
            Assert.True(props.TryGetProperty("min_price", out _));
            Assert.True(props.TryGetProperty("max_price", out _));
            Assert.True(props.TryGetProperty("category", out _));
            Assert.True(props.TryGetProperty("in_stock", out _));
            Assert.True(props.TryGetProperty("ships_to", out _));

            Assert.True(tool.TryGetProperty("outputSchema", out _));
        }

        [Fact]
        public async Task ToolsCall_SearchProducts_DelegatesToAgentSearchServiceAndReturnsStructuredAndTextContent()
        {
            AgentSearchRequest? capturedRequest = null;

            _searchServiceMock
                .Setup(s => s.SearchAsync(It.IsAny<AgentSearchRequest>(), It.IsAny<AgentSearchSettings>()))
                .Callback<AgentSearchRequest, AgentSearchSettings>((req, _) => capturedRequest = req)
                .ReturnsAsync(new AgentSearchResponse
                {
                    Total = 1,
                    QueryInterpreted = "wool jumper",
                    Results = new List<AgentProductResult>
                    {
                        new AgentProductResult
                        {
                            Id = "42",
                            Name = "Highland Wool Jumper",
                            Description = "Warm Scottish wool jumper.",
                            Price = new AgentPrice { Amount = 55.00m, Currency = "GBP" },
                            Availability = "in_stock",
                            Url = "https://rosecottagecroft.co.uk/highland-wool-jumper",
                            Image = "https://rosecottagecroft.co.uk/images/42.webp",
                            CategoryNames = new List<string> { "Knitwear" }
                        }
                    }
                });

            SetHttpContext("""
                {
                  "jsonrpc": "2.0",
                  "id": 3,
                  "method": "tools/call",
                  "params": {
                    "name": "search_products",
                    "arguments": {
                      "query": "  wool jumper  ",
                      "max_results": 5,
                      "min_price": 20,
                      "max_price": 60.5,
                      "category": "Knitwear",
                      "in_stock": true,
                      "ships_to": "gb"
                    }
                  }
                }
                """);

            var result = await _controller.PostMessage();

            Assert.NotNull(capturedRequest);
            Assert.Equal("wool jumper", capturedRequest!.Query);
            Assert.Equal(5, capturedRequest.MaxResults);
            Assert.NotNull(capturedRequest.Filters);
            Assert.Equal(20m, capturedRequest.Filters!.MinPrice);
            Assert.Equal(60.5m, capturedRequest.Filters.MaxPrice);
            Assert.Equal("Knitwear", capturedRequest.Filters.Category);
            Assert.True(capturedRequest.Filters.InStock);
            Assert.Equal("GB", capturedRequest.Filters.ShipsTo);

            using var doc = ParseContentResult(result);
            var toolResult = doc.RootElement.GetProperty("result");
            Assert.False(toolResult.GetProperty("isError").GetBoolean());

            var structured = toolResult.GetProperty("structuredContent");
            Assert.Equal(1, structured.GetProperty("total").GetInt32());
            Assert.Equal("Highland Wool Jumper", structured.GetProperty("results")[0].GetProperty("name").GetString());
            Assert.Equal(55.00m, structured.GetProperty("results")[0].GetProperty("price").GetProperty("amount").GetDecimal());

            var textContent = toolResult.GetProperty("content")[0];
            Assert.Equal("text", textContent.GetProperty("type").GetString());
            using var embeddedJson = JsonDocument.Parse(textContent.GetProperty("text").GetString()!);
            Assert.Equal("42", embeddedJson.RootElement.GetProperty("results")[0].GetProperty("id").GetString());
        }

        [Fact]
        public async Task ToolsCall_SearchProducts_SupportsNestedFiltersFallbackWithTopLevelPrecedence()
        {
            AgentSearchRequest? capturedRequest = null;

            _searchServiceMock
                .Setup(s => s.SearchAsync(It.IsAny<AgentSearchRequest>(), It.IsAny<AgentSearchSettings>()))
                .Callback<AgentSearchRequest, AgentSearchSettings>((req, _) => capturedRequest = req)
                .ReturnsAsync(new AgentSearchResponse());

            SetHttpContext("""
                {
                  "jsonrpc": "2.0",
                  "id": 4,
                  "method": "tools/call",
                  "params": {
                    "name": "search_products",
                    "arguments": {
                      "query": "candles",
                      "max_price": 30,
                      "filters": {
                        "max_price": 50,
                        "category": "Home Fragrance",
                        "in_stock": true
                      }
                    }
                  }
                }
                """);

            var result = await _controller.PostMessage();
            using var doc = ParseContentResult(result);
            Assert.False(doc.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());

            Assert.NotNull(capturedRequest?.Filters);
            Assert.Equal(30m, capturedRequest!.Filters!.MaxPrice);
            Assert.Equal("Home Fragrance", capturedRequest.Filters.Category);
            Assert.True(capturedRequest.Filters.InStock);
        }

        [Theory]
        [InlineData("""{"query": ""}""", "query")]
        [InlineData("""{"query": "soap", "max_results": 0}""", "max_results")]
        [InlineData("""{"query": "soap", "min_price": -5}""", "min_price")]
        [InlineData("""{"query": "soap", "min_price": 50, "max_price": 20}""", "greater")]
        [InlineData("""{"query": "soap", "in_stock": "yes"}""", "boolean")]
        public async Task ToolsCall_InvalidSearchArguments_ReturnsMcpToolError(string argumentsJson, string expectedSubstring)
        {
            SetHttpContext($$"""
                {
                  "jsonrpc": "2.0",
                  "id": 5,
                  "method": "tools/call",
                  "params": {
                    "name": "search_products",
                    "arguments": {{argumentsJson}}
                  }
                }
                """);

            var result = await _controller.PostMessage();

            using var doc = ParseContentResult(result);
            var toolResult = doc.RootElement.GetProperty("result");
            Assert.True(toolResult.GetProperty("isError").GetBoolean());
            Assert.Contains(expectedSubstring, toolResult.GetProperty("content")[0].GetProperty("text").GetString(), StringComparison.OrdinalIgnoreCase);
            _searchServiceMock.Verify(s => s.SearchAsync(It.IsAny<AgentSearchRequest>(), It.IsAny<AgentSearchSettings>()), Times.Never);
        }

        [Fact]
        public async Task ToolsCall_UnknownToolName_ReturnsInvalidParamsJsonRpcError()
        {
            SetHttpContext("""
                {
                  "jsonrpc": "2.0",
                  "id": 6,
                  "method": "tools/call",
                  "params": { "name": "delete_catalog", "arguments": {} }
                }
                """);

            var result = await _controller.PostMessage();

            using var doc = ParseContentResult(result);
            var err = doc.RootElement.GetProperty("error");
            Assert.Equal(McpProtocolConstants.InvalidParams, err.GetProperty("code").GetInt32());
            Assert.Contains("delete_catalog", err.GetProperty("message").GetString());
        }

        [Fact]
        public async Task ToolsCall_SearchServiceThrows_ReturnsSanitizedToolError()
        {
            _searchServiceMock
                .Setup(s => s.SearchAsync(It.IsAny<AgentSearchRequest>(), It.IsAny<AgentSearchSettings>()))
                .ThrowsAsync(new InvalidOperationException("Sensitive Azure key details"));

            SetHttpContext("""
                {
                  "jsonrpc": "2.0",
                  "id": 7,
                  "method": "tools/call",
                  "params": { "name": "search_products", "arguments": { "query": "tea" } }
                }
                """);

            var result = await _controller.PostMessage();

            using var doc = ParseContentResult(result);
            var toolResult = doc.RootElement.GetProperty("result");
            Assert.True(toolResult.GetProperty("isError").GetBoolean());
            var text = toolResult.GetProperty("content")[0].GetProperty("text").GetString()!;
            Assert.DoesNotContain("Sensitive Azure key", text);
        }

        [Fact]
        public async Task PostMessage_MalformedJson_Returns400WithParseErrorAndNullId()
        {
            SetHttpContext("{not valid json");

            var result = await _controller.PostMessage();

            using var doc = ParseContentResult(result, StatusCodes.Status400BadRequest);
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("id").ValueKind);
            Assert.Equal(McpProtocolConstants.ParseError, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        }

        [Fact]
        public async Task PostMessage_UnsupportedProtocolVersionHeader_Returns400()
        {
            SetHttpContext("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", protocolVersionHeader: "1999-01-01");

            var result = await _controller.PostMessage();

            using var doc = ParseContentResult(result, StatusCodes.Status400BadRequest);
            Assert.Equal(McpProtocolConstants.InvalidRequest, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        }

        [Fact]
        public async Task PostMessage_BatchWithRequestAndNotification_ReturnsOnlyRequestResponse()
        {
            SetHttpContext("""
                [
                  { "jsonrpc": "2.0", "method": "notifications/initialized" },
                  { "jsonrpc": "2.0", "id": 9, "method": "ping" }
                ]
                """);

            var result = await _controller.PostMessage();

            using var doc = ParseContentResult(result);
            Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
            Assert.Equal(1, doc.RootElement.GetArrayLength());
            Assert.Equal(9, doc.RootElement[0].GetProperty("id").GetInt32());
        }

        [Fact]
        public async Task PostMessage_UnknownMethod_ReturnsMethodNotFound()
        {
            SetHttpContext("""{"jsonrpc":"2.0","id":10,"method":"resources/list"}""");

            var result = await _controller.PostMessage();

            using var doc = ParseContentResult(result);
            Assert.Equal(McpProtocolConstants.MethodNotFound, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        }

        [Fact]
        public async Task GetAndDelete_Return405MethodNotAllowed_WithAllowHeader()
        {
            var getResult = await _controller.GetStream();
            var getStatus = Assert.IsType<StatusCodeResult>(getResult);
            Assert.Equal(StatusCodes.Status405MethodNotAllowed, getStatus.StatusCode);
            Assert.Equal("POST, OPTIONS", _controller.Response.Headers["Allow"].ToString());

            var deleteResult = await _controller.DeleteSession();
            var deleteStatus = Assert.IsType<StatusCodeResult>(deleteResult);
            Assert.Equal(StatusCodes.Status405MethodNotAllowed, deleteStatus.StatusCode);
        }

        [Fact]
        public async Task Options_Returns204NoContent_WithCorsHeaders()
        {
            var result = await _controller.Options();

            Assert.IsType<NoContentResult>(result);
            Assert.Equal("*", _controller.Response.Headers["Access-Control-Allow-Origin"].ToString());
            Assert.Contains("MCP-Protocol-Version", _controller.Response.Headers["Access-Control-Allow-Headers"].ToString());
        }

        [Fact]
        public async Task WhenPluginDisabled_EndpointsReturn404()
        {
            _settings.Enabled = false;
            SetHttpContext("""{"jsonrpc":"2.0","id":1,"method":"ping"}""");

            Assert.IsType<NotFoundResult>(await _controller.PostMessage());
            Assert.IsType<NotFoundResult>(await _controller.GetStream());
            Assert.IsType<NotFoundResult>(await _controller.DeleteSession());
            Assert.IsType<NotFoundResult>(await _controller.Options());
        }

        [Fact]
        public void McpActions_RequireSearchReadApiKeyAuthFilter()
        {
            var methods = new[] { nameof(AgentSearchMcpController.PostMessage), nameof(AgentSearchMcpController.GetStream), nameof(AgentSearchMcpController.DeleteSession) };
            foreach (var methodName in methods)
            {
                var method = typeof(AgentSearchMcpController).GetMethod(methodName);
                Assert.NotNull(method);
                var attr = method!.GetCustomAttribute<AgentApiKeyAuthAttribute>();
                Assert.NotNull(attr);
                Assert.Contains("Search.Read", attr!.Arguments?.Select(a => a?.ToString()) ?? Array.Empty<string?>());
            }
        }

        [Fact]
        public async Task DiscoveryManifests_AdvertiseMcpEndpoint()
        {
            var discovery = new AgentSearchDiscoveryController(_storeContextMock.Object);
            var httpContext = new DefaultHttpContext();
            httpContext.Request.Scheme = "https";
            httpContext.Request.Host = new HostString("rosecottagecroft.co.uk");
            discovery.ControllerContext = new ControllerContext { HttpContext = httpContext };

            var catalogJson = JsonSerializer.Serialize(((OkObjectResult)discovery.GetApiCatalog()).Value);
            Assert.Contains("https://rosecottagecroft.co.uk/mcp", catalogJson);

            var poppyJson = JsonSerializer.Serialize(((OkObjectResult)await discovery.GetPoppyManifest()).Value);
            Assert.Contains("https://rosecottagecroft.co.uk/mcp", poppyJson);
            Assert.Contains("streamable-http", poppyJson);

            var agentJson = JsonSerializer.Serialize(((OkObjectResult)await discovery.GetAgentManifest()).Value);
            Assert.Contains("https://rosecottagecroft.co.uk/mcp", agentJson);
            Assert.Contains("\"mcp\":true", agentJson);
        }
    }
}
