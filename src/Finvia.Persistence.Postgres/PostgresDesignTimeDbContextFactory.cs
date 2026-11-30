using Finvia.Modules.Platform.Infrastructure;
using Finvia.Modules.Security.Infrastructure;
using Finvia.Persistence.Model;
using Finvia.Persistence.Providers;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Finvia.Persistence.Postgres;

/// <summary>
/// Builds the context at design time so migrations can be generated for PostgreSQL.
/// </summary>
public sealed class PostgresDesignTimeDbContextFactory : IDesignTimeDbContextFactory<FinviaDbContext>
{
    /// <inheritdoc />
    public FinviaDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<FinviaDbContext>()
            .UseNpgsql(
                "Host=localhost;Database=finvia_design;Username=finvia",
                npgsql => npgsql.MigrationsAssembly(FinviaDbContextOptions.PostgresMigrationsAssembly))
            .Options;

        return new FinviaDbContext(
            options,
            new CompanyScope(),
            [new CompanyModel(), new PlatformModel(), new SecurityModel()],
            PersistenceProvider.PostgreSql);
    }
}
