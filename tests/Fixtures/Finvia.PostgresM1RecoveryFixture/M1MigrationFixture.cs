using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Finvia.Api.Startup;
using Finvia.Kernel.Commands;
using Finvia.Kernel.Errors;
using Finvia.Kernel.Integrity;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Security;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Modules.Security.Identity;
using Finvia.Persistence;
using Finvia.Persistence.Model;
using Finvia.Persistence.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Finvia.PostgresM1RecoveryFixture;

internal static class M1MigrationFixture
{
    internal const int PreSessionFamily = 3;
    internal const int CurrentPostgresVersion = 6;
    private const string FamilyIndex = "IX_sec_session_company_id_refresh_token_hash";
    private static readonly DateOnly PeriodStart = new(2026, 4, 1);
    private static readonly DateTimeOffset Created = new(2026, 4, 2, 1, 2, 3, TimeSpan.Zero);
    private static readonly string[] SqliteMigrations =
    [
        "20261130122051_InitialCreate",
        "20261130130338_AddAuditCheckpoint",
        "20261130134044_AddStatutoryParameterRangeChecks",
        "20261201131445_AddSessionFamilyId",
        "20261201133000_AddStatutoryParameterAmountRangeCheck",
        "20261201134435_AddCommandIdempotencyRequestHash",
    ];
    private static readonly string[] PostgresMigrations =
    [
        "20261130122056_InitialCreate",
        "20261130130343_AddAuditCheckpoint",
        "20261130134050_AddStatutoryParameterRangeChecks",
        "20261201131502_AddSessionFamilyId",
        "20261201134444_AddCommandIdempotencyRequestHash",
        "20261205100000_RepairLegacySessionFamilies",
    ];
    private static readonly string[] Tables =
    [
        "plt_company", "sec_user", "sec_role", "sec_role_permission", "sec_user_role", "sec_session",
        "plt_company_period", "plt_sequence", "plt_statutory_domain_record", "plt_statutory_parameter",
        "plt_command_idempotency", "plt_outbox", "plt_audit_event", "plt_audit_chain", "plt_audit_checkpoint",
    ];
    private static readonly FixtureCompany[] Companies = [new(100), new(200)];

    internal static IEnumerable<string> CompanyIds => Companies.Select(company => company.Id.Value);

    internal static void WritePhaseStarted(int profile, string scenario, string step)
    {
        Console.WriteLine($"M1_PHASE_STARTED: profile={profile} scenario={scenario} step={step}");
    }

    internal static void WritePhaseCompleted(int profile, string scenario, string step)
    {
        Console.WriteLine($"M1_PHASE_COMPLETED: profile={profile} scenario={scenario} step={step}");
    }

