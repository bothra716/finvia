using Finvia.Kernel.Errors;
using Finvia.Kernel.Integrity;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Time;
using Finvia.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Modules.Platform.Infrastructure;

/// <summary>
/// Holds statutory rates, thresholds and slabs as effective-dated data and refuses to activate an
/// unverified value (<c>SR-1</c>…<c>SR-6</c>, <c>08-ARCHITECTURE-DECISIONS-ADDENDUM</c> §7).
/// </summary>
/// <remarks>
/// <para>
/// No statutory number is a code constant: a rate is a row with a jurisdiction, an effective range and
/// a citation. Resolution is by transaction date, never by "the current setting" (<c>SR-3</c>), and no
/// resolution falls back to a neighbouring year or a global default.
/// </para>
/// <para>
/// Activation is a user action with an identity and an audit entry, and it is refused unless the
/// domain's review record is signed, its controlling <c>L-</c> item is closed, the row carries a
/// primary citation, and its fixture has been promoted.
/// </para>
/// </remarks>
public sealed class StatutoryParameterStore
{
    private static readonly string[] Domains = ["GST", "TDS", "TCS", "PT", "PAYROLL"];

    private readonly FinviaDbContext _db;
    private readonly IClock _clock;

    /// <summary>Initialises the store.</summary>
    /// <param name="db">The context.</param>
    /// <param name="clock">The clock.</param>
    public StatutoryParameterStore(FinviaDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>Adds a parameter in <c>draft</c> state: structure now, value later.</summary>
    /// <param name="actor">The user creating it.</param>
    /// <param name="domain">The statutory domain.</param>
    /// <param name="code">The stable code.</param>
    /// <param name="sectionRef">The provision it comes from.</param>
    /// <param name="effectiveFrom">The first date the value applies.</param>
    /// <param name="effectiveTo">The last date, when fixed.</param>
    /// <param name="rate">The percentage value, when the parameter is a rate.</param>
    /// <param name="amount">The amount value, when it is a threshold or slab.</param>
    /// <param name="lItem">The controlling <c>L-</c> item, when one applies.</param>
    /// <param name="fixtureId">The fixture pinning the value's arithmetic.</param>
    /// <param name="jurisdiction">The jurisdiction; <c>IN</c> by default.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The drafted parameter.</returns>
    /// <exception cref="FinviaDomainException">Thrown when the domain, value or range is invalid.</exception>
    public async Task<StatutoryParameter> AddDraftAsync(
        Ulid actor,
        string domain,
        string code,
        string sectionRef,
        DateOnly effectiveFrom,
        DateOnly? effectiveTo = null,
        Rate6? rate = null,
        Money4? amount = null,
        string? lItem = null,
        string? fixtureId = null,
        string jurisdiction = "IN",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionRef);

        if (!Domains.Contains(domain, StringComparer.Ordinal))
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.StatutoryParameterValueInvalid,
                $"'{domain}' is not a statutory domain ({string.Join(", ", Domains)}).");
        }

        if (rate is null == amount is null)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.StatutoryParameterValueInvalid,
                "A parameter carries exactly one of a rate or an amount.");
        }

        if (effectiveTo is { } end && end < effectiveFrom)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.StatutoryParameterRangeInvalid,
                $"Parameter '{code}' ends before it starts.");
        }

        var created = new StatutoryParameter
        {
            CompanyId = _db.CurrentCompanyId,
            ParameterId = Ulid.New(),
            Domain = domain,
            Code = code,
            SectionRef = sectionRef,
            Jurisdiction = jurisdiction,
            EffectiveFrom = effectiveFrom,
            EffectiveTo = effectiveTo,
            ValueRate = rate,
            ValueAmount = amount,
            LItem = lItem,
            FixtureId = fixtureId,
            Status = "draft",
            CreatedAt = _clock.UtcNow,
            CreatedBy = actor,
        };

        _db.Add(created);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return created;
    }

    /// <summary>Records the primary citation and moves a parameter from <c>draft</c> to <c>cited</c>.</summary>
    /// <param name="parameterId">The parameter.</param>
    /// <param name="citation">The citation string, naming the Act, Rule or Notification.</param>
    /// <param name="citationText">The text of the provision; only its hash is stored.</param>
    /// <param name="lItem">The controlling <c>L-</c> item, when the row does not already carry one.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The cited parameter.</returns>
    /// <exception cref="FinviaDomainException">Thrown when the parameter is missing or the citation is empty.</exception>
    public async Task<StatutoryParameter> CiteAsync(
        Ulid parameterId,
        string citation,
        string citationText,
        string? lItem = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(citation);
        ArgumentException.ThrowIfNullOrWhiteSpace(citationText);

        var parameter = await FindAsync(parameterId, cancellationToken).ConfigureAwait(false);

        parameter.SourceCitation = citation;
        parameter.CitationTextHash = Hashing.Sha256Hex(citationText);
        parameter.LItem = lItem ?? parameter.LItem;
        parameter.Status = "cited";

        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return parameter;
    }

    /// <summary>Records the signed verification for one statutory domain.</summary>
    /// <param name="domain">The domain the record covers.</param>
    /// <param name="reviewRecordRef">The signed review record's reference.</param>
    /// <param name="closedLItems">The closed <c>L-</c> items, comma separated.</param>
    /// <param name="signer">The professional or owner who signed it.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored domain record.</returns>
    public async Task<StatutoryDomainRecord> SignDomainAsync(
        string domain,
        string reviewRecordRef,
        string closedLItems,
        Ulid signer,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reviewRecordRef);

        var record = await _db
            .Set<StatutoryDomainRecord>()
            .SingleOrDefaultAsync(candidate => candidate.Domain == domain, cancellationToken)
            .ConfigureAwait(false);

        if (record is null)
        {
            record = new StatutoryDomainRecord { CompanyId = _db.CurrentCompanyId, Domain = domain };
            _db.Add(record);
        }

        record.ReviewRecordRef = reviewRecordRef;
        record.ClosedLItems = closedLItems ?? string.Empty;
        record.SignedAt = _clock.UtcNow;
        record.SignedBy = signer;

        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return record;
    }

    /// <summary>Activates a cited parameter for the company, superseding the row it replaces.</summary>
    /// <param name="parameterId">The parameter to activate.</param>
    /// <param name="actor">The activating user, who must hold <c>tax.parameter.activate</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The active parameter.</returns>
    /// <remarks>
    /// Every refusal names a stable code so the caller can tell a missing signature from a missing
    /// citation. There is no "activate all" and no silent substitution: a refusal leaves the company on
    /// its previous set, or on none.
    /// </remarks>
    /// <exception cref="FinviaDomainException">Thrown with the gate's stable code.</exception>
    public async Task<StatutoryParameter> ActivateAsync(
        Ulid parameterId,
        Ulid actor,
        CancellationToken cancellationToken = default)
    {
        var parameter = await FindAsync(parameterId, cancellationToken).ConfigureAwait(false);

        var record = await _db
            .Set<StatutoryDomainRecord>()
            .SingleOrDefaultAsync(candidate => candidate.Domain == parameter.Domain, cancellationToken)
            .ConfigureAwait(false);

        if (record?.SignedAt is null || string.IsNullOrWhiteSpace(record.ReviewRecordRef))
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.StatutoryDomainNotVerified,
                $"No signed IG-05/{parameter.Domain} record exists for this company.");
        }

        if (!string.IsNullOrWhiteSpace(parameter.LItem))
        {
            var closed = record.ClosedLItems
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (!closed.Contains(parameter.LItem, StringComparer.Ordinal))
            {
                throw new FinviaDomainException(
                    FinviaErrorCodes.StatutoryLItemOpen,
                    $"Parameter '{parameter.Code}' depends on {parameter.LItem}, which is still open.");
            }
        }

        if (parameter.Status is not ("cited" or "active") ||
            string.IsNullOrWhiteSpace(parameter.SourceCitation) ||
            string.IsNullOrWhiteSpace(parameter.CitationTextHash))
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.StatutoryParameterNotCited,
                $"Parameter '{parameter.Code}' carries no primary citation with an effective range.");
        }

        if (!parameter.FixturePromoted)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.StatutoryFixtureNotPromoted,
                $"Parameter '{parameter.Code}' has an unpromoted fixture.");
        }

        var overlaps = await _db
            .Set<StatutoryParameter>()
            .Where(other =>
                other.ParameterId != parameter.ParameterId &&
                other.Domain == parameter.Domain &&
                other.Code == parameter.Code &&
                other.Status == "active" &&
                other.EffectiveFrom <= (parameter.EffectiveTo ?? DateOnly.MaxValue) &&
                parameter.EffectiveFrom <= (other.EffectiveTo ?? DateOnly.MaxValue))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (overlaps.Count > 0)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.StatutoryParameterConflict,
                $"Parameter '{parameter.Code}' overlaps an active row for the same key and date.");
        }

        var superseded = await _db
            .Set<StatutoryParameter>()
            .Where(other =>
                other.ParameterId != parameter.ParameterId &&
                other.Domain == parameter.Domain &&
                other.Code == parameter.Code &&
                other.Status == "active")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var previous in superseded)
        {
            previous.Status = "superseded";
        }

        parameter.Status = "active";
        parameter.ActivatedAt = _clock.UtcNow;
        parameter.ActivatedBy = actor;

        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return parameter;
    }

    /// <summary>Promotes the fixture that pins a value's arithmetic.</summary>
    /// <param name="parameterId">The parameter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated parameter.</returns>
    public async Task<StatutoryParameter> PromoteFixtureAsync(Ulid parameterId, CancellationToken cancellationToken = default)
    {
        var parameter = await FindAsync(parameterId, cancellationToken).ConfigureAwait(false);
        parameter.FixturePromoted = true;
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return parameter;
    }

    /// <summary>Resolves the active parameter in force on a transaction date.</summary>
    /// <param name="domain">The statutory domain.</param>
    /// <param name="code">The parameter code.</param>
    /// <param name="transactionDate">The date the transaction occurred.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The parameter in force.</returns>
    /// <exception cref="FinviaDomainException">
    /// Thrown with <c>STATUTORY_PARAMETER_UNRESOLVED</c> when nothing is active for the date, and
    /// <c>STATUTORY_PARAMETER_CONFLICT</c> when two active rows overlap.
    /// </exception>
    public async Task<StatutoryParameter> ResolveAsync(
        string domain,
        string code,
        DateOnly transactionDate,
        CancellationToken cancellationToken = default)
    {
        var candidates = await _db
            .Set<StatutoryParameter>()
            .Where(parameter =>
                parameter.Domain == domain &&
                parameter.Code == code &&
                parameter.Status == "active" &&
                parameter.EffectiveFrom <= transactionDate &&
                (parameter.EffectiveTo == null || transactionDate <= parameter.EffectiveTo))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return candidates.Count switch
        {
            1 => candidates[0],
            0 => throw new FinviaDomainException(
                FinviaErrorCodes.StatutoryParameterUnresolved,
                $"No active {domain}/{code} parameter covers {transactionDate:yyyy-MM-dd}."),
            _ => throw new FinviaDomainException(
                FinviaErrorCodes.StatutoryParameterConflict,
                $"Two active {domain}/{code} parameters cover {transactionDate:yyyy-MM-dd}."),
        };
    }

    private async Task<StatutoryParameter> FindAsync(Ulid parameterId, CancellationToken cancellationToken) =>
        await _db
            .Set<StatutoryParameter>()
            .SingleOrDefaultAsync(parameter => parameter.ParameterId == parameterId, cancellationToken)
            .ConfigureAwait(false)
        ?? throw new FinviaDomainException(
            FinviaErrorCodes.StatutoryParameterNotFound,
            $"Parameter {parameterId} does not exist in this company.");
}
