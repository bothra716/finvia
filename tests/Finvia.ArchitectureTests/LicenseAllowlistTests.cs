using System.Text.Json;

namespace Finvia.ArchitectureTests;

/// <summary>
/// The licence allowlist gate of <c>08-ARCHITECTURE-DECISIONS-ADDENDUM</c> §6.3: every resolved package
/// has a recorded licence, every licence is on the allowed list, and no denied package is present.
/// </summary>
/// <remarks>
/// The check reads the committed <c>packages.lock.json</c> files, so it covers direct and transitive
/// packages, runs offline, and fails in the ordinary <c>dotnet test</c> step rather than in a separate
/// scanner nobody watches. A new dependency must be added to the allowlist deliberately.
/// </remarks>
public sealed class LicenseAllowlistTests
{
    private static readonly string[] DeniedByPolicy =
    [
        "MediatR",
        "AutoMapper",
        "MassTransit",
        "FluentAssertions",
        "QuestPDF",
    ];

    [Fact]
    public void Every_resolved_package_has_an_allowed_licence()
    {
        var allowlist = LoadAllowlist();
        var resolved = ResolvePackages();

        Assert.NotEmpty(resolved);

        var unknown = resolved.Where(name => !allowlist.Packages.ContainsKey(name)).ToList();

        Assert.True(
            unknown.Count == 0,
            "These packages have no recorded licence: " + string.Join(", ", unknown) +
            ". Add each to build/licence-allowlist.json after checking its licence.");

        var notAllowed = resolved
            .Select(name => (Name: name, Licence: allowlist.Packages[name]))
            .Where(package => !allowlist.AllowedLicenses.Contains(package.Licence, StringComparer.Ordinal))
            .ToList();

        Assert.True(
            notAllowed.Count == 0,
            "Licences outside the allowlist: " +
            string.Join(", ", notAllowed.Select(package => $"{package.Name}={package.Licence}")));
    }

    [Fact]
    public void The_allowlist_records_no_package_that_is_no_longer_resolved()
    {
        var allowlist = LoadAllowlist();
        var resolved = ResolvePackages().ToHashSet(StringComparer.OrdinalIgnoreCase);

        var stale = allowlist.Packages.Keys.Where(name => !resolved.Contains(name)).ToList();

        // A stale entry hides a licence change from review: the package disappears, nobody removes the
        // row, and the next reader believes the allowlist describes reality.
        Assert.True(stale.Count == 0, "Remove these unneeded allowlist entries: " + string.Join(", ", stale));
    }

    [Fact]
    public void No_package_denied_by_the_addendum_is_present()
    {
        var resolved = ResolvePackages();

        foreach (var denied in DeniedByPolicy)
        {
            Assert.DoesNotContain(resolved, name => string.Equals(name, denied, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void Every_project_commits_its_lock_file()
    {
        var projects = Repository.LoadProjects("src")
            .Concat(Repository.LoadProjects("tests"))
            .ToList();

        foreach (var project in projects)
        {
            var lockFile = Path.ChangeExtension(project.FullPath, ".csproj");
            lockFile = Path.Combine(
                Path.GetDirectoryName(lockFile)!,
                "packages.lock.json");

            Assert.True(File.Exists(lockFile), $"{project.Name} has no packages.lock.json, so its licences cannot be checked.");
        }
    }

    private static IReadOnlyList<string> ResolvePackages()
    {
        var root = Repository.Root;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var lockFile in Directory.EnumerateFiles(root, "packages.lock.json", SearchOption.AllDirectories))
        {
            if (lockFile.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                || lockFile.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(lockFile));

            if (!document.RootElement.TryGetProperty("dependencies", out var dependencies))
            {
                continue;
            }

            foreach (var framework in dependencies.EnumerateObject())
            {
                foreach (var package in framework.Value.EnumerateObject())
                {
                    if (package.Value.TryGetProperty("resolved", out var resolved)
                        && resolved.ValueKind == JsonValueKind.String)
                    {
                        names.Add(package.Name);
                    }
                }
            }
        }

        return [.. names.Order(StringComparer.Ordinal)];
    }

    private static Allowlist LoadAllowlist()
    {
        using var document = JsonDocument.Parse(Repository.ReadText("build", "licence-allowlist.json"));
        var root = document.RootElement;

        var allowed = root.GetProperty("allowedLicenses")
            .EnumerateArray()
            .Select(element => element.GetString()!)
            .ToList();

        var packages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in root.GetProperty("packages").EnumerateObject())
        {
            packages[entry.Name] = entry.Value.GetString()!;
        }

        return new Allowlist(allowed, packages);
    }

    private sealed record Allowlist(IReadOnlyList<string> AllowedLicenses, IReadOnlyDictionary<string, string> Packages);
}
