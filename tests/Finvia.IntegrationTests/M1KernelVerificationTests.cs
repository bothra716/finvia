using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Finvia.Contracts.Security;
using Finvia.Kernel.Commands;
using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Security;
using Finvia.Kernel.Time;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Modules.Security.Identity;
using Finvia.Persistence;
using Finvia.Persistence.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Finvia.IntegrationTests;

public sealed class M1KernelVerificationTests
{
    private static readonly M1KernelPostgresTarget.ProvisionedIdentity OfflineIdentity =
        new("7674901020418522017", "16384", "67daca75b534463ea04c5910fd0f8b19");

    [SkippableFact]
    public async Task PostgreSql_denied_mutation_records_one_audit_event_and_no_business_effects()
    {
        await using var harness = await M1KernelPostgresTarget.CreateAsync();
        var command = new CreateTestPeriod(Ulid.New(), Ulid.New());
        var handler = new CreateTestPeriodHandler(harness.Get<FinviaDbContext>());
        var refusal = await Assert.ThrowsAsync<FinviaDomainException>(() =>
            BuildBus(harness, handler).SendAsync(command, harness.UnprivilegedContext));

        Assert.Equal(FinviaErrorCodes.PermissionDenied, refusal.Code);
        Assert.False(handler.Persisted);

        await using var scope = harness.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<FinviaDbContext>();
        await using var transaction = await services.GetRequiredService<CompanyScope>().EnterTransactionAsync(db, harness.CompanyId);
        var denial = Assert.Single(await db.Set<AuditEvent>().AsNoTracking().ToListAsync());
        Assert.Equal("DENY", denial.Operation);
        Assert.Equal(command.CommandId, denial.CommandId);
        Assert.Equal(command.CommandId.Value, denial.CorrelationId);
        Assert.Equal(harness.OwnerId, denial.ActorUserId);
        using var delta = JsonDocument.Parse(denial.FieldDeltaJson);
        Assert.Equal(command.Permission, delta.RootElement.GetProperty("permission").GetString());
        Assert.False(await db.Set<CompanyPeriod>().AnyAsync(period => period.PeriodId == command.PeriodId));
        Assert.Empty(await db.Set<OutboxEvent>().ToListAsync());
        Assert.Empty(await db.Set<CommandIdempotency>().ToListAsync());
        var chain = await services.GetRequiredService<AuditTrail>().VerifyAsync();
        Assert.True(chain.IsValid);
        Assert.Equal(1, chain.Entries);
    }

    [SkippableFact]
    public async Task PostgreSql_application_filter_and_write_guard_isolate_two_existing_companies()
    {
        await using var harness = await M1KernelPostgresTarget.CreateAsync();
        var other = await AddCompanyWithPeriodAsync(harness);
        var db = harness.Get<FinviaDbContext>();
        var periods = db.Set<CompanyPeriod>().AsNoTracking();

        var attempted = NewPeriod(other, Ulid.New());
        await harness.InCompanyAsync(harness.CompanyId, async () =>
        {
            Assert.Equal(harness.CompanyId, (await periods.SingleAsync()).CompanyId);
            db.Add(attempted);
            var refusal = await Assert.ThrowsAsync<FinviaDomainException>(() => db.SaveChangesAsync());
            Assert.Equal(FinviaErrorCodes.CompanyMismatch, refusal.Code);
            db.Entry(attempted).State = EntityState.Detached;
        });

        await harness.InCompanyAsync(other, async () =>
        {
            Assert.Equal(other, (await periods.SingleAsync()).CompanyId);

            // Keep the database transaction scoped to B while running the EF query as A. If EF
            // loses its filter, RLS alone will still allow B's row through this connection.
            using var applicationScope = harness.EnterCompanyScope();
            Assert.Equal(other, (await periods.IgnoreQueryFilters().SingleAsync()).CompanyId);
            Assert.Empty(await periods.ToListAsync());
        });
    }

