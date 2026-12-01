using Finvia.Kernel.Errors;

namespace Finvia.Kernel.Primitives;

/// <summary>
/// A stock or measure quantity, exact to four decimal places.
/// </summary>
/// <remarks>
/// Same representation and portable domain as <see cref="Money4"/>
/// (<c>08-ARCHITECTURE-DECISIONS-ADDENDUM</c> §1.2); the distinct type prevents an amount being added
/// to a quantity, which is the mistake a bare <see cref="decimal"/> invites.
/// </remarks>
public readonly struct Qty4 : IComparable<Qty4>, IEquatable<Qty4>
{
    /// <summary>Number of decimal places carried.</summary>
    public const int Scale = 4;

    /// <summary>Largest value the type represents, identical on both providers.</summary>
    public const decimal MaxValue = 922_337_203_685_477.5807m;

    /// <summary>Smallest permitted minor-unit integer, symmetric with <see cref="MaxMinorUnits"/>.</summary>
    public const long MinMinorUnits = -long.MaxValue;

    /// <summary>Largest permitted minor-unit integer.</summary>
    public const long MaxMinorUnits = long.MaxValue;

    private readonly long _minorUnits;

    private Qty4(long minorUnits) => _minorUnits = minorUnits;

    /// <summary>Gets the additive identity.</summary>
    public static Qty4 Zero => default;

    /// <summary>Gets the value as a scaled integer.</summary>
    public long MinorUnits => _minorUnits;

    /// <summary>Gets the value as a decimal.</summary>
    public decimal Quantity => ScaledDecimal.FromMinorUnits(_minorUnits, Scale);

    /// <summary>Gets a value indicating whether the quantity is zero.</summary>
    public bool IsZero => _minorUnits == 0;

    /// <summary>Gets a value indicating whether the quantity is below zero.</summary>
    public bool IsNegative => _minorUnits < 0;

    /// <summary>Wraps an already-scaled integer.</summary>
    /// <param name="minorUnits">The scaled integer.</param>
    /// <returns>The quantity.</returns>
    /// <exception cref="FinviaDomainException">Thrown when <paramref name="minorUnits"/> is outside the portable domain.</exception>
    public static Qty4 FromMinorUnits(long minorUnits) =>
        new(ScaledDecimal.EnsureInRange(
            minorUnits,
            MinMinorUnits,
            MaxMinorUnits,
            MaxValue,
            Scale,
            FinviaErrorCodes.QuantityOutOfRange,
            "quantity"));

    /// <summary>Creates a quantity from a decimal, rounding to four places.</summary>
    /// <param name="quantity">The value; rounding is away from zero at the fifth place.</param>
    /// <param name="field">Field name reported when the value is out of domain.</param>
    /// <returns>The exact quantity.</returns>
    /// <exception cref="FinviaDomainException">Thrown when the value is outside the portable domain.</exception>
    public static Qty4 FromDecimal(decimal quantity, string field = "quantity") =>
        new(ScaledDecimal.ToMinorUnits(quantity, Scale, MaxValue, FinviaErrorCodes.QuantityOutOfRange, field));

    /// <inheritdoc />
    public int CompareTo(Qty4 other) => _minorUnits.CompareTo(other._minorUnits);

    /// <inheritdoc />
    public bool Equals(Qty4 other) => _minorUnits == other._minorUnits;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Qty4 other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _minorUnits.GetHashCode();

    /// <inheritdoc />
    public override string ToString() => ScaledDecimal.Format(_minorUnits, Scale);

    /// <summary>Adds two quantities.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The sum.</returns>
    public static Qty4 operator +(Qty4 left, Qty4 right) => FromMinorUnits(checked(left._minorUnits + right._minorUnits));

    /// <summary>Subtracts one quantity from another.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The difference.</returns>
    public static Qty4 operator -(Qty4 left, Qty4 right) => FromMinorUnits(checked(left._minorUnits - right._minorUnits));

    /// <summary>Negates a quantity.</summary>
    /// <param name="value">The value to negate.</param>
    /// <returns>The negated quantity.</returns>
    public static Qty4 operator -(Qty4 value) => FromMinorUnits(checked(-value._minorUnits));

    /// <summary>Compares two quantities.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when equal.</returns>
    public static bool operator ==(Qty4 left, Qty4 right) => left.Equals(right);

    /// <summary>Compares two quantities.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when different.</returns>
    public static bool operator !=(Qty4 left, Qty4 right) => !left.Equals(right);

    /// <summary>Compares two quantities.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is smaller.</returns>
    public static bool operator <(Qty4 left, Qty4 right) => left.CompareTo(right) < 0;

    /// <summary>Compares two quantities.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is larger.</returns>
    public static bool operator >(Qty4 left, Qty4 right) => left.CompareTo(right) > 0;

    /// <summary>Compares two quantities.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is not larger.</returns>
    public static bool operator <=(Qty4 left, Qty4 right) => left.CompareTo(right) <= 0;

    /// <summary>Compares two quantities.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is not smaller.</returns>
    public static bool operator >=(Qty4 left, Qty4 right) => left.CompareTo(right) >= 0;
}
