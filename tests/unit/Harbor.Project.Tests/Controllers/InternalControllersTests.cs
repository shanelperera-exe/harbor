using Harbor.Project.Controllers;
using Harbor.Project.DTOs;
using Harbor.Project.Models;
using Harbor.Project.Repositories;
using Harbor.Project.Responses;
using Harbor.Project.Services;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace Harbor.Project.Tests.Controllers;

public class InternalControllersTests
{
    [Fact]
    public async Task GetProjectAccess_WhenProjectDoesNotExist_ReturnsExistsFalse()
    {
        var repo = new Mock<IProjectRepository>();
        repo.Setup(r => r.GetByIdOrPublicIdAsync("missing-proj")).ReturnsAsync((ProjectEntity?)null);
        var controller = new InternalProjectsController(repo.Object);

        var result = await controller.GetProjectAccess("missing-proj");

        var ok = Assert.IsType<OkObjectResult>(result);
        var payload = ok.Value!;
        Assert.False((bool)payload.GetType().GetProperty("exists")!.GetValue(payload)!);
        Assert.Equal(0, (int)payload.GetType().GetProperty("id")!.GetValue(payload)!);
        Assert.Equal(0, (int)payload.GetType().GetProperty("ownerId")!.GetValue(payload)!);
        Assert.False((bool)payload.GetType().GetProperty("isArchived")!.GetValue(payload)!);
    }

    [Fact]
    public async Task GetProjectAccess_WhenProjectExists_ReturnsProjectAccessMetadata()
    {
        var repo = new Mock<IProjectRepository>();
        repo.Setup(r => r.GetByIdOrPublicIdAsync("prj-123")).ReturnsAsync(new ProjectEntity
        {
            Id = 42,
            PublicId = "prj-123",
            Name = "Alpha",
            OwnerId = 7,
            IsArchived = true
        });
        var controller = new InternalProjectsController(repo.Object);

        var result = await controller.GetProjectAccess("prj-123");

        var ok = Assert.IsType<OkObjectResult>(result);
        var payload = ok.Value!;
        Assert.True((bool)payload.GetType().GetProperty("exists")!.GetValue(payload)!);
        Assert.Equal(42, (int)payload.GetType().GetProperty("id")!.GetValue(payload)!);
        Assert.Equal(7, (int)payload.GetType().GetProperty("ownerId")!.GetValue(payload)!);
        Assert.True((bool)payload.GetType().GetProperty("isArchived")!.GetValue(payload)!);
    }

    [Fact]
    public async Task InternalServices_GetById_WhenNotFound_Returns404()
    {
        var service = new Mock<IServiceService>();
        service.Setup(s => s.GetByIdAsync("999", 0, true))
            .ReturnsAsync((false, "Service not found.", (ServiceResponse?)null));
        var controller = new InternalServicesController(service.Object);

        var result = await controller.GetById("999");

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task InternalServices_GetById_WhenFound_Returns200WithData()
    {
        var dto = new ServiceResponse
        {
            Id = 15,
            PublicId = "srv-15",
            ProjectId = 4,
            Name = "billing-api",
            Type = "web"
        };
        var service = new Mock<IServiceService>();
        service.Setup(s => s.GetByIdAsync("srv-15", 0, true))
            .ReturnsAsync((true, (string?)null, dto));
        var controller = new InternalServicesController(service.Object);

        var result = await controller.GetById("srv-15");

        var ok = Assert.IsType<OkObjectResult>(result);
        var body = Assert.IsType<ApiResponse<ServiceResponse>>(ok.Value);
        Assert.Equal(15, body.Data!.Id);
        Assert.Equal("billing-api", body.Data.Name);
    }
}
