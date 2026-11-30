using Finvia.Contracts.Security;
using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;
using Finvia.Modules.Security.Identity;

namespace Finvia.Api.Endpoints;

/// <summary>A sign-in request.</summary>
/// <param name="Username">The login name.</param>
/// <param name="Password">The password; never logged.</param>
/// <param name="CompanyId">The company the session is scoped to.</param>
public sealed record LoginRequest(string Username, string Password, string CompanyId);

/// <summary>A sign-in response.</summary>
/// <param name="AccessToken">The bearer token, held in memory by the client.</param>
/// <param name="ExpiresInSeconds">The token's lifetime.</param>
/// <param name="Permissions">The permission set the token carries.</param>
public sealed record LoginResponse(string AccessToken, int ExpiresInSeconds, IReadOnlyList<string> Permissions);

/// <summary>Session endpoints.</summary>
public static class SessionEndpoints
{
    private const int AccessTokenLifetimeSeconds = 900;

    /// <summary>Maps the sign-in endpoint.</summary>
    /// <param name="app">The application.</param>
    /// <returns>The same application, for chaining.</returns>
    public static WebApplication MapSessionEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost("/api/session/login", async (
            LoginRequest request,
            UserAccountService users,
            IAuthorizationPolicy policy,
            IAccessTokenService tokens,
            CancellationToken cancellationToken) =>
        {
            if (!Ulid.TryParse(request.CompanyId, out var companyId))
            {
                return Results.BadRequest(new { code = "COMPANY_SCOPE_REQUIRED", message = "Company id is not a ULID." });
            }

            try
            {
                var user = await users.AuthenticateAsync(request.Username, request.Password, cancellationToken);
                var permissions = await policy.ResolveAsync(user.UserId, companyId, cancellationToken);
                var lifetime = TimeSpan.FromSeconds(AccessTokenLifetimeSeconds);
                var token = tokens.Issue(user.UserId, companyId, permissions, lifetime);

                return Results.Ok(new LoginResponse(
                    token,
                    AccessTokenLifetimeSeconds,
                    permissions.Order(StringComparer.Ordinal).ToList()));
            }
            catch (FinviaDomainException refusal)
            {
                return ApiErrors.From(refusal);
            }
        });

        return app;
    }
}
