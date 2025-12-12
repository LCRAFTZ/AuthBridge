using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AuthBridge.Core.Models;
using AuthBridge.Core.Services;
using AuthBridge.Security;

namespace AuthBridge.Gateways.Perplexity;

public class PerplexityGateway : GatewayBase
{
    private readonly TokenStorage _tokenStorage;
    private const string BaseUrl = "https://api.perplexity.ai";
    private const string DefaultSessionId = "default";

    public override string ProviderName => "perplexity";
    
    public override IReadOnlyList<string> SupportedModels { get; } = new[]
    {
        "pplx-7b-online",
        "pplx-sonar",
        "pplx-sonar-pro",
        "pplx-sonar-reasoning",
        "pplx-sonar-reasoning-pro",
        "pplx-r1-1776",
        "sonar",
        "sonar-pro",
        "sonar-reasoning",
        "sonar-reasoning-pro",
        "r1-1776"
    };

    protected override Dictionary<string, string> ModelMapping { get; } = new()
    {
        ["pplx-7b-online"] = "sonar",
        ["pplx-sonar"] = "sonar",
        ["pplx-sonar-pro"] = "sonar-pro",
        ["pplx-sonar-reasoning"] = "sonar-reasoning",
        ["pplx-sonar-reasoning-pro"] = "sonar-reasoning-pro",
        ["pplx-r1-1776"] = "r1-1776",
        ["pplx-70b-online"] = "sonar-pro"
    };

    public PerplexityGateway(HttpClient httpClient, TokenStorage tokenStorage) : base(httpClient)
    {
        _tokenStorage = tokenStorage;
    }

    public override async Task<bool> ValidateCredentialsAsync(string accountId, CancellationToken cancellationToken = default)
    {
        var token = _tokenStorage.GetToken(accountId);
        if (token == null || string.IsNullOrEmpty(token.AccessToken))
            return false;

        try
        {
            var body = new
            {
                model = "sonar",
                messages = new[] { new { role = "user", content = "ping" } },
                max_tokens = 1,
                stream = false
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/chat/completions");
            AddAuthHeaders(request, token.AccessToken);
            request.Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json");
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
            var messages = request.Messages;
            if (messages == null || messages.Count == 0)
            {
                messages =
                [
                    new ChatMessage { Role = "user", Content = request.Prompt ?? "" }
                ];
            }

            var body = new
            {
                model,
                messages,
                stream = false,
                max_tokens = request.MaxTokens,
                temperature = request.Temperature,
                top_p = request.TopP,
                presence_penalty = request.PresencePenalty,
                frequency_penalty = request.FrequencyPenalty,
                stop = request.Stop
            };

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/chat/completions");
            AddAuthHeaders(httpRequest, token.AccessToken);
            httpRequest.Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json");

        var response = await HttpClient.SendAsync(httpRequest, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);

        CheckForRateLimitOrError(response, content);

            if (!response.IsSuccessStatusCode)
                return CreateErrorResponse($"Perplexity API error: {response.StatusCode}");

            var openAi = JsonSerializer.Deserialize<OpenAiResponse>(content, JsonOptions);
            if (openAi == null)
                return CreateErrorResponse("Invalid response from Perplexity");
            return openAi;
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

        var model = MapModel(request.Model);
        var messages = request.Messages;
        if (messages == null || messages.Count == 0)
        {
            messages =
            [
                new ChatMessage { Role = "user", Content = request.Prompt ?? "" }
            ];
        }

        var body = new
        {
            model,
            messages,
            stream = true,
            max_tokens = request.MaxTokens,
            temperature = request.Temperature,
            top_p = request.TopP,
            presence_penalty = request.PresencePenalty,
            frequency_penalty = request.FrequencyPenalty,
            stop = request.Stop
        };

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/chat/completions");
        AddAuthHeaders(httpRequest, token.AccessToken);
        httpRequest.Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json");

        var response = await HttpClient.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        var statusCode = (int)response.StatusCode;
        if (statusCode == 429)
            throw new GatewayException("Rate limited by Perplexity", GatewayErrorType.RateLimited, 429);
        if (statusCode == 401 || statusCode == 403)
            throw new GatewayException("Unauthorized or session expired", GatewayErrorType.SessionExpired, statusCode);

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStreamAsync(cancellationToken);
    }

    private void AddAuthHeaders(HttpRequestMessage request, string accessToken)
    {
        request.Headers.Add("Authorization", $"Bearer {accessToken}");
        request.Headers.Add("Accept", "text/event-stream");
        request.Headers.Add("User-Agent", "AuthBridge/1.0");
    }

    private static void CheckForRateLimitOrError(HttpResponseMessage response, string content)
    {
        var statusCode = (int)response.StatusCode;
        if (statusCode == 429)
            throw new GatewayException("Rate limited by Perplexity", GatewayErrorType.RateLimited, 429);
        if (statusCode == 401 || statusCode == 403)
            throw new GatewayException("Unauthorized or session expired", GatewayErrorType.SessionExpired, statusCode);
        var lower = content.ToLowerInvariant();
        if (lower.Contains("rate limit") || lower.Contains("too many requests") || lower.Contains("ratelimit"))
            throw new GatewayException("Rate limited by Perplexity", GatewayErrorType.RateLimited, statusCode);
    }
}
