using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace Finvia.IntegrationTests;

/// <summary>
/// Regression coverage for the Copilot findings remediated in the M1 backup/restore verification slice.
/// Each method is a single, independently identifiable test: no method is used to smuggle several
/// findings in as "one test", and every assertion here fails closed.
/// </summary>
/// <remarks>
/// The <c>Postgres_restore_enforces_*</c> tests run entirely against synthetic evidence and mocked
/// external utilities, so they need no PostgreSQL connection. The three <c>Credential_</c> tests are
/// read-only: they never create, drop or modify a database, never run a migration, never change a
/// privilege and never mutate a row. They require <c>FINVIA_POSTGRES_ADMIN</c> (an administrator
/// connection string for 127.0.0.1:5432) plus a discoverable PostgreSQL 18 <c>psql.exe</c>; without
/// both they skip rather than report a pass they did not earn.
/// </remarks>
public sealed class PostgresBackupSecurityInvariantsTests
{
    private static readonly string[] CurrentFiveMigrations =
    [
        "20261130122056_InitialCreate",
        "20261130130343_AddAuditCheckpoint",
        "20261130134050_AddStatutoryParameterRangeChecks",
        "20261201131502_AddSessionFamilyId",
        "20261201134444_AddCommandIdempotencyRequestHash",
    ];

    private const string AdminConnectionEnvVar = "FINVIA_POSTGRES_ADMIN";
    private const string PsqlPathEnvVar = "FINVIA_PSQL_PATH";
    private const string DefaultPsqlPath = @"C:\Program Files\PostgreSQL\18\bin\psql.exe";
    private const string BackUpDatabase = "finvia_test";
    private const string ExpectedRuntimeRole = "finvia_app";
    private const string ExpectedOwnerRole = "finvia_owner";

    // ---------------------------------------------------------------------------------------------
    // F01 — native ACL canonicalization and fail-closed parsing
    // ---------------------------------------------------------------------------------------------

