using Finvia.Contracts.Security;
using Finvia.Kernel.Commands;
using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;
using Finvia.Modules.Security.Infrastructure;
using Finvia.Persistence;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Modules.Security.Authorization;

/// <summary>
/// The single authorisation evaluator (<c>06-SECURITY-SYNC-INTEGRATIONS</c> §2.5).
/// </summary>
/// <remarks>
/// The permission set is resolved from the user's roles in one company and carried on the access
/// token, so a reduction takes effect at the next issue without a revocation list. Evaluation itself is
/// deny-by-default membership of that set.
/// </remarks>
public sealed class PermissionPolicy : IAuthorizationPolicy
{
    private readonly FinviaDbContext _db;
    private readonly CompanyScope _scope;

    /// <summary>Initialises the policy.</summary>
    /// <param name="db">The context used to resolve roles.</param>
    /// <param name="scope">The company scope accessor.</param>
    public PermissionPolicy(FinviaDbContext db, CompanyScope scope)
    {
        _db = db;
        _scope = scope;
    }

    /// <inheritdoc />
    public void Demand(CommandContext context, string permission)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(permission);

        if (!context.Permissions.Contains(permission))
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.PermissionDenied,
                $"The actor does not hold '{permission}'.");
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<string>> ResolveAsync(
        Ulid userId,
        Ulid companyId,
        CancellationToken cancellationToken = default)
    {
        using var scope = _scope.Enter(companyId);

        var codes = await (
                from assignment in _db.Set<UserRole>()
                join grant in _db.Set<RoleGrant>()
                    on new { assignment.CompanyId, assignment.RoleId }
                    equals new { grant.CompanyId, grant.RoleId }
                where assignment.UserId == userId
                select grant.PermissionCode)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return codes.ToHashSet(StringComparer.Ordinal);
    }
}
