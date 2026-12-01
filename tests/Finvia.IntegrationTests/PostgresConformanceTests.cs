using Finvia.Kernel.Commands;
using Finvia.Kernel.Primitives;
using Finvia.Modules.Platform.Infrastructure;
using Xunit.Abstractions;

namespace Finvia.IntegrationTests;

/// <summary>
/// Cross-provider conformance: the same command, the same rules, PostgreSQL (<c>08</c> §1.6).
/// </summary>
/// <remarks>
/// The suite needs a live PostgreSQL instance and is skipped when none is configured, because a
/// self-skipping test that reports green without a server would be a lie about conformance. Point
/// <c>FINVIA_POSTGRES</c> at a database owned by a test user to run it; the schema is created by the
/// same migrations the SQLite suite applies.
/// </remarks>
public sealed class PostgresConformanceTests
{
    private readonly ITestOutputHelper _output;

    public PostgresConformanceTests(ITestOutputHelper output) => _output = output;

    [SkippableFact]
    public async Task The_ping_pipeline_behaves_identically_on_postgresql()
    {
        var connectionString = Environment.GetEnvironmentVariable("FINVIA_POSTGRES");

        // Reported as skipped by the test runner, never as passed: an unexecuted conformance check that
        // shows green is a false statement about the second provider.
        Skip.If(
            string.IsNullOrWhiteSpace(connectionString),
            "FINVIA_POSTGRES is not set, so PostgreSQL conformance was NOT executed; " +
            "only the SQLite provider is verified in this run.");

        await using var harness = await PlatformHarness.CreateAsync(
            Finvia.Persistence.PersistenceProvider.PostgreSql,
            connectionString);
        using var scope = harness.EnterCompanyScope();

        var command = new PingCommand(Ulid.New(), "postgres", new DateOnly(2026, 5, 1));
        var first = await harness.Get<ICommandBus>().SendAsync(command, harness.OwnerContext);
        var replay = await harness.Get<ICommandBus>().SendAsync(command, harness.OwnerContext);

        Assert.False(first.Replayed);
        Assert.True(replay.Replayed);

        // The chain verification is a read, so it must run inside the transaction that carries the
        // company context; without one the row-level-security policy correctly returns no rows.
        AuditVerificationResult verification = default!;
        await harness.InCompanyAsync(harness.CompanyId, async () =>
            verification = await harness.Get<AuditTrail>().VerifyAsync());

        Assert.True(verification.IsValid);
        Assert.Equal(1, verification.Entries);
    }
}
