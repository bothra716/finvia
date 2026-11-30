using Finvia.Modules.FixtureAlpha;

namespace Finvia.Modules.FixtureBeta;

/// <summary>
/// Test-only marker that deliberately references another module project. It must never be part of the
/// production graph; the architecture test asserts that the rule flags exactly this edge.
/// </summary>
public static class BetaMarker
{
    public static string AlphaName => AlphaMarker.Name;
}
