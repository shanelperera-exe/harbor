using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Harbor.Reporting.DTOs;
using Npgsql;

namespace Harbor.Reporting.IntegrationTests;

[Collection("DatabaseIntegration")]
public class DeploymentReportDataIntegrationTests : IClassFixture<ReportingApiFactory>, IAsyncLifetime
{
    private readonly ReportingApiFactory _factory;
    private readonly HttpClient _client;

    private const int User1Id = 101;
    private const int User2Id = 102;

    public DeploymentReportDataIntegrationTests(ReportingApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        await using var conn = new NpgsqlConnection(_factory.ConnectionString);
        await conn.OpenAsync();

        await using var cleanCmd = new NpgsqlCommand("""
            TRUNCATE TABLE "DeploymentReadModels";
            """, conn);
        await cleanCmd.ExecuteNonQueryAsync();

        // Seed DeploymentReadModels matching Harbor.Reporting's CQRS read model schema:
        // Dep 1001: Project 1, Production, Succeeded, Started 2026-03-01 10:00, Completed 10:10 (duration 600s)
        // Dep 1002: Project 1, Production, Failed,    Started 2026-03-02 11:00, Completed 11:02 (duration 120s)
        // Dep 1003: Project 1, Staging,    Succeeded, Started 2026-03-03 12:00, Completed 12:05 (duration 300s)
        // Dep 1004: Project 1, Production, Running,   Started 2026-03-04 13:00, Completed NULL  (duration null)
        // Dep 1005: Project 2, Production, Succeeded, Started 2026-03-05 14:00, Completed 14:10 (duration 600s)
        await using var seedReadModels = new NpgsqlCommand("""
            INSERT INTO "DeploymentReadModels"
            ("Id", "PublicId", "ServiceId", "ProjectId", "OwnerId", "ProjectName", "ServiceName", "UserName", "Environment", "Version", "CommitSha", "CommitMessage", "Status", "StartedAt", "CompletedAt", "FailureReason")
            VALUES
            (1001, 'dep-1001', 10, 1, 101, 'Project Alpha', 'Alpha Api', 'developer1', 'Production', '1.0.0', 'sha1', 'feat: init',    'Succeeded', '2026-03-01 10:00:00+00', '2026-03-01 10:10:00+00', NULL),
            (1002, 'dep-1002', 10, 1, 101, 'Project Alpha', 'Alpha Api', 'developer1', 'Production', '1.0.1', 'sha2', 'fix: bug',      'Failed',    '2026-03-02 11:00:00+00', '2026-03-02 11:02:00+00', 'Build timeout'),
            (1003, 'dep-1003', 10, 1, 101, 'Project Alpha', 'Alpha Api', 'developer1', 'Staging',    '1.0.2', 'sha3', 'feat: staging', 'Succeeded', '2026-03-03 12:00:00+00', '2026-03-03 12:05:00+00', NULL),
            (1004, 'dep-1004', 10, 1, 101, 'Project Alpha', 'Alpha Api', 'developer1', 'Production', '1.0.3', 'sha4', 'chore: wip',    'Running',   '2026-03-04 13:00:00+00', NULL,                     NULL),
            (1005, 'dep-1005', 20, 2, 102, 'Project Beta',  'Beta Api',  'developer2', 'Production', '2.0.0', 'sha5', 'feat: beta',    'Succeeded', '2026-03-05 14:00:00+00', '2026-03-05 14:10:00+00', NULL);
            """, conn);
        await seedReadModels.ExecuteNonQueryAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private void AuthenticateClient(int userId, string role = "User")
    {
        var token = TestJwtFactory.CreateToken(userId, role);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    [Fact]
    public async Task Scenario1_GenerateReport_ReturnsAllAccessibleDeploymentsWithStatistics()
    {
        AuthenticateClient(User1Id);

        var response = await _client.GetAsync("/api/reports/deployments");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<DeploymentReportResponse>();
        Assert.NotNull(report);
        Assert.Equal(4, report.Items.Count);
        Assert.Equal(4, report.Statistics.TotalDeployments);
        Assert.Equal(2, report.Statistics.SuccessfulDeployments);
        Assert.Equal(1, report.Statistics.FailedDeployments);
        Assert.Equal(50.0, report.Statistics.SuccessRate);
        Assert.Equal(340.0, report.Statistics.AverageDurationSeconds);
    }

    [Fact]
    public async Task Scenario2_FilterByProject_WhenFilteringByNumericId_ReturnsOnlyProjectDeployments()
    {
        AuthenticateClient(User1Id);

        var response = await _client.GetAsync("/api/reports/deployments?projectId=1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<DeploymentReportResponse>();
        Assert.NotNull(report);
        Assert.Equal(4, report.Items.Count);
        Assert.All(report.Items, item => Assert.Equal("Project Alpha", item.ProjectName));
    }

    [Fact]
    public async Task Scenario2_FilterByProject_WhenFilteringByUnknownProjectId_ReturnsEmpty()
    {
        AuthenticateClient(User1Id);

        var response = await _client.GetAsync("/api/reports/deployments?projectId=prj-alpha-123");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<DeploymentReportResponse>();
        Assert.NotNull(report);
        Assert.Empty(report.Items);
    }

    [Fact]
    public async Task Scenario3_FilterByEnvironment_ReturnsOnlyMatchingEnvironment()
    {
        AuthenticateClient(User1Id);

        var response = await _client.GetAsync("/api/reports/deployments?environment=Staging");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<DeploymentReportResponse>();
        Assert.NotNull(report);
        Assert.Single(report.Items);
        Assert.Equal("Staging", report.Items[0].Environment);
        Assert.Equal(1, report.Statistics.TotalDeployments);
        Assert.Equal(1, report.Statistics.SuccessfulDeployments);
        Assert.Equal(100.0, report.Statistics.SuccessRate);
        Assert.Equal(300.0, report.Statistics.AverageDurationSeconds);
    }

    [Fact]
    public async Task Scenario3_FilterByEnvironment_IsCaseInsensitive()
    {
        AuthenticateClient(User1Id);

        var response = await _client.GetAsync("/api/reports/deployments?environment=production");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<DeploymentReportResponse>();
        Assert.NotNull(report);
        Assert.Equal(3, report.Items.Count);
        Assert.All(report.Items, item => Assert.Equal("Production", item.Environment));
    }

    [Fact]
    public async Task Scenario4_FilterByStatus_ReturnsOnlyMatchingStatus()
    {
        AuthenticateClient(User1Id);

        var response = await _client.GetAsync("/api/reports/deployments?status=Failed");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<DeploymentReportResponse>();
        Assert.NotNull(report);
        Assert.Single(report.Items);
        Assert.Equal("Failed", report.Items[0].Status);
        Assert.Equal("Build timeout", report.Items[0].FailureReason);
        Assert.Equal(1, report.Statistics.TotalDeployments);
        Assert.Equal(0, report.Statistics.SuccessfulDeployments);
        Assert.Equal(1, report.Statistics.FailedDeployments);
        Assert.Equal(0.0, report.Statistics.SuccessRate);
        Assert.Equal(120.0, report.Statistics.AverageDurationSeconds);
    }

    [Fact]
    public async Task Scenario5_FilterByDateRange_IncludesDeploymentsWithinDateRange()
    {
        AuthenticateClient(User1Id);

        var response = await _client.GetAsync("/api/reports/deployments?startDate=2026-03-01&endDate=2026-03-02");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<DeploymentReportResponse>();
        Assert.NotNull(report);
        Assert.Equal(2, report.Items.Count);
        Assert.Contains(report.Items, i => i.Id == 1001);
        Assert.Contains(report.Items, i => i.Id == 1002);
    }

    [Fact]
    public async Task Scenario6_CalculateDeploymentStatistics_ComputesTotalSuccessfulFailedAndSuccessRate()
    {
        AuthenticateClient(User1Id);

        var response = await _client.GetAsync("/api/reports/deployments?environment=Production");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<DeploymentReportResponse>();
        Assert.NotNull(report);
        Assert.Equal(3, report.Statistics.TotalDeployments);
        Assert.Equal(1, report.Statistics.SuccessfulDeployments);
        Assert.Equal(1, report.Statistics.FailedDeployments);
        Assert.Equal(33.3, report.Statistics.SuccessRate);
    }

    [Fact]
    public async Task Scenario7_CalculateAverageDuration_ComputesAverageOverCompletedDeploymentsOnly()
    {
        AuthenticateClient(User1Id);

        var response = await _client.GetAsync("/api/reports/deployments?environment=Production");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<DeploymentReportResponse>();
        Assert.NotNull(report);
        Assert.Equal(360.0, report.Statistics.AverageDurationSeconds);
    }

    [Fact]
    public async Task Scenario8_NoMatchingDeployments_ReturnsEmptyResultAndZeroStatistics()
    {
        AuthenticateClient(User1Id);

        var response = await _client.GetAsync("/api/reports/deployments?environment=NonExistent");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<DeploymentReportResponse>();
        Assert.NotNull(report);
        Assert.Empty(report.Items);
        Assert.Equal(0, report.Statistics.TotalDeployments);
        Assert.Equal(0, report.Statistics.SuccessfulDeployments);
        Assert.Equal(0, report.Statistics.FailedDeployments);
        Assert.Equal(0.0, report.Statistics.SuccessRate);
        Assert.Null(report.Statistics.AverageDurationSeconds);
    }

    [Fact]
    public async Task Scenario_CombinedFilters_ProjectEnvironmentStatus_ReturnsMatchingSubset()
    {
        AuthenticateClient(User1Id);

        var response = await _client.GetAsync("/api/reports/deployments?projectId=1&environment=Production&status=Succeeded");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<DeploymentReportResponse>();
        Assert.NotNull(report);
        Assert.Single(report.Items);
        Assert.Equal(1001, report.Items[0].Id);
        Assert.Equal(1, report.Statistics.TotalDeployments);
        Assert.Equal(1, report.Statistics.SuccessfulDeployments);
        Assert.Equal(100.0, report.Statistics.SuccessRate);
    }

    [Fact]
    public async Task Scenario_OwnershipIsolation_NonAdminOnlyViewsOwnProjectDeployments()
    {
        AuthenticateClient(User2Id);

        var response = await _client.GetAsync("/api/reports/deployments");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<DeploymentReportResponse>();
        Assert.NotNull(report);
        Assert.Single(report.Items);
        Assert.Equal(1005, report.Items[0].Id);
        Assert.Equal("Project Beta", report.Items[0].ProjectName);
    }

    [Fact]
    public async Task Scenario_AdminAccess_AdminViewsDeploymentsAcrossAllProjects()
    {
        AuthenticateClient(userId: 1, role: "Admin");

        var response = await _client.GetAsync("/api/reports/deployments");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<DeploymentReportResponse>();
        Assert.NotNull(report);
        Assert.Equal(5, report.Items.Count);
        Assert.Equal(5, report.Statistics.TotalDeployments);
        Assert.Equal(3, report.Statistics.SuccessfulDeployments);
        Assert.Equal(1, report.Statistics.FailedDeployments);
        Assert.Equal(60.0, report.Statistics.SuccessRate);
    }
}
