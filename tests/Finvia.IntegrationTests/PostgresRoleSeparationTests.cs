using System.Data;
using System.Globalization;
using Finvia.Kernel.Commands;
using Finvia.Kernel.Primitives;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Modules.Security.Identity;
using Finvia.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Xunit.Abstractions;

namespace Finvia.IntegrationTests;

/// <summary>
/// Proves the privilege boundary that <c>08</c> §2.3 requires: the runtime role owns nothing, cannot
/// change the schema, cannot weaken row-level security, and cannot reach the tables the application is
/// not meant to write.
/// </summary>
/// <remarks>
/// Every test here is skipped unless both <c>FINVIA_POSTGRES</c> and <c>FINVIA_POSTGRES_OWNER</c> are
/// set. In the single-role posture there is no boundary to test, and reporting a pass would be a lie.
/// </remarks>
[CollectionDefinition("postgres-roles", DisableParallelization = true)]
public sealed class PostgresRoleSeparationDefinition
{
}

/// <inheritdoc cref="PostgresRoleSeparationDefinition" />
[Collection("postgres-roles")]
public sealed class PostgresRoleSeparationTests
{
    /// <summary>Tables the runtime role reads and amends.</summary>
    private static readonly string[] AmendableTables =
    [
        "plt_audit_chain",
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
        "sec_user",
        "sec_user_role",
    ];

    /// <summary>Tables the runtime role may only read and append to.</summary>
    private static readonly string[] AppendOnlyTables =
    [
        "plt_audit_checkpoint",
        "plt_audit_event",
    ];

    private readonly ITestOutputHelper _output;

    public PostgresRoleSeparationTests(ITestOutputHelper output) => _output = output;

    private const string DisposableAuthorizationEnvVar = "FINVIA_POSTGRES_DISPOSABLE_AUTHORIZED";
    private const string RequiredDisposableAuthorization = "I_APPROVE_DISPOSABLE_ROLLBACK_ON_finvia_disposable_m1";

    private static string RuntimeConnectionString =>
        Environment.GetEnvironmentVariable("FINVIA_POSTGRES") ?? string.Empty;

    private static string OwnerConnectionString =>
        Environment.GetEnvironmentVariable("FINVIA_POSTGRES_OWNER") ?? string.Empty;

    /// <summary>
    /// Verifies post-rollback state after <c>MigrateAsync("0")</c>: EF Core legitimately retains an
    /// empty <c>__EFMigrationsHistory</c> table, while zero application tables, applied migrations,
    /// trigger functions, and application triggers may remain.
    /// </summary>
    public static void AssertPostRollbackState(
        IReadOnlyCollection<string> remainingTables,
        IReadOnlyCollection<string> appliedMigrationsAtZero,
        IReadOnlyCollection<string> remainingFunctions,
        IReadOnlyCollection<string> remainingTriggers)
    {
        ArgumentNullException.ThrowIfNull(remainingTables);
        ArgumentNullException.ThrowIfNull(appliedMigrationsAtZero);
        ArgumentNullException.ThrowIfNull(remainingFunctions);
        ArgumentNullException.ThrowIfNull(remainingTriggers);

        Assert.Equal(["__EFMigrationsHistory"], remainingTables.Order(StringComparer.Ordinal).ToArray());
        Assert.Empty(appliedMigrationsAtZero);
        Assert.Empty(remainingFunctions);
        Assert.Empty(remainingTriggers);
    }

