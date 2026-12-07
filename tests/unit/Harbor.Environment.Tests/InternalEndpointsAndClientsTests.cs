using System.Net;
using System.Text;
using Harbor.Environment.Controllers;
using Harbor.Environment.Models;
using Harbor.Environment.Repositories;
using Harbor.Environment.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Harbor.Environment.Tests;

public class InternalEndpointsAndClientsTests
{
    [Fact]
    public async Task InternalEnvironments_GetByName_WhenBlank_ReturnsBadRequest()
    {
        var repo = new Mock<IEnvironmentRepository>();
        var controller = new InternalEnvironmentsController(repo.Object);

        var result = await controller.GetByName(10, "   ");

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task InternalEnvironments_GetByName_WhenMissing_ReturnsNotFound()
    {
        var repo = new Mock<IEnvironmentRepository>();
        repo.Setup(r => r.GetByProjectIdAsync(10)).ReturnsAsync(new List<EnvironmentEntity>
        {
            new() { Id = 1, ProjectId = 10, Name = "Staging", Type = "Staging", IsActive = true }
        });
        var controller = new InternalEnvironmentsController(repo.Object);

        var result = await controller.GetByName(10, "Production");

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task InternalEnvironments_GetByName_MatchesCaseInsensitivelyAndTrims()
    {
        var repo = new Mock<IEnvironmentRepository>();
        repo.Setup(r => r.GetByProjectIdAsync(10)).ReturnsAsync(new List<EnvironmentEntity>
        {
            new()
            {
                Id = 5,
                ProjectId = 10,
                Name = "Production",
                Type = "Production",
                IsActive = true,
                DeploymentUrl = "https://prod.harbor.local"
            }
        });
        var controller = new InternalEnvironmentsController(repo.Object);

        var result = await controller.GetByName(10, "  production  ");

        var ok = Assert.IsType<OkObjectResult>(result);
        var data = ok.Value!.GetType().GetProperty("data")!.GetValue(ok.Value)!;
        Assert.Equal(5, (int)data.GetType().GetProperty("Id")!.GetValue(data)!);
        Assert.Equal("Production", (string)data.GetType().GetProperty("Name")!.GetValue(data)!);
        Assert.Equal("https://prod.harbor.local", (string?)data.GetType().GetProperty("DeploymentUrl")!.GetValue(data));
    }

    [Fact]
    public async Task ProjectServiceClient_GetProjectAccessAsync_ReturnsParsedMetadataOnSuccess()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"exists":true,"id":42,"ownerId":9,"isArchived":false}""",
                Encoding.UTF8,
                "application/json")
        });
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://project-service:8080") };
        var client = new ProjectServiceClient(httpClient, NullLogger<ProjectServiceClient>.Instance);

        var access = await client.GetProjectAccessAsync("prj-42");

        Assert.True(access.Exists);
        Assert.Equal(42, access.Id);
        Assert.Equal(9, access.OwnerId);
        Assert.False(access.IsArchived);
    }

    [Fact]
    public async Task ProjectServiceClient_GetProjectAccessAsync_ReturnsNotFoundTupleOnHttpErrorOrException()
    {
        var errorClient = new ProjectServiceClient(
            new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)))
            {
                BaseAddress = new Uri("http://project-service:8080")
            },
            NullLogger<ProjectServiceClient>.Instance);

        var errorResult = await errorClient.GetProjectAccessAsync("42");
        Assert.False(errorResult.Exists);

        var throwingClient = new ProjectServiceClient(
            new HttpClient(new StubHttpMessageHandler(_ => throw new HttpRequestException("network down")))
            {
                BaseAddress = new Uri("http://project-service:8080")
            },
            NullLogger<ProjectServiceClient>.Instance);

        var exceptionResult = await throwingClient.GetProjectAccessAsync("42");
        Assert.False(exceptionResult.Exists);
    }

    [Fact]
    public async Task DeploymentServiceClient_HasDeploymentHistoryAsync_ParsesResponseAndHandlesFailures()
    {
        var trueClient = new DeploymentServiceClient(
            new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"hasHistory":true}""", Encoding.UTF8, "application/json")
            }))
            { BaseAddress = new Uri("http://deployment-service:8080") },
            NullLogger<DeploymentServiceClient>.Instance);

        Assert.True(await trueClient.HasDeploymentHistoryAsync(10, "Production"));

        var failClient = new DeploymentServiceClient(
            new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)))
            { BaseAddress = new Uri("http://deployment-service:8080") },
            NullLogger<DeploymentServiceClient>.Instance);

        Assert.False(await failClient.HasDeploymentHistoryAsync(10, "Production"));

        var throwingClient = new DeploymentServiceClient(
            new HttpClient(new StubHttpMessageHandler(_ => throw new HttpRequestException("timeout")))
            { BaseAddress = new Uri("http://deployment-service:8080") },
            NullLogger<DeploymentServiceClient>.Instance);

        Assert.False(await throwingClient.HasDeploymentHistoryAsync(10, "Production"));
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
