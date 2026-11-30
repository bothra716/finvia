using Finvia.Api.Endpoints;
using Finvia.Api.Health;
using Finvia.Api.Startup;
using Finvia.Modules.Platform;
using Finvia.Modules.Security;
using Finvia.Persistence;
using Finvia.Persistence.Providers;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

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

// Schema and seed state come from migrations, applied by the same pipeline on both providers
// (`NFR-DAT-04`). A migration that fails stops the host rather than serving a half-built schema.
await app.Services.MigrateAsync();

app.MapGet("/health", () => Results.Ok(HealthResponse.Create(ModuleRegistry.All)));

// Liveness: the process answers, independent of any dependency.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });

// Readiness: every registered check must pass before the node takes traffic.
app.MapHealthChecks("/health/ready");

app.MapSessionEndpoints();
app.MapPingEndpoints();

await app.RunAsync();

/// <summary>
/// Entry point marker. Declared <c>partial</c> so integration and acceptance tests can host the
/// API in-process without duplicating its composition.
/// </summary>
public sealed partial class Program
{
}
