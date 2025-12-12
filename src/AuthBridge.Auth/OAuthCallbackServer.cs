using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Web;

namespace AuthBridge.Auth;

public class OAuthCallbackServer : IDisposable
{
    private HttpListener? _listener;
    private readonly TaskCompletionSource<OAuthCallbackResult> _resultTcs = new();
    private CancellationTokenSource? _cts;

    public int Port { get; private set; }
    public string CallbackUrl => $"http://localhost:{Port}/callback";

    public async Task<OAuthCallbackResult> StartAndWaitForCallbackAsync(int timeoutSeconds = 300, CancellationToken cancellationToken = default)
    {
        Port = GetAvailablePort();
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://localhost:{Port}/");
        _listener.Start();

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        _ = ListenAsync(_cts.Token);

        try
        {
            return await _resultTcs.Task.WaitAsync(_cts.Token);
        }
        catch (OperationCanceledException)
        {
            return new OAuthCallbackResult { Success = false, Error = "Timeout waiting for callback" };
        }
        finally
        {
            Stop();
        }
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested && _listener?.IsListening == true)
            {
                var contextTask = _listener.GetContextAsync();
                var completedTask = await Task.WhenAny(contextTask, Task.Delay(-1, cancellationToken));
                
                if (completedTask != contextTask)
                    break;

                var context = await contextTask;
                await HandleRequestAsync(context);
            }
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext context)
    {
        var request = context.Request;
        var response = context.Response;

        if (request.Url?.AbsolutePath == "/callback")
        {
            var query = HttpUtility.ParseQueryString(request.Url.Query);
            var code = query["code"];
            var state = query["state"];
            var error = query["error"];

            var result = new OAuthCallbackResult
            {
                Success = !string.IsNullOrEmpty(code),
                Code = code,
                State = state,
                Error = error ?? query["error_description"]
            };

            var html = result.Success
                ? "<html><body><h1>Authentication Successful!</h1><p>You can close this window.</p><script>window.close();</script></body></html>"
                : $"<html><body><h1>Authentication Failed</h1><p>{result.Error}</p></body></html>";

            var buffer = Encoding.UTF8.GetBytes(html);
            response.ContentType = "text/html";
            response.ContentLength64 = buffer.Length;
            await response.OutputStream.WriteAsync(buffer);
            response.Close();

            _resultTcs.TrySetResult(result);
        }
        else
        {
            response.StatusCode = 404;
            response.Close();
        }
    }

    public void Stop()
    {
        _cts?.Cancel();
        _listener?.Stop();
        _listener?.Close();
        _listener = null;
    }

    public void Dispose()
    {
        Stop();
        _cts?.Dispose();
    }

    private static int GetAvailablePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}

public class OAuthCallbackResult
{
    public bool Success { get; set; }
    public string? Code { get; set; }
    public string? State { get; set; }
    public string? Error { get; set; }
    public Dictionary<string, string>? AdditionalParams { get; set; }
}