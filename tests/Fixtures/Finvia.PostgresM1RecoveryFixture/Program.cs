using Finvia.Api.Startup;
using Finvia.Kernel.Commands;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Security;
using Finvia.Modules.Platform;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Modules.Security;
using Finvia.Modules.Security.Identity;
using Finvia.Persistence;
using Finvia.Persistence.Providers;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Finvia.PostgresM1RecoveryFixture;

internal static class Program
{
    private const string SourceDatabase = "finvia_m1_acceptance_source";
    private const string TargetDatabase = "finvia_ag01_verify_m1_acceptance";
    private const string Approval = "I_APPROVE_M1_RECOVERY_ON_NEW_55433_CLUSTER";
    private const string KernelApproval = "I_APPROVE_M1_KERNEL_ON_NEW_55434_CLUSTER";

    private static async Task<int> Main(string[] args)
    {
        if (args is ["--test-isolation"])
        {
            M1ClusterBinding.TestOffline();
            return 0;
        }

        if (args is [Approval or KernelApproval, "create-tls", var identifier, var dataDirectory, var rootPath])
        {
            M1ClusterBinding.WriteCertificates(identifier, dataDirectory, rootPath);
            return 0;
        }

        var (database, role, readOnly, port) = args switch
        {
            [Approval, "migrate"] => (SourceDatabase, "finvia_owner", false, 55433),
            [Approval, "seed"] => (SourceDatabase, "finvia_app", false, 55433),
            [Approval, "audit", _] => (TargetDatabase, "finvia_app", true, 55433),
            [KernelApproval, "migrate", var runId] when Guid.TryParseExact(runId, "N", out var run)
                && run != Guid.Empty && run.ToString("N") == runId =>
                ($"finvia_m1_kernel_{runId}", "finvia_owner", false, 55434),
            [KernelApproval, "migrate-reference", var runId] when Guid.TryParseExact(runId, "N", out var run)
                && run != Guid.Empty && run.ToString("N") == runId =>
                ($"finvia_m1_kernel_reference_{runId}", "finvia_owner", false, 55434),
            _ => throw new InvalidOperationException("Use the approved isolated M1 recovery harness."),
        };

        var clusterName = M1ClusterBinding.ClusterName(
            Environment.GetEnvironmentVariable("FINVIA_M1_EXPECTED_SYSTEM_IDENTIFIER") ?? string.Empty);
        var connection = new NpgsqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable("Finvia__ConnectionString") ?? string.Empty);
        if (connection.Host != "127.0.0.1" || connection.Port != port || connection.Database != database
            || connection.Username != role || string.IsNullOrEmpty(connection.Password)
            || connection.Pooling || connection.Multiplexing || connection.SslMode != SslMode.VerifyFull
            || connection.GssEncryptionMode != GssEncryptionMode.Disable
            || string.IsNullOrWhiteSpace(connection.RootCertificate)
            || (connection.Options ?? string.Empty) != (readOnly ? "-c default_transaction_read_only=on" : string.Empty))
        {
            throw new InvalidOperationException("The application connection is outside the isolated M1 contract.");
        }

        M1ClusterBinding.RequireTrustAnchor(connection.RootCertificate, clusterName);
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
        services.AddFinviaPersistence(PersistenceProvider.PostgreSql, connection.ConnectionString);
        services.AddDbContext<FinviaDbContext>(options =>
            options.AddInterceptors(new M1ClusterConnectionGuard(clusterName, database, role, readOnly, port)));
        services.AddPlatformModule();
        services.AddSecurityModule();
        await using var provider = services.BuildServiceProvider();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));

        if (args[1] is "migrate" or "migrate-reference")
        {
            await provider.MigrateAsync(deadline.Token).ConfigureAwait(false);
            return 0;
        }

        if (readOnly)
        {
            return await AuditVerificationCommand.RunAsync(provider, ["--company", args[2]], deadline.Token).ConfigureAwait(false);
        }

        var first = await SeedCompanyAsync(provider, "NFR-DAT-05-A", deadline.Token).ConfigureAwait(false);
        var second = await SeedCompanyAsync(provider, "NFR-DAT-05-B", deadline.Token).ConfigureAwait(false);
        Console.WriteLine($"M1_RECOVERY_COMPANY {first.Value}");
        Console.WriteLine($"M1_RECOVERY_COMPANY {second.Value}");
        return 0;
    }

    private static async Task<Ulid> SeedCompanyAsync(IServiceProvider services, string code, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var db = provider.GetRequiredService<FinviaDbContext>();
        var companies = provider.GetRequiredService<CompanyScope>();
        var companyId = Ulid.New();
        var userId = Ulid.New();
        var firstDate = new DateOnly(2026, 4, 1);
        var context = new CommandContext(companyId, userId, Permissions.All.ToHashSet(StringComparer.Ordinal));
        var audit = provider.GetRequiredService<AuditTrail>();

        await using (var transaction = await companies.EnterTransactionAsync(db, companyId, cancellationToken).ConfigureAwait(false))
        {
            await provider.GetRequiredService<CompanyService>()
                .CreateAsync(companyId, code, $"Synthetic recovery company {code}", firstDate, userId, cancellationToken)
                .ConfigureAwait(false);
            await provider.GetRequiredService<UserAccountService>()
                .CreateAsync(userId, code, $"M1!{Guid.NewGuid():N}", userId, cancellationToken)
                .ConfigureAwait(false);
            var roles = provider.GetRequiredService<RoleService>();
            var role = await roles.CreateAsync("owner", Permissions.All, cancellationToken).ConfigureAwait(false);
            await roles.AssignAsync(userId, role.RoleId, cancellationToken).ConfigureAwait(false);
            await provider.GetRequiredService<PeriodService>()
                .CreateAsync("2026-27", firstDate, firstDate.AddYears(1).AddDays(-1), cancellationToken)
                .ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        using (companies.Enter(companyId))
        {
            var bus = provider.GetRequiredService<ICommandBus>();
            await bus.SendAsync(new PingCommand(Ulid.New(), "First recovery entry", firstDate), context, cancellationToken)
                .ConfigureAwait(false);
            await bus.SendAsync(new PingCommand(Ulid.New(), "Second recovery entry", firstDate), context, cancellationToken)
                .ConfigureAwait(false);
        }

        await using (var transaction = await companies.EnterTransactionAsync(db, companyId, cancellationToken).ConfigureAwait(false))
        {
            var checkpoint = await audit.CreateCheckpointAsync(context, cancellationToken).ConfigureAwait(false);
            var chain = await audit.VerifyAsync(cancellationToken).ConfigureAwait(false);
            if (checkpoint.CheckpointSeq != 2 || checkpoint.EntryCount != 2
                || !chain.IsValid || chain.Entries != 2 || chain.FirstBrokenSeq is not null)
            {
                throw new InvalidOperationException($"Synthetic company {companyId.Value} did not produce the expected audit evidence.");
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return companyId;
    }
}
