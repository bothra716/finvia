using Finvia.Kernel.Primitives;
using Finvia.Persistence.Model;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Modules.Platform.Infrastructure;

/// <summary>An open or closed accounting period (<c>03</c> §4.2).</summary>
public sealed class CompanyPeriod : ICompanyOwned
{
    /// <summary>Gets or sets the owning company.</summary>
    public Ulid CompanyId { get; set; }

    /// <summary>Gets or sets the period identity.</summary>
    public Ulid PeriodId { get; set; }

    /// <summary>Gets or sets the display name, for example <c>2026-27</c>.</summary>
    public string PeriodName { get; set; } = string.Empty;

    /// <summary>Gets or sets the first day covered.</summary>
    public DateOnly PeriodStart { get; set; }

    /// <summary>Gets or sets the last day covered.</summary>
    public DateOnly PeriodEnd { get; set; }

    /// <summary>Gets or sets a value indicating whether posting is refused.</summary>
    public bool IsLocked { get; set; }

    /// <summary>Gets or sets when the period was locked.</summary>
    public DateTimeOffset? LockedAt { get; set; }

    /// <summary>Gets or sets who locked it.</summary>
    public Ulid? LockedBy { get; set; }
}

/// <summary>An immutable audit entry (<c>03</c> §4.4, <c>06</c> §5).</summary>
public sealed class AuditEvent : ICompanyOwned, IAppendOnly
{
    /// <summary>Gets or sets the owning company; the chain is per company.</summary>
    public Ulid CompanyId { get; set; }

    /// <summary>Gets or sets the entry identity.</summary>
    public Ulid EventId { get; set; }

    /// <summary>Gets or sets the monotonic position within the company's chain.</summary>
    public long Seq { get; set; }

    /// <summary>Gets or sets the command that produced the entry.</summary>
    public Ulid CommandId { get; set; }

    /// <summary>Gets or sets the owning module code.</summary>
    public string Module { get; set; } = string.Empty;

    /// <summary>Gets or sets the affected entity type.</summary>
    public string EntityType { get; set; } = string.Empty;

    /// <summary>Gets or sets the affected entity identity.</summary>
    public string EntityId { get; set; } = string.Empty;

    /// <summary>Gets or sets the operation: <c>CREATE</c>, <c>ALTER</c>, <c>CANCEL</c> or <c>DENY</c>.</summary>
    public string Operation { get; set; } = string.Empty;

    /// <summary>Gets or sets the field-level delta as JSON.</summary>
    public string FieldDeltaJson { get; set; } = "{}";

    /// <summary>Gets or sets the SHA-256 of the canonical state after the change.</summary>
    public string AfterHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the acting user.</summary>
    public Ulid ActorUserId { get; set; }

    /// <summary>Gets or sets the instant the entry was written, in UTC.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>Gets or sets the previous entry's hash, or 64 zeros for the first entry.</summary>
    public string PrevHash { get; set; } = string.Empty;

    /// <summary>Gets or sets this entry's chained hash.</summary>
    public string EntryHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the correlation identifier tying a command to its events.</summary>
    public string? CorrelationId { get; set; }
}

/// <summary>The signed-in-progress head of a company's audit chain.</summary>
public sealed class AuditChainHead : ICompanyOwned
{
    /// <summary>Gets or sets the owning company.</summary>
    public Ulid CompanyId { get; set; }

    /// <summary>Gets or sets the last sequence number written.</summary>
    public long HeadSeq { get; set; }

    /// <summary>Gets or sets the last entry's hash.</summary>
    public string HeadHash { get; set; } = string.Empty;

    /// <summary>Gets or sets when the head moved.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// A periodic digest of a company's audit chain (<c>06</c> §5.5).
/// </summary>
/// <remarks>
/// The chain makes deletion visible only from the entry that follows the gap. A checkpoint records the
/// chain hash at a position, so deleting entries from the <em>end</em> of the chain — the one edit the head
/// alone cannot detect — is caught at the next verification.
/// </remarks>
public sealed class AuditCheckpoint : ICompanyOwned, IAppendOnly
{
    /// <summary>Gets or sets the owning company.</summary>
    public Ulid CompanyId { get; set; }

    /// <summary>Gets or sets the checkpoint identity.</summary>
    public Ulid CheckpointId { get; set; }

    /// <summary>Gets or sets the last entry position the digest covers.</summary>
    public long CheckpointSeq { get; set; }

