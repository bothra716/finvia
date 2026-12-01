using Finvia.Kernel.Errors;

namespace Finvia.Kernel.Primitives;

/// <summary>
/// A foreign-exchange rate, exact to eight decimal places.
/// </summary>
/// <remarks>
/// Matches <c>numeric(19,8)</c>; the portable maximum is <c>long.MaxValue / 10^8</c>
/// (<c>08-ARCHITECTURE-DECISIONS-ADDENDUM</c> §1.4).
/// </remarks>
public readonly struct FxRate8 : IComparable<FxRate8>, IEquatable<FxRate8>
{
    /// <summary>Number of decimal places carried.</summary>
    public const int Scale = 8;

    /// <summary>Largest value the type represents, identical on both providers.</summary>
    public const decimal MaxValue = 92_233_720_368.54775807m;

    /// <summary>Smallest permitted nano-unit integer, symmetric with <see cref="MaxNanoUnits"/>.</summary>
    public const long MinNanoUnits = -long.MaxValue;

    /// <summary>Largest permitted nano-unit integer.</summary>
    public const long MaxNanoUnits = long.MaxValue;

    private readonly long _minorUnits;

    private FxRate8(long minorUnits) => _minorUnits = minorUnits;

    /// <summary>Gets the value as a scaled integer at 10^8.</summary>
    public long NanoUnits => _minorUnits;

    /// <summary>Gets the value as a decimal.</summary>
    public decimal Value => ScaledDecimal.FromMinorUnits(_minorUnits, Scale);

    /// <summary>Wraps an already-scaled integer.</summary>
    /// <param name="nanoUnits">The scaled integer at 10^8.</param>
    /// <returns>The rate.</returns>
    /// <exception cref="FinviaDomainException">Thrown when <paramref name="nanoUnits"/> is outside the portable domain.</exception>
    public static FxRate8 FromNanoUnits(long nanoUnits) =>
        new(ScaledDecimal.EnsureInRange(
            nanoUnits,
            MinNanoUnits,
            MaxNanoUnits,
            MaxValue,
            Scale,
            FinviaErrorCodes.FxRateOutOfRange,
            "fxRate"));

    /// <summary>Creates a rate from a decimal, rounding to eight places.</summary>
    /// <param name="value">The rate, for example <c>83.125</c> rupees per dollar.</param>
    /// <param name="field">Field name reported when the value is out of domain.</param>
    /// <returns>The exact rate.</returns>
    /// <exception cref="FinviaDomainException">Thrown when the value is outside the portable domain.</exception>
    public static FxRate8 FromDecimal(decimal value, string field = "fxRate") =>
        new(ScaledDecimal.ToMinorUnits(value, Scale, MaxValue, FinviaErrorCodes.FxRateOutOfRange, field));

    /// <inheritdoc />
    public int CompareTo(FxRate8 other) => _minorUnits.CompareTo(other._minorUnits);

    /// <inheritdoc />
    public bool Equals(FxRate8 other) => _minorUnits == other._minorUnits;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is FxRate8 other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _minorUnits.GetHashCode();

    /// <inheritdoc />
    public override string ToString() => ScaledDecimal.Format(_minorUnits, Scale);

    /// <summary>Compares two rates.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when equal.</returns>
    public static bool operator ==(FxRate8 left, FxRate8 right) => left.Equals(right);

    /// <summary>Compares two rates.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when different.</returns>
    public static bool operator !=(FxRate8 left, FxRate8 right) => !left.Equals(right);

    /// <summary>Compares two rates.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is smaller.</returns>
    public static bool operator <(FxRate8 left, FxRate8 right) => left.CompareTo(right) < 0;

    /// <summary>Compares two rates.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is larger.</returns>
    public static bool operator >(FxRate8 left, FxRate8 right) => left.CompareTo(right) > 0;

    /// <summary>Compares two rates.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is not larger.</returns>
    public static bool operator <=(FxRate8 left, FxRate8 right) => left.CompareTo(right) <= 0;

    /// <summary>Compares two rates.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is not smaller.</returns>
    public static bool operator >=(FxRate8 left, FxRate8 right) => left.CompareTo(right) >= 0;
}
