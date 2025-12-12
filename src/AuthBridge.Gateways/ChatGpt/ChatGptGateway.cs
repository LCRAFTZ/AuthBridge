using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AuthBridge.Core.Models;
using AuthBridge.Core.Services;
using AuthBridge.Security;

namespace AuthBridge.Gateways.ChatGpt;

public class ChatGptGateway(HttpClient httpClient, TokenStorage tokenStorage) : GatewayBase(httpClient)
{
    private readonly TokenStorage _tokenStorage = tokenStorage;
    private const string BaseUrl = "https://chat.openai.com/backend-api";
    private const string DefaultSessionId = "default";

    public override string ProviderName => "chatgpt";
    
    public override IReadOnlyList<string> SupportedModels { get; } =
    [
        "gpt-5.2",
        "gpt-4.1",
        "gpt-4",
        "gpt-4-turbo",
        "gpt-4o",
        "gpt-4o-mini",
        "gpt-3.5-turbo",
        "o1",
        "o1-pro",
        "o1-mini",
        "o3-mini",
        "gpt-4.5-preview"
    ];

    protected override Dictionary<string, string> ModelMapping { get; } = new()
    {
        ["claude-3-opus"] = "gpt-4",
        ["claude-3-sonnet"] = "gpt-4-turbo"
    };

    public override async Task<bool> ValidateCredentialsAsync(string accountId, CancellationToken cancellationToken = default)
    {
        var token = _tokenStorage.GetToken(accountId);
        if (token == null || string.IsNullOrEmpty(token.AccessToken))
            return false;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}/me");
            AddAuthHeaders(request, token.AccessToken);
            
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
        var token = _tokenStorage.GetToken(accountId);
        if (token == null)
            return CreateErrorResponse("Account not authenticated");

