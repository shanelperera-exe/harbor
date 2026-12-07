using Harbor.Deployment.DTOs;
using Harbor.Deployment.Models;
using Harbor.Deployment.Repositories;
using Harbor.Deployment.Kafka;
using Harbor.Contracts.Kafka;
using Microsoft.Extensions.Options;

namespace Harbor.Deployment.Services;

public class DeploymentService : IDeploymentService
{
    private readonly IDeploymentRepository repository;
    private readonly IGitHubActionsClient gitHubActionsClient;
    private readonly IOptions<GitHubActionsOptions> options;
    private readonly IInstallationTokenResolver? installationTokenResolver;
    private readonly IKafkaProducerService kafkaProducerService;
    private readonly ILogger<DeploymentService> logger;

    public DeploymentService(
        IDeploymentRepository repository,
        IGitHubActionsClient? gitHubActionsClient = null,
        IOptions<GitHubActionsOptions>? options = null,
        IInstallationTokenResolver? installationTokenResolver = null,
        IKafkaProducerService? kafkaProducerService = null,
        ILogger<DeploymentService>? logger = null)
    {
        this.repository = repository;
        this.gitHubActionsClient = gitHubActionsClient ?? new DisabledGitHubActionsClient();
        this.options = options ?? Microsoft.Extensions.Options.Options.Create(new GitHubActionsOptions());
        this.installationTokenResolver = installationTokenResolver;
        this.kafkaProducerService = kafkaProducerService ?? new DisabledKafkaProducerService();
        this.logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<DeploymentService>.Instance;
    }
    private const int MaxPageSize = 100;
    private static readonly string[] ValidEnvironmentTypes = ["Development", "Staging", "Production"];

