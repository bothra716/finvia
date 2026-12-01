using System.Buffers.Text;
using System.Security.Cryptography;
using Finvia.Kernel.Errors;
using Finvia.Kernel.Integrity;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Time;
using Finvia.Modules.Security.Infrastructure;
using Finvia.Persistence;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Modules.Security.Identity;

/// <summary>One issued session and the refresh token that renews it.</summary>
/// <param name="SessionId">The session's identity.</param>
/// <param name="RefreshToken">The refresh token; only its hash is stored.</param>
/// <param name="ExpiresAt">When the refresh token stops working.</param>
public sealed record SessionTicket(Ulid SessionId, string RefreshToken, DateTimeOffset ExpiresAt);

/// <summary>
/// Issues, rotates and revokes sessions (<c>06</c> §1.3).
/// </summary>
/// <remarks>
/// <para>
/// A refresh token is opaque: <c>c.{company}.{secret}</c>, where the company prefix lets the server
/// resolve the scope the session belongs to before it reads any row, and the secret is 32 random bytes.
/// Only the SHA-256 of the secret is stored, so a database copy does not yield usable tokens.
/// </para>
/// <para>
/// Every renewal rotates: the old token is revoked in the same transaction that issues the new one, so a
/// stolen token stops working as soon as the legitimate client renews. A session that was bound to a
/// device refuses to renew from another device (<c>AUTH_SESSION_DEVICE_MISMATCH</c>).
/// </para>
/// </remarks>
public sealed class SessionService
{
    /// <summary>The default refresh lifetime: a workstation stays signed in for a working day.</summary>
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromHours(12);

    private const int SecretBytes = 32;

    private readonly FinviaDbContext _db;
    private readonly CompanyScope _scope;
    private readonly IClock _clock;

