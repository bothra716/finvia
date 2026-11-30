using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Finvia.ArchitectureTests;

/// <summary>
/// Enforces <c>08-ARCHITECTURE-DECISIONS-ADDENDUM</c> §6.1: reproducible restore, exact pins and
/// central version management.
/// </summary>
public sealed partial class BuildConfigurationTests
{
    [Fact]
    public void The_sdk_is_pinned_to_the_net_10_band_with_patch_roll_forward()
    {
        using var document = JsonDocument.Parse(Repository.ReadText("global.json"));
        var sdk = document.RootElement.GetProperty("sdk");

        Assert.StartsWith("10.", sdk.GetProperty("version").GetString(), StringComparison.Ordinal);
        Assert.Equal("latestPatch", sdk.GetProperty("rollForward").GetString());
        Assert.False(sdk.GetProperty("allowPrerelease").GetBoolean());
    }

    [Fact]
    public void Central_package_management_is_enabled()
    {
        var props = XDocument.Parse(Repository.ReadText("Directory.Packages.props"));

        var enabled = props.Descendants()
            .SingleOrDefault(element => element.Name.LocalName == "ManagePackageVersionsCentrally");

        Assert.NotNull(enabled);
        Assert.Equal("true", enabled.Value, ignoreCase: true);
    }

    [Fact]
    public void Every_central_package_version_is_an_exact_version()
    {
        var props = XDocument.Parse(Repository.ReadText("Directory.Packages.props"));

        var offenders = props.Descendants()
            .Where(element => element.Name.LocalName == "PackageVersion")
            .Select(element => new
            {
                Package = element.Attribute("Include")?.Value,
                Version = element.Attribute("Version")?.Value,
            })
            .Where(entry => entry.Version is null || !ExactVersion().IsMatch(entry.Version))
            .Select(entry => $"{entry.Package}={entry.Version}")
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void No_project_declares_a_package_version_inline()
    {
        var projects = Repository.LoadProjects("src").Concat(Repository.LoadProjects("tests"));

        var offenders = projects
            .SelectMany(project => XDocument.Load(project.FullPath)
                .Descendants()
                .Where(element => element.Name.LocalName == "PackageReference")
                .Where(element => element.Attribute("Version") is not null)
                .Select(element => $"{project.Name}: {element.Attribute("Include")?.Value}"))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_project_has_a_committed_lock_file()
    {
        var projects = Repository.LoadProjects("src").Concat(Repository.LoadProjects("tests"));

        var missing = projects
            .Where(project => !File.Exists(Path.Combine(Path.GetDirectoryName(project.FullPath)!, "packages.lock.json")))
            .Select(project => project.Name)
            .ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void Locked_restore_is_enabled_for_the_solution()
    {
        var props = Repository.ReadText("Directory.Build.props");

        Assert.Contains("<RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>", props, StringComparison.Ordinal);
        Assert.Contains("RestoreLockedMode", props, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.\-]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex ExactVersion();
}
