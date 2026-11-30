using Finvia.Kernel.Commands;
using Finvia.Kernel.Primitives;

namespace Finvia.Contracts.Security;

/// <summary>
/// The single authorisation evaluator (<c>06-SECURITY-SYNC-INTEGRATIONS</c> §2.5).
/// </summary>
/// <remarks>
/// Both the API and the desktop route through this; no command handler re-implements a check, and the
/// UI is not a control. An unlisted permission is denied.
/// </remarks>
public interface IAuthorizationPolicy
{
    /// <summary>Refuses when the resolved scope does not hold the permission.</summary>
    /// <param name="context">The command scope.</param>
    /// <param name="permission">The permission the command requires.</param>
    /// <exception cref="Kernel.Errors.FinviaDomainException">Thrown with <c>PERMISSION_DENIED</c>.</exception>
    void Demand(CommandContext context, string permission);

    /// <summary>Resolves the permission set a user holds in a company from their roles.</summary>
    /// <param name="userId">The user.</param>
    /// <param name="companyId">The company.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resolved permission set; empty when the user holds no roles there.</returns>
    Task<IReadOnlySet<string>> ResolveAsync(Ulid userId, Ulid companyId, CancellationToken cancellationToken = default);
}

/// <summary>
/// A password hasher whose stored form is self-describing (<c>AC-SEC-04</c>).
/// </summary>
/// <remarks>
/// The stored string carries the algorithm, its parameters and the salt, so parameters can be raised
/// per user later without a schema change and without invalidating existing hashes.
/// </remarks>
public interface IPasswordHasher
{
    /// <summary>Hashes a password into its self-describing stored form.</summary>
    /// <param name="password">The plaintext password.</param>
    /// <returns>The stored form; it is never reversible.</returns>
    string Hash(string password);

    /// <summary>Verifies a password against a stored form, in constant time.</summary>
    /// <param name="storedHash">The stored form.</param>
    /// <param name="password">The candidate password.</param>
    /// <returns><see langword="true"/> when the password matches.</returns>
    bool Verify(string storedHash, string password);
}
