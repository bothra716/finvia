using Finvia.Kernel.Primitives;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Modules.Security.Infrastructure;
using Finvia.Persistence;
using Finvia.Persistence.Model;
using Finvia.Persistence.Providers;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Finvia.IntegrationTests;

/// <summary>
/// Cross-provider conformance at the model level: both providers are built from one model and must
/// differ only where the storage representation genuinely differs (<c>08</c> §1.2, §1.6).
/// </summary>
/// <remarks>
/// This runs without a database. It cannot prove that PostgreSQL executes the same SQL, which is what
/// <see cref="PostgresConformanceTests"/> is for, but it does prove that the two providers are not
/// quietly different products: same tables, same columns, same keys, same foreign keys, and a storage
/// difference only for the scaled money types.
/// </remarks>
public sealed class ProviderModelConformanceTests
{
    [Fact]
    public void Both_providers_map_the_same_tables_and_columns()
    {
        var sqlite = Describe(PersistenceProvider.Sqlite);
        var postgres = Describe(PersistenceProvider.PostgreSql);

        Assert.Equal(sqlite.Keys.Order(StringComparer.Ordinal), postgres.Keys.Order(StringComparer.Ordinal));

        foreach (var (table, columns) in sqlite)
        {
            Assert.Equal(columns, postgres[table]);
        }
    }

    [Fact]
    public void Both_providers_declare_the_same_keys_and_foreign_keys()
    {
        var sqlite = KeysAndForeignKeys(PersistenceProvider.Sqlite);
        var postgres = KeysAndForeignKeys(PersistenceProvider.PostgreSql);

        Assert.NotEmpty(sqlite);
        Assert.Equal(sqlite.Order(StringComparer.Ordinal), postgres.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_scaled_value_is_an_integer_on_sqlite_and_numeric_on_postgresql()
    {
        using var sqlite = CreateContext(PersistenceProvider.Sqlite);
        using var postgres = CreateContext(PersistenceProvider.PostgreSql);

        var scaled = new[] { typeof(Money4), typeof(Qty4), typeof(Rate6), typeof(FxRate8) };
        var found = 0;

        foreach (var entity in sqlite.Model.GetEntityTypes())
        {
            var counterpart = postgres.Model.FindEntityType(entity.Name);
            Assert.NotNull(counterpart);

            foreach (var property in entity.GetProperties().Where(property =>
                         scaled.Contains(Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType)))
            {
                found++;

                var other = counterpart.FindProperty(property.Name);
                Assert.NotNull(other);

                Assert.Equal("INTEGER", property.GetColumnType());
                Assert.StartsWith("numeric(", other.GetColumnType(), StringComparison.Ordinal);
                Assert.Equal(property.IsNullable, other.IsNullable);
                Assert.Equal(property.GetColumnName(), other.GetColumnName());
            }
        }

        Assert.True(found >= 2, $"Expected at least the statutory parameter's rate and amount; found {found}.");
    }

    [Fact]
    public void No_column_is_stored_as_floating_point_on_either_provider()
    {
        foreach (var provider in new[] { PersistenceProvider.Sqlite, PersistenceProvider.PostgreSql })
        {
            using var context = CreateContext(provider);

            foreach (var entity in context.Model.GetEntityTypes())
            {
                foreach (var property in entity.GetProperties())
                {
                    var type = property.GetColumnType();

                    Assert.DoesNotContain("REAL", type, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("double", type, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("float", type, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }

    [Fact]
    public void Every_column_name_is_snake_case_on_both_providers()
    {
        foreach (var provider in new[] { PersistenceProvider.Sqlite, PersistenceProvider.PostgreSql })
        {
            using var context = CreateContext(provider);

            foreach (var entity in context.Model.GetEntityTypes())
            {
                foreach (var property in entity.GetProperties())
                {
                    var name = property.GetColumnName();

                    Assert.Matches("^[a-z][a-z0-9_]*$", name);
                }
            }
        }
    }

    [Fact]
    public void Every_tenant_table_is_filtered_on_the_company_scope()
    {
        foreach (var provider in new[] { PersistenceProvider.Sqlite, PersistenceProvider.PostgreSql })
        {
            using var context = CreateContext(provider);

            foreach (var entity in context.Model.GetEntityTypes().Where(type => typeof(ICompanyOwned).IsAssignableFrom(type.ClrType)))
            {
                var filters = entity.GetDeclaredQueryFilters().ToList();

                Assert.True(
                    filters.Count > 0,
                    $"{entity.Name} is company owned but has no query filter, so a query could cross companies.");
            }
        }
    }

    private static FinviaDbContext CreateContext(PersistenceProvider provider) =>
        new(
            FinviaDbContextOptions.Build(provider, ConnectionString(provider)),
            new CompanyScope(),
            [new CompanyModel(), new PlatformModel(), new SecurityModel()],
            provider);

    private static string ConnectionString(PersistenceProvider provider) =>
        provider == PersistenceProvider.Sqlite
            ? "Data Source=:memory:"
            : "Host=model-only;Database=finvia;Username=model;Password=model";

    private static Dictionary<string, List<string>> Describe(PersistenceProvider provider)
    {
        using var context = CreateContext(provider);

        return context.Model
            .GetEntityTypes()
            .Where(entity => entity.GetTableName() is not null)
            .GroupBy(entity => entity.GetTableName()!)
            .ToDictionary(
                group => group.Key,
                group => group
                    .SelectMany(entity => entity.GetProperties())
                    .Select(property => property.GetColumnName())
                    .Order(StringComparer.Ordinal)
                    .ToList(),
                StringComparer.Ordinal);
    }

    private static List<string> KeysAndForeignKeys(PersistenceProvider provider)
    {
        using var context = CreateContext(provider);
        var shape = new List<string>();

        foreach (var entity in context.Model.GetEntityTypes().Where(entity => entity.GetTableName() is not null))
        {
            var key = entity.FindPrimaryKey();

            if (key is not null)
            {
                shape.Add($"{entity.GetTableName()}: pk {string.Join(",", key.Properties.Select(property => property.GetColumnName()))}");
            }

            foreach (var index in entity.GetIndexes().Where(index => index.IsUnique))
            {
                shape.Add($"{entity.GetTableName()}: uq {string.Join(",", index.Properties.Select(property => property.GetColumnName()))}");
            }

            foreach (var foreignKey in entity.GetForeignKeys())
            {
                shape.Add(
                    $"{entity.GetTableName()}: fk {string.Join(",", foreignKey.Properties.Select(property => property.GetColumnName()))}" +
                    $" -> {foreignKey.PrincipalEntityType.GetTableName()} {string.Join(",", foreignKey.PrincipalKey.Properties.Select(property => property.GetColumnName()))}" +
                    $" {(foreignKey.DeleteBehavior.ToString())}");
            }
        }

        return shape;
    }

    [Fact]
    public void Postgres_InitialCreate_rollback_script_drops_append_only_trigger_function()
    {
        using var postgres = CreateContext(PersistenceProvider.PostgreSql);
        var migrator = postgres.GetService<IMigrator>();
        var downScript = migrator.GenerateScript(
            fromMigration: "20261130122056_InitialCreate",
            toMigration: "0");

        Assert.Contains("DROP FUNCTION IF EXISTS plt_audit_event_append_only();", downScript, StringComparison.Ordinal);
    }
}
