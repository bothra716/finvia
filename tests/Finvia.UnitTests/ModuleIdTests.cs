using Finvia.Kernel.Modules;

namespace Finvia.UnitTests;

public sealed class ModuleIdTests
{
    [Theory]
    [InlineData("PLT")]
    [InlineData("ACC")]
    [InlineData("DMG")]
    [InlineData("IOX")]
    public void A_two_to_four_letter_upper_case_code_is_accepted(string value)
    {
        Assert.Equal(value, ModuleId.Create(value).Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("acc")]
    [InlineData("A")]
    [InlineData("ABCDE")]
    [InlineData("A1")]
    public void An_invalid_code_is_refused(string value)
    {
        Assert.Throws<ArgumentException>(() => ModuleId.Create(value));
    }

    [Fact]
    public void Two_identities_with_the_same_code_are_equal()
    {
        Assert.Equal(ModuleId.Create("TAX"), ModuleId.Create("TAX"));
    }

    [Fact]
    public void An_uninitialised_identity_renders_as_an_empty_string()
    {
        Assert.Equal(string.Empty, default(ModuleId).ToString());
    }

    [Fact]
    public void A_descriptor_requires_a_name()
    {
        Assert.Throws<ArgumentException>(() => new ModuleDescriptor(ModuleId.Create("ACC"), " ", 1));
    }

    [Fact]
    public void A_descriptor_requires_a_positive_composition_order()
    {
        Assert.Throws<ArgumentException>(() => new ModuleDescriptor(ModuleId.Create("ACC"), "Accounting", 0));
    }
}
