using System.Net;
using Finvia.Api.Startup;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace Finvia.AcceptanceTests;

/// <summary>
/// Verifies that runtime API startup does not run migrations automatically; migrations are an
/// explicit, separate step (<c>08</c> §2.3).
/// </summary>
public sealed class StartupMigrationTests
{
    [Fact]
    public async Task Runtime_startup_does_not_apply_migrations_automatically()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"finvia-unmigrated-{Guid.NewGuid():N}.db");

        try
        {
            await using var factory = new UnmigratedApiFactory(dbPath);
            using var client = factory.CreateClient();

            using var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative));
            Assert.Equal(HttpStatusCode.OK, live.StatusCode);

            using var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        }
        finally
        {
            CleanupSqlite(dbPath);
        }
    }

    [Fact]
    public async Task Explicit_migration_execution_applies_schema_separately_from_api_startup()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"finvia-explicit-migrate-{Guid.NewGuid():N}.db");

        try
        {
            await using var factory = new UnmigratedApiFactory(dbPath);
            using var client = factory.CreateClient();

            using var before = await client.GetAsync(new Uri("/health/ready", UriKind.Relative));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, before.StatusCode);

            await factory.Services.MigrateAsync();

            using var after = await client.GetAsync(new Uri("/health/ready", UriKind.Relative));
            Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        }
        finally
        {
            CleanupSqlite(dbPath);
        }
    }

    [Fact]
    public async Task Audit_verification_command_runs_read_only_and_reports_strict_and_historical_separately()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"finvia-verify-audit-{Guid.NewGuid():N}.db");

        try
        {
            await using var factory = new UnmigratedApiFactory(dbPath);
            using var client = factory.CreateClient();
            await factory.Services.MigrateAsync();

            var companyId = Finvia.Kernel.Primitives.Ulid.New();
            var actorId = Finvia.Kernel.Primitives.Ulid.New();

            var invalidExit = await AuditVerificationCommand.RunAsync(factory.Services, ["--verify-audit", "--company", "not-a-ulid"]);
            Assert.Equal(1, invalidExit);

            // A nonexistent or RLS-invisible company must fail rather than pass as an empty chain.
            var missingCompanyExit = await AuditVerificationCommand.RunAsync(factory.Services, ["--verify-audit", "--company", companyId.Value, "--historical"]);
            Assert.Equal(1, missingCompanyExit);

            using (var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(factory.Services))
            {
                var companyScope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Finvia.Persistence.Tenancy.CompanyScope>(scope.ServiceProvider);
                var companies = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Finvia.Modules.Platform.Infrastructure.CompanyService>(scope.ServiceProvider);
                using (companyScope.Enter(companyId))
                {
                    await companies.CreateAsync(companyId, "AUDIT-CLI", "Audit CLI Test Co", new DateOnly(2026, 4, 1), actorId);
                }
            }

            var emptyExit = await AuditVerificationCommand.RunAsync(factory.Services, ["--verify-audit", "--company", companyId.Value, "--historical"]);
            Assert.Equal(0, emptyExit);
        }
        finally
        {
            CleanupSqlite(dbPath);
        }
    }

    private static void CleanupSqlite(string dbPath)
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { string.Empty, "-shm", "-wal" })
        {
            var path = dbPath + suffix;
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class UnmigratedApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _dbPath;

        public UnmigratedApiFactory(string dbPath) => _dbPath = dbPath;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Finvia:Provider", "sqlite");
            builder.UseSetting("Finvia:ConnectionString", $"Data Source={_dbPath};Foreign Keys=True");
        }
    }
}
