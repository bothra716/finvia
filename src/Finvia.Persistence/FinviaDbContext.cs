using System.Linq.Expressions;
using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;
using Finvia.Persistence.Converters;
using Finvia.Persistence.Model;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Persistence;

/// <summary>
/// The single relational context of an installation.
/// </summary>
/// <remarks>
/// <para>
/// One context for every module, because one command is one transaction spanning every module it
/// touches (<c>AD-05</c>, <c>NFR-DAT-02</c>). Modules keep ownership of their entities and mappings and
/// contribute them through <see cref="IModelContributor"/>.
/// </para>
/// <para>
/// Two guarantees are applied here and nowhere else: every company-owned row is stamped with the
/// resolved scope and refused when it belongs elsewhere, and no audit row can be updated or deleted
/// (<c>06</c> §5.3).
/// </para>
/// </remarks>
public sealed class FinviaDbContext : DbContext
{
    private readonly IEnumerable<IModelContributor> _contributors;
    private readonly CompanyScope _scope;
    private readonly PersistenceProvider _provider;

    /// <summary>Initialises the context.</summary>
    /// <param name="options">Provider-specific options.</param>
    /// <param name="scope">The company scope of the current unit of work.</param>
    /// <param name="contributors">The module mappings to compose.</param>
    /// <param name="provider">The selected provider.</param>
    public FinviaDbContext(
        DbContextOptions<FinviaDbContext> options,
        CompanyScope scope,
        IEnumerable<IModelContributor> contributors,
        PersistenceProvider provider)
        : base(options)
    {
        _scope = scope;
        _contributors = contributors;
        _provider = provider;
    }

    /// <summary>Gets the company scope in force, refusing to proceed when none is set.</summary>
    /// <remarks>
    /// Every query filter reads this, so a query without a scope throws rather than returning every
    /// company's rows (<c>08</c> §2.1 layer 2).
    /// </remarks>
    public Ulid CurrentCompanyId => _scope.RequiredCompanyId;

    /// <summary>Gets the selected provider, for diagnostics and migration decisions.</summary>
    public PersistenceProvider Provider => _provider;

    /// <inheritdoc />
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        configurationBuilder.Properties<Ulid>()
            .HaveConversion<UlidToStringConverter>()
            .HaveMaxLength(26);

        if (_provider == PersistenceProvider.Sqlite)
        {
            configurationBuilder.Properties<Money4>().HaveConversion<Money4ToMinorUnitsConverter>().HaveColumnType("INTEGER");
            configurationBuilder.Properties<Qty4>().HaveConversion<Qty4ToMinorUnitsConverter>().HaveColumnType("INTEGER");
            configurationBuilder.Properties<Rate6>().HaveConversion<Rate6ToMicroUnitsConverter>().HaveColumnType("INTEGER");
            configurationBuilder.Properties<FxRate8>().HaveConversion<FxRate8ToNanoUnitsConverter>().HaveColumnType("INTEGER");
        }
        else
        {
            configurationBuilder.Properties<Money4>().HaveConversion<Money4ToDecimalConverter>().HaveColumnType("numeric(19,4)");
            configurationBuilder.Properties<Qty4>().HaveConversion<Qty4ToDecimalConverter>().HaveColumnType("numeric(19,4)");
            configurationBuilder.Properties<Rate6>().HaveConversion<Rate6ToDecimalConverter>().HaveColumnType("numeric(9,6)");
            configurationBuilder.Properties<FxRate8>().HaveConversion<FxRate8ToDecimalConverter>().HaveColumnType("numeric(19,8)");
        }
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        foreach (var contributor in _contributors)
        {
            contributor.Configure(modelBuilder);
        }

        ApplyCompanyFilters(modelBuilder);
        ApplySnakeCaseColumns(modelBuilder);
    }

    /// <summary>
    /// Renames every column to lower_snake_case, as <c>03-DATABASE-DESIGN</c> §3.1 requires.
    /// </summary>
    /// <remarks>
    /// Columns are named once, here, so a module's mapping cannot drift from the naming rule and no
    /// reader has to guess whether a column is <c>CompanyId</c> or <c>company_id</c>.
    /// </remarks>
    private static void ApplySnakeCaseColumns(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                var name = property.GetColumnName();
                if (!string.IsNullOrEmpty(name))
                {
                    property.SetColumnName(ToSnakeCase(name));
                }
            }
        }
    }

    private static string ToSnakeCase(string name)
    {
        var builder = new System.Text.StringBuilder(name.Length + 8);

        for (var index = 0; index < name.Length; index++)
        {
            var character = name[index];
            var isUpper = char.IsUpper(character);

            if (isUpper && index > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(character));
        }

        return builder.ToString();
    }

    /// <inheritdoc />
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampAndGuard();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <inheritdoc />
    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        StampAndGuard();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ApplyCompanyFilters(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (entityType.IsOwned() || !typeof(ICompanyOwned).IsAssignableFrom(entityType.ClrType))
            {
                continue;
            }

            var parameter = Expression.Parameter(entityType.ClrType, "entity");
            var companyProperty = Expression.Property(parameter, nameof(ICompanyOwned.CompanyId));
            var currentScope = Expression.Property(Expression.Constant(this), nameof(CurrentCompanyId));
            var filter = Expression.Lambda(Expression.Equal(companyProperty, currentScope), parameter);

            modelBuilder.Entity(entityType.ClrType).HasQueryFilter(filter);
        }
    }

    private void StampAndGuard()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State == EntityState.Unchanged)
            {
                continue;
            }

            if (entry.Entity is IAppendOnly &&
                entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new FinviaDomainException(
                    FinviaErrorCodes.AppendOnlyViolation,
                    $"{entry.Entity.GetType().Name} is append-only: {entry.State} is refused.");
            }

            if (entry.Entity is not ICompanyOwned owned)
            {
                continue;
            }

            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            var companyId = CurrentCompanyId;
            if (owned.CompanyId.IsEmpty)
            {
                owned.CompanyId = companyId;
            }
            else if (owned.CompanyId != companyId)
            {
                throw new FinviaDomainException(
                    FinviaErrorCodes.CompanyMismatch,
                    $"{entry.Entity.GetType().Name} belongs to {owned.CompanyId}, not the resolved scope {companyId}.");
            }
        }
    }
}
