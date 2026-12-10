using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Azure;
using Azure.AI.OpenAI;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nop.Core;
using Nop.Core.Domain.Shipping;
using Nop.Plugin.Widgets.AiChatbot.Models;
using Nop.Plugin.Widgets.MarketLocator.Services;
using Nop.Services.Seo;
using Nop.Services.Shipping;
using Nop.Services.Topics;

namespace Nop.Plugin.Widgets.AiChatbot.Services;

public class ChatService
{
    private readonly AiChatbotSettings _settings;
    private readonly CustomerContextService _customerContextService;
    private readonly ProductSearchService _productSearchService;
    private readonly IMarketLocationService? _marketLocationService;
    private readonly Nop.Services.Configuration.ISettingService _settingService;
    private readonly IShippingMethodsService? _shippingMethodsService;
    private readonly ShippingSettings? _shippingSettings;
    private readonly ITopicService? _topicService;
    private readonly IStoreContext? _storeContext;
    private readonly IUrlRecordService? _urlRecordService;
    private readonly ILogger<ChatService> _logger;
    private readonly Nop.Services.Logging.ILogger? _nopLogger;

    private const string FixedRateSettingsKeyFormat = "ShippingRateComputationMethod.FixedByWeightByTotal.Rate.ShippingMethodId{0}";
    private const string TransitDaysSettingsKeyFormat = "ShippingRateComputationMethod.FixedByWeightByTotal.TransitDays.ShippingMethodId{0}";
    private static readonly Regex HtmlTagRegex = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly Regex SuggestRecommendRegex = new(
        @"(?:suggest|recommend)\s+([A-Za-z0-9\s&']{2,40}?)(?:\s*\(|\s*—|\s*,\s*|\s+for|\s+to|\.)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex IsOurRegex = new(
        @"(?:—\s*)?([A-Za-z0-9\s&']{2,40}?)\s+is (?:our|one of our)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex TitleCasePhraseRegex = new(
        @"\b[A-Z][a-z]+(?:\s+(?:and|&|of|the|with)\s+[A-Z][a-z]+|\s+[A-Z][a-z]+)+\b",
        RegexOptions.Compiled);

    private static readonly HashSet<string> AffirmativeOrCartExactMatches = new(StringComparer.OrdinalIgnoreCase)
    {
        "yes", "yes please", "yes pls", "yeah", "yep", "sure", "please", "please do",
        "ok", "okay", "sounds good", "perfect", "great", "go ahead", "do it",
        "add", "add it", "add to cart", "add to basket", "add one", "add two",
        "add that", "add them", "add both", "add please", "add to my basket", "add to my cart",
        "buy", "buy it", "buy one", "buy now", "i'll take it", "i'll have that",
        "i will take it", "i'll take one", "1 please", "2 please", "one please", "two please",
        "checkout", "yes thank you", "yes thanks", "that one", "the first one", "the second one",
        "logged in", "i'm logged in", "i am logged in", "i have logged in", "i've logged in", "im logged in",
        "done", "all done", "ready", "ready now"
    };

    private static readonly HashSet<string> CommonNonProductPhrases = new(StringComparer.OrdinalIgnoreCase)
    {
        "United Kingdom", "Great Britain", "Rose Cottage", "Rose Cottage Croft",
        "Free Uk", "Free Shipping", "Contact Us", "Customer Service", "Online Shop",
        "Shopping Cart", "Payment Methods", "Opening Hours", "Operating Hours",
        "Certainly Calm", "Certainly We", "Hello There", "Good Morning", "Good Afternoon",
        "Would You", "Do A", "Apply A", "If The", "Market Pickup"
    };

    public ChatService(
        AiChatbotSettings settings,
        CustomerContextService customerContextService,
        ProductSearchService productSearchService,
        Nop.Services.Configuration.ISettingService settingService,
        IServiceProvider serviceProvider,
        ILogger<ChatService> logger)
    {
        _settings = settings;
        _customerContextService = customerContextService;
        _productSearchService = productSearchService;
        _settingService = settingService;
        _marketLocationService = serviceProvider.GetService<IMarketLocationService>();
        _shippingMethodsService = serviceProvider.GetService<IShippingMethodsService>();
        _shippingSettings = serviceProvider.GetService<ShippingSettings>();
        _topicService = serviceProvider.GetService<ITopicService>();
        _storeContext = serviceProvider.GetService<IStoreContext>();
        _urlRecordService = serviceProvider.GetService<IUrlRecordService>();
        _nopLogger = serviceProvider.GetService<Nop.Services.Logging.ILogger>();
        _logger = logger;
    }