    /// <summary>
    /// Validates a disposable PostgreSQL connection string and explicit authorization token before any
    /// destructive migration operation is attempted.
    /// </summary>
    public static void ValidateDisposableTarget(string connectionString, string? authorizationToken)
    {
        if (!string.Equals(authorizationToken, RequiredDisposableAuthorization, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Refusing destructive migration test: {DisposableAuthorizationEnvVar} must equal '{RequiredDisposableAuthorization}'.");
        }

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var candidateDb = builder.Database ?? string.Empty;
        var host = builder.Host ?? string.Empty;
        var user = builder.Username ?? string.Empty;

        if (!string.Equals(candidateDb, "finvia_disposable_m1", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Refusing destructive migration test on database '{candidateDb}'. Only 'finvia_disposable_m1' is permitted.");
        }

        if (!string.Equals(host, "127.0.0.1", StringComparison.Ordinal)
            && !string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Refusing destructive migration test on host '{host}'. Only localhost/127.0.0.1 is permitted.");
        }

        if (builder.Port != 5432)
        {
            throw new InvalidOperationException(
                $"Refusing destructive migration test on port {builder.Port}. Only port 5432 is permitted.");
        }

        if (!string.Equals(user, "finvia_owner", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Refusing destructive migration test as user '{user}'. Only 'finvia_owner' is permitted.");
        }

        if (!string.IsNullOrWhiteSpace(OwnerConnectionString))
        {
            var ownerDbName = new NpgsqlConnectionStringBuilder(OwnerConnectionString).Database ?? string.Empty;
            if (candidateDb.Equals(ownerDbName, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Refusing destructive migration test on owner database '{candidateDb}'.");
            }
        }

        if (!string.IsNullOrWhiteSpace(RuntimeConnectionString))
        {
            var runtimeDbName = new NpgsqlConnectionStringBuilder(RuntimeConnectionString).Database ?? string.Empty;
            if (candidateDb.Equals(runtimeDbName, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Refusing destructive migration test on runtime database '{candidateDb}'.");
            }
        }
    }

    [SkippableFact]
    public async Task The_runtime_role_owns_nothing_in_schema_public()
    {
        await using var harness = await CreateSeparatedAsync();
        var db = harness.Get<FinviaDbContext>();

        var ownedTables = await ReadAsync(
            db,
            "SELECT c.relname FROM pg_class c " +
            "JOIN pg_namespace n ON n.oid = c.relnamespace " +
            "WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p') " +
            "AND pg_get_userbyid(c.relowner) = current_user ORDER BY c.relname");

        Assert.Empty(ownedTables);

        var ownedFunctions = await ReadAsync(
            db,
            "SELECT p.proname FROM pg_proc p " +
            "JOIN pg_namespace n ON n.oid = p.pronamespace " +
            "WHERE n.nspname = 'public' AND pg_get_userbyid(p.proowner) = current_user");

        Assert.Empty(ownedFunctions);

        var schemaOwner = await ReadAsync(
            db,
            "SELECT pg_get_userbyid(nspowner) FROM pg_namespace WHERE nspname = 'public'");

        Assert.NotEqual(
            Assert.Single(schemaOwner),
            Assert.Single(await ReadAsync(db, "SELECT current_user::text")));
    }

    [SkippableFact]
    public async Task The_runtime_role_cannot_create_alter_or_drop_tables()
    {
        await using var harness = await CreateSeparatedAsync();
        var db = harness.Get<FinviaDbContext>();

        await AssertRefusedAsync(db, "CREATE TABLE public.finvia_privilege_probe (id integer)");
        await AssertRefusedAsync(db, "ALTER TABLE plt_company ADD COLUMN finvia_privilege_probe integer");
        await AssertRefusedAsync(db, "DROP TABLE plt_company");
        await AssertRefusedAsync(db, "TRUNCATE TABLE plt_audit_event");
    }

    [SkippableFact]
    public async Task The_runtime_role_cannot_disable_row_level_security()
    {
        await using var harness = await CreateSeparatedAsync();
        var db = harness.Get<FinviaDbContext>();

        // Both statements require table ownership. ENABLE and FORCE are asserted on the catalogue by the
        // runtime suite; this proves the runtime role cannot undo either of them.
        await AssertRefusedAsync(db, "ALTER TABLE plt_company DISABLE ROW LEVEL SECURITY");
        await AssertRefusedAsync(db, "ALTER TABLE plt_company NO FORCE ROW LEVEL SECURITY");
        await AssertRefusedAsync(db, "ALTER TABLE plt_audit_event DISABLE ROW LEVEL SECURITY");
    }

    [SkippableFact]
    public async Task The_runtime_role_cannot_change_a_row_policy()
    {
        await using var harness = await CreateSeparatedAsync();
        var db = harness.Get<FinviaDbContext>();

        await AssertRefusedAsync(
            db,
            "CREATE POLICY finvia_privilege_probe ON plt_company USING (true)");

        var policy = Assert.Single(await ReadAsync(
            db,
            "SELECT p.polname FROM pg_policy p " +
            "JOIN pg_class c ON c.oid = p.polrelid " +
            "JOIN pg_namespace n ON n.oid = c.relnamespace " +
            "WHERE n.nspname = 'public' AND c.relname = 'plt_company'"));

        // The name comes from the catalogue rather than from this test, so renaming a policy cannot turn
        // this assertion into a silent pass.
        await AssertRefusedAsync(db, $"DROP POLICY \"{policy}\" ON plt_company");
        await AssertRefusedAsync(db, $"ALTER POLICY \"{policy}\" ON plt_company USING (true)");
    }

    [SkippableFact]
    public async Task The_runtime_role_cannot_assume_the_migration_owner()
    {
        await using var harness = await CreateSeparatedAsync();
        var db = harness.Get<FinviaDbContext>();

        var memberships = await ReadAsync(
            db,
            "SELECT g.rolname FROM pg_auth_members m " +
            "JOIN pg_roles r ON r.oid = m.member " +
            "JOIN pg_roles g ON g.oid = m.roleid " +
            "WHERE r.rolname = current_user");

        Assert.Empty(memberships);

        var identity = Assert.Single(await ReadAsync(db, "SELECT current_user || '|' || session_user"));
        Assert.Equal("finvia_app|finvia_app", identity);

        var migrationOwner = Assert.Single(await ReadAsync(
            db,
            "SELECT r.rolname || '|' || r.rolsuper::text || '|' || r.rolcanlogin::text || '|' || " +
            "pg_get_userbyid(n.nspowner) || '|' || pg_get_userbyid(h.relowner) " +
            "FROM pg_roles r " +
            "JOIN pg_namespace n ON n.nspname = 'public' " +
            "JOIN pg_class h ON h.relnamespace = n.oid AND h.relname = '__EFMigrationsHistory' " +
            "WHERE r.rolname = 'finvia_owner'"));
        Assert.Equal("finvia_owner|false|true|finvia_owner|finvia_owner", migrationOwner);

        await AssertRefusedAsync(db, "SET ROLE finvia_owner");
        await AssertRefusedAsync(db, "SET ROLE finvia_test");
    }

    [SkippableFact]
    public async Task The_runtime_role_cannot_write_migration_history()
    {
        await using var harness = await CreateSeparatedAsync();
        var db = harness.Get<FinviaDbContext>();

        await AssertRefusedAsync(
            db,
            "INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ('forged', '1.0.0')");

        await AssertRefusedAsync(db, "DELETE FROM \"__EFMigrationsHistory\"");
    }

    [SkippableFact]
    public async Task The_runtime_role_cannot_delete_or_update_audit_records()
    {
        await using var harness = await CreateSeparatedAsync();

        using (harness.EnterCompanyScope())
        {
            await harness.Get<ICommandBus>().SendAsync(
                new PingCommand(Ulid.New(), "audit me", new DateOnly(2026, 5, 1)),
                harness.OwnerContext);
        }

        var db = harness.Get<FinviaDbContext>();

        // A permission error, not AUDIT_APPEND_ONLY: the grant is the first barrier and the trigger is
        // the second. Asserting the error code proves the grant is doing the work, so the protection does
        // not rest on the trigger alone.
        await AssertRefusedAsync(db, "DELETE FROM plt_audit_event");
        await AssertRefusedAsync(db, "UPDATE plt_audit_event SET operation = 'ALTER'");
        await AssertRefusedAsync(db, "DELETE FROM plt_audit_checkpoint");
    }

    [SkippableFact]
    public async Task The_runtime_role_holds_exactly_the_approved_grants()
    {
        await using var harness = await CreateSeparatedAsync();
        var db = harness.Get<FinviaDbContext>();

        var granted = await ReadAsync(
            db,
            "SELECT table_name || ':' || privilege_type FROM information_schema.role_table_grants " +
            "WHERE grantee = current_user AND table_schema = 'public' " +
            "ORDER BY table_name, privilege_type");

        var actual = granted
            .Select(entry => entry.Split(':', 2))
            .GroupBy(parts => parts[0], StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Select(parts => parts[1]).OrderBy(p => p, StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);

        var expected = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var table in AmendableTables)
        {
            expected[table] = ["INSERT", "SELECT", "UPDATE"];
        }

        foreach (var table in AppendOnlyTables)
        {
            expected[table] = ["INSERT", "SELECT"];
        }

        // Every table in the schema must appear here. A migration that adds a table without granting the
        // runtime role its rights fails this assertion by name, instead of failing in production with a
        // permission denied that only the first user to touch the screen would see. There are deliberately
        // no default privileges: the grant is written in the migration that creates the table.
        var tablesInSchema = await ReadAsync(
            db,
            "SELECT c.relname FROM pg_class c " +
            "JOIN pg_namespace n ON n.oid = c.relnamespace " +
            "WHERE n.nspname = 'public' AND c.relkind = 'r' ORDER BY c.relname");

        foreach (var table in tablesInSchema.Where(t => t != "__EFMigrationsHistory"))
        {
            Assert.True(
                actual.ContainsKey(table),
                $"Table '{table}' has no runtime grant. Add an explicit GRANT in the migration that creates it.");
        }

        Assert.Equal(
            expected.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key),
            actual.Keys.OrderBy(key => key, StringComparer.Ordinal));

        foreach (var (table, privileges) in expected)
        {
            Assert.Equal(privileges, actual[table]);
        }

        Assert.DoesNotContain("__EFMigrationsHistory", actual.Keys);

        var explicitColumnAcls = await ReadAsync(
            db,
            "SELECT c.relname || '.' || a.attname FROM pg_attribute a " +
            "JOIN pg_class c ON c.oid = a.attrelid " +
            "JOIN pg_namespace n ON n.oid = c.relnamespace " +
            "WHERE n.nspname = 'public' AND c.relkind = 'r' " +
            "AND a.attnum > 0 AND NOT a.attisdropped AND a.attacl IS NOT NULL");

        Assert.Empty(explicitColumnAcls);

        var grantableRuntimePrivileges = await ReadAsync(
            db,
            "SELECT table_name || ':' || privilege_type FROM information_schema.role_table_grants " +
            "WHERE grantee = current_user AND table_schema = 'public' AND is_grantable = 'YES'");

        Assert.Empty(grantableRuntimePrivileges);
    }

    [SkippableFact]
    public async Task Application_operations_succeed_with_the_granted_privileges()
    {
        await using var harness = await CreateSeparatedAsync();

        // Reads, inserts and updates across the tables the application actually uses. If the grant set is
        // one privilege short, this fails here rather than in a customer's first command.
        using (harness.EnterCompanyScope())
        {
            await harness.Get<ICommandBus>().SendAsync(
                new PingCommand(Ulid.New(), "grants", new DateOnly(2026, 5, 1)),
                harness.OwnerContext);
        }

        await harness.InCompanyAsync(harness.CompanyId, async () =>
        {
            var sessions = harness.Get<SessionService>();
            var started = await sessions.StartAsync(harness.OwnerId);
            var (renewed, _) = await sessions.RefreshAsync(started.RefreshToken);
            Assert.True(await sessions.RevokeAsync(renewed.RefreshToken));
        });

        var db = harness.Get<FinviaDbContext>();

        Assert.Equal("1", Assert.Single(await ReadInScopeAsync(
            db,
            harness.CompanyId,
            "SELECT count(*)::text FROM plt_audit_event")));
        Assert.Equal("1", Assert.Single(await ReadInScopeAsync(
            db,
            harness.CompanyId,
            "SELECT count(*)::text FROM plt_command_idempotency")));
        Assert.Equal("1", Assert.Single(await ReadInScopeAsync(
            db,
            harness.CompanyId,
            "SELECT count(*)::text FROM plt_company_period")));
    }

    private static async Task<PlatformHarness> CreateSeparatedAsync()
    {
        Skip.If(
            string.IsNullOrWhiteSpace(RuntimeConnectionString),
            "FINVIA_POSTGRES is not set, so there is no PostgreSQL server to test against.");

        Skip.If(
            string.IsNullOrWhiteSpace(OwnerConnectionString),
            "FINVIA_POSTGRES_OWNER is not set: the suite is running in the single-role posture, where the " +
            "runtime role owns the schema and there is no privilege boundary to prove.");

        return await PlatformHarness.CreateAsync(PersistenceProvider.PostgreSql, RuntimeConnectionString);
    }

    /// <summary>Asserts that a statement is refused for want of privilege, and nothing else.</summary>
    /// <param name="db">The runtime context.</param>
    /// <param name="sql">The statement that must be refused.</param>
    /// <returns>A task that completes when the statement has been refused.</returns>
    private static async Task AssertRefusedAsync(FinviaDbContext db, string sql)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync(sql);
            await transaction.RollbackAsync();
        });

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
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
            await using var command = connection.CreateCommand();
            command.CommandText = sql;

            if (db.Database.CurrentTransaction is { } transaction)
            {
                command.Transaction = transaction.GetDbTransaction();
            }

            var rows = new List<string>();
            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                rows.Add(reader.FieldCount == 0 || reader.IsDBNull(0)
                    ? string.Empty
                    : Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture) ?? string.Empty);
            }

