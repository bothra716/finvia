using System.Numerics;
using System.Security.Cryptography;

namespace Finvia.Kernel.Primitives;

/// <summary>
/// A 128-bit, lexicographically sortable identifier in Crockford base32 (26 characters).
/// </summary>
/// <remarks>
/// <para>
/// Primary keys are ULIDs generated in the domain, not database identities
/// (<c>08-ARCHITECTURE-DECISIONS-ADDENDUM</c> §5.4). Offline creation, idempotent replay and sync
/// deduplication all need the key to exist before any server sees the row.
/// </para>
/// <para>
/// Generation is monotonic within a millisecond: two identifiers produced in sequence compare in the
/// order they were produced, which is what makes the change feed and the audit chain orderable without
/// a sequence column.
/// </para>
/// </remarks>
public readonly struct Ulid : IComparable<Ulid>, IEquatable<Ulid>
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int TextLength = 26;
    private static readonly object GeneratorLock = new();
    private static long _lastTimestamp;
    private static BigInteger _lastRandom;

    private readonly string _value;

    private Ulid(string value) => _value = value;

    /// <summary>Gets the 26-character text form.</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>Gets a value indicating whether this instance carries an identifier.</summary>
    public bool IsEmpty => string.IsNullOrEmpty(_value);

    /// <summary>Creates the next identifier for the current instant.</summary>
    /// <returns>A monotonic, time-ordered identifier.</returns>
    public static Ulid New()
    {
        lock (GeneratorLock)
        {
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (timestamp < _lastTimestamp)
            {
                // A clock that steps backwards must not reorder history.
                timestamp = _lastTimestamp;
            }

            var random = timestamp == _lastTimestamp
                ? (_lastRandom + BigInteger.One) % (BigInteger.One << 80)
                : new BigInteger(RandomNumberGenerator.GetBytes(10), isUnsigned: true, isBigEndian: true);

            _lastTimestamp = timestamp;
            _lastRandom = random;

            return new Ulid(Encode(timestamp, random));
        }
    }

    /// <summary>Parses the canonical 26-character form.</summary>
    /// <param name="text">The text to parse.</param>
    /// <returns>The identifier.</returns>
    /// <exception cref="FormatException">Thrown when the text is not a canonical ULID.</exception>
    public static Ulid Parse(string text)
    {
        if (!TryParse(text, out var value))
        {
            throw new FormatException($"'{text}' is not a canonical ULID.");
        }

        return value;
    }

    /// <summary>Attempts to parse the canonical 26-character form.</summary>
    /// <param name="text">The text to parse.</param>
    /// <param name="value">The parsed identifier, or <see langword="default"/>.</param>
    /// <returns><see langword="true"/> when the text is a canonical ULID.</returns>
    public static bool TryParse(string? text, out Ulid value)
    {
        value = default;

        if (text is null || text.Length != TextLength)
        {
            return false;
        }

        var accumulator = BigInteger.Zero;
        foreach (var character in text)
        {
            var digit = Alphabet.IndexOf(character, StringComparison.Ordinal);
            if (digit < 0)
            {
                return false;
            }

            accumulator = (accumulator << 5) | digit;
        }

        // The leading two bits of the 130-bit envelope are unused, so a canonical ULID stays below 2^128.
        if (accumulator >= (BigInteger.One << 128))
        {
            return false;
        }

        value = new Ulid(text);
        return true;
    }

    /// <summary>Gets the embedded creation instant in UTC.</summary>
    /// <returns>The timestamp encoded in the identifier.</returns>
    public DateTimeOffset Timestamp()
    {
        var accumulator = Decode();
        var milliseconds = (long)(accumulator >> 80);
        return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
    }

    /// <inheritdoc />
    public int CompareTo(Ulid other) => string.CompareOrdinal(Value, other.Value);

    /// <inheritdoc />
    public bool Equals(Ulid other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Ulid other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    /// <inheritdoc />
    public override string ToString() => Value;

    /// <summary>Compares two identifiers ordinally.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when equal.</returns>
    public static bool operator ==(Ulid left, Ulid right) => left.Equals(right);

    /// <summary>Compares two identifiers ordinally.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when different.</returns>
    public static bool operator !=(Ulid left, Ulid right) => !left.Equals(right);

    /// <summary>Orders two identifiers.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left precedes the right.</returns>
    public static bool operator <(Ulid left, Ulid right) => left.CompareTo(right) < 0;

    /// <summary>Orders two identifiers.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left follows the right.</returns>
    public static bool operator >(Ulid left, Ulid right) => left.CompareTo(right) > 0;

    /// <summary>Orders two identifiers.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left does not follow the right.</returns>
    public static bool operator <=(Ulid left, Ulid right) => left.CompareTo(right) <= 0;

    /// <summary>Orders two identifiers.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> when the left does not precede the right.</returns>
    public static bool operator >=(Ulid left, Ulid right) => left.CompareTo(right) >= 0;

    private BigInteger Decode()
    {
        var accumulator = BigInteger.Zero;
        foreach (var character in Value)
        {
            accumulator = (accumulator << 5) | Alphabet.IndexOf(character, StringComparison.Ordinal);
        }

        return accumulator;
    }

    private static string Encode(long timestamp, BigInteger random)
    {
        var value = ((BigInteger)timestamp << 80) | random;
        Span<char> buffer = stackalloc char[TextLength];

        for (var index = TextLength - 1; index >= 0; index--)
        {
            buffer[index] = Alphabet[(int)(value % 32)];
            value >>= 5;
        }

        return buffer.ToString();
    }
}
