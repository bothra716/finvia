namespace Finvia.Modules.FixtureAlpha;

/// <summary>
/// Test-only marker. Together with <c>Finvia.Modules.FixtureBeta</c> it proves that the
/// module-boundary rule actually detects a forbidden reference, rather than merely passing because
/// the real solution happens to be clean.
/// </summary>
public static class AlphaMarker
{
    public const string Name = "alpha";
}
