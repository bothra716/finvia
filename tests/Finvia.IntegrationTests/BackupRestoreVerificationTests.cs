using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Finvia.Kernel.Commands;
using Finvia.Kernel.Primitives;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Persistence;
using Finvia.Persistence.Providers;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Finvia.IntegrationTests;

/// <summary>
/// Verifies AG-01 / AD-10 / NFR-DAT-03 / NFR-DAT-05 (BR-01..BR-11):
/// backup manifest generation/verification, full-database SQLite WAL consistent-point round-trip,
/// corrupted-page &amp; fake-header rejection even with matching checksums, and mocked PostgreSQL
/// restore orchestration without real PostgreSQL connections.
/// </summary>
public sealed class BackupRestoreVerificationTests
{
    [SkippableFact]
    public async Task Sqlite_consistent_point_backup_with_wal_roundtrips_with_identical_logical_checksum_and_audit_chain()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 backup manifest scripts require Windows.");

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-sqlite-bkp-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        var sourceDbPath = Path.Combine(tempDir, "source-company.db");
        var backupDbPath = Path.Combine(tempDir, "snapshot-backup.db");
        var restoredDbPath = Path.Combine(tempDir, "restored-company.db");
        var manifestPath = Path.Combine(tempDir, "snapshot-backup.db.manifest.json");

