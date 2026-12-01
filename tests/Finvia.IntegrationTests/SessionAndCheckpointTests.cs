using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Modules.Security.Identity;
using Finvia.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Finvia.IntegrationTests;

/// <summary>Sessions and audit checkpoints, which together close the M1 identity and audit gates.</summary>
public sealed class SessionAndCheckpointTests
{
    [Fact]
    public async Task A_session_renews_once_and_the_old_token_stops_working()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var sessions = harness.Get<SessionService>();

        var started = await sessions.StartAsync(harness.OwnerId);

        Assert.StartsWith("c.", started.RefreshToken, StringComparison.Ordinal);
        Assert.True(started.ExpiresAt > DateTimeOffset.UtcNow);

        var (renewed, userId) = await sessions.RefreshAsync(started.RefreshToken);

        Assert.Equal(harness.OwnerId, userId);
        Assert.NotEqual(started.RefreshToken, renewed.RefreshToken);
        Assert.NotEqual(started.SessionId, renewed.SessionId);

        var (again, _) = await sessions.RefreshAsync(renewed.RefreshToken);
        Assert.NotEqual(renewed.RefreshToken, again.RefreshToken);

        // The previous token was revoked in the same transaction that issued its replacement, so a stolen
        // token is useless as soon as the real client renews, and replaying it revokes the whole family.
        var refusal = await Assert.ThrowsAsync<FinviaDomainException>(
            () => sessions.RefreshAsync(started.RefreshToken));

        Assert.Equal(FinviaErrorCodes.SessionInvalid, refusal.Code);

        var descendantRefusal = await Assert.ThrowsAsync<FinviaDomainException>(
            () => sessions.RefreshAsync(again.RefreshToken));

