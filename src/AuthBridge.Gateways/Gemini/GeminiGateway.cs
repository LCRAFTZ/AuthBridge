using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AuthBridge.Core.Models;
using AuthBridge.Core.Services;
using AuthBridge.Security;

namespace AuthBridge.Gateways.Gemini;

public class GeminiGateway(HttpClient httpClient, TokenStorage tokenStorage) : GatewayBase(httpClient)
{
    private readonly TokenStorage _tokenStorage = tokenStorage;
    private const string ApiBase = "https://generativelanguage.googleapis.com/v1beta";

    public override string ProviderName => "gemini";
    
    public override IReadOnlyList<string> SupportedModels { get; } =
    [
        "gemini-3.0",
        "gemini-3-pro",
        "gemini-2.5-pro",
        "gemini-1.5-pro",
        "gemini-1.5-flash",
        "gemini-2.0-flash",
        "gemini-2.0-flash-lite",
        "gemini-2.0-pro-exp",
        "gemini-2.0-flash-thinking-exp"
    ];

    protected override Dictionary<string, string> ModelMapping { get; } = new()
    {
        ["gemini-pro"] = "gemini-1.5-pro",
        ["gemini-3.0"] = "gemini-2.5-pro",
        ["gemini-3-pro"] = "gemini-2.5-pro"
    };

    public override async Task<bool> ValidateCredentialsAsync(string accountId, CancellationToken cancellationToken = default)
    {
        var token = _tokenStorage.GetToken(accountId);
        if (token == null || string.IsNullOrEmpty(token.AccessToken))
            return false;

        try
        {
            var url = $"{ApiBase}/models/{MapModel("gemini-1.5-pro")}?key={token.AccessToken}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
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
            var model = MapModel(request.Model);
            var contents = ConvertToGeminiContents(request);
            var payload = new GeminiGenerateContentRequest { Contents = contents };

            var url = $"{ApiBase}/models/{model}:generateContent?key={token.AccessToken}";
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, url);
            httpRequest.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json");

            var response = await HttpClient.SendAsync(httpRequest, cancellationToken);
            var content = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
                return CreateErrorResponse($"Gemini API error: {response.StatusCode}");

            var gemini = JsonSerializer.Deserialize<GeminiGenerateContentResponse>(content, JsonOptions);
            var text = gemini?.Candidates?.FirstOrDefault()?.Content?.Parts?.FirstOrDefault()?.Text ?? "";

            return new OpenAiResponse
            {
                Id = $"chatcmpl-{Guid.NewGuid():N}",
                Object = "chat.completion",
                Created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Model = request.Model,
                Choices =
                [
                    new Choice
                    {
                        Index = 0,
                        Message = new ChatMessage { Role = "assistant", Content = text },
                        FinishReason = "stop"
                    }
                ]
            };
        }
        catch (Exception ex)
        {
            return CreateErrorResponse($"Request failed: {ex.Message}");
        }
    }
    
    public override async Task<Stream> ChatCompletionStreamAsync(OpenAiRequest request, string accountId, string? sessionId = null, ConversationManager? conversationManager = null, CancellationToken cancellationToken = default)
    {
        var result = await ChatCompletionAsync(request, accountId, sessionId, conversationManager, cancellationToken);
        var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
        {
            var chunk = new
            {
                id = result.Id,
                @object = "chat.completion.chunk",
                created = result.Created,
                model = result.Model,
                choices = new[]
                {
                    new
                    {
                        index = 0,
                        delta = new { role = "assistant", content = result.Choices.FirstOrDefault()?.Message?.Content ?? "" }
                    }
                }
            };
            var line = $"data: {JsonSerializer.Serialize(chunk, JsonOptions)}\n\n";
            await writer.WriteAsync(line);
            await writer.WriteAsync("data: [DONE]\n\n");
            await writer.FlushAsync(cancellationToken);
        }
        stream.Position = 0;
        return stream;
    }

    private static List<GeminiContent> ConvertToGeminiContents(OpenAiRequest request)
    {
        var contents = new List<GeminiContent>();
        if (request.Messages != null && request.Messages.Count > 0)
        {
            foreach (var m in request.Messages)
            {
                contents.Add(new GeminiContent
                {
                    Role = m.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase) ? "model" : "user",
                    Parts = [ new GeminiPart { Text = m.Content } ]
                });
            }
        }
        else if (!string.IsNullOrEmpty(request.Prompt))
        {
            contents.Add(new GeminiContent
            {
                Role = "user",
                Parts = [ new GeminiPart { Text = request.Prompt } ]
            });
        }
        return contents;
    }

    private class GeminiGenerateContentRequest
    {
        [JsonPropertyName("contents")]
        public List<GeminiContent> Contents { get; set; } = new();
    }

    private class GeminiContent
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = "";

        [JsonPropertyName("parts")]
        public List<GeminiPart> Parts { get; set; } = new();
    }

    private class GeminiPart
    {
        [JsonPropertyName("text")]
        public string? Text { get; set; }
    }

    private class GeminiGenerateContentResponse
    {
        [JsonPropertyName("candidates")]
        public List<GeminiCandidate>? Candidates { get; set; }
    }

    private class GeminiCandidate
    {
        [JsonPropertyName("content")]
        public GeminiContent? Content { get; set; }
    }
}
