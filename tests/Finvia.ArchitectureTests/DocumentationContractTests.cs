using System.Text.RegularExpressions;

namespace Finvia.ArchitectureTests;

/// <summary>
/// Binds the build to the requirement baseline and the gate register of
/// <c>08-ARCHITECTURE-DECISIONS-ADDENDUM</c> §5, so a count in prose cannot drift away from the
/// identifiers that actually exist in the documents.
/// </summary>
public sealed partial class DocumentationContractTests
{
    private const string Baseline = "01-REQUIREMENTS-BASELINE.md";
    private const string Addendum = "08-ARCHITECTURE-DECISIONS-ADDENDUM.md";

    [Fact]
    public void The_baseline_contains_210_functional_requirements()
    {
        Assert.Equal(210, DistinctIds(Baseline, FunctionalRequirement()).Count);
    }

    [Fact]
    public void The_baseline_contains_27_non_functional_requirements()
    {
        // 08 §5.1 records the 26-versus-27 discrepancy: the enumeration is authoritative.
        Assert.Equal(27, DistinctIds(Baseline, NonFunctionalRequirement()).Count);
    }

    [Fact]
    public void The_baseline_contains_3_constraint_requirements()
    {
        Assert.Equal(3, DistinctIds(Baseline, ConstraintRequirement()).Count);
    }

    [Fact]
    public void The_addendum_is_marked_authoritative()
    {
        Assert.Contains("AUTHORITATIVE", Repository.ReadText(Docs(Addendum)), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_gate_named_in_the_addendum_is_defined_in_its_register()
    {
        var text = Repository.ReadText(Docs(Addendum));

        var registerStart = text.IndexOf("### 5.2 The gate register", StringComparison.Ordinal);
        var registerEnd = text.IndexOf("### 5.3", StringComparison.Ordinal);

        Assert.True(registerStart >= 0 && registerEnd > registerStart, "The gate register section is missing.");

        var defined = IdsIn(text[registerStart..registerEnd], Gate());
        var named = IdsIn(text, Gate());

        Assert.Empty(named.Except(defined, StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    private static string[] Docs(string fileName) => ["docs", "phase3-architecture", fileName];

    private static HashSet<string> DistinctIds(string fileName, Regex pattern) =>
        IdsIn(Repository.ReadText(Docs(fileName)), pattern);

    private static HashSet<string> IdsIn(string text, Regex pattern) =>
        [.. pattern.Matches(text).Select(match => match.Value)];

    [GeneratedRegex(@"\bREQ-[A-Z]{2,4}-\d{3}\b", RegexOptions.CultureInvariant)]
    private static partial Regex FunctionalRequirement();

    [GeneratedRegex(@"\bNFR-[A-Z]{2,4}-\d{2}\b", RegexOptions.CultureInvariant)]
    private static partial Regex NonFunctionalRequirement();

    [GeneratedRegex(@"\bCR-\d{2}\b", RegexOptions.CultureInvariant)]
    private static partial Regex ConstraintRequirement();

    [GeneratedRegex(@"\b(?:DG|IG|AG)-\d{2}\b", RegexOptions.CultureInvariant)]
    private static partial Regex Gate();
}
