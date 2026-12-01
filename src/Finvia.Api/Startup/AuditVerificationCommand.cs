using System.Globalization;
using Finvia.Kernel.Primitives;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Persistence;
using Finvia.Persistence.Model;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Api.Startup;

/// <summary>
/// Read-only CLI procedure for verifying a company's audit chain, including optional
/// pre-59baa5b PostgreSQL sub-microsecond timestamp compatibility reporting.
/// </summary>
public static class AuditVerificationCommand
{
    /// <summary>Executes read-only audit verification and returns a process exit code.</summary>
    /// <param name="services">The host's service provider.</param>
    /// <param name="args">Command-line arguments (<c>--company &lt;ULID&gt;</c>, optional <c>--historical</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>0</c> when valid; <c>1</c> when broken, missing, or invalid.</returns>
    public static async Task<int> RunAsync(
        IServiceProvider services,
        string[] args,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(args);

        var companyArg = ReadOption(args, "--company");
        if (!Ulid.TryParse(companyArg, out var companyId))
        {
            await Console.Error.WriteLineAsync("Usage: --verify-audit --company <COMPANY_ULID> [--historical]").ConfigureAwait(false);
            return 1;
        }

        var includeHistorical = args.Contains("--historical", StringComparer.OrdinalIgnoreCase);

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
        var companyScope = scope.ServiceProvider.GetRequiredService<CompanyScope>();
        var audit = scope.ServiceProvider.GetRequiredService<AuditTrail>();

        await using var tx = await companyScope.EnterTransactionAsync(db, companyId, cancellationToken).ConfigureAwait(false);

        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken).ConfigureAwait(false);

            var connection = db.Database.GetDbConnection();
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT current_database() || '|' || current_user || '|' || current_setting('transaction_read_only')";
            var identity = (await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))?.ToString() ?? string.Empty;
            var parts = identity.Split('|');
            if (parts.Length != 3 || !string.Equals(parts[2], "on", StringComparison.OrdinalIgnoreCase))
            {
                await Console.Error.WriteLineAsync($"READ_ONLY_ENFORCEMENT_FAILED: '{identity}'").ConfigureAwait(false);
                return 1;
            }

            Console.WriteLine($"CONNECTION: Database={parts[0]}, User={parts[1]}, ReadOnly={parts[2]}");
        }

        var companyExists = await db.Set<Company>()
            .AsNoTracking()
            .AnyAsync(company => company.CompanyId == companyId, cancellationToken)
            .ConfigureAwait(false);

        if (!companyExists)
        {
            await Console.Error.WriteLineAsync($"COMPANY_NOT_FOUND_OR_INVISIBLE: {companyId.Value}").ConfigureAwait(false);
            return 1;
        }

        var strict = await audit.VerifyAsync(cancellationToken).ConfigureAwait(false);
        Console.WriteLine(
            $"STRICT: IsValid={strict.IsValid}, Entries={strict.Entries}, FirstBrokenSeq={(strict.FirstBrokenSeq?.ToString(CultureInfo.InvariantCulture) ?? "none")}");

        if (!includeHistorical)
        {
            return strict.IsValid ? 0 : 1;
        }

        var historical = await audit.VerifyHistoricalCompatibilityAsync(cancellationToken).ConfigureAwait(false);
        Console.WriteLine(
            $"HISTORICAL_COMPAT: IsValid={historical.IsValid}, Entries={historical.Entries}, " +
            $"FirstBrokenSeq={(historical.FirstBrokenSeq?.ToString(CultureInfo.InvariantCulture) ?? "none")}, " +
            $"LegacySubMicrosecondMatches={historical.LegacySubMicrosecondMatches}");

        return historical.IsValid ? 0 : 1;
    }

    private static string? ReadOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
