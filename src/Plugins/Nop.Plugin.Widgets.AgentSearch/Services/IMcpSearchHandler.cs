using System.Text.Json;
using System.Threading.Tasks;
using Nop.Plugin.Widgets.AgentSearch.Models;

namespace Nop.Plugin.Widgets.AgentSearch.Services
{
    public interface IMcpSearchHandler
    {
        /// <summary>
        /// Dispatches a single JSON-RPC 2.0 message or a JSON-RPC batch array for the MCP search server.
        /// </summary>
        Task<McpDispatchResult> HandlePayloadAsync(JsonElement payload, AgentSearchSettings settings);
    }
}
