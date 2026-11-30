namespace Finvia.ArchitectureTests;

/// <summary>
/// Guards the M1 foundation: the module dependency rule, the dual-provider migration contract, and the
/// precision types the whole product will use.
/// </summary>
public sealed class M1FoundationTests
{
    private static readonly string[] AllowedModuleReferences =
    [
        "Finvia.Contracts",
        "Finvia.Kernel",
        "Finvia.Persistence",
    ];

    [Fact]
    public void A_module_references_only_the_shared_foundation()
    {
        var modules = Repository
            .LoadProjects("src")
            .Where(project => Repository.IsModule(project.Name))
            .Where(project => !project.Name.EndsWith("Fixture", StringComparison.Ordinal));

        foreach (var module in modules)
        {
            var unexpected = module.References
                .Where(reference => !AllowedModuleReferences.Contains(reference, StringComparer.Ordinal))
                .ToList();

            Assert.True(
                unexpected.Count == 0,
                $"{module.Name} references {string.Join(", ", unexpected)}; a module may reference only " +
                $"{string.Join(", ", AllowedModuleReferences)} and never another module.");
        }
    }

    [Fact]
    public void Both_providers_carry_a_migration_assembly()
    {
        var projects = Repository.LoadProjects("src");

        Assert.Contains(projects, project => project.Name == "Finvia.Persistence.Sqlite");
        Assert.Contains(projects, project => project.Name == "Finvia.Persistence.Postgres");

        foreach (var assemblyName in new[] { "Finvia.Persistence.Sqlite", "Finvia.Persistence.Postgres" })
        {
            var migrations = Directory
                .EnumerateFiles(Repository.Resolve("src", assemblyName, "Migrations"), "*InitialCreate.cs")
                .ToList();

            Assert.True(migrations.Count > 0, $"{assemblyName} has no initial migration.");
        }
    }

    [Fact]
    public void The_runtime_host_can_locate_both_migration_assemblies()
    {
        var api = Assert.Single(Repository.LoadProjects("src"), project => project.Name == "Finvia.Api");

        Assert.Contains("Finvia.Persistence.Sqlite", api.References);
        Assert.Contains("Finvia.Persistence.Postgres", api.References);
    }

    [Fact]
    public void The_sqlite_migration_stores_money_as_a_scaled_integer()
    {
        var migration = File.ReadAllText(InitialMigration("Finvia.Persistence.Sqlite"));

        // TEXT for money would sort lexicographically and drift on SUM (08 §1.1); REAL would be binary
        // floating point, which the precision rule forbids outright.
        Assert.Contains("value_amount = table.Column<long>(type: \"INTEGER\"", migration, StringComparison.Ordinal);
        Assert.Contains("value_rate = table.Column<long>(type: \"INTEGER\"", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("value_amount = table.Column<decimal>", migration, StringComparison.Ordinal);
    }

    [Fact]
    public void Both_migrations_carry_the_isolation_and_audit_guards()
    {
        var sqlite = File.ReadAllText(InitialMigration("Finvia.Persistence.Sqlite"));
        var postgres = File.ReadAllText(InitialMigration("Finvia.Persistence.Postgres"));

        Assert.Contains("AUDIT_APPEND_ONLY", sqlite, StringComparison.Ordinal);
        Assert.Contains("COMPANY_MISMATCH", sqlite, StringComparison.Ordinal);

        Assert.Contains("AUDIT_APPEND_ONLY", postgres, StringComparison.Ordinal);
        Assert.Contains("ENABLE ROW LEVEL SECURITY", postgres, StringComparison.Ordinal);
        Assert.Contains("FORCE ROW LEVEL SECURITY", postgres, StringComparison.Ordinal);
        Assert.Contains("app.company_id", postgres, StringComparison.Ordinal);
    }

    [Fact]
    public void The_precision_types_live_in_the_kernel()
    {
        foreach (var type in new[] { "Money4", "Qty4", "Rate6", "FxRate8", "Ulid" })
        {
            var path = Repository.Resolve("src", "Finvia.Kernel", "Primitives", type + ".cs");
            Assert.True(File.Exists(path), $"{type} is missing from the kernel.");
        }
    }

    [Fact]
    public void The_architecture_documents_still_define_the_m1_contract()
    {
        var roadmap = Repository.ReadText("docs", "phase3-architecture", "07-DEVELOPMENT-ROADMAP.md");

        foreach (var component in new[]
        {
            "Command bus",
            "Outbox",
            "Audit",
            "Identity",
            "Authorisation",
            "Company isolation",
            "Parameter store",
            "Precision",
            "Period model",
            "Dual provider",
        })
        {
            Assert.Contains(component, roadmap, StringComparison.Ordinal);
        }
    }

    private static string InitialMigration(string assemblyName) =>
        Directory
            .EnumerateFiles(Repository.Resolve("src", assemblyName, "Migrations"), "*InitialCreate.cs")
            .Single(path => !path.EndsWith(".Designer.cs", StringComparison.Ordinal));
}
