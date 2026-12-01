using System.Security.Cryptography;
using System.Text;
using Finvia.Kernel.Commands;
using Finvia.Kernel.Integrity;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Time;
using Finvia.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Modules.Platform.Infrastructure;

/// <summary>The result of re-walking one company's audit chain.</summary>
/// <param name="IsValid">Whether every link and the head agree.</param>
/// <param name="Entries">How many entries were walked.</param>
/// <param name="FirstBrokenSeq">The first position that failed, when the chain is broken.</param>
public sealed record AuditVerificationResult(bool IsValid, long Entries, long? FirstBrokenSeq);

/// <summary>
/// The result of a read-only audit chain verification that also checks pre-59baa5b PostgreSQL
/// sub-microsecond timestamp compatibility without modifying any persisted record.
/// </summary>
/// <param name="IsValid">Whether every link, payload hash, checkpoint and head agree.</param>
/// <param name="Entries">How many entries were walked.</param>
/// <param name="FirstBrokenSeq">The first position that failed, when the chain is broken.</param>
/// <param name="LegacySubMicrosecondMatches">
/// Count of entries whose <c>EntryHash</c> matched a <c>+1..+9</c> tick (<c>100 ns</c>) offset of the
/// microsecond-truncated PostgreSQL <c>timestamptz</c> value.
/// </param>
public sealed record HistoricalAuditVerificationResult(
    bool IsValid,
    long Entries,
    long? FirstBrokenSeq,
    int LegacySubMicrosecondMatches);

/// <summary>
/// Writes and verifies the per-company audit chain (<c>06</c> §5.4).
/// </summary>
/// <remarks>
/// <para>
/// An entry is written in the same transaction as the change it records, so a financial change cannot
/// commit without its audit row (<c>NFR-INT-05</c>). The chain makes removal visible: deleting one row
/// breaks the <c>prev_hash</c> link at the next entry.
/// </para>
/// <para>
/// <c>entry_hash = SHA256(prev_hash | seq | occurred_at | actor | command | entity | after_hash)</c>.
/// </para>
/// </remarks>
public sealed class AuditTrail
{
    private readonly FinviaDbContext _db;
    private readonly IClock _clock;

    /// <summary>Initialises the trail.</summary>
    /// <param name="db">The command's context.</param>
    /// <param name="clock">The clock that timestamps entries.</param>
    public AuditTrail(FinviaDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>Appends one entry to the scoped company's chain.</summary>
    /// <param name="context">The command scope.</param>
    /// <param name="commandId">The command that produced the change.</param>
    /// <param name="entityType">The affected entity type.</param>
    /// <param name="entityId">The affected entity identity.</param>
    /// <param name="operation"><c>CREATE</c>, <c>ALTER</c>, <c>CANCEL</c> or <c>DENY</c>.</param>
    /// <param name="fieldDeltaJson">The field-level delta as JSON.</param>
    /// <param name="correlationId">The correlation identifier tying the command to its events.</param>
    /// <param name="module">The owning module code.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The entry as written.</returns>
    public async Task<AuditEvent> AppendAsync(
        CommandContext context,
        Ulid commandId,
        string entityType,
        string entityId,
        string operation,
        string fieldDeltaJson,
        string? correlationId = null,
        string module = "PLT",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(entityType);
        ArgumentException.ThrowIfNullOrWhiteSpace(entityId);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);

        var head = await LoadHeadAsync(cancellationToken).ConfigureAwait(false);
        var seq = head.HeadSeq + 1;
        // PostgreSQL timestamptz stores microsecond precision (10 ticks = 1 us); truncating here keeps
        // EntryHash identical before and after a database round-trip.
        var occurredAt = TruncateToMicroseconds(_clock.UtcNow);
        var afterHash = ComputeAfterHash(entityType, entityId, operation, fieldDeltaJson);

        var entry = new AuditEvent
        {
            CompanyId = context.CompanyId,
            EventId = Ulid.New(),
            Seq = seq,
            CommandId = commandId,
            Module = module,
            EntityType = entityType,
            EntityId = entityId,
            Operation = operation,
            FieldDeltaJson = fieldDeltaJson,
            AfterHash = afterHash,
            ActorUserId = context.ActorUserId,
            OccurredAt = occurredAt,
            PrevHash = head.HeadHash,
            EntryHash = ComputeEntryHash(head.HeadHash, seq, occurredAt, context.ActorUserId, commandId, entityType, entityId, afterHash),
            CorrelationId = correlationId,
        };

        _db.Add(entry);
        head.HeadSeq = seq;
        head.HeadHash = entry.EntryHash;
        head.UpdatedAt = occurredAt;

        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return entry;
    }

