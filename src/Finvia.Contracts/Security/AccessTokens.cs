using Finvia.Kernel.Commands;
using Finvia.Kernel.Primitives;

namespace Finvia.Contracts.Security;

/// <summary>
/// Issues and validates the short-lived access token that carries a resolved scope
/// (<c>06-SECURITY-SYNC-INTEGRATIONS</c> §1.4).
/// </summary>
/// <remarks>
/// The token carries <c>user</c>, <c>company</c> and <c>permissions</c>, so a permission reduction
/// takes effect at the next issue without a revocation list, and a command can never choose its own
/// company. The token is a bearer credential: it is held in memory by the client and never persisted
/// server-side.
/// </remarks>
public interface IAccessTokenService
{
    /// <summary>Issues a signed token for a resolved scope.</summary>
    /// <param name="userId">The authenticated user.</param>
    /// <param name="companyId">The company the token is scoped to.</param>
    /// <param name="permissions">The permission set in force.</param>
    /// <param name="lifetime">How long the token is valid.</param>
    /// <returns>The signed token.</returns>
    string Issue(Ulid userId, Ulid companyId, IReadOnlySet<string> permissions, TimeSpan lifetime);

    /// <summary>Validates a token's signature and expiry and returns its scope.</summary>
    /// <param name="token">The presented token.</param>
    /// <param name="context">The resolved scope, when the token is valid.</param>
    /// <returns><see langword="true"/> when the token is valid.</returns>
    bool TryValidate(string token, out CommandContext? context);
}
