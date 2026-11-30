using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Finvia.Contracts.Security;
using Finvia.Kernel.Commands;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Time;

namespace Finvia.Modules.Security.Identity;

/// <summary>Signing material for access tokens.</summary>
/// <param name="SigningKey">At least 32 random bytes; never a passphrase and never committed.</param>
public sealed record AccessTokenOptions(byte[] SigningKey)
{
    /// <summary>Creates options with a fresh key for an ephemeral installation.</summary>
    /// <returns>Options whose key lives only as long as the process.</returns>
    /// <remarks>
    /// A process-lifetime key is correct for a single-installation desktop host and for tests; a
    /// multi-user deployment supplies its own key from the OS secret store (<c>06</c> §4.4).
    /// </remarks>
    public static AccessTokenOptions CreateEphemeral() => new(RandomNumberGenerator.GetBytes(32));
}

/// <summary>
/// Issues and validates short-lived, HMAC-SHA256-signed access tokens.
/// </summary>
/// <remarks>
/// The token is a compact signed payload rather than a full JWT because nothing outside Finvia verifies
/// it: the API and the desktop host share the same process-level verifier. The signature covers the
/// payload, so a client cannot promote its own permissions or change its company.
/// </remarks>
public sealed class AccessTokenService : IAccessTokenService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly byte[] _key;
    private readonly IClock _clock;

    /// <summary>Initialises the service.</summary>
    /// <param name="options">The signing material.</param>
    /// <param name="clock">The clock used to stamp and check expiry.</param>
    /// <exception cref="ArgumentException">Thrown when the key is shorter than 32 bytes.</exception>
    public AccessTokenService(AccessTokenOptions options, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.SigningKey is null || options.SigningKey.Length < 32)
        {
            throw new ArgumentException("An access-token signing key needs at least 32 bytes.", nameof(options));
        }

        _key = options.SigningKey;
        _clock = clock;
    }

    /// <inheritdoc />
    public string Issue(Ulid userId, Ulid companyId, IReadOnlySet<string> permissions, TimeSpan lifetime)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        var payload = new Payload(
            userId.Value,
            companyId.Value,
            permissions.Order(StringComparer.Ordinal).ToArray(),
            _clock.UtcNow.Add(lifetime).ToUnixTimeSeconds());

        var body = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload, Json));
        return string.Concat(body, ".", Sign(body));
    }

    /// <inheritdoc />
    public bool TryValidate(string token, out CommandContext? context)
    {
        context = null;

        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var separator = token.IndexOf('.', StringComparison.Ordinal);
        if (separator <= 0 || separator == token.Length - 1)
        {
            return false;
        }

        var body = token[..separator];
        var signature = token[(separator + 1)..];

        var expected = Sign(body);
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(signature),
                Encoding.ASCII.GetBytes(expected)))
        {
            return false;
        }

        Payload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<Payload>(Base64Url.DecodeFromChars(body), Json);
        }
        catch (JsonException)
        {
            return false;
        }

        if (payload is null ||
            !Ulid.TryParse(payload.Sub, out var userId) ||
            !Ulid.TryParse(payload.Cid, out var companyId) ||
            DateTimeOffset.FromUnixTimeSeconds(payload.Exp) <= _clock.UtcNow)
        {
            return false;
        }

        context = new CommandContext(
            companyId,
            userId,
            payload.Prm.ToHashSet(StringComparer.Ordinal));

        return true;
    }

    private string Sign(string body)
    {
        var signature = HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(body));
        return Base64Url.EncodeToString(signature);
    }

    private sealed record Payload(string Sub, string Cid, string[] Prm, long Exp);
}