            return rows;
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync();
            }
        }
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

    [SkippableFact]
    public async Task InitialCreate_rollback_drops_append_only_function_and_reapplication_succeeds()
    {
        var disposableConnectionString = Environment.GetEnvironmentVariable("FINVIA_POSTGRES_DISPOSABLE");
        if (!string.IsNullOrWhiteSpace(disposableConnectionString))
        {
            ValidateDisposableTarget(
                disposableConnectionString,
                Environment.GetEnvironmentVariable(DisposableAuthorizationEnvVar));

            var disposableOptions = Finvia.Persistence.Providers.FinviaDbContextOptions.Build(
                Finvia.Persistence.PersistenceProvider.PostgreSql,
                disposableConnectionString);

            await using var disposableDb = new FinviaDbContext(
                disposableOptions,
                new Finvia.Persistence.Tenancy.CompanyScope(),
                [
                    new Finvia.Persistence.Model.CompanyModel(),
                    new Finvia.Modules.Platform.Infrastructure.PlatformModel(),
                    new Finvia.Modules.Security.Infrastructure.SecurityModel(),
                ],
                Finvia.Persistence.PersistenceProvider.PostgreSql);

            var liveDbName = Assert.Single(await ReadAsync(disposableDb, "SELECT current_database()"));
            var liveUser = Assert.Single(await ReadAsync(disposableDb, "SELECT current_user::text"));
            var liveOwner = Assert.Single(await ReadAsync(
                disposableDb,
                "SELECT pg_get_userbyid(datdba) FROM pg_database WHERE datname = current_database()"));

            Assert.Equal("finvia_disposable_m1", liveDbName);
            Assert.Equal("finvia_owner", liveUser);
            Assert.Equal("finvia_owner", liveOwner);

            var existingRelations = await ReadAsync(
                disposableDb,
                "SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace " +
                "WHERE n.nspname = 'public' AND c.relkind IN ('r','p','v','m','f','S')");
            Assert.Empty(existingRelations);

            var existingFunctions = await ReadAsync(
                disposableDb,
                "SELECT p.proname FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace " +
                "WHERE n.nspname = 'public'");
            Assert.Empty(existingFunctions);

            var disposableMigrator = disposableDb.GetService<IMigrator>();
            await disposableMigrator.MigrateAsync();
            var appliedInitial = (await disposableDb.Database.GetAppliedMigrationsAsync()).ToList();
            Assert.Equal(5, appliedInitial.Count);

            await disposableMigrator.MigrateAsync("0");

            var appliedAtZero = (await disposableDb.Database.GetAppliedMigrationsAsync()).ToList();
            var remainingFunctions = await ReadAsync(
                disposableDb,
                "SELECT p.proname FROM pg_proc p " +
                "JOIN pg_namespace n ON n.oid = p.pronamespace " +
                "WHERE n.nspname = 'public'");
            var remainingTriggers = await ReadAsync(
                disposableDb,
                "SELECT t.tgname FROM pg_trigger t " +
                "JOIN pg_class c ON c.oid = t.tgrelid " +
                "JOIN pg_namespace n ON n.oid = c.relnamespace " +
                "WHERE n.nspname = 'public' AND NOT t.tgisinternal");
            var remainingTables = await ReadAsync(
                disposableDb,
                "SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace " +
                "WHERE n.nspname = 'public' AND c.relkind IN ('r','p')");

            AssertPostRollbackState(remainingTables, appliedAtZero, remainingFunctions, remainingTriggers);

            await disposableMigrator.MigrateAsync();
            var reapplied = (await disposableDb.Database.GetAppliedMigrationsAsync()).ToList();
            Assert.Equal(5, reapplied.Count);

            var restored = await ReadAsync(
                disposableDb,
                "SELECT p.proname FROM pg_proc p " +
                "JOIN pg_namespace n ON n.oid = p.pronamespace " +
                "WHERE n.nspname = 'public' AND p.proname = 'plt_audit_event_append_only'");
            Assert.Single(restored);

            _output.WriteLine(
                $"LIVE_DISPOSABLE_ROLLBACK_EVIDENCE: db={liveDbName}, initial={appliedInitial.Count}, rollback_to_0_app_tables=0, rollback_to_0_migrations=0, rollback_to_0_fn=0, rollback_to_0_triggers=0, reapplied={reapplied.Count}");
            return;
        }

        RequireSeparatedRoles();

        var ownerOptions = Finvia.Persistence.Providers.FinviaDbContextOptions.Build(
            Finvia.Persistence.PersistenceProvider.PostgreSql,
            OwnerConnectionString);

        await using var ownerDb = new FinviaDbContext(
            ownerOptions,
            new Finvia.Persistence.Tenancy.CompanyScope(),
            [
                new Finvia.Persistence.Model.CompanyModel(),
                new Finvia.Modules.Platform.Infrastructure.PlatformModel(),
                new Finvia.Modules.Security.Infrastructure.SecurityModel(),
            ],
            Finvia.Persistence.PersistenceProvider.PostgreSql);

        // Non-destructive verification on finvia_test: never roll back or drop the shared test schema.
        var pending = await ownerDb.Database.GetPendingMigrationsAsync();
        Assert.Empty(pending);

        var functionOwners = await ReadAsync(
            ownerDb,
            "SELECT pg_get_userbyid(p.proowner) FROM pg_proc p " +
            "JOIN pg_namespace n ON n.oid = p.pronamespace " +
            "WHERE n.nspname = 'public' AND p.proname = 'plt_audit_event_append_only'");
        Assert.Equal("finvia_owner", Assert.Single(functionOwners));

        var migrator = ownerDb.GetService<IMigrator>();
        var downScript = migrator.GenerateScript(fromMigration: "20261130122056_InitialCreate", toMigration: "0");
        var upScript = migrator.GenerateScript(fromMigration: "0", toMigration: "20261130122056_InitialCreate");

        Assert.Contains("DROP FUNCTION IF EXISTS plt_audit_event_append_only();", downScript, StringComparison.Ordinal);
        Assert.Contains("CREATE FUNCTION plt_audit_event_append_only()", upScript, StringComparison.Ordinal);
    }

    private static void RequireSeparatedRoles()
    {
        Skip.If(
            string.IsNullOrWhiteSpace(RuntimeConnectionString) || string.IsNullOrWhiteSpace(OwnerConnectionString),
            "FINVIA_POSTGRES and FINVIA_POSTGRES_OWNER must both be set.");
    }
}
