using Finvia.Api.Endpoints;
using Finvia.Api.Health;
using Finvia.Modules.Platform;
using Finvia.Modules.Security;
using Finvia.Persistence;
using Finvia.Persistence.Providers;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Finvia.Api.Startup;

/// <summary>Composes the Finvia HTTP API host without executing database migrations.</summary>
public static class ApiHost
{
    /// <summary>Builds and maps the Finvia API <see cref="WebApplication"/>.</summary>
    /// <param name="args">Command-line arguments and configuration overrides.</param>
    /// <returns>The configured <see cref="WebApplication"/>.</returns>
    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        var provider = string.Equals(
            builder.Configuration["Finvia:Provider"] ?? "sqlite",
            "postgres",
            StringComparison.OrdinalIgnoreCase)
            ? PersistenceProvider.PostgreSql
            : PersistenceProvider.Sqlite;

        var connectionString = builder.Configuration["Finvia:ConnectionString"]
            ?? "Data Source=finvia.db;Foreign Keys=True";

        builder.Services.AddFinviaPersistence(provider, connectionString);
        builder.Services.AddPlatformModule();
        builder.Services.AddSecurityModule();

        builder.Services
            .AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy("The API process is running."))
            .AddCheck<DatabaseHealthCheck>("database");

        builder.Services.AddSingleton(ModuleRegistry.All);

        var app = builder.Build();

        app.MapGet("/health", () => Results.Ok(HealthResponse.Create(ModuleRegistry.All)));

        // Liveness: the process answers, independent of any dependency.
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });

        // Readiness: every registered check must pass before the node takes traffic.
        app.MapHealthChecks("/health/ready");

        app.MapSessionEndpoints();
        app.MapPingEndpoints();

        return app;
    }
}
