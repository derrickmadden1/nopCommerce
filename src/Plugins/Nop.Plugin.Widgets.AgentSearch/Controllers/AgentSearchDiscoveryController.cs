using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Nop.Core;

namespace Nop.Plugin.Widgets.AgentSearch.Controllers
{
    [ApiController]
    public class AgentSearchDiscoveryController : ControllerBase
    {
        private readonly IStoreContext _storeContext;

        public AgentSearchDiscoveryController(IStoreContext storeContext)
        {
            _storeContext = storeContext;
        }

        /// <summary>
        /// Serves standard /.well-known/api-catalog endpoint so AI agents can discover the endpoint.
        /// </summary>
        [HttpGet(".well-known/api-catalog")]
        [Produces("application/json")]
        public IActionResult GetApiCatalog()
        {
            var host = $"{Request.Scheme}://{Request.Host}";
            var catalog = new
            {
                linkset = new[]
                {
                    new
                    {
                        anchor = $"{host}/api/agent/search",
                        rel = "service-desc",
                        href = $"{host}/.well-known/openapi-agent-search.json",
                        type = "application/openapi+json"
                    },
                    new
                    {
                        anchor = $"{host}/mcp",
                        rel = "service-meta",
                        href = $"{host}/.well-known/agent.json",
                        type = "application/json"
                    },
                    new
                    {
                        anchor = $"{host}/api/ucp/v1",
                        rel = "service-meta",
                        href = $"{host}/.well-known/ucp",
                        type = "application/json"
                    }
                }
            };
            return Ok(catalog);
        }

        /// <summary>
        /// Serves the Personal Agent Protocol (PAP) discovery document (Poppy) for consumer AI agents (e.g., Meta AI, Sierra).
        /// </summary>
        [HttpGet(".well-known/poppy.json")]
        [Produces("application/json")]
        public async Task<IActionResult> GetPoppyManifest()
        {
            var host = $"{Request.Scheme}://{Request.Host}";
            var store = await _storeContext.GetCurrentStoreAsync();
            var storeName = store?.Name ?? "Rose Cottage Croft";
            var domain = Request.Host.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                ? Request.Host.Host[4..]
                : Request.Host.Host;

            var poppy = new
            {
                protocol_version = "1.0",
                organization = new
                {
                    name = storeName,
                    domain = domain
                },
                apis = new object[]
                {
                    new
                    {
                        type = "openapi",
                        url = $"{host}/.well-known/openapi-agent-search.json",
                        description = "Product catalog search and inventory API for AI agents."
                    },
                    new
                    {
                        type = "mcp",
                        transport = "streamable-http",
                        url = $"{host}/mcp",
                        description = "Model Context Protocol (MCP) server exposing product catalog search."
                    }
                },
                web = new
                {
                    search = $"{host}/api/agent/search",
                    mcp = $"{host}/mcp"
                }
            };

            return Ok(poppy);
        }

        /// <summary>
        /// Serves standard /.well-known/agent.json (and agent-card.json / agents.json) agent discovery manifest.
        /// </summary>
        [HttpGet(".well-known/agent.json")]
        [HttpGet(".well-known/agent-card.json")]
        [HttpGet(".well-known/agents.json")]
        [Produces("application/json")]
        public async Task<IActionResult> GetAgentManifest()
        {
            var host = $"{Request.Scheme}://{Request.Host}";
            var store = await _storeContext.GetCurrentStoreAsync();
            var storeName = store?.Name ?? "Rose Cottage Croft";
            var domain = Request.Host.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                ? Request.Host.Host[4..]
                : Request.Host.Host;

            var agentManifest = new
            {
                name = storeName,
                domain = domain,
                description = $"Agentic commerce and product catalog search endpoint for {storeName}.",
                version = "1.0.0",
                awp_version = "0.1",
                capabilities = new
                {
                    search = true,
                    catalog = true,
                    mcp = true
                },
                apis = new object[]
                {
                    new
                    {
                        type = "openapi",
                        url = $"{host}/.well-known/openapi-agent-search.json",
                        description = "Product catalog search API for AI agents."
                    },
                    new
                    {
                        type = "mcp",
                        transport = "streamable-http",
                        url = $"{host}/mcp",
                        description = "Model Context Protocol (MCP) Streamable HTTP endpoint for product catalog search."
                    }
                },
                endpoints = new
                {
                    search = $"{host}/api/agent/search",
                    mcp = $"{host}/mcp",
                    openapi = $"{host}/.well-known/openapi-agent-search.json",
                    apiCatalog = $"{host}/.well-known/api-catalog",
                    poppy = $"{host}/.well-known/poppy.json",
                    ucp = $"{host}/.well-known/ucp"
                }
            };

            return Ok(agentManifest);
        }