    /// <summary>Gets or sets the chain hash at that position.</summary>
    public string ChainHash { get; set; } = string.Empty;

    /// <summary>Gets or sets how many entries the digest covers.</summary>
    public long EntryCount { get; set; }

    /// <summary>Gets or sets the instant the digest was taken, in UTC.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets who took the digest.</summary>
    public Ulid CreatedBy { get; set; }
}

/// <summary>An event written in the command's transaction and dispatched after commit (<c>AD-06</c>).</summary>
public sealed class OutboxEvent : ICompanyOwned
{
    /// <summary>Gets or sets the owning company.</summary>
    public Ulid CompanyId { get; set; }

    /// <summary>Gets or sets the event identity every consumer deduplicates on.</summary>
    public Ulid OutboxId { get; set; }

    /// <summary>Gets or sets the per-company dispatch order.</summary>
    public long Seq { get; set; }

    /// <summary>Gets or sets the command that raised the event.</summary>
    public Ulid CommandId { get; set; }

    /// <summary>Gets or sets the event type.</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>Gets or sets the payload as JSON.</summary>
    public string PayloadJson { get; set; } = "{}";

    /// <summary>Gets or sets the instant the event was raised, in UTC.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>Gets or sets when a consumer completed it.</summary>
    public DateTimeOffset? ProcessedAt { get; set; }

    /// <summary>Gets or sets how many delivery attempts have been made.</summary>
    public int Attempts { get; set; }
}

/// <summary>The record that makes a command idempotent (<c>02</c> §7.4).</summary>
public sealed class CommandIdempotency : ICompanyOwned
{
    /// <summary>Gets or sets the owning company.</summary>
    public Ulid CompanyId { get; set; }

    /// <summary>Gets or sets the client-generated command identity.</summary>
    public Ulid CommandId { get; set; }

    /// <summary>Gets or sets the command type name.</summary>
    public string CommandType { get; set; } = string.Empty;

    /// <summary>Gets or sets the acting user.</summary>
    public Ulid ActorUserId { get; set; }

    /// <summary>Gets or sets the SHA-256 hex digest of the canonical command payload.</summary>
    public string RequestHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the state: <c>in_progress</c> or <c>completed</c>.</summary>
    public string Status { get; set; } = "in_progress";

    /// <summary>Gets or sets the stored result, returned on replay.</summary>
    public string? ResultJson { get; set; }

    /// <summary>Gets or sets the instant the record was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets the instant the command completed.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Gets or sets when the record may be purged; default 72 hours.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>A server-side monotonic counter, never authored by a client (<c>08</c> §5.4).</summary>
public sealed class CompanySequence : ICompanyOwned
{
    /// <summary>Gets or sets the owning company.</summary>
    public Ulid CompanyId { get; set; }

    /// <summary>Gets or sets the counter name, for example <c>plt_outbox</c>.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the next value to hand out.</summary>
    public long NextValue { get; set; }
}

/// <summary>An effective-dated statutory parameter (<c>SR-1</c>…<c>SR-6</c>, <c>08</c> §7.2).</summary>
public sealed class StatutoryParameter : ICompanyOwned
{
    /// <summary>Gets or sets the owning company.</summary>
    public Ulid CompanyId { get; set; }

    /// <summary>Gets or sets the parameter identity.</summary>
    public Ulid ParameterId { get; set; }

    /// <summary>Gets or sets the statutory domain: <c>GST</c>, <c>TDS</c>, <c>TCS</c>, <c>PT</c> or <c>PAYROLL</c>.</summary>
    public string Domain { get; set; } = string.Empty;

    /// <summary>Gets or sets the stable code, for example <c>GST.RATE.STANDARD</c>.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Gets or sets the provision the value comes from.</summary>
    public string SectionRef { get; set; } = string.Empty;

    /// <summary>Gets or sets the jurisdiction: <c>IN</c> or a state code.</summary>
    public string Jurisdiction { get; set; } = "IN";

    /// <summary>Gets or sets the first date the value applies.</summary>
    public DateOnly EffectiveFrom { get; set; }

    /// <summary>Gets or sets the last date the value applies, when fixed.</summary>
    public DateOnly? EffectiveTo { get; set; }

    /// <summary>Gets or sets the percentage value, when the parameter is a rate.</summary>
    public Rate6? ValueRate { get; set; }

