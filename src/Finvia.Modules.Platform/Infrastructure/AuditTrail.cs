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
        var afterHash = Hashing.Sha256Hex(string.Concat(entityType, "|", entityId, "|", operation, "|", fieldDeltaJson));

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

        foreach (var entry in entries)
        {
            if (entry.Seq != expected)
            {
                return new AuditVerificationResult(false, entries.Count, entry.Seq);
            }

            var recomputed = ComputeEntryHash(
                previous,
                entry.Seq,
                entry.OccurredAt,
                entry.ActorUserId,
                entry.CommandId,
                entry.EntityType,
                entry.EntityId,
                entry.AfterHash);

            if (!HashesEqual(recomputed, entry.EntryHash) || !HashesEqual(previous, entry.PrevHash))
            {
                return new AuditVerificationResult(false, entries.Count, entry.Seq);
            }

            previous = entry.EntryHash;
            expected++;
        }

        // A checkpoint pins a hash to a position: an entry deleted from anywhere below it — including the
        // newest entry, which the head alone cannot protect — no longer matches.
        var byPosition = entries.ToDictionary(entry => entry.Seq);

        foreach (var checkpoint in checkpoints)
        {
            if (!byPosition.TryGetValue(checkpoint.CheckpointSeq, out var atPosition)
                || !HashesEqual(atPosition.EntryHash, checkpoint.ChainHash))
            {
                return new AuditVerificationResult(false, entries.Count, checkpoint.CheckpointSeq);
            }
        }

        if (head is null)
        {
            return entries.Count == 0
                ? new AuditVerificationResult(true, 0, null)
                : new AuditVerificationResult(false, entries.Count, 1);
        }

        var headAgrees = head.HeadSeq == expected - 1 && HashesEqual(head.HeadHash, previous);
        return new AuditVerificationResult(headAgrees, entries.Count, headAgrees ? null : expected - 1);
    }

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
