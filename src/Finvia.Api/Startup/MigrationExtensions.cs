using Finvia.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Api.Startup;

/// <summary>Applies the provider's migrations at host start.</summary>
/// <remarks>
/// The schema is the migration history, on both providers, applied by one command
/// (<c>NFR-DAT-04</c>). A failure here stops the host: serving against a half-applied schema would make
/// every later failure look like a data defect.
/// </remarks>
public static class MigrationExtensions
{
    /// <summary>Applies pending migrations in a dedicated scope.</summary>
    /// <param name="services">The host's service provider.</param>
    /// <returns>A task that completes when the schema is current.</returns>
    public static async Task MigrateAsync(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
        await db.Database.MigrateAsync().ConfigureAwait(false);
    }
}
