using AuthBridge.Core.Configuration;
using AuthBridge.Core.Models;
using AuthBridge.Core.Services;
using AuthBridge.Gateways;

namespace AuthBridge.Proxy;

public class ProxyServer(AppSettings settings, AccountManager accountManager, IEnumerable<IGateway> gateways) : IProxyService
{
    private WebApplication? _app;
    private readonly AppSettings _settings = settings;
    private readonly AccountManager _accountManager = accountManager;
    private readonly Dictionary<string, IGateway> _gateways = gateways.ToDictionary(g => g.ProviderName, StringComparer.OrdinalIgnoreCase);
    private readonly ConversationManager _conversationManager = new();
    private CancellationTokenSource? _cts;
    private const int MaxRetryAttempts = 3;
    private const string SessionIdHeader = "X-Client-Session-ID";

    public bool IsRunning => _app != null;
    public int Port => _settings.ProxyPort;

    public event EventHandler<string>? LogMessage;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_app != null)
            return;

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls($"http://localhost:{_settings.ProxyPort}");
        
        builder.Services.AddSingleton(this);

        _app = builder.Build();

        _app.MapPost("/v1/chat/completions", (Delegate)HandleChatCompletions);
        _app.MapPost("/v1/completions", (Delegate)HandleCompletions);
        _app.MapGet("/v1/models", HandleModels);
        _app.MapGet("/health", () => Results.Ok(new { status = "healthy", timestamp = DateTime.UtcNow }));

        Log($"Starting proxy server on port {_settings.ProxyPort}");
        await _app.StartAsync(_cts.Token);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_app == null)
            return;

        Log("Stopping proxy server");
        _cts?.Cancel();
        await _app.StopAsync(cancellationToken);
        await _app.DisposeAsync();
        _app = null;
    }

    private async Task<IResult> HandleChatCompletions(HttpContext context)
    {
        try
        {
            var request = await context.Request.ReadFromJsonAsync<OpenAiRequest>();
            if (request == null)
                return Results.BadRequest(CreateError("Invalid request body", "invalid_request_error"));

            var sessionId = context.Request.Headers[SessionIdHeader].FirstOrDefault();
            Log($"Chat completion request: model={request.Model}, stream={request.Stream}, session={sessionId ?? "default"}");

            if (request.Stream)
            {
                try
                {
                    var stream = await HandleChatCompletionStreamWithFailoverAsync(request, sessionId);
                    context.Response.ContentType = "text/event-stream";
                    await stream.CopyToAsync(context.Response.Body);
                    return Results.Empty;
                }
                catch (InvalidOperationException ex) when (ex.Message.Contains("No available accounts") || ex.Message.Contains("All accounts"))
                {
                    return Results.Json(CreateError(ex.Message, "service_unavailable"), statusCode: 503);
                }
            }

            var response = await HandleChatCompletionWithFailoverAsync(request, sessionId);
            if (response.Object == "error" && response.Choices?.FirstOrDefault()?.FinishReason == "service_unavailable")
            {
                return Results.Json(CreateError(response.Choices[0].Message?.Content ?? "Service unavailable", "service_unavailable"), statusCode: 503);
            }
            return Results.Ok(response);
        }
        catch (Exception ex)
        {
            Log($"Error: {ex.Message}");
            return Results.Json(CreateError(ex.Message, "api_error"), statusCode: 500);
        }
    }

    private async Task<IResult> HandleCompletions(HttpContext context)
    {
        var request = await context.Request.ReadFromJsonAsync<OpenAiRequest>();
        if (request == null)
            return Results.BadRequest(CreateError("Invalid request body", "invalid_request_error"));

        if (request.Messages == null && !string.IsNullOrEmpty(request.Prompt))
        {
            request.Messages =
            [
                new ChatMessage { Role = "user", Content = request.Prompt }
            ];
        }

        return await HandleChatCompletions(context);
    }

    private IResult HandleModels()
    {
        var models = _gateways.Values
            .SelectMany(g => g.SupportedModels.Select(m => new
            {
                id = m,
                @object = "model",
                created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                owned_by = g.ProviderName
            }))
            .ToList();

        return Results.Ok(new { @object = "list", data = models });
    }

    public async Task<OpenAiResponse> HandleChatCompletionAsync(OpenAiRequest request, CancellationToken cancellationToken = default)
    {
        return await HandleChatCompletionWithFailoverAsync(request, null, cancellationToken);
    }

    private async Task<OpenAiResponse> HandleChatCompletionWithFailoverAsync(OpenAiRequest request, string? sessionId = null, CancellationToken cancellationToken = default)
    {
        var triedAccountIds = new HashSet<string>();
        var attempts = 0;

        while (attempts < MaxRetryAttempts)
        {
            attempts++;
            var (gateway, account) = await SelectGatewayAndAccountAsync(request.Model, triedAccountIds);
            
            if (gateway == null || account == null)
            {
                if (triedAccountIds.Count > 0)
                {
                    return new OpenAiResponse
                    {
                        Id = $"error-{Guid.NewGuid():N}",
                        Object = "error",
                        Choices =
                        [
                            new()
                            {
                                Message = new ChatMessage { Role = "assistant", Content = "All accounts are rate-limited or unavailable. Please try again later." },
                                FinishReason = "service_unavailable"
                            }
                        ]
                    };
                }
                return new OpenAiResponse
                {
                    Id = $"error-{Guid.NewGuid():N}",
                    Object = "error",
                    Choices =
                    [
                        new()
                        {
                            Message = new ChatMessage { Role = "assistant", Content = "No available accounts for this model" },
                            FinishReason = "error"
                        }
                    ]
                };
            }

            triedAccountIds.Add(account.Id);
            _accountManager.IncrementRequestCount(account.Id);
            Log($"Using account {account.DisplayName} ({account.Provider}) - attempt {attempts}");

            try
            {
                return await gateway.ChatCompletionAsync(request, account.Id, sessionId, _conversationManager, cancellationToken);
            }
            catch (GatewayException ex) when (ex.ErrorType == GatewayErrorType.RateLimited)
            {
                Log($"Account {account.DisplayName} rate limited, marking and trying fallback...");
                _accountManager.MarkAccountRateLimited(account.Id);
                _accountManager.IncrementErrorCount(account.Id);
            }
            catch (GatewayException ex) when (ex.ErrorType == GatewayErrorType.SessionExpired)
            {
                Log($"Account {account.DisplayName} session expired, marking and trying fallback...");
                _accountManager.UpdateAccountStatus(account.Id, AccountStatus.Expired);
                _accountManager.IncrementErrorCount(account.Id);
            }
            catch (Exception ex)
            {
                Log($"Account {account.DisplayName} error: {ex.Message}");
                _accountManager.IncrementErrorCount(account.Id);
                throw;
            }
        }

        return new OpenAiResponse
        {
            Id = $"error-{Guid.NewGuid():N}",
            Object = "error",
            Choices =
            [
                new()
                {
                    Message = new ChatMessage { Role = "assistant", Content = "All accounts are rate-limited or unavailable. Please try again later." },
                    FinishReason = "service_unavailable"
                }
            ]
        };
    }

    public async Task<Stream> HandleChatCompletionStreamAsync(OpenAiRequest request, CancellationToken cancellationToken = default)
    {
        return await HandleChatCompletionStreamWithFailoverAsync(request, null, cancellationToken);
    }

    private async Task<Stream> HandleChatCompletionStreamWithFailoverAsync(OpenAiRequest request, string? sessionId = null, CancellationToken cancellationToken = default)
    {
        var triedAccountIds = new HashSet<string>();
        var attempts = 0;

        while (attempts < MaxRetryAttempts)
        {
            attempts++;
            var (gateway, account) = await SelectGatewayAndAccountAsync(request.Model, triedAccountIds);
            
            if (gateway == null || account == null)
            {
                throw new InvalidOperationException(triedAccountIds.Count > 0 
                    ? "All accounts are rate-limited or unavailable. Please try again later."
                    : "No available accounts for this model");
            }

            triedAccountIds.Add(account.Id);
            _accountManager.IncrementRequestCount(account.Id);
            Log($"Streaming with account {account.DisplayName} ({account.Provider}) - attempt {attempts}");

            try
            {
                return await gateway.ChatCompletionStreamAsync(request, account.Id, sessionId, _conversationManager, cancellationToken);
            }
            catch (GatewayException ex) when (ex.ErrorType == GatewayErrorType.RateLimited)
            {
                Log($"Account {account.DisplayName} rate limited, marking and trying fallback...");
                _accountManager.MarkAccountRateLimited(account.Id);
                _accountManager.IncrementErrorCount(account.Id);
            }
            catch (GatewayException ex) when (ex.ErrorType == GatewayErrorType.SessionExpired)
            {
                Log($"Account {account.DisplayName} session expired, marking and trying fallback...");
                _accountManager.UpdateAccountStatus(account.Id, AccountStatus.Expired);
                _accountManager.IncrementErrorCount(account.Id);
            }
            catch (Exception ex)
            {
                Log($"Account {account.DisplayName} error: {ex.Message}");
                _accountManager.IncrementErrorCount(account.Id);
                throw;
            }
        }

        throw new InvalidOperationException("All accounts are rate-limited or unavailable. Please try again later.");
    }

    private Task<(IGateway? gateway, AccountInfo? account)> SelectGatewayAndAccountAsync(string model, HashSet<string>? excludeAccountIds = null)
    {
        foreach (var gateway in _gateways.Values)
        {
            if (gateway.SupportsModel(model))
            {
                var account = _accountManager.GetNextAvailableAccount(gateway.ProviderName, _settings.LoadBalanceStrategy, excludeAccountIds);
                if (account != null)
                    return Task.FromResult<(IGateway?, AccountInfo?)>((gateway, account));
            }
        }

        var defaultGateway = _gateways.Values.FirstOrDefault();
        if (defaultGateway != null)
        {
            var account = _accountManager.GetNextAvailableAccount(defaultGateway.ProviderName, _settings.LoadBalanceStrategy, excludeAccountIds);
            return Task.FromResult<(IGateway?, AccountInfo?)>((defaultGateway, account));
        }

        return Task.FromResult<(IGateway?, AccountInfo?)>((null, null));
    }

    private static object CreateError(string message, string type)
    {
        return new
        {
            error = new
            {
                message,
                type,
                param = (string?)null,
                code = (string?)null
            }
        };
    }

    private void Log(string message)
    {
        LogMessage?.Invoke(this, $"[{DateTime.Now:HH:mm:ss}] {message}");
    }
}