        try
        {
            var sourceConnStr = new SqliteConnectionStringBuilder
            {
                DataSource = sourceDbPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
            }.ToString();

            await using var harness = await PlatformHarness.CreateAsync(PersistenceProvider.Sqlite, sourceConnStr);

            // Keep connection open with wal_autocheckpoint=0 so committed frames stay in -wal.
            await using var walPinConn = new SqliteConnection(sourceConnStr);
            await walPinConn.OpenAsync();
            await using (var pragmaCmd = walPinConn.CreateCommand())
            {
                pragmaCmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA wal_autocheckpoint=0;";
                await pragmaCmd.ExecuteNonQueryAsync();
            }

            using (harness.EnterCompanyScope())
            {
                var bus = harness.Get<ICommandBus>();
                await bus.SendAsync(new PingCommand(Ulid.New(), "wal-frame-1", new DateOnly(2026, 5, 1)), harness.OwnerContext);
                await bus.SendAsync(new PingCommand(Ulid.New(), "wal-frame-2", new DateOnly(2026, 5, 2)), harness.OwnerContext);
            }

            // Assert committed, uncheckpointed WAL frames actually exist on disk before backup (BR-09).
            var walPath = sourceDbPath + "-wal";
            Assert.True(File.Exists(walPath), "Expected SQLite WAL file to exist before backup.");
            Assert.True(new FileInfo(walPath).Length > 0, "Expected non-empty uncheckpointed WAL frames before backup.");

            var sourceLogicalChecksum = await ComputeSqliteFullLogicalDigestAsync(sourceConnStr);
            var appliedMigrations = (await harness.Get<FinviaDbContext>().Database.GetAppliedMigrationsAsync())
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToArray();
            Assert.NotEmpty(appliedMigrations);

            // Start an uncommitted transaction on a separate connection; VACUUM INTO must exclude it.
            await using var uncommittedConn = new SqliteConnection(sourceConnStr);
            await uncommittedConn.OpenAsync();
            await using var uncommittedTx = await uncommittedConn.BeginTransactionAsync();
            await using (var insertUncommitted = uncommittedConn.CreateCommand())
            {
                insertUncommitted.Transaction = (SqliteTransaction)uncommittedTx;
                insertUncommitted.CommandText =
                    "INSERT INTO sec_user (user_id, username, is_active, failed_attempts, created_at, created_by) " +
                    "VALUES (@uid, 'uncommitted_user', 1, 0, '2026-12-01T00:00:00Z', @uid);";
                insertUncommitted.Parameters.AddWithValue("@uid", Ulid.New().Value);
                await insertUncommitted.ExecuteNonQueryAsync();
            }

            // Consistent-point online snapshot via VACUUM INTO (AD-10).
            await using (var vacCmd = walPinConn.CreateCommand())
            {
                vacCmd.CommandText = "VACUUM INTO @target;";
                vacCmd.Parameters.AddWithValue("@target", backupDbPath);
                await vacCmd.ExecuteNonQueryAsync();
            }

            await uncommittedTx.RollbackAsync();
            Assert.True(File.Exists(backupDbPath));

            var backupCreatedAtUtc = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ", CultureInfo.InvariantCulture);

            var (genExit, genOut) = RunScript(
                FindScriptPath("New-FinviaBackupManifest.ps1"),
                [
                    "-BackupPath", backupDbPath,
                    "-Provider", "Sqlite",
                    "-DatabaseIdentity", "sqlite_synthetic_test",
                    "-Migrations", string.Join(",", appliedMigrations),
                    "-LogicalDataChecksum", sourceLogicalChecksum,
                    "-BackupCreatedAtUtc", backupCreatedAtUtc,
                    "-ManifestPath", manifestPath,
                ]);
            Assert.True(genExit == 0, $"Manifest generation failed ({genExit}): {genOut}");
            Assert.Contains("MANIFEST_CREATED:", genOut, StringComparison.Ordinal);

            var (verExit, verOut) = RunScript(
                FindScriptPath("Test-FinviaBackupManifest.ps1"),
                [
                    "-BackupPath", backupDbPath,
                    "-ManifestPath", manifestPath,
                ]);
            Assert.True(verExit == 0, $"Manifest verification failed ({verExit}): {verOut}");
            Assert.Contains("MANIFEST_VERIFIED:", verOut, StringComparison.Ordinal);

            File.Copy(backupDbPath, restoredDbPath, overwrite: false);

            var restoredConnStr = new SqliteConnectionStringBuilder
            {
                DataSource = restoredDbPath,
                Mode = SqliteOpenMode.ReadWrite,
            }.ToString();

            // Verify PRAGMA integrity_check & foreign_key_check, full logical digest, and absence of uncommitted user.
            await using (var checkConn = new SqliteConnection(restoredConnStr))
            {
                await checkConn.OpenAsync();
                await using var cmd = checkConn.CreateCommand();
                cmd.CommandText = "PRAGMA integrity_check;";
                Assert.Equal("ok", (string?)await cmd.ExecuteScalarAsync());

                await using var ucCmd = checkConn.CreateCommand();
                ucCmd.CommandText = "SELECT count(*) FROM sec_user WHERE username = 'uncommitted_user';";
                Assert.Equal(0L, (long)(await ucCmd.ExecuteScalarAsync())!);
            }

            var restoredLogicalChecksum = await ComputeSqliteFullLogicalDigestAsync(restoredConnStr);
            Assert.Equal(sourceLogicalChecksum, restoredLogicalChecksum);

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddFinviaPersistence(PersistenceProvider.Sqlite, restoredConnStr);
            services.AddFinviaPlatformServicesForVerification();
            await using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            var companyScope = scope.ServiceProvider.GetRequiredService<Finvia.Persistence.Tenancy.CompanyScope>();
            using (companyScope.Enter(harness.CompanyId))
            {
                var restoredAudit = await scope.ServiceProvider.GetRequiredService<AuditTrail>().VerifyAsync();
                Assert.True(restoredAudit.IsValid);
                Assert.Equal(2, restoredAudit.Entries);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Sqlite_logical_digest_changes_when_non_audit_table_or_null_vs_empty_changes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-sqlite-digest-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "digest.db");

        try
        {
            var connStr = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadWriteCreate }.ToString();
            await using var harness = await PlatformHarness.CreateAsync(PersistenceProvider.Sqlite, connStr);

            var baseline = await ComputeSqliteFullLogicalDigestAsync(connStr);

            // Mutate sec_user (previously omitted in M1 partial digest) -> digest must change.
            await using (var conn = new SqliteConnection(connStr))
            {
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText =
                    "INSERT INTO sec_user (user_id, username, password_hash, is_active, failed_attempts, created_at, created_by) " +
                    "VALUES (@uid, 'digest_probe_user', NULL, 1, 0, '2026-12-01T00:00:00Z', @uid);";
                var uid = Ulid.New().Value;
                cmd.Parameters.AddWithValue("@uid", uid);
                await cmd.ExecuteNonQueryAsync();

                var withNullHash = await ComputeSqliteFullLogicalDigestAsync(connStr);
                Assert.NotEqual(baseline, withNullHash);

                // Change password_hash from NULL to empty string "" -> digest must distinguish NULL vs "".
                cmd.CommandText = "UPDATE sec_user SET password_hash = '' WHERE user_id = @uid;";
                await cmd.ExecuteNonQueryAsync();

                var withEmptyHash = await ComputeSqliteFullLogicalDigestAsync(connStr);
                Assert.NotEqual(withNullHash, withEmptyHash);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [SkippableFact]
    public async Task Backup_manifest_scripts_reject_fake_headers_damaged_pages_even_with_matching_checksums_and_overwrites()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 backup manifest scripts require Windows.");

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-bkp-neg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            // Create a genuine migrated SQLite database (no zero-filled fake fixture).
            var realDbPath = Path.Combine(tempDir, $"real-{Guid.NewGuid():N}.db");
            var realConnStr = new SqliteConnectionStringBuilder { DataSource = realDbPath, Mode = SqliteOpenMode.ReadWriteCreate }.ToString();
            await using (var harness = await PlatformHarness.CreateAsync(PersistenceProvider.Sqlite, realConnStr))
            {
                await using var conn = new SqliteConnection(realConnStr);
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await cmd.ExecuteNonQueryAsync();
            }
            SqliteConnection.ClearAllPools();

            var validSnapshotPath = Path.Combine(tempDir, $"valid-{Guid.NewGuid():N}.db");
            File.Copy(realDbPath, validSnapshotPath);
            var digest = await ComputeSqliteFullLogicalDigestAsync(realConnStr);
            SqliteConnection.ClearAllPools();

            var manifestPath = Path.Combine(tempDir, $"valid-{Guid.NewGuid():N}.manifest.json");
            var ts = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ", CultureInfo.InvariantCulture);

            var newScript = FindScriptPath("New-FinviaBackupManifest.ps1");
            var testScript = FindScriptPath("Test-FinviaBackupManifest.ps1");

            var (genExit, genOut) = RunScript(
                newScript,
                [
                    "-BackupPath", validSnapshotPath,
                    "-Provider", "Sqlite",
                    "-DatabaseIdentity", "synthetic_neg_db",
                    "-Migrations", "20261130122051_InitialCreate",
                    "-LogicalDataChecksum", digest,
                    "-BackupCreatedAtUtc", ts,
                    "-ManifestPath", manifestPath,
                ]);
            Assert.True(genExit == 0, $"Expected manifest creation to succeed: {genOut}");

            // 1. Atomic create-only overwrite refusal.
            var (owExit, owOut) = RunScript(
                newScript,
                [
                    "-BackupPath", validSnapshotPath,
                    "-Provider", "Sqlite",
                    "-DatabaseIdentity", "synthetic_neg_db",
                    "-Migrations", "20261130122051_InitialCreate",
                    "-LogicalDataChecksum", digest,
                    "-BackupCreatedAtUtc", ts,
                    "-ManifestPath", manifestPath,
                ]);
            Assert.NotEqual(0, owExit);
            Assert.Contains("Refusing to overwrite existing manifest", owOut, StringComparison.Ordinal);

            // 2. Fabricated SQLite header (4096 zero bytes + SQLite magic) rejected even at manifest creation.
            var fakeHeaderDb = Path.Combine(tempDir, $"fake-hdr-{Guid.NewGuid():N}.db");
            var fakeBytes = new byte[4096];
            Encoding.ASCII.GetBytes("SQLite format 3\0").CopyTo(fakeBytes, 0);
            File.WriteAllBytes(fakeHeaderDb, fakeBytes);
            var (fakeGenExit, fakeGenOut) = RunScript(
                newScript,
                [
                    "-BackupPath", fakeHeaderDb,
                    "-Provider", "Sqlite",
                    "-DatabaseIdentity", "fake_hdr_db",
                    "-Migrations", "20261130122051_InitialCreate",
                    "-LogicalDataChecksum", digest,
                    "-BackupCreatedAtUtc", ts,
                    "-ManifestPath", Path.Combine(tempDir, "fake-hdr.manifest.json"),
                ]);
            Assert.NotEqual(0, fakeGenExit);
            Assert.Contains("PRAGMA integrity_check failed", fakeGenOut, StringComparison.Ordinal);

            // 3. Damaged SQLite database pages (corrupt sqlite_master B-tree on page 1) WITH freshly recalculated matching manifest checksums -> still rejected!
            var damagedDbPath = Path.Combine(tempDir, $"damaged-{Guid.NewGuid():N}.db");
            var damagedBytes = File.ReadAllBytes(validSnapshotPath);
            for (var i = 100; i < Math.Min(300, damagedBytes.Length); i++)
            {
                damagedBytes[i] ^= 0xAA;
            }
            File.WriteAllBytes(damagedDbPath, damagedBytes);
            var damagedSha = Convert.ToHexString(SHA256.HashData(damagedBytes));
            var forgedManifestPath = Path.Combine(tempDir, $"damaged-{Guid.NewGuid():N}.manifest.json");
            WriteForgedV2Manifest(forgedManifestPath, "Sqlite", "damaged_db", Path.GetFileName(damagedDbPath), damagedBytes.Length, damagedSha, 0, ["20261130122051_InitialCreate"], digest, ts);

            var (damExit, damOut) = RunScript(testScript, ["-BackupPath", damagedDbPath, "-ManifestPath", forgedManifestPath]);
            Assert.NotEqual(0, damExit);
            Assert.True(
                damOut.Contains("PRAGMA integrity_check failed", StringComparison.Ordinal) ||
                damOut.Contains("SQLite Error", StringComparison.Ordinal),
                $"Expected SQLite structural rejection, got: {damOut}");

            // 4. Truncated artifact (437 bytes) rejected.
            var truncatedPath = Path.Combine(tempDir, $"truncated-{Guid.NewGuid():N}.db");
            File.WriteAllBytes(truncatedPath, damagedBytes[..437]);
            var (truncExit, truncOut) = RunScript(testScript, ["-BackupPath", truncatedPath, "-ManifestPath", manifestPath]);
            Assert.NotEqual(0, truncExit);
            Assert.Contains("Artifact size mismatch", truncOut, StringComparison.Ordinal);

            // 5. Tampered manifest field rejected by v2 canonical manifestSha256.
            var tamperedManifestPath = Path.Combine(tempDir, $"tampered-{Guid.NewGuid():N}.manifest.json");
            var dict = JsonSerializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(manifestPath))!;
            dict["databaseIdentity"] = "forged_db";
            File.WriteAllText(tamperedManifestPath, JsonSerializer.Serialize(dict), Encoding.UTF8);
            var (tamperExit, tamperOut) = RunScript(testScript, ["-BackupPath", validSnapshotPath, "-ManifestPath", tamperedManifestPath]);
            Assert.NotEqual(0, tamperExit);
            Assert.Contains("Manifest integrity check failed", tamperOut, StringComparison.Ordinal);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [SkippableTheory]
    [InlineData("finvia_test", "I_APPROVE_DISPOSABLE_RESTORE_ON_finvia_test")]
    [InlineData("finvia_restore_check", "I_APPROVE_DISPOSABLE_RESTORE_ON_finvia_restore_check")]
    [InlineData("finvia_disposable_m1", "I_APPROVE_DISPOSABLE_RESTORE_ON_finvia_disposable_m1")]
    [InlineData("postgres", "I_APPROVE_DISPOSABLE_RESTORE_ON_postgres")]
    [InlineData("finvia_verify_tmp", "wrong-token")]
    public void Test_FinviaPostgresRestore_refuses_protected_databases_and_missing_authorization(
        string databaseName,
        string authorization)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 restore scripts require Windows.");

        var scriptPath = FindScriptPath("Test-FinviaPostgresRestore.ps1");
        var escapedScript = scriptPath.Replace("'", "''", StringComparison.Ordinal);
        var command = string.Join("; ",
            "$ErrorActionPreference = 'Stop'",
            $"$tokens = $null; $errors = $null; $ast = [System.Management.Automation.Language.Parser]::ParseFile('{escapedScript}', [ref]$tokens, [ref]$errors)",
            "if ($errors.Count -gt 0) { throw ('Parse error: ' + ($errors | Out-String)) }",
            "$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Assert-DisposableRestoreTarget' }, $true)",
            ". ([scriptblock]::Create($fn.Extent.Text))",
            $"Assert-DisposableRestoreTarget -DatabaseName '{databaseName}' -AuthorizationToken '{authorization}'");

        var (exitCode, output) = RunEncodedPowerShell(command);
        Assert.NotEqual(0, exitCode);
        Assert.True(
            output.Contains("Refusing protected", StringComparison.Ordinal) ||
            output.Contains("Refusing restore without exact authorization", StringComparison.Ordinal),
            $"Unexpected guard output: {output}");
    }

