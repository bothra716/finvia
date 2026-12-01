using System.Diagnostics;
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
/// Verifies AG-01 / AD-10 / NFR-DAT-03 / NFR-DAT-05 backup manifest generation, structural archive
/// checks, SQLite consistent-point WAL backup/restore, corruption rejection, and protected-DB guards.
/// </summary>
public sealed class BackupRestoreVerificationTests
{
    [Fact]
    public async Task Sqlite_consistent_point_backup_with_wal_roundtrips_with_identical_logical_checksum_and_audit_chain()
    {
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

            // Ensure WAL mode and leave committed WAL frames uncheckpointed before VACUUM INTO.
            var sourceDb = harness.Get<FinviaDbContext>();
            await sourceDb.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL;");

            using (harness.EnterCompanyScope())
            {
                var bus = harness.Get<ICommandBus>();
                await bus.SendAsync(new PingCommand(Ulid.New(), "wal-frame-1", new DateOnly(2026, 5, 1)), harness.OwnerContext);
                await bus.SendAsync(new PingCommand(Ulid.New(), "wal-frame-2", new DateOnly(2026, 5, 2)), harness.OwnerContext);
            }

            AuditVerificationResult? sourceAudit = null;
            await harness.InCompanyAsync(harness.CompanyId, async () =>
                sourceAudit = await harness.Get<AuditTrail>().VerifyAsync());
            Assert.NotNull(sourceAudit);
            Assert.True(sourceAudit!.IsValid);
            Assert.Equal(2, sourceAudit.Entries);

            var appliedMigrations = (await sourceDb.Database.GetAppliedMigrationsAsync()).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Assert.NotEmpty(appliedMigrations);

            var sourceLogicalChecksum = await ComputeSqliteLogicalDigestAsync(sourceConnStr, harness.CompanyId);

            // Consistent-point online snapshot (AD-10: VACUUM INTO).
            await sourceDb.Database.OpenConnectionAsync();
            try
            {
                await using var vacCmd = sourceDb.Database.GetDbConnection().CreateCommand();
                vacCmd.CommandText = "VACUUM INTO @target;";
                var p = vacCmd.CreateParameter();
                p.ParameterName = "@target";
                p.Value = backupDbPath;
                vacCmd.Parameters.Add(p);
                await vacCmd.ExecuteNonQueryAsync();
            }
            finally
            {
                await sourceDb.Database.CloseConnectionAsync();
            }

            Assert.True(File.Exists(backupDbPath));

            if (OperatingSystem.IsWindows())
            {
                var (genExit, genOut) = RunScript(
                    FindScriptPath("New-FinviaBackupManifest.ps1"),
                    [
                        "-BackupPath", backupDbPath,
                        "-Provider", "Sqlite",
                        "-DatabaseIdentity", "sqlite_synthetic_test",
                        "-Migrations", string.Join(",", appliedMigrations),
                        "-ManifestPath", manifestPath,
                        "-LogicalDataChecksum", sourceLogicalChecksum,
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
            }

            // Restore from verified snapshot to a clean target path.
            File.Copy(backupDbPath, restoredDbPath, overwrite: false);

            var restoredConnStr = new SqliteConnectionStringBuilder
            {
                DataSource = restoredDbPath,
                Mode = SqliteOpenMode.ReadWrite,
            }.ToString();

            // Verify PRAGMA integrity_check = ok on restored SQLite database.
            await using (var checkConn = new SqliteConnection(restoredConnStr))
            {
                await checkConn.OpenAsync();
                await using var cmd = checkConn.CreateCommand();
                cmd.CommandText = "PRAGMA integrity_check;";
                var integrity = (string?)await cmd.ExecuteScalarAsync();
                Assert.Equal("ok", integrity);
            }

            // Verify logical checksum and audit chain on restored database via FinviaDbContext.
            var restoredLogicalChecksum = await ComputeSqliteLogicalDigestAsync(restoredConnStr, harness.CompanyId);
            Assert.Equal(sourceLogicalChecksum, restoredLogicalChecksum);

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddFinviaPersistence(PersistenceProvider.Sqlite, restoredConnStr);
            services.AddFinviaPlatformServicesForVerification();
            await using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            var restoredDb = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
            var restoredMigrations = (await restoredDb.Database.GetAppliedMigrationsAsync()).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Assert.Equal(appliedMigrations, restoredMigrations);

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
    public void Backup_manifest_scripts_reject_corrupted_truncated_tampered_and_overwrite_attempts()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-bkp-neg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            // Synthetic SQLite-header artifact (never uses any preserved backup filename).
            var artifactPath = Path.Combine(tempDir, $"synthetic-{Guid.NewGuid():N}.db");
            var manifestPath = Path.Combine(tempDir, $"synthetic-{Guid.NewGuid():N}.manifest.json");
            var validBytes = new byte[4096];
            Encoding.ASCII.GetBytes("SQLite format 3\0").CopyTo(validBytes, 0);
            File.WriteAllBytes(artifactPath, validBytes);

            var newScript = FindScriptPath("New-FinviaBackupManifest.ps1");
            var testScript = FindScriptPath("Test-FinviaBackupManifest.ps1");

            var (genExit, genOut) = RunScript(
                newScript,
                [
                    "-BackupPath", artifactPath,
                    "-Provider", "Sqlite",
                    "-DatabaseIdentity", "synthetic_neg_db",
                    "-Migrations", "20261130122051_InitialCreate",
                    "-ManifestPath", manifestPath,
                ]);
            Assert.True(genExit == 0, $"Expected manifest creation to succeed: {genOut}");

            // 1. Overwrite refusal.
            var (owExit, owOut) = RunScript(
                newScript,
                [
                    "-BackupPath", artifactPath,
                    "-Provider", "Sqlite",
                    "-DatabaseIdentity", "synthetic_neg_db",
                    "-Migrations", "20261130122051_InitialCreate",
                    "-ManifestPath", manifestPath,
                ]);
            Assert.NotEqual(0, owExit);
            Assert.Contains("Refusing to overwrite existing manifest", owOut, StringComparison.Ordinal);

            // 2. Truncated artifact (437 bytes) rejected.
            var truncatedPath = Path.Combine(tempDir, $"truncated-{Guid.NewGuid():N}.db");
            File.WriteAllBytes(truncatedPath, validBytes[..437]);
            var (truncExit, truncOut) = RunScript(testScript, ["-BackupPath", truncatedPath, "-ManifestPath", manifestPath]);
            Assert.NotEqual(0, truncExit);
            Assert.Contains("Artifact size mismatch", truncOut, StringComparison.Ordinal);

            // 3. Bit-flipped artifact (same size, corrupt content) rejected.
            var flippedPath = Path.Combine(tempDir, $"flipped-{Guid.NewGuid():N}.db");
            var flippedBytes = (byte[])validBytes.Clone();
            flippedBytes[100] ^= 0xFF;
            File.WriteAllBytes(flippedPath, flippedBytes);
            var (flipExit, flipOut) = RunScript(testScript, ["-BackupPath", flippedPath, "-ManifestPath", manifestPath]);
            Assert.NotEqual(0, flipExit);
            Assert.Contains("Artifact SHA-256 mismatch", flipOut, StringComparison.Ordinal);

            // 4. Tampered manifest field rejected by manifestSha256.
            var tamperedManifestPath = Path.Combine(tempDir, $"tampered-{Guid.NewGuid():N}.manifest.json");
            var jsonDoc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var dict = JsonSerializer.Deserialize<Dictionary<string, object>>(jsonDoc.RootElement.GetRawText())!;
            dict["databaseIdentity"] = "forged_db";
            File.WriteAllText(tamperedManifestPath, JsonSerializer.Serialize(dict), Encoding.UTF8);
            var (tamperExit, tamperOut) = RunScript(testScript, ["-BackupPath", artifactPath, "-ManifestPath", tamperedManifestPath]);
            Assert.NotEqual(0, tamperExit);
            Assert.Contains("Manifest integrity check failed", tamperOut, StringComparison.Ordinal);

            // 5. Corrupt PostgreSQL 437-byte archive rejected at manifest generation if pg_restore exists.
            var pgDumpCorrupt = Path.Combine(tempDir, $"corrupt-pg-{Guid.NewGuid():N}.dump");
            File.WriteAllBytes(pgDumpCorrupt, new byte[437]);
            var pgManifestPath = Path.Combine(tempDir, $"corrupt-pg-{Guid.NewGuid():N}.manifest.json");
            var (pgExit, pgOut) = RunScript(
                newScript,
                [
                    "-BackupPath", pgDumpCorrupt,
                    "-Provider", "PostgreSql",
                    "-DatabaseIdentity", "synthetic_pg_db",
                    "-Migrations", "20261130122056_InitialCreate",
                    "-ManifestPath", pgManifestPath,
                ]);
            Assert.NotEqual(0, pgExit);
            Assert.False(File.Exists(pgManifestPath));
            Assert.True(
                pgOut.Contains("pg_restore --list rejected", StringComparison.Ordinal) ||
                pgOut.Contains("pg_restore was not found", StringComparison.Ordinal),
                $"Unexpected pg_restore rejection output: {pgOut}");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("finvia_test", "I_APPROVE_DISPOSABLE_RESTORE_ON_finvia_test")]
    [InlineData("finvia_restore_check", "I_APPROVE_DISPOSABLE_RESTORE_ON_finvia_restore_check")]
    [InlineData("finvia_disposable_m1", "I_APPROVE_DISPOSABLE_RESTORE_ON_finvia_disposable_m1")]
    [InlineData("postgres", "I_APPROVE_DISPOSABLE_RESTORE_ON_postgres")]
    [InlineData("finvia_verify_tmp", "wrong-token")]
    public void Test_FinviaPostgresRestore_refuses_protected_databases_and_missing_authorization(
        string databaseName,
        string authorization)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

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

    private static async Task<string> ComputeSqliteLogicalDigestAsync(string connectionString, Ulid companyId)
    {
        await using var conn = new SqliteConnection(connectionString);
        await conn.OpenAsync();

        var builder = new StringBuilder();
        foreach (var sql in new[]
        {
            "SELECT company_id || '|' || company_code || '|' || company_name FROM plt_company ORDER BY company_id;",
            $"SELECT company_id || '|' || seq || '|' || event_id || '|' || entry_hash FROM plt_audit_event WHERE company_id = '{companyId.Value}' ORDER BY seq;",
            $"SELECT company_id || '|' || head_seq || '|' || head_hash FROM plt_audit_chain WHERE company_id = '{companyId.Value}';",
            $"SELECT company_id || '|' || seq || '|' || event_type FROM plt_outbox WHERE company_id = '{companyId.Value}' ORDER BY seq;",
        })
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                builder.AppendLine(reader.GetString(0));
            }
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(hash);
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
