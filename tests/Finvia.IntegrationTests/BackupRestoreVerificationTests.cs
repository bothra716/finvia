using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    private static readonly string[] HistoricalThreeMigrations =
    [
        "20261130122056_InitialCreate",
        "20261130130343_AddAuditCheckpoint",
        "20261130134050_AddStatutoryParameterRangeChecks",
    ];
    private static readonly string[] CurrentFiveMigrations =
    [
        "20261130122056_InitialCreate",
        "20261130130343_AddAuditCheckpoint",
        "20261130134050_AddStatutoryParameterRangeChecks",
        "20261201131502_AddSessionFamilyId",
        "20261201134444_AddCommandIdempotencyRequestHash",
    ];
    private static readonly string[] WrongMigrationIds =
    [
        "20261130122056_InitialCreate",
        "20261130130343_AddAuditCheckpoint",
        "20261130999999_WrongMigration",
    ];
    private static readonly string[] UnsupportedTwoMigrations = ["20261130122056_InitialCreate", "20261130130343_AddAuditCheckpoint"];
    private static readonly string[] PolicyRolesFinviaApp = ["finvia_app"];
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

            // Hold a read snapshot before the WAL writes so PASSIVE checkpoint cannot advance past it.
            await using var walReadHoldConn = new SqliteConnection(sourceConnStr);
            await walReadHoldConn.OpenAsync();
            await using (var holdCmd = walReadHoldConn.CreateCommand())
            {
                holdCmd.CommandText = "BEGIN DEFERRED; SELECT COUNT(*) FROM plt_company;";
                await holdCmd.ExecuteScalarAsync();
            }

            using (harness.EnterCompanyScope())
            {
                var bus = harness.Get<ICommandBus>();
                await bus.SendAsync(new PingCommand(Ulid.New(), "wal-frame-1", new DateOnly(2026, 5, 1)), harness.OwnerContext);
                await bus.SendAsync(new PingCommand(Ulid.New(), "wal-frame-2", new DateOnly(2026, 5, 2)), harness.OwnerContext);
            }

            // Assert committed, uncheckpointed WAL frames actually exist on disk and are blocked from checkpointing (BR-09).
            var walPath = sourceDbPath + "-wal";
            Assert.True(File.Exists(walPath), "Expected SQLite WAL file to exist before backup.");
            Assert.True(new FileInfo(walPath).Length > 0, "Expected non-empty uncheckpointed WAL frames before backup.");
            await using (var walStateCmd = walPinConn.CreateCommand())
            {
                walStateCmd.CommandText = "PRAGMA wal_checkpoint(PASSIVE);";
                await using var walReader = await walStateCmd.ExecuteReaderAsync();
                Assert.True(await walReader.ReadAsync());
                var walLogFrames = walReader.GetInt32(1);
                var walCheckpointedFrames = walReader.GetInt32(2);
                Assert.True(walLogFrames > 0, $"Expected uncheckpointed WAL frames > 0, got {walLogFrames}.");
                Assert.True(walCheckpointedFrames < walLogFrames,
                    $"Expected uncheckpointed WAL frames (log={walLogFrames}, checkpointed={walCheckpointedFrames}).");
            }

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
    [InlineData("finvia_ag01_verify_20261202", "I_APPROVE_DISPOSABLE_RESTORE_ON_finvia_ag01_verify_20261202")]
    [InlineData("postgres", "I_APPROVE_DISPOSABLE_RESTORE_ON_postgres")]
    [InlineData("finvia_wrong_prefix", "I_APPROVE_DISPOSABLE_RESTORE_ON_finvia_wrong_prefix")]
    [InlineData("finvia_ag01_verify_tmp", "wrong-token")]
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
            output.Contains("must match '^finvia_ag01_verify", StringComparison.Ordinal) ||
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
            var migrations = HistoricalThreeMigrations;
            var (baseSourceJson, baseAggregate) = BuildValidPostgresEvidenceJson(
                db: "finvia_restore_check",
                owner: "finvia_test",
                migrations: migrations,
                evidenceOrigin: "PreservedSourcePostHoc");
            WriteForgedV2Manifest(manifestPath, "PostgreSql", "finvia_restore_check", "synthetic.dump", 1024, new string('A', 64), 10, migrations, baseAggregate, "2026-12-01T00:00:00.000000Z", "PreservedSourcePostHoc");

            var sourceEvidencePath = Path.Combine(tempDir, "source-evidence.json");
            File.WriteAllText(sourceEvidencePath, baseSourceJson, Encoding.UTF8);

            var evidenceScriptPath = FindScriptPath("Get-FinviaPostgresBackupEvidence.ps1").Replace("'", "''", StringComparison.Ordinal);
            var restoreScriptPath = FindScriptPath("Test-FinviaPostgresRestore.ps1").Replace("'", "''", StringComparison.Ordinal);

            (int Exit, string Out) RunVerify(string restoredJson)
            {
                var verifyFile = Path.Combine(tempDir, $"v-{Guid.NewGuid():N}.json");
                File.WriteAllText(verifyFile, restoredJson, Encoding.UTF8);
                var cmd = string.Join("; ",
                    "$ErrorActionPreference = 'Stop'",
                    $"$evAst = [System.Management.Automation.Language.Parser]::ParseFile('{evidenceScriptPath}', [ref]$null, [ref]$null)",
                    $". (Join-Path (Split-Path -Parent '{evidenceScriptPath}') 'FinviaPostgresM1Isolation.ps1')",
                    "$fn = $evAst.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Get-Sha256HexFromString' }, $true); . ([scriptblock]::Create($fn.Extent.Text))",
                    $"$rsAst = [System.Management.Automation.Language.Parser]::ParseFile('{restoreScriptPath}', [ref]$null, [ref]$null)",
                    "foreach ($fnName in @('ConvertTo-CanonicalMetadataJson', 'Get-BytesSha256Hex', 'Assert-EvidenceFields', 'Assert-EvidenceRecords', 'Assert-EvidenceStrings', 'Assert-PostgresAclEvidence', 'Assert-RoleMembershipEvidence', 'Assert-PostgresSecurityEvidence', 'Assert-SeparatedEvidenceCoverage', 'Assert-PostgresRestoreEvidence', 'Assert-AclGrantableBoolean', 'Resolve-ObjectAclTuples', 'Test-NormalizedAclEquality', 'Test-SupportedMigrationProfile', 'Test-DigestInventory', 'Test-SecurityMetadataMatch', 'Test-DatabaseAndRoleSecurityInvariants', 'Test-PostRestoreVerification')) { $fn = $rsAst.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $fnName }, $true); . ([scriptblock]::Create($fn.Extent.Text)) }",
                    $"$m = (Get-Content -LiteralPath '{manifestPath.Replace("'", "''", StringComparison.Ordinal)}' -Raw) | ConvertFrom-Json",
                    $"$src = (Get-Content -LiteralPath '{sourceEvidencePath.Replace("'", "''", StringComparison.Ordinal)}' -Raw) | ConvertFrom-Json",
                    $"$rst = (Get-Content -LiteralPath '{verifyFile.Replace("'", "''", StringComparison.Ordinal)}' -Raw) | ConvertFrom-Json",
                    "Test-PostRestoreVerification -RestoredEvidence $rst -SourceEvidence $src -Manifest $m -ExpectedDatabase 'finvia_ag01_verify_mock' -ExpectedRuntimeRole 'finvia_app'");
                return RunEncodedPowerShell(cmd);
            }

            // 1. Valid 16-table baseline passes (including historical finvia_test owner & PostRestoreVerification origin).
            var (validJson, _) = BuildValidPostgresEvidenceJson(db: "finvia_ag01_verify_mock", owner: "finvia_test", migrations: migrations, evidenceOrigin: "PostRestoreVerification");
            var (okExit, okOut) = RunVerify(validJson);
            Assert.True(okExit == 0, $"Expected valid verification to pass: {okOut}");

            // 1a. Restored evidence claiming BackupSnapshot provenance is rejected.
            var (badRestOriginJson, _) = BuildValidPostgresEvidenceJson(db: "finvia_ag01_verify_mock", owner: "finvia_test", migrations: migrations, evidenceOrigin: "BackupSnapshot");
            var (broExit, broOut) = RunVerify(badRestOriginJson);
            Assert.NotEqual(0, broExit);
            Assert.Contains("Restored evidence origin must be 'PostRestoreVerification'", broOut, StringComparison.Ordinal);

            // 1b. Database owner mismatch fails.
            var (dbOwnJson, _) = BuildValidPostgresEvidenceJson(db: "finvia_ag01_verify_mock", owner: "finvia_test", migrations: migrations, evidenceOrigin: "PostRestoreVerification", databaseOwnerOverride: "postgres");
            var (dbOwnExit, dbOwnOut) = RunVerify(dbOwnJson);
            Assert.NotEqual(0, dbOwnExit);
            Assert.Contains("Database owner mismatch", dbOwnOut, StringComparison.Ordinal);

            // 2. Unsupported migration profile fails.
            var (wrongMigJson, _) = BuildValidPostgresEvidenceJson(db: "finvia_ag01_verify_mock", owner: "finvia_test", migrations: WrongMigrationIds, evidenceOrigin: "PostRestoreVerification");
            var (migExit, migOut) = RunVerify(wrongMigJson);
            Assert.NotEqual(0, migExit);
            Assert.Contains("unsupported migration profile", migOut, StringComparison.Ordinal);

            // 3. Missing table digest (15 instead of 16) fails.
            var (missingDigestJson, _) = BuildValidPostgresEvidenceJson(db: "finvia_ag01_verify_mock", owner: "finvia_test", migrations: migrations, evidenceOrigin: "PostRestoreVerification", dropTableDigest: "plt_company");
            var (missExit, missOut) = RunVerify(missingDigestJson);
            Assert.NotEqual(0, missExit);
            Assert.Contains("table digest count mismatch", missOut, StringComparison.Ordinal);

            // 4. Duplicate table digest fails.
            var (dupDigestJson, _) = BuildValidPostgresEvidenceJson(db: "finvia_ag01_verify_mock", owner: "finvia_test", migrations: migrations, evidenceOrigin: "PostRestoreVerification", duplicateTableDigest: "plt_company");
            var (dupExit, dupOut) = RunVerify(dupDigestJson);
            Assert.NotEqual(0, dupExit);
            Assert.Contains("duplicate digest record", dupOut, StringComparison.Ordinal);

            // 5. Extra/unknown table digest fails.
            var (extraDigestJson, _) = BuildValidPostgresEvidenceJson(db: "finvia_ag01_verify_mock", owner: "finvia_test", migrations: migrations, evidenceOrigin: "PostRestoreVerification", replaceTableName: ("plt_company", "unexpected_table"));
            var (extExit, extOut) = RunVerify(extraDigestJson);
            Assert.NotEqual(0, extExit);
            Assert.Contains("table digest inventory mismatch", extOut, StringComparison.Ordinal);

            // 6. Malformed SHA-256 digest fails.
            var (badShaJson, _) = BuildValidPostgresEvidenceJson(db: "finvia_ag01_verify_mock", owner: "finvia_test", migrations: migrations, evidenceOrigin: "PostRestoreVerification", overrideTableSha: ("plt_company", "not-a-hex-sha"));
            var (shaExit, shaOut) = RunVerify(badShaJson);
            Assert.NotEqual(0, shaExit);
            Assert.Contains("malformed SHA-256", shaOut, StringComparison.Ordinal);

            // 7. Wrong table owner fails.
            var (ownJson, _) = BuildValidPostgresEvidenceJson(db: "finvia_ag01_verify_mock", owner: "finvia_test", migrations: migrations, evidenceOrigin: "PostRestoreVerification", companyOwnerOverride: "finvia_app");
            var (ownExit, ownOut) = RunVerify(ownJson);
            Assert.NotEqual(0, ownExit);
            Assert.Contains("Table owner mismatch", ownOut, StringComparison.Ordinal);

            // 8. Unexpected DELETE privilege on runtime role fails.
            var (delJson, _) = BuildValidPostgresEvidenceJson(db: "finvia_ag01_verify_mock", owner: "finvia_test", migrations: migrations, evidenceOrigin: "PostRestoreVerification", extraRuntimeTableTuple: ("plt_company", "DELETE"));
            var (delExit, delOut) = RunVerify(delJson);
            Assert.NotEqual(0, delExit);
            Assert.Contains("unexpected DELETE privilege", delOut, StringComparison.Ordinal);

            // 9. Column ACL mismatch fails.
            var (colAclJson, _) = BuildValidPostgresEvidenceJson(db: "finvia_ag01_verify_mock", owner: "finvia_test", migrations: migrations, evidenceOrigin: "PostRestoreVerification", extraColumnAcl: true);
            var (colExit, colOut) = RunVerify(colAclJson);
            Assert.NotEqual(0, colExit);
            Assert.Contains("Column ACL mismatch", colOut, StringComparison.Ordinal);

            // 10. RLS policy definition mismatch fails.
            var (polJson, _) = BuildValidPostgresEvidenceJson(db: "finvia_ag01_verify_mock", owner: "finvia_test", migrations: migrations, evidenceOrigin: "PostRestoreVerification", policyQualOverride: "(company_id = 'tampered'::text)");
            var (polExit, polOut) = RunVerify(polJson);
            Assert.NotEqual(0, polExit);
            Assert.Contains("RLS policy definitions mismatch", polOut, StringComparison.Ordinal);

            // 11. Trigger definition mismatch fails.
            var (trgJson, _) = BuildValidPostgresEvidenceJson(db: "finvia_ag01_verify_mock", owner: "finvia_test", migrations: migrations, evidenceOrigin: "PostRestoreVerification", triggerDefOverride: "TAMPERED TRIGGER");
            var (trgExit, trgOut) = RunVerify(trgJson);
            Assert.NotEqual(0, trgExit);
            Assert.Contains("Trigger definitions or enabled states mismatch", trgOut, StringComparison.Ordinal);

            // 12. Mismatched per-table logical checksum fails.
            var (chkJson, _) = BuildValidPostgresEvidenceJson(db: "finvia_ag01_verify_mock", owner: "finvia_test", migrations: migrations, evidenceOrigin: "PostRestoreVerification", overrideTableSha: ("plt_company", new string('f', 64)));
            var (chkExit, chkOut) = RunVerify(chkJson);
            Assert.NotEqual(0, chkExit);
            Assert.Contains("Per-table logical digest mismatch", chkOut, StringComparison.Ordinal);
        }
        finally
        {
            var jLinkCleanup = Path.Combine(tempDir, "j-link");
            if (Directory.Exists(jLinkCleanup))
            {
                Directory.Delete(jLinkCleanup, recursive: false);
            }
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [SkippableFact]
    public void Test_FinviaPostgresRestore_end_to_end_mocked_orchestration()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 restore scripts require Windows.");

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-pg-e2e-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var backupPath = Path.Combine(tempDir, "source.dump");
            var backupBytes = Encoding.UTF8.GetBytes("PGDMP-SYNTHETIC-ARCHIVE-PAYLOAD");
            File.WriteAllBytes(backupPath, backupBytes);
            var trustedSha = Convert.ToHexString(SHA256.HashData(backupBytes)).ToLowerInvariant();

            var migrations = HistoricalThreeMigrations;
            var (sourceJson, aggregateSha) = BuildValidPostgresEvidenceJson("finvia_restore_check", "finvia_test", migrations, evidenceOrigin: "PreservedSourcePostHoc");
            var (restoredValidJson, _) = BuildValidPostgresEvidenceJson("finvia_ag01_verify_e2e", "finvia_test", migrations, evidenceOrigin: "PostRestoreVerification");
            var (restoredBadJson, _) = BuildValidPostgresEvidenceJson("finvia_ag01_verify_e2e", "finvia_test", migrations, evidenceOrigin: "PostRestoreVerification", overrideTableSha: ("plt_company", new string('e', 64)));

            var sourceEvidencePath = Path.Combine(tempDir, "source-evidence.json");
            var sourceEvidenceBytes = Encoding.UTF8.GetBytes(sourceJson);
            File.WriteAllBytes(sourceEvidencePath, sourceEvidenceBytes);
            var trustedSourceEvidenceSha = Convert.ToHexString(SHA256.HashData(sourceEvidenceBytes)).ToLowerInvariant();

            var incompleteSource = JsonNode.Parse(sourceJson)!.AsObject();
            incompleteSource["securityMetadata"]!["columnAcls"] = null;
            var incompleteSourceBytes = JsonSerializer.SerializeToUtf8Bytes(incompleteSource);
            var incompleteSourcePath = Path.Combine(tempDir, "source-null-column-acls.json");
            File.WriteAllBytes(incompleteSourcePath, incompleteSourceBytes);
            var incompleteSourceSha = Convert.ToHexString(SHA256.HashData(incompleteSourceBytes)).ToLowerInvariant();

            var (postRestoreAsSourceJson, _) = BuildValidPostgresEvidenceJson("finvia_restore_check", "finvia_test", migrations, evidenceOrigin: "PostRestoreVerification");
            var postRestoreAsSourcePath = Path.Combine(tempDir, "postrestore-as-source.json");
            var postRestoreAsSourceBytes = Encoding.UTF8.GetBytes(postRestoreAsSourceJson);
            File.WriteAllBytes(postRestoreAsSourcePath, postRestoreAsSourceBytes);
            var postRestoreAsSourceSha = Convert.ToHexString(SHA256.HashData(postRestoreAsSourceBytes)).ToLowerInvariant();

            var manifestPath = Path.Combine(tempDir, "source.manifest.json");
            WriteForgedV2Manifest(manifestPath, "PostgreSql", "finvia_restore_check", "source.dump", backupBytes.Length, trustedSha, 10, migrations, aggregateSha, "2026-12-01T00:00:00.000000Z", "PreservedSourcePostHoc");

            var mismatchOriginManifestPath = Path.Combine(tempDir, "mismatch-origin.manifest.json");
            WriteForgedV2Manifest(mismatchOriginManifestPath, "PostgreSql", "finvia_restore_check", "source.dump", backupBytes.Length, trustedSha, 10, migrations, aggregateSha, "2026-12-01T00:00:00.000000Z", "BackupSnapshot");

            var unsupportedMigManifestPath = Path.Combine(tempDir, "unsupported-mig.manifest.json");
            WriteForgedV2Manifest(unsupportedMigManifestPath, "PostgreSql", "finvia_restore_check", "source.dump", backupBytes.Length, trustedSha, 10, UnsupportedTwoMigrations, aggregateSha, "2026-12-01T00:00:00.000000Z", "PreservedSourcePostHoc");

            var restoredValidSingleLine = JsonSerializer.Serialize(JsonDocument.Parse(restoredValidJson).RootElement);
            var restoredBadSingleLine = JsonSerializer.Serialize(JsonDocument.Parse(restoredBadJson).RootElement);
            var validJsonFile = Path.Combine(tempDir, "restored-valid-line.txt");
            var badJsonFile = Path.Combine(tempDir, "restored-bad-line.txt");
            File.WriteAllText(validJsonFile, restoredValidSingleLine, Encoding.UTF8);
            File.WriteAllText(badJsonFile, restoredBadSingleLine, Encoding.UTF8);

            var callLogPath = Path.Combine(tempDir, "calls.log");
            var mockPsql = Path.Combine(tempDir, "psql.cmd");
            var mockPgRestore = Path.Combine(tempDir, "pg_restore.cmd");
            var mockCreateDb = Path.Combine(tempDir, "createdb.cmd");

            File.WriteAllText(mockCreateDb,
                "@echo off\r\n" +
                $"echo CREATEDB %*>>\"{callLogPath}\"\r\n" +
                "exit /b 0\r\n",
                Encoding.ASCII);

            File.WriteAllText(mockPgRestore,
                "@echo off\r\n" +
                $"echo PGRESTORE %*>>\"{callLogPath}\"\r\n" +
                "if \"%1\"==\"--list\" (\r\n" +
                "  echo ; Archive created at 2026-12-01\r\n" +
                "  for /L %%i in (1,1,10) do echo %%i; 100%%i 200%%i TABLE public tbl_%%i finvia_test\r\n" +
                "  exit /b 0\r\n" +
                ")\r\n" +
                "if \"%FINVIA_MOCK_PGRESTORE_FAIL%\"==\"1\" exit /b 1\r\n" +
                "exit /b 0\r\n",
                Encoding.ASCII);

            var mockPsqlScript = Path.Combine(tempDir, "psql-mock.ps1");
            File.WriteAllText(mockPsqlScript,
                "$AllArgs = $args\r\n" +
                $"Add-Content -LiteralPath '{callLogPath.Replace("'", "''", StringComparison.Ordinal)}' -Value ('PSQL ' + ($AllArgs -join ' '))\r\n" +
                "$joined = $AllArgs -join ' '\r\n" +
                "$sqlPath = ''\r\n" +
                "$fIdx = [Array]::IndexOf($AllArgs, '-f')\r\n" +
                "if ($fIdx -ge 0 -and ($fIdx + 1) -lt $AllArgs.Count) { $sqlPath = $AllArgs[$fIdx + 1] }\r\n" +
                "if (-not [string]::IsNullOrEmpty($sqlPath) -and (Test-Path -LiteralPath $sqlPath)) {\r\n" +
                "  $sql = Get-Content -LiteralPath $sqlPath -Raw\r\n" +
                "  $markers = @()\r\n" +
                "  if ($sql.Contains('ALLOW_CONNECTIONS false')) { $markers += 'allowconn_false' }\r\n" +
                "  if ($sql.Contains('TEMPLATE template0')) { $markers += 'template0' }\r\n" +
                "  if ($sql.Contains(\"set_config('finvia.target_db'\")) { $markers += 'session_binding' }\r\n" +
                "  if ($sql.Contains('REVOKE ALL ON DATABASE')) { $markers += 'revoke_public' }\r\n" +
                "  if ($sql.Contains('GRANT CONNECT, CREATE, TEMPORARY ON DATABASE')) { $markers += 'grant_connect' }\r\n" +
                $"  Add-Content -LiteralPath '{callLogPath.Replace("'", "''", StringComparison.Ordinal)}' -Value ('SQLFILE ' + (Split-Path -Leaf $sqlPath) + ' ' + ($markers -join ','))\r\n" +
                "  if ($sqlPath -like '*database-acl-*') {\r\n" +
                "    $doIdx = $sql.IndexOf('DO $finvia_db_acl$')\r\n" +
                "    if ($doIdx -ge 0 -and $sql.Substring($doIdx).Contains(\":'\")) { Write-Error 'BINDING VIOLATION: psql variables must not appear inside the dollar-quoted block'; exit 1 }\r\n" +
                "  }\r\n" +
                "  if ($sqlPath -like '*create-target*' -or $sqlPath -like '*database-acl-*' -or $sqlPath -like '*enable-connections*') {\r\n" +
                "    if (-not [string]::IsNullOrEmpty($env:FINVIA_MOCK_TARGET_DB) -and $sql.Contains($env:FINVIA_MOCK_TARGET_DB)) { Write-Error 'INTERPOLATION VIOLATION: the target identifier must be bound, never interpolated'; exit 1 }\r\n" +
                "  }\r\n" +
                "}\r\n" +
                "if (($joined -match '(^|\\s)-c\\s+') -and ($joined -match \":['`\"]?target_db\")) {\r\n" +
                "  Write-Error 'FIX-01 regression: psql variable substitution is not supported with -c.'\r\n" +
                "  exit 1\r\n" +
                "}\r\n" +
                "if ($joined -match '(^|\\s)-d\\s+postgres(\\s|$)') {\r\n" +
                "  if ($joined -notmatch '(^|\\s)-f\\s+') {\r\n" +
                "    Write-Error 'FIX-01 regression: preflight must supply SQL via -f.'\r\n" +
                "    exit 1\r\n" +
                "  }\r\n" +
                "  if ($sqlPath -like '*database-acl-enforce*' -and $env:FINVIA_MOCK_ACL_ENFORCE_FAIL -eq '1') { Write-Error 'assertion failed: PUBLIC holds a database privilege'; exit 1 }\r\n" +
                "  if ($sqlPath -like '*enable-connections*' -and $env:FINVIA_MOCK_ACL_ENABLE_FAIL -eq '1') { Write-Error 'assertion failed: target does not match the exact database ACL contract'; exit 1 }\r\n" +
                "  if ($sqlPath -like '*database-acl-verify*' -and $env:FINVIA_MOCK_ACL_VERIFY_FAIL -eq '1') { Write-Error 'assertion failed: the database ACL grants a privilege to an unexpected grantee'; exit 1 }\r\n" +
                "  if ($sqlPath -like '*create-target*') { Write-Output '16400'; exit 0 }\r\n" +
                "  if ([string]::IsNullOrEmpty($env:FINVIA_MOCK_PREFLIGHT_LINE)) {\r\n" +
                "    Write-Output 'postgres|postgres|127.0.0.1|5432|0|1|true'\r\n" +
                "  } else {\r\n" +
                "    Write-Output $env:FINVIA_MOCK_PREFLIGHT_LINE\r\n" +
                "  }\r\n" +
                "  exit 0\r\n" +
                "}\r\n" +
                "if ($joined -match '(^|\\s)-f\\s+') {\r\n" +
                "  if ($env:FINVIA_MOCK_BAD_EVIDENCE -eq '1') {\r\n" +
                $"    Get-Content -LiteralPath '{badJsonFile.Replace("'", "''", StringComparison.Ordinal)}' -Raw | Write-Output\r\n" +
                "  } else {\r\n" +
                $"    Get-Content -LiteralPath '{validJsonFile.Replace("'", "''", StringComparison.Ordinal)}' -Raw | Write-Output\r\n" +
                "  }\r\n" +
                "  exit 0\r\n" +
                "}\r\n" +
                "Write-Output 'finvia_ag01_verify_e2e|postgres|127.0.0.1|5432|0'\r\n" +
                "exit 0\r\n",
                Encoding.UTF8);

            File.WriteAllText(mockPsql,
                "@echo off\r\n" +
                "powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0psql-mock.ps1\" %*\r\n" +
                "exit /b %ERRORLEVEL%\r\n",
                Encoding.ASCII);

            var restoreScript = FindScriptPath("Test-FinviaPostgresRestore.ps1").Replace("'", "''", StringComparison.Ordinal);

            (int Exit, string Out, string Calls) RunEndToEnd(
                string targetDb = "finvia_ag01_verify_e2e",
                string expectedSha = "",
                string expectedSourceDb = "finvia_restore_check",
                string expectedSourceEvSha = "",
                string customManifestPath = "",
                string preflightLine = "",
                bool failPgRestore = false,
                bool badEvidence = false,
                bool aclEnforceFail = false,
                bool aclEnableFail = false,
                bool aclVerifyFail = false,
                string customSourceEvidencePath = "")
            {
                if (File.Exists(callLogPath))
                {
                    File.Delete(callLogPath);
                }

                var shaToPass = string.IsNullOrEmpty(expectedSha) ? trustedSha : expectedSha;
                var evShaToPass = string.IsNullOrEmpty(expectedSourceEvSha) ? trustedSourceEvidenceSha : expectedSourceEvSha;
                var evPathToPass = string.IsNullOrEmpty(customSourceEvidencePath) ? sourceEvidencePath : customSourceEvidencePath;
                var manToPass = string.IsNullOrEmpty(customManifestPath) ? manifestPath : customManifestPath;
                var envSetup = string.Join("; ",
                    $"$env:FINVIA_MOCK_PREFLIGHT_LINE = '{preflightLine}'",
                    $"$env:FINVIA_MOCK_PGRESTORE_FAIL = '{(failPgRestore ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_BAD_EVIDENCE = '{(badEvidence ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_ACL_ENFORCE_FAIL = '{(aclEnforceFail ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_ACL_ENABLE_FAIL = '{(aclEnableFail ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_ACL_VERIFY_FAIL = '{(aclVerifyFail ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_TARGET_DB = '{targetDb}'");

                var runPs1 = Path.Combine(tempDir, $"run-{Guid.NewGuid():N}.ps1");
                File.WriteAllText(runPs1, string.Join(Environment.NewLine,
                    "$ErrorActionPreference = 'Stop'",
                    envSetup,
                    "$pw = ConvertTo-SecureString 'mock-admin-secret' -AsPlainText -Force",
                    $"& '{restoreScript}' " +
                    $"-BackupPath '{backupPath.Replace("'", "''", StringComparison.Ordinal)}' " +
                    $"-ManifestPath '{manToPass.Replace("'", "''", StringComparison.Ordinal)}' " +
                    $"-SourceEvidencePath '{evPathToPass.Replace("'", "''", StringComparison.Ordinal)}' " +
                    $"-ExpectedSourceDatabase '{expectedSourceDb}' " +
                    $"-ExpectedSourceEvidenceSha256 '{evShaToPass}' " +
                    $"-ExpectedArtifactSha256 '{shaToPass}' " +
                    $"-TargetDatabase '{targetDb}' " +
                    $"-ConfirmDisposableRestore 'I_APPROVE_DISPOSABLE_RESTORE_ON_{targetDb}' " +
                    "-AdminPassword $pw " +
                    $"-PsqlPath '{mockPsql.Replace("'", "''", StringComparison.Ordinal)}' " +
                    $"-PgRestorePath '{mockPgRestore.Replace("'", "''", StringComparison.Ordinal)}' " +
                    $"-CreateDbPath '{mockCreateDb.Replace("'", "''", StringComparison.Ordinal)}'"), Encoding.UTF8);

                var (exitCode, output) = RunScript(runPs1, Array.Empty<string>());
                var calls = File.Exists(callLogPath) ? File.ReadAllText(callLogPath, Encoding.UTF8) : string.Empty;
                return (exitCode, output, calls);
            }

            // 1. Archive SHA mismatch stops before any DB operations.
            var (shaExit, shaOut, shaCalls) = RunEndToEnd(expectedSha: new string('0', 64));
            Assert.NotEqual(0, shaExit);
            Assert.True(shaOut.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal).Contains("does not match trusted ExpectedArtifactSha256", StringComparison.Ordinal), $"Unexpected shaOut: {shaOut}");
            Assert.DoesNotContain("CREATEDB", shaCalls, StringComparison.Ordinal);
            Assert.DoesNotContain("PSQL", shaCalls, StringComparison.Ordinal);

            // 1b. Source evidence SHA mismatch stops before any DB operations.
            var (evShaExit, evShaOut, evShaCalls) = RunEndToEnd(expectedSourceEvSha: new string('0', 64));
            Assert.NotEqual(0, evShaExit);
            Assert.True(evShaOut.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal).Contains("does not match trusted ExpectedSourceEvidenceSha256", StringComparison.Ordinal), $"Unexpected evShaOut: {evShaOut}");
            Assert.DoesNotContain("CREATEDB", evShaCalls, StringComparison.Ordinal);

            // Trusted bytes still have to carry complete evidence before any tool runs.
            var (incompleteExit, incompleteOut, incompleteCalls) = RunEndToEnd(
                expectedSourceEvSha: incompleteSourceSha,
                customSourceEvidencePath: incompleteSourcePath);
            Assert.NotEqual(0, incompleteExit);
            Assert.Contains("SourceEvidence.securityMetadata.columnAcls", incompleteOut, StringComparison.Ordinal);
            Assert.Empty(incompleteCalls);

            // 1c. Evidence origin mismatch stops before any DB operations.
            var (orgExit, orgOut, orgCalls) = RunEndToEnd(customManifestPath: mismatchOriginManifestPath);
            Assert.NotEqual(0, orgExit);
            Assert.Contains("Evidence origin mismatch", orgOut, StringComparison.Ordinal);
            Assert.DoesNotContain("CREATEDB", orgCalls, StringComparison.Ordinal);

            // 1d. Unsupported migration profile stops before any DB operations.
            var (unsupExit, unsupOut, unsupCalls) = RunEndToEnd(customManifestPath: unsupportedMigManifestPath);
            Assert.NotEqual(0, unsupExit);
            Assert.Contains("unsupported migration profile", unsupOut, StringComparison.Ordinal);
            Assert.DoesNotContain("CREATEDB", unsupCalls, StringComparison.Ordinal);

            // 2. Wrong server/port/identity stops before createdb.
            var (srvExit, srvOut, srvCalls) = RunEndToEnd(preflightLine: "postgres|postgres|10.0.0.5|5432|0|1|true");
            Assert.NotEqual(0, srvExit);
            Assert.True(srvOut.Contains("Unexpected server endpoint", StringComparison.Ordinal), $"Unexpected srvOut: {srvOut}");
            Assert.DoesNotContain("CREATEDB", srvCalls, StringComparison.Ordinal);

            // 3. Existing target database stops before createdb / pg_restore.
            var (existExit, existOut, existCalls) = RunEndToEnd(preflightLine: "postgres|postgres|127.0.0.1|5432|1|1|true");
            Assert.NotEqual(0, existExit);
            Assert.Contains("existing database", existOut, StringComparison.Ordinal);
            Assert.DoesNotContain("CREATEDB", existCalls, StringComparison.Ordinal);

            // 3b. Missing expected owner role stops before createdb.
            var (roleExit, roleOut, roleCalls) = RunEndToEnd(preflightLine: "postgres|postgres|127.0.0.1|5432|0|0|true");
            Assert.NotEqual(0, roleExit);
            Assert.Contains("does not exist in PostgreSQL cluster", roleOut, StringComparison.Ordinal);
            Assert.DoesNotContain("CREATEDB", roleCalls, StringComparison.Ordinal);

            // 4. Failed pg_restore cannot emit success marker.
            var (failExit, failOut, _) = RunEndToEnd(failPgRestore: true);
            Assert.NotEqual(0, failExit);
            Assert.Contains("pg_restore failed", failOut, StringComparison.Ordinal);
            Assert.DoesNotContain("POSTGRES_RESTORE_VERIFIED", failOut, StringComparison.Ordinal);

            // 4b. A pre-restore ACL establishment failure aborts before pg_restore and reports incomplete state.
            var (aclEarlyExit, aclEarlyOut, aclEarlyCalls) = RunEndToEnd(aclEnforceFail: true);
            Assert.NotEqual(0, aclEarlyExit);
            Assert.Contains("Pre-restore database ACL establishment", aclEarlyOut, StringComparison.Ordinal);
            Assert.Contains("INCOMPLETE_RESTORE_STATE", aclEarlyOut, StringComparison.Ordinal);
            Assert.DoesNotContain("--exit-on-error", aclEarlyCalls, StringComparison.Ordinal);
            Assert.DoesNotContain("POSTGRES_RESTORE_VERIFIED", aclEarlyOut, StringComparison.Ordinal);

            // 4c. A failed enable-time ACL check stops before pg_restore despite successful establishment.
            var (aclEnableExit, aclEnableOut, aclEnableCalls) = RunEndToEnd(aclEnableFail: true);
            Assert.NotEqual(0, aclEnableExit);
            Assert.Contains("exact database ACL contract", aclEnableOut, StringComparison.Ordinal);
            Assert.Contains("INCOMPLETE_RESTORE_STATE", aclEnableOut, StringComparison.Ordinal);
            Assert.DoesNotContain("--exit-on-error", aclEnableCalls, StringComparison.Ordinal);
            Assert.DoesNotContain("POSTGRES_RESTORE_VERIFIED", aclEnableOut, StringComparison.Ordinal);

            // 4d. Post-restore ACL drift fails closed after pg_restore and before any success marker.
            var (aclDriftExit, aclDriftOut, aclDriftCalls) = RunEndToEnd(aclVerifyFail: true);
            Assert.NotEqual(0, aclDriftExit);
            Assert.Contains("Post-restore database ACL verification", aclDriftOut, StringComparison.Ordinal);
            Assert.Contains("--exit-on-error", aclDriftCalls, StringComparison.Ordinal);
            Assert.DoesNotContain("POSTGRES_RESTORE_VERIFIED", aclDriftOut, StringComparison.Ordinal);

            // 5. Mismatched post-restore evidence cannot emit success marker.
            var (badEvExit, badEvOut, _) = RunEndToEnd(badEvidence: true);
            Assert.NotEqual(0, badEvExit);
            Assert.Contains("Per-table logical digest mismatch", badEvOut, StringComparison.Ordinal);
            Assert.DoesNotContain("POSTGRES_RESTORE_VERIFIED", badEvOut, StringComparison.Ordinal);

            // 6. Full valid end-to-end mocked orchestration succeeds cleanly and passes -O finvia_test.
            var (okExit, okOut, okCalls) = RunEndToEnd();
            Assert.True(okExit == 0, $"Expected mocked end-to-end orchestration to succeed: {okOut}");
            Assert.Contains($"POSTGRES_RESTORE_VERIFIED: db=finvia_ag01_verify_e2e sourceOrigin=PreservedSourcePostHoc restoredOrigin=PostRestoreVerification artifactSha256={trustedSha} aggregateSha256={aggregateSha}", okOut, StringComparison.Ordinal);
            var createIdx = okCalls.IndexOf("SQLFILE create-target.sql", StringComparison.Ordinal);
            var enforceIdx = okCalls.IndexOf("SQLFILE database-acl-enforce.sql", StringComparison.Ordinal);
            var enableIdx = okCalls.IndexOf("SQLFILE enable-connections.sql", StringComparison.Ordinal);
            var restoreIdx = okCalls.IndexOf("--exit-on-error", StringComparison.Ordinal);
            var verifyIdx = okCalls.IndexOf("SQLFILE database-acl-verify.sql", StringComparison.Ordinal);
            Assert.True(createIdx >= 0, $"The target was not created through CREATE DATABASE: {okCalls}");
            Assert.True(enforceIdx >= 0, $"The database ACL was never established: {okCalls}");
            Assert.True(enforceIdx > createIdx, $"The database ACL was established before the target existed: {okCalls}");
            Assert.True(enableIdx > enforceIdx, $"Connections were enabled before the ACL postconditions: {okCalls}");
            Assert.True(restoreIdx > enableIdx, $"pg_restore ran before connections were enabled: {okCalls}");
            Assert.True(verifyIdx > restoreIdx, $"The post-restore ACL verification did not follow pg_restore: {okCalls}");
            Assert.Contains("allowconn_false", okCalls, StringComparison.Ordinal);
            Assert.Contains("template0", okCalls, StringComparison.Ordinal);
            Assert.Contains("session_binding", okCalls, StringComparison.Ordinal);
            Assert.Contains("revoke_public", okCalls, StringComparison.Ordinal);
            Assert.Contains("grant_connect", okCalls, StringComparison.Ordinal);
            Assert.DoesNotContain("database-acl-release.sql", okCalls, StringComparison.Ordinal);
            Assert.DoesNotContain("BINDING VIOLATION", okCalls, StringComparison.Ordinal);
            Assert.DoesNotContain("INTERPOLATION VIOLATION", okCalls, StringComparison.Ordinal);

            // 7. PostRestoreVerification evidence is rejected as source evidence.
            var badSrcPs1 = Path.Combine(tempDir, "run-badsrc.ps1");
            File.WriteAllText(badSrcPs1, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "$pw = ConvertTo-SecureString 'mock-admin-secret' -AsPlainText -Force",
                $"& '{restoreScript}' -BackupPath '{backupPath.Replace("'", "''", StringComparison.Ordinal)}' -ManifestPath '{manifestPath.Replace("'", "''", StringComparison.Ordinal)}' -SourceEvidencePath '{postRestoreAsSourcePath.Replace("'", "''", StringComparison.Ordinal)}' -ExpectedSourceDatabase 'finvia_restore_check' -ExpectedSourceEvidenceSha256 '{postRestoreAsSourceSha}' -ExpectedArtifactSha256 '{trustedSha}' -TargetDatabase 'finvia_ag01_verify_e2e' -ConfirmDisposableRestore 'I_APPROVE_DISPOSABLE_RESTORE_ON_finvia_ag01_verify_e2e' -AdminPassword $pw -PsqlPath '{mockPsql.Replace("'", "''", StringComparison.Ordinal)}' -PgRestorePath '{mockPgRestore.Replace("'", "''", StringComparison.Ordinal)}' -CreateDbPath '{mockCreateDb.Replace("'", "''", StringComparison.Ordinal)}'"), Encoding.UTF8);
            var (bsExit, bsOut) = RunScript(badSrcPs1, Array.Empty<string>());
            Assert.NotEqual(0, bsExit);
            Assert.Contains("Evidence origin mismatch", bsOut, StringComparison.Ordinal);
        }
        finally
        {
            var jLinkCleanup = Path.Combine(tempDir, "j-link");
            if (Directory.Exists(jLinkCleanup))
            {
                Directory.Delete(jLinkCleanup, recursive: false);
            }
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [SkippableFact]
    public void Test_FinviaPostgresRestore_canonical_acl_and_verify_existing_only_guards()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 restore scripts require Windows.");

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-pg-acl-canon-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var restoreScript = FindScriptPath("Test-FinviaPostgresRestore.ps1");
            var evidenceScript = FindScriptPath("Get-FinviaPostgresBackupEvidence.ps1");

            // 1. Verify Get-FinviaPostgresBackupEvidence.ps1 uses acldefault & aclexplode and preserves schema compatibility.
            var evidenceText = File.ReadAllText(evidenceScript, Encoding.UTF8);
            Assert.Contains("acldefault('r', c.relowner)", evidenceText, StringComparison.Ordinal);
            Assert.Contains("acldefault('n', n.nspowner)", evidenceText, StringComparison.Ordinal);
            Assert.Contains("acldefault('f', p.proowner)", evidenceText, StringComparison.Ordinal);
            Assert.Contains("aclexplode(", evidenceText, StringComparison.Ordinal);
            Assert.Contains("'explicit_empty'", evidenceText, StringComparison.Ordinal);
            Assert.Contains("'granteeKind'", evidenceText, StringComparison.Ordinal);
            Assert.Contains("'databaseSecurity'", evidenceText, StringComparison.Ordinal);
            Assert.Contains("'roleSecurity'", evidenceText, StringComparison.Ordinal);

            // 2. Unit-level PowerShell harness exercising all 15 ACL & VerifyExistingOnly cases against Test-FinviaPostgresRestore.ps1 helpers.
            var srcDir = Path.Combine(tempDir, "src-bkp");
            Directory.CreateDirectory(srcDir);
            var backupBytes = Encoding.ASCII.GetBytes("PGDMP-CANON-TEST-ARCHIVE");
            var backupPath = Path.Combine(srcDir, "canon.dump");
            File.WriteAllBytes(backupPath, backupBytes);
            var trustedSha = Convert.ToHexString(SHA256.HashData(backupBytes)).ToLowerInvariant();

            var (srcJson, aggSha) = BuildValidPostgresEvidenceJson("finvia_test", "finvia_owner", CurrentFiveMigrations, evidenceOrigin: "BackupSnapshot", importedSnapshotId: "00000038-00000002-1");
            var srcPath = Path.Combine(srcDir, "canon.evidence.json");
            var srcBytes = Encoding.UTF8.GetBytes(srcJson);
            File.WriteAllBytes(srcPath, srcBytes);
            var srcSha = Convert.ToHexString(SHA256.HashData(srcBytes)).ToLowerInvariant();

            var manifestPath = Path.Combine(srcDir, "canon.manifest.json");
            WriteForgedV2Manifest(manifestPath, "PostgreSql", "finvia_test", "canon.dump", backupBytes.Length, trustedSha, 10, CurrentFiveMigrations, aggSha, "2026-12-01T00:00:00.000000Z", "BackupSnapshot");
            // Add snapshotId to manifest JSON with matching canonical manifestSha256
            var manDoc = JsonDocument.Parse(File.ReadAllText(manifestPath, Encoding.UTF8));
            var manRoot = manDoc.RootElement;
            static string Tok(string v) => $"{Encoding.UTF8.GetByteCount(v)}:{v};";
            var sbMan = new StringBuilder();
            sbMan.Append(Tok("schemaVersion")).Append(Tok("finvia-backup-manifest-v2"));
            sbMan.Append(Tok("provider")).Append(Tok("PostgreSql"));
            sbMan.Append(Tok("databaseIdentity")).Append(Tok("finvia_test"));
            sbMan.Append(Tok("evidenceOrigin")).Append(Tok("BackupSnapshot"));
            sbMan.Append(Tok("artifactFileName")).Append(Tok("canon.dump"));
            sbMan.Append(Tok("artifactSizeBytes")).Append(Tok(backupBytes.Length.ToString(CultureInfo.InvariantCulture)));
            sbMan.Append(Tok("artifactSha256")).Append(Tok(trustedSha.ToUpperInvariant()));
            sbMan.Append(Tok("archiveEntryCount")).Append(Tok("10"));
            sbMan.Append(Tok("migrations")).Append(Tok(CurrentFiveMigrations.Length.ToString(CultureInfo.InvariantCulture)));
            foreach (var m in CurrentFiveMigrations.OrderBy(x => x, StringComparer.Ordinal)) { sbMan.Append(Tok(m)); }
            sbMan.Append(Tok("logicalDataChecksum")).Append(Tok(aggSha.ToUpperInvariant()));
            sbMan.Append(Tok("backupCreatedAtUtc")).Append(Tok("2026-12-01T00:00:00.000000Z"));
            sbMan.Append(Tok("manifestCreatedAtUtc")).Append(Tok("2026-12-01T00:00:00.000000Z"));
            sbMan.Append(Tok("snapshotId")).Append(Tok("00000038-00000002-1"));
            var canonManSha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sbMan.ToString())));
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(new
            {
                schemaVersion = "finvia-backup-manifest-v2",
                provider = "PostgreSql",
                databaseIdentity = "finvia_test",
                evidenceOrigin = "BackupSnapshot",
                artifactFileName = "canon.dump",
                artifactSizeBytes = backupBytes.Length,
                artifactSha256 = trustedSha.ToUpperInvariant(),
                archiveEntryCount = 10,
                migrations = CurrentFiveMigrations.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                logicalDataChecksum = aggSha.ToUpperInvariant(),
                backupCreatedAtUtc = "2026-12-01T00:00:00.000000Z",
                manifestCreatedAtUtc = "2026-12-01T00:00:00.000000Z",
                snapshotId = "00000038-00000002-1",
                manifestSha256 = canonManSha,
            }), new UTF8Encoding(false));
            var manifestBytesBefore = File.ReadAllBytes(manifestPath);
            var manifestSha = Convert.ToHexString(SHA256.HashData(manifestBytesBefore)).ToLowerInvariant();

            // Build a restored evidence JSON with NULL/default aclState on __EFMigrationsHistory and canonical aclTuples
            var (rstBaseJson, _) = BuildValidPostgresEvidenceJson("finvia_ag01_verify_m1_acl", "finvia_owner", CurrentFiveMigrations, evidenceOrigin: "PostRestoreVerification");
            var rstJsonFile = Path.Combine(tempDir, "rst-ev.txt");
            File.WriteAllText(rstJsonFile, JsonSerializer.Serialize(JsonDocument.Parse(rstBaseJson).RootElement), Encoding.UTF8);

            var callLogPath = Path.Combine(tempDir, "verify-only-calls.log");
            var mockPsql = Path.Combine(tempDir, "psql.cmd");
            var mockPgRestore = Path.Combine(tempDir, "pg_restore.cmd");
            var mockCreateDb = Path.Combine(tempDir, "createdb.cmd");
            File.WriteAllText(mockCreateDb, $"@echo off\r\necho CREATEDB %*>>\"{callLogPath}\"\r\nexit /b 1\r\n", Encoding.ASCII);
            File.WriteAllText(mockPgRestore,
                $"@echo off\r\necho PGRESTORE %*>>\"{callLogPath}\"\r\n" +
                "if \"%1\"==\"--list\" (\r\n  echo ; Archive created\r\n  for /L %%i in (1,1,10) do echo %%i; 100%%i 200%%i TABLE public tbl_%%i finvia_owner\r\n  exit /b 0\r\n)\r\nexit /b 1\r\n", Encoding.ASCII);
            var mockPsqlPs1 = Path.Combine(tempDir, "psql-verify-mock.ps1");
            File.WriteAllText(mockPsqlPs1,
                "$AllArgs = $args\r\n" +
                "$joined = $AllArgs -join ' '\r\n" +
                $"Add-Content -LiteralPath '{callLogPath.Replace("'", "''", StringComparison.Ordinal)}' -Value ('PSQL ' + $joined)\r\n" +
                "$sql = Get-Content -LiteralPath $AllArgs[([Array]::IndexOf($AllArgs, '-f') + 1)] -Raw\r\n" +
                "if ($sql -notmatch 'BEGIN TRANSACTION [^;]*READ ONLY;' -or $sql -match 'EXECUTE format\\(') { Write-Error 'Expected only read-only SQL'; exit 1 }\r\n" +
                "if ($joined -match 'preflight\\.sql') {\r\n" +
                "  if ($env:FINVIA_MOCK_MISSING_DB -eq '1') { Write-Output 'postgres|postgres|127.0.0.1|5432|0|1|true'; exit 0 }\r\n" +
                "  Write-Output 'postgres|postgres|127.0.0.1|5432|1|1|true'; exit 0\r\n" +
                "}\r\n" +
                "if ($joined -match 'database-acl-verify\\.sql') { exit 0 }\r\n" +
                "$database = $AllArgs[([Array]::IndexOf($AllArgs, '-d') + 1)]\r\n" +
                $"(Get-Content -LiteralPath '{rstJsonFile.Replace("'", "''", StringComparison.Ordinal)}' -Raw).Replace('finvia_ag01_verify_m1_acl', $database) | Write-Output\r\n" +
                "exit 0\r\n", Encoding.UTF8);
            File.WriteAllText(mockPsql, $"@echo off\r\npowershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0psql-verify-mock.ps1\" %*\r\nexit /b %ERRORLEVEL%\r\n", Encoding.ASCII);

            // Use matching synthetic authorization to exercise the port check before psql is invoked.
            var aclHarness = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(restoreScript)!, "..",
                "tests", "Test-FinviaPostgresRestoreDatabaseAcl.ps1"));
            const string testSystemIdentifier = "123456789";
            foreach (var port in new[] { "5432", "55431", "55433", "65535" })
            {
                var (portExit, portOutput) = RunScript(aclHarness,
                [
                    "-PostgresPort", port,
                    "-ExpectedSystemIdentifier", testSystemIdentifier,
                    "-ConfirmIsolatedPostgresAclTests", $"I_APPROVE_POSTGRES_ACL_TESTS_ON_{testSystemIdentifier}",
                    "-PsqlPath", mockPsql
                ]);
                Assert.NotEqual(0, portExit);
                Assert.Contains("requires -PostgresPort 55432", portOutput, StringComparison.Ordinal);
                Assert.False(File.Exists(callLogPath), $"Invalid port {port} reached the psql stub.");
            }
            var aclAuthRegression = Path.Combine(Path.GetDirectoryName(aclHarness)!,
                "Test-FinviaPostgresRestoreDatabaseAclAuthentication.ps1");
            var (authExit, authOutput) = RunScript(aclAuthRegression, []);
            Assert.True(authExit == 0, authOutput);
            Assert.Contains("POSTGRES_RESTORE_ACL_AUTHENTICATION_REGRESSION_PASSED", authOutput, StringComparison.Ordinal);

            // 2a. VerifyExistingOnly succeeds without invoking createdb or pg_restore (other than --list), writes external evidence, and leaves source artifacts untouched.
            var extOutPath = Path.Combine(tempDir, "ext-out", "verified-post-restore.json");
            Directory.CreateDirectory(Path.GetDirectoryName(extOutPath)!);
            var voPs1 = Path.Combine(tempDir, "run-vo.ps1");
            File.WriteAllText(voPs1, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "$pw = ConvertTo-SecureString 'mock-admin-secret' -AsPlainText -Force",
                $"& '{restoreScript.Replace("'", "''", StringComparison.Ordinal)}' -BackupPath '{backupPath.Replace("'", "''", StringComparison.Ordinal)}' -ManifestPath '{manifestPath.Replace("'", "''", StringComparison.Ordinal)}' -SourceEvidencePath '{srcPath.Replace("'", "''", StringComparison.Ordinal)}' -ExpectedSourceDatabase 'finvia_test' -ExpectedSourceEvidenceSha256 '{srcSha}' -ExpectedArtifactSha256 '{trustedSha}' -ExpectedManifestSha256 '{manifestSha}' -TargetDatabase 'finvia_ag01_verify_m1_acl' -VerifyExistingOnly -ConfirmExistingVerify 'I_APPROVE_EXISTING_VERIFY_ON_finvia_ag01_verify_m1_acl' -PostRestoreEvidenceOutputPath '{extOutPath.Replace("'", "''", StringComparison.Ordinal)}' -AdminPassword $pw -PsqlPath '{mockPsql.Replace("'", "''", StringComparison.Ordinal)}' -PgRestorePath '{mockPgRestore.Replace("'", "''", StringComparison.Ordinal)}' -CreateDbPath '{mockCreateDb.Replace("'", "''", StringComparison.Ordinal)}'"), Encoding.UTF8);
            var (voExit, voOut) = RunScript(voPs1, Array.Empty<string>());
            Assert.True(voExit == 0, $"VerifyExistingOnly failed: {voOut}");
            Assert.Contains("POSTGRES_EXISTING_RESTORE_VERIFIED:", voOut, StringComparison.Ordinal);
            Assert.True(File.Exists(extOutPath));
            var calls = File.ReadAllText(callLogPath, Encoding.UTF8);
            Assert.DoesNotContain("CREATEDB", calls, StringComparison.Ordinal);
            Assert.DoesNotContain("DROP DATABASE", calls, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("--exit-on-error", calls, StringComparison.Ordinal);
            Assert.DoesNotContain("enable-connections.sql", calls, StringComparison.Ordinal);
            Assert.DoesNotContain("database-acl-release.sql", calls, StringComparison.Ordinal);
            Assert.Equal(backupBytes, File.ReadAllBytes(backupPath));
            Assert.Equal(srcBytes, File.ReadAllBytes(srcPath));
            Assert.Equal(manifestBytesBefore, File.ReadAllBytes(manifestPath));

            // 2b. VerifyExistingOnly requires an existing database with a verification name.
            var voMissPs1 = Path.Combine(tempDir, "run-vo-miss.ps1");
            File.WriteAllText(voMissPs1, "$env:FINVIA_MOCK_MISSING_DB = '1'\r\n" + File.ReadAllText(voPs1, Encoding.UTF8), Encoding.UTF8);
            var (vmExit, vmOut) = RunScript(voMissPs1, Array.Empty<string>());
            Assert.NotEqual(0, vmExit);
            Assert.Contains("does not exist for -VerifyExistingOnly", vmOut, StringComparison.Ordinal);

            var voProtPs1 = Path.Combine(tempDir, "run-vo-prot.ps1");
            File.WriteAllText(voProtPs1, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "$pw = ConvertTo-SecureString 'mock-admin-secret' -AsPlainText -Force",
                $"& '{restoreScript.Replace("'", "''", StringComparison.Ordinal)}' -BackupPath '{backupPath.Replace("'", "''", StringComparison.Ordinal)}' -ManifestPath '{manifestPath.Replace("'", "''", StringComparison.Ordinal)}' -SourceEvidencePath '{srcPath.Replace("'", "''", StringComparison.Ordinal)}' -ExpectedSourceDatabase 'finvia_test' -ExpectedSourceEvidenceSha256 '{srcSha}' -ExpectedArtifactSha256 '{trustedSha}' -TargetDatabase 'finvia_test' -VerifyExistingOnly -ConfirmExistingVerify 'I_APPROVE_EXISTING_VERIFY_ON_finvia_test' -AdminPassword $pw -PsqlPath '{mockPsql.Replace("'", "''", StringComparison.Ordinal)}' -PgRestorePath '{mockPgRestore.Replace("'", "''", StringComparison.Ordinal)}'"), Encoding.UTF8);
            var (vpExit, vpOut) = RunScript(voProtPs1, Array.Empty<string>());
            Assert.NotEqual(0, vpExit);
            Assert.Contains("must match '^finvia_ag01_verify", vpOut, StringComparison.Ordinal);

            // 2c. Every protected database name is refused for mutation before any external utility runs.
            File.Delete(callLogPath);
            foreach (var protectedDb in new[]
                     {
                         "finvia_test", "finvia_restore_check", "finvia_disposable_m1",
                         "finvia_ag01_verify_20261202", "finvia_ag01_verify_m1_snapshot",
                         "postgres", "template0", "template1"
                     })
            {
                var guardPs1 = Path.Combine(tempDir, $"run-prot-{Guid.NewGuid():N}.ps1");
                File.WriteAllText(guardPs1, string.Join(Environment.NewLine,
                    "$ErrorActionPreference = 'Stop'",
                    "$pw = ConvertTo-SecureString 'mock-admin-secret' -AsPlainText -Force",
                    $"& '{restoreScript.Replace("'", "''", StringComparison.Ordinal)}' -BackupPath '{backupPath.Replace("'", "''", StringComparison.Ordinal)}' -ManifestPath '{manifestPath.Replace("'", "''", StringComparison.Ordinal)}' -SourceEvidencePath '{srcPath.Replace("'", "''", StringComparison.Ordinal)}' -ExpectedSourceDatabase 'finvia_test' -ExpectedSourceEvidenceSha256 '{srcSha}' -ExpectedArtifactSha256 '{trustedSha}' -TargetDatabase '{protectedDb}' -ConfirmDisposableRestore 'I_APPROVE_DISPOSABLE_RESTORE_ON_{protectedDb}' -AdminPassword $pw -PsqlPath '{mockPsql.Replace("'", "''", StringComparison.Ordinal)}' -PgRestorePath '{mockPgRestore.Replace("'", "''", StringComparison.Ordinal)}'"),
                    Encoding.UTF8);
                var (guardExit, guardOut) = RunScript(guardPs1, Array.Empty<string>());
                Assert.NotEqual(0, guardExit);
                Assert.Contains("Refusing protected", guardOut, StringComparison.Ordinal);
            }

            Assert.False(File.Exists(callLogPath));

            // 2d. The two protected verification databases require exact read-only authorization.
            foreach (var database in new[] { "finvia_ag01_verify_20261202", "finvia_ag01_verify_m1_snapshot" })
            {
                var verifyCommand = File.ReadAllText(voPs1, Encoding.UTF8)
                    .Replace("finvia_ag01_verify_m1_acl", database, StringComparison.Ordinal)
                    .Replace("verified-post-restore.json", $"{database}.verified.json", StringComparison.Ordinal);
                var verifyScript = Path.Combine(tempDir, $"verify-{database}.ps1");
                var token = $"I_APPROVE_EXISTING_VERIFY_ON_{database}";
                File.WriteAllText(verifyScript, verifyCommand.Replace(token, token.ToLowerInvariant(), StringComparison.Ordinal), Encoding.UTF8);
                File.Delete(callLogPath);
                var (refusalExit, refusalOutput) = RunScript(verifyScript, Array.Empty<string>());
                Assert.NotEqual(0, refusalExit);
                Assert.Contains("without exact authorization token", refusalOutput, StringComparison.Ordinal);
                Assert.False(File.Exists(callLogPath));

                File.WriteAllText(verifyScript, verifyCommand, Encoding.UTF8);
                var (verifyExit, verifyOutput) = RunScript(verifyScript, Array.Empty<string>());
                Assert.True(verifyExit == 0, verifyOutput);
                Assert.Contains($"POSTGRES_EXISTING_RESTORE_VERIFIED: db={database}", verifyOutput, StringComparison.Ordinal);
                var verifyCalls = File.ReadAllText(callLogPath, Encoding.UTF8);
                Assert.DoesNotContain("CREATEDB", verifyCalls, StringComparison.Ordinal);
                Assert.DoesNotContain("--exit-on-error", verifyCalls, StringComparison.Ordinal);
                Assert.DoesNotContain("enable-connections.sql", verifyCalls, StringComparison.Ordinal);
                Assert.DoesNotContain("database-acl-enforce.sql", verifyCalls, StringComparison.Ordinal);
                Assert.DoesNotContain("database-acl-release.sql", verifyCalls, StringComparison.Ordinal);
            }

            // 3. Comprehensive ACL canonicalization & security invariant tests (cases 1..15)
            var aclPs1 = Path.Combine(tempDir, "test-acl-matrix.ps1");
            var helpersOnlyPath = PostgresBackupSecurityInvariantsTests.EmitRestoreHelpers(tempDir);

            File.WriteAllText(aclPs1, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "$PsqlPath = 'psql'; $ExpectedServerAddr = '127.0.0.1'",
                $". '{helpersOnlyPath.Replace("'", "''", StringComparison.Ordinal)}'",
                "function New-Tuple($grantor, $kind, $grantee, $priv, $grantable) { [pscustomobject]@{ grantor=$grantor; granteeKind=$kind; grantee=$grantee; privilegeType=$priv; isGrantable=$grantable } }",
                "$ownerTuples = @('INSERT','SELECT','UPDATE','DELETE','TRUNCATE','REFERENCES','TRIGGER','MAINTAIN') | ForEach-Object { New-Tuple 'finvia_owner' 'role' 'finvia_owner' $_ $false }",
                "$appTuples = @('INSERT','SELECT','UPDATE') | ForEach-Object { New-Tuple 'finvia_owner' 'role' 'finvia_app' $_ $false }",
                "# Case 1: NULL/default vs equivalent explicit accepted",
                "$s1 = [pscustomobject]@{ acl='finvia_owner=arwdDxtm/finvia_owner'; aclState='explicit'; aclTuples=$ownerTuples }",
                "$r1 = [pscustomobject]@{ acl='finvia_owner=arwdDxtm/finvia_owner'; aclState='default'; aclTuples=$ownerTuples }",
                "Test-NormalizedAclEquality -SourceAcl (Resolve-ObjectAclTuples -Entry $s1 -ObjectLabel 't') -RestoredAcl (Resolve-ObjectAclTuples -Entry $r1 -ObjectLabel 't') -ObjectLabel 't'",
                "# Case 2: NULL/default vs explicitly empty rejected",
                "$r2 = [pscustomobject]@{ acl=''; aclState='explicit_empty'; aclTuples=@() }",
                "$threw=$false; try { Test-NormalizedAclEquality -SourceAcl (Resolve-ObjectAclTuples -Entry $s1 -ObjectLabel 't') -RestoredAcl (Resolve-ObjectAclTuples -Entry $r2 -ObjectLabel 't') -ObjectLabel 't' } catch { $threw=$true }",
                "if (-not $threw) { throw 'Case 2 failed' }",
                "# Case 8: ACL ordering differences accepted",
                "$r8 = [pscustomobject]@{ acl='finvia_app=arw/finvia_owner,finvia_owner=arwdDxtm/finvia_owner'; aclState='explicit'; aclTuples=@($appTuples + $ownerTuples) }",
                "$s8 = [pscustomobject]@{ acl='finvia_owner=arwdDxtm/finvia_owner,finvia_app=arw/finvia_owner'; aclState='explicit'; aclTuples=@($ownerTuples + $appTuples) }",
                "Test-NormalizedAclEquality -SourceAcl (Resolve-ObjectAclTuples -Entry $s8 -ObjectLabel 't') -RestoredAcl (Resolve-ObjectAclTuples -Entry $r8 -ObjectLabel 't') -ObjectLabel 't'",
                "# Case 9: A legacy non-empty ACL without the PostgreSQL-native parser fails closed (F01).",
                "$qEntry = [pscustomobject]@{ acl='\"my,role=x/y\"=arw/\"own,er\"' }",
                "$qThrew=$false; try { $null = Resolve-ObjectAclTuples -Entry $qEntry -ObjectLabel 'quoted' } catch { if ($_.Exception.Message -match 'valid PostgreSQL psql executable is required') { $qThrew=$true } else { throw } }",
                "if (-not $qThrew) { throw 'Case 9 failed: legacy non-empty ACL must fail closed without native psql parsing' }",
                "# Case 6 & 7: Different grantors and grant-option differences rejected",
                "$diffGrantor = [pscustomobject]@{ aclTuples=@(New-Tuple 'postgres' 'role' 'finvia_owner' 'SELECT' $false) }",
                "$baseOne = [pscustomobject]@{ aclTuples=@(New-Tuple 'finvia_owner' 'role' 'finvia_owner' 'SELECT' $false) }",
                "$threw=$false; try { Test-NormalizedAclEquality -SourceAcl (Resolve-ObjectAclTuples -Entry $baseOne -ObjectLabel 't') -RestoredAcl (Resolve-ObjectAclTuples -Entry $diffGrantor -ObjectLabel 't') -ObjectLabel 't' } catch { $threw=$true }",
                "if (-not $threw) { throw 'Case 6 failed' }",
                "$diffOpt = [pscustomobject]@{ aclTuples=@(New-Tuple 'finvia_owner' 'role' 'finvia_owner' 'SELECT' $true) }",
                "$threw=$false; try { Test-NormalizedAclEquality -SourceAcl (Resolve-ObjectAclTuples -Entry $baseOne -ObjectLabel 't') -RestoredAcl (Resolve-ObjectAclTuples -Entry $diffOpt -ObjectLabel 't') -ObjectLabel 't' } catch { $threw=$true }",
                "if (-not $threw) { throw 'Case 7 failed' }",
                "# Case 11: Ambiguous legacy empty ACL rejected",
                "$amb = [pscustomobject]@{ acl='' }",
                "$threw=$false; try { $null = Resolve-ObjectAclTuples -Entry $amb -ObjectLabel 'legacy' } catch { if ($_.Exception.Message -match 'Ambiguous legacy empty ACL') { $threw=$true } }",
                "if (-not $threw) { throw 'Case 11 failed' }",
                "# Case 14: Database-level & role-level security differences rejected",
                "$separationStub = [pscustomobject]@{ schemaOwnership=[pscustomobject]@{ owner='finvia_owner'; aclState='explicit'; aclTuples=@((New-Tuple 'finvia_owner' 'role' 'finvia_owner' 'USAGE' $false), (New-Tuple 'finvia_owner' 'role' 'finvia_app' 'USAGE' $false)) }; tables=@(); functions=@(); columnAcls=@(); defaultPrivileges=@(); roleSecurity=[pscustomobject]@{ roles=@([pscustomobject]@{ rolname='finvia_owner'; rolsuper=$false; rolinherit=$false; rolcreaterole=$false; rolcreatedb=$false; rolcanlogin=$true; rolreplication=$false; rolbypassrls=$false }, [pscustomobject]@{ rolname='finvia_app'; rolsuper=$false; rolinherit=$false; rolcreaterole=$false; rolcreatedb=$false; rolcanlogin=$true; rolreplication=$false; rolbypassrls=$false }); roleMemberships=@(); databaseConnectRoles=@([pscustomobject]@{ rolname='finvia_owner'; hasConnect=$true; hasCreate=$true; hasTemp=$true }, [pscustomobject]@{ rolname='finvia_app'; hasConnect=$true; hasCreate=$false; hasTemp=$false }) } }",
                "$badDbSec = [pscustomobject]@{ databaseSecurity=[pscustomobject]@{ owner='finvia_owner'; aclState='explicit'; aclTuples=@((New-Tuple 'finvia_owner' 'role' 'finvia_owner' 'CONNECT' $false), (New-Tuple 'finvia_owner' 'role' 'finvia_app' 'CONNECT' $false), (New-Tuple 'finvia_owner' 'public' 'PUBLIC' 'CONNECT' $false)) }; schemaOwnership=$separationStub.schemaOwnership; tables=@(); functions=@(); columnAcls=@(); defaultPrivileges=@(); roleSecurity=$separationStub.roleSecurity }",
                "$threw=$false; try { Test-DatabaseAndRoleSecurityInvariants -RestoredSec $badDbSec -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot' } catch { if ($_.Exception.Message -match 'PUBLIC holds privileges') { $threw=$true } else { throw } }",
                "if (-not $threw) { throw 'Case 14 PUBLIC db failed' }",
                "$badAppDb = [pscustomobject]@{ databaseSecurity=[pscustomobject]@{ owner='finvia_owner'; aclState='explicit'; aclTuples=@((New-Tuple 'finvia_owner' 'role' 'finvia_owner' 'CONNECT' $false), (New-Tuple 'finvia_owner' 'role' 'finvia_app' 'CONNECT' $false), (New-Tuple 'finvia_owner' 'role' 'finvia_app' 'CREATE' $false)) }; schemaOwnership=$separationStub.schemaOwnership; tables=@(); functions=@(); columnAcls=@(); defaultPrivileges=@(); roleSecurity=$separationStub.roleSecurity }",
                "$threw=$false; try { Test-DatabaseAndRoleSecurityInvariants -RestoredSec $badAppDb -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot' } catch { if ($_.Exception.Message -match 'CREATE or TEMPORARY') { $threw=$true } else { throw } }",
                "if (-not $threw) { throw 'Case 14 app CREATE db failed' }",
                "# Case 3, 4, 5, 10: SecurityMetadataMatch rejects missing owner privs, PUBLIC on BackupSnapshot, runtime DELETE, schema/fn/col/defaultPriv diffs, while Case 15 allows single-role legacy PreservedSourcePostHoc",
                "$baseSec = (Get-Content -LiteralPath '" + rstJsonFile.Replace("'", "''", StringComparison.Ordinal) + "' -Raw | ConvertFrom-Json).securityMetadata",
                "$legacySingle = (Get-Content -LiteralPath '" + rstJsonFile.Replace("'", "''", StringComparison.Ordinal) + "' -Raw | ConvertFrom-Json).securityMetadata",
                "$legacySingle.schemaOwnership.owner = 'finvia_test'; $legacySingle.schemaOwnership.aclTuples = @((New-Tuple 'finvia_test' 'public' 'PUBLIC' 'USAGE' $false), (New-Tuple 'finvia_test' 'role' 'finvia_test' 'USAGE' $false), (New-Tuple 'finvia_test' 'role' 'finvia_test' 'CREATE' $false))",
                "Test-SecurityMetadataMatch -SourceSec $legacySingle -RestoredSec $legacySingle -ExpectedRuntimeRole 'finvia_test' -EvidenceOrigin 'PreservedSourcePostHoc'",
                "$badPub = (Get-Content -LiteralPath '" + rstJsonFile.Replace("'", "''", StringComparison.Ordinal) + "' -Raw | ConvertFrom-Json).securityMetadata",
                "$badPub.tables[0].aclTuples += [pscustomobject]@{ grantor='finvia_owner'; granteeKind='public'; grantee='PUBLIC'; privilegeType='SELECT'; isGrantable=$false }",
                "$threw=$false; try { Test-SecurityMetadataMatch -SourceSec $badPub -RestoredSec $badPub -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot' } catch { $threw=$true }",
                "if (-not $threw) { throw 'Case 4 failed' }",
                "$noOwner = (Get-Content -LiteralPath '" + rstJsonFile.Replace("'", "''", StringComparison.Ordinal) + "' -Raw | ConvertFrom-Json).securityMetadata",
                "$noOwner.tables[0].aclTuples = @($noOwner.tables[0].aclTuples | Where-Object { -not ([string]$_.grantee -ceq 'finvia_owner') })",
                "$threw=$false; try { Test-SecurityMetadataMatch -SourceSec $noOwner -RestoredSec $noOwner -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot' } catch { $threw=$true }",
                "if (-not $threw) { throw 'Case 3 failed' }",
                "$badDel = (Get-Content -LiteralPath '" + rstJsonFile.Replace("'", "''", StringComparison.Ordinal) + "' -Raw | ConvertFrom-Json).securityMetadata",
                "$badDel.tables[1].aclTuples += [pscustomobject]@{ grantor='finvia_owner'; granteeKind='role'; grantee='finvia_app'; privilegeType='DELETE'; isGrantable=$false }",
                "$threw=$false; try { Test-SecurityMetadataMatch -SourceSec $badDel -RestoredSec $badDel -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot' } catch { $threw=$true }",
                "if (-not $threw) { throw 'Case 5 failed' }",
                "$badDef = (Get-Content -LiteralPath '" + rstJsonFile.Replace("'", "''", StringComparison.Ordinal) + "' -Raw | ConvertFrom-Json).securityMetadata",
                "$badDef.defaultPrivileges = @([pscustomobject]@{ roleName='finvia_owner'; schemaName='public'; objType='r'; acl='finvia_app=r/finvia_owner'; aclState='explicit'; aclTuples=@([pscustomobject]@{ grantor='finvia_owner'; granteeKind='role'; grantee='finvia_app'; privilegeType='SELECT'; isGrantable=$false }) })",
                "$threw=$false; try { Test-SecurityMetadataMatch -SourceSec $baseSec -RestoredSec $badDef -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot' } catch { $threw=$true }",
                "if (-not $threw) { throw 'Case 10 defaultPriv failed' }",
                "Write-Output 'ACL_MATRIX_OK'"), Encoding.UTF8);

            var (aclExit, aclOut) = RunScript(aclPs1, Array.Empty<string>());
            Assert.True(aclExit == 0, $"ACL canonicalization matrix failed: {aclOut}");
            Assert.Contains("ACL_MATRIX_OK", aclOut, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [SkippableFact]
    public void Get_FinviaPostgresBackupEvidence_fails_closed_without_super_or_bypassrls_or_row_security_off()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 evidence script requires Windows.");

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-pg-rls-guard-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var mockPsqlScript = Path.Combine(tempDir, "psql-ev-mock.ps1");
            File.WriteAllText(mockPsqlScript,
                "Get-Content -LiteralPath $env:FINVIA_MOCK_EV_JSON_FILE -Raw | Write-Output\r\n" +
                "exit 0\r\n",
                Encoding.UTF8);

            var mockPsql = Path.Combine(tempDir, "psql.cmd");
            File.WriteAllText(mockPsql,
                "@echo off\r\n" +
                "powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0psql-ev-mock.ps1\" %*\r\n" +
                "exit /b %ERRORLEVEL%\r\n",
                Encoding.ASCII);

            var evidenceScript = FindScriptPath("Get-FinviaPostgresBackupEvidence.ps1").Replace("'", "''", StringComparison.Ordinal);

            (int Exit, string Out) RunCollectorWithPayload(bool rolSuper, bool rolBypassRls, string rowSecurity, string txReadOnly)
            {
                var (json, _) = BuildValidPostgresEvidenceJson(
                    db: "finvia_restore_check",
                    owner: "finvia_test",
                    migrations: HistoricalThreeMigrations,
                    rolSuper: rolSuper,
                    rolBypassRls: rolBypassRls,
                    rowSecurity: rowSecurity,
                    txReadOnly: txReadOnly);
                var payloadFile = Path.Combine(tempDir, $"payload-{Guid.NewGuid():N}.json");
                File.WriteAllText(payloadFile, JsonSerializer.Serialize(JsonDocument.Parse(json).RootElement), Encoding.UTF8);

                var outFile = Path.Combine(tempDir, $"out-{Guid.NewGuid():N}.json");
                var runPs1 = Path.Combine(tempDir, $"run-ev-{Guid.NewGuid():N}.ps1");
                File.WriteAllText(runPs1, string.Join(Environment.NewLine,
                    "$ErrorActionPreference = 'Stop'",
                    $"$env:FINVIA_MOCK_EV_JSON_FILE = '{payloadFile.Replace("'", "''", StringComparison.Ordinal)}'",
                    $"& '{evidenceScript}' -Database 'finvia_restore_check' -OutputPath '{outFile.Replace("'", "''", StringComparison.Ordinal)}' -PgUser 'postgres' -PsqlPath '{mockPsql.Replace("'", "''", StringComparison.Ordinal)}'"), Encoding.UTF8);
                return RunScript(runPs1, Array.Empty<string>());
            }

            var (noPrivExit, noPrivOut) = RunCollectorWithPayload(rolSuper: false, rolBypassRls: false, rowSecurity: "off", txReadOnly: "on");
            Assert.NotEqual(0, noPrivExit);
            Assert.Contains("lacks rolsuper and rolbypassrls", noPrivOut, StringComparison.Ordinal);

            var (rlsOnExit, rlsOnOut) = RunCollectorWithPayload(rolSuper: false, rolBypassRls: true, rowSecurity: "on", txReadOnly: "on");
            Assert.NotEqual(0, rlsOnExit);
            Assert.Contains("Expected row_security=off", rlsOnOut, StringComparison.Ordinal);

            var (rwExit, rwOut) = RunCollectorWithPayload(rolSuper: true, rolBypassRls: false, rowSecurity: "off", txReadOnly: "off");
            Assert.NotEqual(0, rwExit);
            Assert.Contains("Transaction was not read-only", rwOut, StringComparison.Ordinal);
        }
        finally
        {
            var jLinkCleanup = Path.Combine(tempDir, "j-link");
            if (Directory.Exists(jLinkCleanup))
            {
                Directory.Delete(jLinkCleanup, recursive: false);
            }
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [SkippableFact]
    public void Test_FinviaPostgresRestore_enforces_and_verifies_restricted_staging_directory_acl()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Windows staging directory ACLs require Windows.");

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-stage-acl-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var nativeCsPath = FindScriptPath("FinviaBackupNative.cs").Replace("'", "''", StringComparison.Ordinal);
            var evidenceScriptPath = FindScriptPath("Get-FinviaPostgresBackupEvidence.ps1").Replace("'", "''", StringComparison.Ordinal);
            var restoreScriptPath = FindScriptPath("Test-FinviaPostgresRestore.ps1").Replace("'", "''", StringComparison.Ordinal);
            var restrictedDir = Path.Combine(tempDir, "restricted-stage");
            var inheritedDir = Path.Combine(tempDir, "inherited-stage");
            Directory.CreateDirectory(inheritedDir);

            var runPs1 = Path.Combine(tempDir, "test-acl.ps1");
            File.WriteAllText(runPs1, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                $"if (-not ('Finvia.BackupNative.FsGuard' -as [type])) {{ Add-Type -Path '{nativeCsPath}' }}",
                $"$evAst = [System.Management.Automation.Language.Parser]::ParseFile('{evidenceScriptPath}', [ref]$null, [ref]$null)",
                "$reparseFn = $evAst.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Assert-NoReparsePoint' }, $true)",
                ". ([scriptblock]::Create($reparseFn.Extent.Text))",
                $"$rsAst = [System.Management.Automation.Language.Parser]::ParseFile('{restoreScriptPath}', [ref]$null, [ref]$null)",
                "foreach ($fnName in @('Assert-RestrictedStagingDirectoryAcl', 'New-RestrictedStagingDirectory')) { $fn = $rsAst.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $fnName }, $true); . ([scriptblock]::Create($fn.Extent.Text)) }",
                $"$stagePath = '{restrictedDir.Replace("'", "''", StringComparison.Ordinal)}'",
                "New-RestrictedStagingDirectory -Path $stagePath",
                "$collisionFailed = $false",
                "try { New-RestrictedStagingDirectory -Path $stagePath } catch { if ($_.Exception.Message -match 'ERROR_ALREADY_EXISTS') { $collisionFailed = $true } }",
                "if (-not $collisionFailed) { throw 'Expected ERROR_ALREADY_EXISTS on staging directory collision' }",
                "$acl = [System.IO.Directory]::GetAccessControl($stagePath)",
                "if (-not $acl.AreAccessRulesProtected) { throw 'Expected AreAccessRulesProtected=true' }",
                "$rules = @($acl.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier]))",
                "if ($rules.Count -ne 1) { throw ('Expected exactly 1 ACL rule, got ' + $rules.Count) }",
                "$currentSid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User",
                "if ($rules[0].IdentityReference -ne $currentSid) { throw 'Unexpected SID on staging directory' }",
                "Write-Output 'STAGE_ACL_OK'",
                "$failedInherited = $false",
                $"try {{ Assert-RestrictedStagingDirectoryAcl -Path '{inheritedDir.Replace("'", "''", StringComparison.Ordinal)}' }} catch {{ $failedInherited = $true }}",
                "if (-not $failedInherited) { throw 'Expected inherited directory ACL to be rejected' }",
                "Write-Output 'INHERITED_ACL_REJECTED'"), Encoding.UTF8);

            var (exitCode, output) = RunScript(runPs1, Array.Empty<string>());
            Assert.True(exitCode == 0, $"Expected staging ACL test to succeed: {output}");
            Assert.Contains("STAGE_ACL_OK", output, StringComparison.Ordinal);
            Assert.Contains("INHERITED_ACL_REJECTED", output, StringComparison.Ordinal);
        }
        finally
        {
            var jLinkCleanup = Path.Combine(tempDir, "j-link");
            if (Directory.Exists(jLinkCleanup))
            {
                Directory.Delete(jLinkCleanup, recursive: false);
            }
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [SkippableFact]
    public void New_FinviaPostgresConsistentBackup_shared_snapshot_orchestration_and_failures()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 consistent backup scripts require Windows.");

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-pg-snap-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var outDir = Path.Combine(tempDir, "out");
            Directory.CreateDirectory(outDir);

            var snapshotId = "00000003-00000042-1";
            var (valid5Json, _) = BuildValidPostgresEvidenceJson(
                db: "finvia_test",
                owner: "finvia_owner",
                migrations: CurrentFiveMigrations,
                evidenceOrigin: "BackupSnapshot",
                importedSnapshotId: snapshotId);
            var (wrong3Json, _) = BuildValidPostgresEvidenceJson(
                db: "finvia_test",
                owner: "finvia_owner",
                migrations: HistoricalThreeMigrations,
                evidenceOrigin: "BackupSnapshot",
                importedSnapshotId: snapshotId);

            var valid5File = Path.Combine(tempDir, "ev5.json");
            var wrong3File = Path.Combine(tempDir, "ev3.json");
            File.WriteAllText(valid5File, JsonSerializer.Serialize(JsonDocument.Parse(valid5Json).RootElement), Encoding.UTF8);
            File.WriteAllText(wrong3File, JsonSerializer.Serialize(JsonDocument.Parse(wrong3Json).RootElement), Encoding.UTF8);

            var callLogPath = Path.Combine(tempDir, "snap-calls.log");
            var snapActiveFlag = Path.Combine(tempDir, "snapshot-active.flag");
            var mockPsql = Path.Combine(tempDir, "psql.cmd");
            var mockPgDump = Path.Combine(tempDir, "pg_dump.cmd");
            var mockPgRestore = Path.Combine(tempDir, "pg_restore.cmd");

            var mockPsqlPs1 = Path.Combine(tempDir, "psql-snap-mock.ps1");
            File.WriteAllText(mockPsqlPs1,
                "$AllArgs = $args\r\n" +
                "$joined = $AllArgs -join ' '\r\n" +
                $"Add-Content -LiteralPath '{callLogPath.Replace("'", "''", StringComparison.Ordinal)}' -Value ('PSQL ' + $joined)\r\n" +
                "if ($joined -match '(^|\\s)-f\\s+([^\\s]+)') {\r\n" +
                "  $sqlFile = $Matches[2].Trim('\"', \"'\")\r\n" +
                "  $sqlText = Get-Content -LiteralPath $sqlFile -Raw\r\n" +
                "  if ($env:FINVIA_MOCK_EV_SLEEP -and [int]$env:FINVIA_MOCK_EV_SLEEP -gt 0) { Start-Sleep -Seconds ([int]$env:FINVIA_MOCK_EV_SLEEP) }\r\n" +
                "  if ($env:FINVIA_MOCK_SNAP_IMPORT_FAIL -eq '1') { [Console]::Error.WriteLine('ERROR: invalid snapshot identifier'); exit 1 }\r\n" +
                $"  if (-not (Test-Path -LiteralPath '{snapActiveFlag.Replace("'", "''", StringComparison.Ordinal)}')) {{ [Console]::Error.WriteLine('Snapshot expired before evidence collection'); exit 1 }}\r\n" +
                $"  if ($sqlText -notmatch \"SET TRANSACTION SNAPSHOT '{snapshotId}';\") {{ [Console]::Error.WriteLine('Missing SET TRANSACTION SNAPSHOT'); exit 1 }}\r\n" +
                "  if ($env:FINVIA_MOCK_BIG_STDERR -eq '1') { [Console]::Error.WriteLine(('E' * 262144)) }\r\n" +
                "  if ($env:FINVIA_MOCK_EV_WRONG_MIG -eq '1') {\r\n" +
                $"    Get-Content -LiteralPath '{wrong3File.Replace("'", "''", StringComparison.Ordinal)}' -Raw | Write-Output\r\n" +
                "  } else {\r\n" +
                $"    Get-Content -LiteralPath '{valid5File.Replace("'", "''", StringComparison.Ordinal)}' -Raw | Write-Output\r\n" +
                "  }\r\n" +
                "  exit 0\r\n" +
                "}\r\n" +
                "while ($null -ne ($line = [Console]::In.ReadLine())) {\r\n" +
                "  if ($line -match 'pg_export_snapshot') {\r\n" +
                "    if ($env:FINVIA_MOCK_SNAP_SLEEP -and [int]$env:FINVIA_MOCK_SNAP_SLEEP -gt 0) { Start-Sleep -Seconds ([int]$env:FINVIA_MOCK_SNAP_SLEEP) }\r\n" +
                "    if ($env:FINVIA_MOCK_SNAP_FAIL -eq '1') { [Console]::Error.WriteLine('snapshot export denied'); exit 1 }\r\n" +
                $"    [System.IO.File]::WriteAllText('{snapActiveFlag.Replace("'", "''", StringComparison.Ordinal)}', 'ACTIVE')\r\n" +
                "    if ($env:FINVIA_MOCK_SNAP_NOPRIV -eq '1') {\r\n" +
                $"      [Console]::Out.WriteLine('finvia_test|postgres|127.0.0.1|5432|f|f|{snapshotId}')\r\n" +
                "    } else {\r\n" +
                $"      [Console]::Out.WriteLine('finvia_test|postgres|127.0.0.1|5432|t|f|{snapshotId}')\r\n" +
                "    }\r\n" +
                "    [Console]::Out.Flush()\r\n" +
                "    if ($env:FINVIA_MOCK_SNAP_DROP_AFTER_EXPORT -eq '1') {\r\n" +
                $"      if (Test-Path -LiteralPath '{snapActiveFlag.Replace("'", "''", StringComparison.Ordinal)}') {{ Remove-Item -LiteralPath '{snapActiveFlag.Replace("'", "''", StringComparison.Ordinal)}' -Force }}\r\n" +
                "      exit 0\r\n" +
                "    }\r\n" +
                "  }\r\n" +
                "  if ($line -match '^COMMIT;|^ROLLBACK;') {\r\n" +
                $"    if (Test-Path -LiteralPath '{snapActiveFlag.Replace("'", "''", StringComparison.Ordinal)}') {{ Remove-Item -LiteralPath '{snapActiveFlag.Replace("'", "''", StringComparison.Ordinal)}' -Force }}\r\n" +
                "  }\r\n" +
                "  if ($line -match '^\\\\q$') { exit 0 }\r\n" +
                "}\r\n" +
                "exit 0\r\n",
                Encoding.UTF8);

            File.WriteAllText(mockPsql,
                "@echo off\r\n" +
                "powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0psql-snap-mock.ps1\" %*\r\n" +
                "exit /b %ERRORLEVEL%\r\n",
                Encoding.ASCII);

            var mockPgDumpPs1 = Path.Combine(tempDir, "pgdump-mock.ps1");
            File.WriteAllText(mockPgDumpPs1,
                "$AllArgs = $args\r\n" +
                "$joined = $AllArgs -join ' '\r\n" +
                $"Add-Content -LiteralPath '{callLogPath.Replace("'", "''", StringComparison.Ordinal)}' -Value ('PGDUMP ' + $joined)\r\n" +
                "if ($env:FINVIA_MOCK_PGDUMP_SLEEP -and [int]$env:FINVIA_MOCK_PGDUMP_SLEEP -gt 0) { Start-Sleep -Seconds ([int]$env:FINVIA_MOCK_PGDUMP_SLEEP) }\r\n" +
                $"if (-not (Test-Path -LiteralPath '{snapActiveFlag.Replace("'", "''", StringComparison.Ordinal)}')) {{ [Console]::Error.WriteLine('Snapshot expired before pg_dump'); exit 1 }}\r\n" +
                $"if ($joined -notmatch '--snapshot={snapshotId}') {{ [Console]::Error.WriteLine('Missing --snapshot'); exit 1 }}\r\n" +
                "if ($env:FINVIA_MOCK_DROP_FOREIGN -eq '1') {\r\n" +
                $"  $sd = Get-ChildItem -LiteralPath '{outDir.Replace("'", "''", StringComparison.Ordinal)}' -Directory -Filter '.finvia-stage-*' -Force | Sort-Object CreationTimeUtc | Select-Object -Last 1\r\n" +
                "  if ($sd) { [System.IO.File]::WriteAllText((Join-Path $sd.FullName 'foreign.txt'), 'KEEP_ME') }\r\n" +
                "}\r\n" +
                "if ($env:FINVIA_MOCK_BIG_STDERR -eq '1') { [Console]::Error.WriteLine(('D' * 262144)) }\r\n" +
                "if ($env:FINVIA_MOCK_PGDUMP_FAIL -eq '1') { [Console]::Error.WriteLine('pg_dump failed'); exit 1 }\r\n" +
                "$bytes = [byte[]](0x50,0x47,0x44,0x4D,0x50,0x00,0x0A,0x0D,0xFF,0x80,0x7F,0x4F,0x4B)\r\n" +
                "$stdout = [Console]::OpenStandardOutput()\r\n" +
                "$stdout.Write($bytes, 0, $bytes.Length)\r\n" +
                "$stdout.Flush()\r\n" +
                "exit 0\r\n",
                Encoding.UTF8);

            File.WriteAllText(mockPgDump,
                "@echo off\r\n" +
                "powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0pgdump-mock.ps1\" %*\r\n" +
                "exit /b %ERRORLEVEL%\r\n",
                Encoding.ASCII);

            var pgRestoreCountFile = Path.Combine(tempDir, "pgrestore-count.txt");
            var mockPgRestorePs1 = Path.Combine(tempDir, "pgrestore-mock.ps1");
            File.WriteAllText(mockPgRestorePs1,
                $"$cntFile = '{pgRestoreCountFile.Replace("'", "''", StringComparison.Ordinal)}'\r\n" +
                "$cnt = 0\r\n" +
                "if (Test-Path -LiteralPath $cntFile) { $cnt = [int](Get-Content -LiteralPath $cntFile -Raw) }\r\n" +
                "$cnt++\r\n" +
                "[System.IO.File]::WriteAllText($cntFile, [string]$cnt)\r\n" +
                "if ($env:FINVIA_MOCK_PGRESTORE_SLEEP_CALL -and ([int]$env:FINVIA_MOCK_PGRESTORE_SLEEP_CALL -eq $cnt)) { Start-Sleep -Seconds 15 }\r\n" +
                "if ($env:FINVIA_MOCK_PGRESTORE_FAIL_LIST -eq '1') { [Console]::Error.WriteLine('list failed'); exit 1 }\r\n" +
                "Write-Output '; Archive created'\r\n" +
                "if ($env:FINVIA_MOCK_PGRESTORE_EMPTY_LIST -eq '1') { exit 0 }\r\n" +
                "for ($i = 1; $i -le 10; $i++) { Write-Output (\"$i; 100$i 200$i TABLE public tbl_$i finvia_owner\") }\r\n" +
                "exit 0\r\n",
                Encoding.UTF8);

            File.WriteAllText(mockPgRestore,
                "@echo off\r\n" +
                "powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0pgrestore-mock.ps1\" %*\r\n" +
                "exit /b %ERRORLEVEL%\r\n",
                Encoding.ASCII);

            var backupScript = FindScriptPath("New-FinviaPostgresConsistentBackup.ps1").Replace("'", "''", StringComparison.Ordinal);
            var evidenceScript = FindScriptPath("Get-FinviaPostgresBackupEvidence.ps1").Replace("'", "''", StringComparison.Ordinal);
            var nativeCsPath = FindScriptPath("FinviaBackupNative.cs").Replace("'", "''", StringComparison.Ordinal);

            (int Exit, string Out, string Calls) RunBackup(
                bool snapFail = false,
                bool snapNoPriv = false,
                bool snapDropAfterExport = false,
                bool snapImportFail = false,
                bool pgDumpFail = false,
                bool wrongMig = false,
                bool bigStderr = false,
                bool dropForeign = false,
                bool pgRestoreFailList = false,
                bool pgRestoreEmptyList = false,
                int pgRestoreSleepCall = 0,
                int snapSleep = 0,
                int dumpSleep = 0,
                int evSleep = 0,
                int snapTimeout = 30,
                int dumpTimeout = 120,
                int evTimeout = 120,
                int manTimeout = 60,
                int overallTimeout = 300,
                int postPublishDelayMs = 0)
            {
                if (File.Exists(callLogPath)) { File.Delete(callLogPath); }
                if (File.Exists(snapActiveFlag)) { File.Delete(snapActiveFlag); }
                if (File.Exists(pgRestoreCountFile)) { File.Delete(pgRestoreCountFile); }

                var runPs1 = Path.Combine(tempDir, $"run-snap-{Guid.NewGuid():N}.ps1");
                File.WriteAllText(runPs1, string.Join(Environment.NewLine,
                    "$ErrorActionPreference = 'Stop'",
                    "[Environment]::SetEnvironmentVariable('PGPASSWORD', 'prior-sentinel-value', 'Process')",
                    $"$env:FINVIA_MOCK_SNAP_FAIL = '{(snapFail ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_SNAP_NOPRIV = '{(snapNoPriv ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_SNAP_DROP_AFTER_EXPORT = '{(snapDropAfterExport ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_SNAP_IMPORT_FAIL = '{(snapImportFail ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_PGDUMP_FAIL = '{(pgDumpFail ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_EV_WRONG_MIG = '{(wrongMig ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_BIG_STDERR = '{(bigStderr ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_DROP_FOREIGN = '{(dropForeign ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_PGRESTORE_FAIL_LIST = '{(pgRestoreFailList ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_PGRESTORE_EMPTY_LIST = '{(pgRestoreEmptyList ? "1" : "0")}'",
                    $"$env:FINVIA_MOCK_PGRESTORE_SLEEP_CALL = '{pgRestoreSleepCall}'",
                    $"$env:FINVIA_MOCK_SNAP_SLEEP = '{snapSleep}'",
                    $"$env:FINVIA_MOCK_PGDUMP_SLEEP = '{dumpSleep}'",
                    $"$env:FINVIA_MOCK_EV_SLEEP = '{evSleep}'",
                    "$pw = ConvertTo-SecureString 'mock-admin-secret' -AsPlainText -Force",
                    "$exitErr = $null",
                    $"try {{ & '{backupScript}' -Database 'finvia_test' -OutputDirectory '{outDir.Replace("'", "''", StringComparison.Ordinal)}' -PgUser 'postgres' -AdminPassword $pw -PsqlPath '{mockPsql.Replace("'", "''", StringComparison.Ordinal)}' -PgDumpPath '{mockPgDump.Replace("'", "''", StringComparison.Ordinal)}' -PgRestorePath '{mockPgRestore.Replace("'", "''", StringComparison.Ordinal)}' -SnapshotExportTimeoutSeconds {snapTimeout} -PgDumpTimeoutSeconds {dumpTimeout} -EvidenceCollectionTimeoutSeconds {evTimeout} -ManifestTimeoutSeconds {manTimeout} -OverallTimeoutSeconds {overallTimeout} -PostPublishDelayMs {postPublishDelayMs} }} catch {{ $exitErr = $_ }}",
                    "$restoredEnv = [Environment]::GetEnvironmentVariable('PGPASSWORD', 'Process')",
                    "if ($restoredEnv -cne 'prior-sentinel-value') { throw ('PGPASSWORD was not restored: ' + $restoredEnv) }",
                    "Write-Output 'ENV_RESTORED_OK'",
                    "if ($exitErr) { throw $exitErr }"), Encoding.UTF8);

                var (exitCode, output) = RunScript(runPs1, Array.Empty<string>());
                var calls = File.Exists(callLogPath) ? File.ReadAllText(callLogPath, Encoding.UTF8) : string.Empty;
                return (exitCode, output, calls);
            }

            // Pre-existing file in outDir must never be deleted or overwritten by any failure or success run.
            var existingFile = Path.Combine(outDir, "existing-keep.txt");
            File.WriteAllText(existingFile, "PRE_EXISTING", Encoding.UTF8);

            // 1. Exporter timeout.
            var (stExit, stOut, _) = RunBackup(snapSleep: 3, snapTimeout: 1);
            Assert.NotEqual(0, stExit);
            Assert.Contains("Timed out waiting for PostgreSQL snapshot export", stOut, StringComparison.Ordinal);
            Assert.Contains("ENV_RESTORED_OK", stOut, StringComparison.Ordinal);
            Assert.DoesNotContain("POSTGRES_CONSISTENT_BACKUP_CREATED", stOut, StringComparison.Ordinal);

            // 2. pg_dump timeout.
            var (dtExit, dtOut, _) = RunBackup(dumpSleep: 3, dumpTimeout: 1);
            Assert.NotEqual(0, dtExit);
            Assert.Contains("timed out", dtOut, StringComparison.Ordinal);
            Assert.Contains("ENV_RESTORED_OK", dtOut, StringComparison.Ordinal);
            Assert.DoesNotContain("POSTGRES_CONSISTENT_BACKUP_CREATED", dtOut, StringComparison.Ordinal);

            // 3. Evidence collector timeout.
            var (etExit, etOut, _) = RunBackup(evSleep: 3, evTimeout: 1);
            Assert.NotEqual(0, etExit);
            Assert.Contains("timed out", etOut, StringComparison.Ordinal);
            Assert.Contains("ENV_RESTORED_OK", etOut, StringComparison.Ordinal);
            Assert.DoesNotContain("POSTGRES_CONSISTENT_BACKUP_CREATED", etOut, StringComparison.Ordinal);

            // 3b. Overall deadline exhaustion.
            var (ovExit, ovOut, _) = RunBackup(dumpSleep: 3, overallTimeout: 2);
            Assert.NotEqual(0, ovExit);
            Assert.Contains("timed out", ovOut, StringComparison.Ordinal);
            Assert.DoesNotContain("POSTGRES_CONSISTENT_BACKUP_CREATED", ovOut, StringComparison.Ordinal);

            // 3c. Manifest generation timeout (1st pg_restore --list call).
            var (mgtExit, mgtOut, _) = RunBackup(pgRestoreSleepCall: 1, manTimeout: 5);
            Assert.NotEqual(0, mgtExit);
            Assert.True(mgtOut.Contains("Manifest generation timed out.", StringComparison.Ordinal), $"Expected manifest generation timeout, got: {mgtOut}");
            Assert.DoesNotContain("POSTGRES_CONSISTENT_BACKUP_CREATED", mgtOut, StringComparison.Ordinal);

            // 3d. Manifest verification timeout (2nd pg_restore --list call; 5s gives call 1 ample startup headroom while call 2 sleeps 15s).
            var (mvtExit, mvtOut, _) = RunBackup(pgRestoreSleepCall: 2, manTimeout: 5);
            Assert.NotEqual(0, mvtExit);
            Assert.Equal("2", File.ReadAllText(pgRestoreCountFile, Encoding.UTF8).Trim());
            Assert.True(mvtOut.Contains("Manifest verification timed out.", StringComparison.Ordinal), $"Expected manifest verification timeout, got: {mvtOut}");
            Assert.DoesNotContain("POSTGRES_CONSISTENT_BACKUP_CREATED", mvtOut, StringComparison.Ordinal);

            // 4. Exporter termination during consumer execution.
            var (drpExit, drpOut, _) = RunBackup(snapDropAfterExport: true);
            Assert.NotEqual(0, drpExit);
            Assert.True(
                drpOut.Contains("exited prematurely", StringComparison.Ordinal) ||
                drpOut.Contains("Snapshot expired before pg_dump", StringComparison.Ordinal) ||
                drpOut.Contains("exited before evidence collection", StringComparison.Ordinal),
                $"Unexpected exporter-drop output: {drpOut}");
            Assert.DoesNotContain("POSTGRES_CONSISTENT_BACKUP_CREATED", drpOut, StringComparison.Ordinal);

            // 5. Snapshot import failure.
            var (impExit, impOut, _) = RunBackup(snapImportFail: true);
            Assert.NotEqual(0, impExit);
            Assert.Contains("invalid snapshot identifier", impOut, StringComparison.Ordinal);
            Assert.DoesNotContain("POSTGRES_CONSISTENT_BACKUP_CREATED", impOut, StringComparison.Ordinal);

            // 6. BackupSnapshot without SnapshotId rejected by evidence collector.
            var noSnapOutPath = Path.Combine(tempDir, "nosnap.json");
            var (nsExit, nsOut) = RunScript(evidenceScript, ["-Database", "finvia_test", "-OutputPath", noSnapOutPath, "-EvidenceOrigin", "BackupSnapshot"]);
            Assert.NotEqual(0, nsExit);
            Assert.Contains("requires a valid exported -SnapshotId", nsOut, StringComparison.Ordinal);

            // 7. Foreign file in incomplete staging dir is preserved (incomplete staging dir preserved, zero published dirs).
            var (ffExit, ffOut, _) = RunBackup(pgDumpFail: true, dropForeign: true);
            Assert.NotEqual(0, ffExit);
            Assert.Contains("pg_dump --snapshot=", ffOut, StringComparison.Ordinal);
            Assert.Contains("INCOMPLETE_BACKUP_STAGING_PRESERVED", ffOut, StringComparison.Ordinal);
            var preservedForeign = Directory.GetFiles(outDir, "foreign.txt", SearchOption.AllDirectories);
            Assert.Single(preservedForeign);
            Assert.Empty(Directory.GetDirectories(outDir, "finvia_test-*"));

            // 8. Manifest generation failure after snapshot commit preserves incomplete staging dir and emits no success marker.
            var (mgExit, mgOut, _) = RunBackup(pgRestoreFailList: true);
            Assert.NotEqual(0, mgExit);
            Assert.DoesNotContain("POSTGRES_CONSISTENT_BACKUP_CREATED", mgOut, StringComparison.Ordinal);
            Assert.Empty(Directory.GetDirectories(outDir, "finvia_test-*"));

            // 9. Manifest verification failure preserves incomplete staging dir and emits no success marker.
            var (mvExit, mvOut, _) = RunBackup(pgRestoreEmptyList: true);
            Assert.NotEqual(0, mvExit);
            Assert.DoesNotContain("POSTGRES_CONSISTENT_BACKUP_CREATED", mvOut, StringComparison.Ordinal);
            Assert.Empty(Directory.GetDirectories(outDir, "finvia_test-*"));

            // 10. Insufficient privilege on snapshot session stops before pg_dump.
            var (npExit, npOut, npCalls) = RunBackup(snapNoPriv: true);
            Assert.NotEqual(0, npExit);
            Assert.Contains("lacks rolsuper and rolbypassrls", npOut, StringComparison.Ordinal);
            Assert.DoesNotContain("PGDUMP", npCalls, StringComparison.Ordinal);

            // 11. Wrong migration profile (3 instead of 5) fails closed.
            var (wmExit, wmOut, _) = RunBackup(wrongMig: true);
            Assert.NotEqual(0, wmExit);
            Assert.Contains("Migration mismatch", wmOut, StringComparison.Ordinal);

            // 12. Exact filename collision & publication destination collision checks via FsGuard.
            var collisionFile = Path.Combine(tempDir, "collide.txt");
            File.WriteAllText(collisionFile, "ORIGINAL", Encoding.UTF8);
            var pubTarget = Path.Combine(tempDir, "existing-pub-dir");
            Directory.CreateDirectory(pubTarget);
            var stageSrc = Path.Combine(tempDir, "stage-src-dir");
            Directory.CreateDirectory(stageSrc);
            var colPs1 = Path.Combine(tempDir, "test-collisions.ps1");
            File.WriteAllText(colPs1, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                $"if (-not ('Finvia.BackupNative.FsGuard' -as [type])) {{ Add-Type -Path '{nativeCsPath}' }}",
                "$fileCol = $false",
                $"try {{ [Finvia.BackupNative.FsGuard]::WriteCreateOnlyUtf8File('{collisionFile.Replace("'", "''", StringComparison.Ordinal)}', 'OVERWRITE') }} catch {{ $fileCol = $true }}",
                "if (-not $fileCol) { throw 'Expected WriteCreateOnlyUtf8File to refuse existing file' }",
                "$pubCol = $false",
                $"try {{ [System.IO.Directory]::Move('{stageSrc.Replace("'", "''", StringComparison.Ordinal)}', '{pubTarget.Replace("'", "''", StringComparison.Ordinal)}') }} catch {{ $pubCol = $true }}",
                "if (-not $pubCol) { throw 'Expected Directory.Move to refuse existing publication target' }",
                "Write-Output 'COLLISIONS_REFUSED'"), Encoding.UTF8);
            var (colExit, colOut) = RunScript(colPs1, Array.Empty<string>());
            Assert.True(colExit == 0, $"Collision test failed: {colOut}");
            Assert.Contains("COLLISIONS_REFUSED", colOut, StringComparison.Ordinal);
            Assert.Equal("ORIGINAL", File.ReadAllText(collisionFile, Encoding.UTF8));

            // 13. Verified Job Object process-tree termination (parent + spawned descendant).
            var pidFile = Path.Combine(tempDir, "descendant-pid.txt");
            var treePs1 = Path.Combine(tempDir, "test-jobtree.ps1");
            File.WriteAllText(treePs1, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                $"if (-not ('Finvia.BackupNative.JobContainedProcess' -as [type])) {{ Add-Type -Path '{nativeCsPath}' }}",
                "$ps = Join-Path $env:SystemRoot 'System32\\WindowsPowerShell\\v1.0\\powershell.exe'",
                $"$childCmd = \"`$c = Start-Process -FilePath '$ps' -ArgumentList '-NoProfile','-Command','Start-Sleep -Seconds 60' -PassThru -WindowStyle Hidden; [System.IO.File]::WriteAllText('{pidFile.Replace("'", "''", StringComparison.Ordinal)}', [string]`$c.Id); Start-Sleep -Seconds 60\"",
                "$jp = [Finvia.BackupNative.JobContainedProcess]::Start($ps, \"-NoProfile -Command `\"$childCmd`\"\")",
                "try {",
                $"  for ($i = 0; $i -lt 50; $i++) {{ if (Test-Path -LiteralPath '{pidFile.Replace("'", "''", StringComparison.Ordinal)}') {{ break }}; Start-Sleep -Milliseconds 100 }}",
                $"  $descPid = [int](Get-Content -LiteralPath '{pidFile.Replace("'", "''", StringComparison.Ordinal)}' -Raw)",
                "  $jp.TerminateAndVerify(3000)",
                "  if ($jp.GetActiveJobProcessCount() -ne 0) { throw 'Expected ActiveProcesses=0 after TerminateAndVerify' }",
                "  Start-Sleep -Milliseconds 200",
                "  $alive = Get-Process -Id $descPid -ErrorAction SilentlyContinue",
                "  if ($alive) { throw ('Descendant process survived Job Object termination: ' + $descPid) }",
                "  Write-Output 'JOB_TREE_TERMINATED'",
                "} finally { $jp.Dispose() }"), Encoding.UTF8);
            var (jtExit, jtOut) = RunScript(treePs1, Array.Empty<string>());
            Assert.True(jtExit == 0, $"Job tree test failed: {jtOut}");
            Assert.Contains("JOB_TREE_TERMINATED", jtOut, StringComparison.Ordinal);

            // 14. Excessive stderr (256 KB) + exact binary byte preservation + full complete-directory publication!
            var (okExit, okOut, okCalls) = RunBackup(bigStderr: true);
            Assert.True(okExit == 0, $"Expected shared-snapshot backup with big stderr to succeed: {okOut}");
            Assert.Contains($"POSTGRES_CONSISTENT_BACKUP_CREATED: db=finvia_test snapshotId={snapshotId}", okOut, StringComparison.Ordinal);
            Assert.Contains("ENV_RESTORED_OK", okOut, StringComparison.Ordinal);
            Assert.Contains($"--snapshot={snapshotId}", okCalls, StringComparison.Ordinal);
            Assert.False(File.Exists(snapActiveFlag), "Expected snapshot-exporting transaction to be committed and closed.");
            Assert.Equal("PRE_EXISTING", File.ReadAllText(existingFile, Encoding.UTF8));

            var publishedDirs = Directory.GetDirectories(outDir, "finvia_test-*");
            Assert.Single(publishedDirs);
            var pubDir = publishedDirs[0];
            var dumpFiles = Directory.GetFiles(pubDir, "*.dump");
            var evFiles = Directory.GetFiles(pubDir, "*.evidence.json");
            var manFiles = Directory.GetFiles(pubDir, "*.manifest.json");
            Assert.Single(dumpFiles);
            Assert.Single(evFiles);
            Assert.Single(manFiles);

            byte[] expectedBinary = [0x50, 0x47, 0x44, 0x4D, 0x50, 0x00, 0x0A, 0x0D, 0xFF, 0x80, 0x7F, 0x4F, 0x4B];
            Assert.Equal(expectedBinary, File.ReadAllBytes(dumpFiles[0]));

            // 15. Deterministic overall deadline expiry immediately after publication: directory & all 3 artifacts preserved,
            // exact published path reported, no success marker emitted, and failure reported.
            Directory.Delete(pubDir, recursive: true);
            var (pubDeadExit, pubDeadOut, _) = RunBackup(overallTimeout: 12, postPublishDelayMs: 12500);
            Assert.NotEqual(0, pubDeadExit);
            Assert.DoesNotContain("POSTGRES_CONSISTENT_BACKUP_CREATED", pubDeadOut, StringComparison.Ordinal);
            Assert.Contains("ENV_RESTORED_OK", pubDeadOut, StringComparison.Ordinal);

            var deadlinePubDirs = Directory.GetDirectories(outDir, "finvia_test-*");
            Assert.Single(deadlinePubDirs);
            var deadlinePubDir = deadlinePubDirs[0];
            var unwrappedDeadOut = pubDeadOut.Replace("\r\n", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal);
            var spaceCollapsedDeadOut = System.Text.RegularExpressions.Regex.Replace(pubDeadOut, @"\s+", " ");
            Assert.Contains("Overall deadline expired after publication", spaceCollapsedDeadOut, StringComparison.Ordinal);
            Assert.Contains(deadlinePubDir, unwrappedDeadOut, StringComparison.Ordinal);
            Assert.Contains("directory preserved for owner inspection.", spaceCollapsedDeadOut, StringComparison.Ordinal);
            var deadDumpFiles = Directory.GetFiles(deadlinePubDir, "*.dump");
            var deadEvFiles = Directory.GetFiles(deadlinePubDir, "*.evidence.json");
            var deadManFiles = Directory.GetFiles(deadlinePubDir, "*.manifest.json");
            Assert.Empty(Directory.GetDirectories(deadlinePubDir));
            Assert.Equal(3, Directory.GetFiles(deadlinePubDir).Length);
            Assert.Single(deadDumpFiles);
            Assert.Single(deadEvFiles);
            Assert.Single(deadManFiles);

            var deadBaseName = Path.GetFileName(deadlinePubDir);
            Assert.Equal($"{deadBaseName}.dump", Path.GetFileName(deadDumpFiles[0]));
            Assert.Equal($"{deadBaseName}.evidence.json", Path.GetFileName(deadEvFiles[0]));
            Assert.Equal($"{deadBaseName}.manifest.json", Path.GetFileName(deadManFiles[0]));

            var deadDumpBytes = File.ReadAllBytes(deadDumpFiles[0]);
            Assert.Equal(expectedBinary, deadDumpBytes);
            var deadDumpSha = Convert.ToHexString(SHA256.HashData(deadDumpBytes));

            var deadEvBytes = File.ReadAllBytes(deadEvFiles[0]);
            var deadEvSha = Convert.ToHexString(SHA256.HashData(deadEvBytes));
            using var deadEvDoc = JsonDocument.Parse(deadEvBytes);
            var deadEvRoot = deadEvDoc.RootElement;
            var deadCapturedAt = deadEvRoot.GetProperty("capturedAtUtc").GetString();
            Assert.False(string.IsNullOrWhiteSpace(deadCapturedAt));
            Assert.True(DateTimeOffset.TryParseExact(deadCapturedAt, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _));

            // Independently derive expected evidence JSON bytes and SHA-256 from the controlled synthetic fixture (valid5File)
            // plus the run's capturedAtUtc timestamp, rather than hashing the published file twice.
            var expectedEvOutPath = Path.Combine(tempDir, "expected-dead-evidence.json");
            var expectedEvPs1 = Path.Combine(tempDir, "build-expected-ev.ps1");
            File.WriteAllText(expectedEvPs1, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                $"$payload = Get-Content -LiteralPath '{valid5File.Replace("'", "''", StringComparison.Ordinal)}' -Raw | ConvertFrom-Json",
                "$ev = [ordered]@{",
                "  format = 'finvia-postgres-evidence-v1'",
                "  evidenceOrigin = 'BackupSnapshot'",
                $"  capturedAtUtc = '{deadCapturedAt!.Replace("'", "''", StringComparison.Ordinal)}'",
                "  connection = $payload.connection",
                "  migrations = @($payload.migrations)",
                "  tableDigests = @($payload.tableDigests)",
                "  aggregateSha256 = $payload.aggregateSha256",
                "  securityMetadata = $payload.securityMetadata",
                "}",
                "$json = $ev | ConvertTo-Json -Depth 12",
                $"$bytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes($json)",
                $"[System.IO.File]::WriteAllBytes('{expectedEvOutPath.Replace("'", "''", StringComparison.Ordinal)}', $bytes)"), Encoding.UTF8);
            var (evBuildExit, evBuildOut) = RunScript(expectedEvPs1, Array.Empty<string>());
            Assert.True(evBuildExit == 0, $"Failed to build independent expected evidence bytes: {evBuildOut}");
            var expectedEvBytes = File.ReadAllBytes(expectedEvOutPath);
            var expectedEvSha = Convert.ToHexString(SHA256.HashData(expectedEvBytes));
            Assert.Equal(expectedEvSha, deadEvSha);
            Assert.Equal(expectedEvBytes, deadEvBytes);
            Assert.Equal("finvia-postgres-evidence-v1", deadEvRoot.GetProperty("format").GetString());
            Assert.Equal("BackupSnapshot", deadEvRoot.GetProperty("evidenceOrigin").GetString());
            var deadEvConn = deadEvRoot.GetProperty("connection");
            Assert.Equal("finvia_test", deadEvConn.GetProperty("currentDatabase").GetString());
            Assert.Equal(snapshotId, deadEvConn.GetProperty("importedSnapshotId").GetString());
            var deadEvMigs = deadEvRoot.GetProperty("migrations").EnumerateArray().Select(x => x.GetString()).ToArray();
            Assert.Equal(CurrentFiveMigrations, deadEvMigs);
            var deadEvAggSha = deadEvRoot.GetProperty("aggregateSha256").GetString();
            Assert.False(string.IsNullOrWhiteSpace(deadEvAggSha));
            Assert.Equal(64, deadEvAggSha!.Length);

            var deadManBytes = File.ReadAllBytes(deadManFiles[0]);
            using var deadManDoc = JsonDocument.Parse(deadManBytes);
            var deadManRoot = deadManDoc.RootElement;
            Assert.Equal("finvia-backup-manifest-v2", deadManRoot.GetProperty("schemaVersion").GetString());
            Assert.Equal("PostgreSql", deadManRoot.GetProperty("provider").GetString());
            Assert.Equal("finvia_test", deadManRoot.GetProperty("databaseIdentity").GetString());
            Assert.Equal("BackupSnapshot", deadManRoot.GetProperty("evidenceOrigin").GetString());
            Assert.Equal(snapshotId, deadManRoot.GetProperty("snapshotId").GetString());
            Assert.Equal(Path.GetFileName(deadDumpFiles[0]), deadManRoot.GetProperty("artifactFileName").GetString());
            Assert.Equal(deadDumpBytes.Length, deadManRoot.GetProperty("artifactSizeBytes").GetInt64());
            Assert.Equal(deadDumpSha, deadManRoot.GetProperty("artifactSha256").GetString(), StringComparer.OrdinalIgnoreCase);
            Assert.Equal(10, deadManRoot.GetProperty("archiveEntryCount").GetInt32());
            var deadManMigs = deadManRoot.GetProperty("migrations").EnumerateArray().Select(x => x.GetString()).ToArray();
            Assert.Equal(CurrentFiveMigrations, deadManMigs);
            Assert.Equal(deadEvAggSha, deadManRoot.GetProperty("logicalDataChecksum").GetString(), StringComparer.OrdinalIgnoreCase);

            static string CanonTok(string v) => $"{Encoding.UTF8.GetByteCount(v)}:{v};";
            var canonSb = new StringBuilder();
            canonSb.Append(CanonTok("schemaVersion")).Append(CanonTok(deadManRoot.GetProperty("schemaVersion").GetString()!));
            canonSb.Append(CanonTok("provider")).Append(CanonTok(deadManRoot.GetProperty("provider").GetString()!));
            canonSb.Append(CanonTok("databaseIdentity")).Append(CanonTok(deadManRoot.GetProperty("databaseIdentity").GetString()!));
            canonSb.Append(CanonTok("evidenceOrigin")).Append(CanonTok(deadManRoot.GetProperty("evidenceOrigin").GetString()!));
            canonSb.Append(CanonTok("artifactFileName")).Append(CanonTok(deadManRoot.GetProperty("artifactFileName").GetString()!));
            canonSb.Append(CanonTok("artifactSizeBytes")).Append(CanonTok(deadManRoot.GetProperty("artifactSizeBytes").GetInt64().ToString(CultureInfo.InvariantCulture)));
            canonSb.Append(CanonTok("artifactSha256")).Append(CanonTok(deadManRoot.GetProperty("artifactSha256").GetString()!));
            canonSb.Append(CanonTok("archiveEntryCount")).Append(CanonTok(deadManRoot.GetProperty("archiveEntryCount").GetInt32().ToString(CultureInfo.InvariantCulture)));
            canonSb.Append(CanonTok("migrations")).Append(CanonTok(deadManMigs.Length.ToString(CultureInfo.InvariantCulture)));
            foreach (var m in deadManMigs) { canonSb.Append(CanonTok(m!)); }
            canonSb.Append(CanonTok("logicalDataChecksum")).Append(CanonTok(deadManRoot.GetProperty("logicalDataChecksum").GetString()!));
            canonSb.Append(CanonTok("backupCreatedAtUtc")).Append(CanonTok(deadManRoot.GetProperty("backupCreatedAtUtc").GetString()!));
            canonSb.Append(CanonTok("manifestCreatedAtUtc")).Append(CanonTok(deadManRoot.GetProperty("manifestCreatedAtUtc").GetString()!));
            canonSb.Append(CanonTok("snapshotId")).Append(CanonTok(deadManRoot.GetProperty("snapshotId").GetString()!));
            var expectedCanonManifestSha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonSb.ToString())));
            Assert.Equal(expectedCanonManifestSha, deadManRoot.GetProperty("manifestSha256").GetString(), StringComparer.OrdinalIgnoreCase);

            var (deadManVerExit, deadManVerOut) = RunScript(FindScriptPath("Test-FinviaBackupManifest.ps1"), [
                "-BackupPath", deadDumpFiles[0],
                "-ManifestPath", deadManFiles[0],
                "-PgRestorePath", mockPgRestore,
            ]);
            Assert.True(deadManVerExit == 0, $"Post-publish manifest verification failed: {deadManVerOut}");
            Assert.Contains("MANIFEST_VERIFIED:", deadManVerOut, StringComparison.Ordinal);
        }
        finally
        {
            var jLinkCleanup = Path.Combine(tempDir, "j-link");
            if (Directory.Exists(jLinkCleanup))
            {
                Directory.Delete(jLinkCleanup, recursive: false);
            }
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [SupportedOSPlatform("windows")]
    [SkippableFact]
    public void Fix_A_through_F_structural_security_and_provenance_guards()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 native Win32 guards require Windows.");

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-fix-af-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var nativeCsPath = FindScriptPath("FinviaBackupNative.cs").Replace("'", "''", StringComparison.Ordinal);
            var newManifestScript = FindScriptPath("New-FinviaBackupManifest.ps1");
            var testManifestScript = FindScriptPath("Test-FinviaBackupManifest.ps1");
            var restoreScript = FindScriptPath("Test-FinviaPostgresRestore.ps1");

            // 1. Job assignment failure & ResumeThread failure cleanup (real suspended processes with simulated Win32 API fault injection).
            // Note: Simulated API failures emit 'Simulated <ApiName> failure' messages to distinguish fault-injected paths from real Win32 failures.
            var faultPs1 = Path.Combine(tempDir, "test-faults.ps1");
            File.WriteAllText(faultPs1, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                $"if (-not ('Finvia.BackupNative.JobContainedProcess' -as [type])) {{ Add-Type -Path '{nativeCsPath}' }}",
                "$ps = Join-Path $env:SystemRoot 'System32\\WindowsPowerShell\\v1.0\\powershell.exe'",
                "[Environment]::SetEnvironmentVariable('FINVIA_UNRELATED_ENV', 'DO_NOT_PROPAGATE', 'Process')",
                "$assignMsg = ''; $assignFailed = $false; [int]$assignPid = 0; [uint32]$assignActive = 99",
                "try { [Finvia.BackupNative.JobContainedProcess]::StartWithFaultInjection($ps, '-NoProfile -Command Start-Sleep -Seconds 30', $true, $false, $false, [ref]$assignPid, [ref]$assignActive) | Out-Null } catch { $assignFailed = $true; $assignMsg = $_.Exception.ToString() }",
                "$assignPid = [Finvia.BackupNative.JobContainedProcess]::LastStartedProcessId",
                "if (-not $assignFailed) { throw 'Expected AssignProcessToJobObject fault injection to throw' }",
                "if ($assignMsg -notmatch 'Simulated AssignProcessToJobObject failure') { throw ('Expected simulated assign failure message, got: ' + $assignMsg) }",
                "if ($assignPid -le 0) { throw 'Expected captured PID on AssignProcessToJobObject failure' }",
                "if ($null -ne (Get-Process -Id $assignPid -ErrorAction SilentlyContinue)) { Stop-Process -Id $assignPid -Force -ErrorAction SilentlyContinue; throw ('Assigned-failed process still alive: ' + $assignPid) }",
                "$assignBothMsg = ''; [int]$assignBothPid = 0; [uint32]$assignBothActive = 99; $assignBothAliveBeforeCleanup = $false",
                "try {",
                "  try { [Finvia.BackupNative.JobContainedProcess]::StartWithFaultInjection($ps, '-NoProfile -Command Start-Sleep -Seconds 30', $true, $false, $true, [ref]$assignBothPid, [ref]$assignBothActive) | Out-Null } catch {",
                "    $ex = $_.Exception",
                "    if ($ex.InnerException -is [System.AggregateException]) {",
                "      $assignBothMsg = ($ex.InnerException.InnerExceptions | ForEach-Object { $_.Message }) -join ' | '",
                "    } else { $assignBothMsg = $ex.ToString() }",
                "  }",
                "  $assignBothPid = [Finvia.BackupNative.JobContainedProcess]::LastStartedProcessId",
                "  if ($assignBothPid -le 0) { throw 'Expected captured PID on assign+cleanup dual-failure test' }",
                "  $assignBothAliveBeforeCleanup = ($null -ne (Get-Process -Id $assignBothPid -ErrorAction SilentlyContinue))",
                "} finally { if ($assignBothPid -gt 0) { Stop-Process -Id $assignBothPid -Force -ErrorAction SilentlyContinue; Wait-Process -Id $assignBothPid -Timeout 5 -ErrorAction SilentlyContinue } }",
                "if (-not $assignBothAliveBeforeCleanup) { throw ('Expected unassigned suspended process to remain alive when TerminateProcess is simulated to fail: ' + $assignBothPid) }",
                "if ($null -ne (Get-Process -Id $assignBothPid -ErrorAction SilentlyContinue)) { throw ('Emergency cleanup failed to terminate assign+cleanup test process: ' + $assignBothPid) }",
                "if ($assignBothMsg -notmatch 'Simulated AssignProcessToJobObject failure' -or $assignBothMsg -notmatch 'Simulated TerminateProcess failure for unassigned suspended process') { throw ('Expected preserved simulated assign + unassigned cleanup exceptions, got: ' + $assignBothMsg) }",
                "$resumeMsg = ''; $resumeFailed = $false; [int]$resumePid = 0; [uint32]$resumeActive = 99",
                "try { [Finvia.BackupNative.JobContainedProcess]::StartWithFaultInjection($ps, '-NoProfile -Command Start-Sleep -Seconds 30', $false, $true, $false, [ref]$resumePid, [ref]$resumeActive) | Out-Null } catch { $resumeFailed = $true; $resumeMsg = $_.Exception.ToString() }",
                "$resumePid = [Finvia.BackupNative.JobContainedProcess]::LastStartedProcessId; $resumeActive = [Finvia.BackupNative.JobContainedProcess]::LastCleanupActiveJobProcesses",
                "if (-not $resumeFailed) { throw 'Expected ResumeThread fault injection to throw' }",
                "if ($resumeMsg -notmatch 'Simulated ResumeThread failure') { throw ('Expected simulated resume failure message, got: ' + $resumeMsg) }",
                "if ($resumePid -le 0) { throw 'Expected captured PID on ResumeThread failure' }",
                "if ($resumeActive -ne 0) { throw ('Expected ActiveProcesses == 0 on ResumeThread failure, got ' + $resumeActive) }",
                "if ($null -ne (Get-Process -Id $resumePid -ErrorAction SilentlyContinue)) { Stop-Process -Id $resumePid -Force -ErrorAction SilentlyContinue; throw ('Resume-failed process still alive: ' + $resumePid) }",
                "$bothMsg = ''; [int]$bothPid = 0; [uint32]$bothActive = 99; $bothAliveBeforeCleanup = $true",
                "try {",
                "  try { [Finvia.BackupNative.JobContainedProcess]::StartWithFaultInjection($ps, '-NoProfile -Command Start-Sleep -Seconds 30', $false, $true, $true, [ref]$bothPid, [ref]$bothActive) | Out-Null } catch {",
                "    $ex = $_.Exception",
                "    if ($ex.InnerException -is [System.AggregateException]) {",
                "      $bothMsg = ($ex.InnerException.InnerExceptions | ForEach-Object { $_.Message }) -join ' | '",
                "    } else { $bothMsg = $ex.ToString() }",
                "  }",
                "  $bothPid = [Finvia.BackupNative.JobContainedProcess]::LastStartedProcessId",
                "  $bothActive = [Finvia.BackupNative.JobContainedProcess]::LastCleanupActiveJobProcesses",
                "  if ($bothPid -le 0) { throw 'Expected captured PID on dual-failure test' }",
                "  $bothAliveBeforeCleanup = ($null -ne (Get-Process -Id $bothPid -ErrorAction SilentlyContinue))",
                "} finally { if ($bothPid -gt 0) { Stop-Process -Id $bothPid -Force -ErrorAction SilentlyContinue } }",
                "if ($bothAliveBeforeCleanup) { throw ('Dual-failure fallback cleanup left process alive before emergency cleanup: ' + $bothPid) }",
                "if ($bothActive -ne 0) { throw ('Expected ActiveProcesses == 0 after dual-failure fallback cleanup, got ' + $bothActive) }",
                "if ($bothMsg -notmatch 'Simulated ResumeThread failure' -or $bothMsg -notmatch 'Simulated TerminateJobObject failure') { throw ('Expected preserved simulated original + cleanup exceptions, got: ' + $bothMsg) }",
                "$disposeMsg = ''; $badPid = 0; $disposeAliveBeforeCleanup = $true",
                "$jpBad = [Finvia.BackupNative.JobContainedProcess]::Start($ps, '-NoProfile -Command Start-Sleep -Seconds 30')",
                "$badPid = $jpBad.ProcessId",
                "try {",
                "  if ($badPid -le 0) { throw 'Expected captured PID on Dispose-failure test' }",
                "  $jpBad.SetSimulateTerminateFailureForTest($true)",
                "  try { $jpBad.Dispose() } catch { $disposeMsg = $_.Exception.ToString() }",
                "  $disposeAliveBeforeCleanup = ($null -ne (Get-Process -Id $badPid -ErrorAction SilentlyContinue))",
                "} finally { if ($badPid -gt 0) { Stop-Process -Id $badPid -Force -ErrorAction SilentlyContinue } }",
                "if ($disposeAliveBeforeCleanup) { throw ('Dispose-failure fallback cleanup left process alive before emergency cleanup: ' + $badPid) }",
                "if ($disposeMsg -notmatch 'Simulated TerminateJobObject failure') { throw ('Expected Dispose simulated cleanup failure to be observable, got: ' + $disposeMsg) }",
                "$jp = [Finvia.BackupNative.JobContainedProcess]::Start($ps, '-NoProfile -Command \"Write-Output ([Environment]::GetEnvironmentVariable(''FINVIA_UNRELATED_ENV''))\"')",
                "try {",
                // Allow bounded cold-start headroom on a contended hosted Windows runner; production deadlines are unchanged.
                "  $o = ''; $e = ''; $code = $jp.RunAndDrainText(30000, [ref]$o, [ref]$e)",
                "  if ($code -ne 0) { throw ('Controlled env child exited ' + $code) }",
                "  if (-not [string]::IsNullOrWhiteSpace($o.Trim())) { throw ('Unrelated env var leaked to child: ' + $o) }",
                "} finally { $jp.Dispose() }",
                "Write-Output 'FAULT_AND_ENV_OK'"), Encoding.UTF8);
            var (fltExit, fltOut) = RunScript(faultPs1, Array.Empty<string>());
            Assert.True(fltExit == 0, $"Fault/env test failed: {fltOut}");
            Assert.Contains("FAULT_AND_ENV_OK", fltOut, StringComparison.Ordinal);

            // 2. Real Windows directory junction & dangling reparse-point rejection + unexpected staging file/dir rejection + owned-file check.
            var jTarget = Path.Combine(tempDir, "j-target");
            var jLink = Path.Combine(tempDir, "j-link");
            Directory.CreateDirectory(jTarget);
            var mklinkProc = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{jLink}\" \"{jTarget}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            mklinkProc!.WaitForExit();
            Assert.Equal(0, mklinkProc.ExitCode);

            var ownedFile = Path.Combine(tempDir, "owned.sql");
            File.WriteAllText(ownedFile, "SELECT 1;", Encoding.UTF8);
            var currentUserSid = WindowsIdentity.GetCurrent().User;
            Assert.NotNull(currentUserSid);
            var ownedFileSecurity = new FileSecurity();
            ownedFileSecurity.SetOwner(currentUserSid);
            ownedFileSecurity.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            ownedFileSecurity.AddAccessRule(new FileSystemAccessRule(
                currentUserSid,
                FileSystemRights.FullControl,
                AccessControlType.Allow));
            FileSystemAclExtensions.SetAccessControl(new FileInfo(ownedFile), ownedFileSecurity);

            var persistedSecurity = FileSystemAclExtensions.GetAccessControl(
                new FileInfo(ownedFile),
                AccessControlSections.Owner | AccessControlSections.Access);
            Assert.Equal(currentUserSid, persistedSecurity.GetOwner(typeof(SecurityIdentifier)));
            Assert.True(persistedSecurity.AreAccessRulesProtected);
            var accessRule = Assert.Single(persistedSecurity.GetAccessRules(
                includeExplicit: true,
                includeInherited: false,
                targetType: typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>());
            Assert.Equal(currentUserSid, accessRule.IdentityReference);
            Assert.Equal(FileSystemRights.FullControl, accessRule.FileSystemRights);
            Assert.Equal(AccessControlType.Allow, accessRule.AccessControlType);

            var stageCheckDir = Path.Combine(tempDir, "stage-check");
            Directory.CreateDirectory(stageCheckDir);
            File.WriteAllText(Path.Combine(stageCheckDir, "a.dump"), "1");
            File.WriteAllText(Path.Combine(stageCheckDir, "a.evidence.json"), "2");
            File.WriteAllText(Path.Combine(stageCheckDir, "a.manifest.json"), "3");
            File.WriteAllText(Path.Combine(stageCheckDir, "unexpected.txt"), "4");

            var fsPs1 = Path.Combine(tempDir, "test-fs-guards.ps1");
            File.WriteAllText(fsPs1, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                $"if (-not ('Finvia.BackupNative.FsGuard' -as [type])) {{ Add-Type -Path '{nativeCsPath}' }}",
                "$jBlocked = $false",
                $"try {{ [Finvia.BackupNative.FsGuard]::AssertNoReparsePoint('{jLink.Replace("'", "''", StringComparison.Ordinal)}') }} catch {{ $jBlocked = $true }}",
                "if (-not $jBlocked) { throw 'Expected live junction to be rejected' }",
                $"Remove-Item -LiteralPath '{jTarget.Replace("'", "''", StringComparison.Ordinal)}' -Force",
                "$danglingBlocked = $false",
                $"try {{ [Finvia.BackupNative.FsGuard]::AssertNoReparsePoint('{jLink.Replace("'", "''", StringComparison.Ordinal)}') }} catch {{ $danglingBlocked = $true }}",
                "if (-not $danglingBlocked) { throw 'Expected dangling junction to be rejected' }",
                $"if (-not [Finvia.BackupNative.FsGuard]::IsOwnedByCurrentUserRegularFile('{ownedFile.Replace("'", "''", StringComparison.Ordinal)}')) {{ throw 'Expected owned file check true' }}",
                $"if ([Finvia.BackupNative.FsGuard]::IsOwnedByCurrentUserRegularFile('{Path.Combine(tempDir, "missing.sql").Replace("'", "''", StringComparison.Ordinal)}')) {{ throw 'Expected missing file check false' }}",
                "$unexpBlocked = $false",
                $"try {{ [Finvia.BackupNative.FsGuard]::AssertExactRegularFilesInDirectory('{stageCheckDir.Replace("'", "''", StringComparison.Ordinal)}', [string[]]@('a.dump','a.evidence.json','a.manifest.json')) }} catch {{ $unexpBlocked = $true }}",
                "if (-not $unexpBlocked) { throw 'Expected unexpected staging file to be rejected' }",
                "Write-Output 'FS_GUARDS_OK'"), Encoding.UTF8);
            var (fsExit, fsOut) = RunScript(fsPs1, Array.Empty<string>());
            Assert.True(fsExit == 0, $"FS guards test failed: {fsOut}");
            Assert.Contains("FS_GUARDS_OK", fsOut, StringComparison.Ordinal);

            // 3. Missing, malformed, and mismatched snapshotId at manifest & restore boundaries + historical compatibility + external PostRestoreEvidenceOutputPath.
            var mockPgRestore = Path.Combine(tempDir, "pg_restore.cmd");
            File.WriteAllText(mockPgRestore,
                "@echo off\r\n" +
                "if \"%1\"==\"--list\" (\r\n" +
                "  echo ; Archive created\r\n" +
                "  for /L %%i in (1,1,10) do echo %%i; 100%%i 200%%i TABLE public tbl_%%i finvia_owner\r\n" +
                "  exit /b 0\r\n" +
                ")\r\n" +
                "exit /b 0\r\n",
                Encoding.ASCII);

            var dumpFile = Path.Combine(tempDir, "sample.dump");
            var dumpBytes = Encoding.ASCII.GetBytes("PGDMP-FIX-A");
            File.WriteAllBytes(dumpFile, dumpBytes);
            var dumpSha = Convert.ToHexString(SHA256.HashData(dumpBytes)).ToLowerInvariant();
            var aggSha = new string('a', 64);

            // 3a. Missing SnapshotId for PostgreSql BackupSnapshot rejected by New-FinviaBackupManifest.ps1.
            var (nmMissExit, nmMissOut) = RunScript(newManifestScript, [
                "-Provider", "PostgreSql", "-BackupPath", dumpFile, "-ManifestPath", Path.Combine(tempDir, "miss.manifest.json"),
                "-DatabaseIdentity", "finvia_test", "-EvidenceOrigin", "BackupSnapshot",
                "-BackupCreatedAtUtc", "2026-12-01T00:00:00Z", "-LogicalDataChecksum", aggSha,
                "-Migrations", string.Join(",", CurrentFiveMigrations), "-PgRestorePath", mockPgRestore
            ]);
            Assert.NotEqual(0, nmMissExit);
            Assert.Contains("requires a valid exported -SnapshotId", nmMissOut, StringComparison.Ordinal);

            // 3b. Malformed SnapshotId rejected by New-FinviaBackupManifest.ps1.
            var (nmBadExit, nmBadOut) = RunScript(newManifestScript, [
                "-Provider", "PostgreSql", "-BackupPath", dumpFile, "-ManifestPath", Path.Combine(tempDir, "bad.manifest.json"),
                "-DatabaseIdentity", "finvia_test", "-EvidenceOrigin", "BackupSnapshot", "-SnapshotId", "bad-snap",
                "-BackupCreatedAtUtc", "2026-12-01T00:00:00Z", "-LogicalDataChecksum", aggSha,
                "-Migrations", string.Join(",", CurrentFiveMigrations), "-PgRestorePath", mockPgRestore
            ]);
            Assert.NotEqual(0, nmBadExit);
            Assert.Contains("requires a valid exported -SnapshotId", nmBadOut, StringComparison.Ordinal);

            // 3c. Historical PreservedSourcePostHoc without SnapshotId remains accepted.
            var histManPath = Path.Combine(tempDir, "hist.manifest.json");
            var (histExit, histOut) = RunScript(newManifestScript, [
                "-Provider", "PostgreSql", "-BackupPath", dumpFile, "-ManifestPath", histManPath,
                "-DatabaseIdentity", "finvia_restore_check", "-EvidenceOrigin", "PreservedSourcePostHoc",
                "-BackupCreatedAtUtc", "2026-12-01T00:00:00Z", "-LogicalDataChecksum", aggSha,
                "-Migrations", string.Join(",", HistoricalThreeMigrations), "-PgRestorePath", mockPgRestore
            ]);
            Assert.True(histExit == 0, $"Historical manifest generation failed: {histOut}");
            var (histVerExit, histVerOut) = RunScript(testManifestScript, [
                "-BackupPath", dumpFile, "-ManifestPath", histManPath, "-PgRestorePath", mockPgRestore
            ]);
            Assert.True(histVerExit == 0, $"Historical manifest verification failed: {histVerOut}");

            // 3d. Mismatched snapshotId between BackupSnapshot evidence and manifest rejected by Test-FinviaPostgresRestore.ps1,
            //     and PostRestoreEvidenceOutputPath inside source backup directory is rejected.
            var snapManPath = Path.Combine(tempDir, "snap.manifest.json");
            var (snapManExit, snapManOut) = RunScript(newManifestScript, [
                "-Provider", "PostgreSql", "-BackupPath", dumpFile, "-ManifestPath", snapManPath,
                "-DatabaseIdentity", "finvia_test", "-EvidenceOrigin", "BackupSnapshot", "-SnapshotId", "00000003-00000042-1",
                "-BackupCreatedAtUtc", "2026-12-01T00:00:00Z", "-LogicalDataChecksum", aggSha,
                "-Migrations", string.Join(",", CurrentFiveMigrations), "-PgRestorePath", mockPgRestore
            ]);
            Assert.True(snapManExit == 0, $"Snapshot manifest generation failed: {snapManOut}");
            var snapManSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(snapManPath))).ToLowerInvariant();

            var (evMismatchJson, _) = BuildValidPostgresEvidenceJson("finvia_test", "finvia_owner", CurrentFiveMigrations, evidenceOrigin: "BackupSnapshot", importedSnapshotId: "00000003-00000099-1");
            var evMismatchPath = Path.Combine(tempDir, "ev-mismatch.json");
            var evMismatchBytes = Encoding.UTF8.GetBytes(evMismatchJson);
            File.WriteAllBytes(evMismatchPath, evMismatchBytes);
            var evMismatchSha = Convert.ToHexString(SHA256.HashData(evMismatchBytes)).ToLowerInvariant();

            var (smExit, smOut) = RunScript(restoreScript, [
                "-BackupPath", dumpFile, "-ManifestPath", snapManPath, "-SourceEvidencePath", evMismatchPath,
                "-ExpectedSourceDatabase", "finvia_test", "-ExpectedSourceEvidenceSha256", evMismatchSha,
                "-ExpectedArtifactSha256", dumpSha, "-ExpectedManifestSha256", snapManSha, "-TargetDatabase", "finvia_ag01_verify_snap",
                "-ConfirmDisposableRestore", "I_APPROVE_DISPOSABLE_RESTORE_ON_finvia_ag01_verify_snap"
            ]);
            Assert.NotEqual(0, smExit);
            Assert.Contains("Snapshot identity mismatch", smOut, StringComparison.Ordinal);

            var (evMatchJson, _) = BuildValidPostgresEvidenceJson("finvia_test", "finvia_owner", CurrentFiveMigrations, evidenceOrigin: "BackupSnapshot", importedSnapshotId: "00000003-00000042-1");
            var evMatchPath = Path.Combine(tempDir, "ev-match.json");
            var evMatchBytes = Encoding.UTF8.GetBytes(evMatchJson);
            File.WriteAllBytes(evMatchPath, evMatchBytes);
            var evMatchSha = Convert.ToHexString(SHA256.HashData(evMatchBytes)).ToLowerInvariant();

            var (extExit, extOut) = RunScript(restoreScript, [
                "-BackupPath", dumpFile, "-ManifestPath", snapManPath, "-SourceEvidencePath", evMatchPath,
                "-ExpectedSourceDatabase", "finvia_test", "-ExpectedSourceEvidenceSha256", evMatchSha,
                "-ExpectedArtifactSha256", dumpSha, "-ExpectedManifestSha256", snapManSha, "-TargetDatabase", "finvia_ag01_verify_snap",
                "-ConfirmDisposableRestore", "I_APPROVE_DISPOSABLE_RESTORE_ON_finvia_ag01_verify_snap",
                "-PostRestoreEvidenceOutputPath", Path.Combine(tempDir, "inside-source-dir.json")
            ]);
            Assert.NotEqual(0, extExit);
            Assert.Contains("must be outside the source backup directory", extOut, StringComparison.Ordinal);
        }
        finally
        {
            var jLinkCleanup = Path.Combine(tempDir, "j-link");
            if (Directory.Exists(jLinkCleanup))
            {
                Directory.Delete(jLinkCleanup, recursive: false);
            }
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    internal static (string Json, string AggregateSha256) BuildValidPostgresEvidenceJson(
        string db,
        string owner,
        string[] migrations,
        string evidenceOrigin = "PreservedSourcePostHoc",
        string importedSnapshotId = "",
        string? databaseOwnerOverride = null,
        bool rolSuper = true,
        bool rolBypassRls = true,
        string rowSecurity = "off",
        string txReadOnly = "on",
        string? dropTableDigest = null,
        string? duplicateTableDigest = null,
        (string OldName, string NewName)? replaceTableName = null,
        (string TableName, string Sha256)? overrideTableSha = null,
        string? companyOwnerOverride = null,
        (string TableName, string Privilege)? extraRuntimeTableTuple = null,
        bool extraColumnAcl = false,
        string? policyQualOverride = null,
        string? triggerDefOverride = null)
    {
        var tables = new[]
        {
            "__EFMigrationsHistory", "plt_audit_chain", "plt_audit_checkpoint", "plt_audit_event",
            "plt_command_idempotency", "plt_company", "plt_company_period", "plt_outbox",
            "plt_sequence", "plt_statutory_domain_record", "plt_statutory_parameter",
            "sec_role", "sec_role_permission", "sec_session", "sec_user", "sec_user_role",
        };
        var tenantTables = tables.Where(t => t is not ("__EFMigrationsHistory" or "sec_user")).ToArray();

        // The approved separated-role contract, mirrored from provision-postgres-roles.sql / repair-postgres-grants.sql.
        string[] amendableTables =
        [
            "plt_company", "plt_company_period", "plt_statutory_parameter", "plt_statutory_domain_record",
            "sec_role", "sec_role_permission", "sec_user", "sec_user_role", "sec_session",
            "plt_sequence", "plt_command_idempotency", "plt_outbox", "plt_audit_chain",
        ];
        string[] appendOnlyTables = ["plt_audit_event", "plt_audit_checkpoint"];
        string[] ownerTablePrivileges = ["SELECT", "INSERT", "UPDATE", "DELETE", "TRUNCATE", "REFERENCES", "TRIGGER", "MAINTAIN"];

        static object AclTuple(string grantor, string granteeKind, string grantee, string privilege, bool grantable) =>
            new { grantor, granteeKind, grantee, privilegeType = privilege, isGrantable = grantable };

        string[] RuntimeTablePrivileges(string tableName) =>
            amendableTables.Contains(tableName)
                ? new[] { "SELECT", "INSERT", "UPDATE" }
                : appendOnlyTables.Contains(tableName) ? new[] { "SELECT", "INSERT" } : Array.Empty<string>();

        string TableOwner(string tableName) =>
            tableName == "plt_company" && companyOwnerOverride is not null ? companyOwnerOverride : owner;

        var digests = new List<object>();
        var canonicalLines = new List<string>();
        for (var i = 0; i < tables.Length; i++)
        {
            var t = tables[i];
            if (t == dropTableDigest || (duplicateTableDigest is not null && t == "sec_user_role"))
            {
                continue;
            }
            var finalName = replaceTableName.HasValue && replaceTableName.Value.OldName == t
                ? replaceTableName.Value.NewName
                : t;
            var sha = overrideTableSha.HasValue && overrideTableSha.Value.TableName == t
                ? overrideTableSha.Value.Sha256
                : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"digest-{t}"))).ToLowerInvariant();
            var rowCount = (long)(i + 1);
            digests.Add(new { tableName = finalName, rowCount, sha256 = sha });
            canonicalLines.Add($"{finalName}:{rowCount}:{sha}");
            if (t == duplicateTableDigest)
            {
                digests.Add(new { tableName = finalName, rowCount, sha256 = sha });
            }
        }

        var aggregateSha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", canonicalLines)))).ToLowerInvariant();

        var tableMeta = tables.Select(t =>
        {
            var tableOwner = TableOwner(t);
            var runtimePrivileges = RuntimeTablePrivileges(t);
            var tuples = new List<object>();
            foreach (var p in ownerTablePrivileges)
            {
                tuples.Add(AclTuple(tableOwner, "role", tableOwner, p, false));
            }
            if (tableOwner != "finvia_app")
            {
                foreach (var p in runtimePrivileges)
                {
                    tuples.Add(AclTuple(tableOwner, "role", "finvia_app", p, false));
                }
            }
            if (extraRuntimeTableTuple is not null && extraRuntimeTableTuple.Value.TableName == t)
            {
                tuples.Add(AclTuple(tableOwner, "role", "finvia_app", extraRuntimeTableTuple.Value.Privilege, false));
            }

            var ownerAcl = $"{tableOwner}=arwdDxtm/{tableOwner}";
            return new
            {
                tableName = t,
                owner = tableOwner,
                rowSecurityEnabled = tenantTables.Contains(t),
                forceRowSecurity = tenantTables.Contains(t),
                acl = tableOwner == "finvia_app" ? ownerAcl : $"{ownerAcl},finvia_app=arw/{tableOwner}",
                aclState = t == "__EFMigrationsHistory" ? "default" : "explicit",
                aclTuples = tuples.ToArray(),
            };
        }).ToArray();

        var policies = tenantTables.Select(t => new
        {
            tableName = t,
            policyName = $"tenant_isolation_{t}",
            permissive = "PERMISSIVE",
            roles = PolicyRolesFinviaApp,
            cmd = "ALL",
            qual = policyQualOverride ?? "(company_id = current_setting('app.current_company_id'::text, true))",
            withCheck = "(company_id = current_setting('app.current_company_id'::text, true))",
        }).ToArray();

        var triggers = new[]
        {
            new { tableName = "plt_audit_event", triggerName = "trg_plt_audit_event_no_update", enabledState = "O", definition = triggerDefOverride ?? "CREATE TRIGGER trg_plt_audit_event_no_update BEFORE UPDATE ON public.plt_audit_event FOR EACH ROW EXECUTE FUNCTION plt_audit_event_append_only()" },
            new { tableName = "plt_audit_event", triggerName = "trg_plt_audit_event_no_delete", enabledState = "O", definition = "CREATE TRIGGER trg_plt_audit_event_no_delete BEFORE DELETE ON public.plt_audit_event FOR EACH ROW EXECUTE FUNCTION plt_audit_event_append_only()" },
            new { tableName = "plt_audit_chain", triggerName = "trg_plt_audit_chain_no_delete", enabledState = "O", definition = "CREATE TRIGGER trg_plt_audit_chain_no_delete BEFORE DELETE ON public.plt_audit_chain FOR EACH ROW EXECUTE FUNCTION plt_audit_event_append_only()" },
            new { tableName = "plt_audit_checkpoint", triggerName = "trg_plt_audit_checkpoint_no_delete", enabledState = "O", definition = "CREATE TRIGGER trg_plt_audit_checkpoint_no_delete BEFORE DELETE ON public.plt_audit_checkpoint FOR EACH ROW EXECUTE FUNCTION plt_audit_event_append_only()" },
        };

        var functions = new[]
        {
            new
            {
                functionName = "plt_audit_event_append_only",
                identityArgs = "",
                owner,
                securityDefiner = false,
                acl = $"{owner}=X/{owner},finvia_app=X/{owner}",
                aclState = "explicit",
                aclTuples = new[]
                {
                    AclTuple(owner, "role", owner, "EXECUTE", false),
                    AclTuple(owner, "role", "finvia_app", "EXECUTE", false),
                },
                definition = "CREATE OR REPLACE FUNCTION public.plt_audit_event_append_only() RETURNS trigger LANGUAGE plpgsql AS $function$ BEGIN RAISE EXCEPTION 'append only'; END; $function$",
            },
        };

        var columnAcls = extraColumnAcl
            ? new object[]
            {
                new
                {
                    tableName = "plt_company",
                    columnName = "name",
                    acl = "finvia_app=r/finvia_test",
                    aclState = "explicit",
                    aclTuples = new[] { AclTuple("finvia_test", "role", "finvia_app", "SELECT", false) },
                },
            }
            : Array.Empty<object>();

        var payload = new
        {
            format = "finvia-postgres-evidence-v1",
            evidenceOrigin,
            capturedAtUtc = "2026-12-01T00:00:00.0000000+00:00",
            connection = new
            {
                currentDatabase = db,
                databaseOwner = databaseOwnerOverride ?? owner,
                currentUser = "postgres",
                sessionUser = "postgres",
                rolsuper = rolSuper,
                rolbypassrls = rolBypassRls,
                rowSecurity,
                importedSnapshotId,
                serverAddr = "127.0.0.1",
                serverPort = 5432,
                serverVersion = "18.0",
                timeZone = "UTC",
                clientEncoding = "UTF8",
                transactionReadOnly = txReadOnly,
                transactionIsolation = "repeatable read",
            },
            migrations,
            tableDigests = digests,
            aggregateSha256 = aggregateSha,
            securityMetadata = new
            {
                schemaOwnership = new
                {
                    schemaName = "public",
                    owner,
                    acl = $"{owner}=UC/{owner},finvia_app=U/{owner}",
                    aclState = "explicit",
                    aclTuples = new[]
                    {
                        AclTuple(owner, "role", owner, "USAGE", false),
                        AclTuple(owner, "role", owner, "CREATE", false),
                        AclTuple(owner, "role", "finvia_app", "USAGE", false),
                    },
                },
                tables = tableMeta,
                columnAcls,
                functions,
                defaultPrivileges = Array.Empty<object>(),
                policies,
                triggers,
                databaseSecurity = new
                {
                    owner = databaseOwnerOverride ?? owner,
                    aclState = "explicit",
                    aclTuples = new[]
                    {
                        AclTuple(databaseOwnerOverride ?? owner, "role", owner, "CONNECT", false),
                        AclTuple(databaseOwnerOverride ?? owner, "role", owner, "CREATE", false),
                        AclTuple(databaseOwnerOverride ?? owner, "role", owner, "TEMPORARY", false),
                        AclTuple(databaseOwnerOverride ?? owner, "role", "finvia_app", "CONNECT", false),
                    },
                },
                roleSecurity = new
                {
                    roles = new[]
                    {
                        new { rolname = owner, rolsuper = false, rolinherit = false, rolcreaterole = false, rolcreatedb = false, rolcanlogin = true, rolreplication = false, rolbypassrls = false },
                        new { rolname = "finvia_app", rolsuper = false, rolinherit = false, rolcreaterole = false, rolcreatedb = false, rolcanlogin = true, rolreplication = false, rolbypassrls = false },
                        new { rolname = "finvia_test", rolsuper = false, rolinherit = true, rolcreaterole = false, rolcreatedb = false, rolcanlogin = true, rolreplication = false, rolbypassrls = false },
                        new { rolname = "postgres", rolsuper = true, rolinherit = true, rolcreaterole = true, rolcreatedb = true, rolcanlogin = true, rolreplication = true, rolbypassrls = true },
                    }.DistinctBy(role => role.rolname, StringComparer.Ordinal).ToArray(),
                    roleMemberships = Array.Empty<object>(),
                    databaseConnectRoles = new[]
                    {
                        new { rolname = owner, hasConnect = true, hasCreate = true, hasTemp = true },
                        new { rolname = "finvia_app", hasConnect = true, hasCreate = false, hasTemp = false },
                        new { rolname = "finvia_test", hasConnect = false, hasCreate = false, hasTemp = false },
                    }.DistinctBy(role => role.rolname, StringComparer.Ordinal).ToArray(),
                },
                objectInventory = new
                {
                    relations = tables.Select(t => new { name = t, relkind = "r", owner = TableOwner(t) }).ToArray(),
                    procedures = new[]
                    {
                        new { name = "plt_audit_event_append_only", identityArgs = "", prokind = "f", owner },
                    },
                },
                effectiveTablePrivileges = tables.SelectMany(t =>
                {
                    var runtimePrivileges = RuntimeTablePrivileges(t);
                    return new object[]
                    {
                        new
                        {
                            tableName = t,
                            role = "finvia_app",
                            SELECT = runtimePrivileges.Contains("SELECT"),
                            INSERT = runtimePrivileges.Contains("INSERT"),
                            UPDATE = runtimePrivileges.Contains("UPDATE"),
                            DELETE = false,
                            TRUNCATE = false,
                            REFERENCES = false,
                            TRIGGER = false,
                            MAINTAIN = false,
                        },
                        new
                        {
                            tableName = t,
                            role = owner,
                            SELECT = true,
                            INSERT = true,
                            UPDATE = true,
                            DELETE = true,
                            TRUNCATE = true,
                            REFERENCES = true,
                            TRIGGER = true,
                            MAINTAIN = true,
                        },
                    };
                }).ToArray(),
                effectiveColumnPrivileges = tables.SelectMany(t =>
                {
                    var runtimePrivileges = RuntimeTablePrivileges(t);
                    return new object[]
                    {
                        new
                        {
                            tableName = t,
                            columnName = "id",
                            role = "finvia_app",
                            SELECT = runtimePrivileges.Contains("SELECT"),
                            INSERT = runtimePrivileges.Contains("INSERT"),
                            UPDATE = runtimePrivileges.Contains("UPDATE"),
                            REFERENCES = false,
                        },
                        new
                        {
                            tableName = t,
                            columnName = "id",
                            role = owner,
                            SELECT = true,
                            INSERT = true,
                            UPDATE = true,
                            REFERENCES = true,
                        },
                    };
                }).ToArray(),
            },
        };

        return (JsonSerializer.Serialize(payload), aggregateSha);
    }

    internal static async Task<string> ComputeSqliteFullLogicalDigestAsync(string connectionString)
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
        string backupCreatedAtUtc,
        string evidenceOrigin = "BackupSnapshot")
    {
        var normalizedArtifactSha = artifactSha256.ToUpperInvariant();
        var normalizedLogicalChecksum = logicalDataChecksum.ToUpperInvariant();
        var sortedMigs = migrations.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var manifestCreatedAtUtc = "2026-12-01T00:00:00.000000Z";

        static string Tok(string v) => $"{Encoding.UTF8.GetByteCount(v)}:{v};";

        var sb = new StringBuilder();
        sb.Append(Tok("schemaVersion")).Append(Tok("finvia-backup-manifest-v2"));
        sb.Append(Tok("provider")).Append(Tok(provider));
        sb.Append(Tok("databaseIdentity")).Append(Tok(dbIdentity));
        sb.Append(Tok("evidenceOrigin")).Append(Tok(evidenceOrigin));
        sb.Append(Tok("artifactFileName")).Append(Tok(fileName));
        sb.Append(Tok("artifactSizeBytes")).Append(Tok(sizeBytes.ToString(CultureInfo.InvariantCulture)));
        sb.Append(Tok("artifactSha256")).Append(Tok(normalizedArtifactSha));
        sb.Append(Tok("archiveEntryCount")).Append(Tok(archiveEntryCount.ToString(CultureInfo.InvariantCulture)));
        sb.Append(Tok("migrations")).Append(Tok(sortedMigs.Length.ToString(CultureInfo.InvariantCulture)));
        foreach (var m in sortedMigs) { sb.Append(Tok(m)); }
        sb.Append(Tok("logicalDataChecksum")).Append(Tok(normalizedLogicalChecksum));
        sb.Append(Tok("backupCreatedAtUtc")).Append(Tok(backupCreatedAtUtc));
        sb.Append(Tok("manifestCreatedAtUtc")).Append(Tok(manifestCreatedAtUtc));

        var manifestSha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
        var obj = new
        {
            schemaVersion = "finvia-backup-manifest-v2",
            provider,
            databaseIdentity = dbIdentity,
            evidenceOrigin,
            artifactFileName = fileName,
            artifactSizeBytes = sizeBytes,
            artifactSha256 = normalizedArtifactSha,
            archiveEntryCount,
            migrations = sortedMigs,
            logicalDataChecksum = normalizedLogicalChecksum,
            backupCreatedAtUtc,
            manifestCreatedAtUtc,
            manifestSha256 = manifestSha,
        };

        File.WriteAllText(path, JsonSerializer.Serialize(obj), new UTF8Encoding(false));
    }

    internal static (int ExitCode, string Output) RunScript(string scriptPath, string[] args)
    {
        var windowsPowerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0");
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(windowsPowerShell, "powershell.exe"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // Test hosts launched by PowerShell 7 can inherit a module path for the wrong runtime.
        startInfo.Environment["PSModulePath"] = Path.Combine(windowsPowerShell, "Modules");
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

    internal static string FindScriptPath(string fileName)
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
