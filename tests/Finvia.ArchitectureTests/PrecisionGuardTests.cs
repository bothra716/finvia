using System.Text.RegularExpressions;

namespace Finvia.ArchitectureTests;

/// <summary>
/// <c>AD-14</c> and <c>08-ARCHITECTURE-DECISIONS-ADDENDUM</c> §1: no binary floating point in any
/// financial path. The guard runs on source so it fails at the first commit that introduces one,
/// before a value can reach a ledger.
/// </summary>
public sealed partial class PrecisionGuardTests
{
    [Fact]
    public void No_product_source_declares_a_binary_floating_point_value()
    {
        var offenders = new List<string>();

        foreach (var file in SourceFiles("src"))
        {
            var lines = File.ReadAllLines(file);

            for (var index = 0; index < lines.Length; index++)
            {
                if (FloatingPoint().IsMatch(lines[index]))
                {
                    var relative = Path.GetRelativePath(Repository.Root, file).Replace('\\', '/');
                    offenders.Add($"{relative}:{index + 1}: {lines[index].Trim()}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_guard_recognises_a_floating_point_declaration()
    {
        // Proves the detector works: a hot-path assertion that cannot fail is not an assertion.
        Assert.Matches(FloatingPoint(), "private double _balance;");
        Assert.Matches(FloatingPoint(), "float rate = 0.18f;");
        Assert.DoesNotMatch(FloatingPoint(), "private decimal _balance;");
    }

    private static IEnumerable<string> SourceFiles(string relativeRoot) =>
        Directory
            .EnumerateFiles(Repository.Resolve(relativeRoot), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => path, StringComparer.Ordinal);

    [GeneratedRegex(@"\b(double|float|System\.Double|System\.Single)\b", RegexOptions.CultureInvariant)]
    private static partial Regex FloatingPoint();
}
