using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Finvia.Modules.Platform;
using Finvia.Modules.Security;
using Finvia.Persistence;
using Finvia.Persistence.Providers;
using Finvia.PostgresM1RecoveryFixture;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Finvia.IntegrationTests;

public sealed class M1PopulatedMigrationTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [Trait("Req", "NFR-DAT-04")]
    public async Task NFR_DAT_04_SQLite_preserves_populated_prior_versions(int from)
    {
        await using var anchor = new SqliteConnection(NewInMemoryConnectionString());
        await anchor.OpenAsync();
        await using var services = CreateServices(PersistenceProvider.Sqlite, anchor.ConnectionString);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await M1MigrationFixture.PrepareAsync(services, from, deadline.Token);
        await M1MigrationFixture.UpgradeAsync(services, from, deadline.Token);
        await AssertCurrentSqliteSchemaAsync(anchor.ConnectionString, deadline.Token);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [Trait("Req", "NFR-DAT-05")]
    [Trait("Req", "NFR-DAT-03")]
    public async Task NFR_DAT_05_SQLite_restores_each_prior_version_before_upgrading(int from)
    {
        var directory = Directory.CreateTempSubdirectory("finvia-m1-sqlite-");
        try
        {
            var archive = Path.Combine(directory.FullName, "verified-snapshot.db");
            var manifest = archive + ".manifest.json";
            var restoredPath = Path.Combine(directory.FullName, "restored.db");
            var source = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(directory.FullName, "source.db"),
                Mode = SqliteOpenMode.ReadWriteCreate,
                ForeignKeys = true,
                Pooling = false,
            }.ToString();
            await using var anchor = new SqliteConnection(source);
            await anchor.OpenAsync();
            await using var services = CreateServices(PersistenceProvider.Sqlite, source);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var token = deadline.Token;
            await M1MigrationFixture.PrepareAsync(services, from, token);
            await using var scope = services.CreateAsyncScope();
            var migrations = (await scope.ServiceProvider.GetRequiredService<FinviaDbContext>()
                .Database.GetAppliedMigrationsAsync(token)).ToArray();
            var expectedLogical = await BackupRestoreVerificationTests.ComputeSqliteFullLogicalDigestAsync(source);

            await using (var snapshot = anchor.CreateCommand())
            {
                snapshot.CommandText = "VACUUM INTO @archive";
                snapshot.Parameters.AddWithValue("@archive", archive);
                await snapshot.ExecuteNonQueryAsync(token);
            }

            var archiveSha = HashFile(archive);
            var created = BackupRestoreVerificationTests.RunScript(
                BackupRestoreVerificationTests.FindScriptPath("New-FinviaBackupManifest.ps1"),
                ["-BackupPath", archive, "-ManifestPath", manifest, "-Provider", "Sqlite",
                    "-DatabaseIdentity", "finvia_m1_populated_sqlite", "-Migrations", string.Join(",", migrations),
                    "-LogicalDataChecksum", expectedLogical,
                    "-BackupCreatedAtUtc", DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ", CultureInfo.InvariantCulture)]);
            Assert.True(created.ExitCode == 0, created.Output);
            var manifestSha = HashFile(manifest);
            var verified = BackupRestoreVerificationTests.RunScript(
                BackupRestoreVerificationTests.FindScriptPath("Test-FinviaBackupManifest.ps1"),
                ["-BackupPath", archive, "-ManifestPath", manifest]);
            Assert.True(verified.ExitCode == 0, verified.Output);
            Assert.Contains("MANIFEST_VERIFIED:", verified.Output, StringComparison.Ordinal);
            using (var metadata = JsonDocument.Parse(File.ReadAllBytes(manifest)))
            {
                var fields = metadata.RootElement;
                Assert.Equal(migrations, fields.GetProperty("migrations").EnumerateArray().Select(value => value.GetString()));
                Assert.Equal(expectedLogical, fields.GetProperty("logicalDataChecksum").GetString(), ignoreCase: true);
                Assert.Equal(archiveSha, fields.GetProperty("artifactSha256").GetString(), ignoreCase: true);
            }

            File.Copy(archive, restoredPath, overwrite: false);
            Assert.Equal(archiveSha, HashFile(restoredPath));
            var restored = new SqliteConnectionStringBuilder
            {
                DataSource = restoredPath,
                Mode = SqliteOpenMode.ReadWrite,
                ForeignKeys = true,
                Pooling = false,
            }.ToString();
            Assert.Equal(expectedLogical, await BackupRestoreVerificationTests.ComputeSqliteFullLogicalDigestAsync(restored));
            await using var restoredServices = CreateServices(PersistenceProvider.Sqlite, restored);
            await M1MigrationFixture.UpgradeAsync(restoredServices, from, token);
            await AssertCurrentSqliteSchemaAsync(restored, token);
            Assert.Equal(expectedLogical, await BackupRestoreVerificationTests.ComputeSqliteFullLogicalDigestAsync(source));
            Assert.Equal(archiveSha, HashFile(archive));
            Assert.Equal(manifestSha, HashFile(manifest));
            output.WriteLine($"SQLite v{from}: archive SHA256={archiveSha} manifest SHA256={manifestSha} logical SHA256={expectedLogical}");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Req", "NFR-DAT-04")]
    public async Task NFR_DAT_04_SQLite_failed_or_interrupted_migration_can_resume(bool interrupted)
    {
        await using var anchor = new SqliteConnection(NewInMemoryConnectionString());
        await anchor.OpenAsync();
        await using var services = CreateServices(PersistenceProvider.Sqlite, anchor.ConnectionString,
            interrupted ? new M1MigrationFixture.InterruptFamilyMigration() : null);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await M1MigrationFixture.TestFailedUpgradeAsync(services, interrupted, deadline.Token);
    }

    [Fact]
    [Trait("Req", "NFR-DAT-04")]
    [Trait("Decision", "AD-16")]
    public void NFR_DAT_04_PostgreSQL_keeps_the_original_migration_and_repairs_affected_sessions_atomically()
    {
        using var services = CreateServices(PersistenceProvider.PostgreSql,
            "Host=127.0.0.1;Port=1;Database=finvia_offline_script_generation;Pooling=False", new NoConnections());
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
        var migrator = db.GetService<IMigrator>();
        var historical = migrator.GenerateScript(
            "20261130134050_AddStatutoryParameterRangeChecks", "20261201131502_AddSessionFamilyId");
        Assert.Contains("UPDATE sec_session SET family_id = session_id WHERE family_id = '';", historical, StringComparison.Ordinal);
        Assert.DoesNotContain("NO FORCE ROW LEVEL SECURITY", historical, StringComparison.Ordinal);

        var script = migrator.GenerateScript(
            "20261201134444_AddCommandIdempotencyRequestHash", "20261205100000_RepairLegacySessionFamilies");
        Assert.Matches(
            @"(?s)DO \$repair_session_families\$.*?LOCK TABLE public\.sec_session IN ACCESS EXCLUSIVE MODE;.*?" +
            @"relrowsecurity AND relforcerowsecurity.*?ALTER TABLE public\.sec_session NO FORCE ROW LEVEL SECURITY;.*?" +
            @"Session repair found malformed existing session IDs.*?" +
            @"Session repair found malformed existing family IDs.*?" +
            @"Session repair cannot assign an unambiguous retired family ID.*?" +
            @"UPDATE public\.sec_session AS s.*?revoked_at = COALESCE\(s\.revoked_at, transaction_timestamp\(\)\).*?" +
            @"s\.company_id = a\.company_id AND s\.user_id = a\.user_id.*?" +
            @"ALTER TABLE public\.sec_session FORCE ROW LEVEL SECURITY;.*?\$repair_session_families\$;",
            script);
        Assert.DoesNotContain("DISABLE ROW LEVEL SECURITY", script, StringComparison.Ordinal);
        Assert.DoesNotContain("GRANT ", script, StringComparison.Ordinal);
        var down = migrator.GenerateScript(
            "20261205100000_RepairLegacySessionFamilies", "20261201134444_AddCommandIdempotencyRequestHash");
        Assert.DoesNotContain("UPDATE", down, StringComparison.Ordinal);
    }

    private static string NewInMemoryConnectionString() => new SqliteConnectionStringBuilder
    {
        DataSource = $"finvia-m1-migration-{Guid.NewGuid():N}",
        Mode = SqliteOpenMode.Memory,
        Cache = SqliteCacheMode.Shared,
        ForeignKeys = true,
        Pooling = false,
    }.ToString();

    private static string HashFile(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(file));
    }

    private static async Task AssertCurrentSqliteSchemaAsync(string candidate, CancellationToken token)
    {
        await using var reference = new SqliteConnection(NewInMemoryConnectionString());
        await reference.OpenAsync(token);
        await using var services = CreateServices(PersistenceProvider.Sqlite, reference.ConnectionString);
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<FinviaDbContext>().Database.MigrateAsync(token);

        await using var restored = new SqliteConnection(candidate);
        await restored.OpenAsync(token);
        Assert.Equal(await ReadSchemaAsync(reference, token), await ReadSchemaAsync(restored, token));
        await using var check = restored.CreateCommand();
        check.CommandText = "PRAGMA integrity_check";
        Assert.Equal("ok", await check.ExecuteScalarAsync(token));
        check.CommandText = "PRAGMA foreign_key_check";
        await using var violations = await check.ExecuteReaderAsync(token);
        Assert.False(await violations.ReadAsync(token));
    }

    private static async Task<string[]> ReadSchemaAsync(SqliteConnection connection, CancellationToken token)
    {
        await using var query = connection.CreateCommand();
        query.CommandText = """
            SELECT type, name, tbl_name, coalesce(sql, '')
            FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%' AND name <> '__EFMigrationsLock'
            ORDER BY type, name;
            """;
        var definitions = new List<string>();
        await using var reader = await query.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            definitions.Add(string.Join('\n', reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
        }

        return definitions.ToArray();
    }

    private static ServiceProvider CreateServices(PersistenceProvider provider, string connectionString, IInterceptor? interceptor = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddFinviaPersistence(provider, connectionString);
        services.AddPlatformModule();
        services.AddSecurityModule();
        if (interceptor is not null)
        {
            services.AddDbContext<FinviaDbContext>(options => options.AddInterceptors(interceptor));
        }

        return services.BuildServiceProvider();
    }

    private sealed class NoConnections : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result) =>
            throw new InvalidOperationException("Offline SQL generation cannot open a connection.");

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Offline SQL generation cannot open a connection.");
    }
}