        Assert.Equal(FinviaErrorCodes.SessionInvalid, descendantRefusal.Code);
    }

    [Fact]
    public async Task Replaying_a_rotated_refresh_token_revokes_the_entire_token_family()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var sessions = harness.Get<SessionService>();
        var t1 = await sessions.StartAsync(harness.OwnerId);
        var (t2, _) = await sessions.RefreshAsync(t1.RefreshToken);
        var (t3, _) = await sessions.RefreshAsync(t2.RefreshToken);

        var replay = await Assert.ThrowsAsync<FinviaDomainException>(
            () => sessions.RefreshAsync(t1.RefreshToken));
        Assert.Equal(FinviaErrorCodes.SessionInvalid, replay.Code);

        var descendant = await Assert.ThrowsAsync<FinviaDomainException>(
            () => sessions.RefreshAsync(t3.RefreshToken));
        Assert.Equal(FinviaErrorCodes.SessionInvalid, descendant.Code);
    }

    [Fact]
    public async Task Concurrent_refresh_allows_at_most_one_winner_and_revokes_family_on_reuse()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        var started = default(SessionTicket)!;

        using (harness.EnterCompanyScope())
        {
            started = await harness.Get<SessionService>().StartAsync(harness.OwnerId);
        }

        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<(bool Succeeded, SessionTicket? Ticket)> TryRefreshAsync()
        {
            await barrier.Task;
            using var scope = harness.Services.GetRequiredService<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>().CreateScope();
            var companyScope = scope.ServiceProvider.GetRequiredService<Finvia.Persistence.Tenancy.CompanyScope>();
            using var entered = companyScope.Enter(harness.CompanyId);
            var svc = scope.ServiceProvider.GetRequiredService<SessionService>();

            try
            {
                var (ticket, _) = await svc.RefreshAsync(started.RefreshToken);
                return (true, ticket);
            }
            catch (FinviaDomainException ex) when (ex.Code == FinviaErrorCodes.SessionInvalid)
            {
                return (false, null);
            }
        }

        var tasks = new[] { TryRefreshAsync(), TryRefreshAsync(), TryRefreshAsync() };
        barrier.SetResult();
        var results = await Task.WhenAll(tasks);

        var winners = results.Where(r => r.Succeeded).ToList();
        var losers = results.Where(r => !r.Succeeded).ToList();

        Assert.Single(winners);
        Assert.Equal(2, losers.Count);

        // Because losers attempted to reuse an already-rotated token, the token family must be revoked.
        using (harness.EnterCompanyScope())
        {
            var refusal = await Assert.ThrowsAsync<FinviaDomainException>(
                () => harness.Get<SessionService>().RefreshAsync(winners[0].Ticket!.RefreshToken));
            Assert.Equal(FinviaErrorCodes.SessionInvalid, refusal.Code);
        }
    }

    [Fact]
    public async Task A_session_bound_to_one_device_refuses_another()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var sessions = harness.Get<SessionService>();
        var device = Ulid.New();

        var started = await sessions.StartAsync(harness.OwnerId, device);

        var refusal = await Assert.ThrowsAsync<FinviaDomainException>(
            () => sessions.RefreshAsync(started.RefreshToken, Ulid.New()));

        Assert.Equal(FinviaErrorCodes.SessionDeviceMismatch, refusal.Code);

        // A refused renewal must not revoke the session: the real device still renews.
        var (renewed, _) = await sessions.RefreshAsync(started.RefreshToken, device);
        Assert.NotNull(renewed.RefreshToken);
    }

    [Fact]
    public async Task A_revoked_session_cannot_renew()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var sessions = harness.Get<SessionService>();
        var started = await sessions.StartAsync(harness.OwnerId);

        Assert.True(await sessions.RevokeAsync(started.RefreshToken));

        var refusal = await Assert.ThrowsAsync<FinviaDomainException>(
            () => sessions.RefreshAsync(started.RefreshToken));

        Assert.Equal(FinviaErrorCodes.SessionInvalid, refusal.Code);
    }

    [Fact]
    public async Task A_token_from_another_company_is_refused_outside_its_scope()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var sessions = harness.Get<SessionService>();
        var started = await sessions.StartAsync(harness.OwnerId);

        var otherCompany = await harness.AddOtherCompanyAsync("SESS-OTHER");

        using (harness.Get<Finvia.Persistence.Tenancy.CompanyScope>().Enter(otherCompany))
        {
            var refusal = await Assert.ThrowsAsync<FinviaDomainException>(
                () => sessions.RefreshAsync(started.RefreshToken));

            Assert.Equal(FinviaErrorCodes.CompanyScopeRequired, refusal.Code);
        }
    }

    [Fact]
    public async Task A_checkpoint_detects_entries_removed_from_the_end_of_the_chain()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var trail = harness.Get<AuditTrail>();
        var bus = harness.Get<Finvia.Kernel.Commands.ICommandBus>();

        await bus.SendAsync(new PingCommand(Ulid.New(), "first", new DateOnly(2026, 5, 1)), harness.OwnerContext);
        await bus.SendAsync(new PingCommand(Ulid.New(), "second", new DateOnly(2026, 5, 1)), harness.OwnerContext);

        var checkpoint = await trail.CreateCheckpointAsync(harness.OwnerContext);
        Assert.Equal(2, checkpoint.CheckpointSeq);

        var valid = await trail.VerifyAsync();
        Assert.True(valid.IsValid);

        // The head row alone cannot detect this: rolling the head back makes the remaining chain look
        // complete. The checkpoint is what makes the removal visible, even when the attacker also drops
        // the append-only trigger — the strongest tamper this schema can model.
        var db = harness.Get<FinviaDbContext>();
        await db.Database.ExecuteSqlAsync($"DROP TRIGGER trg_plt_audit_event_no_delete");
        await db.Database.ExecuteSqlAsync($"DELETE FROM plt_audit_event WHERE seq = 2");
        await db.Database.ExecuteSqlAsync($"UPDATE plt_audit_chain SET head_seq = 1");

        var broken = await trail.VerifyAsync();

        Assert.False(broken.IsValid);
        Assert.Equal(checkpoint.CheckpointSeq, broken.FirstBrokenSeq);
    }

    [Fact]
    public async Task A_checkpoint_cannot_be_rewritten()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var trail = harness.Get<AuditTrail>();
        await trail.CreateCheckpointAsync(harness.OwnerContext);

        var db = harness.Get<FinviaDbContext>();

        var failure = await Assert.ThrowsAnyAsync<Exception>(
            () => db.Database.ExecuteSqlAsync($"UPDATE plt_audit_checkpoint SET chain_hash = 'x'"));

        Assert.Contains("AUDIT_APPEND_ONLY", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Audit_entries_truncate_timestamps_to_microseconds_and_verify_without_tracking()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var trail = harness.Get<AuditTrail>();
        var bus = harness.Get<Finvia.Kernel.Commands.ICommandBus>();

        await bus.SendAsync(new PingCommand(Ulid.New(), "precision", new DateOnly(2026, 5, 1)), harness.OwnerContext);

        var db = harness.Get<FinviaDbContext>();
        var entries = await db.Set<AuditEvent>().ToListAsync();
        Assert.NotEmpty(entries);
        Assert.All(entries, entry => Assert.Equal(0, entry.OccurredAt.Ticks % TimeSpan.TicksPerMicrosecond));

        db.ChangeTracker.Clear();

        var verification = await trail.VerifyAsync();
        Assert.True(verification.IsValid);
    }

    [Fact]
    public async Task Verify_detects_tampered_audit_payload_even_when_stored_hashes_are_untouched()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var trail = harness.Get<AuditTrail>();
        var bus = harness.Get<Finvia.Kernel.Commands.ICommandBus>();
        await bus.SendAsync(new PingCommand(Ulid.New(), "original", new DateOnly(2026, 5, 1)), harness.OwnerContext);

        var db = harness.Get<FinviaDbContext>();
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER trg_plt_audit_event_no_update");
        var tamperedPayload = "{\"tampered\":true}";
        await db.Database.ExecuteSqlAsync(
            $"UPDATE plt_audit_event SET field_delta_json = {tamperedPayload} WHERE seq = 1");

        var verification = await trail.VerifyAsync();
        Assert.False(verification.IsValid);
        Assert.Equal(1, verification.FirstBrokenSeq);
    }

    [Fact]
    public async Task Verify_accepts_sequence_zero_checkpoint_on_empty_chain()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var trail = harness.Get<AuditTrail>();
        var checkpoint = await trail.CreateCheckpointAsync(harness.OwnerContext);
        Assert.Equal(0, checkpoint.CheckpointSeq);

        var verification = await trail.VerifyAsync();
        Assert.True(verification.IsValid);
        Assert.Equal(0, verification.Entries);
        Assert.Null(verification.FirstBrokenSeq);

        var db = harness.Get<FinviaDbContext>();
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER trg_plt_audit_checkpoint_no_update");
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE plt_audit_checkpoint SET chain_hash = 'forged' WHERE checkpoint_seq = 0");

        var forged = await trail.VerifyAsync();
        Assert.False(forged.IsValid);
        Assert.Equal(0, forged.FirstBrokenSeq);
    }

    [Fact]
    public async Task VerifyHistoricalCompatibility_accepts_pre_59baa5b_submicrosecond_entry_read_only_without_mutating_db()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var trail = harness.Get<AuditTrail>();
        var bus = harness.Get<Finvia.Kernel.Commands.ICommandBus>();
        await bus.SendAsync(new PingCommand(Ulid.New(), "legacy", new DateOnly(2026, 5, 1)), harness.OwnerContext);

        var db = harness.Get<FinviaDbContext>();
        var entry = await db.Set<AuditEvent>().SingleAsync();
        var subMicroOccurredAt = entry.OccurredAt.AddTicks(7);
        var legacyEntryHash = Finvia.Kernel.Integrity.Hashing.Sha256Hex(
            entry.PrevHash,
            entry.Seq.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Finvia.Kernel.Integrity.Hashing.Canonical(subMicroOccurredAt),
            entry.ActorUserId.Value,
            entry.CommandId.Value,
            entry.EntityType,
            entry.EntityId,
            entry.AfterHash);

        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER trg_plt_audit_event_no_update");
        await db.Database.ExecuteSqlAsync(
            $"UPDATE plt_audit_event SET entry_hash = {legacyEntryHash} WHERE seq = 1");
        await db.Database.ExecuteSqlAsync(
            $"UPDATE plt_audit_chain SET head_hash = {legacyEntryHash} WHERE company_id = {harness.CompanyId.Value}");

        var strict = await trail.VerifyAsync();
        Assert.False(strict.IsValid);
        Assert.Equal(1, strict.FirstBrokenSeq);

        var historical = await trail.VerifyHistoricalCompatibilityAsync();
        Assert.True(historical.IsValid);
        Assert.Equal(1, historical.Entries);
        Assert.Null(historical.FirstBrokenSeq);
        Assert.Equal(1, historical.LegacySubMicrosecondMatches);

        // Read-only guarantee: the stored hash in the database must remain untouched.
        var afterEntryHash = await db.Set<AuditEvent>().AsNoTracking().Select(e => e.EntryHash).SingleAsync();
        Assert.Equal(legacyEntryHash, afterEntryHash);
    }
}