        /// <summary>
        /// Serves the OpenAPI 3.0 specification for /api/agent/search.
        /// </summary>
        [HttpGet(".well-known/openapi-agent-search.json")]
        [Produces("application/json")]
        public IActionResult GetOpenApiSpec()
        {
            var host = $"{Request.Scheme}://{Request.Host}";

            // Custom JSON response formatting for OpenAPI property keys containing slashes/dots
            var specJson = $@"{{
  ""openapi"": ""3.0.3"",
  ""info"": {{
    ""title"": ""Rose Cottage Croft Agent Search API"",
    ""version"": ""1.0.0"",
    ""description"": ""Exposes product search capabilities to AI agents.""
  }},
  ""servers"": [
    {{ ""url"": ""{host}"" }}
  ],
  ""paths"": {{
    ""/api/agent/search"": {{
      ""post"": {{
        ""summary"": ""Search products in catalog for AI agents"",
        ""operationId"": ""searchProducts"",
        ""requestBody"": {{
          ""required"": true,
          ""content"": {{
            ""application/json"": {{
              ""schema"": {{
                ""type"": ""object"",
                ""required"": [""query""],
                ""properties"": {{
                  ""query"": {{ ""type"": ""string"", ""description"": ""Natural language or keyword query"" }},
                  ""max_results"": {{ ""type"": ""integer"", ""default"": 10, ""description"": ""Max search results"" }},
                  ""filters"": {{
                    ""type"": ""object"",
                    ""properties"": {{
                      ""min_price"": {{ ""type"": ""number"" }},
                      ""max_price"": {{ ""type"": ""number"" }},
                      ""category"": {{ ""type"": ""string"" }},
                      ""in_stock"": {{ ""type"": ""boolean"" }},
                      ""ships_to"": {{ ""type"": ""string"", ""description"": ""ISO 3166-1 alpha-2 country code (e.g. GB)"" }}
                    }}
                  }}
                }}
              }}
            }}
          }}
        }},
        ""responses"": {{
          ""200"": {{
            ""description"": ""Successful product search response"",
            ""content"": {{
              ""application/json"": {{
                ""schema"": {{
                  ""type"": ""object"",
                  ""properties"": {{
                    ""results"": {{
                      ""type"": ""array"",
                      ""items"": {{
                        ""type"": ""object"",
                        ""properties"": {{
                          ""id"": {{ ""type"": ""string"" }},
                          ""name"": {{ ""type"": ""string"" }},
                          ""description"": {{ ""type"": ""string"" }},
                          ""url"": {{ ""type"": ""string"", ""description"": ""Direct canonical URL to product details page"" }},
                          ""image"": {{ ""type"": ""string"", ""description"": ""Direct URL to product primary image"" }},
                          ""price"": {{
                            ""type"": ""object"",
                            ""properties"": {{
                              ""amount"": {{ ""type"": ""number"" }},
                              ""currency"": {{ ""type"": ""string"" }}
                            }}
                          }},
                          ""availability"": {{ ""type"": ""string"" }},
                          ""categoryNames"": {{ ""type"": ""array"", ""items"": {{ ""type"": ""string"" }} }},
                          ""manufacturerNames"": {{ ""type"": ""array"", ""items"": {{ ""type"": ""string"" }} }},
                          ""shipsTo"": {{ ""type"": ""array"", ""items"": {{ ""type"": ""string"" }}, ""description"": ""ISO 3166-1 alpha-2 country codes this product ships to (e.g. GB)"" }}
                        }}
                      }}
                    }},
                    ""total"": {{ ""type"": ""integer"" }},
                    ""queryInterpreted"": {{ ""type"": ""string"" }}
                  }}
                }}
              }}
            }}
          }}
        }}
      }}
    }}
  }}
}}";

            return Content(specJson, "application/json");
        }
    }
}
