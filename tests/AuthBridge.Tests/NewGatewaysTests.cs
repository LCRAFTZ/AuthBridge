using AuthBridge.Core.Models;
using AuthBridge.Gateways.Gemini;
using AuthBridge.Gateways.Perplexity;
using AuthBridge.Security;
using Xunit;

namespace AuthBridge.Tests;

public class NewGatewaysTests
{
    [Fact]
    public async Task GeminiGateway_ReturnsErrorForPlaceholder()
    {
        // Arrange
        var vault = new CredentialVault(Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.dat"));
        var tokenStorage = new TokenStorage(vault);
        var gateway = new GeminiGateway(new HttpClient(), tokenStorage);
        
        // Mock authentication
        var accountId = "test-gemini";
        tokenStorage.StoreCookies(accountId, new Dictionary<string, string> { ["key"] = "value" });

        var request = new OpenAiRequest
        {
            Model = "gemini-1.5-pro",
            Messages = new List<ChatMessage> { new() { Role = "user", Content = "hello" } }
        };

        // Act
        var response = await gateway.ChatCompletionAsync(request, accountId);

        // Assert
        Assert.NotNull(response);
        Assert.Equal("error", response.Object);
        Assert.Contains("not authenticated", response.Choices[0].Message!.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PerplexityGateway_ReturnsErrorForPlaceholder()
    {
        // Arrange
        var vault = new CredentialVault(Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.dat"));
        var tokenStorage = new TokenStorage(vault);
        var gateway = new PerplexityGateway(new HttpClient(), tokenStorage);
        
        // Mock authentication
        var accountId = "test-pplx";
        tokenStorage.StoreCookies(accountId, new Dictionary<string, string> { ["key"] = "value" });

        var request = new OpenAiRequest
        {
            Model = "sonar",
            Messages = new List<ChatMessage> { new() { Role = "user", Content = "hello" } }
        };

        // Act
        var response = await gateway.ChatCompletionAsync(request, accountId);

        // Assert
        Assert.NotNull(response);
        Assert.Equal("error", response.Object);
        Assert.Contains("not authenticated", response.Choices[0].Message!.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GeminiGateway_SupportsCorrectModels()
    {
        var gateway = new GeminiGateway(new HttpClient(), new TokenStorage(new CredentialVault()));
        Assert.Contains("gemini-1.5-pro", gateway.SupportedModels);
        Assert.Contains("gemini-2.0-flash", gateway.SupportedModels);
    }

    [Fact]
    public void PerplexityGateway_SupportsCorrectModels()
    {
        var gateway = new PerplexityGateway(new HttpClient(), new TokenStorage(new CredentialVault()));
        Assert.Contains("sonar", gateway.SupportedModels);
        Assert.Contains("r1-1776", gateway.SupportedModels);
    }
}
