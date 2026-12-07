using System.Text;
using Harbor.Reporting.Messaging;
using Harbor.Reporting.Models;
using Harbor.Reporting.Services;
using Harbor.Reporting.Workers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Harbor.Reporting.IntegrationTests;

public class ReportingApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string JwtSecret = "reporting-integration-test-signing-key-32chars";
    public const string JwtIssuer = "harbor-auth-test";
    public const string JwtAudience = "harbor-web-test";

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("harbor_reporting_test")
        .WithUsername("harbor_test")
        .WithPassword("harbor_test")
        .Build();

    public string ConnectionString => _db.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _db.StartAsync();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await using var setup = new NpgsqlCommand("""
            CREATE TABLE IF NOT EXISTS "AuditLogs" (
                "Id" SERIAL PRIMARY KEY,
                "Timestamp" TIMESTAMPTZ NOT NULL DEFAULT now(),
                "Actor" VARCHAR(100) NOT NULL,
                "Action" VARCHAR(100) NOT NULL,
                "Target" VARCHAR(100) NOT NULL,
                "IpAddress" VARCHAR(50) NOT NULL,
                "Severity" VARCHAR(50) NOT NULL,
                "Details" TEXT
            );
            """, conn);
        await setup.ExecuteNonQueryAsync();
    }

    public new async Task DisposeAsync()
    {
        await _db.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JWT_SECRET"] = JwtSecret,
                ["JWT_ISSUER"] = JwtIssuer,
                ["JWT_AUDIENCE"] = JwtAudience,
                ["ConnectionStrings:HarborDb"] = ConnectionString,
                ["DisableHttpsRedirection"] = "true"
            });
        });

        builder.ConfigureServices(services =>
        {
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = JwtIssuer,
                    ValidAudience = JwtAudience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSecret))
                };
            });

            // Avoid outbound HTTP / Kafka connections during isolated integration tests.
            services.RemoveAll<IDeploymentReportFallbackClient>();
            services.AddSingleton<IDeploymentReportFallbackClient, NullDeploymentReportFallbackClient>();

            var backgroundTypes = new HashSet<Type>
            {
                typeof(ReportingDeploymentEventConsumer),
                typeof(ReportingDomainEventConsumer),
                typeof(NativeLogPollerWorker)
            };
            var toRemove = services
                .Where(d => d.ServiceType == typeof(IHostedService) &&
                            d.ImplementationType != null &&
                            backgroundTypes.Contains(d.ImplementationType))
                .ToList();
            foreach (var descriptor in toRemove)
            {
                services.Remove(descriptor);
            }
        });
    }

    private sealed class NullDeploymentReportFallbackClient : IDeploymentReportFallbackClient
    {
        public Task<IReadOnlyList<DeploymentReportEntity>> GetReportRowsAsync(
            int userId,
            bool isAdmin,
            string? projectId,
            string? environment,
            string? status,
            DateTime? startDate,
            DateTime? endDate) =>
            Task.FromResult<IReadOnlyList<DeploymentReportEntity>>(Array.Empty<DeploymentReportEntity>());
    }
}
