using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AuthBridge.Core.Models;
using AuthBridge.Core.Services;
using AuthBridge.Security;

namespace AuthBridge.Gateways.Claude;

public class ClaudeGateway(HttpClient httpClient, TokenStorage tokenStorage) : GatewayBase(httpClient)
{
    private readonly TokenStorage _tokenStorage = tokenStorage;
    private const string BaseUrl = "https://api.claude.ai/api";
    private const string DefaultSessionId = "default";

    public override string ProviderName => "claude";
    
    public override IReadOnlyList<string> SupportedModels { get; } =
    [
        "claude-sonnet-4.5",
        "claude-opus-4.1",
        "claude-haiku-4.5",
        "claude-3-opus-20240229",
        "claude-3-sonnet-20240229",
        "claude-3-haiku-20240307",
        "claude-3-5-sonnet-20241022",
        "claude-3-5-haiku-20241022",
        "claude-3-7-sonnet-20250219"
    ];

    protected override Dictionary<string, string> ModelMapping { get; } = new()
    {
        ["gpt-4"] = "claude-3-opus-20240229",
        ["gpt-4-turbo"] = "claude-3-5-sonnet-20241022",
        ["gpt-3.5-turbo"] = "claude-3-haiku-20240307"
    };

    public override async Task<bool> ValidateCredentialsAsync(string accountId, CancellationToken cancellationToken = default)
    {
        var cookies = _tokenStorage.GetCookies(accountId);
        if (cookies == null || !cookies.ContainsKey("sessionKey"))
            return false;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}/organizations");
            AddAuthHeaders(request, cookies);
            
            var response = await HttpClient.SendAsync(request, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public override async Task<OpenAiResponse> ChatCompletionAsync(OpenAiRequest request, string accountId, string? sessionId = null, ConversationManager? conversationManager = null, CancellationToken cancellationToken = default)
    {
        var cookies = _tokenStorage.GetCookies(accountId);
        if (cookies == null)
            return CreateErrorResponse("Account not authenticated");

        try
        {
            var effectiveSessionId = sessionId ?? DefaultSessionId;
            var claudeRequest = ConvertToClaudeRequest(request);
            var orgId = await GetOrganizationIdAsync(cookies, cancellationToken);
            
            var conversationId = conversationManager?.GetConversationId(accountId, effectiveSessionId);
            if (string.IsNullOrEmpty(conversationId))
            {
                conversationId = await CreateConversationAsync(cookies, orgId, cancellationToken);
                conversationManager?.SetConversationId(accountId, effectiveSessionId, conversationId);
            }

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/organizations/{orgId}/chat_conversations/{conversationId}/completion");
            AddAuthHeaders(httpRequest, cookies);
            httpRequest.Content = new StringContent(JsonSerializer.Serialize(claudeRequest, JsonOptions), Encoding.UTF8, "application/json");

            var response = await HttpClient.SendAsync(httpRequest, cancellationToken);
            var content = await response.Content.ReadAsStringAsync(cancellationToken);

            CheckForRateLimitOrError(response, content);

            if (!response.IsSuccessStatusCode)
                return CreateErrorResponse($"Claude API error: {response.StatusCode}");

            return ParseClaudeResponse(content, request.Model);
        }
        catch (GatewayException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return CreateErrorResponse($"Request failed: {ex.Message}");
        }
    }

    public override async Task<Stream> ChatCompletionStreamAsync(OpenAiRequest request, string accountId, string? sessionId = null, ConversationManager? conversationManager = null, CancellationToken cancellationToken = default)
    {
        var cookies = _tokenStorage.GetCookies(accountId);
        if (cookies == null)
            throw new InvalidOperationException("Account not authenticated");

        var effectiveSessionId = sessionId ?? DefaultSessionId;
        var claudeRequest = ConvertToClaudeRequest(request);
        claudeRequest.Stream = true;
        
        var orgId = await GetOrganizationIdAsync(cookies, cancellationToken);
        
        var conversationId = conversationManager?.GetConversationId(accountId, effectiveSessionId);
        if (string.IsNullOrEmpty(conversationId))
        {
            conversationId = await CreateConversationAsync(cookies, orgId, cancellationToken);
            conversationManager?.SetConversationId(accountId, effectiveSessionId, conversationId);
        }

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/organizations/{orgId}/chat_conversations/{conversationId}/completion");
        AddAuthHeaders(httpRequest, cookies);
        httpRequest.Content = new StringContent(JsonSerializer.Serialize(claudeRequest, JsonOptions), Encoding.UTF8, "application/json");

        var response = await HttpClient.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        
        if ((int)response.StatusCode == 429)
        {
            throw new GatewayException("Rate limited by Claude", GatewayErrorType.RateLimited, 429);
        }
        
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized || response.StatusCode == System.Net.HttpStatusCode.Forbidden)
        {
            throw new GatewayException("Session expired", GatewayErrorType.SessionExpired, (int)response.StatusCode);
        }
        
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadAsStreamAsync(cancellationToken);
    }

