using System.Net;
using Harbor.ApiGateway.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Harbor.ApiGateway.IntegrationTests;

public class ApiGatewayFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DisableHttpsRedirection"] = "true"
            });
        });
    }
}

public class ApiGatewayIntegrationTests(ApiGatewayFactory factory) : IClassFixture<ApiGatewayFactory>
{
    private readonly HttpClient _client = factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false
    });

    [Fact]
    public async Task RootPath_RedirectsToSwagger()
    {
        var response = await _client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/swagger", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task SwaggerJson_ReturnsOkWithOpenApiDocument()
    {
        var response = await _client.GetAsync("/swagger/v1/swagger.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"openapi\"", content);
    }

    [Fact]
    public async Task LivenessHealthEndpoint_ReturnsHealthy()
    {
        var response = await _client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GitHubInstallCallback_RedirectsToFrontendPreservingQueryString()
    {
        var previousFrontendUrl = Environment.GetEnvironmentVariable("FRONTEND_URL");
        try
        {
            Environment.SetEnvironmentVariable("FRONTEND_URL", "http://localhost:5173");

            var response = await _client.GetAsync("/github/install/callback?installation_id=4242&setup_action=install");

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal(
                "http://localhost:5173/github/install/callback?installation_id=4242&setup_action=install",
                response.Headers.Location?.OriginalString);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FRONTEND_URL", previousFrontendUrl);
        }
    }

    [Fact]
    public async Task CorsPreflight_AllowsConfiguredOriginAndBlocksUnknownOrigin()
    {
        using var allowedRequest = new HttpRequestMessage(HttpMethod.Options, "/health/live");
        allowedRequest.Headers.Add("Origin", "http://localhost:5173");
        allowedRequest.Headers.Add("Access-Control-Request-Method", "GET");

        var allowedResponse = await _client.SendAsync(allowedRequest);
        Assert.True(allowedResponse.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowedOrigins));
        Assert.Contains("http://localhost:5173", allowedOrigins);

        using var blockedRequest = new HttpRequestMessage(HttpMethod.Options, "/health/live");
        blockedRequest.Headers.Add("Origin", "https://malicious.example.com");
        blockedRequest.Headers.Add("Access-Control-Request-Method", "GET");

        var blockedResponse = await _client.SendAsync(blockedRequest);
        Assert.False(blockedResponse.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public void DbConnectionFactory_UsesConfiguredConnectionString()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:HarborDb"] = "Host=127.0.0.1;Port=5432;Database=harbor_gateway_test;Username=tester"
            })
            .Build();

        var dbFactory = new DbConnectionFactory(configuration);
        using var connection = dbFactory.CreateConnection();

        Assert.Contains("harbor_gateway_test", connection.ConnectionString);
        Assert.Contains("127.0.0.1", connection.ConnectionString);
    }
}
