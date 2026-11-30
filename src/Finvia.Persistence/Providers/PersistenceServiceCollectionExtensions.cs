using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Finvia.Persistence.Providers;

/// <summary>Registers the shared context and its scope for a host.</summary>
public static class PersistenceServiceCollectionExtensions
{
    /// <summary>Registers the context for one provider and connection string.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="provider">The selected provider.</param>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The same collection, for chaining.</returns>
    public static IServiceCollection AddFinviaPersistence(
        this IServiceCollection services,
        PersistenceProvider provider,
        string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddSingleton(typeof(PersistenceProvider), provider);
        services.AddScoped<CompanyScope>();

        services.AddDbContext<FinviaDbContext>(options =>
        {
            switch (provider)
            {
                case PersistenceProvider.Sqlite:
                    options.UseSqlite(
                        connectionString,
                        sqlite => sqlite.MigrationsAssembly(FinviaDbContextOptions.SqliteMigrationsAssembly));
                    break;

                case PersistenceProvider.PostgreSql:
                    options.UseNpgsql(
                        connectionString,
                        npgsql => npgsql.MigrationsAssembly(FinviaDbContextOptions.PostgresMigrationsAssembly));
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unsupported provider.");
            }
        });

        return services;
    }
}
