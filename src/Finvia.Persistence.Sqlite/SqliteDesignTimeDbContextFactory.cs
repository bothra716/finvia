using Finvia.Modules.Platform.Infrastructure;
using Finvia.Modules.Security.Infrastructure;
using Finvia.Persistence.Model;
using Finvia.Persistence.Providers;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Finvia.Persistence.Sqlite;

/// <summary>
/// Builds the context at design time so migrations can be generated for SQLite.
/// </summary>
/// <remarks>
/// The connection string here is never used to reach data: migration generation reads the model, not a
/// database. The model is the same one the host builds, because it is composed from the very same
/// module contributors.
/// </remarks>
public sealed class SqliteDesignTimeDbContextFactory : IDesignTimeDbContextFactory<FinviaDbContext>
{
    /// <inheritdoc />
    public FinviaDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<FinviaDbContext>()
            .UseSqlite(
                "Data Source=finvia-design.db;Foreign Keys=True",
                sqlite => sqlite.MigrationsAssembly(FinviaDbContextOptions.SqliteMigrationsAssembly))
            .Options;

        return new FinviaDbContext(
            options,
            new CompanyScope(),
            [new CompanyModel(), new PlatformModel(), new SecurityModel()],
            PersistenceProvider.Sqlite);
    }
}
