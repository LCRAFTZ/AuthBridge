using AuthBridge.Core.Models;

namespace AuthBridge.Core.Services;

public interface IProxyService
{
    bool IsRunning { get; }
    int Port { get; }
    
    Task StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    
    Task<OpenAiResponse> HandleChatCompletionAsync(OpenAiRequest request, CancellationToken cancellationToken = default);
    Task<Stream> HandleChatCompletionStreamAsync(OpenAiRequest request, CancellationToken cancellationToken = default);
}