    /// <summary>Gets or sets the amount value, when the parameter is a threshold or slab.</summary>
    public Money4? ValueAmount { get; set; }

    /// <summary>Gets or sets the primary citation.</summary>
    public string? SourceCitation { get; set; }

    /// <summary>Gets or sets the SHA-256 of the cited provision's text.</summary>
    public string? CitationTextHash { get; set; }

    /// <summary>Gets or sets the controlling <c>L-</c> item, when one applies.</summary>
    public string? LItem { get; set; }

    /// <summary>Gets or sets the lifecycle state.</summary>
    public string Status { get; set; } = "draft";

    /// <summary>Gets or sets the reviewing professional.</summary>
    public string? ReviewerName { get; set; }

    /// <summary>Gets or sets the verification record reference.</summary>
    public string? ReviewRecordRef { get; set; }

    /// <summary>Gets or sets when the value was reviewed.</summary>
    public DateTimeOffset? ReviewedAt { get; set; }

    /// <summary>Gets or sets the fixture that pins the value's arithmetic.</summary>
    public string? FixtureId { get; set; }

    /// <summary>Gets or sets a value indicating whether that fixture has been promoted out of draft.</summary>
    public bool FixturePromoted { get; set; }

    /// <summary>Gets or sets when the value was activated for this company.</summary>
    public DateTimeOffset? ActivatedAt { get; set; }

    /// <summary>Gets or sets who activated it.</summary>
    public Ulid? ActivatedBy { get; set; }

    /// <summary>Gets or sets the creation instant.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets the creating actor.</summary>
    public Ulid CreatedBy { get; set; }
}

/// <summary>The signed verification record for one statutory domain (<c>08</c> §7.3).</summary>
public sealed class StatutoryDomainRecord : ICompanyOwned
{
    /// <summary>Gets or sets the owning company.</summary>
    public Ulid CompanyId { get; set; }

    /// <summary>Gets or sets the statutory domain.</summary>
    public string Domain { get; set; } = string.Empty;

    /// <summary>Gets or sets the signed review record reference.</summary>
    public string? ReviewRecordRef { get; set; }

    /// <summary>Gets or sets when the record was signed.</summary>
    public DateTimeOffset? SignedAt { get; set; }

    /// <summary>Gets or sets who signed it.</summary>
    public Ulid? SignedBy { get; set; }

    /// <summary>Gets or sets the closed <c>L-</c> items, comma separated.</summary>
    public string ClosedLItems { get; set; } = string.Empty;
}

/// <summary>
/// The Platform module's tables: company, periods, audit, outbox, idempotency, sequences and parameters.
/// </summary>
public sealed class PlatformModel : IModelContributor
{
    /// <inheritdoc />
    public string ModuleCode => "PLT";