    [SkippableFact]
    public async Task PostgreSql_runtime_sql_cannot_read_update_or_insert_across_existing_companies()
    {
        await using var harness = await M1KernelPostgresTarget.CreateAsync();
        var other = await AddCompanyWithPeriodAsync(harness);
        var db = harness.Get<FinviaDbContext>();

        await harness.InCompanyAsync(harness.CompanyId, async () =>
        {
            Assert.Equal(harness.CompanyId.Value, Assert.Single(await db.Database
                .SqlQueryRaw<string>("SELECT company_id FROM plt_company_period").ToListAsync()));
            Assert.Empty(await db.Database.SqlQuery<string>(
                $"SELECT company_id FROM plt_company_period WHERE company_id = {other.Value}").ToListAsync());
            Assert.Equal(1, await db.Database.ExecuteSqlAsync(
                $"UPDATE plt_company_period SET period_name = period_name WHERE company_id = {harness.CompanyId.Value}"));
            Assert.Equal(0, await db.Database.ExecuteSqlAsync(
                $"UPDATE plt_company_period SET period_name = 'wrong' WHERE company_id = {other.Value}"));
        });

        var period = Ulid.New();
        var refusal = await Assert.ThrowsAsync<PostgresException>(() => harness.InCompanyAsync(harness.CompanyId, () =>
            db.Database.ExecuteSqlAsync($"""
                INSERT INTO plt_company_period (company_id, period_id, period_name, period_start, period_end, is_locked)
                VALUES ({other.Value}, {period.Value}, 'wrong', DATE '2030-04-01', DATE '2031-03-31', false)
                """)));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refusal.SqlState);
        Assert.Contains("row-level security", refusal.MessageText, StringComparison.OrdinalIgnoreCase);

