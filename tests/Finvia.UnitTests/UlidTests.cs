using Finvia.Kernel.Primitives;

namespace Finvia.UnitTests;

public sealed class UlidTests
{
    [Fact]
    public void A_new_identifier_is_twenty_six_crockford_characters()
    {
        var id = Ulid.New();

        Assert.Equal(26, id.Value.Length);
        Assert.All(id.Value, character => Assert.Contains(character, "0123456789ABCDEFGHJKMNPQRSTVWXYZ"));
    }

    [Fact]
    public void Successive_identifiers_sort_in_creation_order()
    {
        var first = Ulid.New();
        var second = Ulid.New();

        Assert.True(first < second);
        Assert.True(string.CompareOrdinal(first.Value, second.Value) < 0);
    }

    [Fact]
    public void An_identifier_round_trips_through_its_text_form()
    {
        var id = Ulid.New();

        Assert.True(Ulid.TryParse(id.Value, out var parsed));
        Assert.Equal(id, parsed);
        Assert.Equal(id, Ulid.Parse(id.Value));
    }

    [Fact]
    public void The_embedded_timestamp_is_utc_and_close_to_now()
    {
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        var id = Ulid.New();
        var after = DateTimeOffset.UtcNow.AddSeconds(1);

        var stamp = id.Timestamp();

        Assert.True(stamp >= before && stamp <= after);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-ulid")]
    [InlineData("0000000000000000000000000!")]
    [InlineData("ZZZZZZZZZZZZZZZZZZZZZZZZZZ")]
    public void Malformed_text_is_refused(string text)
    {
        Assert.False(Ulid.TryParse(text, out var parsed));
        Assert.True(parsed.IsEmpty);
        Assert.Throws<FormatException>(() => Ulid.Parse(text));
    }

    [Fact]
    public void The_all_zero_identifier_parses_but_is_not_an_empty_value()
    {
        Assert.True(Ulid.TryParse(new string('0', 26), out var zero));
        Assert.False(zero.IsEmpty);
        Assert.Equal(new string('0', 26), zero.Value);
        Assert.True(default(Ulid).IsEmpty);
    }

    [Fact]
    public void Two_identifiers_are_never_equal()
    {
        var produced = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < 1_000; index++)
        {
            Assert.True(produced.Add(Ulid.New().Value));
        }
    }
}
