using System.Net;
using System.Text;
using Harbor.Deployment.Controllers;
using Harbor.Deployment.Data;
using Harbor.Deployment.Models;
using Harbor.Deployment.Repositories;
using Harbor.Deployment.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Harbor.Deployment.Tests;

public class InternalClientsAndControllerTests
{
    [Fact]
    public async Task EnvironmentServiceClient_GetEnvironmentByNameAsync_ParsesSuccessAndHandlesErrors()
    {
        var okClient = new EnvironmentServiceClient(
            new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"data":{"id":3,"projectId":10,"name":"Production","type":"Production","isActive":true,"deploymentUrl":"https://app.example.com"}}""",
                    Encoding.UTF8,
                    "application/json")
            }))
            { BaseAddress = new Uri("http://environment-service:8080") },
            NullLogger<EnvironmentServiceClient>.Instance);

        var env = await okClient.GetEnvironmentByNameAsync(10, "Production");
        Assert.NotNull(env);
        Assert.Equal(3, env!.Id);
        Assert.Equal("Production", env.Type);
        Assert.True(env.IsActive);
        Assert.Equal("https://app.example.com", env.DeploymentUrl);

        var notFoundClient = new EnvironmentServiceClient(
            new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)))
            { BaseAddress = new Uri("http://environment-service:8080") },
            NullLogger<EnvironmentServiceClient>.Instance);
        Assert.Null(await notFoundClient.GetEnvironmentByNameAsync(10, "Missing"));

        var throwingClient = new EnvironmentServiceClient(
            new HttpClient(new StubHttpMessageHandler(_ => throw new HttpRequestException("offline")))
            { BaseAddress = new Uri("http://environment-service:8080") },
            NullLogger<EnvironmentServiceClient>.Instance);
        Assert.Null(await throwingClient.GetEnvironmentByNameAsync(10, "Production"));
    }

    [Fact]
    public async Task ProjectServiceClient_GetServiceDetailsAsync_ParsesSuccessAndHandlesErrors()
    {
        var okClient = new ProjectServiceClient(
            new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"data":{"id":20,"publicId":"srv-20","projectId":10,"projectName":"Alpha","ownerId":5,"isArchived":false,"name":"api","type":"Backend","repositoryName":"org/api","workflowFile":"deploy.yml"}}""",
                    Encoding.UTF8,
                    "application/json")
            }))
            { BaseAddress = new Uri("http://project-service:8080") },
            NullLogger<ProjectServiceClient>.Instance);

        var details = await okClient.GetServiceDetailsAsync("srv-20");
        Assert.NotNull(details);
        Assert.Equal(20, details!.Id);
        Assert.Equal(10, details.ProjectId);
        Assert.Equal("org/api", details.RepositoryName);

        var notFoundClient = new ProjectServiceClient(
            new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)))
            { BaseAddress = new Uri("http://project-service:8080") },
            NullLogger<ProjectServiceClient>.Instance);
        Assert.Null(await notFoundClient.GetServiceDetailsAsync("missing"));

        var throwingClient = new ProjectServiceClient(
            new HttpClient(new StubHttpMessageHandler(_ => throw new HttpRequestException("dns error")))
            { BaseAddress = new Uri("http://project-service:8080") },
            NullLogger<ProjectServiceClient>.Instance);
        Assert.Null(await throwingClient.GetServiceDetailsAsync("20"));
    }

    [Fact]
    public async Task InternalDeploymentsController_HasHistory_WithInvalidInputs_ReturnsFalseWithoutDbCall()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:HarborDb"] = "Host=localhost;Database=unused" })
            .Build();
        var controller = new InternalDeploymentsController(new DbConnectionFactory(config));

        var invalidProject = Assert.IsType<OkObjectResult>(await controller.HasHistory(0, "Production"));
        Assert.False((bool)invalidProject.Value!.GetType().GetProperty("hasHistory")!.GetValue(invalidProject.Value)!);

        var blankEnv = Assert.IsType<OkObjectResult>(await controller.HasHistory(10, " "));
        Assert.False((bool)blankEnv.Value!.GetType().GetProperty("hasHistory")!.GetValue(blankEnv.Value)!);
    }

    [Fact]
    public async Task InternalDeploymentsController_GetReportRows_FiltersByProjectAndDateRange()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:HarborDb"] = "Host=localhost;Database=unused" })
            .Build();
        var repo = new Mock<IDeploymentRepository>();
        var items = new List<DeploymentEntity>
        {
            new()
            {
                Id = 1, PublicId = "dep-1", ServiceId = 100, ProjectId = 10, OwnerId = 5,
                Environment = "Production", Version = "1.0.0", Status = "Succeeded",
                StartedAt = new DateTime(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc),
                ProjectName = "Alpha", ServiceName = "api", UserName = "alice"
            },
            new()
            {
                Id = 2, PublicId = "dep-2", ServiceId = 200, ProjectId = 20, OwnerId = 5,
                Environment = "Production", Version = "1.0.1", Status = "Failed",
                StartedAt = new DateTime(2026, 3, 15, 12, 0, 0, DateTimeKind.Utc),
                ProjectName = "Beta", ServiceName = "web", UserName = "alice"
            }
        };
        repo.Setup(r => r.GetHistoryAsync(5, null, "Production", null, null, 0, 500, false))
            .ReturnsAsync((items, items.Count));
        repo.Setup(r => r.GetServiceAccessAsync("100")).ReturnsAsync((true, 5, false, 10, 100));
        repo.Setup(r => r.GetServiceAccessAsync("200")).ReturnsAsync((true, 5, false, 20, 200));

        var controller = new InternalDeploymentsController(new DbConnectionFactory(config), repo.Object);

        var result = await controller.GetReportRows(
            userId: 5,
            isAdmin: false,
            projectId: "10",
            environment: "Production",
            startDate: new DateTime(2026, 3, 1),
            endDate: new DateTime(2026, 3, 12));

        var ok = Assert.IsType<OkObjectResult>(result);
        var rows = Assert.IsAssignableFrom<IEnumerable<object>>(ok.Value);
        Assert.Single(rows);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