    /// <summary>Initialises the service.</summary>
    /// <param name="db">The context.</param>
    /// <param name="scope">The company scope accessor.</param>
    /// <param name="clock">The clock.</param>
    public SessionService(FinviaDbContext db, CompanyScope scope, IClock clock)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
    }

    /// <summary>Starts a session for an authenticated user in the entered company scope.</summary>
    /// <param name="userId">The authenticated user.</param>
    /// <param name="deviceId">The device the session is bound to, when the client supplies one.</param>
    /// <param name="lifetime">The refresh lifetime; defaults to <see cref="DefaultLifetime"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The ticket to hand to the client.</returns>
    public async Task<SessionTicket> StartAsync(
        Ulid userId,
        Ulid? deviceId = null,
        TimeSpan? lifetime = null,
        CancellationToken cancellationToken = default)
    {
        var companyId = _scope.RequiredCompanyId;
        var expiresAt = _clock.UtcNow.Add(lifetime ?? DefaultLifetime);
        var secret = NewSecret();

        var session = new Session
        {
            CompanyId = companyId,
            SessionId = Ulid.New(),
            FamilyId = Ulid.New(),
            UserId = userId,
            DeviceId = deviceId,
            RefreshTokenHash = Hashing.Sha256Hex(secret),
            IssuedAt = _clock.UtcNow,
            ExpiresAt = expiresAt,
        };

        _db.Add(session);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return new SessionTicket(session.SessionId, Compose(companyId, secret), expiresAt);
    }

    /// <summary>Reads the company out of a refresh token without touching the database.</summary>
    /// <param name="token">The refresh token as issued.</param>
    /// <param name="companyId">The company the session belongs to, when the token is well formed.</param>
    /// <param name="secret">The opaque secret, when the token is well formed.</param>
    /// <returns>Whether the token is structurally valid.</returns>
    public static bool TryReadCompany(string? token, out Ulid companyId, out string secret)
    {
        companyId = default;
        secret = string.Empty;

        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var parts = token.Split('.');
        if (parts.Length != 3 || parts[0] != "c" || parts[2].Length == 0)
        {
            return false;
        }

        if (!Ulid.TryParse(parts[1], out var parsed))
        {
            return false;
        }

        companyId = parsed;
        secret = parts[2];
        return true;
    }

    /// <summary>Renews a session, rotating the refresh token, inside the token's company scope.</summary>
    /// <param name="refreshToken">The current refresh token.</param>
    /// <param name="deviceId">The device presenting the token, when the client supplies one.</param>
    /// <param name="lifetime">The new refresh lifetime.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The renewed ticket and the user it belongs to.</returns>
    /// <exception cref="FinviaDomainException">
    /// Thrown with <c>AUTH_SESSION_INVALID</c> when the session is unknown, revoked or expired, and with
    /// <c>AUTH_SESSION_DEVICE_MISMATCH</c> when it is bound to a different device.
    /// </exception>
    public async Task<(SessionTicket Ticket, Ulid UserId)> RefreshAsync(
        string refreshToken,
        Ulid? deviceId = null,
        TimeSpan? lifetime = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryReadCompany(refreshToken, out var companyId, out var secret))
        {
            throw new FinviaDomainException(FinviaErrorCodes.SessionInvalid, "The session token is not valid.");
        }

        EnsureScope(companyId);

        var hash = Hashing.Sha256Hex(secret);
        var ownsTransaction = _db.Database.CurrentTransaction is null;
        await using var localTransaction = ownsTransaction
            ? await _db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false)
            : null;

        if (ownsTransaction && _db.Database.IsNpgsql())
        {
            await _db.Database
                .ExecuteSqlAsync($"SELECT set_config('app.company_id', {companyId.Value}, true)", cancellationToken)
                .ConfigureAwait(false);
        }

        var session = await _db
            .Set<Session>()
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.RefreshTokenHash == hash, cancellationToken)
            .ConfigureAwait(false);

        var now = _clock.UtcNow;

        if (session is null)
        {
            throw new FinviaDomainException(FinviaErrorCodes.SessionInvalid, "The session has ended. Sign in again.");
        }

        if (session.RevokedAt is not null)
        {
            await RevokeFamilyAsync(companyId, session.FamilyId, now, cancellationToken).ConfigureAwait(false);

            if (localTransaction is not null)
            {
                await localTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            throw new FinviaDomainException(FinviaErrorCodes.SessionInvalid, "The session has ended. Sign in again.");
        }

        if (session.ExpiresAt <= now)
        {
            throw new FinviaDomainException(FinviaErrorCodes.SessionInvalid, "The session has ended. Sign in again.");
        }

        if (session.DeviceId is { } bound && bound != deviceId)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.SessionDeviceMismatch,
                "The session is bound to another device.");
        }

        var consumed = await _db
            .Set<Session>()
            .Where(candidate =>
                candidate.CompanyId == companyId
                && candidate.SessionId == session.SessionId
                && candidate.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(candidate => candidate.RevokedAt, now),
                cancellationToken)
            .ConfigureAwait(false);

        if (consumed != 1)
        {
            // Another concurrent request consumed or revoked this token first; revoke the whole family.
            await RevokeFamilyAsync(companyId, session.FamilyId, now, cancellationToken).ConfigureAwait(false);

            if (localTransaction is not null)
            {
                await localTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            throw new FinviaDomainException(FinviaErrorCodes.SessionInvalid, "The session has ended. Sign in again.");
        }

        var expiresAt = now.Add(lifetime ?? DefaultLifetime);
        var renewedSecret = NewSecret();
        var renewed = new Session
        {
            CompanyId = session.CompanyId,
            SessionId = Ulid.New(),
            FamilyId = session.FamilyId,
            UserId = session.UserId,
            DeviceId = session.DeviceId,
            RefreshTokenHash = Hashing.Sha256Hex(renewedSecret),
            IssuedAt = now,
            ExpiresAt = expiresAt,
        };

        _db.Add(renewed);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        if (localTransaction is not null)
        {
            await localTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return (new SessionTicket(renewed.SessionId, Compose(session.CompanyId, renewedSecret), expiresAt), session.UserId);
    }

    /// <summary>Revokes a session; revoking an already-revoked session is not an error.</summary>
    /// <param name="refreshToken">The refresh token identifying the session.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Whether a live session was revoked.</returns>
    public async Task<bool> RevokeAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        if (!TryReadCompany(refreshToken, out var companyId, out var secret))
        {
            return false;
        }

        EnsureScope(companyId);

        var hash = Hashing.Sha256Hex(secret);
        var now = _clock.UtcNow;

        var revoked = await _db
            .Set<Session>()
            .Where(candidate =>
                candidate.CompanyId == companyId
                && candidate.RefreshTokenHash == hash
                && candidate.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(candidate => candidate.RevokedAt, now),
                cancellationToken)
            .ConfigureAwait(false);

        return revoked > 0;
    }

    private Task<int> RevokeFamilyAsync(
        Ulid companyId,
        Ulid familyId,
        DateTimeOffset revokedAt,
        CancellationToken cancellationToken) =>
        _db.Set<Session>()
            .Where(candidate =>
                candidate.CompanyId == companyId
                && candidate.FamilyId == familyId
                && candidate.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(candidate => candidate.RevokedAt, revokedAt),
                cancellationToken);

    private void EnsureScope(Ulid companyId)
    {
        // The token names its company; the caller enters that scope before any row is read, so a session
        // can never be resolved outside the company that owns it.
        if (_scope.CompanyId != companyId)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.CompanyScopeRequired,
                "A session is renewed inside the scope of the company that owns it.");
        }
    }

    private static string NewSecret() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(SecretBytes));

    private static string Compose(Ulid companyId, string secret) =>
        string.Concat("c.", companyId.Value, ".", secret);
}
