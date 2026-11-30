using Finvia.Modules.Security.Authorization;

namespace Finvia.UnitTests;

/// <summary>Field masking: the reader sees what the permission allows and nothing more (06 §2.4).</summary>
public sealed class FieldMaskerTests
{
    private const string Permission = "party.view_sensitive";
    private static readonly FieldMasker Masker = new();

    [Fact]
    public void A_reader_with_the_permission_sees_the_value()
    {
        var value = Masker.Mask(Permission, "50100234567890", new HashSet<string>(StringComparer.Ordinal) { Permission });

        Assert.Equal("50100234567890", value);
    }

    [Fact]
    public void A_reader_without_the_permission_sees_only_the_tail()
    {
        var value = Masker.Mask(Permission, "50100234567890", new HashSet<string>(StringComparer.Ordinal));

        Assert.Equal("**********7890", value);
    }

    [Fact]
    public void A_short_value_is_masked_entirely()
    {
        var masked = FieldMasker.MaskValue("1234", 4);

        Assert.DoesNotContain("1234", masked, StringComparison.Ordinal);
        Assert.Equal(4, masked.Length);
    }

    [Fact]
    public void An_empty_or_null_value_stays_empty()
    {
        var none = new HashSet<string>(StringComparer.Ordinal);

        Assert.Null(Masker.Mask(Permission, null, none));
        Assert.Equal(string.Empty, Masker.Mask(Permission, string.Empty, none));
    }

    [Fact]
    public void A_declared_permission_is_read_from_the_field()
    {
        Assert.Equal(Permission, FieldMasker.PermissionOf(typeof(Sample).GetProperty(nameof(Sample.AccountNumber))!));
        Assert.Null(FieldMasker.PermissionOf(typeof(Sample).GetProperty(nameof(Sample.Name))!));
    }

    private sealed class Sample
    {
        [SensitiveField(Permission)]
        public string AccountNumber { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;
    }
}