        await harness.InCompanyAsync(other, async () =>
        {
            var single = await db.Set<CompanyPeriod>().AsNoTracking().SingleAsync();
            Assert.Equal(other, single.CompanyId);
            Assert.Equal("2027-28", single.PeriodName);
        });
    }

    [Fact]
    public async Task Sqlite_raw_reads_require_an_explicit_company_predicate()
    {
        await using var keeper = await OpenMemoryAsync();
        await using var harness = await PlatformHarness.CreateForKernelVerificationAsync(PersistenceProvider.Sqlite, keeper.ConnectionString);
        var other = await AddCompanyWithPeriodAsync(harness);
        var db = harness.Get<FinviaDbContext>();
        using var applicationScope = harness.EnterCompanyScope();

        // Characterize the approved SQLite boundary: a raw reader of the local file has no RLS.
        var unscoped = await db.Database.SqlQueryRaw<string>(
            "SELECT company_id FROM plt_company_period ORDER BY company_id").ToListAsync();
        Assert.Equal(new[] { harness.CompanyId.Value, other.Value }.Order(StringComparer.Ordinal), unscoped);
        var scoped = await db.Database.SqlQuery<string>(
            $"SELECT company_id FROM plt_company_period WHERE company_id = {harness.CompanyId.Value}").ToListAsync();
        Assert.Equal(harness.CompanyId.Value, Assert.Single(scoped));
    }

    [Fact]
    public async Task Sqlite_triggers_refuse_cross_company_parent_on_insert_and_update_without_foreign_keys()
    {
        await using var keeper = await OpenMemoryAsync();
        await using var harness = await PlatformHarness.CreateForKernelVerificationAsync(PersistenceProvider.Sqlite, keeper.ConnectionString);
        var other = await harness.AddOtherCompanyAsync("OTHER");
        var roles = harness.Get<RoleService>();
        Ulid ownRole = default;
        Ulid otherRole = default;
        await harness.InCompanyAsync(harness.CompanyId, async () => ownRole = (await roles.CreateAsync("First", [])).RoleId);
        await harness.InCompanyAsync(other, async () => otherRole = (await roles.CreateAsync("Second", [])).RoleId);

        var db = harness.Get<FinviaDbContext>();
        using var applicationScope = harness.EnterCompanyScope();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF");
        await using var pragma = db.Database.GetDbConnection().CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys";
        Assert.Equal(0L, Assert.IsType<long>(await pragma.ExecuteScalarAsync()));

        var permission = Permissions.PlatformPing;
        // Raw SQLite writes honor structural guards even when a different company is in EF scope.
        Assert.Equal(1, await db.Database.ExecuteSqlAsync($"""
            INSERT INTO sec_role_permission (company_id, role_id, permission_code)
            VALUES ({other.Value}, {otherRole.Value}, {permission})
            """));

        var insert = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlAsync($"""
            INSERT INTO sec_role_permission (company_id, role_id, permission_code)
            VALUES ({other.Value}, {ownRole.Value}, {permission})
            """));
        var update = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlAsync($"""
            UPDATE sec_role_permission SET role_id = {ownRole.Value}
            WHERE company_id = {other.Value} AND role_id = {otherRole.Value} AND permission_code = {permission}
            """));
        Assert.All(new[] { insert, update }, error =>
        {
            Assert.Equal(1811, error.SqliteExtendedErrorCode); // SQLITE_CONSTRAINT_TRIGGER
            Assert.Contains("COMPANY_MISMATCH", error.Message, StringComparison.Ordinal);
        });
        Assert.Equal(otherRole.Value, Assert.Single(await db.Database.SqlQuery<string>(
            $"SELECT role_id FROM sec_role_permission WHERE company_id = {other.Value} AND permission_code = {permission}")
            .ToListAsync()));
    }

    [SkippableFact]
    public async Task PostgreSql_resolves_active_parameters_by_transaction_date_without_fallback()
    {
        await using var harness = await M1KernelPostgresTarget.CreateAsync();
        await harness.InCompanyAsync(harness.CompanyId, async () =>
        {
            const string code = "TDS.M1.SYNTHETIC.RESOLUTION";
            var db = harness.Get<FinviaDbContext>();
            var store = harness.Get<StatutoryParameterStore>();
            var firstDate = new DateOnly(2026, 4, 1);
            var gap = new DateOnly(2026, 7, 1);
            var lastDate = new DateOnly(2026, 9, 30);
            var first = TestParameter(firstDate, gap.AddDays(-1), 11.25m, "active");
            var second = TestParameter(gap.AddDays(1), lastDate, 21.25m, "active");
            var draft = TestParameter(gap, gap, 31.25m, "draft");
            // Synthetic rows model the two input states for the resolver. No statutory approval or
            // activation operation runs, and this code is unrelated to any real rate.
            db.AddRange(first, second, draft);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            foreach (var (date, expected) in new[]
            {
                (firstDate, first), (first.EffectiveTo!.Value, first), (second.EffectiveFrom, second), (lastDate, second),
            })
            {
                var result = await store.ResolveAsync("TDS", code, date);
                Assert.Equal(expected.ParameterId, result.ParameterId);
                Assert.Equal(expected.ValueRate, result.ValueRate);
            }

            foreach (var date in new[] { firstDate.AddDays(-1), gap, lastDate.AddDays(1) })
            {
                var refusal = await Assert.ThrowsAsync<FinviaDomainException>(() => store.ResolveAsync("TDS", code, date));
                Assert.Equal(FinviaErrorCodes.StatutoryParameterUnresolved, refusal.Code);
            }

            StatutoryParameter TestParameter(DateOnly start, DateOnly end, decimal rate, string status) => new()
            {
                CompanyId = harness.CompanyId,
                ParameterId = Ulid.New(),
                Domain = "TDS",
                Code = code,
                SectionRef = "Synthetic resolution fixture",
                EffectiveFrom = start,
                EffectiveTo = end,
                ValueRate = Rate6.FromDecimal(rate),
                Status = status,
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = harness.OwnerId,
            };
        });
    }

    [Fact]
    public async Task Sqlite_audit_insert_failure_rolls_back_the_entire_mutating_command()
    {
        await using var keeper = await OpenMemoryAsync();
        var fault = new AuditInsertFault();
        await using var harness = await PlatformHarness.CreateForKernelVerificationAsync(
            PersistenceProvider.Sqlite, keeper.ConnectionString, fault);
        var failure = Assert.IsType<SqliteException>((await AssertAuditRollbackAsync(harness, fault)).InnerException);
        Assert.Equal(2067, failure.SqliteExtendedErrorCode); // SQLITE_CONSTRAINT_UNIQUE
        Assert.Contains("plt_audit_event.company_id, plt_audit_event.seq", failure.Message, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task PostgreSql_audit_insert_failure_rolls_back_the_entire_mutating_command()
    {
        var fault = new AuditInsertFault();
        await using var harness = await M1KernelPostgresTarget.CreateAsync(fault);
        var failure = Assert.IsType<PostgresException>((await AssertAuditRollbackAsync(harness, fault)).InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, failure.SqlState);
        Assert.Equal("plt_audit_event", failure.TableName);
        Assert.Equal("IX_plt_audit_event_company_id_seq", failure.ConstraintName);
    }

    [Theory]
    [InlineData(5432)]
    [InlineData(55432)]
    [InlineData(55433)]
    [InlineData(55435)]
    public void The_disposable_postgresql_target_rejects_reserved_ports_without_connecting(int port)
    {
        var target = OfflineTarget();
        Assert.Equal(55434, M1KernelPostgresTarget.Validate(OfflineIdentity, target.ConnectionString).Port);
        target.Port = port;
        var failure = Assert.Throws<InvalidOperationException>(() =>
            M1KernelPostgresTarget.Validate(OfflineIdentity, target.ConnectionString));
        Assert.Contains("requires 127.0.0.1:55434", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("7674901020418522016")]
    [InlineData("7715034975659633288")]
    [InlineData("18446744073709551616")]
    public void Kernel_admission_rejects_missing_invalid_or_protected_system_identifiers(string identifier)
    {
        var identity = OfflineIdentity with { SystemIdentifier = identifier };
        var failure = Assert.Throws<InvalidOperationException>(() =>
            M1KernelPostgresTarget.Validate(identity, OfflineTarget().ConnectionString));
        Assert.Contains("system identifier", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("016384")]
    [InlineData("4294967296")]
    public void Kernel_admission_requires_the_independently_attested_database_oid(string oid)
    {
        var identity = OfflineIdentity with { DatabaseOid = oid };
        var failure = Assert.Throws<InvalidOperationException>(() =>
            M1KernelPostgresTarget.Validate(identity, OfflineTarget().ConnectionString));
        Assert.Contains("database OID", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "unsealed")]
    [InlineData(1, "7674901020418522018")]
    [InlineData(2, "finvia_test")]
    [InlineData(3, "16385")]
    [InlineData(4, "00000000000000000000000000000000")]
    public void Kernel_admission_refuses_mismatched_provisioning_markers(int field, string value)
    {
        string[] marker = ["m1-kernel-v1", OfflineIdentity.SystemIdentifier, OfflineIdentity.Database,
            OfflineIdentity.DatabaseOid, OfflineIdentity.RunId];
        M1KernelPostgresTarget.RequireMarker(marker, OfflineIdentity);
        marker[field] = value;
        Assert.Throws<InvalidOperationException>(() => M1KernelPostgresTarget.RequireMarker(marker, OfflineIdentity));
    }

    [Fact]
    public void Kernel_admission_refuses_absent_and_incomplete_provisioning_markers()
    {
        string[] incomplete = ["m1-kernel-v1"];
        Assert.Throws<InvalidOperationException>(() => M1KernelPostgresTarget.RequireMarker(null, OfflineIdentity));
        Assert.Throws<InvalidOperationException>(() =>
            M1KernelPostgresTarget.RequireMarker(incomplete, OfflineIdentity));
    }

    [Fact]
    public void Kernel_admission_requires_the_launcher_ca_hash_and_system_identifier_together()
    {
        var directory = Directory.CreateTempSubdirectory("finvia-kernel-ca-test-");
        var path = Path.Combine(directory.FullName, "cluster-ca.pem");
        try
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest($"CN=finvia-m1-{OfflineIdentity.SystemIdentifier}",
                key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var now = DateTimeOffset.UtcNow;
            using var certificate = request.CreateSelfSigned(now.AddMinutes(-1), now.AddHours(1));
            File.WriteAllText(path, certificate.ExportCertificatePem());
            var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
            M1KernelPostgresTarget.RequirePinnedTrustAnchor(path, OfflineIdentity, hash);
            Assert.Throws<InvalidOperationException>(() => M1KernelPostgresTarget.RequirePinnedTrustAnchor(path, OfflineIdentity, ""));
            Assert.Throws<InvalidOperationException>(() => M1KernelPostgresTarget.RequirePinnedTrustAnchor(path, OfflineIdentity, new string('0', 64)));
            Assert.Throws<InvalidOperationException>(() => M1KernelPostgresTarget.RequirePinnedTrustAnchor(
                path, OfflineIdentity with { SystemIdentifier = "7674901020418522018" }, hash));
        }
        finally
        {
            File.Delete(path);
            directory.Delete();
        }
    }

    [Fact]
    public void Kernel_admission_claim_cannot_be_replayed_by_a_second_batch()
    {
        var directory = Directory.CreateTempSubdirectory("finvia-kernel-batch-test-");
        try
        {
            M1KernelPostgresTarget.ClaimBatch(directory.FullName);
            Assert.Throws<IOException>(() => M1KernelPostgresTarget.ClaimBatch(directory.FullName));
        }
        finally
        {
            File.Delete(Path.Combine(directory.FullName, "kernel-batch.claim"));
            directory.Delete();
        }
    }

    private static NpgsqlConnectionStringBuilder OfflineTarget() => new()
    {
        Host = "127.0.0.1",
        Port = 55434,
        Database = OfflineIdentity.Database,
        Username = "finvia_app",
        Password = Guid.NewGuid().ToString("N"),
        RootCertificate = "synthetic-ca.pem",
        SslMode = SslMode.VerifyFull,
        GssEncryptionMode = GssEncryptionMode.Disable,
        Pooling = false,
    };

    private static async Task<DbUpdateException> AssertAuditRollbackAsync(PlatformHarness harness, AuditInsertFault fault)
    {
        await harness.Get<ICommandBus>().SendAsync(
            new PingCommand(Ulid.New(), "history before fault", new DateOnly(2026, 5, 1)), harness.OwnerContext);
        await harness.InCompanyAsync(harness.CompanyId, () =>
            harness.Get<AuditTrail>().CreateCheckpointAsync(harness.OwnerContext));
        var before = await ReadCommittedStateAsync(harness);
        Assert.True(before.Verification.IsValid);
        Assert.Equal(1, before.Verification.Entries);

        var command = new CreateTestPeriod(Ulid.New(), Ulid.New());
        var handler = new CreateTestPeriodHandler(harness.Get<FinviaDbContext>());
        fault.CommandId = command.CommandId;
        fault.ExistingSequence = before.Entry.Seq;
        var failure = await Assert.ThrowsAsync<DbUpdateException>(() =>
            BuildBus(harness, handler).SendAsync(command, harness.OwnerContext));

        Assert.True(handler.Persisted);
        Assert.True(fault.Injected);
        var after = await ReadCommittedStateAsync(harness);
        Assert.Equal(before.Verification, after.Verification);
        Assert.Equivalent(before.Period, after.Period, strict: true);
        Assert.Equivalent(before.Entry, after.Entry, strict: true);
        Assert.Equivalent(before.Head, after.Head, strict: true);
        Assert.Equivalent(before.Checkpoint, after.Checkpoint, strict: true);
        Assert.Equivalent(before.Outbox, after.Outbox, strict: true);
        Assert.Equivalent(before.Idempotency, after.Idempotency, strict: true);
        return failure;
    }

    private static async Task<CommittedState> ReadCommittedStateAsync(PlatformHarness harness)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<FinviaDbContext>();
        await using var transaction = await services.GetRequiredService<CompanyScope>().EnterTransactionAsync(db, harness.CompanyId);
        return new CommittedState(
            Assert.Single(await db.Set<CompanyPeriod>().AsNoTracking().ToListAsync()),
            Assert.Single(await db.Set<AuditEvent>().AsNoTracking().ToListAsync()),
            Assert.Single(await db.Set<AuditChainHead>().AsNoTracking().ToListAsync()),
            Assert.Single(await db.Set<AuditCheckpoint>().AsNoTracking().ToListAsync()),
            Assert.Single(await db.Set<OutboxEvent>().AsNoTracking().ToListAsync()),
            Assert.Single(await db.Set<CommandIdempotency>().AsNoTracking().ToListAsync()),
            await services.GetRequiredService<AuditTrail>().VerifyAsync());
    }

    private static async Task<Ulid> AddCompanyWithPeriodAsync(PlatformHarness harness)
    {
        var company = await harness.AddOtherCompanyAsync($"M1-{Guid.NewGuid():N}"[..15]);
        await harness.InCompanyAsync(company, () => harness.Get<PeriodService>().CreateAsync(
            "2027-28", new DateOnly(2027, 4, 1), new DateOnly(2028, 3, 31)));
        return company;
    }

    private static async Task<SqliteConnection> OpenMemoryAsync()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = $"finvia-m1-kernel-{Guid.NewGuid():N}",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            Pooling = false,
            ForeignKeys = true,
        }.ConnectionString);
        try
        {
            await connection.OpenAsync();
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static CommandBus BuildBus(PlatformHarness harness, ICommandHandler handler) => new(
        harness.Get<FinviaDbContext>(), [handler], harness.Get<IAuthorizationPolicy>(), harness.Get<CompanyScope>(),
        harness.Get<AuditTrail>(), harness.Get<OutboxWriter>(), harness.Get<IClock>());

    private static CompanyPeriod NewPeriod(Ulid companyId, Ulid periodId) => new()
    {
        CompanyId = companyId,
        PeriodId = periodId,
        PeriodName = "2030-31",
        PeriodStart = new DateOnly(2030, 4, 1),
        PeriodEnd = new DateOnly(2031, 3, 31),
    };

    private sealed record CommittedState(
        CompanyPeriod Period, AuditEvent Entry, AuditChainHead Head, AuditCheckpoint Checkpoint,
        OutboxEvent Outbox, CommandIdempotency Idempotency, AuditVerificationResult Verification);

    private sealed record CreateTestPeriod(Ulid CommandId, Ulid PeriodId) : ICommand<Ulid>
    {
        public string Permission => Permissions.PlatformPing;
    }

    private sealed class CreateTestPeriodHandler(FinviaDbContext db) : ICommandHandler
    {
        public Type CommandType => typeof(CreateTestPeriod);

        public bool Persisted { get; private set; }

        public async Task<object?> HandleAsync(object command, CommandContext context, CancellationToken cancellationToken)
        {
            var create = (CreateTestPeriod)command;
            Assert.NotNull(db.Database.CurrentTransaction);
            db.Add(NewPeriod(context.CompanyId, create.PeriodId));
            await db.SaveChangesAsync(cancellationToken);
            Assert.True(await db.Set<CompanyPeriod>().AsNoTracking().AnyAsync(
                period => period.PeriodId == create.PeriodId, cancellationToken));
            Assert.True(await db.Set<CommandIdempotency>().AsNoTracking().AnyAsync(
                record => record.CommandId == create.CommandId, cancellationToken));
            Persisted = true;
            return create.PeriodId;
        }
    }

    private sealed class AuditInsertFault : SaveChangesInterceptor
    {
        public Ulid? CommandId { get; set; }

        public long ExistingSequence { get; set; }

        public bool Injected { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var audit = eventData.Context?.ChangeTracker.Entries<AuditEvent>().SingleOrDefault(
                entry => entry.State == EntityState.Added && entry.Entity.CommandId == CommandId);
            if (audit is not null)
            {
                // Keep the original INSERT and its transaction. The database rejects the repeated
                // company/sequence under the existing unique index.
                audit.Entity.Seq = ExistingSequence;
                Injected = true;
            }

            return ValueTask.FromResult(result);
        }
    }
}
