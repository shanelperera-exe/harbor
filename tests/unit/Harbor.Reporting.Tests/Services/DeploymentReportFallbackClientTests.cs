using System.Net;
using System.Text;
using Harbor.Reporting.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Harbor.Reporting.Tests.Services;

public class DeploymentReportFallbackClientTests
{
    [Fact]
    public async Task GetReportRowsAsync_BuildsQueryAndDeserializesRows()
    {
        Uri? capturedUri = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            capturedUri = req.RequestUri;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """[{"id":101,"publicId":"dep-101","environment":"Production","version":"2.0.0","status":"Succeeded","startedAt":"2026-03-01T10:00:00Z","projectName":"Alpha","serviceName":"api","userName":"alice"}]""",
                    Encoding.UTF8,
                    "application/json")
            };
        });
        var client = new DeploymentReportFallbackClient(
            new HttpClient(handler) { BaseAddress = new Uri("http://deployment-service:8080") },
            NullLogger<DeploymentReportFallbackClient>.Instance);

        var rows = await client.GetReportRowsAsync(
            userId: 7,
            isAdmin: true,
            projectId: "10",
            environment: "Production",
            status: "Succeeded",
            startDate: new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
            endDate: new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc));

        Assert.NotNull(capturedUri);
        Assert.Contains("userId=7", capturedUri!.Query);
        Assert.Contains("isAdmin=true", capturedUri.Query);
        Assert.Contains("projectId=10", capturedUri.Query);
        Assert.Contains("environment=Production", capturedUri.Query);
        Assert.Contains("status=Succeeded", capturedUri.Query);
        var row = Assert.Single(rows);
        Assert.Equal(101, row.Id);
        Assert.Equal("Alpha", row.ProjectName);
    }

    [Fact]
    public async Task GetReportRowsAsync_WhenNonSuccessOrException_ReturnsEmptyList()
    {
        var errorClient = new DeploymentReportFallbackClient(
            new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway)))
            { BaseAddress = new Uri("http://deployment-service:8080") },
            NullLogger<DeploymentReportFallbackClient>.Instance);

        Assert.Empty(await errorClient.GetReportRowsAsync(7, false, null, null, null, null, null));

        var throwingClient = new DeploymentReportFallbackClient(
            new HttpClient(new StubHttpMessageHandler(_ => throw new HttpRequestException("unreachable")))
            { BaseAddress = new Uri("http://deployment-service:8080") },
            NullLogger<DeploymentReportFallbackClient>.Instance);

        Assert.Empty(await throwingClient.GetReportRowsAsync(7, false, null, null, null, null, null));
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
