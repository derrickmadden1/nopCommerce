using System.Collections.Generic;
using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace Nop.Plugin.Misc.UniversalCommerce.Models
{
    public class UcpCartRequest
    {
        [JsonProperty("line_items")]
        [JsonPropertyName("line_items")]
        public List<UcpCartLineItemInput>? LineItems { get; set; }

        [JsonProperty("context")]
        [JsonPropertyName("context")]
        public UcpCartContext? Context { get; set; }

        [JsonProperty("buyer")]
        [JsonPropertyName("buyer")]
        public UcpCartBuyer? Buyer { get; set; }

        [JsonProperty("signals")]
        [JsonPropertyName("signals")]
        public object? Signals { get; set; }

        [JsonProperty("attribution")]
        [JsonPropertyName("attribution")]
        public object? Attribution { get; set; }
    }

    public class UcpCartLineItemInput
    {
        [JsonProperty("id")]
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonProperty("item")]
        [JsonPropertyName("item")]
        public UcpCartItemInput? Item { get; set; }

        [JsonProperty("quantity")]
        [JsonPropertyName("quantity")]
        public int Quantity { get; set; }
    }

    public class UcpCartItemInput
    {
        [JsonProperty("id")]
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonProperty("title")]
        [JsonPropertyName("title")]
        public string? Title { get; set; }

        [JsonProperty("price")]
        [JsonPropertyName("price")]
        public long? Price { get; set; }
    }

    public class UcpCartContext
    {
        [JsonProperty("address_country")]
        [JsonPropertyName("address_country")]
        public string? AddressCountry { get; set; }

        [JsonProperty("address_region")]
        [JsonPropertyName("address_region")]
        public string? AddressRegion { get; set; }

        [JsonProperty("postal_code")]
        [JsonPropertyName("postal_code")]
        public string? PostalCode { get; set; }

        [JsonProperty("currency")]
        [JsonPropertyName("currency")]
        public string? Currency { get; set; }
    }

    public class UcpCartBuyer
    {
        [JsonProperty("email")]
        [JsonPropertyName("email")]
        public string? Email { get; set; }
    }

    public class UcpEnvelope
    {
        [JsonProperty("version")]
        [JsonPropertyName("version")]
        public string Version { get; set; } = string.Empty;

        [JsonProperty("status", NullValueHandling = NullValueHandling.Ignore)]
        [JsonPropertyName("status")]
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Status { get; set; }

        [JsonProperty("capabilities", NullValueHandling = NullValueHandling.Ignore)]
        [JsonPropertyName("capabilities")]
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, List<UcpCapabilityRef>>? Capabilities { get; set; }
    }

    public class UcpCapabilityRef
    {
        [JsonProperty("version")]
        [JsonPropertyName("version")]
        public string Version { get; set; } = string.Empty;
    }

    public class UcpCartResponse
    {
        [JsonProperty("ucp")]
        [JsonPropertyName("ucp")]
        public UcpEnvelope Ucp { get; set; } = new();

        [JsonProperty("id")]
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonProperty("status", NullValueHandling = NullValueHandling.Ignore)]
        [JsonPropertyName("status")]
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Status { get; set; }

        [JsonProperty("line_items")]
        [JsonPropertyName("line_items")]
        public List<UcpCartLineItem> LineItems { get; set; } = new();

        [JsonProperty("currency")]
        [JsonPropertyName("currency")]
        public string Currency { get; set; } = "GBP";

        [JsonProperty("totals")]
        [JsonPropertyName("totals")]
        public List<UcpTotal> Totals { get; set; } = new();

        [JsonProperty("messages", NullValueHandling = NullValueHandling.Ignore)]
        [JsonPropertyName("messages")]
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<UcpMessage>? Messages { get; set; }

        [JsonProperty("continue_url", NullValueHandling = NullValueHandling.Ignore)]
        [JsonPropertyName("continue_url")]
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ContinueUrl { get; set; }

        [JsonProperty("expires_at", NullValueHandling = NullValueHandling.Ignore)]
        [JsonPropertyName("expires_at")]
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ExpiresAt { get; set; }
    }

    public class UcpCartLineItem
    {
        [JsonProperty("id")]
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonProperty("item")]
        [JsonPropertyName("item")]
        public UcpCartItem Item { get; set; } = new();

        [JsonProperty("quantity")]
        [JsonPropertyName("quantity")]
        public int Quantity { get; set; }

        [JsonProperty("totals")]
        [JsonPropertyName("totals")]
        public List<UcpTotal> Totals { get; set; } = new();
    }

    public class UcpCartItem
    {
        [JsonProperty("id")]
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonProperty("title")]
        [JsonPropertyName("title")]
        public string Title { get; set; } = string.Empty;

        /// <summary>
        /// Unit price in ISO 4217 minor units (e.g. pence for GBP).
        /// </summary>
        [JsonProperty("price")]
        [JsonPropertyName("price")]
        public long Price { get; set; }
    }

    public class UcpTotal
    {
        [JsonProperty("type")]
        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        /// <summary>
        /// Monetary amount in ISO 4217 minor units (e.g. pence for GBP).
        /// </summary>
        [JsonProperty("amount")]
        [JsonPropertyName("amount")]
        public long Amount { get; set; }
    }

    public class UcpMessage
    {
        [JsonProperty("type")]
        [JsonPropertyName("type")]
        public string Type { get; set; } = "error";

        [JsonProperty("code")]
        [JsonPropertyName("code")]
        public string Code { get; set; } = string.Empty;

        [JsonProperty("content")]
        [JsonPropertyName("content")]
        public string Content { get; set; } = string.Empty;

        [JsonProperty("severity", NullValueHandling = NullValueHandling.Ignore)]
        [JsonPropertyName("severity")]
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Severity { get; set; }

        [JsonProperty("path", NullValueHandling = NullValueHandling.Ignore)]
        [JsonPropertyName("path")]
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Path { get; set; }
    }

    public class UcpErrorResponse
    {
        [JsonProperty("ucp")]
        [JsonPropertyName("ucp")]
        public UcpEnvelope Ucp { get; set; } = new();

        [JsonProperty("messages")]
        [JsonPropertyName("messages")]
        public List<UcpMessage> Messages { get; set; } = new();

        [JsonProperty("continue_url", NullValueHandling = NullValueHandling.Ignore)]
        [JsonPropertyName("continue_url")]
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ContinueUrl { get; set; }
    }
}