    private static void AddAuthHeaders(HttpRequestMessage request, Dictionary<string, string> cookies)
    {
        var cookieString = string.Join("; ", cookies.Select(c => $"{c.Key}={c.Value}"));
        request.Headers.Add("Cookie", cookieString);
        request.Headers.Add("Accept", "application/json");
        request.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");
    }

    private async Task<string> GetOrganizationIdAsync(Dictionary<string, string> cookies, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}/organizations");
        AddAuthHeaders(request, cookies);
        
        var response = await HttpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        
        var orgs = JsonSerializer.Deserialize<List<ClaudeOrganization>>(content, JsonOptions);
        return orgs?.FirstOrDefault()?.Uuid ?? throw new InvalidOperationException("No organization found");
    }

    private async Task<string> CreateConversationAsync(Dictionary<string, string> cookies, string orgId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/organizations/{orgId}/chat_conversations");
        AddAuthHeaders(request, cookies);
        request.Content = new StringContent("{\"name\":\"\",\"uuid\":\"" + Guid.NewGuid() + "\"}", Encoding.UTF8, "application/json");
        
        var response = await HttpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        
        var conv = JsonSerializer.Deserialize<ClaudeConversation>(content, JsonOptions);
        return conv?.Uuid ?? throw new InvalidOperationException("Failed to create conversation");
    }

    private ClaudeRequest ConvertToClaudeRequest(OpenAiRequest request)
    {
        var prompt = request.Messages != null
            ? string.Join("\n\n", request.Messages.Select(m => $"{m.Role}: {m.Content}"))
            : request.Prompt ?? "";

        return new ClaudeRequest
        {
            Prompt = prompt,
            Model = MapModel(request.Model),
            MaxTokensToSample = request.MaxTokens ?? 4096,
            StopSequences = request.Stop
        };
    }

    private OpenAiResponse ParseClaudeResponse(string content, string model)
    {
        var lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var fullContent = new StringBuilder();

        foreach (var line in lines)
        {
            if (line.StartsWith("data: "))
            {
                var json = line[6..];
                try
                {
                    var evt = JsonSerializer.Deserialize<ClaudeStreamEvent>(json, JsonOptions);
                    if (evt?.Completion != null)
                        fullContent.Append(evt.Completion);
                }
                catch { }
            }
        }

        return new OpenAiResponse
        {
            Id = $"chatcmpl-{Guid.NewGuid():N}",
            Object = "chat.completion",
            Created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Model = model,
            Choices =
            [
                new()
                {
                    Index = 0,
                    Message = new ChatMessage { Role = "assistant", Content = fullContent.ToString() },
                    FinishReason = "stop"
                }
            ]
        };
    }

    private static void CheckForRateLimitOrError(HttpResponseMessage response, string content)
    {
        var statusCode = (int)response.StatusCode;
        
        if (statusCode == 429)
        {
            throw new GatewayException("Rate limited by Claude", GatewayErrorType.RateLimited, 429);
        }
        
        if (statusCode == 401 || statusCode == 403)
        {
            throw new GatewayException("Session expired or unauthorized", GatewayErrorType.SessionExpired, statusCode);
        }
        
        var lowerContent = content.ToLowerInvariant();
        if (lowerContent.Contains("rate_limit") || lowerContent.Contains("rate limit") || 
            lowerContent.Contains("too many requests") || lowerContent.Contains("ratelimit"))
        {
            throw new GatewayException("Rate limited by Claude", GatewayErrorType.RateLimited, statusCode);
        }
    }

    private class ClaudeRequest
    {
        [JsonPropertyName("prompt")]
        public string Prompt { get; set; } = "";
        
        [JsonPropertyName("model")]
        public string Model { get; set; } = "";
        
        [JsonPropertyName("max_tokens_to_sample")]
        public int MaxTokensToSample { get; set; } = 4096;
        
        [JsonPropertyName("stop_sequences")]
        public List<string>? StopSequences { get; set; }
        
        [JsonPropertyName("stream")]
        public bool Stream { get; set; }
    }

    private class ClaudeOrganization
    {
        [JsonPropertyName("uuid")]
        public string Uuid { get; set; } = "";
    }

    private class ClaudeConversation
    {
        [JsonPropertyName("uuid")]
        public string Uuid { get; set; } = "";
    }

    private class ClaudeStreamEvent
    {
        [JsonPropertyName("completion")]
        public string? Completion { get; set; }
    }
}
