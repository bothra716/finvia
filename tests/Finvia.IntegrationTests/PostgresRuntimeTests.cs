using System.Data;
using System.Data.Common;
using System.Globalization;
using Finvia.Kernel.Commands;
using Finvia.Kernel.Errors;
using Finvia.Kernel.Integrity;
using Finvia.Kernel.Primitives;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Modules.Security.Identity;
using Finvia.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Xunit.Abstractions;

namespace Finvia.IntegrationTests;

/// <summary>
/// PostgreSQL runtime verification: isolation, precision, transactions, audit and the platform kernel
/// on the second provider (<c>08</c> §2.4).
/// </summary>
/// <remarks>
/// Every test here is skipped, not passed, when <c>FINVIA_POSTGRES</c> is unset. The suite runs
/// against the dedicated <c>finvia_test</c> database as a non-superuser role that owns the schema, so
/// it exercises <c>FORCE ROW LEVEL SECURITY</c> rather than an owner exemption.
/// </remarks>
[CollectionDefinition("postgres-runtime", DisableParallelization = true)]
public sealed class PostgresRuntimeDefinition
{
}

/// <inheritdoc cref="PostgresRuntimeDefinition" />
[Collection("postgres-runtime")]
public sealed class PostgresRuntimeTests
{
    private static readonly string[] TenantTables =
    [
        "plt_audit_chain",
        "plt_audit_checkpoint",
        "plt_audit_event",
        "plt_command_idempotency",
        "plt_company",
        "plt_company_period",
        "plt_outbox",
        "plt_sequence",
        "plt_statutory_domain_record",
        "plt_statutory_parameter",
        "sec_role",
        "sec_role_permission",
        "sec_session",
        "sec_user_role",
    ];

    private readonly ITestOutputHelper _output;

    public PostgresRuntimeTests(ITestOutputHelper output) => _output = output;

    private static string ConnectionString => Environment.GetEnvironmentVariable("FINVIA_POSTGRES") ?? string.Empty;

    /// <summary>
    /// A company code that is unique for this run.
    /// </summary>
    /// <remarks>
    /// The dedicated test database keeps the previous run's synthetic companies, and company_code is
    /// unique across the installation, so a fixed code would collide on the second run. Codes are
    /// capped at the column's twenty characters.
    /// </remarks>
    private static string UniqueCode(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..(prefix.Length + 9)];

