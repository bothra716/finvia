using System.Text.RegularExpressions;
using Finvia.Modules.Platform;
using Finvia.Modules.Security;
using Finvia.Persistence;
using Finvia.Persistence.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Finvia.IntegrationTests;

/// <summary>
/// Enforces the rule that replaces default privileges: every mapped table must appear in an explicit
/// <c>GRANT … TO finvia_app</c> in <c>scripts/provision-postgres-roles.sql</c>.
/// </summary>
/// <remarks>
/// There are no <c>ALTER DEFAULT PRIVILEGES</c>, deliberately, so a new table inherits nothing. That makes
/// the migration responsible for granting its own runtime rights, and this test is what stops that being
/// forgotten: it needs no database, so it runs everywhere, including on a machine with no PostgreSQL and
/// in the ordinary unit-test job. A table added to the model without a matching grant fails here by name,
/// rather than in production with a permission denied on the first request to touch it.
/// </remarks>
public sealed class RuntimeGrantCoverageTests
{
    /// <summary>Tables the runtime role is deliberately given nothing on.</summary>
    private static readonly string[] Ungranted =
    [
        "__EFMigrationsHistory",
    ];

    [Fact]
    public void Every_mapped_table_has_an_explicit_runtime_grant_in_the_provisioning_script()
    {
        var granted = TablesIn(ReadProvisioningScript(), GrantPattern);
        var mapped = MappedTables();

        Assert.NotEmpty(mapped);

        var missing = mapped.Except(granted, StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToList();

        Assert.True(
            missing.Count == 0,
            "These mapped tables have no GRANT to finvia_app in scripts/provision-postgres-roles.sql: " +
            string.Join(", ", missing) +
            ". Add the table to the GRANT in the migration that creates it, then to the script.");

        var unexpected = granted.Except(mapped, StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToList();

        Assert.True(
            unexpected.Count == 0,
            "The provisioning script grants on tables that the model does not map: " +
            string.Join(", ", unexpected) + ".");
    }

    [Fact]
    public void The_runtime_script_never_uses_default_privileges_or_blanket_grants()
    {
        // Comments are stripped first: the header explains that default privileges are deliberately
        // absent, and a check that matched its own explanation would be useless.
        var script = string.Join(
            '\n',
            ReadProvisioningScript()
                .Split('\n')
                .Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal)));

        Assert.DoesNotContain("ALTER DEFAULT PRIVILEGES", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ON ALL TABLES", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ON ALL SEQUENCES", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ON ALL FUNCTIONS", script, StringComparison.OrdinalIgnoreCase);

        // No catalogue loop may hand out ownership or privileges: the object list is explicit.
        Assert.DoesNotContain("FOR obj IN", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_revert_script_names_the_same_tables_as_the_forward_script()
    {
        var granted = TablesIn(ReadProvisioningScript(), GrantPattern);
        var reverted = TablesIn(ReadRevertScript(), RevokePattern);

        // The revert revokes on every table including __EFMigrationsHistory, which the forward script
        // deliberately never grants, so that one is excluded before comparing.
        Assert.Equal(
            granted.OrderBy(name => name, StringComparer.Ordinal),
            reverted.Except(Ungranted, StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public void The_provisioning_script_checks_column_acls_and_grant_options_without_catalogue_false_positives()
    {
        var script = string.Join(
            '\n',
            ReadProvisioningScript()
                .Split('\n')
                .Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal)));

        // information_schema.column_privileges expands table-level grants to every column; the script
        // must inspect pg_attribute.attacl for explicit column ACLs and has_column_privilege for effective
        // column rights instead.
        Assert.DoesNotContain("information_schema.column_privileges", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("attacl", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("has_column_privilege", script, StringComparison.OrdinalIgnoreCase);

        // information_schema.role_table_grants reports is_grantable = 'YES' for the table owner's own
        // inherent rights; grant options must be checked on finvia_app and delegated relacl entries.
        Assert.DoesNotContain("information_schema.role_table_grants", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WITH GRANT OPTION", script, StringComparison.OrdinalIgnoreCase);
    }

    private static string[] MappedTables()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddFinviaPersistence(PersistenceProvider.PostgreSql, "Host=127.0.0.1;Database=finvia_test");
        services.AddPlatformModule();
        services.AddSecurityModule();

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();

        return db.Model.GetEntityTypes()
            .Select(entity => entity.GetTableName())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Except(Ungranted, StringComparer.Ordinal)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private const string GrantPattern =
        @"GRANT\s+[A-Z,\s]+?\s+ON\s+(?<objects>[^;]+?)\s+TO\s+finvia_app";

    private const string RevokePattern =
        @"REVOKE\s+ALL\s+ON\s+TABLE\s+(?<objects>[^;]+?)\s+FROM\s+finvia_app";

    /// <summary>Extracts the table names listed in the statements a pattern matches.</summary>
    /// <param name="script">The script text.</param>
    /// <param name="pattern">The statement pattern, with a named <c>objects</c> group.</param>
    /// <returns>The table names, unqualified.</returns>
    private static string[] TablesIn(string script, string pattern)
    {
        var tables = new List<string>();

        foreach (Match statement in Regex.Matches(script, pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline))
        {
            foreach (var entry in statement.Groups["objects"].Value.Split(','))
            {
                var name = entry.Trim().Trim('"');
                if (name.StartsWith("public.", StringComparison.OrdinalIgnoreCase))
                {
                    name = name["public.".Length..];
                }

                // Skips SCHEMA public, DATABASE finvia_test and FUNCTION public.x(): only bare table
                // names have no space and no parentheses.
                if (name.Length > 0
                    && !name.Contains(' ', StringComparison.Ordinal)
                    && !name.Contains('(', StringComparison.Ordinal))
                {
                    tables.Add(name.Trim('"'));
                }
            }
        }

        return tables.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static string ReadProvisioningScript() => ReadScript("provision-postgres-roles.sql");

    private static string ReadRevertScript() => ReadScript("revert-postgres-roles.sql");

    private static string ReadScript(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Finvia.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);

        var path = Path.Combine(directory!.FullName, "scripts", fileName);
        Assert.True(File.Exists(path), $"Expected the script at '{path}'.");

        return File.ReadAllText(path);
    }
}