        try
        {
            var effectiveSessionId = sessionId ?? DefaultSessionId;
            var parentMessageId = conversationManager?.GetParentMessageId(accountId, effectiveSessionId);
            var conversationId = conversationManager?.GetConversationId(accountId, effectiveSessionId);
            
            var chatGptRequest = ConvertToChatGptRequest(request, parentMessageId, conversationId);

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/conversation");
            AddAuthHeaders(httpRequest, token.AccessToken);
            httpRequest.Content = new StringContent(JsonSerializer.Serialize(chatGptRequest, JsonOptions), Encoding.UTF8, "application/json");

            var response = await HttpClient.SendAsync(httpRequest, cancellationToken);
            var content = await response.Content.ReadAsStringAsync(cancellationToken);

            CheckForRateLimitOrError(response, content);

            if (!response.IsSuccessStatusCode)
                return CreateErrorResponse($"ChatGPT API error: {response.StatusCode}");

            var (parsedResponse, newConversationId, newMessageId) = ParseChatGptResponseWithIds(content, request.Model);
            
            if (conversationManager != null && !string.IsNullOrEmpty(newConversationId))
            {
                conversationManager.SetConversationId(accountId, effectiveSessionId, newConversationId);
                if (!string.IsNullOrEmpty(newMessageId))
                {
                    conversationManager.SetLastMessageId(accountId, effectiveSessionId, newMessageId);
                }
            }
            
            return parsedResponse;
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
        var token = _tokenStorage.GetToken(accountId);
        if (token == null)
            throw new InvalidOperationException("Account not authenticated");

        var effectiveSessionId = sessionId ?? DefaultSessionId;
        var parentMessageId = conversationManager?.GetParentMessageId(accountId, effectiveSessionId);
        var conversationId = conversationManager?.GetConversationId(accountId, effectiveSessionId);
        
        var chatGptRequest = ConvertToChatGptRequest(request, parentMessageId, conversationId);

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/conversation");
        AddAuthHeaders(httpRequest, token.AccessToken);
        httpRequest.Content = new StringContent(JsonSerializer.Serialize(chatGptRequest, JsonOptions), Encoding.UTF8, "application/json");

        var response = await HttpClient.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        
        if ((int)response.StatusCode == 429)
        {
            throw new GatewayException("Rate limited by ChatGPT", GatewayErrorType.RateLimited, 429);
        }
        
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized || response.StatusCode == System.Net.HttpStatusCode.Forbidden)
        {
            throw new GatewayException("Session expired", GatewayErrorType.SessionExpired, (int)response.StatusCode);
        }
        
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadAsStreamAsync(cancellationToken);
    }

    private static void AddAuthHeaders(HttpRequestMessage request, string accessToken)
    {
        request.Headers.Add("Authorization", $"Bearer {accessToken}");
        request.Headers.Add("Accept", "text/event-stream");
        request.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");
    }

    private ChatGptRequest ConvertToChatGptRequest(OpenAiRequest request, string? parentMessageId = null, string? conversationId = null)
    {
        var messages = request.Messages?.Select(m => new ChatGptMessage
        {
            Id = Guid.NewGuid().ToString(),
            Author = new ChatGptAuthor { Role = m.Role },
            Content = new ChatGptContent { ContentType = "text", Parts = new[] { m.Content } }
        }).ToList() ?? new List<ChatGptMessage>();

        return new ChatGptRequest
        {
            Action = "next",
            Messages = messages,
            ParentMessageId = parentMessageId ?? Guid.NewGuid().ToString(),
            ConversationId = conversationId,
            Model = MapModel(request.Model),
            TimezoneOffsetMin = -new DateTimeOffset(DateTime.Now).Offset.TotalMinutes
        };
    }

    private (OpenAiResponse response, string? conversationId, string? messageId) ParseChatGptResponseWithIds(string content, string model)
    {
        var lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var fullContent = new StringBuilder();
        string? conversationId = null;
        string? messageId = null;

        foreach (var line in lines)
        {
            if (line.StartsWith("data: ") && !line.Contains("[DONE]"))
            {
                var json = line[6..];
                try
                {
                    var evt = JsonSerializer.Deserialize<ChatGptStreamResponse>(json, JsonOptions);
                    var part = evt?.Message?.Content?.Parts?.FirstOrDefault();
                    if (!string.IsNullOrEmpty(part))
                        fullContent.Clear().Append(part);
                    
                    if (!string.IsNullOrEmpty(evt?.ConversationId))
                        conversationId = evt.ConversationId;
                    if (!string.IsNullOrEmpty(evt?.Message?.Id))
                        messageId = evt.Message.Id;
                }
                catch { }
            }
        }

        var response = new OpenAiResponse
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

        return (response, conversationId, messageId);
    }

    private static void CheckForRateLimitOrError(HttpResponseMessage response, string content)
    {
        var statusCode = (int)response.StatusCode;
        
        if (statusCode == 429)
        {
            throw new GatewayException("Rate limited by ChatGPT", GatewayErrorType.RateLimited, 429);
        }
        
        if (statusCode == 401 || statusCode == 403)
        {
            throw new GatewayException("Session expired or unauthorized", GatewayErrorType.SessionExpired, statusCode);
        }
        
        var lowerContent = content.ToLowerInvariant();
        if (lowerContent.Contains("rate_limit") || lowerContent.Contains("rate limit") || 
            lowerContent.Contains("too many requests") || lowerContent.Contains("ratelimit") ||
            lowerContent.Contains("usage_cap"))
        {
            throw new GatewayException("Rate limited by ChatGPT", GatewayErrorType.RateLimited, statusCode);
        }
    }

    private class ChatGptRequest
    {
        [JsonPropertyName("action")]
        public string Action { get; set; } = "next";
        
        [JsonPropertyName("messages")]
        public List<ChatGptMessage> Messages { get; set; } = new();
        
        [JsonPropertyName("parent_message_id")]
        public string ParentMessageId { get; set; } = "";
        
        [JsonPropertyName("conversation_id")]
        public string? ConversationId { get; set; }
        
        [JsonPropertyName("model")]
        public string Model { get; set; } = "";
        
        [JsonPropertyName("timezone_offset_min")]
        public double TimezoneOffsetMin { get; set; }
    }

    private class ChatGptMessage
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = "";
        
        [JsonPropertyName("author")]
        public ChatGptAuthor Author { get; set; } = new();
        
        [JsonPropertyName("content")]
        public ChatGptContent Content { get; set; } = new();
    }

    private class ChatGptAuthor
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = "";
    }

    private class ChatGptContent
    {
        [JsonPropertyName("content_type")]
        public string ContentType { get; set; } = "text";
        
        [JsonPropertyName("parts")]
        public string[] Parts { get; set; } = Array.Empty<string>();
    }

    private class ChatGptStreamResponse
    {
        [JsonPropertyName("message")]
        public ChatGptResponseMessage? Message { get; set; }
        
        [JsonPropertyName("conversation_id")]
        public string? ConversationId { get; set; }
    }

    private class ChatGptResponseMessage
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }
        
        [JsonPropertyName("content")]
        public ChatGptContent? Content { get; set; }
    }
}
