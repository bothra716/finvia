using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Finvia.Contracts.Security;
using Konscious.Security.Cryptography;

namespace Finvia.Modules.Security.Identity;

/// <summary>
/// Argon2id with 64 MiB, three passes and four lanes (<c>06-SECURITY-SYNC-INTEGRATIONS</c> §1.2).
/// </summary>
/// <remarks>
/// The stored form is a PHC string carrying the algorithm, its parameters and a per-user salt, so the
/// parameters can be raised later without invalidating existing hashes and no plaintext or reversible
/// form exists anywhere (<c>AC-SEC-04</c>). Verification compares in constant time.
/// </remarks>
public sealed class Argon2idPasswordHasher : IPasswordHasher
{
    private const int DefaultMemoryKib = 65536;
    private const int DefaultIterations = 3;
    private const int DefaultParallelism = 4;
    private const int HashLength = 32;
    private const int SaltLength = 16;

    /// <inheritdoc />
    public string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);

        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var hash = Derive(password, salt, DefaultMemoryKib, DefaultIterations, DefaultParallelism);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"$argon2id$v=19$m={DefaultMemoryKib},t={DefaultIterations},p={DefaultParallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}");
    }

    /// <inheritdoc />
    public bool Verify(string storedHash, string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(storedHash);

        if (password is null)
        {
            return false;
        }

        var parts = storedHash.Split('$', StringSplitOptions.None);
        if (parts.Length != 6 || parts[1] != "argon2id")
        {
            return false;
        }

        var parameters = parts[3].Split(',');
        if (parameters.Length != 3 ||
            !TryRead(parameters[0], "m=", out var memoryKib) ||
            !TryRead(parameters[1], "t=", out var iterations) ||
            !TryRead(parameters[2], "p=", out var parallelism))
        {
            return false;
        }

        byte[] salt;
        byte[] expected;

        try
        {
            salt = Convert.FromBase64String(parts[4]);
            expected = Convert.FromBase64String(parts[5]);
        }
        catch (FormatException)
        {
            return false;
        }

        var actual = Derive(password, salt, memoryKib, iterations, parallelism);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static byte[] Derive(string password, byte[] salt, int memoryKib, int iterations, int parallelism)
    {
        using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            MemorySize = memoryKib,
            Iterations = iterations,
            DegreeOfParallelism = parallelism,
        };

        return argon2.GetBytes(HashLength);
    }

    private static bool TryRead(string parameter, string prefix, out int value)
    {
        value = 0;
        return parameter.StartsWith(prefix, StringComparison.Ordinal) &&
            int.TryParse(parameter.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
            value > 0;
    }
}
