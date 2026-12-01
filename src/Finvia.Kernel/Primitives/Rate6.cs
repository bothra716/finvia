using Finvia.Kernel.Errors;

namespace Finvia.Kernel.Primitives;

/// <summary>
/// A unit rate or statutory percentage, exact to six decimal places.
/// </summary>
/// <remarks>
/// Nine significant digits, six decimals: 18.000000% GST and 1.000000% TDS are both representable
/// without rounding, and the domain matches <c>numeric(9,6)</c> on both providers
/// (<c>08-ARCHITECTURE-DECISIONS-ADDENDUM</c> §1.2).
/// </remarks>
public readonly struct Rate6 : IComparable<Rate6>, IEquatable<Rate6>
{
    /// <summary>Number of decimal places carried.</summary>
    public const int Scale = 6;

    /// <summary>Largest value the type represents, identical on both providers.</summary>
    public const decimal MaxValue = 999.999999m;

    /// <summary>Smallest permitted micro-unit integer.</summary>
    public const long MinMicroUnits = -999_999_999L;

    /// <summary>Largest permitted micro-unit integer.</summary>
    public const long MaxMicroUnits = 999_999_999L;

    private readonly long _minorUnits;

    private Rate6(long minorUnits) => _minorUnits = minorUnits;

    /// <summary>Gets the additive identity.</summary>
    public static Rate6 Zero => default;

    /// <summary>Gets the value as a scaled integer at 10^6.</summary>
    public long MicroUnits => _minorUnits;

    /// <summary>Gets the value as a decimal.</summary>
    public decimal Value => ScaledDecimal.FromMinorUnits(_minorUnits, Scale);

    /// <summary>Gets a value indicating whether the rate is zero.</summary>
    public bool IsZero => _minorUnits == 0;

    /// <summary>Wraps an already-scaled integer.</summary>
    /// <param name="microUnits">The scaled integer at 10^6.</param>
    /// <returns>The rate.</returns>
    /// <exception cref="FinviaDomainException">Thrown when <paramref name="microUnits"/> is outside the portable domain.</exception>
    public static Rate6 FromMicroUnits(long microUnits) =>
        new(ScaledDecimal.EnsureInRange(
            microUnits,
            MinMicroUnits,
            MaxMicroUnits,
            MaxValue,
            Scale,
            FinviaErrorCodes.RateOutOfRange,
            "rate"));

    /// <summary>Creates a rate from a decimal, rounding to six places.</summary>
    /// <param name="value">The percentage value, for example <c>18</c> for 18%.</param>
    /// <param name="field">Field name reported when the value is out of domain.</param>
    /// <returns>The exact rate.</returns>
    /// <exception cref="FinviaDomainException">Thrown when the value is outside the portable domain.</exception>
    public static Rate6 FromDecimal(decimal value, string field = "rate") =>
        new(ScaledDecimal.ToMinorUnits(value, Scale, MaxValue, FinviaErrorCodes.RateOutOfRange, field));

    /// <inheritdoc />
    public int CompareTo(Rate6 other) => _minorUnits.CompareTo(other._minorUnits);

    /// <inheritdoc />
    public bool Equals(Rate6 other) => _minorUnits == other._minorUnits;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Rate6 other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _minorUnits.GetHashCode();

    /// <inheritdoc />
    public override string ToString() => ScaledDecimal.Format(_minorUnits, Scale);

    /// <summary>Compares two rates.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when equal.</returns>
    public static bool operator ==(Rate6 left, Rate6 right) => left.Equals(right);

    /// <summary>Compares two rates.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when different.</returns>
    public static bool operator !=(Rate6 left, Rate6 right) => !left.Equals(right);

    /// <summary>Compares two rates.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is smaller.</returns>
    public static bool operator <(Rate6 left, Rate6 right) => left.CompareTo(right) < 0;

    /// <summary>Compares two rates.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is larger.</returns>
    public static bool operator >(Rate6 left, Rate6 right) => left.CompareTo(right) > 0;

    /// <summary>Compares two rates.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is not larger.</returns>
    public static bool operator <=(Rate6 left, Rate6 right) => left.CompareTo(right) <= 0;

    /// <summary>Compares two rates.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is not smaller.</returns>
    public static bool operator >=(Rate6 left, Rate6 right) => left.CompareTo(right) >= 0;
}