    /// <summary>Records a digest of the chain at its current head.</summary>
    /// <param name="context">The command scope.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The checkpoint as written.</returns>
    /// <remarks>
    /// Without a checkpoint the chain cannot detect the removal of its newest entries: the stored head is
    /// itself a row an attacker with write access could roll back. The digest is append-only, so rolling
    /// it back too requires forging a hash the verifier recomputes.
    /// </remarks>
    public async Task<AuditCheckpoint> CreateCheckpointAsync(
        CommandContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var head = await LoadHeadAsync(cancellationToken).ConfigureAwait(false);
        var checkpoint = new AuditCheckpoint
        {
            CompanyId = context.CompanyId,
            CheckpointId = Ulid.New(),
            CheckpointSeq = head.HeadSeq,
            ChainHash = head.HeadHash,
            EntryCount = head.HeadSeq,
            CreatedAt = _clock.UtcNow,
            CreatedBy = context.ActorUserId,
        };

        _db.Add(checkpoint);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return checkpoint;
    }

    /// <summary>Re-walks the scoped company's chain and compares it with the stored head and checkpoints.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The verification result.</returns>
    public async Task<AuditVerificationResult> VerifyAsync(CancellationToken cancellationToken = default)
    {
        var result = await VerifyCoreAsync(allowPre59baa5bSubMicrosecondFallback: false, cancellationToken)
            .ConfigureAwait(false);

        return new AuditVerificationResult(result.IsValid, result.Entries, result.FirstBrokenSeq);
    }

    /// <summary>
    /// Read-only verification procedure that also tolerates pre-59baa5b PostgreSQL entries whose
    /// <c>EntryHash</c> was computed before <c>timestamptz</c> microsecond truncation (<c>+1..+9</c>
    /// ticks). Never rewrites historical hashes, deletes audit records, or resets chains.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The verification result including the count of legacy sub-microsecond matches.</returns>
    public Task<HistoricalAuditVerificationResult> VerifyHistoricalCompatibilityAsync(
        CancellationToken cancellationToken = default) =>
        VerifyCoreAsync(allowPre59baa5bSubMicrosecondFallback: true, cancellationToken);