    /// <inheritdoc />
    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<CompanyPeriod>(entity =>
        {
            entity.ToTable("plt_company_period", table =>
                table.HasCheckConstraint("CK_plt_company_period_range", "period_end >= period_start"));
            entity.HasKey(period => new { period.CompanyId, period.PeriodId });
            entity.Property(period => period.PeriodName).HasMaxLength(20).IsRequired();
            entity.HasIndex(period => new { period.CompanyId, period.PeriodStart }).IsUnique();
            entity.HasOne<Company>()
                .WithMany()
                .HasForeignKey(period => period.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AuditEvent>(entity =>
        {
            entity.ToTable("plt_audit_event");
            entity.HasKey(entry => new { entry.CompanyId, entry.EventId });
            entity.Property(entry => entry.Module).HasMaxLength(20).IsRequired();
            entity.Property(entry => entry.EntityType).HasMaxLength(60).IsRequired();
            entity.Property(entry => entry.EntityId).HasMaxLength(64).IsRequired();
            entity.Property(entry => entry.Operation).HasMaxLength(10).IsRequired();
            entity.Property(entry => entry.PrevHash).HasMaxLength(64).IsRequired();
            entity.Property(entry => entry.EntryHash).HasMaxLength(64).IsRequired();
            entity.Property(entry => entry.AfterHash).HasMaxLength(64).IsRequired();
            entity.Property(entry => entry.CorrelationId).HasMaxLength(64);
            entity.HasIndex(entry => new { entry.CompanyId, entry.Seq }).IsUnique();
            entity.HasOne<Company>()
                .WithMany()
                .HasForeignKey(entry => entry.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AuditChainHead>(entity =>
        {
            entity.ToTable("plt_audit_chain");
            entity.HasKey(head => head.CompanyId);
            entity.Property(head => head.HeadHash).HasMaxLength(64).IsRequired();
            entity.HasOne<Company>()
                .WithMany()
                .HasForeignKey(head => head.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AuditCheckpoint>(entity =>
        {
            entity.ToTable("plt_audit_checkpoint");
            entity.HasKey(checkpoint => new { checkpoint.CompanyId, checkpoint.CheckpointId });
            entity.Property(checkpoint => checkpoint.ChainHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(checkpoint => new { checkpoint.CompanyId, checkpoint.CheckpointSeq }).IsUnique();
            entity.HasOne<Company>()
                .WithMany()
                .HasForeignKey(checkpoint => checkpoint.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OutboxEvent>(entity =>
        {
            entity.ToTable("plt_outbox");
            entity.HasKey(entry => new { entry.CompanyId, entry.OutboxId });
            entity.Property(entry => entry.EventType).HasMaxLength(80).IsRequired();
            entity.HasIndex(entry => new { entry.CompanyId, entry.Seq }).IsUnique();
            entity.HasIndex(entry => new { entry.CompanyId, entry.ProcessedAt });
            entity.HasOne<Company>()
                .WithMany()
                .HasForeignKey(entry => entry.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CommandIdempotency>(entity =>
        {
            entity.ToTable("plt_command_idempotency");
            entity.HasKey(record => new { record.CompanyId, record.CommandId });
            entity.Property(record => record.CommandType).HasMaxLength(200).IsRequired();
            entity.Property(record => record.RequestHash).HasMaxLength(64).IsRequired();
            entity.Property(record => record.Status).HasMaxLength(20).IsRequired();
            entity.HasIndex(record => record.ExpiresAt);
            entity.HasOne<Company>()
                .WithMany()
                .HasForeignKey(record => record.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CompanySequence>(entity =>
        {
            entity.ToTable("plt_sequence");
            entity.HasKey(sequence => new { sequence.CompanyId, sequence.Name });
            entity.Property(sequence => sequence.Name).HasMaxLength(60).IsRequired();
            entity.HasOne<Company>()
                .WithMany()
                .HasForeignKey(sequence => sequence.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StatutoryParameter>(entity =>
        {
            entity.ToTable("plt_statutory_parameter", table =>
                table.HasCheckConstraint(
                    "CK_plt_statutory_parameter_value",
                    "(value_rate IS NULL) <> (value_amount IS NULL)"));
            entity.HasKey(parameter => new { parameter.CompanyId, parameter.ParameterId });
            entity.Property(parameter => parameter.Domain).HasMaxLength(20).IsRequired();
            entity.Property(parameter => parameter.Code).HasMaxLength(80).IsRequired();
            entity.Property(parameter => parameter.SectionRef).HasMaxLength(60).IsRequired();
            entity.Property(parameter => parameter.Jurisdiction).HasMaxLength(10).IsRequired();
            entity.Property(parameter => parameter.Status).HasMaxLength(20).IsRequired();
            entity.Property(parameter => parameter.SourceCitation).HasMaxLength(500);
            entity.Property(parameter => parameter.CitationTextHash).HasMaxLength(64);
            entity.Property(parameter => parameter.LItem).HasMaxLength(20);
            entity.Property(parameter => parameter.ReviewerName).HasMaxLength(200);
            entity.Property(parameter => parameter.ReviewRecordRef).HasMaxLength(200);
            entity.Property(parameter => parameter.FixtureId).HasMaxLength(80);
            entity.HasIndex(parameter => new { parameter.CompanyId, parameter.Domain, parameter.Code, parameter.EffectiveFrom })
                .IsUnique();
            entity.HasOne<Company>()
                .WithMany()
                .HasForeignKey(parameter => parameter.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StatutoryDomainRecord>(entity =>
        {
            entity.ToTable("plt_statutory_domain_record");
            entity.HasKey(record => new { record.CompanyId, record.Domain });
            entity.Property(record => record.Domain).HasMaxLength(20);
            entity.Property(record => record.ReviewRecordRef).HasMaxLength(200);
            entity.Property(record => record.ClosedLItems).HasMaxLength(400);
            entity.HasOne<Company>()
                .WithMany()
                .HasForeignKey(record => record.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
