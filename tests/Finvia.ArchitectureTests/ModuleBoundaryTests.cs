namespace Finvia.ArchitectureTests;

public sealed class ModuleBoundaryTests
{
    private static readonly string[] ExpectedModules =
    [
        "Finvia.Modules.Accounting",
        "Finvia.Modules.Banking",
        "Finvia.Modules.DataManagement",
        "Finvia.Modules.Documents",
        "Finvia.Modules.Interop",
        "Finvia.Modules.Inventory",
        "Finvia.Modules.Manufacturing",
        "Finvia.Modules.Orders",
        "Finvia.Modules.Payroll",
        "Finvia.Modules.Platform",
        "Finvia.Modules.Reporting",
        "Finvia.Modules.Security",
        "Finvia.Modules.Tax",
    ];

    [Fact]
    public void No_module_references_another_module()
    {
        var violations = ModuleBoundaryRule.FindViolations(Repository.LoadProjects("src"));

        Assert.Empty(violations);
    }

    [Fact]
    public void The_boundary_rule_detects_a_forbidden_reference()
    {
        // The guard is proved by a deliberate violation, not by the real solution happening to be clean.
        var violations = ModuleBoundaryRule.FindViolations(Repository.LoadProjects("tests/Fixtures"));

        var violation = Assert.Single(violations);
        Assert.Equal("Finvia.Modules.FixtureBeta -> Finvia.Modules.FixtureAlpha", violation);
    }

    [Fact]
    public void The_thirteen_modules_match_the_architecture_registry()
    {
        var modules = Repository
            .LoadProjects("src")
            .Select(project => project.Name)
            .Where(Repository.IsModule)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(ExpectedModules, modules);
    }

    [Fact]
    public void Every_module_references_the_kernel_and_contracts_only()
    {
        var modules = Repository
            .LoadProjects("src")
            .Where(project => Repository.IsModule(project.Name));

        foreach (var module in modules)
        {
            Assert.Contains("Finvia.Kernel", module.References);
            Assert.Contains("Finvia.Contracts", module.References);
        }
    }

    [Fact]
    public void The_kernel_and_contracts_depend_on_no_module()
    {
        var core = Repository
            .LoadProjects("src")
            .Where(project => project.Name is "Finvia.Kernel" or "Finvia.Contracts");

        foreach (var project in core)
        {
            Assert.DoesNotContain(project.References, Repository.IsModule);
        }
    }

    [Fact]
    public void The_api_composes_every_module()
    {
        var api = Assert.Single(
            Repository.LoadProjects("src"),
            project => project.Name == "Finvia.Api");

        foreach (var module in ExpectedModules)
        {
            Assert.Contains(module, api.References);
        }
    }
}
