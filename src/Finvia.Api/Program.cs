using Finvia.Api.Health;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy("The API process is running."));

builder.Services.AddSingleton(ModuleRegistry.All);

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(HealthResponse.Create(ModuleRegistry.All)));

// Liveness: the process answers, independent of any dependency.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });

// Readiness: every registered check must pass before the node takes traffic.
app.MapHealthChecks("/health/ready");

await app.RunAsync();

/// <summary>
/// Entry point marker. Declared <c>partial</c> so integration and acceptance tests can host the
/// API in-process without duplicating its composition.
/// </summary>
public sealed partial class Program
{
}
