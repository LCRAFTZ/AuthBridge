using AuthBridge.Core.Models;
using AuthBridge.Gateways.Claude;
using AuthBridge.Security;
using Xunit;

namespace AuthBridge.Tests;

public class GatewayErrorResponseTests
{
    [Fact]
    public async Task CreateErrorResponse_ReturnsOpenAiCompatibleFormat()
    {
        var vault = new CredentialVault(Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.dat"));
        var tokenStorage = new TokenStorage(vault);
        var gateway = new ClaudeGateway(new HttpClient(), tokenStorage);

        var request = new OpenAiRequest
        {
            Model = "claude-3-opus-20240229",
            Messages = 
            [
                new() { Role = "user", Content = "test" }
            ]
        };
        
        var response = await gateway.ChatCompletionAsync(request, "nonexistent-account");

        Assert.NotNull(response);
        Assert.Equal("error", response.Object);
        Assert.NotNull(response.Choices);
        Assert.Single(response.Choices);
        Assert.Equal("error", response.Choices[0].FinishReason);
        Assert.NotNull(response.Choices[0].Message);
        Assert.Equal("assistant", response.Choices[0].Message!.Role);
        Assert.Contains("not authenticated", response.Choices[0].Message!.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ErrorResponse_ContainsValidId()
    {
        var vault = new CredentialVault(Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.dat"));
        var tokenStorage = new TokenStorage(vault);
        var gateway = new ClaudeGateway(new HttpClient(), tokenStorage);

        var request = new OpenAiRequest { Model = "test" };
        var response = await gateway.ChatCompletionAsync(request, "test");

        Assert.NotNull(response.Id);
        Assert.StartsWith("error-", response.Id);
    }

    [Fact]
    public async Task ErrorResponse_HasTimestamp()
    {
        var vault = new CredentialVault(Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.dat"));
        var tokenStorage = new TokenStorage(vault);
        var gateway = new ClaudeGateway(new HttpClient(), tokenStorage);

        var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var request = new OpenAiRequest { Model = "test" };
        var response = await gateway.ChatCompletionAsync(request, "test");
        var after = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        Assert.InRange(response.Created, before, after);
    }
}
