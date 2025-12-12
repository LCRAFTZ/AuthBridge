using System.Net.Http.Json;
using System.Text.Json;
using AuthBridge.Core.Models;
using AuthBridge.Core.Services;

namespace AuthBridge.Gateways;

public abstract class GatewayBase : IGateway
{
    protected readonly HttpClient HttpClient;
    protected readonly JsonSerializerOptions JsonOptions;
    
    public abstract string ProviderName { get; }
    public abstract IReadOnlyList<string> SupportedModels { get; }
    protected abstract Dictionary<string, string> ModelMapping { get; }

    protected GatewayBase(HttpClient httpClient)
    {
        HttpClient = httpClient;
        JsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };
    }

    public abstract Task<bool> ValidateCredentialsAsync(string accountId, CancellationToken cancellationToken = default);
    public abstract Task<OpenAiResponse> ChatCompletionAsync(OpenAiRequest request, string accountId, string? sessionId = null, ConversationManager? conversationManager = null, CancellationToken cancellationToken = default);
    public abstract Task<Stream> ChatCompletionStreamAsync(OpenAiRequest request, string accountId, string? sessionId = null, ConversationManager? conversationManager = null, CancellationToken cancellationToken = default);

    public virtual bool SupportsModel(string model)
    {
        return SupportedModels.Contains(model, StringComparer.OrdinalIgnoreCase) ||
               ModelMapping.ContainsKey(model);
    }

    public virtual string MapModel(string requestedModel)
    {
        if (ModelMapping.TryGetValue(requestedModel, out var mapped))
            return mapped;
        return requestedModel;
    }

    protected OpenAiResponse CreateErrorResponse(string message, string type = "api_error")
    {
        return new OpenAiResponse
        {
            Id = $"error-{Guid.NewGuid():N}",
            Object = "error",
            Created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Model = "error",
            Choices = new List<Choice>
            {
                new Choice
                {
                    Index = 0,
                    Message = new ChatMessage { Role = "assistant", Content = message },
                    FinishReason = "error"
                }
            }
        };
    }
}