using AuthBridge.Core.Models;
using AuthBridge.Core.Services;

namespace AuthBridge.Gateways;

public interface IGateway
{
    string ProviderName { get; }
    IReadOnlyList<string> SupportedModels { get; }
    
    Task<bool> ValidateCredentialsAsync(string accountId, CancellationToken cancellationToken = default);
    Task<OpenAiResponse> ChatCompletionAsync(OpenAiRequest request, string accountId, string? sessionId = null, ConversationManager? conversationManager = null, CancellationToken cancellationToken = default);
    Task<Stream> ChatCompletionStreamAsync(OpenAiRequest request, string accountId, string? sessionId = null, ConversationManager? conversationManager = null, CancellationToken cancellationToken = default);
    bool SupportsModel(string model);
    string MapModel(string requestedModel);
}