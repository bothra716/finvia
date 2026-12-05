using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;

namespace Finvia.UnitTests;

public sealed class PrecisionTests
{
    [Theory]
    [InlineData("1300", "1300.0000")]
    [InlineData("-0.00001", "0.0000")]
    [InlineData("0.00005", "0.0001")]
    [InlineData("922337203685477.5807", "922337203685477.5807")]
    public void Money4_rounds_to_four_places_and_prints_every_place(string input, string expected)
    {
        var money = Money4.FromDecimal(decimal.Parse(input, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(expected, money.ToString());
    }

    [Fact]
    public void Money4_normalises_negative_zero()
    {
        var negativeZero = Money4.FromDecimal(-0.00001m);

        Assert.True(negativeZero.IsZero);
        Assert.Equal(0, negativeZero.MinorUnits);
        Assert.Equal("0.0000", negativeZero.ToString());
    }

    [Fact]
    public void Money4_refuses_a_value_outside_the_portable_domain()
    {
        var refusal = Assert.Throws<FinviaDomainException>(
            () => Money4.FromDecimal(Money4.MaxValue + 1m));

        Assert.Equal(FinviaErrorCodes.MoneyOutOfRange, refusal.Code);
    }

    [Fact]
    public void Money4_equality_and_order_follow_the_scaled_integer()
    {
        var one = Money4.FromDecimal(1.5m);
        var same = Money4.FromDecimal(1.5000m);
        var larger = Money4.FromDecimal(10m);

        Assert.Equal(one, same);
        Assert.Equal(one.GetHashCode(), same.GetHashCode());
        Assert.True(one < larger);
        Assert.True(larger > same);
        Assert.True(one <= same);
        Assert.True(one >= same);
    }

    [Fact]
    public void Money4_addition_and_subtraction_are_exact()
    {
        var total = Money4.FromDecimal(100_531.0000m) + Money4.FromDecimal(-531.0000m);
        var difference = Money4.FromDecimal(0.0001m) - Money4.FromDecimal(0.0002m);

        Assert.Equal("100000.0000", total.ToString());
        Assert.Equal("-0.0001", difference.ToString());
    }

    [Fact]
    public void Money4_is_stored_as_minor_units()
    {
        Assert.Equal(13_000_000, Money4.FromDecimal(1300m).MinorUnits);
        Assert.Equal(13_000_000, Money4.FromMinorUnits(13_000_000).MinorUnits);
    }

    [Fact]
    public void Rate6_holds_six_decimals_within_nine_digits()
    {
        Assert.Equal("18.000000", Rate6.FromDecimal(18m).ToString());
        Assert.Equal("1.000000", Rate6.FromDecimal(1m).ToString());
        Assert.Equal(18_000_000, Rate6.FromDecimal(18m).MicroUnits);

        var refusal = Assert.Throws<FinviaDomainException>(() => Rate6.FromDecimal(1000m));
        Assert.Equal(FinviaErrorCodes.RateOutOfRange, refusal.Code);
    }

    [Fact]
    public void Qty4_and_FxRate8_keep_their_own_scales()
    {
        Assert.Equal("2.5000", Qty4.FromDecimal(2.5m).ToString());
        Assert.Equal("83.12500000", FxRate8.FromDecimal(83.125m).ToString());
        Assert.Equal(8_312_500_000, FxRate8.FromDecimal(83.125m).NanoUnits);
    }

    [Fact]
    public void Quantity_and_money_are_distinct_types_over_the_same_representation()
    {
        // The types exist so that an amount cannot be added to a quantity: the compiler refuses the
        // mistake a bare decimal invites.
        var quantity = Qty4.FromDecimal(3m);
        var money = Money4.FromDecimal(3m);

        Assert.NotEqual(typeof(Money4), typeof(Qty4));
        Assert.Equal(money.MinorUnits, quantity.MinorUnits);
        Assert.Equal("3.0000", money.ToString());
        Assert.Equal("3.0000", quantity.ToString());
    }

    [Fact]
    [Trait("Decision", "AD-15")]
    public void AD_15_quantity_adjustment_preserves_one_minor_unit_at_the_portable_limit()
    {
        var opening = Qty4.FromDecimal(922_337_203_685_477.5807m);
        var correction = Qty4.FromDecimal(-0.0001m);
        var adjusted = opening + correction;
        var reversed = adjusted - correction;

        Assert.True(correction.IsNegative);
        Assert.True(adjusted < opening);
        Assert.True(opening > adjusted);
        Assert.Equal(922_337_203_685_477.5806m, adjusted.Quantity);
        Assert.True((reversed - opening).IsZero);
        Assert.Equal(Qty4.Zero, reversed - opening);
        Assert.Equal(new[] { adjusted, opening }, new HashSet<Qty4> { opening, adjusted, reversed }.Order());
    }

    [Fact]
    [Trait("Decision", "AD-18")]
    public void AD_18_rate_thresholds_round_and_group_exactly_on_both_sides_of_zero()
    {
        var positive = Rate6.FromDecimal(0.0000005m);
        var negative = Rate6.FromDecimal(-0.0000005m);
        var belowHalf = Rate6.FromDecimal(0.00000049m);
        var boundary = Rate6.FromMicroUnits(1);

        Assert.True(belowHalf.IsZero);
        Assert.Equal(Rate6.Zero, belowHalf);
        Assert.True(negative < belowHalf);
        Assert.True(positive >= boundary);
        Assert.True(positive <= boundary);
        Assert.Equal(-1, negative.MicroUnits);
        Assert.Equal(new[] { negative, Rate6.Zero, boundary }, new HashSet<Rate6> { belowHalf, positive, negative, boundary }.Order());
    }
}