    private async Task<HistoricalAuditVerificationResult> VerifyCoreAsync(
        bool allowPre59baa5bSubMicrosecondFallback,
        CancellationToken cancellationToken)
    {
        var entries = await _db
            .Set<AuditEvent>()
            .AsNoTracking()
            .OrderBy(entry => entry.Seq)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var head = await _db.Set<AuditChainHead>().AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var checkpoints = await _db
            .Set<AuditCheckpoint>()
            .AsNoTracking()
            .OrderBy(checkpoint => checkpoint.CheckpointSeq)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var previous = Hashing.GenesisHash;
        long expected = 1;
        var legacyMatches = 0;

        foreach (var entry in entries)
        {
            if (entry.Seq != expected)
            {
                return new HistoricalAuditVerificationResult(false, entries.Count, entry.Seq, legacyMatches);
            }

            var expectedAfterHash = ComputeAfterHash(
                entry.EntityType,
                entry.EntityId,
                entry.Operation,
                entry.FieldDeltaJson);

            if (!HashesEqual(expectedAfterHash, entry.AfterHash) || !HashesEqual(previous, entry.PrevHash))
            {
                return new HistoricalAuditVerificationResult(false, entries.Count, entry.Seq, legacyMatches);
            }

            var recomputed = ComputeEntryHash(
                previous,
                entry.Seq,
                entry.OccurredAt,
                entry.ActorUserId,
                entry.CommandId,
                entry.EntityType,
                entry.EntityId,
                expectedAfterHash);

            if (!HashesEqual(recomputed, entry.EntryHash))
            {
                if (!allowPre59baa5bSubMicrosecondFallback
                    || !TryMatchPre59baa5bSubMicrosecond(entry, previous, expectedAfterHash))
                {
                    return new HistoricalAuditVerificationResult(false, entries.Count, entry.Seq, legacyMatches);
                }

                legacyMatches++;
            }

            previous = entry.EntryHash;
            expected++;
        }

        // A checkpoint pins a hash to a position: an entry deleted from anywhere below it — including the
        // newest entry, which the head alone cannot protect — no longer matches.
        var byPosition = entries.ToDictionary(entry => entry.Seq);

        foreach (var checkpoint in checkpoints)
        {
            if (checkpoint.CheckpointSeq == 0)
            {
                if (checkpoint.EntryCount != 0 || !HashesEqual(Hashing.GenesisHash, checkpoint.ChainHash))
                {
                    return new HistoricalAuditVerificationResult(false, entries.Count, 0, legacyMatches);
                }

                continue;
            }

            if (!byPosition.TryGetValue(checkpoint.CheckpointSeq, out var atPosition)
                || checkpoint.EntryCount != checkpoint.CheckpointSeq
                || !HashesEqual(atPosition.EntryHash, checkpoint.ChainHash))
            {
                return new HistoricalAuditVerificationResult(false, entries.Count, checkpoint.CheckpointSeq, legacyMatches);
            }
        }

        if (head is null)
        {
            return entries.Count == 0
                ? new HistoricalAuditVerificationResult(true, 0, null, legacyMatches)
                : new HistoricalAuditVerificationResult(false, entries.Count, 1, legacyMatches);
        }

        var headAgrees = head.HeadSeq == expected - 1 && HashesEqual(head.HeadHash, previous);
        return new HistoricalAuditVerificationResult(headAgrees, entries.Count, headAgrees ? null : expected - 1, legacyMatches);
    }

    private static bool TryMatchPre59baa5bSubMicrosecond(
        AuditEvent entry,
        string previous,
        string expectedAfterHash)
    {
        var utc = entry.OccurredAt.ToUniversalTime();
        if (utc.Ticks % TimeSpan.TicksPerMicrosecond != 0)
        {
            return false;
        }

        for (var ticks = 1; ticks < TimeSpan.TicksPerMicrosecond; ticks++)
        {
            var candidate = ComputeEntryHash(
                previous,
                entry.Seq,
                utc.AddTicks(ticks),
                entry.ActorUserId,
                entry.CommandId,
                entry.EntityType,
                entry.EntityId,
                expectedAfterHash);

            if (HashesEqual(candidate, entry.EntryHash))
            {
                return true;
            }
        }

        return false;
    }

    private static string ComputeAfterHash(
        string entityType,
        string entityId,
        string operation,
        string fieldDeltaJson) =>
        Hashing.Sha256Hex(string.Concat(entityType, "|", entityId, "|", operation, "|", fieldDeltaJson));

    private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset instant)
    {
        var utc = instant.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerMicrosecond), TimeSpan.Zero);
    }

    private static string ComputeEntryHash(
        string prevHash,
        long seq,
        DateTimeOffset occurredAt,
        Ulid actorUserId,
        Ulid commandId,
        string entityType,
        string entityId,
        string afterHash) =>
        Hashing.Sha256Hex(
            prevHash,
            seq.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Hashing.Canonical(occurredAt),
            actorUserId.Value,
            commandId.Value,
            entityType,
            entityId,
            afterHash);

    private static bool HashesEqual(string left, string right) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));

    private async Task<AuditChainHead> LoadHeadAsync(CancellationToken cancellationToken)
    {
        AuditChainHead? head;

        if (_db.Database.IsNpgsql())
        {
            var locked = await _db
                .Set<AuditChainHead>()
                .FromSql($"SELECT * FROM plt_audit_chain WHERE company_id = {_db.CurrentCompanyId.Value} FOR UPDATE")
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            head = locked.SingleOrDefault();
        }
        else
        {
            head = await _db.Set<AuditChainHead>().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }

        if (head is not null)
        {
            return head;
        }

        head = new AuditChainHead
        {
            CompanyId = _db.CurrentCompanyId,
            HeadSeq = 0,
            HeadHash = Hashing.GenesisHash,
            UpdatedAt = _clock.UtcNow,
        };

        _db.Add(head);
        return head;
    }
}
