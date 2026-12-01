using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;

namespace Finvia.UnitTests;

/// <summary>
/// Verifies that every scaled-decimal primitive enforces symmetric portable boundaries across both
/// <c>FromDecimal</c> and raw-unit constructors (<c>08</c> §1.4).
/// </summary>
public sealed class ScaledDecimalBoundaryTests
{
    [Fact]
    public void Money4_rejects_long_min_value_and_arithmetic_crossing_min_minor_units()
    {
        var min = Money4.FromMinorUnits(Money4.MinMinorUnits);
        var max = Money4.FromMinorUnits(Money4.MaxMinorUnits);

        Assert.Equal(-Money4.MaxValue, min.Amount);
        Assert.Equal(Money4.MaxValue, max.Amount);
        Assert.Equal(min, -max);
        Assert.Equal(max, -min);

        var ex = Assert.Throws<FinviaDomainException>(() => Money4.FromMinorUnits(long.MinValue));
        Assert.Equal(FinviaErrorCodes.MoneyOutOfRange, ex.Code);

        var arith = Assert.Throws<FinviaDomainException>(() => _ = min - Money4.FromMinorUnits(1));
        Assert.Equal(FinviaErrorCodes.MoneyOutOfRange, arith.Code);
    }

    [Fact]
    public void Qty4_rejects_long_min_value_and_arithmetic_crossing_min_minor_units()
    {
        var min = Qty4.FromMinorUnits(Qty4.MinMinorUnits);
        var max = Qty4.FromMinorUnits(Qty4.MaxMinorUnits);

        Assert.Equal(-Qty4.MaxValue, min.Quantity);
        Assert.Equal(Qty4.MaxValue, max.Quantity);

        var ex = Assert.Throws<FinviaDomainException>(() => Qty4.FromMinorUnits(long.MinValue));
        Assert.Equal(FinviaErrorCodes.QuantityOutOfRange, ex.Code);

        var arith = Assert.Throws<FinviaDomainException>(() => _ = min - Qty4.FromMinorUnits(1));
        Assert.Equal(FinviaErrorCodes.QuantityOutOfRange, arith.Code);
    }

    [Theory]
    [InlineData(1_000_000_000L)]
    [InlineData(-1_000_000_000L)]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public void Rate6_rejects_micro_units_outside_portable_domain(long microUnits)
    {
        var ex = Assert.Throws<FinviaDomainException>(() => Rate6.FromMicroUnits(microUnits));
        Assert.Equal(FinviaErrorCodes.RateOutOfRange, ex.Code);
    }

    [Fact]
    public void Rate6_accepts_exact_boundary_micro_units()
    {
        var min = Rate6.FromMicroUnits(Rate6.MinMicroUnits);
        var max = Rate6.FromMicroUnits(Rate6.MaxMicroUnits);

        Assert.Equal(-Rate6.MaxValue, min.Value);
        Assert.Equal(Rate6.MaxValue, max.Value);
    }

    [Fact]
    public void FxRate8_rejects_long_min_value_nano_units()
    {
        var min = FxRate8.FromNanoUnits(FxRate8.MinNanoUnits);
        var max = FxRate8.FromNanoUnits(FxRate8.MaxNanoUnits);

        Assert.Equal(-FxRate8.MaxValue, min.Value);
        Assert.Equal(FxRate8.MaxValue, max.Value);

        var ex = Assert.Throws<FinviaDomainException>(() => FxRate8.FromNanoUnits(long.MinValue));
        Assert.Equal(FinviaErrorCodes.FxRateOutOfRange, ex.Code);
    }
}
