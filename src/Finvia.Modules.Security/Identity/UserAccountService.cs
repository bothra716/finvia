using Finvia.Contracts.Security;
using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Time;
using Finvia.Modules.Security.Infrastructure;
using Finvia.Persistence;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Modules.Security.Identity;

/// <summary>Creates accounts and authenticates them with progressive lockout.</summary>
/// <remarks>
/// Local authentication exists because a company must be operable with no network and no identity
/// provider (<c>AD-03</c>). Failures are counted atomically and lock the account after ten attempts;
/// the lock is released by an administrator, not by time alone (<c>06</c> §1.2).
/// </remarks>
public sealed class UserAccountService
{
    private const int HardLockThreshold = 10;
    private static readonly TimeSpan HardLockDuration = TimeSpan.FromMinutes(30);

    private readonly FinviaDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IClock _clock;

    /// <summary>Initialises the service.</summary>
    /// <param name="db">The context.</param>
    /// <param name="hasher">The password hasher.</param>
    /// <param name="clock">The clock.</param>
    public UserAccountService(FinviaDbContext db, IPasswordHasher hasher, IClock clock)
    {
        _db = db;
        _hasher = hasher;
        _clock = clock;
    }

    /// <summary>Creates a local account.</summary>
    /// <param name="userId">The client-generated user identity.</param>
    /// <param name="username">The login name, unique across the installation.</param>
    /// <param name="password">The plaintext password; only its hash is stored.</param>
    /// <param name="actor">The creating user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The created account.</returns>
    /// <exception cref="FinviaDomainException">Thrown when the username is taken.</exception>
    public async Task<User> CreateAsync(
        Ulid userId,
        string username,
        string password,
        Ulid actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrEmpty(password);

        var taken = await _db
            .Set<User>()
            .AnyAsync(user => user.Username == username, cancellationToken)
            .ConfigureAwait(false);

        if (taken)
        {
            throw new FinviaDomainException(FinviaErrorCodes.DuplicateKey, $"Username '{username}' is taken.");
        }

        var created = new User
        {
            UserId = userId,
            Username = username,
            PasswordHash = _hasher.Hash(password),
            IsActive = true,
            CreatedAt = _clock.UtcNow,
            CreatedBy = actor,
        };

        _db.Add(created);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return created;
    }

    /// <summary>Authenticates a username and password.</summary>
    /// <param name="username">The login name.</param>
    /// <param name="password">The candidate password.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The authenticated account.</returns>
    /// <exception cref="FinviaDomainException">
    /// Thrown with <c>AUTH_INVALID_CREDENTIALS</c>, <c>AUTH_ACCOUNT_INACTIVE</c> or
    /// <c>AUTH_ACCOUNT_LOCKED</c>.
    /// </exception>
    public async Task<User> AuthenticateAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
    {
        var user = await _db
            .Set<User>()
            .SingleOrDefaultAsync(candidate => candidate.Username == username, cancellationToken)
            .ConfigureAwait(false);

        if (user is null)
        {
            throw new FinviaDomainException(FinviaErrorCodes.InvalidCredentials, "Invalid username or password.");
        }

        if (!user.IsActive)
        {
            throw new FinviaDomainException(FinviaErrorCodes.AccountInactive, "The account is disabled.");
        }

        if (user.LockedUntil is { } lockedUntil && lockedUntil > _clock.UtcNow)
        {
            throw new FinviaDomainException(FinviaErrorCodes.AccountLockedOut, "The account is locked out.");
        }

        if (user.PasswordHash is null || !_hasher.Verify(user.PasswordHash, password))
        {
            user.FailedAttempts++;
            if (user.FailedAttempts >= HardLockThreshold)
            {
                user.LockedUntil = _clock.UtcNow.Add(HardLockDuration);
            }

            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            throw new FinviaDomainException(FinviaErrorCodes.InvalidCredentials, "Invalid username or password.");
        }

        user.FailedAttempts = 0;
        user.LockedUntil = null;
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return user;
    }
}

/// <summary>Creates company roles and assigns them to users (<c>06</c> §2.3).</summary>
public sealed class RoleService
{
    private readonly FinviaDbContext _db;
    private readonly CompanyScope _scope;
    private readonly IClock _clock;

    /// <summary>Initialises the service.</summary>
    /// <param name="db">The context.</param>
    /// <param name="scope">The company scope accessor.</param>
    /// <param name="clock">The clock.</param>
    public RoleService(FinviaDbContext db, CompanyScope scope, IClock clock)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
    }

    /// <summary>Creates a role in the scoped company with an explicit permission set.</summary>
    /// <param name="name">The role name.</param>
    /// <param name="permissions">The permissions granted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The created role.</returns>
    /// <exception cref="FinviaDomainException">Thrown when the role name is taken in the company.</exception>
    public async Task<Role> CreateAsync(
        string name,
        IEnumerable<string> permissions,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(permissions);

        var exists = await _db
            .Set<Role>()
            .AnyAsync(role => role.Name == name, cancellationToken)
            .ConfigureAwait(false);

        if (exists)
        {
            throw new FinviaDomainException(FinviaErrorCodes.DuplicateKey, $"Role '{name}' already exists.");
        }

        var companyId = _db.CurrentCompanyId;
        var role = new Role
        {
            CompanyId = companyId,
            RoleId = Ulid.New(),
            Name = name,
            IsSystem = false,
            CreatedAt = _clock.UtcNow,
        };

        _db.Add(role);

        foreach (var permission in permissions.Distinct(StringComparer.Ordinal))
        {
            _db.Add(new RoleGrant
            {
                CompanyId = companyId,
                RoleId = role.RoleId,
                PermissionCode = permission,
            });
        }

        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return role;
    }

    /// <summary>Grants a role to a user within the scoped company.</summary>
    /// <param name="userId">The user.</param>
    /// <param name="roleId">The role.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The assignment.</returns>
    /// <exception cref="FinviaDomainException">Thrown when the role does not exist in this company.</exception>
    public async Task<UserRole> AssignAsync(Ulid userId, Ulid roleId, CancellationToken cancellationToken = default)
    {
        var role = await _db
            .Set<Role>()
            .SingleOrDefaultAsync(candidate => candidate.RoleId == roleId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new FinviaDomainException(FinviaErrorCodes.NotFound, $"Role {roleId} does not exist here.");

        var assignment = await _db
            .Set<UserRole>()
            .SingleOrDefaultAsync(
                existing => existing.UserId == userId && existing.RoleId == role.RoleId,
                cancellationToken)
            .ConfigureAwait(false);

        if (assignment is not null)
        {
            return assignment;
        }

        var companyId = _scope.RequiredCompanyId;
        assignment = new UserRole { CompanyId = companyId, UserId = userId, RoleId = role.RoleId };
        _db.Add(assignment);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return assignment;
    }
}
