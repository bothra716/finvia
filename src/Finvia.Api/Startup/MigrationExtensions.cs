using Finvia.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Api.Startup;

/// <summary>Applies the provider's migrations when invoked explicitly by the migration owner.</summary>
/// <remarks>
/// The schema is the migration history, on both providers, applied by one command
/// (<c>NFR-DAT-04</c>). Runtime API startup does not call this; migrations run under owner
/// credentials before the runtime application role starts serving traffic.
/// </remarks>
public static class MigrationExtensions
{
    /// <summary>Applies pending migrations in a dedicated scope.</summary>
    /// <param name="services">The host's service provider.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the schema is current.</returns>
    public static async Task MigrateAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
        await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }
}
