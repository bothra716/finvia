using System.Xml.Linq;

namespace Finvia.ArchitectureTests;

/// <summary>One project in the build graph, with the projects it references.</summary>
internal sealed record ProjectNode(string Name, string FullPath, IReadOnlyList<string> References);

/// <summary>Locates the repository and reads the real build graph from disk.</summary>
internal static class Repository
{
    private const string ModulePrefix = "Finvia.Modules.";

    public static string Root { get; } = FindRoot();

    public static string Resolve(params string[] segments) =>
        Path.Combine([Root, .. segments]);

    public static string ReadText(params string[] segments) =>
        File.ReadAllText(Resolve(segments));

    public static IReadOnlyList<ProjectNode> LoadProjects(string relativeRoot)
    {
        var directory = Resolve(relativeRoot.Split('/'));

        return [.. Directory
            .EnumerateFiles(directory, "*.csproj", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(LoadProject)];
    }

    public static bool IsModule(string projectName) =>
        projectName.StartsWith(ModulePrefix, StringComparison.OrdinalIgnoreCase);

    private static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
        || path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    private static ProjectNode LoadProject(string path)
    {
        var document = XDocument.Load(path);

        var references = document
            .Descendants()
            .Where(element => element.Name.LocalName == "ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => Path.GetFileNameWithoutExtension(value!.Replace('\\', '/')))
            .ToList();

        return new ProjectNode(Path.GetFileNameWithoutExtension(path), path, references);
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Finvia.slnx"))
                || File.Exists(Path.Combine(directory.FullName, "Finvia.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            "Repository root not found: no Finvia.slnx above the test output directory.");
    }
}

/// <summary>
/// The module-boundary rule of <c>02-SYSTEM-ARCHITECTURE</c> §2.3: no module project may reference
/// another module project. Cross-module calls go through <c>Finvia.Contracts</c>.
/// </summary>
internal static class ModuleBoundaryRule
{
    public static IReadOnlyList<string> FindViolations(IEnumerable<ProjectNode> projects)
    {
        var nodes = projects.ToList();
        var moduleNames = nodes
            .Where(node => Repository.IsModule(node.Name))
            .Select(node => node.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var violations = new List<string>();

        foreach (var node in nodes.Where(node => Repository.IsModule(node.Name)))
        {
            foreach (var reference in node.References)
            {
                if (Repository.IsModule(reference) && moduleNames.Contains(reference))
                {
                    violations.Add($"{node.Name} -> {reference}");
                }
            }
        }

        return violations;
    }
}