    [SkippableFact]
    public void Postgres_restore_has_no_production_acl_grammar_parser_fallback()
    {
        var restoreText = File.ReadAllText(FindScript("Test-FinviaPostgresRestore.ps1"), Encoding.UTF8);

        Assert.DoesNotContain("ConvertFrom-PgAclGrammar", restoreText, StringComparison.Ordinal);
        Assert.DoesNotContain("ConvertFrom-PgAcl", restoreText, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void Postgres_restore_legacy_acl_and_invalid_tuple_shapes_fail_closed()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 helper harness requires Windows.");

        var tempDir = CreateTempDirectory("f01-shapes");
        try
        {
            var helpersPath = EmitRestoreHelpers(tempDir);
            var harnessPath = Path.Combine(tempDir, "f01-shapes.ps1");
            File.WriteAllText(harnessPath, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "$PsqlPath = 'psql'; $ExpectedServerAddr = '127.0.0.1'",
                $". '{Escape(helpersPath)}'",
                "function Assert-Rejected($entry, $pattern, $label) {",
                "  $err = ''",
                "  try { $null = Resolve-ObjectAclTuples -Entry $entry -ObjectLabel 'probe' } catch { $err = $_.Exception.Message }",
                "  if ($err -notmatch $pattern) { throw ('{0} was not rejected as expected: {1}' -f $label, $err) }",
                "}",
                "# 1. Legacy non-empty ACL without the native parser must fail closed.",
                "Assert-Rejected ([pscustomobject]@{ acl='finvia_owner=arwdDxtm/finvia_owner' }) 'valid PostgreSQL psql executable is required' 'legacy non-empty ACL'",
                "# 2. Ambiguous legacy empty ACL must fail closed.",
                "Assert-Rejected ([pscustomobject]@{ acl='' }) 'Ambiguous legacy empty ACL' 'ambiguous empty ACL'",
                "Assert-Rejected ([pscustomobject]@{ acl=''; aclState='' }) 'Ambiguous legacy empty ACL' 'ambiguous empty ACL with blank state'",
                "# 3. Unknown aclState must fail closed.",
                "Assert-Rejected ([pscustomobject]@{ acl='x'; aclState='partially_explicit' }) 'Unrecognized aclState' 'unknown aclState'",
                "# 4. Null aclTuples must fail closed.",
                "Assert-Rejected ([pscustomobject]@{ acl='x'; aclState='explicit'; aclTuples=$null }) 'Malformed aclTuples' 'null aclTuples'",
                "# 5. Contradictory empty state with tuples must fail closed.",
                "$tuple = [pscustomobject]@{ grantor='finvia_owner'; granteeKind='role'; grantee='finvia_owner'; privilegeType='SELECT'; isGrantable=$false }",
                "Assert-Rejected ([pscustomobject]@{ acl=''; aclState='explicit_empty'; aclTuples=@($tuple) }) 'Contradictory ACL evidence' 'explicit_empty with tuples'",
                "# 6. Missing isGrantable must fail closed.",
                "Assert-Rejected ([pscustomobject]@{ aclTuples=@([pscustomobject]@{ grantor='finvia_owner'; granteeKind='role'; grantee='finvia_owner'; privilegeType='SELECT' }) }) 'Malformed ACL tuple' 'tuple without isGrantable'",
                "# 7. Invalid granteeKind must fail closed.",
                "Assert-Rejected ([pscustomobject]@{ aclTuples=@([pscustomobject]@{ grantor='finvia_owner'; granteeKind='group'; grantee='finvia_owner'; privilegeType='SELECT'; isGrantable=$false }) }) 'Malformed ACL tuple' 'invalid granteeKind'",
                "# 8. Blank privilege type must fail closed.",
                "Assert-Rejected ([pscustomobject]@{ aclTuples=@([pscustomobject]@{ grantor='finvia_owner'; granteeKind='role'; grantee='finvia_owner'; privilegeType=''; isGrantable=$false }) }) 'Malformed ACL tuple' 'blank privilegeType'",
                "# 9. Valid native tuples still resolve, and an explicit empty ACL stays an empty set.",
                "$ok = Resolve-ObjectAclTuples -Entry ([pscustomobject]@{ acl=''; aclState='explicit'; aclTuples=@($tuple) }) -ObjectLabel 'ok'",
                "if (@($ok.Tuples).Count -ne 1) { throw 'Expected one resolved tuple' }",
                "$empty = Resolve-ObjectAclTuples -Entry ([pscustomobject]@{ acl=''; aclState='explicit_empty' }) -ObjectLabel 'empty'",
                "if (@($empty.Tuples).Count -ne 0 -or $empty.AclState -cne 'explicit_empty') { throw 'Expected empty explicit ACL' }",
                "Write-Output 'F01_SHAPES_OK'"), Encoding.UTF8);

            var (exitCode, output) = RunScript(harnessPath, []);
            Assert.True(exitCode == 0, $"F01 tuple-shape harness failed: {output}");
            Assert.Contains("F01_SHAPES_OK", output, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [SkippableFact]
    public void Postgres_restore_native_acl_parser_rejects_psql_failures_and_malformed_json()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 helper harness requires Windows.");

        var tempDir = CreateTempDirectory("f01-native");
        try
        {
            var helpersPath = EmitRestoreHelpers(tempDir);
            var mockScript = Path.Combine(tempDir, "psql-acl-mock.ps1");
            File.WriteAllText(mockScript, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "switch ($env:FINVIA_MOCK_ACL_MODE) {",
                "  'fail' { [Console]::Error.WriteLine('ERROR:  syntax error in aclitem'); exit 1 }",
                "  'invalid-json' { Write-Output '[not-json'; exit 0 }",
                "  'no-json' { Write-Output 'nothing useful'; exit 0 }",
                "  'empty-array' { Write-Output '[]'; exit 0 }",
                "  'bad-shape' { Write-Output '[{\"grantor\":\"finvia_owner\",\"granteeKind\":\"role\",\"grantee\":\"finvia_owner\",\"privilegeType\":\"SELECT\"}]'; exit 0 }",
                "  default { Write-Output '[{\"grantor\":\"finvia_owner\",\"granteeKind\":\"role\",\"grantee\":\"finvia_owner\",\"privilegeType\":\"SELECT\",\"isGrantable\":false}]'; exit 0 }",
                "}"), Encoding.UTF8);

            var mockPsql = Path.Combine(tempDir, "psql.cmd");
            File.WriteAllText(mockPsql,
                "@echo off\r\n" +
                "powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0psql-acl-mock.ps1\" %*\r\n" +
                "exit /b %ERRORLEVEL%\r\n",
                Encoding.ASCII);

            var harnessPath = Path.Combine(tempDir, "f01-native.ps1");
            File.WriteAllText(harnessPath, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "$PsqlPath = 'psql'; $ExpectedServerAddr = '127.0.0.1'",
                $". '{Escape(helpersPath)}'",
                "function Assert-NativeRejected($mode, $pattern, $label) {",
                "  $env:FINVIA_MOCK_ACL_MODE = $mode",
                "  $err = ''",
                $"  try {{ $null = Resolve-ObjectAclTuples -Entry ([pscustomobject]@{{ acl='finvia_owner=arwdDxtm/finvia_owner' }}) -ObjectLabel 'probe' -PsqlPath '{Escape(mockPsql)}' }} catch {{ $err = $_.Exception.Message }}",
                "  if ($err -notmatch $pattern) { throw ('{0} was not rejected as expected: {1}' -f $label, $err) }",
                "}",
                "Assert-NativeRejected 'fail' 'canonicalization failed' 'psql exit code 1'",
                "Assert-NativeRejected 'invalid-json' 'returned invalid JSON' 'malformed native JSON'",
                "Assert-NativeRejected 'no-json' 'returned no JSON array' 'missing native JSON payload'",
                "Assert-NativeRejected 'empty-array' 'returned empty tuple set' 'empty tuple set for non-empty ACL'",
                "Assert-NativeRejected 'bad-shape' 'unexpected tuple shape' 'unexpected native tuple shape'",
                "$env:FINVIA_MOCK_ACL_MODE = 'ok'",
                $"$parsed = Resolve-ObjectAclTuples -Entry ([pscustomobject]@{{ acl='finvia_owner=arwdDxtm/finvia_owner' }}) -ObjectLabel 'probe' -PsqlPath '{Escape(mockPsql)}'",
                "if (@($parsed.Tuples).Count -ne 1 -or $parsed.AclState -cne 'legacy_non_empty') { throw 'Expected one legacy_non_empty tuple from native parse' }",
                "Write-Output 'F01_NATIVE_OK'"), Encoding.UTF8);

            var (exitCode, output) = RunScript(harnessPath, []);
            Assert.True(exitCode == 0, $"F01 native-parse harness failed: {output}");
            Assert.Contains("F01_NATIVE_OK", output, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // F02 — VerifyExistingOnly + RemappedOwner
    // ---------------------------------------------------------------------------------------------

    [SkippableFact]
    public void Postgres_restore_refuses_verify_existing_only_with_remapped_owner_before_any_tool()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 restore script requires Windows.");

        var tempDir = CreateTempDirectory("f02");
        try
        {
            var callLog = Path.Combine(tempDir, "calls.log");
            var mockPsql = WriteLoggingStub(tempDir, "psql.cmd", callLog, "PSQL");
            var mockPgRestore = WriteLoggingStub(tempDir, "pg_restore.cmd", callLog, "PGRESTORE");
            var mockCreateDb = WriteLoggingStub(tempDir, "createdb.cmd", callLog, "CREATEDB");

            var (exitCode, output) = RunScript(FindScript("Test-FinviaPostgresRestore.ps1"),
            [
                "-BackupPath", Path.Combine(tempDir, "absent.dump"),
                "-ManifestPath", Path.Combine(tempDir, "absent.manifest.json"),
                "-SourceEvidencePath", Path.Combine(tempDir, "absent.evidence.json"),
                "-ExpectedSourceDatabase", "finvia_test",
                "-ExpectedSourceEvidenceSha256", new string('a', 64),
                "-ExpectedArtifactSha256", new string('b', 64),
                "-TargetDatabase", "finvia_ag01_verify_f02",
                "-VerifyExistingOnly",
                "-RemappedOwner",
                "-ConfirmExistingVerify", "I_APPROVE_EXISTING_VERIFY_ON_finvia_ag01_verify_f02",
                "-PsqlPath", mockPsql,
                "-PgRestorePath", mockPgRestore,
                "-CreateDbPath", mockCreateDb,
            ]);

            Assert.NotEqual(0, exitCode);
            Assert.Contains("Refusing -VerifyExistingOnly combined with -RemappedOwner", output, StringComparison.Ordinal);
            Assert.False(File.Exists(callLog), "No external PostgreSQL utility may run for a rejected remapped existing-only verification.");
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // F03 — trusted manifest hash, single read, same bytes hashed and parsed
    // ---------------------------------------------------------------------------------------------

    [SkippableFact]
    public void Postgres_restore_requires_trusted_manifest_sha256_for_existing_only_and_backup_snapshot()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 restore script requires Windows.");

        var tempDir = CreateTempDirectory("f03-required");
        try
        {
            var callLog = Path.Combine(tempDir, "calls.log");
            var mockPsql = WriteLoggingStub(tempDir, "psql.cmd", callLog, "PSQL");
            var mockPgRestore = WriteLoggingStub(tempDir, "pg_restore.cmd", callLog, "PGRESTORE");
            var mockCreateDb = WriteLoggingStub(tempDir, "createdb.cmd", callLog, "CREATEDB");

            var backupPath = Path.Combine(tempDir, "source.dump");
            var backupBytes = Encoding.ASCII.GetBytes("PGDMP-F03-ARCHIVE");
            File.WriteAllBytes(backupPath, backupBytes);
            var backupSha = Convert.ToHexString(SHA256.HashData(backupBytes)).ToLowerInvariant();

            var (snapshotJson, aggregate) = BackupRestoreVerificationTests.BuildValidPostgresEvidenceJson(
                "finvia_test", ExpectedOwnerRole, CurrentFiveMigrations,
                evidenceOrigin: "BackupSnapshot", importedSnapshotId: "00000003-00000042-1");
            var sourceEvidencePath = Path.Combine(tempDir, "source.evidence.json");
            var sourceBytes = Encoding.UTF8.GetBytes(snapshotJson);
            File.WriteAllBytes(sourceEvidencePath, sourceBytes);
            var sourceSha = Convert.ToHexString(SHA256.HashData(sourceBytes)).ToLowerInvariant();

            var manifestPath = Path.Combine(tempDir, "source.manifest.json");
            WriteManifest(manifestPath, "PostgreSql", "finvia_test", "source.dump", backupBytes.Length,
                backupSha, 10, CurrentFiveMigrations, aggregate, "2026-12-01T00:00:00.000000Z", "BackupSnapshot");
            var manifestSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(manifestPath))).ToLowerInvariant();

            (int Exit, string Out) Run(string[] extra)
            {
                if (File.Exists(callLog))
                {
                    File.Delete(callLog);
                }

                var args = new List<string>
                {
                    "-BackupPath", backupPath,
                    "-ManifestPath", manifestPath,
                    "-SourceEvidencePath", sourceEvidencePath,
                    "-ExpectedSourceDatabase", "finvia_test",
                    "-ExpectedSourceEvidenceSha256", sourceSha,
                    "-ExpectedArtifactSha256", backupSha,
                    "-PsqlPath", mockPsql,
                    "-PgRestorePath", mockPgRestore,
                    "-CreateDbPath", mockCreateDb,
                };
                args.AddRange(extra);
                return RunScript(FindScript("Test-FinviaPostgresRestore.ps1"), [.. args]);
            }

            // 1. VerifyExistingOnly without a trusted manifest hash is refused.
            var (missingVerifyExit, missingVerifyOut) = Run(
            [
                "-TargetDatabase", "finvia_ag01_verify_f03",
                "-VerifyExistingOnly",
                "-ConfirmExistingVerify", "I_APPROVE_EXISTING_VERIFY_ON_finvia_ag01_verify_f03",
            ]);
            Assert.NotEqual(0, missingVerifyExit);
            Assert.Contains("ExpectedManifestSha256 is required", missingVerifyOut, StringComparison.Ordinal);
            Assert.False(File.Exists(callLog), "No external PostgreSQL utility may run before the manifest hash is checked.");

            // 2. A BackupSnapshot verification without a trusted manifest hash is refused.
            var (missingSnapshotExit, missingSnapshotOut) = Run(
            [
                "-TargetDatabase", "finvia_ag01_verify_f03",
                "-ConfirmDisposableRestore", "I_APPROVE_DISPOSABLE_RESTORE_ON_finvia_ag01_verify_f03",
            ]);
            Assert.NotEqual(0, missingSnapshotExit);
            Assert.Contains("ExpectedManifestSha256 is required", missingSnapshotOut, StringComparison.Ordinal);

            // 3. A malformed manifest hash is refused outright.
            var (malformedExit, malformedOut) = Run(
            [
                "-ExpectedManifestSha256", "not-a-sha256",
                "-TargetDatabase", "finvia_ag01_verify_f03",
                "-VerifyExistingOnly",
                "-ConfirmExistingVerify", "I_APPROVE_EXISTING_VERIFY_ON_finvia_ag01_verify_f03",
            ]);
            Assert.NotEqual(0, malformedExit);
            Assert.Contains("ExpectedManifestSha256 must be a 64-character SHA-256 hex string", malformedOut, StringComparison.Ordinal);

            // 4. A manifest hash that does not match the bytes on disk is refused.
            var (mismatchExit, mismatchOut) = Run(
            [
                "-ExpectedManifestSha256", new string('c', 64),
                "-TargetDatabase", "finvia_ag01_verify_f03",
                "-VerifyExistingOnly",
                "-ConfirmExistingVerify", "I_APPROVE_EXISTING_VERIFY_ON_finvia_ag01_verify_f03",
            ]);
            Assert.NotEqual(0, mismatchExit);
            // PowerShell wraps this message at the console width because it carries two full hashes.
            var normalizedMismatchOut = System.Text.RegularExpressions.Regex.Replace(mismatchOut, @"\s+", " ");
            Assert.Contains("does not match trusted ExpectedManifestSha256", normalizedMismatchOut, StringComparison.Ordinal);
            Assert.False(File.Exists(callLog), "No external PostgreSQL utility may run when the manifest hash does not match.");
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [SkippableFact]
    public void Postgres_restore_hashes_the_manifest_bytes_it_parses_once()
    {
        var restoreText = File.ReadAllText(FindScript("Test-FinviaPostgresRestore.ps1"), Encoding.UTF8);

        Assert.Contains("$manifestBytes = [System.IO.File]::ReadAllBytes($ManifestPath)", restoreText, StringComparison.Ordinal);
        Assert.Contains("$actualManifestSha = Get-BytesSha256Hex -Bytes $manifestBytes", restoreText, StringComparison.Ordinal);
        Assert.Contains("[System.Text.Encoding]::UTF8.GetString($manifestBytes)", restoreText, StringComparison.Ordinal);

        // A second, independent read of the manifest would let an edited file be hashed and a different
        // file parsed.
        Assert.DoesNotContain("ReadAllText($ManifestPath", restoreText, StringComparison.Ordinal);
        Assert.DoesNotContain("Get-FileSha256Hex -Path $ManifestPath", restoreText, StringComparison.Ordinal);
        Assert.Equal(1, CountOccurrences(restoreText, "ReadAllBytes($ManifestPath"));
    }

    // ---------------------------------------------------------------------------------------------
    // F04 — complete security evidence is mandatory for separated verification
    // ---------------------------------------------------------------------------------------------

    [SkippableFact]
    public void Postgres_restore_invariants_fail_closed_when_security_evidence_is_incomplete()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 helper harness requires Windows.");

        var tempDir = CreateTempDirectory("f04");
        try
        {
            var helpersPath = EmitRestoreHelpers(tempDir);
            var evidencePath = EmitEvidence(tempDir);
            var harnessPath = Path.Combine(tempDir, "f04.ps1");
            File.WriteAllText(harnessPath, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "$PsqlPath = 'psql'; $ExpectedServerAddr = '127.0.0.1'",
                $". '{Escape(helpersPath)}'",
                $"$evidencePath = '{Escape(evidencePath)}'",
                "function Get-FreshMetadata { return (Get-Content -LiteralPath $evidencePath -Raw | ConvertFrom-Json).securityMetadata }",
                "function Assert-SectionRejected($section, $pattern) {",
                "  $sec = Get-FreshMetadata",
                "  $sec.PSObject.Properties.Remove($section)",
                "  $err = ''",
                "  try { Test-DatabaseAndRoleSecurityInvariants -RestoredSec $sec -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot' } catch { $err = $_.Exception.Message }",
                "  if ($err -notmatch $pattern) { throw ('missing {0} was not rejected as expected: {1}' -f $section, $err) }",
                "}",
                "# A complete separated-role metadata set is accepted before any mutation.",
                "Test-DatabaseAndRoleSecurityInvariants -RestoredSec (Get-FreshMetadata) -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot'",
                "Assert-SectionRejected 'databaseSecurity' 'databaseSecurity'",
                "Assert-SectionRejected 'roleSecurity' 'roleSecurity'",
                "Assert-SectionRejected 'schemaOwnership' 'schemaOwnership'",
                "Assert-SectionRejected 'objectInventory' 'objectInventory'",
                "Assert-SectionRejected 'effectiveTablePrivileges' 'effectiveTablePrivileges'",
                "Assert-SectionRejected 'effectiveColumnPrivileges' 'effectiveColumnPrivileges'",
                "# Missing per-role effective database privileges is incomplete evidence too.",
                "$sec = Get-FreshMetadata",
                "$sec.roleSecurity.PSObject.Properties.Remove('databaseConnectRoles')",
                "$err = ''",
                "try { Test-DatabaseAndRoleSecurityInvariants -RestoredSec $sec -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot' } catch { $err = $_.Exception.Message }",
                "if ($err -notmatch 'databaseConnectRoles') { throw ('missing databaseConnectRoles was not rejected: ' + $err) }",
                "# Historical single-role evidence keeps its legacy shape and is still accepted.",
                "$legacy = Get-FreshMetadata",
                "foreach ($section in @('databaseSecurity', 'roleSecurity', 'objectInventory', 'effectiveTablePrivileges', 'effectiveColumnPrivileges')) { $legacy.PSObject.Properties.Remove($section) }",
                "Test-DatabaseAndRoleSecurityInvariants -RestoredSec $legacy -ExpectedOwnerRole 'finvia_test' -ExpectedRuntimeRole 'finvia_test' -EvidenceOrigin 'PreservedSourcePostHoc'",
                "Write-Output 'F04_OK'"), Encoding.UTF8);

            var (exitCode, output) = RunScript(harnessPath, []);
            Assert.True(exitCode == 0, $"F04 fail-closed harness failed: {output}");
            Assert.Contains("F04_OK", output, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // F05 / F06 — exact approved contract: attributes, memberships, matrices, ownership
    // ---------------------------------------------------------------------------------------------

    [SkippableFact]
    public void Postgres_restore_enforces_approved_role_attributes_memberships_and_privileges()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 helper harness requires Windows.");

        var tempDir = CreateTempDirectory("f05");
        try
        {
            var helpersPath = EmitRestoreHelpers(tempDir);
            var evidencePath = EmitEvidence(tempDir);
            var harnessPath = Path.Combine(tempDir, "f05.ps1");
            File.WriteAllText(harnessPath, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "$PsqlPath = 'psql'; $ExpectedServerAddr = '127.0.0.1'",
                $". '{Escape(helpersPath)}'",
                $"$evidencePath = '{Escape(evidencePath)}'",
                "function Get-FreshMetadata { return (Get-Content -LiteralPath $evidencePath -Raw | ConvertFrom-Json).securityMetadata }",
                "function Get-Role($sec, $name) { return @($sec.roleSecurity.roles | Where-Object { $_.rolname -ceq $name })[0] }",
                "function Get-EffectiveRow($sec, $table, $role) { return @($sec.effectiveTablePrivileges | Where-Object { $_.tableName -ceq $table -and $_.role -ceq $role })[0] }",
                "function Get-ConnectRow($sec) { return @($sec.roleSecurity.databaseConnectRoles | Where-Object { $_.rolname -ceq 'finvia_app' })[0] }",
                "function Assert-Rejected($sec, $pattern, $label) {",
                "  $err = ''",
                "  try { Test-DatabaseAndRoleSecurityInvariants -RestoredSec $sec -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot' } catch { $err = $_.Exception.Message }",
                "  if ($err -notmatch $pattern) { throw ('{0} was not rejected as expected: {1}' -f $label, $err) }",
                "}",
                "Test-DatabaseAndRoleSecurityInvariants -RestoredSec (Get-FreshMetadata) -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot'",
                "# Role attributes: LOGIN, NOINHERIT, no elevated attribute.",
                "$sec = Get-FreshMetadata; (Get-Role $sec 'finvia_app').rolinherit = $true",
                "Assert-Rejected $sec 'NOINHERIT' 'INHERIT runtime role'",
                "$sec = Get-FreshMetadata; (Get-Role $sec 'finvia_owner').rolinherit = $true",
                "Assert-Rejected $sec 'NOINHERIT' 'INHERIT owner role'",
                "$sec = Get-FreshMetadata; (Get-Role $sec 'finvia_app').rolcanlogin = $false",
                "Assert-Rejected $sec 'does not hold LOGIN' 'runtime role without LOGIN'",
                "$sec = Get-FreshMetadata; (Get-Role $sec 'finvia_owner').rolreplication = $true",
                "Assert-Rejected $sec 'elevated privilege' 'replicating owner role'",
                "$sec = Get-FreshMetadata; (Get-Role $sec 'finvia_app').rolbypassrls = $true",
                "Assert-Rejected $sec 'elevated privilege' 'bypassrls runtime role'",
                "# Memberships in either direction are rejected.",
                "$sec = Get-FreshMetadata; $sec.roleSecurity.roleMemberships = @([pscustomobject]@{ role='finvia_owner'; member='finvia_app'; grantor='postgres'; adminOption=$false; inheritOption=$false; setOption=$false })",
                "Assert-Rejected $sec 'role membership' 'runtime member of owner'",
                "$sec = Get-FreshMetadata; $sec.roleSecurity.roleMemberships = @([pscustomobject]@{ role='unapproved_group'; member='finvia_app'; grantor='postgres'; adminOption=$false; inheritOption=$false; setOption=$false })",
                "Assert-Rejected $sec 'role membership' 'runtime member of an unrelated role'",
                "$sec = Get-FreshMetadata; $sec.roleSecurity.roleMemberships = @([pscustomobject]@{ role='finvia_app'; member='finvia_owner'; grantor='postgres'; adminOption=$false; inheritOption=$false; setOption=$false })",
                "Assert-Rejected $sec 'role membership' 'owner member of runtime'",
                "# The exact eight-privilege matrix.",
                "$sec = Get-FreshMetadata; (Get-EffectiveRow $sec 'plt_company' 'finvia_app').DELETE = $true",
                "Assert-Rejected $sec 'Effective privilege matrix invariant failed' 'DELETE on an amendable table'",
                "$sec = Get-FreshMetadata; (Get-EffectiveRow $sec 'plt_audit_event' 'finvia_app').UPDATE = $true",
                "Assert-Rejected $sec 'Effective privilege matrix invariant failed' 'UPDATE on an append-only table'",
                "$sec = Get-FreshMetadata; (Get-EffectiveRow $sec '__EFMigrationsHistory' 'finvia_app').SELECT = $true",
                "Assert-Rejected $sec 'Effective privilege matrix invariant failed' 'SELECT on migration history'",
                "$sec = Get-FreshMetadata; (Get-EffectiveRow $sec 'plt_company' 'finvia_app').MAINTAIN = $true",
                "Assert-Rejected $sec 'Effective privilege matrix invariant failed' 'MAINTAIN on an amendable table'",
                "$sec = Get-FreshMetadata; (Get-EffectiveRow $sec 'plt_company' 'finvia_owner').INSERT = $false",
                "Assert-Rejected $sec 'Effective privilege matrix invariant failed' 'owner without INSERT'",
                "# Effective database privileges.",
                "$sec = Get-FreshMetadata; $connectRow = Get-ConnectRow $sec; $connectRow.hasCreate = $true",
                "Assert-Rejected $sec 'can create schemas' 'runtime CREATE on database'",
                "$sec = Get-FreshMetadata; $connectRow = Get-ConnectRow $sec; $connectRow.hasTemp = $true",
                "Assert-Rejected $sec 'temporary objects' 'runtime TEMPORARY on database'",
                "$sec = Get-FreshMetadata; $connectRow = Get-ConnectRow $sec; $connectRow.hasConnect = $false",
                "Assert-Rejected $sec 'cannot connect' 'runtime without CONNECT'",
                "$sec = Get-FreshMetadata; $sec.databaseSecurity.aclTuples += [pscustomobject]@{ grantor='finvia_owner'; granteeKind='role'; grantee='finvia_app'; privilegeType='CREATE'; isGrantable=$false }",
                "Assert-Rejected $sec 'CREATE or TEMPORARY' 'runtime CREATE in the database ACL'",
                "# Schema, function, column, default and grant-option guarantees.",
                "$sec = Get-FreshMetadata; $sec.schemaOwnership.aclTuples += [pscustomobject]@{ grantor='finvia_owner'; granteeKind='role'; grantee='finvia_app'; privilegeType='CREATE'; isGrantable=$false }",
                "Assert-Rejected $sec 'can create objects in schema' 'runtime CREATE on schema'",
                "$sec = Get-FreshMetadata; $sec.functions[0].aclTuples += [pscustomobject]@{ grantor='finvia_owner'; granteeKind='public'; grantee='PUBLIC'; privilegeType='EXECUTE'; isGrantable=$false }",
                "Assert-Rejected $sec 'PUBLIC holds EXECUTE' 'PUBLIC EXECUTE on the trigger function'",
                "$sec = Get-FreshMetadata; $sec.schemaOwnership.aclTuples += [pscustomobject]@{ grantor='finvia_owner'; granteeKind='public'; grantee='PUBLIC'; privilegeType='USAGE'; isGrantable=$false }",
                "Assert-Rejected $sec 'PUBLIC holds privileges on schema' 'PUBLIC USAGE on schema'",
                "$sec = Get-FreshMetadata; $sec.columnAcls = @([pscustomobject]@{ tableName='plt_company'; columnName='name'; aclState='explicit'; aclTuples=@() })",
                "Assert-Rejected $sec 'explicit column-level ACLs' 'explicit column ACL'",
                "$sec = Get-FreshMetadata; $sec.defaultPrivileges = @([pscustomobject]@{ roleName='finvia_owner'; schemaName='public'; objType='r' })",
                "Assert-Rejected $sec 'default privileges exist' 'default privileges for the owner'",
                "$sec = Get-FreshMetadata; $sec.tables[1].aclTuples += [pscustomobject]@{ grantor='finvia_owner'; granteeKind='role'; grantee='finvia_app'; privilegeType='SELECT'; isGrantable=$true }",
                "Assert-Rejected $sec 'WITH GRANT OPTION' 'runtime grant option'",
                "$sec = Get-FreshMetadata; $sec.tables[1].owner = 'finvia_app'",
                "Assert-Rejected $sec 'owns table' 'runtime table ownership'",
                "$sec = Get-FreshMetadata; $sec.databaseSecurity.owner = 'finvia_app'",
                "Assert-Rejected $sec 'Database owner invariant failed' 'runtime database ownership'",
                "Write-Output 'F05_OK'"), Encoding.UTF8);

            var (exitCode, output) = RunScript(harnessPath, []);
            Assert.True(exitCode == 0, $"F05 contract harness failed: {output}");
            Assert.Contains("F05_OK", output, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [SkippableFact]
    public void Postgres_restore_enforces_the_enumerated_relation_inventory_scope()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 helper harness requires Windows.");

        var tempDir = CreateTempDirectory("f05-inventory");
        try
        {
            var helpersPath = EmitRestoreHelpers(tempDir);
            var evidencePath = EmitEvidence(tempDir);
            var harnessPath = Path.Combine(tempDir, "f05-inventory.ps1");
            File.WriteAllText(harnessPath, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "$PsqlPath = 'psql'; $ExpectedServerAddr = '127.0.0.1'",
                $". '{Escape(helpersPath)}'",
                $"$evidencePath = '{Escape(evidencePath)}'",
                "function Get-FreshMetadata { return (Get-Content -LiteralPath $evidencePath -Raw | ConvertFrom-Json).securityMetadata }",
                "function Assert-Rejected($sec, $pattern, $label) {",
                "  $err = ''",
                "  try { Test-DatabaseAndRoleSecurityInvariants -RestoredSec $sec -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot' } catch { $err = $_.Exception.Message }",
                "  if ($err -notmatch $pattern) { throw ('{0} was not rejected as expected: {1}' -f $label, $err) }",
                "}",
                "Test-DatabaseAndRoleSecurityInvariants -RestoredSec (Get-FreshMetadata) -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot'",
                "# A view, materialized view, foreign table or sequence in public is unexpected.",
                "$sec = Get-FreshMetadata; $sec.objectInventory.relations += [pscustomobject]@{ name='an_unexpected_view'; relkind='v'; owner='finvia_owner' }",
                "Assert-Rejected $sec 'unexpected relation class' 'unexpected view'",
                "$sec = Get-FreshMetadata; $sec.objectInventory.relations += [pscustomobject]@{ name='an_unexpected_sequence'; relkind='S'; owner='finvia_owner' }",
                "Assert-Rejected $sec 'unexpected relation class' 'unexpected sequence'",
                "# A missing approved table or an extra ordinary table is rejected.",
                "$sec = Get-FreshMetadata; $sec.objectInventory.relations = @($sec.objectInventory.relations | Where-Object { $_.name -cne 'sec_user' })",
                "Assert-Rejected $sec 'Object inventory invariant failed' 'missing approved table'",
                "$sec = Get-FreshMetadata; $sec.objectInventory.relations += [pscustomobject]@{ name='stray_table'; relkind='r'; owner='finvia_owner' }",
                "Assert-Rejected $sec 'Object inventory invariant failed' 'extra ordinary table'",
                "$sec = Get-FreshMetadata; @($sec.objectInventory.relations | Where-Object { $_.name -ceq 'sec_session' })[0].owner = 'finvia_app'",
                "Assert-Rejected $sec 'is owned by' 'relation ownership drift'",
                "# Exactly one ordinary function, owned by finvia_owner.",
                "$sec = Get-FreshMetadata; $sec.objectInventory.procedures += [pscustomobject]@{ name='unexpected_helper'; identityArgs=''; prokind='f'; owner='finvia_owner' }",
                "Assert-Rejected $sec 'Object inventory invariant failed' 'unexpected function'",
                "$sec = Get-FreshMetadata; $sec.objectInventory.procedures[0].prokind = 'p'",
                "Assert-Rejected $sec 'Object inventory invariant failed' 'function recorded as a procedure'",
                "$sec = Get-FreshMetadata; $sec.objectInventory.procedures[0].owner = 'finvia_app'",
                "Assert-Rejected $sec 'is owned by' 'function ownership drift'",
                "Write-Output 'F05_INVENTORY_OK'"), Encoding.UTF8);

            var (exitCode, output) = RunScript(harnessPath, []);
            Assert.True(exitCode == 0, $"F05 inventory harness failed: {output}");
            Assert.Contains("F05_INVENTORY_OK", output, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Credential-gated, read-only coverage of the production path
    // ---------------------------------------------------------------------------------------------

    [SkippableFact]
    public void Postgres_collector_returns_complete_separated_security_metadata()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 evidence collector requires Windows.");
        var psqlPath = TryFindPsqlPath();
        Skip.If(psqlPath is null, "A PostgreSQL 18 psql executable is required for the credential-gated collector test.");
        var adminConnectionString = Environment.GetEnvironmentVariable(AdminConnectionEnvVar);
        Skip.If(string.IsNullOrWhiteSpace(adminConnectionString), $"{AdminConnectionEnvVar} is not set; skipping the credential-gated collector test.");

        var admin = new NpgsqlConnectionStringBuilder(adminConnectionString!);
        Skip.IfNot(string.Equals(admin.Host, "127.0.0.1", StringComparison.Ordinal) || string.Equals(admin.Host, "localhost", StringComparison.OrdinalIgnoreCase),
            $"Refusing a non-loopback administrator endpoint '{admin.Host}'.");
        Skip.IfNot(string.Equals(admin.Database, BackUpDatabase, StringComparison.Ordinal),
            $"Refusing to collect evidence from '{admin.Database}'; only '{BackUpDatabase}' is permitted.");

        var tempDir = CreateTempDirectory("cred-collector");
        var previousPassword = Environment.GetEnvironmentVariable("PGPASSWORD");
        try
        {
            Environment.SetEnvironmentVariable("PGPASSWORD", admin.Password);
            var outputPath = Path.Combine(tempDir, "evidence.json");
            var (exitCode, output) = RunScript(FindScript("Get-FinviaPostgresBackupEvidence.ps1"),
            [
                "-Database", BackUpDatabase,
                "-OutputPath", outputPath,
                "-PgUser", admin.Username!,
                "-PsqlPath", psqlPath!,
                "-EvidenceOrigin", "PreservedSourcePostHoc",
                "-TimeoutSeconds", "180",
            ]);

            Assert.True(exitCode == 0, $"Evidence collection failed: {output}");
            Assert.True(File.Exists(outputPath), "Expected the collector to write an evidence file.");

            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(outputPath));
            var root = document.RootElement;
            Assert.Equal("finvia-postgres-evidence-v1", root.GetProperty("format").GetString());

            var digests = root.GetProperty("tableDigests").EnumerateArray().Select(x => x.GetProperty("tableName").GetString()).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(16, digests.Length);
            Assert.Contains("__EFMigrationsHistory", digests);

            var security = root.GetProperty("securityMetadata");
            foreach (var section in new[] { "databaseSecurity", "roleSecurity", "objectInventory", "effectiveTablePrivileges", "effectiveColumnPrivileges" })
            {
                Assert.True(security.TryGetProperty(section, out _), $"Collected evidence is missing the '{section}' section.");
            }

            Assert.NotEqual(0, security.GetProperty("databaseSecurity").GetProperty("aclTuples").GetArrayLength());
            Assert.NotEqual(0, security.GetProperty("roleSecurity").GetProperty("roles").GetArrayLength());
            Assert.NotEqual(0, security.GetProperty("effectiveTablePrivileges").GetArrayLength());
            Assert.NotEqual(0, security.GetProperty("effectiveColumnPrivileges").GetArrayLength());

            var relations = security.GetProperty("objectInventory").GetProperty("relations").EnumerateArray().ToArray();
            Assert.Equal(16, relations.Length);
            Assert.All(relations, r => Assert.Equal("r", r.GetProperty("relkind").GetString()));

            var appRows = security.GetProperty("effectiveTablePrivileges").EnumerateArray()
                .Where(r => r.GetProperty("role").GetString() == ExpectedRuntimeRole).ToArray();
            Assert.Equal(16, appRows.Length);
            var historyRow = appRows.Single(r => r.GetProperty("tableName").GetString() == "__EFMigrationsHistory");
            Assert.False(historyRow.GetProperty("SELECT").GetBoolean());
            var companyRow = appRows.Single(r => r.GetProperty("tableName").GetString() == "plt_company");
            Assert.True(companyRow.GetProperty("SELECT").GetBoolean());
            Assert.False(companyRow.GetProperty("DELETE").GetBoolean());
        }
        finally
        {
            Environment.SetEnvironmentVariable("PGPASSWORD", previousPassword);
            TryDeleteDirectory(tempDir);
        }
    }

    [SkippableFact]
    public void Postgres_restore_native_acl_parse_handles_quoted_identifiers_on_live_postgresql()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 helper harness requires Windows.");
        var psqlPath = TryFindPsqlPath();
        Skip.If(psqlPath is null, "A PostgreSQL 18 psql executable is required for the credential-gated native ACL test.");
        var adminConnectionString = Environment.GetEnvironmentVariable(AdminConnectionEnvVar);
        Skip.If(string.IsNullOrWhiteSpace(adminConnectionString), $"{AdminConnectionEnvVar} is not set; skipping the credential-gated native ACL test.");

        var admin = new NpgsqlConnectionStringBuilder(adminConnectionString!);
        Skip.IfNot(string.Equals(admin.Database, BackUpDatabase, StringComparison.Ordinal),
            $"Refusing to read ACL metadata from '{admin.Database}'; only '{BackUpDatabase}' is permitted.");

        var tempDir = CreateTempDirectory("cred-acl");
        var previousPassword = Environment.GetEnvironmentVariable("PGPASSWORD");
        try
        {
            Environment.SetEnvironmentVariable("PGPASSWORD", admin.Password);
            var helpersPath = EmitRestoreHelpers(tempDir);
            var harnessPath = Path.Combine(tempDir, "cred-acl.ps1");
            File.WriteAllText(harnessPath, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "$PsqlPath = 'psql'; $ExpectedServerAddr = '127.0.0.1'",
                $". '{Escape(helpersPath)}'",
                $"$psql = '{Escape(psqlPath!)}'",
                $"$adminUser = '{Escape(admin.Username!)}'",
                "# Read-only: the table's real ACL text and a quoted-identifier rendering of it must canonicalize identically.",
                $"$raw = & $psql -X -q -t -A -w -h 127.0.0.1 -p 5432 -U $adminUser -d '{BackUpDatabase}' -v 'ON_ERROR_STOP=1' -c \"SELECT array_to_string(COALESCE(relacl, acldefault('r', relowner)), ','), (SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'public' AND c.relname = 'plt_company') FROM pg_class WHERE oid = 'public.plt_company'::regclass\"",
                "if ($LASTEXITCODE -ne 0) { throw 'Read-only ACL query failed.' }",
                "$line = @($raw | Where-Object { $_ -match '\\|' }) | Select-Object -Last 1",
                "$aclText = ($line -split '\\|')[0].Trim()",
                "if ([string]::IsNullOrWhiteSpace($aclText)) { throw 'Expected a non-empty plt_company ACL to parse natively.' }",
                "$plain = Resolve-ObjectAclTuples -Entry ([pscustomobject]@{ acl=$aclText }) -ObjectLabel 'live-plain' -PsqlPath $psql -AdminUser $adminUser -TargetDatabase 'finvia_test'",
                "# Quote every role token the way PostgreSQL renders identifiers, then require the same tuples.",
                "$quoted = ($aclText -split ',') | ForEach-Object {",
                "  $seg = $_",
                "  $eq = $seg.IndexOf('=')",
                "  if ($eq -lt 1) { throw ('Unexpected aclitem segment: ' + $seg) }",
                "  $grantee = $seg.Substring(0, $eq).Trim('\"')",
                "  $rest = $seg.Substring($eq + 1)",
                "  $slash = $rest.IndexOf('/')",
                "  if ($slash -lt 1) { throw ('Unexpected aclitem grantor: ' + $seg) }",
                "  $privs = $rest.Substring(0, $slash)",
                "  $grantor = $rest.Substring($slash + 1).Trim('\"')",
                "  ('\"' + $grantee + '\"=' + $privs + '/\"' + $grantor + '\"')",
                "}",
                "$quotedText = ($quoted -join ',')",
                "$quotedParsed = Resolve-ObjectAclTuples -Entry ([pscustomobject]@{ acl=$quotedText }) -ObjectLabel 'live-quoted' -PsqlPath $psql -AdminUser $adminUser -TargetDatabase 'finvia_test'",
                "Test-NormalizedAclEquality -SourceAcl $plain -RestoredAcl $quotedParsed -ObjectLabel 'live-quoted-equivalence'",
                "if (@($plain.Tuples).Count -eq 0) { throw 'Expected at least one resolved ACL tuple from live PostgreSQL.' }",
                "Write-Output 'CRED_ACL_OK'"), Encoding.UTF8);

            var (exitCode, output) = RunScript(harnessPath, []);
            Assert.True(exitCode == 0, $"Credential-gated native ACL test failed: {output}");
            Assert.Contains("CRED_ACL_OK", output, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PGPASSWORD", previousPassword);
            TryDeleteDirectory(tempDir);
        }
    }

    [SkippableFact]
    public void Postgres_restore_separated_role_invariants_hold_for_live_collected_evidence()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 verification scripts require Windows.");
        var psqlPath = TryFindPsqlPath();
        Skip.If(psqlPath is null, "A PostgreSQL 18 psql executable is required for the credential-gated invariant test.");
        var adminConnectionString = Environment.GetEnvironmentVariable(AdminConnectionEnvVar);
        Skip.If(string.IsNullOrWhiteSpace(adminConnectionString), $"{AdminConnectionEnvVar} is not set; skipping the credential-gated invariant test.");

        var admin = new NpgsqlConnectionStringBuilder(adminConnectionString!);
        Skip.IfNot(string.Equals(admin.Database, BackUpDatabase, StringComparison.Ordinal),
            $"Refusing to verify '{admin.Database}'; only '{BackUpDatabase}' is permitted.");

        var tempDir = CreateTempDirectory("cred-invariants");
        var previousPassword = Environment.GetEnvironmentVariable("PGPASSWORD");
        try
        {
            Environment.SetEnvironmentVariable("PGPASSWORD", admin.Password);
            var evidencePath = Path.Combine(tempDir, "live.evidence.json");
            var (collectExit, collectOut) = RunScript(FindScript("Get-FinviaPostgresBackupEvidence.ps1"),
            [
                "-Database", BackUpDatabase,
                "-OutputPath", evidencePath,
                "-PgUser", admin.Username!,
                "-PsqlPath", psqlPath!,
                "-EvidenceOrigin", "PreservedSourcePostHoc",
                "-TimeoutSeconds", "180",
            ]);
            Assert.True(collectExit == 0, $"Live evidence collection failed: {collectOut}");

            var helpersPath = EmitRestoreHelpers(tempDir);
            var harnessPath = Path.Combine(tempDir, "cred-invariants.ps1");
            File.WriteAllText(harnessPath, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "$PsqlPath = 'psql'; $ExpectedServerAddr = '127.0.0.1'",
                $". '{Escape(helpersPath)}'",
                $"$metadata = (Get-Content -LiteralPath '{Escape(evidencePath)}' -Raw | ConvertFrom-Json).securityMetadata",
                "Test-DatabaseAndRoleSecurityInvariants -RestoredSec $metadata -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot'",
                "Write-Output 'CRED_INVARIANTS_OK'"), Encoding.UTF8);

            var (exitCode, output) = RunScript(harnessPath, []);
            Assert.True(exitCode == 0, $"Live separated-role invariants failed: {output}");
            Assert.Contains("CRED_INVARIANTS_OK", output, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PGPASSWORD", previousPassword);
            TryDeleteDirectory(tempDir);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------

    private static string? TryFindPsqlPath()
    {
        var configured = Environment.GetEnvironmentVariable(PsqlPathEnvVar);
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return configured;
        }
        return File.Exists(DefaultPsqlPath) ? DefaultPsqlPath : null;
    }

    private static string FindScript(string fileName) =>
        BackupRestoreVerificationTests.FindScriptPath(fileName);

    private static (int ExitCode, string Output) RunScript(string scriptPath, string[] args) =>
        BackupRestoreVerificationTests.RunScript(scriptPath, args);

    private static string Escape(string value) => value.Replace("'", "''", StringComparison.Ordinal);

    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }

    private static string CreateTempDirectory(string prefix)
    {
        var path = Path.Combine(Path.GetTempPath(), $"finvia-{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDeleteDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static string WriteLoggingStub(string directory, string fileName, string callLogPath, string marker)
    {
        var stubPath = Path.Combine(directory, fileName);
        File.WriteAllText(stubPath,
            "@echo off\r\n" +
            $"echo {marker} %*>>\"{callLogPath}\"\r\n" +
            "exit /b 1\r\n",
            Encoding.ASCII);
        return stubPath;
    }

    /// <summary>
    /// Emits the function-only prefix of the restore script (everything above the top-level parameter
    /// validation) so a harness can exercise the real helper functions instead of copies.
    /// </summary>
    private static string EmitRestoreHelpers(string directory)
    {
        var restoreScript = FindScript("Test-FinviaPostgresRestore.ps1");
        var text = File.ReadAllText(restoreScript, Encoding.UTF8);
        var cutIndex = text.IndexOf("if ($PostgresHost -ne", StringComparison.Ordinal);
        Assert.True(cutIndex > 0, "Expected the restore script's top-level validation block.");
        var prefix = text[..cutIndex];
        var bodyStart = prefix.IndexOf("Set-StrictMode", StringComparison.Ordinal);
        Assert.True(bodyStart > 0, "Expected Set-StrictMode in the restore script header.");
        var helpers = prefix[bodyStart..].Replace("$PSScriptRoot", $"'{Escape(Path.GetDirectoryName(restoreScript)!)}'", StringComparison.Ordinal);
        var helpersPath = Path.Combine(directory, "restore-helpers.ps1");
        File.WriteAllText(helpersPath, helpers, Encoding.UTF8);
        return helpersPath;
    }

    private static string EmitEvidence(string directory)
    {
        var (json, _) = BackupRestoreVerificationTests.BuildValidPostgresEvidenceJson(
            BackUpDatabase, ExpectedOwnerRole, CurrentFiveMigrations,
            evidenceOrigin: "BackupSnapshot", importedSnapshotId: "00000003-00000042-1");
        var path = Path.Combine(directory, "contract.evidence.json");
        File.WriteAllText(path, json, new UTF8Encoding(false));
        return path;
    }

    private static void WriteManifest(
        string path,
        string provider,
        string databaseIdentity,
        string fileName,
        long sizeBytes,
        string artifactSha256,
        int archiveEntryCount,
        string[] migrations,
        string logicalDataChecksum,
        string backupCreatedAtUtc,
        string evidenceOrigin)
    {
        var sortedMigrations = migrations.Order(StringComparer.Ordinal).ToArray();
        var manifestCreatedAtUtc = "2026-12-01T00:00:00.000000Z";

        static string Tok(string value) => $"{Encoding.UTF8.GetByteCount(value)}:{value};";

        var builder = new StringBuilder();
        builder.Append(Tok("schemaVersion")).Append(Tok("finvia-backup-manifest-v2"));
        builder.Append(Tok("provider")).Append(Tok(provider));
        builder.Append(Tok("databaseIdentity")).Append(Tok(databaseIdentity));
        builder.Append(Tok("evidenceOrigin")).Append(Tok(evidenceOrigin));
        builder.Append(Tok("artifactFileName")).Append(Tok(fileName));
        builder.Append(Tok("artifactSizeBytes")).Append(Tok(sizeBytes.ToString(CultureInfo.InvariantCulture)));
        builder.Append(Tok("artifactSha256")).Append(Tok(artifactSha256.ToUpperInvariant()));
        builder.Append(Tok("archiveEntryCount")).Append(Tok(archiveEntryCount.ToString(CultureInfo.InvariantCulture)));
        builder.Append(Tok("migrations")).Append(Tok(sortedMigrations.Length.ToString(CultureInfo.InvariantCulture)));
        foreach (var migration in sortedMigrations)
        {
            builder.Append(Tok(migration));
        }
        builder.Append(Tok("logicalDataChecksum")).Append(Tok(logicalDataChecksum.ToUpperInvariant()));
        builder.Append(Tok("backupCreatedAtUtc")).Append(Tok(backupCreatedAtUtc));
        builder.Append(Tok("manifestCreatedAtUtc")).Append(Tok(manifestCreatedAtUtc));

        var manifestSha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new
        {
            schemaVersion = "finvia-backup-manifest-v2",
            provider,
            databaseIdentity,
            evidenceOrigin,
            artifactFileName = fileName,
            artifactSizeBytes = sizeBytes,
            artifactSha256 = artifactSha256.ToUpperInvariant(),
            archiveEntryCount,
            migrations = sortedMigrations,
            logicalDataChecksum = logicalDataChecksum.ToUpperInvariant(),
            backupCreatedAtUtc,
            manifestCreatedAtUtc,
            manifestSha256 = manifestSha,
        }), new UTF8Encoding(false));
    }
}
