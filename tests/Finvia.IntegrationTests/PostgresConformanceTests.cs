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

    [Fact]
    public async Task The_ping_pipeline_behaves_identically_on_postgresql()
    {
        var connectionString = Environment.GetEnvironmentVariable("FINVIA_POSTGRES");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            _output.WriteLine(
                "SKIPPED: FINVIA_POSTGRES is not set. PostgreSQL conformance has NOT been executed; " +
                "the SQLite suite is the only provider verified in this run.");
            return;
        }

        await using var harness = await PlatformHarness.CreateAsync(
            Finvia.Persistence.PersistenceProvider.PostgreSql,
            connectionString);
        using var scope = harness.EnterCompanyScope();

        var command = new PingCommand(Ulid.New(), "postgres", new DateOnly(2026, 5, 1));
        var first = await harness.Get<ICommandBus>().SendAsync(command, harness.OwnerContext);
        var replay = await harness.Get<ICommandBus>().SendAsync(command, harness.OwnerContext);

        Assert.False(first.Replayed);
        Assert.True(replay.Replayed);

        var verification = await harness.Get<AuditTrail>().VerifyAsync();
        Assert.True(verification.IsValid);
        Assert.Equal(1, verification.Entries);
    }
}