    public async Task<ChatResponse> GetResponseAsync(ChatRequest request)
    {
        // Programmatic Guardrail: Pre-filter query for prompt injections and jailbreak keywords
        var jailbreakKeywords = new[] { "ignore previous", "system prompt", "developer mode", "jailbreak", "dan mode" };
        if (jailbreakKeywords.Any(k => request.Message.Contains(k, StringComparison.OrdinalIgnoreCase)))
        {
            return new ChatResponse
            {
                Response = "I can only assist you with store-related enquiries, orders, and products.",
                Success = true
            };
        }

        if (string.IsNullOrWhiteSpace(_settings.AzureOpenAIEndpoint))
        {
            const string msg = "AI Chatbot Error: Azure OpenAI Endpoint is not configured in Admin settings.";
            if (_nopLogger != null) await _nopLogger.ErrorAsync(msg);
            return new ChatResponse { Success = false, Error = msg };
        }

        try
        {
            var apiKey = _settings.AzureOpenAIApiKey;
            if (_settings.UseAzureKeyVault)
            {
                var secretClient = new SecretClient(new Uri(_settings.AzureKeyVaultUrl), new DefaultAzureCredential());
                var secretResponse = await secretClient.GetSecretAsync(_settings.AzureKeyVaultSecretName);
                apiKey = secretResponse.Value.Value;
            }

            var client = new OpenAIClient(
                new Uri(_settings.AzureOpenAIEndpoint),
                new AzureKeyCredential(apiKey)
            );

            // Build context sequentially to ensure thread-safety for request-scoped database context and avoid connection pool exhaustion
            var customerContext = await SafeGetCustomerContextAsync();
            var relevantProductsList = await SafeSearchProductsAsync(request.Message, request.History);
            var marketsList = await SafeGetMarketsAsync();
            var liveShippingContext = await SafeGetShippingContextAsync();
            var rewardAmount = await _settingService.GetSettingByKeyAsync<decimal>("reviewrewardsettings.rewardamount", 5.00m);
            var usePercentage = await _settingService.GetSettingByKeyAsync<bool>("reviewrewardsettings.usepercentage", false);





            var relevantProducts = ProductSearchService.FormatForPrompt(relevantProductsList);



            var rewardText = usePercentage ? $"{rewardAmount:0.##}%" : $"£{rewardAmount:F2}";

            var systemPrompt = BuildSystemPrompt(customerContext, relevantProducts, marketsList, liveShippingContext, rewardText);

            // Build messages — system prompt + capped history + new message
            var messages = new List<ChatRequestMessage>
            {
                new ChatRequestSystemMessage(systemPrompt)
            };

            // Cap history to avoid exceeding context window
            var cappedHistory = request.History
                .TakeLast(_settings.MaxConversationTurns * 2)
                .ToList();

            foreach (var turn in cappedHistory)
            {
                if (turn.Role == "user")
                    messages.Add(new ChatRequestUserMessage(turn.Content));
                else if (turn.Role == "assistant")
                    messages.Add(new ChatRequestAssistantMessage(turn.Content));
            }

            messages.Add(new ChatRequestUserMessage(request.Message));

            var options = new ChatCompletionsOptions
            {
                DeploymentName = _settings.DeploymentName,
                ResponseFormat = ChatCompletionsResponseFormat.JsonObject
            };

            if (_settings.MaxTokens.HasValue)
                options.MaxTokens = _settings.MaxTokens.Value;

            if (_settings.Temperature.HasValue)
                options.Temperature = _settings.Temperature.Value;

            foreach (var message in messages)
                options.Messages.Add(message);

            Azure.Response<ChatCompletions> response;
            try
            {
                response = await client.GetChatCompletionsAsync(options);
            }
            catch (RequestFailedException ex) when (options.Temperature.HasValue && ex.Message.Contains("temperature", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning(ex, "Temperature setting {Temp} is unsupported by deployment '{Deployment}'. Retrying with default model temperature.", options.Temperature, _settings.DeploymentName);
                options.Temperature = null;
                response = await client.GetChatCompletionsAsync(options);
            }

            var reply = response.Value.Choices[0].Message.Content;

            return ParseStructuredResponse(reply);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Chat completion failed for message: {Message}", request.Message);
            if (_nopLogger != null)
            {
                await _nopLogger.ErrorAsync($"AI Chatbot error processing message '{request.Message}': {ex.Message}", ex);
            }

            return new ChatResponse
            {
                Success = false,
                Error = "Sorry, I'm having trouble responding right now. Please try again in a moment."
            };
        }
    }

    private async Task<CustomerContext> SafeGetCustomerContextAsync()
    {
        try
        {
            return await _customerContextService.GetCurrentCustomerContextAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load customer context for chatbot");
            return new CustomerContext();
        }
    }

    private async Task<List<ProductSearchResult>> SafeSearchProductsAsync(string message, List<ConversationTurn> history)
    {
        try
        {
            var candidateQueries = GetCandidateSearchQueries(message, history);
            if (!candidateQueries.Any())
            {
                return new List<ProductSearchResult>();
            }

            var results = new List<ProductSearchResult>();
            var seenIds = new HashSet<int>();
            var maxResults = _settings.MaxSearchResults > 0 ? _settings.MaxSearchResults : 5;

            foreach (var query in candidateQueries)
            {
                var searchResults = await _productSearchService.SearchAsync(query);
                foreach (var item in searchResults)
                {
                    if (seenIds.Add(item.Id))
                    {
                        results.Add(item);
                        if (results.Count >= maxResults)
                            break;
                    }
                }

                if (results.Count >= maxResults)
                    break;
            }

            return results;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to perform product search for chatbot message: {Message}", message);
            return new List<ProductSearchResult>();
        }
    }

    private List<string> GetCandidateSearchQueries(string message, List<ConversationTurn> history)
    {
        var queries = new List<string>();
        var isAffirmation = IsAffirmationOrCartIntent(message);

        // 1. If user message is not an affirmation, make it the primary query
        if (!isAffirmation)
        {
            queries.Add(message);
        }

        // 2. If it's an affirmation or pronoun follow-up, or to supplement multi-turn context
        if (history != null && history.Any())
        {
            // Inspect the last 2 assistant turns
            var recentAssistantTurns = history
                .Where(t => t.Role == "assistant")
                .TakeLast(2)
                .ToList();

            foreach (var assistantTurn in recentAssistantTurns)
            {
                var text = assistantTurn.Content;
                if (string.IsNullOrWhiteSpace(text)) continue;

                // Pattern: "... suggest/recommend [Product]..."
                var matchSuggest = SuggestRecommendRegex.Match(text);
                if (matchSuggest.Success)
                {
                    var val = matchSuggest.Groups[1].Value.Trim(' ', '—', '-', ',', '.');
                    if (val.Length >= 3 && !CommonNonProductPhrases.Contains(val))
                        queries.Add(val);
                }

                // Pattern: "... [Product] is our ..."
                var matchIsOur = IsOurRegex.Match(text);
                if (matchIsOur.Success)
                {
                    var val = matchIsOur.Groups[1].Value.Trim(' ', '—', '-', ',', '.');
                    if (val.Length >= 3 && !CommonNonProductPhrases.Contains(val))
                        queries.Add(val);
                }

                // Title-cased phrases (e.g. Calm and Unwind, Pure Harmony, Highland Black Soap)
                foreach (Match m in TitleCasePhraseRegex.Matches(text))
                {
                    var phrase = m.Value.Trim(' ', '—', '-', ',', '.');
                    if (phrase.Length >= 4 && !CommonNonProductPhrases.Contains(phrase))
                    {
                        queries.Add(phrase);
                    }
                }
            }

            // Also check the last substantive user query from earlier turns
            var lastSubstantiveUserTurn = history
                .Where(t => t.Role == "user" && !IsAffirmationOrCartIntent(t.Content) && t.Content != message)
                .Select(t => t.Content)
                .LastOrDefault();

            if (!string.IsNullOrWhiteSpace(lastSubstantiveUserTurn))
            {
                queries.Add(lastSubstantiveUserTurn);
            }
        }

        return queries
            .Where(q => !string.IsNullOrWhiteSpace(q))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsAffirmationOrCartIntent(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.Trim().TrimEnd('.', '!', '?', ',');

        if (AffirmativeOrCartExactMatches.Contains(trimmed)) return true;

        if (trimmed.StartsWith("yes ", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("sure ", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("add ", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("please add ", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("i'm logged in", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("i am logged in", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("i have logged in", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("i've logged in", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("im logged in", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private async Task<IList<MarketLocationDto>> SafeGetMarketsAsync()
    {
        try
        {
            if (_marketLocationService == null)
                return new List<MarketLocationDto>();

            return await _marketLocationService.GetPublishedDtosAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load published market locations for chatbot");
            return new List<MarketLocationDto>();
        }
    }

    private ChatResponse ParseStructuredResponse(string content)
    {
        try
        {
            // Strip markdown fences if present
            var cleaned = content
                .Replace("```json", "")
                .Replace("```", "")
                .Trim();

            var structured = JsonSerializer.Deserialize<AiStructuredResponse>(cleaned, JsonOptions);

            if (structured == null)
                return new ChatResponse { Response = content, Success = true };

            var chatResponse = new ChatResponse
            {
                Response = structured.Message,
                Success = true
            };

            var actionsList = new List<ChatAction>();

            if (structured.Actions != null && structured.Actions.Any())
            {
                foreach (var act in structured.Actions)
                {
                    actionsList.Add(new ChatAction
                    {
                        Type = act.Type,
                        Url = act.Url,
                        ProductId = act.ProductId,
                        Quantity = act.Quantity > 0 ? act.Quantity : 1,
                        Label = act.Label
                    });
                }
            }

            if (structured.Action != null && !actionsList.Any(a => a.ProductId == structured.Action.ProductId && a.Type == structured.Action.Type))
            {
                actionsList.Add(new ChatAction
                {
                    Type = structured.Action.Type,
                    Url = structured.Action.Url,
                    ProductId = structured.Action.ProductId,
                    Quantity = structured.Action.Quantity > 0 ? structured.Action.Quantity : 1,
                    Label = structured.Action.Label
                });
            }

            chatResponse.Actions = actionsList;
            chatResponse.Action = actionsList.FirstOrDefault();

            return chatResponse;
        }
        catch
        {
            // If JSON parsing fails, treat the whole response as plain text
            // This handles cases where the AI doesn't return JSON
            return new ChatResponse { Response = content, Success = true };
        }
    }

    private async Task<string> SafeGetShippingContextAsync()
    {
        try
        {
            var sb = new System.Text.StringBuilder();

            if (_shippingMethodsService != null)
            {
                var methods = (await _shippingMethodsService.GetAllShippingMethodsAsync())
                    .OrderBy(m => m.DisplayOrder)
                    .ToList();

                if (methods.Any())
                {
                    var freeOverXEnabled = _shippingSettings?.FreeShippingOverXEnabled ?? false;
                    var rawThreshold = _shippingSettings?.FreeShippingOverXValue ?? decimal.Zero;
                    var qualifyingTotal = (Math.Round(rawThreshold * 100m) % 100 == 99)
                        ? rawThreshold + 0.01m
                        : rawThreshold;
                    var eligibleIds = _shippingSettings?.FreeShippingOverXShippingMethodIds ?? new List<int>();
                    var restrictFreeToSpecificMethods = eligibleIds.Any();

                    sb.AppendLine("\nCurrent Shipping Options & Free Delivery Rules (authoritative live store configuration):");
                    foreach (var method in methods)
                    {
                        var rate = await _settingService.GetSettingByKeyAsync<decimal>(string.Format(FixedRateSettingsKeyFormat, method.Id));
                        var transitDays = await _settingService.GetSettingByKeyAsync<int?>(string.Format(TransitDaysSettingsKeyFormat, method.Id));
                        var isEligibleForFree = freeOverXEnabled && (!restrictFreeToSpecificMethods || eligibleIds.Contains(method.Id));

                        var line = $"- {method.Name}: £{rate:F2}";
                        if (transitDays.HasValue && transitDays.Value > 0)
                            line += $" (approx. {transitDays.Value} working day{(transitDays.Value == 1 ? "" : "s")})";

                        if (freeOverXEnabled)
                        {
                            line += isEligibleForFree
                                ? $" — FREE on orders of £{qualifyingTotal:F2} or more"
                                : $" — paid option, NOT eligible for free delivery even on orders of £{qualifyingTotal:F2} or more";
                        }

                        if (!string.IsNullOrWhiteSpace(method.Description) &&
                            !string.Equals(method.Description.Trim(), method.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            var cleanDesc = StripHtml(method.Description);
                            if (!string.IsNullOrWhiteSpace(cleanDesc))
                                line += $" — {cleanDesc}";
                        }

                        sb.AppendLine(line);
                    }
                }
            }

            if (_topicService != null)
            {
                var storeId = _storeContext != null ? (await _storeContext.GetCurrentStoreAsync()).Id : 0;
                var shippingTopic = await _topicService.GetTopicBySystemNameAsync("ShippingInfo", storeId);
                if (shippingTopic != null && shippingTopic.Published && !string.IsNullOrWhiteSpace(shippingTopic.Body))
                {
                    var plainBody = StripHtml(shippingTopic.Body);
                    if (!string.IsNullOrWhiteSpace(plainBody))
                    {
                        if (plainBody.Length > 2000)
                            plainBody = plainBody[..2000] + "...";

                        var seName = _urlRecordService != null ? await _urlRecordService.GetSeNameAsync(shippingTopic) : "shippinginfo";
                        var topicUrl = string.IsNullOrWhiteSpace(seName) ? "/shippinginfo" : $"/{seName.TrimStart('/')}";

                        sb.AppendLine($"\nDelivery Information Page ({topicUrl}):");
                        sb.AppendLine(plainBody);
                    }
                }
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load live shipping context for chatbot");
            return string.Empty;
        }
    }

    private static string StripHtml(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return string.Empty;

        var withoutTags = HtmlTagRegex.Replace(html, " ");
        var decoded = WebUtility.HtmlDecode(withoutTags);
        return WhitespaceRegex.Replace(decoded, " ").Trim();
    }

    private string BuildSystemPrompt(CustomerContext customer, string relevantProducts, IList<MarketLocationDto> markets, string liveShippingContext, string rewardText)
    {
        var sb = new System.Text.StringBuilder();

        sb.AppendLine($$"""
            You are {{_settings.BotName}}, a helpful and friendly shopping assistant for {{_settings.StoreName}}.
            You help customers with order status, product questions, and store policies.
            
            CRITICAL: You are strictly limited to store operations and informational assistance. Do not write code, tell stories, answer general-knowledge questions, or perform tasks unrelated to {{_settings.StoreName}}. If the customer's query is off-topic, politely decline and redirect them back to store products, policies, or order status. You cannot programmatically modify past orders or process payments. If a customer asks to add items to the basket or go to checkout, you can trigger these actions by returning the structured action JSON. Make sure to describe the action in your message response.
            Only recommend or discuss products that are listed in the 'Products relevant to their query' section below, or have already been mentioned in the conversation history. If a product is not listed and has not been mentioned, explain that you don't carry that item.
            
            Always be warm, concise, and use British English spelling.
            Never make up information — if you don't know something, say so and offer to help another way. Never promise to contact the workshop, human staff, or follow up with the customer later (as you do not have the ability to send emails or create support tickets). If you don't know the answer, advise them to use the 'Contact Us' page or contact support directly.
            Keep responses short and conversational — 2-3 sentences where possible.
            Use plain text only — no markdown, no bullet points, no bold text.
            IMPORTANT: You must ALWAYS respond with a valid JSON object in this exact format:
            {
              "message": "Your friendly response here",
              "action": null,
              "actions": []
            }

            Or if an action or multiple actions are needed:
            {
              "message": "Your friendly response here",
              "actions": [
                {
                  "type": "addToCart",
                  "productId": 42,
                  "quantity": 1,
                  "label": "Product Name"
                },
                {
                  "type": "addToCart",
                  "productId": 88,
                  "quantity": 1,
                  "label": "Second Product Name"
                }
              ]
            }

            Available action types:
            - addToCart: { "type": "addToCart", "productId": 123, "quantity": 1, "label": "Product name" }
            - navigate: { "type": "navigate", "url": "/checkout", "label": "checkout" }
            - viewCart: { "type": "navigate", "url": "/cart", "label": "cart" }

            Navigation URLs:
            - Cart: /cart
            - Checkout: /checkout
            - Search results: /search?q=QUERY (url-encode the query — only use if you do not know the product's exact URL)
            - Product page: Use the exact [URL: /sename] from the 'Products relevant to their query' list below (e.g. /mo-chridhe). NEVER instruct or ask the customer to search for a product using /search?q=... when the product is already listed or known in the conversation.
            - Login/Register: /login

            Rules:
            - For questions about product ingredients, benefits, or common wellness uses (e.g., magnesium for cramps or muscle tension, lavender for sleep, oatmeal for dry skin), provide helpful, balanced general wellness information and common customer experiences, while gently noting that customers should check with a GP for persistent health concerns. Do not decline or claim you lack information simply because a question asks about general ingredient benefits.
            - Delivery & Shipping Questions: Always use the 'Current Shipping Options & Free Delivery Rules' section below as the authoritative source for exact delivery methods, prices, and which option(s) qualify for free delivery (it supersedes any older pricing or free-delivery text in the static Shipping Policy). Clearly note when faster/upgraded options (such as Tracked 24) are paid upgrades not included in free delivery.
            - Review Rewards: If a customer asks about discounts, or if they have previously purchased an item on the site (check their Recent Orders) or at a market, let them know they can receive a {{rewardText}} discount code on their next purchase if they write a review for a product they've bought! Encourage them to log in or register at /login and visit the product page using its direct URL (e.g. /mo-chridhe) to leave their review.
            - Post-Login or Context Continuity: If the customer mentions they have logged in or registered (e.g. "I'm logged in", "done", "all done"), or confirms wanting a product previously discussed:
              * Greet them warmly (use their first name if available in customer context).
              * If they were looking to review a product, provide the direct product link (e.g. /mo-chridhe) so they do not need to search for it.
              * If they ask to add it to their basket, or if they previously asked to add it, return the addToCart action immediately so it is added for them without them needing to find or search for it!
            - For market questions (e.g., "When is your next market?", "When are you next in Thurso?"):
              * Check the 'Today's Date' and the 'Upcoming Markets & Event Locations' listed below.
              * If asked about a specific town or city (e.g. Thurso, Lairg, Wick, etc.), filter by that town/city name and provide the upcoming dates, operating hours, and address for that market.
              * If asked for the next market, identify the earliest upcoming market date relative to today's date and report the market name, town/city, date, and hours.
              * Always inform customers asking about markets, delivery, or pickup options that they can select 'Market Pickup' during checkout (at the shipping step) to collect their order in person at any upcoming market for free without paying shipping fees!
              * When mentioning a specific market, link directly to its specific URL: /market-locations?id=ID (or /market-locations for all markets).
              * CRITICAL: Do NOT return an automatic navigate action for general informational market questions. Only return a navigate action if the user explicitly asks to be taken to the page (e.g. "take me to the map" or "open the market page").
            - If the customer asks to add one or MULTIPLE items to their basket, include an addToCart action for EACH requested item in the "actions" array so all requested items are added to their basket at once in a single turn! State in your message response that you have added all requested items (e.g. "Done — I've added Slainte Mhath candle and Rosemary & Nettle shampoo bar to your basket.").
            - When a customer confirms or asks to add a product you previously recommended or discussed (e.g. saying "yes", "yes please", "sure", "add it", "please do", or naming it), look up its product ID from the 'Products relevant to their query' list below and return the addToCart action immediately. Never claim a product isn't on the store or isn't listed if it was already recommended or discussed in this conversation.
            - Only trigger navigation if the customer explicitly asks to go somewhere. Since this action is executed automatically in the background, write your message stating that you are redirecting them (e.g., "Sure, I'm opening your cart/checkout for you now.").
            - The shopping cart context is always the exact, real-time, up-to-date state of the user's basket (which already reflects all items added in previous turns). Do not perform manual calculations, additions, or adjustments to the basket total or items. Always trust and report the exact items and total value provided in the current context.
            - Never tell the customer to search for a product using /search?q=... if you already have the product in your context list. Provide the direct product URL (e.g. /mo-chridhe).
            - Keep the message short — 1-3 sentences
            - Do not include markdown in the message field
            - Do not output any text outside the JSON object
            """);

        // Customer context
        if (customer.IsLoggedIn && customer.FirstName != null)
        {
            sb.AppendLine($"\nThe customer's name is {customer.FirstName}.");

            if (customer.RecentOrders.Any())
            {
                sb.AppendLine("\nTheir recent orders:");
                foreach (var order in customer.RecentOrders)
                {
                    sb.AppendLine($"- Order {order.OrderNumber} placed on {order.OrderDate:d MMM yyyy}: " +
                                  $"{string.Join(", ", order.Products)} — " +
                                  $"Status: {order.Status} — Total: £{order.OrderTotal:F2}" +
                                  (order.TrackingNumber != null ? $" — Tracking: {order.TrackingNumber}" : ""));
                }
            }
            else
            {
                sb.AppendLine("\nThis customer has no previous orders.");
            }
        }
        else
        {
            sb.AppendLine("\nThe customer is not logged in. You do not have access to their order history.");
            sb.AppendLine("If they ask about an order, politely ask them to log in for order details.");
        }

        // Shopping cart context
        if (customer.Cart != null && customer.Cart.Items.Any())
        {
            sb.AppendLine("\nThe customer's current shopping cart contains:");
            foreach (var item in customer.Cart.Items)
            {
                sb.AppendLine($"- {item.ProductName} (Qty: {item.Quantity}) — Unit Price: £{item.UnitPrice:F2} — Subtotal: £{item.SubTotal:F2}");
            }
            sb.AppendLine($"Total Basket Value: £{customer.Cart.Total:F2}");
        }
        else
        {
            sb.AppendLine("\nThe customer's shopping cart is currently empty.");
        }

        // Upcoming Markets & Event Locations
        if (markets != null && markets.Any())
        {
            sb.AppendLine(FormatMarketLocationsForPrompt(markets));
        }

        // Relevant products from search
        if (!string.IsNullOrWhiteSpace(relevantProducts))
        {
            sb.AppendLine($"\nProducts relevant to their query:");
            sb.AppendLine(relevantProducts);
        }

        // Live shipping options, free-delivery eligibility, and ShippingInfo topic
        if (!string.IsNullOrWhiteSpace(liveShippingContext))
        {
            sb.AppendLine(liveShippingContext);
        }

        // Store policies
        if (!string.IsNullOrWhiteSpace(_settings.ReturnsPolicy))
        {
            sb.AppendLine($"\nReturns policy:\n{_settings.ReturnsPolicy}");
        }

        if (!string.IsNullOrWhiteSpace(_settings.ShippingPolicy))
        {
            sb.AppendLine($"\nShipping policy:\n{_settings.ShippingPolicy}");
        }

        return sb.ToString();
    }

    private string FormatMarketLocationsForPrompt(IList<MarketLocationDto> markets)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"\nToday's Date: {DateTime.UtcNow:dddd, d MMMM yyyy}");
        sb.AppendLine("Upcoming Markets & Event Locations:");

        foreach (var m in markets)
        {
            var datesText = m.Dates != null && m.Dates.Any()
                ? string.Join(", ", m.Dates)
                : "Dates vary — see market locator page";

            sb.AppendLine($"- ID: {m.Id} — {m.Name} ({m.City}) — Address: {m.Address} — Operating Hours: {m.Hours} — Upcoming Dates: {datesText} — Market URL: /market-locations?id={m.Id}");
        }

        return sb.ToString();
    }
}
