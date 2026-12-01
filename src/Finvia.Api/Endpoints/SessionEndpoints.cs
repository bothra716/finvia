using Finvia.Contracts.Security;
using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;
using Finvia.Modules.Security.Identity;
using Finvia.Modules.Security.Infrastructure;
using Finvia.Persistence;
using Finvia.Persistence.Tenancy;
using Microsoft.AspNetCore.Mvc;

namespace Finvia.Api.Endpoints;

/// <summary>A sign-in request.</summary>
/// <param name="Username">The login name.</param>
/// <param name="Password">The password; never logged.</param>
/// <param name="CompanyId">The company the session is scoped to.</param>
/// <param name="DeviceId">The device the session is bound to, when the client registers one.</param>
public sealed record LoginRequest(string Username, string Password, string CompanyId, string? DeviceId = null);

/// <summary>A renewal request.</summary>
/// <param name="RefreshToken">The refresh token from the previous response.</param>
/// <param name="DeviceId">The device presenting the token.</param>
public sealed record RefreshRequest(string RefreshToken, string? DeviceId = null);

/// <summary>A sign-in response.</summary>
/// <param name="AccessToken">The bearer token, held in memory by the client.</param>
/// <param name="ExpiresInSeconds">The access token's lifetime.</param>
/// <param name="Permissions">The permission set the token carries.</param>
/// <param name="RefreshToken">The token that renews the session; only its hash is stored here.</param>
/// <param name="RefreshExpiresAt">When the refresh token stops working.</param>
public sealed record LoginResponse(
    string AccessToken,
    int ExpiresInSeconds,
    IReadOnlyList<string> Permissions,
    string RefreshToken,
    DateTimeOffset RefreshExpiresAt);

/// <summary>Session endpoints: sign in, renew, sign out.</summary>
public static class SessionEndpoints
{
    private const int AccessTokenLifetimeSeconds = 900;

    /// <summary>Maps the session endpoints.</summary>
    /// <param name="app">The application.</param>
    /// <returns>The same application, for chaining.</returns>
    public static WebApplication MapSessionEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost("/api/session/login", async (
            LoginRequest request,
            UserAccountService users,
            [FromServices] SessionService sessions,
            IAuthorizationPolicy policy,
            IAccessTokenService tokens,
            [FromServices] FinviaDbContext db,
            [FromServices] CompanyScope scope,
            CancellationToken cancellationToken) =>
        {
            if (!Ulid.TryParse(request.CompanyId, out var companyId))
            {
                return Results.BadRequest(new { code = "COMPANY_SCOPE_REQUIRED", message = "Company id is not a ULID." });
            }

            // Authenticate before entering the company RLS transaction so failed attempts on sec_user
            // are persisted even when authentication is refused.
            User user;
            try
            {
                user = await users.AuthenticateAsync(request.Username, request.Password, cancellationToken);
            }
            catch (FinviaDomainException refusal)
            {
                return ApiErrors.From(refusal);
            }

            await using var transaction = await scope.EnterTransactionAsync(db, companyId, cancellationToken);

            try
            {
                var ticket = await sessions.StartAsync(
                    user.UserId,
                    ParseDevice(request.DeviceId),
                    cancellationToken: cancellationToken);

                var response = await DescribeAsync(user.UserId, companyId, ticket, policy, tokens, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return Results.Ok(response);
            }
            catch (FinviaDomainException refusal)
            {
                return ApiErrors.From(refusal);
            }
        });

        app.MapPost("/api/session/refresh", async (
            RefreshRequest request,
            [FromServices] SessionService sessions,
            IAuthorizationPolicy policy,
            IAccessTokenService tokens,
            [FromServices] FinviaDbContext db,
            [FromServices] CompanyScope scope,
            CancellationToken cancellationToken) =>
        {
            if (!SessionService.TryReadCompany(request.RefreshToken, out var companyId, out _))
            {
                return Results.Json(
                    new { code = FinviaErrorCodes.SessionInvalid, message = "The session token is not valid." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            await using var transaction = await scope.EnterTransactionAsync(db, companyId, cancellationToken);

            try
            {
                var (ticket, userId) = await sessions.RefreshAsync(
                    request.RefreshToken,
                    ParseDevice(request.DeviceId),
                    cancellationToken: cancellationToken);

                var response = await DescribeAsync(userId, companyId, ticket, policy, tokens, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return Results.Ok(response);
            }
            catch (FinviaDomainException refusal)
            {
                // Commit so any token-family replay revocation executed by RefreshAsync is persisted.
                await transaction.CommitAsync(cancellationToken);
                return ApiErrors.From(refusal);
            }
        });

        app.MapPost("/api/session/logout", async (
            RefreshRequest request,
            [FromServices] SessionService sessions,
            [FromServices] FinviaDbContext db,
            [FromServices] CompanyScope scope,
            CancellationToken cancellationToken) =>
        {
            if (!SessionService.TryReadCompany(request.RefreshToken, out var companyId, out _))
            {
                return Results.NoContent();
            }

            await using var transaction = await scope.EnterTransactionAsync(db, companyId, cancellationToken);
            await sessions.RevokeAsync(request.RefreshToken, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return Results.NoContent();
        });

        return app;
    }

    private static Ulid? ParseDevice(string? deviceId) =>
        Ulid.TryParse(deviceId, out var parsed) ? parsed : null;

    private static async Task<LoginResponse> DescribeAsync(
        Ulid userId,
        Ulid companyId,
        SessionTicket ticket,
        IAuthorizationPolicy policy,
        IAccessTokenService tokens,
        CancellationToken cancellationToken)
    {
        var permissions = await policy.ResolveAsync(userId, companyId, cancellationToken);
        var lifetime = TimeSpan.FromSeconds(AccessTokenLifetimeSeconds);
        var token = tokens.Issue(userId, companyId, permissions, lifetime);

        return new LoginResponse(
            token,
            AccessTokenLifetimeSeconds,
            permissions.Order(StringComparer.Ordinal).ToList(),
            ticket.RefreshToken,
            ticket.ExpiresAt);
    }
}
