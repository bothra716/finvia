using Finvia.Kernel.Errors;

namespace Finvia.Kernel.Primitives;

/// <summary>
/// A base-currency amount, exact to four decimal places.
/// </summary>
/// <remarks>
/// <para>
/// The value is a scaled 64-bit integer, so equality, ordering, grouping and aggregation are the same
/// for every reader — the application, a raw SQL query, the read-only endpoint or a BI tool
/// (<c>08-ARCHITECTURE-DECISIONS-ADDENDUM</c> §1.2). <see cref="decimal"/> is never used as a key or a
/// hash input in its place (§1.5).
/// </para>
/// <para>
/// The portable domain is ±922 337 203 685 477.5807, the range that both <c>numeric(19,4)</c> and a
/// scaled <see cref="long"/> accept (§1.4). Construction outside it throws rather than saturating.
/// </para>
/// </remarks>
public readonly struct Money4 : IComparable<Money4>, IEquatable<Money4>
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

    private Money4(long minorUnits) => _minorUnits = minorUnits;

    /// <summary>Gets the additive identity.</summary>
    public static Money4 Zero => default;

    /// <summary>Gets the value as a scaled integer.</summary>
    public long MinorUnits => _minorUnits;

    /// <summary>Gets the value as a decimal.</summary>
    public decimal Amount => ScaledDecimal.FromMinorUnits(_minorUnits, Scale);

    /// <summary>Gets a value indicating whether the amount is zero.</summary>
    public bool IsZero => _minorUnits == 0;

    /// <summary>Gets a value indicating whether the amount is below zero.</summary>
    public bool IsNegative => _minorUnits < 0;

    /// <summary>Wraps an already-scaled integer.</summary>
    /// <param name="minorUnits">The scaled integer.</param>
    /// <returns>The amount.</returns>
    /// <exception cref="FinviaDomainException">Thrown when <paramref name="minorUnits"/> is outside the portable domain.</exception>
    public static Money4 FromMinorUnits(long minorUnits) =>
        new(ScaledDecimal.EnsureInRange(
            minorUnits,
            MinMinorUnits,
            MaxMinorUnits,
            MaxValue,
            Scale,
            FinviaErrorCodes.MoneyOutOfRange,
            "amount"));

    /// <summary>Creates an amount from a decimal, rounding to four places.</summary>
    /// <param name="amount">The value; rounding is away from zero at the fifth place.</param>
    /// <param name="field">Field name reported when the value is out of domain.</param>
    /// <returns>The exact amount.</returns>
    /// <exception cref="FinviaDomainException">Thrown when the value is outside the portable domain.</exception>
    public static Money4 FromDecimal(decimal amount, string field = "amount") =>
        new(ScaledDecimal.ToMinorUnits(amount, Scale, MaxValue, FinviaErrorCodes.MoneyOutOfRange, field));

    /// <inheritdoc />
    public int CompareTo(Money4 other) => _minorUnits.CompareTo(other._minorUnits);

    /// <inheritdoc />
    public bool Equals(Money4 other) => _minorUnits == other._minorUnits;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Money4 other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _minorUnits.GetHashCode();

    /// <inheritdoc />
    public override string ToString() => ScaledDecimal.Format(_minorUnits, Scale);

    /// <summary>Adds two amounts.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The sum.</returns>
    public static Money4 operator +(Money4 left, Money4 right) => FromMinorUnits(checked(left._minorUnits + right._minorUnits));

    /// <summary>Subtracts one amount from another.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The difference.</returns>
    public static Money4 operator -(Money4 left, Money4 right) => FromMinorUnits(checked(left._minorUnits - right._minorUnits));

    /// <summary>Negates an amount.</summary>
    /// <param name="value">The value to negate.</param>
    /// <returns>The negated amount.</returns>
    public static Money4 operator -(Money4 value) => FromMinorUnits(checked(-value._minorUnits));

    /// <summary>Compares two amounts.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when equal.</returns>
    public static bool operator ==(Money4 left, Money4 right) => left.Equals(right);

    /// <summary>Compares two amounts.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when different.</returns>
    public static bool operator !=(Money4 left, Money4 right) => !left.Equals(right);

    /// <summary>Compares two amounts.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is smaller.</returns>
    public static bool operator <(Money4 left, Money4 right) => left.CompareTo(right) < 0;

    /// <summary>Compares two amounts.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is larger.</returns>
    public static bool operator >(Money4 left, Money4 right) => left.CompareTo(right) > 0;

    /// <summary>Compares two amounts.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is not larger.</returns>
    public static bool operator <=(Money4 left, Money4 right) => left.CompareTo(right) <= 0;

    /// <summary>Compares two amounts.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left is not smaller.</returns>
    public static bool operator >=(Money4 left, Money4 right) => left.CompareTo(right) >= 0;
}