    public async Task<DeploymentListResponse> GetHistoryAsync(int ownerId, DeploymentHistoryQuery query, bool isAdmin = false)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, MaxPageSize);
        var (items, totalCount) = await repository.GetHistoryAsync(ownerId, query.ProjectId?.Trim(), query.Environment?.Trim(), query.ServiceId?.Trim(), query.Status?.Trim(), (page - 1) * pageSize, pageSize, isAdmin);
        return new DeploymentListResponse { Items = items.Select(ToResponse).ToList(), Page = page, PageSize = pageSize, TotalCount = totalCount };
    }

    internal sealed class DisabledGitHubActionsClient : IGitHubActionsClient
    {
        public Task<WorkflowDispatchResult> DispatchAsync(WorkflowDispatchRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new WorkflowDispatchResult(false, "GitHub Actions is not configured."));
        public Task<(long RunId, string RunUrl)?> PollForRunAsync(string owner, string repository, string workflowFile, string installationToken, DateTime dispatchedAt, int timeoutSeconds = 30, CancellationToken cancellationToken = default) =>
            Task.FromResult<(long, string)?>(null);
        public Task<CiCheckResult> GetCiStatusAsync(string owner, string repository, string gitRef, string installationToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CiCheckResult("unknown"));
        public Task<string?> FetchRunLogsAsync(string owner, string repository, long runId, string installationToken, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }

    internal sealed class DisabledKafkaProducerService : IKafkaProducerService
    {
        public Task PublishDeploymentEventAsync(DeploymentLifecycleEvent @event) => Task.CompletedTask;
    }

    public async Task<DeploymentDetailsResponse?> GetDetailsAsync(string identifier, int userId, bool isAdmin = false)
    {
        var deployment = await repository.GetEntityByIdentifierAsync(identifier, userId, isAdmin);
        if (deployment is null) return null;
        var logs = await repository.GetLogsAsync(deployment.Id);

        string? deploymentUrl = deployment.DeploymentUrl;
        if (string.IsNullOrWhiteSpace(deploymentUrl))
        {
            var serviceAccess = await repository.GetServiceAccessAsync(deployment.ServiceId.ToString());
            if (serviceAccess.Exists)
            {
                var env = await repository.GetEnvironmentByNameAsync(serviceAccess.ProjectId, deployment.Environment);
                if (env != null)
                {
                    deploymentUrl = env.Value.DeploymentUrl;
                }
            }
        }

        return new DeploymentDetailsResponse
        {
            Id = deployment.Id,
            PublicId = string.IsNullOrEmpty(deployment.PublicId) ? deployment.Id.ToString() : deployment.PublicId,
            Hash = !string.IsNullOrEmpty(deployment.PublicId) && deployment.PublicId.StartsWith("dep-") ? (deployment.PublicId.Length >= 13 ? deployment.PublicId.Substring(4, 9) : deployment.PublicId.Substring(4)) : deployment.Id.ToString(),
            ServiceId = deployment.ServiceId,
            Environment = deployment.Environment,
            Version = deployment.Version,
            CommitSha = deployment.CommitSha,
            Status = deployment.Status,
            StartedAt = deployment.StartedAt,
            CompletedAt = deployment.CompletedAt,
            WorkflowFile = deployment.WorkflowFile,
            WorkflowRef = deployment.WorkflowRef,
            WorkflowRunUrl = deployment.WorkflowRunUrl,
            DeploymentUrl = deploymentUrl,
            FailureReason = string.Equals(deployment.Status, "Failed", StringComparison.OrdinalIgnoreCase) ? DeploymentLogSanitizer.Sanitize(deployment.FailureReason) : null,
            TriggerError = DeploymentLogSanitizer.Sanitize(deployment.TriggerError),
            ProjectName = deployment.ProjectName,
            ServiceName = deployment.ServiceName,
            ServiceType = deployment.ServiceType,
            UserName = deployment.UserName,
            CommitMessage = deployment.CommitMessage,
            Logs = logs.Select(log => new DeploymentLogResponse { Timestamp = log.Timestamp, Level = log.Level, Message = DeploymentLogSanitizer.Sanitize(log.Message) }).ToList()
        };
    }

    public async Task<(bool Success, string? Error, int? DeploymentId, string Status, string? CiWarning)> CreateAsync(CreateDeploymentRequest request, int ownerId, bool isAdmin)
    {
        if (string.IsNullOrWhiteSpace(request.ServiceId)) return (false, "Service is required.", null, "Failed", null);
        var serviceAccess = await repository.GetServiceAccessAsync(request.ServiceId);
        if (!serviceAccess.Exists) return (false, "Service not found.", null, "Failed", null);
        if (serviceAccess.IsArchived) return (false, "Project is archived.", null, "Failed", null);
        if (!isAdmin && serviceAccess.OwnerId != ownerId) return (false, "You do not have permission to deploy this service.", null, "Failed", null);

        var environment = await repository.GetEnvironmentByNameAsync(serviceAccess.ProjectId, request.Environment.Trim());
        if (environment is null || !environment.Value.IsActive) return (false, "The selected environment is not valid for this project.", null, "Failed", null);
        if (!ValidEnvironmentTypes.Contains(environment.Value.Type)) return (false, "The selected environment type is not supported.", null, "Failed", null);

        if (string.IsNullOrWhiteSpace(request.Version)) return (false, "Version is required.", null, "Failed", null);
        var workflowFile = await repository.GetWorkflowFileAsync(serviceAccess.RealServiceId) ?? options.Value.DefaultWorkflowFile;
        var ciRef = string.IsNullOrWhiteSpace(request.CommitSha) ? request.Branch?.Trim() : request.CommitSha.Trim();
        var dispatchRef = string.IsNullOrWhiteSpace(request.Branch) ? "main" : request.Branch.Trim();
        if (string.IsNullOrWhiteSpace(ciRef) || string.IsNullOrWhiteSpace(dispatchRef)) return (false, "A branch or commit is required.", null, "Failed", null);
        var repositoryName = await repository.GetRepositoryNameAsync(serviceAccess.RealServiceId);
        if (string.IsNullOrWhiteSpace(repositoryName) || !repositoryName.Contains('/')) return (false, "The service does not have a valid GitHub repository configured.", null, "Failed", null);

        // Resolve token early — needed for both CI gate check and workflow dispatch
        string? installationToken = null;
        try
        {
            installationToken = await installationTokenResolver?.GetInstallationTokenAsync(ownerId);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to resolve GitHub App installation token for user {OwnerId} — proceeding without CI gate check.", ownerId);
        }

        // ── CI Gate: warn if CI checks are failing on the target branch ───────────────────────────
        string? ciWarning = null;
        if (!string.IsNullOrWhiteSpace(installationToken) && request.OverrideCiGate != true)
        {
            var repoParts = repositoryName.Split('/', 2);
            var ciResult = await gitHubActionsClient.GetCiStatusAsync(repoParts[0], repoParts[1], ciRef, installationToken);
            ciWarning = ciResult.Status switch
            {
                "failing" => ciResult.Summary,
                "pending" => ciResult.Summary,
                _ => null
            };
            if (ciWarning is not null && request.OverrideCiGate != true)
                return (false, ciWarning, null, "CiGate", ciWarning);
        }

        var deployment = new DeploymentEntity
        {
            PublicId = Harbor.Common.Utilities.IdGenerator.DeploymentId(),
            ServiceId = serviceAccess.RealServiceId,
            OwnerId = ownerId,
            Environment = request.Environment.Trim(),
            Version = request.Version.Trim(),
            CommitSha = request.CommitSha?.Trim(),
            CommitMessage = request.CommitMessage?.Trim(),
            Status = "Pending",
            WorkflowFile = workflowFile,
            WorkflowRef = dispatchRef,
            StartedAt = DateTime.UtcNow
        };

        var deploymentId = await repository.CreateAsync(deployment);
        var parts = repositoryName.Split('/', 2);

        // Resolve the user's GitHub App installation token for workflow dispatch
        var result = await gitHubActionsClient.DispatchAsync(new WorkflowDispatchRequest(
            parts[0], parts[1], workflowFile, dispatchRef,
            new Dictionary<string, string>
            {
                ["environment"] = deployment.Environment,
                ["project"] = serviceAccess.ProjectId.ToString(),
                ["service"] = serviceAccess.RealServiceId.ToString(),
                ["deployment_id"] = deploymentId.ToString(),
                ["version"] = deployment.Version,
                ["commit_sha"] = deployment.CommitSha ?? string.Empty
            },
            installationToken));

        if (!result.Succeeded)
        {
            await repository.UpdateTriggerResultAsync(deploymentId, "Failed", result.Error, result.Error);
            await PublishEventAsync(
                deploymentId,
                serviceAccess.RealServiceId.ToString(),
                "Failed",
                deployment.Environment,
                deployment.Version,
                result.Error,
                publicId: deployment.PublicId,
                projectId: serviceAccess.ProjectId,
                ownerId: ownerId,
                commitSha: deployment.CommitSha,
                commitMessage: deployment.CommitMessage);
            return (true, result.Error, deploymentId, "Failed", null);
        }

        await repository.UpdateTriggerResultAsync(deploymentId, "Running", null, null);
        await PublishEventAsync(
            deploymentId,
            serviceAccess.RealServiceId.ToString(),
            "Running",
            deployment.Environment,
            deployment.Version,
            null,
            publicId: deployment.PublicId,
            projectId: serviceAccess.ProjectId,
            ownerId: ownerId,
            commitSha: deployment.CommitSha,
            commitMessage: deployment.CommitMessage);

        // ── Background: capture GitHub Actions run ID + URL for webhook correlation ──────────────
        if (!string.IsNullOrWhiteSpace(installationToken))
        {
            var captureOwner = parts[0];
            var captureRepo = parts[1];
            var captureWorkflow = workflowFile;
            var captureToken = installationToken;
            var captureDeploymentId = deploymentId;
            var captureDispatchedAt = deployment.StartedAt;
            _ = Task.Run(async () =>
            {
                try
                {
                    var run = await gitHubActionsClient.PollForRunAsync(
                        captureOwner, captureRepo, captureWorkflow, captureToken, captureDispatchedAt);
                    if (run.HasValue)
                        await repository.SetWorkflowRunAsync(captureDeploymentId, run.Value.RunId, run.Value.RunUrl);
                }
                catch (Exception ex)
                {
                    await Console.Error.WriteLineAsync($"[Harbor] Failed to capture run for deployment {captureDeploymentId}: {ex.Message}");
                }
            });
        }

        return (true, null, deploymentId, "Running", null);
    }

    public async Task<bool> UpdateStatusAsync(int deploymentId, string status, string? failureReason)
    {
        var result = await repository.UpdateTriggerResultAsync(deploymentId, status, failureReason, null);
        if (result)
        {
            try
            {
                var deployment = await repository.GetEntityByIdAsync(deploymentId);
                if (deployment != null)
                {
                    await PublishEventAsync(
                        deploymentId,
                        deployment.ServiceId.ToString(),
                        status,
                        deployment.Environment,
                        deployment.Version,
                        failureReason,
                        publicId: deployment.PublicId,
                        ownerId: deployment.OwnerId,
                        commitSha: deployment.CommitSha,
                        commitMessage: deployment.CommitMessage,
                        projectName: deployment.ProjectName,
                        serviceName: deployment.ServiceName,
                        ownerName: deployment.UserName);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to publish Kafka event during UpdateStatusAsync for deployment {DeploymentId}", deploymentId);
            }
        }
        return result;
    }

    public async Task<CiRunListResponse> GetCiRunsAsync(int ownerId, string serviceId, int page, int pageSize)
    {
        var serviceAccess = await repository.GetServiceAccessAsync(serviceId);
        if (!serviceAccess.Exists)
            return new CiRunListResponse { Items = Array.Empty<CiRunResponse>(), Page = page, PageSize = pageSize, TotalCount = 0 };

        var safePage = Math.Max(1, page);
        var safeSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var skip = (safePage - 1) * safeSize;

        var items = await repository.GetCiRunsAsync(ownerId, serviceAccess.RealServiceId, skip, safeSize);
        var total = await repository.GetCiRunsTotalCountAsync(ownerId, serviceAccess.RealServiceId);

        return new CiRunListResponse
        {
            Items = items.Select(ToCiRunResponse).ToList(),
            Page = safePage,
            PageSize = safeSize,
            TotalCount = total
        };
    }

    private static CiRunResponse ToCiRunResponse(CiRunEntity ciRun) => new()
    {
        Id = ciRun.Id,
        ServiceId = ciRun.ServiceId,
        WorkflowName = ciRun.WorkflowName,
        WorkflowFile = ciRun.WorkflowFile,
        Branch = ciRun.Branch,
        CommitSha = ciRun.CommitSha,
        Conclusion = ciRun.Conclusion,
        Status = ciRun.Status,
        GitHubRunId = ciRun.GitHubRunId,
        GitHubRunUrl = ciRun.GitHubRunUrl,
        StartedAt = ciRun.StartedAt,
        CompletedAt = ciRun.CompletedAt,
    };

    private static DeploymentResponse ToResponse(DeploymentEntity deployment) => new() { Id = deployment.Id, PublicId = string.IsNullOrEmpty(deployment.PublicId) ? deployment.Id.ToString() : deployment.PublicId, Hash = !string.IsNullOrEmpty(deployment.PublicId) && deployment.PublicId.StartsWith("dep-") ? (deployment.PublicId.Length >= 13 ? deployment.PublicId.Substring(4, 9) : deployment.PublicId.Substring(4)) : deployment.Id.ToString(), ServiceId = deployment.ServiceId, ProjectId = deployment.ProjectId, Environment = deployment.Environment, Version = deployment.Version, CommitSha = deployment.CommitSha, CommitMessage = deployment.CommitMessage, Status = deployment.Status, StartedAt = deployment.StartedAt, CompletedAt = deployment.CompletedAt, WorkflowFile = deployment.WorkflowFile, WorkflowRef = deployment.WorkflowRef, ProjectName = deployment.ProjectName, ServiceName = deployment.ServiceName, ServiceType = deployment.ServiceType, UserName = deployment.UserName, DeploymentUrl = deployment.DeploymentUrl };

    // ── Deployment rollback (2.2) ──────────────────────────────────────────────

    public Task<(bool Success, string? Error, int? DeploymentId, string Status, string? CiWarning)> RedeployAsync(int sourceDeploymentId, int ownerId, bool isAdmin)
        => RedeployAsync(sourceDeploymentId.ToString(), ownerId, isAdmin);

    public async Task<(bool Success, string? Error, int? DeploymentId, string Status, string? CiWarning)> RedeployAsync(string sourceIdentifier, int ownerId, bool isAdmin)
    {
        // Look up the source deployment — must be Succeeded
        var source = await repository.GetSucceededForRedeployAsync(sourceIdentifier);
        if (source is null)
            return (false, "Succeeded deployment not found.", null, "Failed", null);

        // Verify the caller has access to the source deployment's service
        var serviceAccess = await repository.GetServiceAccessAsync(source.ServiceId.ToString());
        if (!serviceAccess.Exists || serviceAccess.IsArchived)
            return (false, "The source deployment's service is no longer available.", null, "Failed", null);
        if (!isAdmin && serviceAccess.OwnerId != ownerId)
            return (false, "You do not have permission to redeploy this deployment.", null, "Failed", null);

        // Build a create request from the source deployment's parameters
        // OverrideCiGate = true because the previous run succeeded (CI was passing)
        var request = new CreateDeploymentRequest
        {
            ServiceId = source.ServiceId.ToString(),
            Environment = source.Environment,
            Version = source.Version,
            CommitSha = source.CommitSha,
            Branch = source.WorkflowRef,
            OverrideCiGate = true,
        };

        return await CreateAsync(request, ownerId, isAdmin: true);
    }

    private async Task PublishEventAsync(
        int deploymentId,
        string serviceId,
        string status,
        string environment,
        string version,
        string? failureReason,
        string? publicId = null,
        int? projectId = null,
        int? ownerId = null,
        string? commitSha = null,
        string? commitMessage = null,
        string? projectName = null,
        string? serviceName = null,
        string? ownerName = null)
    {
        try
        {
            var sanitizedReason = Harbor.Common.Observability.HarborSensitiveDataScrubber.Scrub(failureReason);
            var @event = new DeploymentLifecycleEvent
            {
                DeploymentId = deploymentId,
                PublicId = publicId,
                ServiceId = serviceId,
                ProjectId = projectId,
                OwnerId = ownerId,
                ProjectName = projectName,
                ServiceName = serviceName,
                OwnerName = ownerName,
                CommitSha = commitSha,
                CommitMessage = commitMessage,
                Status = status,
                Environment = environment,
                Version = version,
                Timestamp = DateTime.UtcNow,
                FailureReason = sanitizedReason
            };

            logger.LogInformation(
                "Deployment operation {DeploymentId} for service {ServiceId} in {Environment} transitioned to status {Status}. Version: {Version}. DiagnosticReason: {DiagnosticReason}",
                deploymentId,
                serviceId,
                environment,
                status,
                version,
                string.IsNullOrEmpty(sanitizedReason) ? "None" : sanitizedReason);

            Harbor.Deployment.Observability.HarborDeploymentMetrics.DeploymentsTotal
                .WithLabels(environment, status)
                .Inc();

            await kafkaProducerService.PublishDeploymentEventAsync(@event);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to publish deployment lifecycle event for deployment {DeploymentId}", deploymentId);
        }
    }

    public async Task<DashboardSummaryResponse> GetDashboardAsync(int userId, bool isAdmin = false)
    {
        var projectsTask = repository.GetDashboardProjectsAsync(userId, isAdmin);
        var deploymentsTask = repository.GetDashboardRecentDeploymentsAsync(userId, isAdmin, limit: 10);
        var metricsTask = repository.GetDashboardMetricsAsync(userId, isAdmin);

        await Task.WhenAll(projectsTask, deploymentsTask, metricsTask);

        var projects = (await projectsTask).Select(p => new DashboardProjectDto
        {
            Id = p.Id,
            PublicId = p.PublicId,
            Name = p.Name,
            Description = p.Description,
            RepositoryUrl = p.RepositoryUrl,
            OwnerId = p.OwnerId,
            CreatedAt = p.CreatedAt,
            TotalDeployments = p.TotalDeployments,
            LatestStatus = p.LatestStatus,
            LatestDeploymentTime = p.LatestDeploymentTime
        }).ToList();

        var recentDeployments = (await deploymentsTask).Select(d =>
        {
            var publicId = string.IsNullOrEmpty(d.PublicId) ? d.Id.ToString() : d.PublicId;
            var hash = !string.IsNullOrEmpty(d.PublicId) && d.PublicId.StartsWith("dep-")
                ? (d.PublicId.Length >= 13 ? d.PublicId.Substring(4, 9) : d.PublicId.Substring(4))
                : d.Id.ToString();

            return new DashboardDeploymentDto
            {
                Id = d.Id,
                PublicId = publicId,
                Hash = hash,
                ServiceId = d.ServiceId,
                ServiceName = d.ServiceName,
                ProjectId = d.ProjectId,
                ProjectName = d.ProjectName,
                Environment = d.Environment,
                Version = d.Version,
                CommitSha = d.CommitSha,
                CommitMessage = d.CommitMessage,
                Status = d.Status,
                StartedAt = d.StartedAt,
                CompletedAt = d.CompletedAt,
                UserName = d.UserName
            };
        }).ToList();

        var metricsEntity = await metricsTask;
        var metrics = new DashboardMetricsDto
        {
            TotalProjects = metricsEntity.TotalProjects,
            TotalDeployments = metricsEntity.TotalDeployments,
            SuccessfulDeployments = metricsEntity.SuccessfulDeployments,
            RunningDeployments = metricsEntity.RunningDeployments,
            FailedDeployments = metricsEntity.FailedDeployments
        };

        return new DashboardSummaryResponse
        {
            Projects = projects,
            RecentDeployments = recentDeployments,
            Metrics = metrics
        };
    }
}
