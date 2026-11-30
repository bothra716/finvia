using Finvia.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Finvia.Api.Health;

/// <summary>Reports readiness by asking the store a question it cannot answer without a schema.</summary>
public sealed class DatabaseHealthCheck : IHealthCheck
{
    private readonly FinviaDbContext _db;

    /// <summary>Initialises the check.</summary>
    /// <param name="db">The context.</param>
    public DatabaseHealthCheck(FinviaDbContext db) => _db = db;

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var companyCount = await _db
                .Set<Persistence.Model.Company>()
                .IgnoreQueryFilters()
                .CountAsync(cancellationToken)
                .ConfigureAwait(false);

            return HealthCheckResult.Healthy($"Schema reachable; {companyCount} company row(s).");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("The store is not answering.", exception);
        }
    }
}