    [SkippableFact]
    public async Task Every_migration_is_applied_and_none_is_pending()
    {
        await using var harness = await CreateAsync();

        // Migration state is a migration-role concern. The runtime role holds no grant on
        // __EFMigrationsHistory — deliberately, so it cannot read or rewrite the applied set — and this
        // assertion therefore runs on the owner connection in both postures.
        await using var owner = harness.CreateMigrationOwnerSession();
        var db = owner.Db;

        var pending = await db.Database.GetPendingMigrationsAsync();
        var defined = db.Database.GetMigrations().ToList();
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();

        var expected = new[]
        {
            "20261130122056_InitialCreate",
            "20261130130343_AddAuditCheckpoint",
            "20261130134050_AddStatutoryParameterRangeChecks",
            "20261201131502_AddSessionFamilyId",
            "20261201134444_AddCommandIdempotencyRequestHash",
            "20261205100000_RepairLegacySessionFamilies",
        };

        Assert.Empty(pending);
        Assert.Equal(expected, defined);
        Assert.Equal(defined, applied);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [SkippableFact]
    public async Task Every_tenant_table_enables_and_forces_row_level_security()
    {
        await using var harness = await CreateAsync();
        var db = harness.Get<FinviaDbContext>();

        var protectedTables = await ReadAsync(
            db,
            "SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace " +
            "WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relrowsecurity AND c.relforcerowsecurity");

        Assert.Equal(
            TenantTables.OrderBy(name => name, StringComparer.Ordinal),
            protectedTables.OrderBy(name => name, StringComparer.Ordinal));

        var withoutPolicy = await ReadAsync(
            db,
            "SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace " +
            "WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relrowsecurity " +
            "AND NOT EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid = c.oid)");

        Assert.Empty(withoutPolicy);

        // A table carrying a company_id without a policy would be the one hole in the guard layer.
        var unscoped = await ReadAsync(
            db,
            "SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace " +
            "WHERE n.nspname = 'public' AND c.relkind = 'r' " +
            "AND EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid = c.oid AND a.attname = 'company_id' " +
            "AND a.attnum > 0 AND NOT a.attisdropped) " +
            "AND NOT EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid = c.oid)");

        Assert.Empty(unscoped);
    }

    [SkippableFact]
    public async Task The_connected_role_cannot_bypass_row_level_security()
    {
        await using var harness = await CreateAsync();
        var db = harness.Get<FinviaDbContext>();

        var rows = await ReadAsync(
            db,
            "SELECT current_user || '|' || rolsuper::text || '|' || rolbypassrls::text || '|' || " +
            "rolcreatedb::text || '|' || rolcreaterole::text FROM pg_roles WHERE rolname = current_user");

        var fields = Assert.Single(rows).Split('|');
        _output.WriteLine($"Connected as {fields[0]}.");

        Assert.Equal("false", fields[1]);
        Assert.Equal("false", fields[2]);
        Assert.Equal("false", fields[3]);
        Assert.Equal("false", fields[4]);
    }

    [SkippableFact]
    public async Task A_scoped_read_sees_only_its_own_company_and_an_unset_scope_sees_nothing()
    {
        await using var harness = await CreateAsync();

        var other = await harness.AddOtherCompanyAsync(UniqueCode("PGOTHER"));

        await harness.InCompanyAsync(other, () => harness.Get<PeriodService>().CreateAsync(
            "2027-28",
            new DateOnly(2027, 4, 1),
            new DateOnly(2028, 3, 31)));

        var db = harness.Get<FinviaDbContext>();

        Assert.Equal("1", Assert.Single(await ReadInScopeAsync(db, harness.CompanyId, "SELECT count(*)::text FROM plt_company_period")));
        Assert.Equal("1", Assert.Single(await ReadInScopeAsync(db, other, "SELECT count(*)::text FROM plt_company_period")));

        // No scope is set on the connection here: NULL is a denial, not a wildcard, for every tenant
        // table including the company table itself.
        Assert.Equal("0", Assert.Single(await ReadAsync(db, "SELECT count(*)::text FROM plt_company_period")));
        Assert.Equal("0", Assert.Single(await ReadAsync(db, "SELECT count(*)::text FROM plt_company")));
    }

    [SkippableFact]
    public async Task An_insert_outside_the_scope_is_refused_by_the_database()
    {
        await using var harness = await CreateAsync();

        var other = await harness.AddOtherCompanyAsync(UniqueCode("PGOTHER"));
        var db = harness.Get<FinviaDbContext>();

        // Scoped to this company, writing another company's row.
        var failure = await Assert.ThrowsAnyAsync<Exception>(() => ExecuteInScopeAsync(
            db,
            harness.CompanyId,
            $"INSERT INTO plt_company_period (company_id, period_id, period_name, period_start, period_end, is_locked) " +
            $"VALUES ('{other.Value}', '{Ulid.New().Value}', 'foreign', '2028-04-01', '2029-03-31', false)"));

        Assert.Contains("row-level security", failure.Message, StringComparison.OrdinalIgnoreCase);

        // The refused row left nothing behind, and the one seeded period is untouched.
        Assert.Equal("0", Assert.Single(await ReadInScopeAsync(db, other, "SELECT count(*)::text FROM plt_company_period")));
        Assert.Equal("1", Assert.Single(await ReadInScopeAsync(db, harness.CompanyId, "SELECT count(*)::text FROM plt_company_period")));
    }

    [SkippableFact]
    public async Task A_composite_company_scoped_foreign_key_refuses_another_companys_role()
    {
        await using var harness = await CreateAsync();

        var roleId = Ulid.New();
        await harness.InCompanyAsync(harness.CompanyId, async () =>
        {
            // No permissions on the role: the pair inserted below must be the only one, otherwise the
            // insert would collide with a grant the role already carries.
            var role = await harness.Get<RoleService>().CreateAsync("pg-role", Array.Empty<string>());
            roleId = role.RoleId;
        });

        var other = await harness.AddOtherCompanyAsync(UniqueCode("PGOTHER"));
        var db = harness.Get<FinviaDbContext>();

        // The role belongs to the first company, so a (company_id, role_id) pair for the second
        // company does not exist: the composite key, not application code, refuses it.
        var failure = await Assert.ThrowsAnyAsync<Exception>(() => ExecuteInScopeAsync(
            db,
            other,
            $"INSERT INTO sec_role_permission (company_id, role_id, permission_code) " +
            $"VALUES ('{other.Value}', '{roleId.Value}', 'platform.ping')"));

        Assert.Contains("foreign key", failure.Message, StringComparison.OrdinalIgnoreCase);

        // The same pair inside its own company is accepted.
        await ExecuteInScopeAsync(
            db,
            harness.CompanyId,
            $"INSERT INTO sec_role_permission (company_id, role_id, permission_code) " +
            $"VALUES ('{harness.CompanyId.Value}', '{roleId.Value}', 'platform.ping')");

        // Scoped to the role under test: the harness also seeds an owner role carrying every permission,
        // so a company-wide count would include that grant and prove nothing about this one.
        Assert.Equal(
            "1",
            Assert.Single(await ReadInScopeAsync(
                db,
                harness.CompanyId,
                $"SELECT count(*)::text FROM sec_role_permission WHERE permission_code = 'platform.ping' " +
                $"AND role_id = '{roleId.Value}'")));
    }

    [SkippableFact]
    public async Task Pooled_connections_do_not_leak_the_company_scope()
    {
        await using var harness = await CreateAsync();

        using (harness.EnterCompanyScope())
        {
            await harness.Get<ICommandBus>().SendAsync(
                new PingCommand(Ulid.New(), "postgres", new DateOnly(2026, 5, 1)),
                harness.OwnerContext);
        }

        var db = harness.Get<FinviaDbContext>();

        // The command set app.company_id inside its own transaction. A later statement on the same
        // pooled connection must not inherit it.
        Assert.Equal("0", Assert.Single(await ReadAsync(db, "SELECT count(*)::text FROM plt_audit_event")));
        Assert.Equal("0", Assert.Single(await ReadAsync(db, "SELECT count(*)::text FROM plt_company_period")));
    }

    [SkippableFact]
    public async Task Money_and_rate_round_trip_exactly_on_both_providers()
    {
        await using var postgres = await CreateAsync();
        await using var sqlite = await PlatformHarness.CreateAsync();

        var amount = Money4.FromDecimal(1_234_567.8901m);
        var rate = Rate6.FromDecimal(18.000001m);

        foreach (var harness in new[] { postgres, sqlite })
        {
            await harness.InCompanyAsync(harness.CompanyId, async () =>
            {
                var store = harness.Get<StatutoryParameterStore>();

                await store.AddDraftAsync(
                    harness.OwnerId,
                    "TDS",
                    "M1.PRECISION.MONEY",
                    "Section 194C Income-tax Act",
                    new DateOnly(2026, 4, 1),
                    amount: amount);

                await store.AddDraftAsync(
                    harness.OwnerId,
                    "GST",
                    "M1.PRECISION.RATE",
                    "Section 9(1) CGST Act",
                    new DateOnly(2026, 4, 1),
                    rate: rate);
            });
        }

        foreach (var harness in new[] { postgres, sqlite })
        {
            await harness.InCompanyAsync(harness.CompanyId, async () =>
            {
                var db = harness.Get<FinviaDbContext>();
                db.ChangeTracker.Clear();

                var storedAmount = await db.Set<StatutoryParameter>()
                    .SingleAsync(parameter => parameter.Code == "M1.PRECISION.MONEY");
                var storedRate = await db.Set<StatutoryParameter>()
                    .SingleAsync(parameter => parameter.Code == "M1.PRECISION.RATE");

                // Exact equality: the value types have no tolerance to apply, so neither has the test.
                Assert.Equal(amount, storedAmount.ValueAmount!.Value);
                Assert.Equal(12_345_678_901, storedAmount.ValueAmount!.Value.MinorUnits);

                Assert.Equal(rate, storedRate.ValueRate!.Value);
                Assert.Equal(18_000_001, storedRate.ValueRate!.Value.MicroUnits);
            });
        }

        var postgresStored = new List<string>();
        var sqliteStored = new List<string>();

        // Each row carries exactly one value kind, so the other column is NULL: COALESCE keeps the
        // concatenation meaningful instead of collapsing the whole row to NULL.
        await postgres.InCompanyAsync(postgres.CompanyId, async () => postgresStored = await ReadAsync(
            postgres.Get<FinviaDbContext>(),
            "SELECT COALESCE(value_amount::text, value_rate::text) FROM plt_statutory_parameter " +
            "WHERE code IN ('M1.PRECISION.MONEY', 'M1.PRECISION.RATE') ORDER BY code"));

        await sqlite.InCompanyAsync(sqlite.CompanyId, async () => sqliteStored = await ReadAsync(
            sqlite.Get<FinviaDbContext>(),
            "SELECT COALESCE(CAST(value_amount AS TEXT), CAST(value_rate AS TEXT)) FROM plt_statutory_parameter " +
            "WHERE code IN ('M1.PRECISION.MONEY', 'M1.PRECISION.RATE') ORDER BY code"));

        // The physical representations differ by design (08 §1.2): numeric(19,4) and numeric(9,6) on
        // PostgreSQL, scaled integers on SQLite. The value they carry is identical.
        Assert.Equal("1234567.8901", postgresStored[0]);
        Assert.Equal("18.000001", postgresStored[1]);
        Assert.Equal("12345678901", sqliteStored[0]);
        Assert.Equal("18000001", sqliteStored[1]);
    }

    [SkippableFact]
    public async Task The_range_checks_refuse_an_out_of_domain_value_on_postgresql()
    {
        await using var harness = await CreateAsync();

        await harness.InCompanyAsync(harness.CompanyId, async () =>
        {
            var boundary = await harness.Get<StatutoryParameterStore>().AddDraftAsync(
                harness.OwnerId,
                "GST",
                "M1.RANGE.BOUNDARY",
                "Section 9(1) CGST Act",
                new DateOnly(2026, 4, 1),
                rate: Rate6.FromDecimal(999.999999m));

            Assert.Equal(999_999_999, boundary.ValueRate!.Value.MicroUnits);
        });

        var db = harness.Get<FinviaDbContext>();
        var companyId = harness.CompanyId.Value;

        // Both portable range constraints must exist in the PostgreSQL catalog, not only in the SQLite
        // migration that was written first.
        // PostgreSQL folds an unquoted identifier to lower case, so the constraints added by the
        // migration are named ck_... in the catalog even though the source spells them CK_...
        var checks = await ReadAsync(
            db,
            "SELECT conname FROM pg_constraint WHERE lower(conname) IN " +
            "('ck_plt_statutory_parameter_rate_range', 'ck_plt_statutory_parameter_amount_range')");

        Assert.Equal(2, checks.Count);

        var rateFailure = await Assert.ThrowsAnyAsync<Exception>(() => ExecuteInScopeAsync(
            db,
            harness.CompanyId,
            $"INSERT INTO plt_statutory_parameter (company_id, parameter_id, domain, code, section_ref, " +
            $"jurisdiction, effective_from, value_rate, status, fixture_promoted, created_at, created_by) " +
            $"VALUES ('{companyId}', '{Ulid.New().Value}', 'GST', 'M1.RANGE.RATE', 'S9', 'IN', '2026-04-01', " +
            $"1000000000, 'draft', false, now(), '{harness.OwnerId.Value}')"));

        // PostgreSQL enforces the rate domain twice: the portable CHECK is present in the catalog, and
        // numeric(9,6) refuses an out-of-domain value before the CHECK can even fire (22003). Both are
        // schema-level refusals, so either message is a pass; the catalog assertion above proves the
        // portable constraint itself exists rather than trusting the error text.
        Assert.True(
            rateFailure.Message.Contains("ck_plt_statutory_parameter_rate_range", StringComparison.OrdinalIgnoreCase) ||
            rateFailure.Message.Contains("numeric field overflow", StringComparison.OrdinalIgnoreCase),
            rateFailure.Message);

        var amountFailure = await Assert.ThrowsAnyAsync<Exception>(() => ExecuteInScopeAsync(
            db,
            harness.CompanyId,
            $"INSERT INTO plt_statutory_parameter (company_id, parameter_id, domain, code, section_ref, " +
            $"jurisdiction, effective_from, value_amount, status, fixture_promoted, created_at, created_by) " +
            $"VALUES ('{companyId}', '{Ulid.New().Value}', 'TDS', 'M1.RANGE.AMOUNT', 'S194C', 'IN', '2026-04-01', " +
            $"100000000000000000, 'draft', false, now(), '{harness.OwnerId.Value}')"));

        Assert.True(
            amountFailure.Message.Contains("ck_plt_statutory_parameter_amount_range", StringComparison.OrdinalIgnoreCase) ||
            amountFailure.Message.Contains("numeric field overflow", StringComparison.OrdinalIgnoreCase),
            amountFailure.Message);
    }

    [SkippableFact]
    public async Task A_failed_command_leaves_no_partial_audit_outbox_or_idempotency_record()
    {
        await using var harness = await CreateAsync();

        using (harness.EnterCompanyScope())
        {
            var bus = harness.Get<ICommandBus>();

            var accepted = await bus.SendAsync(
                new PingCommand(Ulid.New(), "before", new DateOnly(2026, 5, 1)),
                harness.OwnerContext);
            Assert.False(accepted.Replayed);

            var refusal = await Assert.ThrowsAsync<FinviaDomainException>(() => bus.SendAsync(
                new PingCommand(Ulid.New(), "rollback", new DateOnly(2030, 1, 1)),
                harness.OwnerContext));

            Assert.Equal(FinviaErrorCodes.PeriodNotFound, refusal.Code);
        }

        var db = harness.Get<FinviaDbContext>();

        // Exactly the one committed command's rows survive: the failed command wrote an idempotency
        // row and then rolled it back together with its transaction.
        Assert.Equal(
            "1|1|1",
            Assert.Single(await ReadInScopeAsync(
                db,
                harness.CompanyId,
                "SELECT (SELECT count(*) FROM plt_audit_event) || '|' || (SELECT count(*) FROM plt_outbox) || '|' " +
                "|| (SELECT count(*) FROM plt_command_idempotency)")));

        AuditVerificationResult? verification = null;
        await harness.InCompanyAsync(harness.CompanyId, async () =>
            verification = await harness.Get<AuditTrail>().VerifyAsync());

        Assert.NotNull(verification);
        Assert.True(verification!.IsValid);
        Assert.Equal(1, verification.Entries);
    }

    [SkippableFact]
    public async Task A_replayed_command_returns_the_stored_result_and_writes_one_audit_entry()
    {
        await using var harness = await CreateAsync();

        using (harness.EnterCompanyScope())
        {
            var bus = harness.Get<ICommandBus>();
            var command = new PingCommand(Ulid.New(), "replay", new DateOnly(2026, 5, 1));

            var first = await bus.SendAsync(command, harness.OwnerContext);
            var replay = await bus.SendAsync(command, harness.OwnerContext);

            Assert.False(first.Replayed);
            Assert.True(replay.Replayed);
            Assert.Equal(first.Result.Message, replay.Result.Message);
            Assert.Equal(first.Result.AppliedAt, replay.Result.AppliedAt);
        }

        AuditVerificationResult? verification = null;
        await harness.InCompanyAsync(harness.CompanyId, async () =>
            verification = await harness.Get<AuditTrail>().VerifyAsync());

        Assert.NotNull(verification);
        Assert.True(verification!.IsValid);
        Assert.Equal(1, verification.Entries);
    }

    [SkippableFact]
    public async Task Two_concurrent_transactions_cannot_both_claim_one_command_id()
    {
        await using var harness = await CreateAsync();

        var commandId = Ulid.New();

        var attempts = await Task.WhenAll(
            TryClaimAsync(harness.CompanyId, commandId),
            TryClaimAsync(harness.CompanyId, commandId));

        // The primary key (company_id, command_id) is what makes a duplicate publication safe; the
        // loser cannot commit a second in-progress record for the same command.
        var claimed = attempts.Count(attempt => attempt.Claimed);
        Assert.True(
            claimed == 1,
            "Exactly one claim must win; outcomes were: " +
            string.Join(" | ", attempts.Select(attempt => attempt.Outcome)));

        Assert.Contains(attempts, attempt => !attempt.Claimed && attempt.Outcome.Contains("duplicate key", StringComparison.OrdinalIgnoreCase));
    }

    [SkippableFact]
    public async Task The_audit_table_refuses_update_and_delete_on_postgresql()
    {
        await using var harness = await CreateAsync();

        using (harness.EnterCompanyScope())
        {
            await harness.Get<ICommandBus>().SendAsync(
                new PingCommand(Ulid.New(), "audit me", new DateOnly(2026, 5, 1)),
                harness.OwnerContext);
        }

        // Repairing a trigger and the blocked writes both need table ownership, so this runs on the
        // migration-owner connection. The runtime role cannot even attempt the repair, which is asserted
        // separately in PostgresRoleSeparationTests.
        await using var owner = harness.CreateMigrationOwnerSession();
        var db = owner.Db;

        using var ownerScope = owner.EnterCompanyScope(harness.CompanyId);

        // The triggers are part of the migrated schema. The checkpoint tamper test drops one of them to
        // model a privileged attacker and restores it in finally, but a run interrupted between those two
        // points leaves the database without it, so repair the invariant before asserting on it. The
        // assertions below then prove the guard exists and actually refuses the write, rather than
        // assuming a clean starting state.
        await ExecuteInScopeAsync(
            db,
            harness.CompanyId,
            "CREATE OR REPLACE TRIGGER trg_plt_audit_event_no_update BEFORE UPDATE ON plt_audit_event " +
            "FOR EACH ROW EXECUTE FUNCTION plt_audit_event_append_only()");

        await ExecuteInScopeAsync(
            db,
            harness.CompanyId,
            "CREATE OR REPLACE TRIGGER trg_plt_audit_event_no_delete BEFORE DELETE ON plt_audit_event " +
            "FOR EACH ROW EXECUTE FUNCTION plt_audit_event_append_only()");

        // The append-only guarantee is a database property, so assert it is present before testing the
        // behaviour: a missing trigger must not be indistinguishable from a working one.
        var triggers = await ReadAsync(
            db,
            "SELECT tgname FROM pg_trigger WHERE tgname IN " +
            "('trg_plt_audit_event_no_update', 'trg_plt_audit_event_no_delete') ORDER BY tgname");

        Assert.Equal(2, triggers.Count);

        var update = await Assert.ThrowsAnyAsync<Exception>(() => ExecuteInScopeAsync(
            db,
            harness.CompanyId,
            "UPDATE plt_audit_event SET operation = 'ALTER'"));
        Assert.Contains("AUDIT_APPEND_ONLY", update.Message, StringComparison.Ordinal);

        var delete = await Assert.ThrowsAnyAsync<Exception>(() => ExecuteInScopeAsync(
            db,
            harness.CompanyId,
            "DELETE FROM plt_audit_event"));
        Assert.Contains("AUDIT_APPEND_ONLY", delete.Message, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task A_forged_audit_entry_breaks_the_chain_on_postgresql()
    {
        await using var harness = await CreateAsync();

        using (harness.EnterCompanyScope())
        {
            await harness.Get<ICommandBus>().SendAsync(
                new PingCommand(Ulid.New(), "first", new DateOnly(2026, 5, 1)),
                harness.OwnerContext);
        }

        AuditVerificationResult? intactBefore = null;
        await harness.InCompanyAsync(harness.CompanyId, async () =>
            intactBefore = await harness.Get<AuditTrail>().VerifyAsync());

        Assert.NotNull(intactBefore);
        Assert.True(intactBefore!.IsValid);
        Assert.Equal(1, intactBefore.Entries);

        AuditVerificationResult? verification = null;

        // Perform the forged-entry insertion and invalid-chain verification inside a rollback-only
        // transaction so finvia_test never retains a permanently broken audit chain.
        using (harness.EnterCompanyScope())
        {
            var db = harness.Get<FinviaDbContext>();
            await db.Database.OpenConnectionAsync();

            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync();
                await SetScopeAsync(db, harness.CompanyId);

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

                verification = await harness.Get<AuditTrail>().VerifyAsync();

                await transaction.RollbackAsync();
            }
            finally
            {
                harness.Get<FinviaDbContext>().ChangeTracker.Clear();
                await db.Database.CloseConnectionAsync();
            }
        }

        Assert.NotNull(verification);
        Assert.False(verification!.IsValid);
        Assert.Equal(99, verification.FirstBrokenSeq);

        AuditVerificationResult? intactAfter = null;
        await harness.InCompanyAsync(harness.CompanyId, async () =>
            intactAfter = await harness.Get<AuditTrail>().VerifyAsync());

        Assert.NotNull(intactAfter);
        Assert.True(intactAfter!.IsValid);
        Assert.Equal(1, intactAfter.Entries);
        Assert.Null(intactAfter.FirstBrokenSeq);
    }

    [SkippableFact]
    public async Task A_checkpoint_detects_truncation_of_the_chain_on_postgresql()
    {
        await using var harness = await CreateAsync();

        using (harness.EnterCompanyScope())
        {
            var bus = harness.Get<ICommandBus>();
            await bus.SendAsync(new PingCommand(Ulid.New(), "first", new DateOnly(2026, 5, 1)), harness.OwnerContext);
            await bus.SendAsync(new PingCommand(Ulid.New(), "second", new DateOnly(2026, 5, 1)), harness.OwnerContext);
        }

        AuditCheckpoint? checkpoint = null;
        await harness.InCompanyAsync(harness.CompanyId, async () =>
            checkpoint = await harness.Get<AuditTrail>().CreateCheckpointAsync(harness.OwnerContext));

        Assert.NotNull(checkpoint);
        Assert.Equal(2, checkpoint!.CheckpointSeq);

        AuditVerificationResult? intact = null;
        await harness.InCompanyAsync(harness.CompanyId, async () =>
            intact = await harness.Get<AuditTrail>().VerifyAsync());

        Assert.True(intact!.IsValid);

        // The tamper runs on the migration-owner connection, because that is the only role that could
        // attempt it: dropping a trigger requires table ownership, which the runtime role does not have.
        // Running it as the runtime role would prove nothing about the guard and everything about the
        // grant, and the grant is asserted separately in PostgresRoleSeparationTests.
        await using var owner = harness.CreateMigrationOwnerSession();

        // Audit protection must hold before the tamper, and still hold afterwards.
        await AssertAuditGuardsAsync(owner.Db);

        AuditVerificationResult? broken = null;

        // This models a privileged attacker, not the application. DDL is transactional in PostgreSQL, so
        // the whole tamper runs inside a transaction that is rolled back. The trigger is therefore never
        // actually removed: an assertion failure, a cancelled run, a process kill or a power loss cannot
        // leave the audit table unprotected, which a finally block alone could not guarantee.
        using (owner.EnterCompanyScope(harness.CompanyId))
        {
            var ownerDb = owner.Db;
            await ownerDb.Database.OpenConnectionAsync();

            try
            {
                await using var transaction = await ownerDb.Database.BeginTransactionAsync();
                await SetScopeAsync(ownerDb, harness.CompanyId);

                await ExecuteRawAsync(ownerDb, "DROP TRIGGER trg_plt_audit_event_no_delete ON plt_audit_event");
                await ExecuteRawAsync(ownerDb, "DELETE FROM plt_audit_event WHERE seq = 2");
                await ExecuteRawAsync(ownerDb, "UPDATE plt_audit_chain SET head_seq = 1");

                broken = await owner.Get<AuditTrail>().VerifyAsync();

                await transaction.RollbackAsync();
            }
            finally
            {
                await ownerDb.Database.CloseConnectionAsync();
            }
        }

        Assert.False(broken!.IsValid);
        Assert.Equal(checkpoint.CheckpointSeq, broken.FirstBrokenSeq);

        await AssertAuditGuardsAsync(owner.Db);
    }

    [SkippableFact]
    public async Task Sessions_rotate_and_revoke_on_postgresql()
    {
        await using var harness = await CreateAsync();

        await harness.InCompanyAsync(harness.CompanyId, async () =>
        {
            var sessions = harness.Get<SessionService>();

            var started = await sessions.StartAsync(harness.OwnerId);
            var (renewed, userId) = await sessions.RefreshAsync(started.RefreshToken);

            Assert.Equal(harness.OwnerId, userId);
            Assert.NotEqual(started.RefreshToken, renewed.RefreshToken);

            // Explicit revocation of a live rotated session succeeds once and refuses further refresh.
            Assert.True(await sessions.RevokeAsync(renewed.RefreshToken));
            Assert.False(await sessions.RevokeAsync(renewed.RefreshToken));

            var revoked = await Assert.ThrowsAsync<FinviaDomainException>(
                () => sessions.RefreshAsync(renewed.RefreshToken));
            Assert.Equal(FinviaErrorCodes.SessionInvalid, revoked.Code);

            // Replaying a rotated token revokes the entire token family (including its live descendant).
            var familyStart = await sessions.StartAsync(harness.OwnerId);
            var (familyRenewed, _) = await sessions.RefreshAsync(familyStart.RefreshToken);

            var replay = await Assert.ThrowsAsync<FinviaDomainException>(
                () => sessions.RefreshAsync(familyStart.RefreshToken));
            Assert.Equal(FinviaErrorCodes.SessionInvalid, replay.Code);

            Assert.False(await sessions.RevokeAsync(familyRenewed.RefreshToken));
            var familyRevoked = await Assert.ThrowsAsync<FinviaDomainException>(
                () => sessions.RefreshAsync(familyRenewed.RefreshToken));
            Assert.Equal(FinviaErrorCodes.SessionInvalid, familyRevoked.Code);
        });
    }

    [SkippableFact]
    public async Task A_session_is_bound_to_one_device_on_postgresql()
    {
        await using var harness = await CreateAsync();

        await harness.InCompanyAsync(harness.CompanyId, async () =>
        {
            var sessions = harness.Get<SessionService>();
            var device = Ulid.New();

            var started = await sessions.StartAsync(harness.OwnerId, device);

            var refusal = await Assert.ThrowsAsync<FinviaDomainException>(
                () => sessions.RefreshAsync(started.RefreshToken, Ulid.New()));
            Assert.Equal(FinviaErrorCodes.SessionDeviceMismatch, refusal.Code);

            var (renewed, _) = await sessions.RefreshAsync(started.RefreshToken, device);
            Assert.NotNull(renewed.RefreshToken);
        });
    }

    [SkippableFact]
    public async Task A_locked_fiscal_period_refuses_a_posting_on_postgresql()
    {
        await using var harness = await CreateAsync();

        using (harness.EnterCompanyScope())
        {
            await harness.Get<ICommandBus>().SendAsync(
                new PingCommand(Ulid.New(), "before lock", new DateOnly(2026, 5, 1)),
                harness.OwnerContext);
        }

        await harness.InCompanyAsync(harness.CompanyId, async () =>
        {
            var db = harness.Get<FinviaDbContext>();
            var period = await db.Set<CompanyPeriod>().SingleAsync();

            await harness.Get<PeriodService>().LockAsync(period.PeriodId, harness.OwnerId);
        });

        var refusal = await Assert.ThrowsAsync<FinviaDomainException>(() => harness.Get<ICommandBus>().SendAsync(
            new PingCommand(Ulid.New(), "locked", new DateOnly(2026, 6, 1)),
            harness.OwnerContext));

        Assert.Equal(FinviaErrorCodes.PeriodLocked, refusal.Code);

        // The lock refusal is not a mutation: the earlier command's single audit entry still stands.
        Assert.Equal(
            "1",
            Assert.Single(await ReadInScopeAsync(
                harness.Get<FinviaDbContext>(),
                harness.CompanyId,
                "SELECT count(*)::text FROM plt_audit_event")));
    }

    [SkippableFact]
    public async Task The_statutory_activation_gate_is_enforced_on_postgresql()
    {
        await using var harness = await CreateAsync();

        await harness.InCompanyAsync(harness.CompanyId, async () =>
        {
            var store = harness.Get<StatutoryParameterStore>();

            var parameter = await store.AddDraftAsync(
                harness.OwnerId,
                "GST",
                "M1.GATE.RATE",
                "Section 9(1) CGST Act",
                new DateOnly(2026, 4, 1),
                rate: Rate6.FromDecimal(18m),
                lItem: "L-03",
                fixtureId: "T-GST-001");

            var draft = await Assert.ThrowsAsync<FinviaDomainException>(
                () => store.ActivateAsync(parameter.ParameterId, harness.OwnerId));
            Assert.Equal(FinviaErrorCodes.StatutoryDomainNotVerified, draft.Code);

            await store.SignDomainAsync("GST", "IG-05/GST-2026-01", "L-01, L-02, L-03", harness.OwnerId);
            await store.CiteAsync(parameter.ParameterId, "Notification 01/2017-CT(R)", "18% on specified goods");
            await store.PromoteFixtureAsync(parameter.ParameterId);

            var active = await store.ActivateAsync(parameter.ParameterId, harness.OwnerId);

            Assert.Equal("active", active.Status);
            Assert.Equal(harness.OwnerId, active.ActivatedBy);
        });
    }

    private static async Task<PlatformHarness> CreateAsync()
    {
        Skip.If(
            string.IsNullOrWhiteSpace(ConnectionString),
            "FINVIA_POSTGRES is not set, so PostgreSQL runtime verification was NOT executed.");

        return await PlatformHarness.CreateAsync(PersistenceProvider.PostgreSql, ConnectionString);
    }

    private static async Task<(bool Claimed, string Outcome)> TryClaimAsync(Ulid companyId, Ulid commandId)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();

        await using var transaction = await connection.BeginTransactionAsync();

        await using (var scope = new NpgsqlCommand("SELECT set_config('app.company_id', @company, true)", connection, transaction))
        {
            scope.Parameters.AddWithValue("company", companyId.Value);
            await scope.ExecuteNonQueryAsync();
        }

        try
        {
            // created_at has no database default: the model supplies it, so a hand-written insert must
            // supply it too or the NOT NULL constraint refuses every claim.
            await using var insert = new NpgsqlCommand(
                "INSERT INTO plt_command_idempotency " +
                "(company_id, command_id, command_type, actor_user_id, status, created_at, expires_at) " +
                "VALUES (@company, @command, 'PingCommand', @actor, 'in_progress', now(), now() + interval '72 hours')",
                connection,
                transaction);

            insert.Parameters.AddWithValue("company", companyId.Value);
            insert.Parameters.AddWithValue("command", commandId.Value);
            insert.Parameters.AddWithValue("actor", companyId.Value);

            await insert.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
            return (true, "claimed");
        }
        catch (PostgresException refusal)
        {
            await transaction.RollbackAsync();
            return (false, $"{refusal.SqlState}: {refusal.MessageText}");
        }
    }

    private static async Task<List<string>> ReadAsync(FinviaDbContext db, string sql)
    {
        var connection = db.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;

        if (opened)
        {
            await connection.OpenAsync();
        }

        try
        {
            return await ReadCoreAsync(db, connection, sql);
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static async Task<List<string>> ReadCoreAsync(FinviaDbContext db, DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        if (db.Database.CurrentTransaction is { } transaction)
        {
            command.Transaction = transaction.GetDbTransaction();
        }

        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();

        while (await reader.ReadAsync())
        {
            rows.Add(reader.IsDBNull(0)
                ? string.Empty
                : Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture) ?? string.Empty);
        }

        return rows;
    }

    private static async Task<List<string>> ReadInScopeAsync(FinviaDbContext db, Ulid companyId, string sql)
    {
        await db.Database.OpenConnectionAsync();

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await SetScopeAsync(db, companyId);
            var rows = await ReadAsync(db, sql);
            await transaction.RollbackAsync();
            return rows;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task ExecuteInScopeAsync(FinviaDbContext db, Ulid companyId, string sql)
    {
        await db.Database.OpenConnectionAsync();

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await SetScopeAsync(db, companyId);

            var connection = db.Database.GetDbConnection();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Transaction = transaction.GetDbTransaction();
            await command.ExecuteNonQueryAsync();

            await transaction.CommitAsync();
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>Executes one statement on the context's current connection and transaction.</summary>
    /// <param name="db">The context.</param>
    /// <param name="sql">The statement.</param>
    /// <returns>The affected row count.</returns>
    private static async Task<int> ExecuteRawAsync(FinviaDbContext db, string sql)
    {
        var connection = db.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;

        if (opened)
        {
            await connection.OpenAsync();
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;

            if (db.Database.CurrentTransaction is { } transaction)
            {
                command.Transaction = transaction.GetDbTransaction();
            }

            return await command.ExecuteNonQueryAsync();
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync();
            }
        }
    }

    /// <summary>Asserts the append-only audit triggers exist on the audit tables.</summary>
    /// <param name="db">The context.</param>
    /// <returns>A task that completes when both triggers are present.</returns>
    private static async Task AssertAuditGuardsAsync(FinviaDbContext db)
    {
        var triggers = await ReadAsync(
            db,
            "SELECT tgname FROM pg_trigger WHERE tgname IN " +
            "('trg_plt_audit_event_no_update', 'trg_plt_audit_event_no_delete') ORDER BY tgname");

        Assert.Equal(2, triggers.Count);
    }

    private static async Task SetScopeAsync(FinviaDbContext db, Ulid companyId)
    {
        var connection = db.Database.GetDbConnection();
        var transaction = db.Database.CurrentTransaction!.GetDbTransaction();

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT set_config('app.company_id', @company, true)";
        command.Transaction = transaction;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "@company";
        parameter.Value = companyId.Value;
        command.Parameters.Add(parameter);

        await command.ExecuteNonQueryAsync();
    }
}
