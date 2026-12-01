using Finvia.Kernel.Commands;
using Finvia.Kernel.Errors;
using Finvia.Kernel.Integrity;
using Finvia.Kernel.Primitives;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Finvia.IntegrationTests;

/// <summary>
/// The M1 exit criteria, proved against a real migrated database: idempotent replay, a valid audit
/// chain, permission denial, and the period rule.
/// </summary>
public sealed class CommandPipelineTests
{
    [Fact]
    public async Task Ping_is_applied_once_and_its_replay_returns_the_stored_result()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var bus = harness.Get<ICommandBus>();
        var command = new PingCommand(Ulid.New(), "hello", new DateOnly(2026, 5, 1));

        var first = await bus.SendAsync(command, harness.OwnerContext);
        var replay = await bus.SendAsync(command, harness.OwnerContext);

        Assert.False(first.Replayed);
        Assert.True(replay.Replayed);
        Assert.Equal(first.Result.Message, replay.Result.Message);
        Assert.Equal(first.Result.Period, replay.Result.Period);
        Assert.Equal(first.Result.AppliedAt, replay.Result.AppliedAt);

        var verification = await harness.Get<AuditTrail>().VerifyAsync();
        Assert.True(verification.IsValid);
        Assert.Equal(1, verification.Entries);