    internal static async Task ApplyCleanPostgresProfileAsync(IServiceProvider services, int version, CancellationToken token)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
        await AssertHistoryAsync(db, 0, token).ConfigureAwait(false);
        await db.GetService<IMigrator>().MigrateAsync(PostgresMigrations[version - 1], token).ConfigureAwait(false);
        await AssertHistoryAsync(db, version, token).ConfigureAwait(false);
    }

    internal static async Task PrepareAsync(
        IServiceProvider services, int version, CancellationToken token, bool duplicateRefreshDigest = false)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
        var ids = MigrationIds(db);
        Require(version > 0 && version < ids.Length, "Unknown prior-version fixture.");
        await AssertHistoryAsync(db, 0, token).ConfigureAwait(false);
        var seedVersion = db.Database.IsNpgsql() ? Math.Min(version, PreSessionFamily) : version;
        await db.GetService<IMigrator>().MigrateAsync(ids[seedVersion - 1], token).ConfigureAwait(false);
        await AssertHistoryAsync(db, seedVersion, token).ConfigureAwait(false);
        var companyScope = scope.ServiceProvider.GetRequiredService<CompanyScope>();

        foreach (var company in Companies)
        {
            await using var transaction = await companyScope.EnterTransactionAsync(db, company.Id, token).ConfigureAwait(false);
            await InsertAsync(db, company, seedVersion, duplicateRefreshDigest, token).ConfigureAwait(false);
            await transaction.CommitAsync(token).ConfigureAwait(false);
        }

        if (seedVersion != version)
        {
            await db.GetService<IMigrator>().MigrateAsync(ids[version - 1], token).ConfigureAwait(false);
            await AssertOriginalDefectAsync(db, companyScope, token).ConfigureAwait(false);
            await AddKnownFamiliesAsync(db, companyScope, token).ConfigureAwait(false);
        }

        await AssertHistoryAsync(db, version, token).ConfigureAwait(false);
    }

    internal static async Task UpgradeAsync(IServiceProvider services, int version, CancellationToken token)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
        var postgres = db.Database.IsNpgsql();
        var before = await CaptureAsync(services, version, exact: true, token, compareRepair: postgres).ConfigureAwait(false);
        if (postgres && version <= PreSessionFamily)
        {
            await db.GetService<IMigrator>().MigrateAsync(PostgresMigrations[3], token).ConfigureAwait(false);
            await AssertOriginalDefectAsync(db, scope.ServiceProvider.GetRequiredService<CompanyScope>(), token).ConfigureAwait(false);
        }

        await services.MigrateAsync(token).ConfigureAwait(false);
        var after = await CaptureAsync(services, version, exact: false, token, compareRepair: postgres).ConfigureAwait(false);
        AssertPreserved(before, after);
        await VerifyCurrentAsync(services, version, token).ConfigureAwait(false);
    }

    internal static async Task TestFailedUpgradeAsync(
        IServiceProvider services, bool interrupted, CancellationToken token)
    {
        var scenario = interrupted ? "failed-upgrade-interrupted" : "failed-upgrade-conflict";
        WritePhaseStarted(5, scenario, "prepare");
        await PrepareAsync(services, PreSessionFamily, token, duplicateRefreshDigest: !interrupted).ConfigureAwait(false);
        WritePhaseCompleted(5, scenario, "prepare");

        var before = await CaptureAsync(services, PreSessionFamily, exact: true, token).ConfigureAwait(false);
        WritePhaseStarted(5, scenario, "rejection");
        try
        {
            await services.MigrateAsync(token).ConfigureAwait(false);
            throw new InvalidOperationException("The interrupted or conflicting migration unexpectedly completed.");
        }
        catch (OperationCanceledException exception) when (interrupted && exception.Message == InterruptFamilyMigration.Message)
        {
        }
        catch (SqliteException exception) when (!interrupted && exception.SqliteExtendedErrorCode == 2067)
        {
        }
        catch (PostgresException exception) when (!interrupted && exception.SqlState == PostgresErrorCodes.UniqueViolation
            && exception.ConstraintName == FamilyIndex)
        {
        }
        WritePhaseCompleted(5, scenario, "rejection");

        // A new scope checks rolled-back DDL, history, and data after the failed connection closes.
        WritePhaseStarted(5, scenario, "rollback-verification");
        var after = await CaptureAsync(services, PreSessionFamily, exact: true, token).ConfigureAwait(false);
        AssertPreserved(before, after);
        WritePhaseCompleted(5, scenario, "rollback-verification");

        WritePhaseStarted(5, scenario, "retry");
        await using var scope = services.CreateAsyncScope();
        if (!interrupted)
        {
            var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
            var companies = scope.ServiceProvider.GetRequiredService<CompanyScope>();
            foreach (var company in Companies)
            {
                await using var transaction = await companies.EnterTransactionAsync(db, company.Id, token).ConfigureAwait(false);
                await db.Database.ExecuteSqlAsync(
                    $"UPDATE sec_session SET refresh_token_hash = {company.Digest(2)} WHERE session_id = {company.Key(5)}", token)
                    .ConfigureAwait(false);
                await transaction.CommitAsync(token).ConfigureAwait(false);
            }
        }

        await UpgradeAsync(services, PreSessionFamily, token).ConfigureAwait(false);
        WritePhaseCompleted(5, scenario, "retry");
    }

    internal static async Task TestRepairRollbackAsync(
        IServiceProvider services, InterruptFamilyMigration interruption, bool collision, CancellationToken token)
    {
        var scenario = collision ? "repair-rollback-collision" : "repair-rollback-interrupted";
        WritePhaseStarted(5, scenario, "prepare");
        await PrepareAsync(services, 5, token).ConfigureAwait(false);
        var affected = Companies[0];
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
        var companyScope = scope.ServiceProvider.GetRequiredService<CompanyScope>();
        if (collision)
        {
            await SetKnownFamilyAsync(affected.Key(4)).ConfigureAwait(false);
        }
        else
        {
            interruption.ArmRepair();
        }
        WritePhaseCompleted(5, scenario, "prepare");

        var before = await CaptureAsync(services, 5, exact: true, token).ConfigureAwait(false);
        WritePhaseStarted(5, scenario, "rejection");
        try
        {
            await services.MigrateAsync(token).ConfigureAwait(false);
            throw new InvalidOperationException("The failed forward repair unexpectedly completed.");
        }
        catch (PostgresException exception) when (collision
            && exception.MessageText == "Session repair cannot assign an unambiguous retired family ID")
        {
        }
        catch (OperationCanceledException exception) when (!collision && exception.Message == InterruptFamilyMigration.Message)
        {
        }
        WritePhaseCompleted(5, scenario, "rejection");

        WritePhaseStarted(5, scenario, "rollback-verification");
        AssertPreserved(before, await CaptureAsync(services, 5, exact: true, token).ConfigureAwait(false));
        var forced = await db.Database.SqlQueryRaw<bool>(
            """SELECT (relrowsecurity AND relforcerowsecurity) AS "Value" FROM pg_catalog.pg_class WHERE oid = 'public.sec_session'::regclass""")
            .SingleAsync(token).ConfigureAwait(false);
        Require(forced, "Failed forward repair did not retain forced RLS.");
        WritePhaseCompleted(5, scenario, "rollback-verification");

        WritePhaseStarted(5, scenario, "retry");
        if (collision)
        {
            await SetKnownFamilyAsync(affected.Key(13)).ConfigureAwait(false);
        }

        await UpgradeAsync(services, 5, token).ConfigureAwait(false);
        WritePhaseCompleted(5, scenario, "retry");

        async Task SetKnownFamilyAsync(string family)
        {
            await using var transaction = await companyScope.EnterTransactionAsync(db, affected.Id, token).ConfigureAwait(false);
            await db.Database.ExecuteSqlAsync(
                $"UPDATE sec_session SET family_id = {family} WHERE session_id = {affected.Key(14)}", token).ConfigureAwait(false);
            await transaction.CommitAsync(token).ConfigureAwait(false);
        }
    }

    internal static async Task TestMalformedFamilyRejectionAsync(IServiceProvider services, CancellationToken token)
    {
        const string scenario = "malformed-family-rejection";
        WritePhaseStarted(5, scenario, "prepare");
        await PrepareAsync(services, 5, token).ConfigureAwait(false);
        var affected = Companies[0];
        var unaffected = Companies[1];
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
        var companyScope = scope.ServiceProvider.GetRequiredService<CompanyScope>();
        var originalFamilyId = string.Empty;

        // Insert a malformed family ID for the affected company
        await using (var transaction = await companyScope.EnterTransactionAsync(db, affected.Id, token).ConfigureAwait(false))
        {
            originalFamilyId = await db.Database.SqlQueryRaw<string>(
                """SELECT family_id AS "Value" FROM sec_session WHERE company_id = {0} AND session_id = {1}""",
                affected.Id.Value, affected.Key(4)).SingleAsync(token).ConfigureAwait(false);
            Require(originalFamilyId == string.Empty,
                "The malformed-family retry must restore the original blank family.");
            await db.Database.ExecuteSqlAsync(
                $"UPDATE sec_session SET family_id = {"not-a-valid-ulid"} WHERE session_id = {affected.Key(4)}", token).ConfigureAwait(false);
            await transaction.CommitAsync(token).ConfigureAwait(false);
        }
        WritePhaseCompleted(5, scenario, "prepare");

        var before = await CaptureAsync(services, 5, exact: true, token).ConfigureAwait(false);
        WritePhaseStarted(5, scenario, "rejection");
        try
        {
            await services.MigrateAsync(token).ConfigureAwait(false);
            throw new InvalidOperationException("Migration with malformed family ID unexpectedly completed.");
        }
        catch (PostgresException exception) when (exception.MessageText == "Session repair found malformed existing family IDs")
        {
        }
        WritePhaseCompleted(5, scenario, "rejection");

        WritePhaseStarted(5, scenario, "rollback-verification");
        AssertPreserved(before, await CaptureAsync(services, 5, exact: true, token).ConfigureAwait(false));
        var forced = await db.Database.SqlQueryRaw<bool>(
            """SELECT (relrowsecurity AND relforcerowsecurity) AS "Value" FROM pg_catalog.pg_class WHERE oid = 'public.sec_session'::regclass""")
            .SingleAsync(token).ConfigureAwait(false);
        Require(forced, "Failed malformed-family rejection did not retain forced RLS.");
        WritePhaseCompleted(5, scenario, "rollback-verification");

        WritePhaseStarted(5, scenario, "retry");
        // Fix the malformed family ID in affected company
        await using (var transaction = await companyScope.EnterTransactionAsync(db, affected.Id, token).ConfigureAwait(false))
        {
            await db.Database.ExecuteSqlAsync(
                $"UPDATE sec_session SET family_id = {originalFamilyId} WHERE session_id = {affected.Key(4)}", token).ConfigureAwait(false);
            await transaction.CommitAsync(token).ConfigureAwait(false);
        }

        // Verify unaffected company can still upgrade successfully
        await UpgradeAsync(services, 5, token).ConfigureAwait(false);
        WritePhaseCompleted(5, scenario, "retry");
    }

    internal static async Task TestMalformedSessionIdRejectionAsync(IServiceProvider services, CancellationToken token)
    {
        const string scenario = "malformed-session-id-rejection";
        WritePhaseStarted(5, scenario, "prepare");
        await PrepareAsync(services, 5, token).ConfigureAwait(false);
        var affected = Companies[0];
        var unaffected = Companies[1];
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
        var companyScope = scope.ServiceProvider.GetRequiredService<CompanyScope>();

        // Insert a malformed session_id with a valid nonblank family_id for the affected company
        var validFamily = affected.Key(13);
        await using (var transaction = await companyScope.EnterTransactionAsync(db, affected.Id, token).ConfigureAwait(false))
        {
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO sec_session (company_id, session_id, family_id, user_id, refresh_token_hash, issued_at, expires_at)
                VALUES ({affected.Id.Value}, {"malformed-session-id"}, {validFamily}, {affected.Actor.Value},
                    {affected.Digest(4)}, {Created}, {Created.AddYears(70)});
                """, token).ConfigureAwait(false);
            await transaction.CommitAsync(token).ConfigureAwait(false);
        }
        WritePhaseCompleted(5, scenario, "prepare");

        var before = await CaptureAsync(services, 5, exact: true, token, additionalAffectedSessionRows: 1).ConfigureAwait(false);
        WritePhaseStarted(5, scenario, "rejection");
        try
        {
            await services.MigrateAsync(token).ConfigureAwait(false);
            throw new InvalidOperationException("Migration with malformed session ID unexpectedly completed.");
        }
        catch (PostgresException exception) when (exception.MessageText == "Session repair found malformed existing session IDs")
        {
        }
        WritePhaseCompleted(5, scenario, "rejection");

        WritePhaseStarted(5, scenario, "rollback-verification");
        AssertPreserved(before, await CaptureAsync(services, 5, exact: true, token, additionalAffectedSessionRows: 1)
            .ConfigureAwait(false));
        var forced = await db.Database.SqlQueryRaw<bool>(
            """SELECT (relrowsecurity AND relforcerowsecurity) AS "Value" FROM pg_catalog.pg_class WHERE oid = 'public.sec_session'::regclass""")
            .SingleAsync(token).ConfigureAwait(false);
        Require(forced, "Failed malformed-session-id rejection did not retain forced RLS.");
        WritePhaseCompleted(5, scenario, "rollback-verification");

        WritePhaseStarted(5, scenario, "retry");
        // Remove the malformed session_id from affected company
        await using (var transaction = await companyScope.EnterTransactionAsync(db, affected.Id, token).ConfigureAwait(false))
        {
            await db.Database.ExecuteSqlAsync(
                $"DELETE FROM sec_session WHERE session_id = {"malformed-session-id"}", token).ConfigureAwait(false);
            await transaction.CommitAsync(token).ConfigureAwait(false);
        }

        // Verify unaffected company can still upgrade successfully
        await UpgradeAsync(services, 5, token).ConfigureAwait(false);
        WritePhaseCompleted(5, scenario, "retry");
    }

    private static async Task AssertOriginalDefectAsync(FinviaDbContext db, CompanyScope companyScope, CancellationToken token)
    {
        foreach (var company in Companies)
        {
            await using var transaction = await companyScope.EnterTransactionAsync(db, company.Id, token).ConfigureAwait(false);
            var blank = await db.Database.SqlQueryRaw<long>("""SELECT count(*) AS "Value" FROM public.sec_session WHERE family_id = ''""")
                .SingleAsync(token).ConfigureAwait(false);
            Require(blank == 2, "The actual historical migration did not reproduce the two blank families.");
        }
    }

    private static async Task AddKnownFamiliesAsync(FinviaDbContext db, CompanyScope companyScope, CancellationToken token)
    {
        var affected = Companies[0];
        var unaffected = Companies[1];
        await using (var transaction = await companyScope.EnterTransactionAsync(db, affected.Id, token).ConfigureAwait(false))
        {
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO sec_session (company_id, session_id, family_id, user_id, refresh_token_hash, issued_at, expires_at)
                VALUES ({affected.Id.Value}, {affected.Key(14)}, {affected.Key(13)}, {affected.Actor.Value},
                    {affected.Digest(3)}, {Created}, {Created.AddYears(70)});
                """, token).ConfigureAwait(false);
            await transaction.CommitAsync(token).ConfigureAwait(false);
        }

        // The same user has a valid family in a different company. That family must remain usable.
        await using (var transaction = await companyScope.EnterTransactionAsync(db, unaffected.Id, token).ConfigureAwait(false))
        {
            await db.Database.ExecuteSqlAsync(
                $"UPDATE sec_session SET family_id = {unaffected.Key(12)}, user_id = {affected.Actor.Value} WHERE company_id = {unaffected.Id.Value}",
                token).ConfigureAwait(false);
            await transaction.CommitAsync(token).ConfigureAwait(false);
        }
    }

    private static async Task InsertAsync(
        FinviaDbContext db, FixtureCompany company, int version, bool duplicateRefreshDigest, CancellationToken token)
    {
        var id = company.Id.Value;
        var actor = company.Actor.Value;
        var role = company.Key(2);
        var date = PeriodStart;
        var end = date.AddYears(1).AddDays(-1);
        const string emptyJson = "{}";
        object rate = db.Database.IsNpgsql() ? 999.999999m : (object)999999999L;
        object amount = db.Database.IsNpgsql() ? 922337203685477.5807m : (object)long.MaxValue;
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO plt_company (company_id, company_code, company_name, financial_year_start, base_currency, is_active, created_at, created_by)
                VALUES ({id}, {company.Code}, 'Synthetic prior-version company', {date}, 'INR', TRUE, {Created}, {actor});
            INSERT INTO sec_user (user_id, username, is_active, failed_attempts, created_at, created_by)
                VALUES ({actor}, {company.Code}, TRUE, 2, {Created}, {actor});
            INSERT INTO sec_role (company_id, role_id, name, is_system, created_at)
                VALUES ({id}, {role}, 'Migrated operator', FALSE, {Created});
            INSERT INTO sec_role_permission (company_id, role_id, permission_code)
                VALUES ({id}, {role}, {Permissions.PlatformPing});
            INSERT INTO sec_user_role (company_id, user_id, role_id) VALUES ({id}, {actor}, {role});
            INSERT INTO plt_company_period (company_id, period_id, period_name, period_start, period_end, is_locked)
                VALUES ({id}, {company.Key(3)}, '2026-27', {date}, {end}, FALSE);
            INSERT INTO plt_sequence (company_id, name, next_value) VALUES ({id}, 'voucher', 9007199254740993);
            INSERT INTO plt_statutory_domain_record (company_id, domain, closed_l_items) VALUES ({id}, 'GST', '[]');
            INSERT INTO plt_statutory_parameter (company_id, parameter_id, domain, code, section_ref, jurisdiction,
                effective_from, effective_to, value_rate, value_amount, status, fixture_promoted, created_at, created_by)
                VALUES ({id}, {company.Key(8)}, 'GST', 'migration_rate', 'synthetic', 'IN', {date}, {end},
                    {rate}, NULL, 'active', FALSE, {Created}, {actor}),
                    ({id}, {company.Key(11)}, 'GST', 'migration_amount', 'synthetic', 'IN', {date}, {end},
                    NULL, {amount}, 'active', FALSE, {Created}, {actor});
            INSERT INTO plt_command_idempotency (company_id, command_id, command_type, actor_user_id,
                status, result_json, created_at, completed_at, expires_at)
                VALUES ({id}, {company.Command.Value}, 'PingCommand', {actor}, 'completed', {emptyJson},
                    {Created}, {Created}, {Created.AddHours(72)});
            INSERT INTO plt_outbox (company_id, outbox_id, seq, command_id, event_type, payload_json, occurred_at, attempts)
                VALUES ({id}, {company.Key(9)}, 1, {company.Command.Value}, 'MigrationFixtureCreated', {emptyJson}, {Created}, 2);
            """, token).ConfigureAwait(false);

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO sec_session (company_id, session_id, user_id, device_id, refresh_token_hash, issued_at, expires_at, revoked_at)
                VALUES ({id}, {company.Key(4)}, {actor}, {company.Device.Value}, {company.Digest(1)}, {Created}, {Created.AddYears(70)}, NULL),
                    ({id}, {company.Key(5)}, {actor}, NULL, {company.Digest(duplicateRefreshDigest ? 1 : 2)}, {Created}, {Created.AddDays(1)}, {Created});
            """, token).ConfigureAwait(false);
        if (version > PreSessionFamily)
        {
            await db.Database.ExecuteSqlAsync($"UPDATE sec_session SET family_id = session_id WHERE company_id = {id}", token)
                .ConfigureAwait(false);
        }

        var head = Hashing.GenesisHash;
        for (var seq = 1; seq <= 2; seq++)
        {
            var entryId = company.Key(30 + seq);
            const string entity = "MigrationFixture";
            const string operation = "create";
            const string delta = "{}";
            var after = Hashing.Sha256Hex($"{entity}|{id}|{operation}|{delta}");
            var storedAt = Created.AddSeconds(seq);
            // Model the old PostgreSQL rounding mismatch directly in an actual prior schema.
            var hashedAt = !db.Database.IsNpgsql() && version == 1 && company == Companies[0] && seq == 1
                ? storedAt.AddTicks(7) : storedAt;
            var hash = Hashing.Sha256Hex(head, seq.ToString(CultureInfo.InvariantCulture), Hashing.Canonical(hashedAt),
                actor, company.Command.Value, entity, id, after);
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO plt_audit_event (company_id, event_id, seq, command_id, module, entity_type, entity_id, operation,
                    field_delta_json, after_hash, actor_user_id, occurred_at, prev_hash, entry_hash)
                    VALUES ({id}, {entryId}, {seq}, {company.Command.Value}, 'PLT', {entity}, {id}, {operation},
                        {delta}, {after}, {actor}, {storedAt}, {head}, {hash});
                """, token).ConfigureAwait(false);
            head = hash;
        }

        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO plt_audit_chain (company_id, head_seq, head_hash, updated_at) VALUES ({id}, 2, {head}, {Created.AddSeconds(2)})",
            token).ConfigureAwait(false);
        if (version >= 2)
        {
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO plt_audit_checkpoint (company_id, checkpoint_id, checkpoint_seq, chain_hash, entry_count, created_at, created_by)
                    VALUES ({id}, {company.Key(10)}, 2, {head}, 2, {Created.AddSeconds(3)}, {actor});
                """, token).ConfigureAwait(false);
        }
    }

    private static async Task<Dictionary<string, string[]>> CaptureAsync(
        IServiceProvider services, int version, bool exact, CancellationToken token, bool compareRepair = false,
        int additionalAffectedSessionRows = 0)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
        var postgres = db.Database.IsNpgsql();
        var priorRequestHash = postgres && version >= 5;
        await AssertHistoryAsync(db, exact ? version : MigrationIds(db).Length, token).ConfigureAwait(false);
        var snapshot = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var company in Companies)
        {
            await using var transaction = await scope.ServiceProvider.GetRequiredService<CompanyScope>()
                .EnterTransactionAsync(db, company.Id, token).ConfigureAwait(false);
            foreach (var table in Tables)
            {
                if (table == "plt_audit_checkpoint" && version == 1)
                {
                    continue;
                }

                await using var query = db.Database.GetDbConnection().CreateCommand();
                query.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
                var column = table == "sec_user" ? "user_id" : "company_id";
                query.CommandText = $"SELECT * FROM {table} WHERE {column} = @id";
                var id = query.CreateParameter();
                id.ParameterName = "@id";
                id.Value = table == "sec_user" ? company.Actor.Value : company.Id.Value;
                query.Parameters.Add(id);
                await using var reader = await query.ExecuteReaderAsync(token).ConfigureAwait(false);
                if (table is "sec_session" or "plt_command_idempotency")
                {
                    var family = table == "sec_session";
                    var added = family ? "family_id" : "request_hash";
                    var present = Enumerable.Range(0, reader.FieldCount).Any(i => reader.GetName(i) == added);
                    Require(present == (!exact || (family ? version > PreSessionFamily : priorRequestHash)),
                        $"Unexpected {table}.{added} shape.");
                }

                var rows = new List<string>();
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    var columns = new SortedDictionary<string, object?>(StringComparer.Ordinal);
                    for (var i = 0; i < reader.FieldCount; i++)
                    {
                        var name = reader.GetName(i);
                        if ((!exact && name == "request_hash" && !priorRequestHash)
                            || (!exact && name == "family_id" && version <= PreSessionFamily)
                            || (compareRepair && table == "sec_session" && name is "family_id" or "revoked_at"))
                        {
                            continue;
                        }

                        columns.Add(name, reader.IsDBNull(i) ? null : reader.GetValue(i));
                    }

                    rows.Add(JsonSerializer.Serialize(columns));
                }

                var expectedRows = table is "sec_session" or "plt_audit_event" or "plt_statutory_parameter" ? 2 : 1;
                if (table == "sec_session" && postgres && company == Companies[0])
                {
                    if (version > PreSessionFamily)
                    {
                        expectedRows++;
                    }
                    expectedRows += additionalAffectedSessionRows;
                }

                Require(rows.Count == expectedRows,
                    $"Unexpected {table} row count.");
                snapshot.Add($"{company.Id.Value}/{table}", rows.Order(StringComparer.Ordinal).ToArray());
            }
        }

        return snapshot;
    }

    private static void AssertPreserved(Dictionary<string, string[]> before, Dictionary<string, string[]> after)
    {
        Require(before.Count == after.Count, "Migration changed the populated table inventory.");
        foreach (var (table, rows) in before)
        {
            Require(after.TryGetValue(table, out var actual) && rows.SequenceEqual(actual), $"Changed prior-version data in {table}.");
        }
    }

    private static async Task VerifyCurrentAsync(IServiceProvider services, int version, CancellationToken token)
    {
        foreach (var company in Companies)
        {
            await using var scope = services.CreateAsyncScope();
            var provider = scope.ServiceProvider;
            var db = provider.GetRequiredService<FinviaDbContext>();
            var companyScope = provider.GetRequiredService<CompanyScope>();
            var context = new CommandContext(company.Id, company.Actor, new HashSet<string>(StringComparer.Ordinal) { Permissions.PlatformPing });
            using var tenant = companyScope.Enter(company.Id);
            await using (var transaction = await companyScope.EnterTransactionAsync(db, company.Id, token).ConfigureAwait(false))
            {
                var sessions = await db.Set<Finvia.Modules.Security.Infrastructure.Session>().AsNoTracking()
                    .ToListAsync(token).ConfigureAwait(false);
                var postgres = db.Database.IsNpgsql();
                var affected = postgres && (version <= PreSessionFamily || company == Companies[0]);
                var knownFamily = postgres && version > PreSessionFamily && company == Companies[1];
                var first = sessions.Single(session => session.SessionId.Value == company.Key(4));
                var old = sessions.Single(session => session.SessionId.Value == company.Key(5));
                var firstFamily = knownFamily ? company.Key(12) : company.Key(4);
                Require(first.FamilyId.Value == firstFamily
                    && old.FamilyId.Value == (knownFamily ? firstFamily : company.Key(5))
                    && old.RevokedAt == Created && (first.RevokedAt is not null) == affected,
                    "Session repair changed a known family or failed to retire an ambiguous token.");
                if (postgres && version > PreSessionFamily && affected)
                {
                    var continuation = sessions.Single(session => session.SessionId.Value == company.Key(14));
                    Require(continuation.FamilyId.Value == company.Key(13) && continuation.RevokedAt is not null,
                        "The affected user's existing family link must survive and its token must be retired.");
                }
                var command = await db.Set<CommandIdempotency>().AsNoTracking().SingleAsync(token).ConfigureAwait(false);
                Require(command.RequestHash == string.Empty, "An unverifiable legacy request hash must stay empty.");
                Require(await db.Set<Company>().CountAsync(token).ConfigureAwait(false) == 1,
                    "The migrated application query did not isolate the company.");

                var parameters = provider.GetRequiredService<StatutoryParameterStore>();
                var rate = await parameters.ResolveAsync("GST", "migration_rate", PeriodStart, token).ConfigureAwait(false);
                var amount = await parameters.ResolveAsync("GST", "migration_amount", PeriodStart, token).ConfigureAwait(false);
                Require(rate.ValueRate?.Value == Rate6.MaxValue && amount.ValueAmount?.Amount == Money4.MaxValue,
                    "A migrated parameter lost its exact numeric value.");

                var trail = provider.GetRequiredService<AuditTrail>();
                var strict = await trail.VerifyAsync(token).ConfigureAwait(false);
                if (!postgres && version == 1 && company == Companies[0])
                {
                    var historical = await trail.VerifyHistoricalCompatibilityAsync(token).ConfigureAwait(false);
                    Require(!strict.IsValid && strict.FirstBrokenSeq == 1
                        && historical.IsValid && historical.Entries == 2 && historical.LegacySubMicrosecondMatches == 1,
                        "Legacy timestamp verification changed.");
                }
                else
                {
                    Require(strict.IsValid && strict.Entries == 2 && strict.FirstBrokenSeq is null, "Migrated audit chain is invalid.");
                }

                var sessionService = provider.GetRequiredService<SessionService>();
                var presented = $"c.{company.Id.Value}.{company.Key(21)}";
                if (affected)
                {
                    await ExpectDomainErrorAsync(() => sessionService.RefreshAsync(presented, company.Device, cancellationToken: token),
                        FinviaErrorCodes.SessionInvalid).ConfigureAwait(false);
                    if (version > PreSessionFamily)
                    {
                        var continuation = $"c.{company.Id.Value}.{company.Key(23)}";
                        await ExpectDomainErrorAsync(() => sessionService.RefreshAsync(continuation, cancellationToken: token),
                            FinviaErrorCodes.SessionInvalid).ConfigureAwait(false);
                    }
                }
                else
                {
                    await ExpectDomainErrorAsync(() => sessionService.RefreshAsync(presented, cancellationToken: token),
                        FinviaErrorCodes.SessionDeviceMismatch).ConfigureAwait(false);
                    var renewed = await sessionService.RefreshAsync(presented, company.Device, cancellationToken: token).ConfigureAwait(false);
                    Require(renewed.UserId == (knownFamily ? Companies[0].Actor : company.Actor),
                        "Migrated session did not renew for its original user and device.");
                    await ExpectDomainErrorAsync(() => sessionService.RefreshAsync(presented, company.Device, cancellationToken: token),
                        FinviaErrorCodes.SessionInvalid).ConfigureAwait(false);
                    var renewedRow = await db.Set<Finvia.Modules.Security.Infrastructure.Session>().AsNoTracking()
                        .SingleAsync(session => session.SessionId == renewed.Ticket.SessionId, token).ConfigureAwait(false);
                    Require(renewedRow.FamilyId.Value == firstFamily && renewedRow.RevokedAt is not null,
                        "Renewal lost the original session family or replay stopped revoking it.");
                }
                // Leave the restored fixture exactly as it was before session verification.
                await transaction.RollbackAsync(token).ConfigureAwait(false);
            }

            await ExpectDomainErrorAsync(
                () => provider.GetRequiredService<ICommandBus>()
                    .SendAsync(new PingCommand(company.Command, "legacy", PeriodStart), context, token),
                FinviaErrorCodes.IdempotencyConflict).ConfigureAwait(false);
        }
    }

    private static async Task ExpectDomainErrorAsync(Func<Task> operation, string code)
    {
        try
        {
            await operation().ConfigureAwait(false);
        }
        catch (FinviaDomainException exception) when (exception.Code == code)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {code} from a migrated record.");
    }

    private static string[] MigrationIds(FinviaDbContext db) => db.Database.IsNpgsql() ? PostgresMigrations : SqliteMigrations;

    private static async Task AssertHistoryAsync(FinviaDbContext db, int count, CancellationToken token)
    {
        var ids = MigrationIds(db);
        Require(db.Database.GetMigrations().SequenceEqual(ids), "Update the M1 verification matrix for the changed migration inventory.");
        var applied = await db.Database.GetAppliedMigrationsAsync(token).ConfigureAwait(false);
        Require(applied.SequenceEqual(ids.Take(count)), $"Expected exactly the first {count} approved migrations.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed record FixtureCompany(int Base)
    {
        internal Ulid Id => Ulid.Parse(Key(0));
        internal Ulid Actor => Ulid.Parse(Key(1));
        internal Ulid Device => Ulid.Parse(Key(6));
        internal Ulid Command => Ulid.Parse(Key(7));
        internal string Code => $"M1-MIGRATION-{Base}";

        internal string Key(int offset) => (Base + offset).ToString("D26", CultureInfo.InvariantCulture);

        internal string Digest(int slot) => Hashing.Sha256Hex(Key(20 + slot));
    }

    internal sealed class InterruptFamilyMigration(bool armed = true) : DbCommandInterceptor
    {
        internal const string Message = "Synthetic interruption before the session-family migration commits.";
        private bool _pending = armed;
        private bool _repairPending;

        internal void Arm() => _pending = true;
        internal void ArmRepair() => _repairPending = true;

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (_repairPending && command.CommandText.Contains("INSERT INTO \"__EFMigrationsHistory\"", StringComparison.Ordinal)
                && command.CommandText.Contains("20261205100000_RepairLegacySessionFamilies", StringComparison.Ordinal))
            {
                _repairPending = false;
                throw new OperationCanceledException(Message);
            }

            if (_pending && command.CommandText.Contains("CREATE UNIQUE INDEX", StringComparison.Ordinal)
                && command.CommandText.Contains(FamilyIndex, StringComparison.Ordinal))
            {
                _pending = false;
                throw new OperationCanceledException(Message);
            }

            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
