using Finvia.Kernel.Primitives;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Persistence.Model;

/// <summary>
/// The tenant root: one company, the unit of isolation, checkout and reporting
/// (<c>03-DATABASE-DESIGN</c> §4.1).
/// </summary>
/// <remarks>
/// The entity lives with the shared model rather than in the Platform module because every
/// company-scoped table carries a foreign key to it, and a module may not reference another module.
/// The Platform module owns its behaviour.
/// </remarks>
public sealed class Company : ICompanyOwned
{
    /// <summary>Gets or sets the company identity, which is also its own scope.</summary>
    public Ulid CompanyId { get; set; }

    /// <summary>Gets or sets the short code used in routing and file names.</summary>
    public string CompanyCode { get; set; } = string.Empty;

    /// <summary>Gets or sets the display name.</summary>
    public string CompanyName { get; set; } = string.Empty;

    /// <summary>Gets or sets the books-beginning-from date.</summary>
    public DateOnly FinancialYearStart { get; set; }

    /// <summary>Gets or sets the base currency (ISO 4217).</summary>
    public string BaseCurrency { get; set; } = "INR";

    /// <summary>Gets or sets the period-lock boundary; posting on or before it is refused.</summary>
    public DateOnly? BooksLockedUntil { get; set; }

    /// <summary>Gets or sets a value indicating whether the company can be posted to.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Gets or sets the creation instant in UTC.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets the creating actor.</summary>
    public Ulid CreatedBy { get; set; }
}

/// <summary>The mapping of the tenant root.</summary>
public sealed class CompanyModel : IModelContributor
{
    /// <inheritdoc />
    public string ModuleCode => "PLT";

    /// <inheritdoc />
    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<Company>(entity =>
        {
            entity.ToTable("plt_company");
            entity.HasKey(company => company.CompanyId);
            entity.Property(company => company.CompanyCode).HasMaxLength(20).IsRequired();
            entity.Property(company => company.CompanyName).HasMaxLength(200).IsRequired();
            entity.Property(company => company.BaseCurrency).HasMaxLength(3).IsRequired();
            entity.Property(company => company.CreatedAt).IsRequired();
            entity.HasIndex(company => company.CompanyCode).IsUnique();
        });
    }
}
