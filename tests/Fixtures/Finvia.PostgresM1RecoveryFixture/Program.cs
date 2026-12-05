using System.Data.Common;
using System.Net;
using System.Text.RegularExpressions;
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
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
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
    private static readonly string[] AllowedOperations =
    [
        "create-tls", "migrate", "migrate-profile", "prepare-populated-migrations",
        "upgrade-restored-prior", "verify-restored-current", "seed", "audit",
        "migrate-reference",
    ];
    private static string[] _diagnosticSecrets = [];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            return await RunAsync(args).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            WriteSanitizedException(Console.Error, exception, args);
            return 1;
        }
    }

    private static async Task<int> RunAsync(string[] args)
    {
        if (args is ["--test-isolation"])
        {
            M1ClusterBinding.TestOffline();
            return 0;
        }

        if (args is ["--test-diagnostic-redaction"])
        {
            TestDiagnosticRedaction();
            return 0;
        }

        if (args is [Approval or KernelApproval, "create-tls", var identifier, var dataDirectory, var rootPath])
        {
            M1ClusterBinding.WriteCertificates(identifier, dataDirectory, rootPath);
            return 0;
        }

        var profile = args.Length == 3 && args[2].Length == 1 && args[2][0] is >= '1' and <= '6'
            ? args[2][0] - '0' : 0;
        var (database, role, readOnly, port) = args switch
        {
            [Approval, "migrate"] => (SourceDatabase, "finvia_owner", false, 55433),
            [Approval, "migrate-profile", _] when profile > 0 => (SourceDatabase, "finvia_owner", false, 55433),
            [Approval, "prepare-populated-migrations", _] when profile is >= 1 and <= 5 => (SourceDatabase, "finvia_owner", false, 55433),
            [Approval, "upgrade-restored-prior", _] when profile is >= 1 and <= 5 => (TargetDatabase, "finvia_owner", false, 55433),
            [Approval, "verify-restored-current"] => (TargetDatabase, "finvia_owner", false, 55433),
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
        _diagnosticSecrets = [connection.Password];

        M1ClusterBinding.RequireTrustAnchor(connection.RootCertificate, clusterName);
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
        services.AddFinviaPersistence(PersistenceProvider.PostgreSql, connection.ConnectionString);
        var interruption = new M1MigrationFixture.InterruptFamilyMigration(armed: false);
        services.AddDbContext<FinviaDbContext>(options =>
            options.AddInterceptors(new M1ClusterConnectionGuard(clusterName, database, role, readOnly, port), interruption));
        services.AddPlatformModule();
        services.AddSecurityModule();
        await using var provider = services.BuildServiceProvider();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));

        if (args[1] is "migrate" or "migrate-reference" or "verify-restored-current")
        {
            await provider.MigrateAsync(deadline.Token).ConfigureAwait(false);
            return 0;
        }

        if (readOnly)
        {
            return await AuditVerificationCommand.RunAsync(provider, ["--company", args[2]], deadline.Token).ConfigureAwait(false);
        }

        if (args[1] == "migrate-profile")
        {
            await ResetAsync(provider, deadline.Token).ConfigureAwait(false);
            await M1MigrationFixture.ApplyCleanPostgresProfileAsync(provider, profile, deadline.Token).ConfigureAwait(false);
            return 0;
        }

        if (args[1] == "prepare-populated-migrations")
        {
            await PreparePopulatedMigrationsAsync(provider, interruption, profile, deadline.Token).ConfigureAwait(false);
            return 0;
        }

        if (args[1] == "upgrade-restored-prior")
        {
            M1MigrationFixture.WritePhaseStarted(profile, "upgrade-restored-prior", "upgrade");
            await M1MigrationFixture.UpgradeAsync(provider, profile, deadline.Token).ConfigureAwait(false);
            M1MigrationFixture.WritePhaseCompleted(profile, "upgrade-restored-prior", "upgrade");
            Console.WriteLine($"M1_RESTORED_PRIOR_UPGRADE: from={profile} to={M1MigrationFixture.CurrentPostgresVersion} preserved=true");
            return 0;
        }

        var first = await SeedCompanyAsync(provider, "NFR-DAT-05-A", deadline.Token).ConfigureAwait(false);
        var second = await SeedCompanyAsync(provider, "NFR-DAT-05-B", deadline.Token).ConfigureAwait(false);
        Console.WriteLine($"M1_RECOVERY_COMPANY {first.Value}");
        Console.WriteLine($"M1_RECOVERY_COMPANY {second.Value}");
        return 0;
    }

    private static async Task PreparePopulatedMigrationsAsync(
        IServiceProvider services, M1MigrationFixture.InterruptFamilyMigration interruption, int version, CancellationToken token)
    {
        // The guarded launcher has just built the independent clean reference in
        // this fresh disposable database. Reset between synthetic fixture cases.
        M1MigrationFixture.WritePhaseStarted(version, "normal-upgrade", "reset-initial");
        await ResetAsync(services, token).ConfigureAwait(false);
        M1MigrationFixture.WritePhaseCompleted(version, "normal-upgrade", "reset-initial");

        M1MigrationFixture.WritePhaseStarted(version, "normal-upgrade", "prepare");
        await M1MigrationFixture.PrepareAsync(services, version, token).ConfigureAwait(false);
        M1MigrationFixture.WritePhaseCompleted(version, "normal-upgrade", "prepare");

        M1MigrationFixture.WritePhaseStarted(version, "normal-upgrade", "upgrade");
        await M1MigrationFixture.UpgradeAsync(services, version, token).ConfigureAwait(false);
        M1MigrationFixture.WritePhaseCompleted(version, "normal-upgrade", "upgrade");

        M1MigrationFixture.WritePhaseStarted(version, "normal-upgrade", "reset");
        await ResetAsync(services, token).ConfigureAwait(false);
        M1MigrationFixture.WritePhaseCompleted(version, "normal-upgrade", "reset");

        if (version == 5)
        {
            await M1MigrationFixture.TestFailedUpgradeAsync(services, interrupted: false, token).ConfigureAwait(false);
            M1MigrationFixture.WritePhaseStarted(version, "failed-upgrade-conflict", "reset");
            await ResetAsync(services, token).ConfigureAwait(false);
            M1MigrationFixture.WritePhaseCompleted(version, "failed-upgrade-conflict", "reset");

            interruption.Arm();
            await M1MigrationFixture.TestFailedUpgradeAsync(services, interrupted: true, token).ConfigureAwait(false);
            M1MigrationFixture.WritePhaseStarted(version, "failed-upgrade-interrupted", "reset");
            await ResetAsync(services, token).ConfigureAwait(false);
            M1MigrationFixture.WritePhaseCompleted(version, "failed-upgrade-interrupted", "reset");

            await M1MigrationFixture.TestRepairRollbackAsync(services, interruption, collision: true, token).ConfigureAwait(false);
            M1MigrationFixture.WritePhaseStarted(version, "repair-rollback-collision", "reset");
            await ResetAsync(services, token).ConfigureAwait(false);
            M1MigrationFixture.WritePhaseCompleted(version, "repair-rollback-collision", "reset");

            await M1MigrationFixture.TestRepairRollbackAsync(services, interruption, collision: false, token).ConfigureAwait(false);
            M1MigrationFixture.WritePhaseStarted(version, "repair-rollback-interrupted", "reset");
            await ResetAsync(services, token).ConfigureAwait(false);
            M1MigrationFixture.WritePhaseCompleted(version, "repair-rollback-interrupted", "reset");

            await M1MigrationFixture.TestMalformedFamilyRejectionAsync(services, token).ConfigureAwait(false);
            M1MigrationFixture.WritePhaseStarted(version, "malformed-family-rejection", "reset");
            await ResetAsync(services, token).ConfigureAwait(false);
            M1MigrationFixture.WritePhaseCompleted(version, "malformed-family-rejection", "reset");

            await M1MigrationFixture.TestMalformedSessionIdRejectionAsync(services, token).ConfigureAwait(false);
            M1MigrationFixture.WritePhaseStarted(version, "malformed-session-id-rejection", "reset");
            await ResetAsync(services, token).ConfigureAwait(false);
            M1MigrationFixture.WritePhaseCompleted(version, "malformed-session-id-rejection", "reset");

            Console.WriteLine("M1_MIGRATION_ROLLBACK_CASES: historical=2 repair=4");
        }

        M1MigrationFixture.WritePhaseStarted(version, "final-prepare", "prepare");
        await M1MigrationFixture.PrepareAsync(services, version, token).ConfigureAwait(false);
        M1MigrationFixture.WritePhaseCompleted(version, "final-prepare", "prepare");

        Console.WriteLine($"M1_POPULATED_PROFILE: DirectUpgrade={version}->{M1MigrationFixture.CurrentPostgresVersion}");
        foreach (var companyId in M1MigrationFixture.CompanyIds)
        {
            Console.WriteLine($"M1_RECOVERY_COMPANY {companyId}");
        }
    }

    internal static void WriteSanitizedException(TextWriter writer, Exception exception, string[] args)
    {
        try
        {
            var operation = args.Length >= 2 && AllowedOperations.Contains(args[1], StringComparer.Ordinal)
                ? args[1]
                : "unknown";
            var profile = args.Length >= 3 && args[2].Length == 1 && args[2][0] is >= '1' and <= '6'
                ? args[2]
                : "none";
            writer.WriteLine($"M1_FIXTURE_EXCEPTION: operation={operation} profile={profile}");

            var depth = 0;
            Exception? current = exception;
            while (current is not null && depth < 16)
            {
                var label = depth == 0 ? "Exception" : $"InnerException[{depth}]";
                writer.WriteLine($"{label}.Type: {current.GetType().FullName}");
                var sqlState = current switch
                {
                    PostgresException pg => pg.SqlState,
                    DbException db => db.SqlState,
                    _ => null,
                };
                if (!string.IsNullOrWhiteSpace(sqlState))
                {
                    writer.WriteLine($"{label}.SqlState: {sqlState}");
                }
                writer.WriteLine($"{label}.Message: {SanitizeDiagnosticText(current.Message)}");
                if (!string.IsNullOrWhiteSpace(current.StackTrace))
                {
                    writer.WriteLine($"{label}.StackTrace:");
                    writer.WriteLine(SanitizeDiagnosticText(current.StackTrace));
                }
                current = current.InnerException;
                depth++;
            }
        }
        catch
        {
            writer.WriteLine("M1_FIXTURE_EXCEPTION: failed to format exception details.");
        }
    }

    internal static string SanitizeDiagnosticText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sanitized = Regex.Replace(
            text,
            @"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----",
            "[REDACTED_PRIVATE_KEY]",
            RegexOptions.IgnoreCase);
        foreach (var secret in _diagnosticSecrets.Where(secret => !string.IsNullOrEmpty(secret)))
        {
            var variants = new HashSet<string>(StringComparer.Ordinal) { secret };
            if (secret.Length <= 256)
            {
                var json = System.Text.Json.JsonSerializer.Serialize(secret);
                variants.Add(json[1..^1]);
                var url = Uri.EscapeDataString(secret);
                variants.Add(url);
                variants.Add(Regex.Replace(url, "%[0-9A-F]{2}", match => match.Value.ToLowerInvariant()));
                variants.Add(url.Replace("%20", "+", StringComparison.Ordinal));
                var base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(secret));
                variants.Add(base64);
                variants.Add(base64.TrimEnd('=').Replace('+', '-').Replace('/', '_'));
                variants.Add(WebUtility.HtmlEncode(secret));
            }

            foreach (var variant in variants.OrderByDescending(value => value.Length))
            {
                sanitized = sanitized.Replace(variant, "[REDACTED_SECRET]", StringComparison.Ordinal);
                if (variant.Length <= 256)
                {
                    var whitespaceTolerant = string.Join(@"\s*", variant.Select(character => Regex.Escape(character.ToString())));
                    sanitized = Regex.Replace(sanitized, whitespaceTolerant, "[REDACTED_SECRET]");
                }
            }
        }
        sanitized = Regex.Replace(
            sanitized,
            @"postgres(?:ql)?://[^\s'""<>]+",
            "[REDACTED_CONNECTION_STRING]",
            RegexOptions.IgnoreCase);
        sanitized = Regex.Replace(
            sanitized,
            @"\b(?:Host|Server|Data Source)\s*=[^;\r\n]+(?:;[^;\r\n]*)+",
            match => Regex.IsMatch(match.Value, @"\b(?:Password|Pwd|Database|Username|User ID|Port)\s*=", RegexOptions.IgnoreCase)
                ? "[REDACTED_CONNECTION_STRING]"
                : match.Value,
            RegexOptions.IgnoreCase);
        sanitized = Regex.Replace(
            sanitized,
            @"\bBearer\s+[A-Za-z0-9._\-+/=]+",
            "Bearer [REDACTED_TOKEN]",
            RegexOptions.IgnoreCase);
        sanitized = Regex.Replace(
            sanitized,
            @"(?<prefix>""?(?:Password|Pwd|PGPASSWORD|Finvia__ConnectionString|FINVIA_M1_KERNEL_POSTGRES|ConnectionString|Connection_String|ConnectionStrings__[A-Za-z0-9_]+|ApiKey|Api_Key|Api-Key|AccessToken|Access_Token|RefreshToken|Refresh_Token|ClientSecret|Client_Secret|PrivateKey|Private_Key|Token|Secret|Credential|Authorization)""?\s*[:=]\s*)(?<value>""(?:\\[\s\S]|[^""\\])*""|'(?:\\[\s\S]|[^'\\])*'|[^\r\n,;]+(?:\r?\n[ \t]+[^\r\n,;]+)*)",
            match => match.Groups["prefix"].Value + "[REDACTED]",
            RegexOptions.IgnoreCase);
        return sanitized;
    }

    private static void TestDiagnosticRedaction()
    {
        const string encodedSecret = "synthetic/encoded credential-84"; // secret-scan:allow synthetic redaction test fixture
        _diagnosticSecrets = [encodedSecret];
        var encodedUrl = Uri.EscapeDataString(encodedSecret);
        var encodedBase64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(encodedSecret));
        var samples = new[]
        {
            """{"Password":"json-credential-81"}""",
            "Password=\"escaped\\\"credential-82\"",
            "Password=\"multi-line-credential-83\ncontinuation\"",
            $"opaque={encodedUrl}",
            $"opaque={encodedBase64}",
            "Password=synthetic/\n\tmultiline-credential-85",
        };
        foreach (var sample in samples)
        {
            var safe = SanitizeDiagnosticText(sample);
            if (safe.Contains("json-credential-81", StringComparison.Ordinal)
                || safe.Contains("credential-82", StringComparison.Ordinal)
                || safe.Contains("multi-line-credential-83", StringComparison.Ordinal)
                || safe.Contains(encodedSecret, StringComparison.Ordinal)
                || safe.Contains(encodedUrl, StringComparison.Ordinal)
                || safe.Contains(encodedBase64, StringComparison.Ordinal)
                || safe.Contains("multiline-credential-85", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("C# diagnostic redaction leaked a credential representation.");
            }
        }

        Exception inner;
        try
        {
            throw new SyntheticSqlException("Password=\"inner-credential-86\"");
        }
        catch (Exception exception)
        {
            inner = exception;
        }

        Exception outer;
        try
        {
            throw new InvalidOperationException("Password=\"outer-credential-87\"", inner);
        }
        catch (Exception exception)
        {
            outer = exception;
        }

        using var writer = new StringWriter();
        WriteSanitizedException(writer, outer, [Approval, "prepare-populated-migrations", "5"]);
        var output = writer.ToString();
        foreach (var required in new[]
        {
            "M1_FIXTURE_EXCEPTION: operation=prepare-populated-migrations profile=5",
            "Exception.Type: System.InvalidOperationException",
            "Exception.StackTrace:",
            "InnerException[1].Type: Finvia.PostgresM1RecoveryFixture.Program+SyntheticSqlException",
            "InnerException[1].SqlState: 23505",
            "InnerException[1].StackTrace:",
        })
        {
            if (!output.Contains(required, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"C# diagnostic formatter omitted required detail: {required}");
            }
        }
        foreach (var forbidden in new[] { "outer-credential-87", "inner-credential-86" })
        {
            if (output.Contains(forbidden, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("C# exception formatter leaked a credential.");
            }
        }
    }

    private sealed class SyntheticSqlException(string message) : DbException(message)
    {
        public override string? SqlState => "23505";
    }

    private static async Task ResetAsync(IServiceProvider services, CancellationToken token)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
        await db.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase, token).ConfigureAwait(false);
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
