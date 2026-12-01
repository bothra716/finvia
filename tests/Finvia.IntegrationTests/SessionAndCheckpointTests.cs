using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Modules.Security.Identity;
using Finvia.Persistence;
using Microsoft.EntityFrameworkCore;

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

        // The previous token was revoked in the same transaction that issued its replacement, so a stolen
        // token is useless as soon as the real client renews.
        var refusal = await Assert.ThrowsAsync<FinviaDomainException>(
            () => sessions.RefreshAsync(started.RefreshToken));

        Assert.Equal(FinviaErrorCodes.SessionInvalid, refusal.Code);

        var (again, _) = await sessions.RefreshAsync(renewed.RefreshToken);
        Assert.NotEqual(renewed.RefreshToken, again.RefreshToken);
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
}
