using Microsoft.EntityFrameworkCore;

namespace Finvia.Persistence.Providers;

/// <summary>
/// Builds the provider-specific options for <see cref="FinviaDbContext"/>.
/// </summary>
/// <remarks>
/// The two providers keep separate migration assemblies because their physical mappings differ
/// (<c>08-ARCHITECTURE-DECISIONS-ADDENDUM</c> §1.2): the model is shared, the DDL is not. The same
/// pipeline applies migrations on either provider, so a company can move between them without a
/// different schema process.
/// </remarks>
public static class FinviaDbContextOptions
{
    /// <summary>Assembly holding the SQLite migrations.</summary>
    public const string SqliteMigrationsAssembly = "Finvia.Persistence.Sqlite";

    /// <summary>Assembly holding the PostgreSQL migrations.</summary>
    public const string PostgresMigrationsAssembly = "Finvia.Persistence.Postgres";

    /// <summary>Builds options for a provider and connection string.</summary>
    /// <param name="provider">The selected provider.</param>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The options.</returns>
    public static DbContextOptions<FinviaDbContext> Build(PersistenceProvider provider, string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentException("A connection string is required.", nameof(connectionString));
        }

        var builder = new DbContextOptionsBuilder<FinviaDbContext>();

        switch (provider)
        {
            case PersistenceProvider.Sqlite:
                builder.UseSqlite(connectionString, options => options.MigrationsAssembly(SqliteMigrationsAssembly));
                break;

            case PersistenceProvider.PostgreSql:
                builder.UseNpgsql(connectionString, options => options.MigrationsAssembly(PostgresMigrationsAssembly));
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unsupported provider.");
        }

        return builder.Options;
    }
}