        var db = harness.Get<FinviaDbContext>();
        Assert.Equal(1, await db.Set<OutboxEvent>().CountAsync());
        Assert.Equal(1, await db.Set<CommandIdempotency>().CountAsync());
    }

    [Fact]
    public async Task A_command_without_its_permission_is_refused_and_the_denial_is_audited()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var bus = harness.Get<ICommandBus>();
        var command = new PingCommand(Ulid.New(), "denied", new DateOnly(2026, 5, 1));

        var refusal = await Assert.ThrowsAsync<FinviaDomainException>(
            () => bus.SendAsync(command, harness.UnprivilegedContext));

        Assert.Equal(FinviaErrorCodes.PermissionDenied, refusal.Code);

        var db = harness.Get<FinviaDbContext>();
        var denials = await db.Set<AuditEvent>().Where(entry => entry.Operation == "DENY").ToListAsync();

        Assert.Single(denials);
        Assert.Contains("platform.ping", denials[0].FieldDeltaJson, StringComparison.Ordinal);

        var verification = await harness.Get<AuditTrail>().VerifyAsync();
        Assert.True(verification.IsValid);
    }

    [Fact]
    public async Task Posting_into_a_locked_period_is_refused()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var db = harness.Get<FinviaDbContext>();
        var period = await db.Set<CompanyPeriod>().SingleAsync();
        await harness.Get<PeriodService>().LockAsync(period.PeriodId, harness.OwnerId);

        var refusal = await Assert.ThrowsAsync<FinviaDomainException>(() =>
            harness.Get<ICommandBus>().SendAsync(
                new PingCommand(Ulid.New(), "locked", new DateOnly(2026, 5, 1)),
                harness.OwnerContext));

        Assert.Equal(FinviaErrorCodes.PeriodLocked, refusal.Code);
        Assert.Equal(0, await db.Set<AuditEvent>().CountAsync());
    }

    [Fact]
    public async Task A_posting_date_outside_every_period_is_refused()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var refusal = await Assert.ThrowsAsync<FinviaDomainException>(() =>
            harness.Get<ICommandBus>().SendAsync(
                new PingCommand(Ulid.New(), "out of range", new DateOnly(2030, 1, 1)),
                harness.OwnerContext));

        Assert.Equal(FinviaErrorCodes.PeriodNotFound, refusal.Code);
    }

    [Fact]
    public async Task The_audit_chain_detects_an_entry_that_does_not_link()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var bus = harness.Get<ICommandBus>();
        await bus.SendAsync(new PingCommand(Ulid.New(), "first", new DateOnly(2026, 5, 1)), harness.OwnerContext);

        var db = harness.Get<FinviaDbContext>();
        db.Add(new AuditEvent
        {
            CompanyId = harness.CompanyId,
            EventId = Ulid.New(),
            Seq = 99,
            CommandId = Ulid.New(),
            Module = "PLT",
            EntityType = "forged",
            EntityId = "1",
            Operation = "CREATE",
            FieldDeltaJson = "{}",
            AfterHash = Hashing.Sha256Hex("x"),
            ActorUserId = harness.OwnerId,
            OccurredAt = DateTimeOffset.UtcNow,
            PrevHash = Hashing.GenesisHash,
            EntryHash = Hashing.Sha256Hex("forged"),
        });
        await db.SaveChangesAsync();

        var verification = await harness.Get<AuditTrail>().VerifyAsync();

        Assert.False(verification.IsValid);
        Assert.Equal(99, verification.FirstBrokenSeq);
    }

    [Fact]
    public async Task The_audit_table_refuses_update_and_delete()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        await harness.Get<ICommandBus>().SendAsync(
            new PingCommand(Ulid.New(), "audit me", new DateOnly(2026, 5, 1)),
            harness.OwnerContext);

        var db = harness.Get<FinviaDbContext>();

        var update = await Assert.ThrowsAnyAsync<Exception>(
            () => db.Database.ExecuteSqlAsync($"UPDATE plt_audit_event SET operation = 'ALTER'"));
        Assert.Contains("AUDIT_APPEND_ONLY", update.Message, StringComparison.Ordinal);

        var delete = await Assert.ThrowsAnyAsync<Exception>(
            () => db.Database.ExecuteSqlAsync($"DELETE FROM plt_audit_event"));
        Assert.Contains("AUDIT_APPEND_ONLY", delete.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_outbox_event_is_dispatched_after_commit_and_marked_processed()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        await harness.Get<ICommandBus>().SendAsync(
            new PingCommand(Ulid.New(), "dispatch", new DateOnly(2026, 5, 1)),
            harness.OwnerContext);

        var dispatched = await harness.Get<OutboxDispatcher>().DispatchPendingAsync(harness.CompanyId);

        Assert.Equal(1, dispatched);
        Assert.Equal(0, await harness.Get<OutboxDispatcher>().DispatchPendingAsync(harness.CompanyId));

        var stored = await harness.Get<FinviaDbContext>().Set<OutboxEvent>().SingleAsync();
        Assert.NotNull(stored.ProcessedAt);
        Assert.Equal(1, stored.Attempts);
    }

    [Fact]
    public async Task Idempotency_replay_rejects_different_actor_and_different_command_type()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var db = harness.Get<FinviaDbContext>();
        var bus = new CommandBus(
            db,
            harness.Get<IEnumerable<ICommandHandler>>().Append(new AlternateCommandHandler()),
            harness.Get<Finvia.Contracts.Security.IAuthorizationPolicy>(),
            harness.Get<Finvia.Persistence.Tenancy.CompanyScope>(),
            harness.Get<AuditTrail>(),
            harness.Get<OutboxWriter>(),
            harness.Get<Finvia.Kernel.Time.IClock>());

        var commandId = Ulid.New();
        var first = await bus.SendAsync(new PingCommand(commandId, "hello", new DateOnly(2026, 5, 1)), harness.OwnerContext);
        Assert.False(first.Replayed);

        // Different actor with the same commandId must be refused.
        var otherActor = new CommandContext(harness.CompanyId, Ulid.New(), harness.OwnerContext.Permissions);
        var actorConflict = await Assert.ThrowsAsync<FinviaDomainException>(
            () => bus.SendAsync(new PingCommand(commandId, "hello", new DateOnly(2026, 5, 1)), otherActor));
        Assert.Equal(FinviaErrorCodes.IdempotencyConflict, actorConflict.Code);

        // Different command type with the same commandId and same actor must be refused.
        var typeConflict = await Assert.ThrowsAsync<FinviaDomainException>(
            () => bus.SendAsync(new AlternateCommand(commandId), harness.OwnerContext));
        Assert.Equal(FinviaErrorCodes.IdempotencyConflict, typeConflict.Code);

        // Same company, actor, command type and commandId with a different request payload must be refused.
        var payloadConflict = await Assert.ThrowsAsync<FinviaDomainException>(
            () => bus.SendAsync(new PingCommand(commandId, "tampered-payload", new DateOnly(2026, 5, 1)), harness.OwnerContext));
        Assert.Equal(FinviaErrorCodes.IdempotencyConflict, payloadConflict.Code);
    }

    [Fact]
    public async Task Concurrent_conflicting_replay_allows_at_most_one_execution_and_refuses_conflict()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        var commandId = Ulid.New();
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<(bool Succeeded, string? Code)> SendAsync(string message)
        {
            await barrier.Task;
            using var scope = harness.Services.GetRequiredService<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>().CreateScope();
            var bus = scope.ServiceProvider.GetRequiredService<ICommandBus>();

            try
            {
                await bus.SendAsync(new PingCommand(commandId, message, new DateOnly(2026, 5, 1)), harness.OwnerContext);
                return (true, null);
            }
            catch (FinviaDomainException ex) when (ex.Code == FinviaErrorCodes.IdempotencyConflict)
            {
                return (false, ex.Code);
            }
        }

        var tasks = new[] { SendAsync("payload-alpha"), SendAsync("payload-beta") };
        barrier.SetResult();
        var results = await Task.WhenAll(tasks);

        Assert.Single(results, r => r.Succeeded);
        var conflict = Assert.Single(results, r => !r.Succeeded);
        Assert.Equal(FinviaErrorCodes.IdempotencyConflict, conflict.Code);
    }

    private sealed record AlternateCommand(Ulid CommandId) : ICommand<string>
    {
        public string Permission => Finvia.Kernel.Security.Permissions.PlatformPing;
    }

    private sealed class AlternateCommandHandler : ICommandHandler
    {
        public Type CommandType => typeof(AlternateCommand);

        public Task<object?> HandleAsync(object command, CommandContext context, CancellationToken cancellationToken) =>
            Task.FromResult<object?>("alt");
    }
}
