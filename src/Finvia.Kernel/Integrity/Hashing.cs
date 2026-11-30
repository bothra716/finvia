using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Finvia.Kernel.Integrity;

/// <summary>
/// SHA-256 helpers for the audit chain, event identity and citation hashes.
/// </summary>
/// <remarks>
/// Hashes are lowercase hexadecimal, 64 characters, and are computed over UTF-8 with the invariant
/// culture, so a chain written on one machine verifies on another.
/// </remarks>
public static class Hashing
{
    /// <summary>The all-zero hash preceding the first entry of a chain.</summary>
    public const string GenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";

    /// <summary>Computes the SHA-256 of a string.</summary>
    /// <param name="text">The text, encoded as UTF-8.</param>
    /// <returns>64 lowercase hexadecimal characters.</returns>
    public static string Sha256Hex(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>Computes SHA-256 over the UTF-8 bytes of the supplied parts, separated by a unit separator.</summary>
    /// <param name="parts">The parts, hashed in order.</param>
    /// <returns>64 lowercase hexadecimal characters.</returns>
    public static string Sha256Hex(params string[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        return Sha256Hex(string.Join('\u001F', parts));
    }

    /// <summary>Formats an instant for hashing: round-trip, UTC, invariant.</summary>
    /// <param name="instant">The instant.</param>
    /// <returns>The canonical text.</returns>
    public static string Canonical(DateTimeOffset instant) =>
        instant.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