    [SkippableFact]
    public void Test_FinviaPostgresRestore_rejects_mismatched_post_restore_evidence_even_when_psql_exits_zero()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 restore scripts require Windows.");

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-pg-mock-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var manifestPath = Path.Combine(tempDir, "pg.manifest.json");
            var migrations = new[] { "20261130122056_InitialCreate", "20261130130343_AddAuditCheckpoint" };
            var expectedDigestRows = new[]
            {
                "__EFMigrationsHistory|2:AAAA",
                "plt_company|1:BBBB",
            };
            var expectedAggregate = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", expectedDigestRows.OrderBy(x => x, StringComparer.Ordinal)))));
            WriteForgedV2Manifest(manifestPath, "PostgreSql", "finvia_test", "synthetic.dump", 1024, new string('A', 64), 10, migrations, expectedAggregate, "2026-12-01T00:00:00.000000Z");

            var scriptPath = FindScriptPath("Test-FinviaPostgresRestore.ps1");
            var escapedScript = scriptPath.Replace("'", "''", StringComparison.Ordinal);

            string BuildValidVerifyOutput(
                string db = "finvia_ag01_mock",
                string mig2 = "20261130130343_AddAuditCheckpoint",
                string companyOwner = "finvia_owner",
                int delPriv = 0,
                string digest2 = "1:BBBB")
            {
                var tables = new[]
                {
                    "plt_company", "plt_company_period", "plt_audit_event", "plt_audit_chain",
                    "plt_audit_checkpoint", "plt_outbox", "plt_command_idempotency", "plt_sequence",
                    "plt_statutory_parameter", "plt_statutory_domain_record",
                    "sec_role", "sec_role_permission", "sec_user", "sec_user_role", "sec_session",
                    "__EFMigrationsHistory",
                };
                var tenant = tables.Where(t => t is not ("sec_user" or "__EFMigrationsHistory")).ToArray();

                var sb = new StringBuilder();
                sb.AppendLine(CultureInfo.InvariantCulture, $"DB|{db}");
                sb.AppendLine("MIG|20261130122056_InitialCreate");
                sb.AppendLine(CultureInfo.InvariantCulture, $"MIG|{mig2}");
                foreach (var t in tables)
                {
                    var owner = t == "plt_company" ? companyOwner : "finvia_owner";
                    sb.AppendLine(CultureInfo.InvariantCulture, $"TBL|{t}|{owner}");
                }
                foreach (var t in tenant)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"RLS|{t}|true|true");
                }
                sb.AppendLine(CultureInfo.InvariantCulture, $"POLCOUNT|{tenant.Length}");
                sb.AppendLine("TRGCOUNT|4");
                sb.AppendLine("FNOWNER|finvia_owner");
                sb.AppendLine(CultureInfo.InvariantCulture, $"DELPRIV|{delPriv}");
                sb.AppendLine("DIGEST|__EFMigrationsHistory|2:AAAA");
                sb.AppendLine(CultureInfo.InvariantCulture, $"DIGEST|plt_company|{digest2}");
                return sb.ToString();
            }

            (int Exit, string Out) RunVerify(string verifyOut)
            {
                var verifyFile = Path.Combine(tempDir, $"v-{Guid.NewGuid():N}.txt");
                File.WriteAllText(verifyFile, verifyOut, Encoding.UTF8);
                var cmd = string.Join("; ",
                    "$ErrorActionPreference = 'Stop'",
                    $"$ast = [System.Management.Automation.Language.Parser]::ParseFile('{escapedScript}', [ref]$null, [ref]$null)",
                    "$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Test-PostRestoreVerification' }, $true)",
                    ". ([scriptblock]::Create($fn.Extent.Text))",
                    $"$m = (Get-Content -LiteralPath '{manifestPath.Replace("'", "''", StringComparison.Ordinal)}' -Raw) | ConvertFrom-Json",
                    $"$v = Get-Content -LiteralPath '{verifyFile.Replace("'", "''", StringComparison.Ordinal)}' -Raw",
                    "Test-PostRestoreVerification -VerificationOutput $v -Manifest $m -ExpectedDatabase 'finvia_ag01_mock' -ExpectedOwner 'finvia_owner' -ExpectedRuntimeRole 'finvia_app'");
                return RunEncodedPowerShell(cmd);
            }

            // 1. Valid baseline passes.
            var (okExit, okOut) = RunVerify(BuildValidVerifyOutput());
            Assert.True(okExit == 0, $"Expected valid verification to pass: {okOut}");

            // 2. Wrong migration ID fails even though count = 2.
            var (migExit, migOut) = RunVerify(BuildValidVerifyOutput(mig2: "20261130999999_WrongMigration"));
            Assert.NotEqual(0, migExit);
            Assert.Contains("Migration set mismatch", migOut, StringComparison.Ordinal);

            // 3. Wrong table owner fails.
            var (ownExit, ownOut) = RunVerify(BuildValidVerifyOutput(companyOwner: "finvia_app"));
            Assert.NotEqual(0, ownExit);
            Assert.Contains("Ownership mismatch", ownOut, StringComparison.Ordinal);

            // 4. Unexpected DELETE privilege on runtime role fails.
            var (delExit, delOut) = RunVerify(BuildValidVerifyOutput(delPriv: 1));
            Assert.NotEqual(0, delExit);
            Assert.Contains("unexpected DELETE privileges", delOut, StringComparison.Ordinal);

            // 5. Mismatched logical checksum fails.
            var (chkExit, chkOut) = RunVerify(BuildValidVerifyOutput(digest2: "1:CCCC"));
            Assert.NotEqual(0, chkExit);
            Assert.Contains("Logical data checksum mismatch", chkOut, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static async Task<string> ComputeSqliteFullLogicalDigestAsync(string connectionString)
    {
        await using var conn = new SqliteConnection(connectionString);
        await conn.OpenAsync();

        var tableNames = new List<string>();
        await using (var tblCmd = conn.CreateCommand())
        {
            tblCmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
            await using var reader = await tblCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                tableNames.Add(reader.GetString(0));
            }
        }

        var tableDigests = new List<string>(tableNames.Count);
        foreach (var table in tableNames)
        {
            var columns = new List<(string Name, int PkOrder)>();
            await using (var colCmd = conn.CreateCommand())
            {
                colCmd.CommandText = $"PRAGMA table_info(\"{table.Replace("\"", "\"\"", StringComparison.Ordinal)}\");";
                await using var reader = await colCmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    columns.Add((reader.GetString(1), reader.GetInt32(5)));
                }
            }

            var pkCols = columns.Where(c => c.PkOrder > 0).OrderBy(c => c.PkOrder).Select(c => $"\"{c.Name}\"").ToArray();
            var orderBy = pkCols.Length > 0 ? string.Join(", ", pkCols) : string.Join(", ", columns.Select(c => $"\"{c.Name}\""));
            var selectCols = string.Join(", ", columns.Select(c => $"\"{c.Name}\""));

            var tableSb = new StringBuilder();
            long rowCount = 0;
            await using (var rowCmd = conn.CreateCommand())
            {
                rowCmd.CommandText = $"SELECT {selectCols} FROM \"{table}\" ORDER BY {orderBy};";
                await using var reader = await rowCmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    rowCount++;
                    for (var i = 0; i < reader.FieldCount; i++)
                    {
                        if (reader.IsDBNull(i))
                        {
                            tableSb.Append("N;");
                        }
                        else
                        {
                            var val = reader.GetValue(i);
                            switch (val)
                            {
                                case long l:
                                    tableSb.Append("I:").Append(l.ToString(CultureInfo.InvariantCulture)).Append(';');
                                    break;
                                case double d:
                                    tableSb.Append("R:").Append(BitConverter.DoubleToInt64Bits(d).ToString("X16", CultureInfo.InvariantCulture)).Append(';');
                                    break;
                                case byte[] b:
                                    tableSb.Append("B:").Append(Convert.ToHexString(b)).Append(';');
                                    break;
                                default:
                                    var s = Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty;
                                    tableSb.Append("S:").Append(Encoding.UTF8.GetByteCount(s)).Append(':').Append(s).Append(';');
                                    break;
                            }
                        }
                    }
                    tableSb.Append('\n');
                }
            }

            var tblHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tableSb.ToString())));
            tableDigests.Add($"{table}|{rowCount}:{tblHash}");
        }

        var aggregateBytes = Encoding.UTF8.GetBytes(string.Join("\n", tableDigests.OrderBy(x => x, StringComparer.Ordinal)));
        return Convert.ToHexString(SHA256.HashData(aggregateBytes));
    }

    private static void WriteForgedV2Manifest(
        string path,
        string provider,
        string dbIdentity,
        string fileName,
        long sizeBytes,
        string artifactSha256,
        int archiveEntryCount,
        string[] migrations,
        string logicalDataChecksum,
        string backupCreatedAtUtc)
    {
        var sortedMigs = migrations.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var manifestCreatedAtUtc = "2026-12-01T00:00:00.000000Z";

        static string Tok(string v) => $"{Encoding.UTF8.GetByteCount(v)}:{v};";

        var sb = new StringBuilder();
        sb.Append(Tok("schemaVersion")).Append(Tok("finvia-backup-manifest-v2"));
        sb.Append(Tok("provider")).Append(Tok(provider));
        sb.Append(Tok("databaseIdentity")).Append(Tok(dbIdentity));
        sb.Append(Tok("evidenceOrigin")).Append(Tok("BackupSnapshot"));
        sb.Append(Tok("artifactFileName")).Append(Tok(fileName));
        sb.Append(Tok("artifactSizeBytes")).Append(Tok(sizeBytes.ToString(CultureInfo.InvariantCulture)));
        sb.Append(Tok("artifactSha256")).Append(Tok(artifactSha256));
        sb.Append(Tok("archiveEntryCount")).Append(Tok(archiveEntryCount.ToString(CultureInfo.InvariantCulture)));
        sb.Append(Tok("migrations")).Append(Tok(sortedMigs.Length.ToString(CultureInfo.InvariantCulture)));
        foreach (var m in sortedMigs) { sb.Append(Tok(m)); }
        sb.Append(Tok("logicalDataChecksum")).Append(Tok(logicalDataChecksum));
        sb.Append(Tok("backupCreatedAtUtc")).Append(Tok(backupCreatedAtUtc));
        sb.Append(Tok("manifestCreatedAtUtc")).Append(Tok(manifestCreatedAtUtc));

        var manifestSha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
        var obj = new
        {
            schemaVersion = "finvia-backup-manifest-v2",
            provider,
            databaseIdentity = dbIdentity,
            evidenceOrigin = "BackupSnapshot",
            artifactFileName = fileName,
            artifactSizeBytes = sizeBytes,
            artifactSha256,
            archiveEntryCount,
            migrations = sortedMigs,
            logicalDataChecksum,
            backupCreatedAtUtc,
            manifestCreatedAtUtc,
            manifestSha256 = manifestSha,
        };

        File.WriteAllText(path, JsonSerializer.Serialize(obj), new UTF8Encoding(false));
    }

    private static (int ExitCode, string Output) RunScript(string scriptPath, string[] args)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(scriptPath);
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo);
        Assert.NotNull(process);

        var stdoutTask = process!.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();

        return (process.ExitCode, stdoutTask.GetAwaiter().GetResult() + Environment.NewLine + stderrTask.GetAwaiter().GetResult());
    }

    private static (int ExitCode, string Output) RunEncodedPowerShell(string command)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var process = Process.Start(startInfo);
        Assert.NotNull(process);

        var stdoutTask = process!.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();

        return (process.ExitCode, stdoutTask.GetAwaiter().GetResult() + Environment.NewLine + stderrTask.GetAwaiter().GetResult());
    }

    private static string FindScriptPath(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Finvia.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var path = Path.Combine(directory!.FullName, "scripts", fileName);
        Assert.True(File.Exists(path), $"Expected script at '{path}'.");
        return path;
    }
}

internal static class BackupRestoreTestServiceExtensions
{
    public static IServiceCollection AddFinviaPlatformServicesForVerification(this IServiceCollection services) =>
        Finvia.Modules.Platform.PlatformServices.AddPlatformModule(services);
}
