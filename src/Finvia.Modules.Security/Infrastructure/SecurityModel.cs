using Finvia.Kernel.Primitives;
using Finvia.Persistence.Model;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Modules.Security.Infrastructure;

/// <summary>A local account (<c>03</c> §5.1).</summary>
/// <remarks>
/// A user is global, not company-owned: the same person may hold roles in several companies
/// (<c>06</c> §2.2), and the role rows carry the company.
/// </remarks>
public sealed class User
{
    /// <summary>Gets or sets the user identity.</summary>
    public Ulid UserId { get; set; }

    /// <summary>Gets or sets the login name.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>Gets or sets the Argon2id PHC string, or <see langword="null"/> for an identity-provider-only user.</summary>
    public string? PasswordHash { get; set; }

    /// <summary>Gets or sets a value indicating whether the account may authenticate.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Gets or sets the consecutive failed authentications.</summary>
    public int FailedAttempts { get; set; }

    /// <summary>Gets or sets the instant until which authentication is refused.</summary>
    public DateTimeOffset? LockedUntil { get; set; }

    /// <summary>Gets or sets the creation instant.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets who created the account.</summary>
    public Ulid CreatedBy { get; set; }
}

/// <summary>A company role (<c>06</c> §2.3).</summary>
public sealed class Role : ICompanyOwned
{
    /// <summary>Gets or sets the owning company.</summary>
    public Ulid CompanyId { get; set; }

    /// <summary>Gets or sets the role identity.</summary>
    public Ulid RoleId { get; set; }

    /// <summary>Gets or sets the role name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the role is a protected template.</summary>
    public bool IsSystem { get; set; }

    /// <summary>Gets or sets the creation instant.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>The permissions granted to a role (<c>06</c> §2.1).</summary>
public sealed class RoleGrant : ICompanyOwned
{
    /// <summary>Gets or sets the owning company.</summary>
    public Ulid CompanyId { get; set; }

    /// <summary>Gets or sets the role.</summary>
    public Ulid RoleId { get; set; }

    /// <summary>Gets or sets the granted permission code.</summary>
    public string PermissionCode { get; set; } = string.Empty;

    /// <summary>Gets or sets the role reference.</summary>
    public Role? Role { get; set; }
}

/// <summary>The assignment of a role to a user within one company.</summary>
public sealed class UserRole : ICompanyOwned
{
    /// <summary>Gets or sets the owning company.</summary>
    public Ulid CompanyId { get; set; }

    /// <summary>Gets or sets the user.</summary>
    public Ulid UserId { get; set; }

    /// <summary>Gets or sets the role.</summary>
    public Ulid RoleId { get; set; }

    /// <summary>Gets or sets the role reference.</summary>
    public Role? Role { get; set; }
}

/// <summary>An issued session and its rotating refresh token (<c>06</c> §1.4).</summary>
public sealed class Session : ICompanyOwned
{
    /// <summary>Gets or sets the owning company.</summary>
    public Ulid CompanyId { get; set; }

    /// <summary>Gets or sets the session identity.</summary>
    public Ulid SessionId { get; set; }

    /// <summary>Gets or sets the token family identity; replay of any rotated token revokes the family.</summary>
    public Ulid FamilyId { get; set; }

    /// <summary>Gets or sets the authenticated user.</summary>
    public Ulid UserId { get; set; }

    /// <summary>Gets or sets the bound device, when one is registered.</summary>
    public Ulid? DeviceId { get; set; }

    /// <summary>Gets or sets the SHA-256 of the refresh token; the token itself is never stored.</summary>
    public string RefreshTokenHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the issue instant.</summary>
    public DateTimeOffset IssuedAt { get; set; }

    /// <summary>Gets or sets the refresh expiry.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Gets or sets when the session was revoked.</summary>
    public DateTimeOffset? RevokedAt { get; set; }
}

/// <summary>The Security module's tables: accounts, roles, grants, assignments and sessions.</summary>
public sealed class SecurityModel : IModelContributor
{
    /// <inheritdoc />
    public string ModuleCode => "SEC";

    /// <inheritdoc />
    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("sec_user");
            entity.HasKey(user => user.UserId);
            entity.Property(user => user.Username).HasMaxLength(100).IsRequired();
            entity.Property(user => user.PasswordHash).HasMaxLength(255);
            entity.HasIndex(user => user.Username).IsUnique();
        });

        modelBuilder.Entity<Role>(entity =>
        {
            entity.ToTable("sec_role");
            entity.HasKey(role => new { role.CompanyId, role.RoleId });
            entity.Property(role => role.Name).HasMaxLength(60).IsRequired();
            entity.HasIndex(role => new { role.CompanyId, role.Name }).IsUnique();
            entity.HasOne<Company>()
                .WithMany()
                .HasForeignKey(role => role.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RoleGrant>(entity =>
        {
            entity.ToTable("sec_role_permission");
            entity.HasKey(grant => new { grant.CompanyId, grant.RoleId, grant.PermissionCode });
            entity.Property(grant => grant.PermissionCode).HasMaxLength(80);
            entity.HasOne(grant => grant.Role)
                .WithMany()
                .HasForeignKey(grant => new { grant.CompanyId, grant.RoleId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserRole>(entity =>
        {
            entity.ToTable("sec_user_role");
            entity.HasKey(assignment => new { assignment.CompanyId, assignment.UserId, assignment.RoleId });
            entity.HasOne(assignment => assignment.Role)
                .WithMany()
                .HasForeignKey(assignment => new { assignment.CompanyId, assignment.RoleId })
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(assignment => assignment.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Session>(entity =>
        {
            entity.ToTable("sec_session");
            entity.HasKey(session => new { session.CompanyId, session.SessionId });
            entity.Property(session => session.RefreshTokenHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(session => new { session.CompanyId, session.UserId });
            entity.HasIndex(session => new { session.CompanyId, session.FamilyId });
            entity.HasIndex(session => new { session.CompanyId, session.RefreshTokenHash }).IsUnique();
            entity.HasOne<Company>()
                .WithMany()
                .HasForeignKey(session => session.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(session => session.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
