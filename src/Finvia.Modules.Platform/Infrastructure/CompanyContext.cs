using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Time;
using Finvia.Persistence;
using Finvia.Persistence.Model;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Modules.Platform.Infrastructure;

/// <summary>Creates and manages companies.</summary>
public sealed class CompanyService
{
    private readonly FinviaDbContext _db;
    private readonly IClock _clock;

    /// <summary>Initialises the service.</summary>
    /// <param name="db">The context.</param>
    /// <param name="clock">The clock.</param>
    public CompanyService(FinviaDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>Registers a company and enters its scope.</summary>
    /// <param name="companyId">The client-generated company identity.</param>
    /// <param name="code">The short code, unique across the installation.</param>
    /// <param name="name">The display name.</param>
    /// <param name="financialYearStart">The books-beginning-from date.</param>
    /// <param name="actor">The creating user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The created company.</returns>
    /// <exception cref="FinviaDomainException">Thrown when the code is taken.</exception>
    public async Task<Company> CreateAsync(
        Ulid companyId,
        string code,
        string name,
        DateOnly financialYearStart,
        Ulid actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        // A company code is unique across the installation (`03` §4.1), so this check deliberately
        // steps outside the tenant filter: two companies may not share a code, and a duplicate would
        // make file routing ambiguous.
        var taken = await _db
            .Set<Company>()
            .IgnoreQueryFilters()
            .AnyAsync(company => company.CompanyCode == code, cancellationToken)
            .ConfigureAwait(false);

        if (taken)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.DuplicateKey,
                $"Company code '{code}' is already in use.");
        }

        var created = new Company
        {
            CompanyId = companyId,
            CompanyCode = code,
            CompanyName = name,
            FinancialYearStart = financialYearStart,
            CreatedAt = _clock.UtcNow,
            CreatedBy = actor,
        };

        _db.Add(created);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return created;
    }
}

/// <summary>Owns the fiscal year and the open/closed period model (<c>REQ-PLT-002</c>).</summary>
public sealed class PeriodService
{
    private readonly FinviaDbContext _db;
    private readonly IClock _clock;

    /// <summary>Initialises the service.</summary>
    /// <param name="db">The context.</param>
    /// <param name="clock">The clock.</param>
    public PeriodService(FinviaDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>Adds a period to the scoped company.</summary>
    /// <param name="name">The display name, for example <c>2026-27</c>.</param>
    /// <param name="start">The first day covered.</param>
    /// <param name="end">The last day covered.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The created period.</returns>
    /// <exception cref="FinviaDomainException">Thrown when the range is invalid or overlaps another period.</exception>
    public async Task<CompanyPeriod> CreateAsync(
        string name,
        DateOnly start,
        DateOnly end,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (end < start)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.PeriodRangeInvalid,
                $"Period '{name}' ends before it starts.");
        }

        var overlaps = await _db
            .Set<CompanyPeriod>()
            .AnyAsync(
                period => period.PeriodStart <= end && start <= period.PeriodEnd,
                cancellationToken)
            .ConfigureAwait(false);

        if (overlaps)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.DuplicateKey,
                $"Period '{name}' overlaps an existing period.");
        }

        var created = new CompanyPeriod
        {
            CompanyId = _db.CurrentCompanyId,
            PeriodId = Ulid.New(),
            PeriodName = name,
            PeriodStart = start,
            PeriodEnd = end,
        };

        _db.Add(created);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return created;
    }

    /// <summary>Finds the period covering a date.</summary>
    /// <param name="date">The transaction date.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The covering period, or <see langword="null"/>.</returns>
    public async Task<CompanyPeriod?> FindCoveringAsync(DateOnly date, CancellationToken cancellationToken = default) =>
        await _db
            .Set<CompanyPeriod>()
            .FirstOrDefaultAsync(
                period => period.PeriodStart <= date && date <= period.PeriodEnd,
                cancellationToken)
            .ConfigureAwait(false);

    /// <summary>Refuses a posting that is not allowed on the supplied date.</summary>
    /// <param name="date">The transaction date.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The open period that covers the date.</returns>
    /// <exception cref="FinviaDomainException">
    /// Thrown with <c>COMPANY_INACTIVE</c>, <c>PERIOD_NOT_FOUND</c> or <c>PERIOD_LOCKED</c>.
    /// </exception>
    /// <remarks>
    /// The period is resolved from the transaction date, never from the current setting
    /// (<c>SR-3</c>); a backdated posting therefore faces the period that was in force then.
    /// </remarks>
    public async Task<CompanyPeriod> EnsurePostableAsync(DateOnly date, CancellationToken cancellationToken = default)
    {
        var company = await _db.Set<Company>().SingleAsync(cancellationToken).ConfigureAwait(false);

        if (!company.IsActive)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.CompanyInactive,
                $"Company '{company.CompanyCode}' is shut.");
        }

        if (company.BooksLockedUntil is { } lockedUntil && date <= lockedUntil)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.PeriodLocked,
                $"Books are locked up to {lockedUntil:yyyy-MM-dd}; posting on {date:yyyy-MM-dd} is refused.");
        }

        var period = await FindCoveringAsync(date, cancellationToken).ConfigureAwait(false)
            ?? throw new FinviaDomainException(
                FinviaErrorCodes.PeriodNotFound,
                $"No period covers {date:yyyy-MM-dd}.");

        if (period.IsLocked)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.PeriodLocked,
                $"Period '{period.PeriodName}' is closed.");
        }

        return period;
    }

    /// <summary>Closes a period against further posting.</summary>
    /// <param name="periodId">The period to close.</param>
    /// <param name="actor">The user closing it.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The closed period.</returns>
    public async Task<CompanyPeriod> LockAsync(Ulid periodId, Ulid actor, CancellationToken cancellationToken = default)
    {
        var period = await _db
            .Set<CompanyPeriod>()
            .SingleOrDefaultAsync(candidate => candidate.PeriodId == periodId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new FinviaDomainException(FinviaErrorCodes.NotFound, $"Period {periodId} does not exist here.");

        period.IsLocked = true;
        period.LockedAt = _clock.UtcNow;
        period.LockedBy = actor;

        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return period;
    }
}
