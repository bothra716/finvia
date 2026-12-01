using System.Globalization;
using Finvia.Kernel.Errors;

namespace Finvia.Kernel.Primitives;

/// <summary>
/// Conversion between <see cref="decimal"/> and the scaled 64-bit integer representation.
/// </summary>
/// <remarks>
/// SQLite stores these values as scaled integers and PostgreSQL as native <c>numeric</c>
/// (<c>08-ARCHITECTURE-DECISIONS-ADDENDUM</c> §1.2). Both directions are exact for the power-of-ten
/// scale factors used here, and every cast is <c>checked</c> so an out-of-domain value cannot exist in
/// memory (§1.3 rule 4).
/// </remarks>
internal static class ScaledDecimal
{
    /// <summary>Rounds, range-checks and scales a decimal into its minor-unit integer.</summary>
    /// <param name="value">The value to convert.</param>
    /// <param name="scale">Number of decimal places to keep; a power of ten.</param>
    /// <param name="maxMagnitude">Largest permitted magnitude.</param>
    /// <param name="code">Stable error code used when the value is out of domain.</param>
    /// <param name="field">Field name reported in the error.</param>
    /// <returns>The scaled integer.</returns>
    /// <exception cref="FinviaDomainException">Thrown when the value is outside the portable domain.</exception>
    public static long ToMinorUnits(decimal value, int scale, decimal maxMagnitude, string code, string field)
    {
        var rounded = decimal.Round(value, scale, MidpointRounding.AwayFromZero);

        if (rounded > maxMagnitude || rounded < -maxMagnitude)
        {
            throw new FinviaDomainException(
                code,
                $"{field} = {rounded.ToString(CultureInfo.InvariantCulture)} is outside the portable domain " +
                $"±{maxMagnitude.ToString(CultureInfo.InvariantCulture)}.");
        }

        return checked((long)(rounded * PowerOfTen(scale)));
    }

    /// <summary>Validates that raw scaled units lie within the symmetric portable domain.</summary>
    /// <param name="units">The scaled integer.</param>
    /// <param name="minUnits">Smallest permitted scaled integer.</param>
    /// <param name="maxUnits">Largest permitted scaled integer.</param>
    /// <param name="maxMagnitude">Largest permitted decimal magnitude.</param>
    /// <param name="scale">Number of decimal places encoded.</param>
    /// <param name="code">Stable error code used when the value is out of domain.</param>
    /// <param name="field">Field name reported in the error.</param>
    /// <returns>The validated scaled integer.</returns>
    /// <exception cref="FinviaDomainException">Thrown when the value is outside the portable domain.</exception>
    public static long EnsureInRange(
        long units,
        long minUnits,
        long maxUnits,
        decimal maxMagnitude,
        int scale,
        string code,
        string field)
    {
        if (units < minUnits || units > maxUnits)
        {
            throw new FinviaDomainException(
                code,
                $"{field} = {Format(units, scale)} is outside the portable domain " +
                $"±{maxMagnitude.ToString(CultureInfo.InvariantCulture)}.");
        }

        return units;
    }

    /// <summary>Expands a scaled integer back into its decimal value.</summary>
    /// <param name="minorUnits">The scaled integer.</param>
    /// <param name="scale">Number of decimal places encoded.</param>
    /// <returns>The exact decimal value.</returns>
    public static decimal FromMinorUnits(long minorUnits, int scale) => minorUnits / PowerOfTen(scale);

    /// <summary>Formats a scaled integer with every decimal place, using the invariant culture.</summary>
    /// <param name="minorUnits">The scaled integer.</param>
    /// <param name="scale">Number of decimal places encoded.</param>
    /// <returns>The canonical text, for example <c>1300.0000</c>.</returns>
    public static string Format(long minorUnits, int scale) =>
        FromMinorUnits(minorUnits, scale).ToString("F" + scale.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static decimal PowerOfTen(int scale) => scale switch
    {
        4 => 10_000m,
        6 => 1_000_000m,
        8 => 100_000_000m,
        _ => throw new ArgumentOutOfRangeException(nameof(scale), scale, "Only the approved scales are supported."),
    };
}
