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
/// external utilities, so they need no PostgreSQL connection. The three live tests are read-only: they
/// never create, drop or modify a database, never run a migration, never change a privilege and never
/// mutate a row.
/// <para>
/// They do not all need the same credentials. The native ACL parsing test needs only the ordinary
/// runtime connection (<c>FINVIA_POSTGRES</c>, which is <c>finvia_app</c> in the separated posture) and a
/// deployable PostgreSQL 18 <c>psql.exe</c>; it is part of the ordinary conformance phase. The collector
/// and live-invariant tests read the whole catalogue and must see <c>FORCE</c> row level security from
/// outside, so they require <c>FINVIA_POSTGRES_ADMIN</c> plus the same <c>psql.exe</c> and run only in the
/// separately authorised administrator evidence phase. Without their credentials they skip rather than
/// report a pass they did not earn.
/// </para>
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
    private const string RuntimeConnectionEnvVar = "FINVIA_POSTGRES";
    private const string OwnerConnectionEnvVar = "FINVIA_POSTGRES_OWNER";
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

    [SkippableFact]
    public void Postgres_restore_rejects_non_boolean_isGrantable_in_supplied_acl_tuples()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 helper harness requires Windows.");

        var tempDir = CreateTempDirectory("f01-grantable-supplied");
        try
        {
            var helpersPath = EmitRestoreHelpers(tempDir);
            var harnessPath = Path.Combine(tempDir, "f01-grantable-supplied.ps1");
            File.WriteAllText(harnessPath, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "$PsqlPath = 'psql'; $ExpectedServerAddr = '127.0.0.1'",
                $". '{Escape(helpersPath)}'",
                "function Assert-GrantableRejected($value, $label) {",
                "  $tuple = [pscustomobject]@{ grantor='finvia_owner'; granteeKind='role'; grantee='finvia_owner'; privilegeType='SELECT'; isGrantable=$value }",
                "  $err = ''",
                "  try { $null = Resolve-ObjectAclTuples -Entry ([pscustomobject]@{ aclTuples=@($tuple) }) -ObjectLabel 'probe' } catch { $err = $_.Exception.Message }",
                "  if ($err -notmatch 'must be a JSON boolean') { throw ('{0} was not rejected as non-boolean: {1}' -f $label, $err) }",
                "}",
                "Assert-GrantableRejected 'true' 'the string true'",
                "Assert-GrantableRejected 'false' 'the string false'",
                "Assert-GrantableRejected 1 'the number 1'",
                "Assert-GrantableRejected 0 'the number 0'",
                "Assert-GrantableRejected @() 'an empty array'",
                "Assert-GrantableRejected @($true) 'an array holding a boolean'",
                "Assert-GrantableRejected ([pscustomobject]@{ value=$true }) 'an object'",
                "Assert-GrantableRejected $null 'null'",
                "function Assert-GrantableAccepted($value, $label) {",
                "  $tuple = [pscustomobject]@{ grantor='finvia_owner'; granteeKind='role'; grantee='finvia_owner'; privilegeType='SELECT'; isGrantable=$value }",
                "  $resolved = Resolve-ObjectAclTuples -Entry ([pscustomobject]@{ aclTuples=@($tuple) }) -ObjectLabel $label",
                "  if (@($resolved.Tuples).Count -ne 1) { throw ('{0} did not resolve to one tuple' -f $label) }",
                "}",
                "Assert-GrantableAccepted $true 'boolean true'",
                "Assert-GrantableAccepted $false 'boolean false'",
                "Write-Output 'F01_GRANTABLE_SUPPLIED_OK'"), Encoding.UTF8);

            var (exitCode, output) = RunScript(harnessPath, []);
            Assert.True(exitCode == 0, $"F01 supplied isGrantable harness failed: {output}");
            Assert.Contains("F01_GRANTABLE_SUPPLIED_OK", output, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [SkippableFact]
    public void Postgres_restore_rejects_non_boolean_isGrantable_in_native_acl_parser_output()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 helper harness requires Windows.");

        var tempDir = CreateTempDirectory("f01-grantable-native");
        try
        {
            var helpersPath = EmitRestoreHelpers(tempDir);
            var mockScript = Path.Combine(tempDir, "psql-grantable-mock.ps1");
            File.WriteAllText(mockScript, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "switch ($env:FINVIA_MOCK_GRANTABLE_MODE) {",
                "  'string' { Write-Output '[{\"grantor\":\"finvia_owner\",\"granteeKind\":\"role\",\"grantee\":\"finvia_owner\",\"privilegeType\":\"SELECT\",\"isGrantable\":\"true\"}]'; exit 0 }",
                "  'number' { Write-Output '[{\"grantor\":\"finvia_owner\",\"granteeKind\":\"role\",\"grantee\":\"finvia_owner\",\"privilegeType\":\"SELECT\",\"isGrantable\":1}]'; exit 0 }",
                "  'array' { Write-Output '[{\"grantor\":\"finvia_owner\",\"granteeKind\":\"role\",\"grantee\":\"finvia_owner\",\"privilegeType\":\"SELECT\",\"isGrantable\":[true]}]'; exit 0 }",
                "  'object' { Write-Output '[{\"grantor\":\"finvia_owner\",\"granteeKind\":\"role\",\"grantee\":\"finvia_owner\",\"privilegeType\":\"SELECT\",\"isGrantable\":{\"value\":true}}]'; exit 0 }",
                "  'null' { Write-Output '[{\"grantor\":\"finvia_owner\",\"granteeKind\":\"role\",\"grantee\":\"finvia_owner\",\"privilegeType\":\"SELECT\",\"isGrantable\":null}]'; exit 0 }",
                "  'true' { Write-Output '[{\"grantor\":\"finvia_owner\",\"granteeKind\":\"role\",\"grantee\":\"finvia_owner\",\"privilegeType\":\"SELECT\",\"isGrantable\":true}]'; exit 0 }",
                "  default { Write-Output '[{\"grantor\":\"finvia_owner\",\"granteeKind\":\"role\",\"grantee\":\"finvia_owner\",\"privilegeType\":\"SELECT\",\"isGrantable\":false}]'; exit 0 }",
                "}"), Encoding.UTF8);

            var mockPsql = Path.Combine(tempDir, "psql.cmd");
            File.WriteAllText(mockPsql,
                "@echo off\r\n" +
                "powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0psql-grantable-mock.ps1\" %*\r\n" +
                "exit /b %ERRORLEVEL%\r\n",
                Encoding.ASCII);

            var harnessPath = Path.Combine(tempDir, "f01-grantable-native.ps1");
            File.WriteAllText(harnessPath, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "$PsqlPath = 'psql'; $ExpectedServerAddr = '127.0.0.1'",
                $". '{Escape(helpersPath)}'",
                "function Assert-NativeGrantableRejected($mode, $label) {",
                "  $env:FINVIA_MOCK_GRANTABLE_MODE = $mode",
                "  $err = ''",
                $"  try {{ $null = Resolve-ObjectAclTuples -Entry ([pscustomobject]@{{ acl='finvia_owner=arwdDxtm/finvia_owner' }}) -ObjectLabel 'probe' -PsqlPath '{Escape(mockPsql)}' }} catch {{ $err = $_.Exception.Message }}",
                "  if ($err -notmatch 'must be a JSON boolean') { throw ('{0} was not rejected as non-boolean: {1}' -f $label, $err) }",
                "}",
                "Assert-NativeGrantableRejected 'string' 'a native string true'",
                "Assert-NativeGrantableRejected 'number' 'a native number'",
                "Assert-NativeGrantableRejected 'array' 'a native array'",
                "Assert-NativeGrantableRejected 'object' 'a native object'",
                "Assert-NativeGrantableRejected 'null' 'native null'",
                "$env:FINVIA_MOCK_GRANTABLE_MODE = 'true'",
                $"$grantable = Resolve-ObjectAclTuples -Entry ([pscustomobject]@{{ acl='finvia_owner=arwdDxtm/finvia_owner' }}) -ObjectLabel 'probe' -PsqlPath '{Escape(mockPsql)}'",
                "if (@($grantable.Tuples).Count -ne 1 -or $grantable.Tuples[0].isGrantable -ne $true) { throw 'Native boolean true was not preserved' }",
                "Write-Output 'F01_GRANTABLE_NATIVE_OK'"), Encoding.UTF8);

            var (exitCode, output) = RunScript(harnessPath, []);
            Assert.True(exitCode == 0, $"F01 native isGrantable harness failed: {output}");
            Assert.Contains("F01_GRANTABLE_NATIVE_OK", output, StringComparison.Ordinal);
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
                "$PsqlPath = 'unused-psql.exe'; $ExpectedServerAddr = '127.0.0.1'",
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
                "# A complete separated-role metadata set includes a genuine empty JSON membership array.",
                "$complete = Get-FreshMetadata",
                "if ($complete.roleSecurity.roleMemberships -isnot [array] -or $complete.roleSecurity.roleMemberships.Count -ne 0) { throw 'Expected the synthetic membership array to be empty.' }",
                "Test-DatabaseAndRoleSecurityInvariants -RestoredSec $complete -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot'",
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
                "function Assert-MembershipsRejected($sec, $label) {",
                "  $err = ''",
                "  try { Test-DatabaseAndRoleSecurityInvariants -RestoredSec $sec -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot' } catch { $err = $_.Exception.Message }",
                "  if ($err -notmatch 'roleSecurity\\.roleMemberships') { throw ('{0} roleMemberships was not rejected as expected: {1}' -f $label, $err) }",
                "}",
                "$sec = Get-FreshMetadata",
                "$sec.roleSecurity.PSObject.Properties.Remove('roleMemberships')",
                "Assert-MembershipsRejected $sec 'missing'",
                "$validMembership = '{\"role\":\"unrelated_group\",\"member\":\"unrelated_user\",\"grantor\":\"postgres\",\"adminOption\":false,\"inheritOption\":true,\"setOption\":false}'",
                "$invalidMemberships = [ordered]@{",
                "  'null field' = 'null'",
                "  'boolean field' = 'false'",
                "  'number field' = '0'",
                "  'string field' = '\"[]\"'",
                "  'object field' = $validMembership",
                "  'null row' = '[null]'",
                "  'scalar row' = '[true]'",
                "  'nested array row' = '[[]]'",
                "  'missing row fields' = '[{}]'",
                "  'missing option' = ('[' + $validMembership.Replace(',\"setOption\":false', '') + ']')",
                "  'numeric member' = ('[' + $validMembership.Replace('\"unrelated_user\"', '2') + ']')",
                "  'empty grantor' = ('[' + $validMembership.Replace('\"postgres\"', '\"\"') + ']')",
                "  'null role' = ('[' + $validMembership.Replace('\"unrelated_group\"', 'null') + ']')",
                "  'string option' = ('[' + $validMembership.Replace('\"inheritOption\":true', '\"inheritOption\":\"true\"') + ']')",
                "}",
                "foreach ($case in $invalidMemberships.GetEnumerator()) {",
                "  $sec = Get-FreshMetadata",
                "  $sec.roleSecurity.roleMemberships = (('{\"value\":' + $case.Value + '}') | ConvertFrom-Json).value",
                "  Assert-MembershipsRejected $sec $case.Key",
                "}",
                "# An actual singleton JSON array with a valid unrelated membership remains accepted.",
                "$complete.roleSecurity.roleMemberships = (('{\"value\":[' + $validMembership + ']}') | ConvertFrom-Json).value",
                "Test-DatabaseAndRoleSecurityInvariants -RestoredSec $complete -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot'",
                "# Historical single-role evidence keeps its legacy shape and is still accepted.",
                "$legacy = Get-FreshMetadata",
                "foreach ($section in @('databaseSecurity', 'roleSecurity', 'objectInventory', 'effectiveTablePrivileges', 'effectiveColumnPrivileges')) { $legacy.PSObject.Properties.Remove($section) }",
                "Test-DatabaseAndRoleSecurityInvariants -RestoredSec $legacy -ExpectedOwnerRole 'finvia_test' -ExpectedRuntimeRole 'finvia_test' -EvidenceOrigin 'PreservedSourcePostHoc'",
                "Write-Output 'F04_OK'"), Encoding.UTF8);

            var (exitCode, output) = RunScript(harnessPath, []);
            Assert.True(exitCode == 0, $"F04 fail-closed harness failed: {output}");
            Assert.Contains("F04_OK", output, StringComparison.Ordinal);
            AssertCompleteEvidenceShapes(tempDir, helpersPath, evidencePath);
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
                "# The owner must hold all three explicit database privileges.",
                "foreach ($priv in @('CREATE', 'TEMPORARY')) {",
                "  $sec = Get-FreshMetadata",
                "  $sec.databaseSecurity.aclTuples = @($sec.databaseSecurity.aclTuples | Where-Object { $_.grantee -cne 'finvia_owner' -or $_.privilegeType -cne $priv })",
                "  Assert-Rejected $sec 'owner must hold exactly CONNECT, CREATE and TEMPORARY' ('owner lacks ' + $priv)",
                "}",
                "# PUBLIC, a third-party grantee, a grant option and a missing runtime CONNECT are all rejected.",
                "$sec = Get-FreshMetadata; $sec.databaseSecurity.aclTuples += [pscustomobject]@{ grantor='postgres'; granteeKind='public'; grantee='PUBLIC'; privilegeType='TEMPORARY'; isGrantable=$false }",
                "Assert-Rejected $sec 'PUBLIC holds privileges' 'PUBLIC TEMPORARY on the database'",
                "$sec = Get-FreshMetadata; $sec.databaseSecurity.aclTuples += [pscustomobject]@{ grantor='postgres'; granteeKind='role'; grantee='reporting_reader'; privilegeType='CONNECT'; isGrantable=$false }",
                "Assert-Rejected $sec 'unexpected grantee' 'third-party database grantee'",
                "$sec = Get-FreshMetadata; $sec.databaseSecurity.aclTuples = @($sec.databaseSecurity.aclTuples | ForEach-Object { if ([string]$_.grantee -ceq 'finvia_app') { [pscustomobject]@{ grantor=$_.grantor; granteeKind=$_.granteeKind; grantee=$_.grantee; privilegeType=$_.privilegeType; isGrantable=$true } } else { $_ } })",
                "Assert-Rejected $sec 'WITH GRANT OPTION' 'database grant option'",
                "$sec = Get-FreshMetadata; $sec.databaseSecurity.aclTuples = @($sec.databaseSecurity.aclTuples | Where-Object { -not ([string]$_.grantee -ceq 'finvia_app') })",
                "Assert-Rejected $sec 'does not hold CONNECT' 'runtime without database CONNECT'",
                "(Get-ConnectRow $sec).hasConnect = $false",
                "Test-DatabaseAndRoleSecurityInvariants -RestoredSec $sec -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot' -RuntimeAccessWithheld $true",
                "$sec = Get-FreshMetadata",
                "$err = ''",
                "try { Test-DatabaseAndRoleSecurityInvariants -RestoredSec $sec -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot' -RuntimeAccessWithheld $true } catch { $err = $_.Exception.Message }",
                "if ($err -notmatch 'runtime privileges must be withheld') { throw ('staged runtime CONNECT was not rejected: ' + $err) }",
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
        Skip.If(psqlPath is null, PsqlSkipReason());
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

    /// <summary>
    /// Proves the production native (<c>aclexplode</c>) parser canonicalises a real <c>acltuple</c> taken
    /// from live PostgreSQL, using the ordinary runtime credentials.
    /// </summary>
    /// <remarks>
    /// Administrator access is not required: <c>pg_class</c>, <c>aclexplode</c> and the catalogue are
    /// readable by any role, and the ACL it parses is the runtime role's own. Nothing is mocked: the
    /// <c>aclitem</c> comes from <c>pg_class.relacl</c> on the live server. The probe asserts what actually
    /// happened rather than what was configured: the database, the connected role, the server address and
    /// port the connection reached, that the role holds neither <c>SUPERUSER</c> nor <c>BYPASSRLS</c>, and
    /// that the transaction was read-only. In the separated posture the runtime role must be
    /// <c>finvia_app</c> against <c>finvia_test</c> at 127.0.0.1:5432.
    /// </remarks>
    [SkippableFact]
    public void Postgres_restore_native_acl_parse_handles_quoted_identifiers_on_live_postgresql()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "PowerShell 5.1 helper harness requires Windows.");

        var psqlPath = TryFindPsqlPath();
        Skip.If(psqlPath is null, PsqlSkipReason());

        var runtimeConnectionString = Environment.GetEnvironmentVariable(RuntimeConnectionEnvVar);
        Skip.If(string.IsNullOrWhiteSpace(runtimeConnectionString),
            $"{RuntimeConnectionEnvVar} is not set, so there is no runtime connection to parse live ACLs with.");

        var runtime = new NpgsqlConnectionStringBuilder(runtimeConnectionString!);
        Skip.IfNot(IsLoopback(runtime.Host), $"Refusing a non-loopback runtime endpoint '{runtime.Host}'.");
        Skip.IfNot(string.Equals(runtime.Database, BackUpDatabase, StringComparison.Ordinal),
            $"Refusing to read ACL metadata from '{runtime.Database}'; only '{BackUpDatabase}' is permitted.");
        Skip.IfNot(runtime.Port == 5432, $"Refusing runtime port {runtime.Port}; only 5432 is permitted.");

        // In the separated posture the runtime role is finvia_app. In the single-role posture it is whatever
        // the runtime connection names, and the probe still has to match it exactly.
        var separated = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(OwnerConnectionEnvVar));
        if (separated)
        {
            Skip.IfNot(string.Equals(runtime.Username, ExpectedRuntimeRole, StringComparison.Ordinal),
                $"Refusing separated-role execution as '{runtime.Username}'; expected '{ExpectedRuntimeRole}'.");
        }

        var runtimeUser = separated ? ExpectedRuntimeRole : (runtime.Username ?? string.Empty);
        Skip.If(string.IsNullOrWhiteSpace(runtimeUser), "The runtime connection string names no username.");

        var tempDir = CreateTempDirectory("runtime-acl");
        var previousPassword = Environment.GetEnvironmentVariable("PGPASSWORD");
        try
        {
            Environment.SetEnvironmentVariable("PGPASSWORD", runtime.Password);
            var helpersPath = EmitRestoreHelpers(tempDir);
            var harnessPath = Path.Combine(tempDir, "runtime-acl.ps1");
            File.WriteAllText(harnessPath, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                "$PsqlPath = 'psql'; $ExpectedServerAddr = '127.0.0.1'",
                $". '{Escape(helpersPath)}'",
                $"$psql = '{Escape(psqlPath!)}'",
                $"$runtimeUser = '{Escape(runtimeUser)}'",
                "# Identity probe inside an explicitly read-only transaction. No administrator access needed.",
                $"$probe = & $psql -X -q -t -A -w -h 127.0.0.1 -p 5432 -U $runtimeUser -d '{BackUpDatabase}' -v 'ON_ERROR_STOP=1' -c \"BEGIN READ ONLY; SELECT current_database() || '|' || current_user || '|' || COALESCE(host(inet_server_addr()), '') || '|' || COALESCE(inet_server_port(), 0)::text || '|' || current_setting('transaction_read_only') || '|' || r.rolsuper::text || '|' || r.rolbypassrls::text FROM pg_roles r WHERE r.rolname = current_user; COMMIT;\"",
                "if ($LASTEXITCODE -ne 0) { throw 'The read-only identity probe failed.' }",
                "$identityLine = @($probe | Where-Object { $_ -match '\\|' }) | Select-Object -First 1",
                "if ([string]::IsNullOrWhiteSpace($identityLine)) { throw 'The identity probe returned no row.' }",
                "$f = $identityLine -split '\\|'",
                "if ($f.Count -ne 7) { throw ('The identity probe returned {0} fields instead of 7.' -f $f.Count) }",
                $"if ($f[0] -cne '{BackUpDatabase}') {{ throw ('Probe connected to database ' + $f[0]) }}",
                "if ($f[1] -cne $runtimeUser) { throw ('Probe connected as ' + $f[1] + ', expected ' + $runtimeUser) }",
                "if ($f[2] -cne '127.0.0.1') { throw ('Probe reached server address ' + $f[2]) }",
                "if ($f[3] -cne '5432') { throw ('Probe reached port ' + $f[3]) }",
                "if ($f[4] -cne 'on') { throw ('Probe transaction_read_only was ' + $f[4] + ', expected on') }",
                "if ($f[5] -cne 'false') { throw 'The runtime role holds SUPERUSER.' }",
                "if ($f[6] -cne 'false') { throw 'The runtime role holds BYPASSRLS.' }",
                "# Read-only: the table's real ACL text and a quoted-identifier rendering of it must canonicalize identically.",
                $"$raw = & $psql -X -q -t -A -w -h 127.0.0.1 -p 5432 -U $runtimeUser -d '{BackUpDatabase}' -v 'ON_ERROR_STOP=1' -c \"SELECT array_to_string(COALESCE(relacl, acldefault('r', relowner)), ','), (SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'public' AND c.relname = 'plt_company') FROM pg_class WHERE oid = 'public.plt_company'::regclass\"",
                "if ($LASTEXITCODE -ne 0) { throw 'The read-only ACL query failed.' }",
                "$aclLine = @($raw | Where-Object { $_ -match '\\|' }) | Select-Object -Last 1",
                "$aclText = ($aclLine -split '\\|')[0].Trim()",
                "if ([string]::IsNullOrWhiteSpace($aclText)) { throw 'Expected a non-empty plt_company ACL to parse natively.' }",
                "$plain = Resolve-ObjectAclTuples -Entry ([pscustomobject]@{ acl=$aclText }) -ObjectLabel 'live-plain' -PsqlPath $psql -AdminUser $runtimeUser -TargetDatabase 'finvia_test'",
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
                "$quotedParsed = Resolve-ObjectAclTuples -Entry ([pscustomobject]@{ acl=$quotedText }) -ObjectLabel 'live-quoted' -PsqlPath $psql -AdminUser $runtimeUser -TargetDatabase 'finvia_test'",
                "Test-NormalizedAclEquality -SourceAcl $plain -RestoredAcl $quotedParsed -ObjectLabel 'live-quoted-equivalence'",
                "if (@($plain.Tuples).Count -eq 0) { throw 'Expected at least one resolved ACL tuple from live PostgreSQL.' }",
                "Write-Output 'CRED_ACL_OK'"), Encoding.UTF8);

            var (exitCode, output) = RunScript(harnessPath, []);
            Assert.True(exitCode == 0, $"The runtime-credential native ACL test failed: {output}");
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
        Skip.If(psqlPath is null, PsqlSkipReason());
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

    /// <summary>
    /// Resolves the psql a live test may use. A configured <c>FINVIA_PSQL_PATH</c> is authoritative: when
    /// it names a missing file this returns <c>null</c> rather than silently using another installation.
    /// </summary>
    private static string? TryFindPsqlPath()
    {
        var configured = Environment.GetEnvironmentVariable(PsqlPathEnvVar);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return File.Exists(configured) ? configured : null;
        }

        return File.Exists(DefaultPsqlPath) ? DefaultPsqlPath : null;
    }

    private static string PsqlSkipReason()
    {
        var configured = Environment.GetEnvironmentVariable(PsqlPathEnvVar);

        return string.IsNullOrWhiteSpace(configured)
            ? $"No PostgreSQL 18 psql was found at '{DefaultPsqlPath}' and {PsqlPathEnvVar} is not set."
            : $"{PsqlPathEnvVar} points at '{configured}', which does not exist; refusing to fall back to another PostgreSQL installation.";
    }

    private static bool IsLoopback(string? host) =>
        string.Equals(host, "127.0.0.1", StringComparison.Ordinal)
        || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);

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
    internal static string EmitRestoreHelpers(string directory)
    {
        var restoreScript = FindScript("Test-FinviaPostgresRestore.ps1");
        var text = File.ReadAllText(restoreScript, Encoding.UTF8);
        var cutIndex = text.IndexOf("\n# Validate the invocation before reading evidence or contacting PostgreSQL.", StringComparison.Ordinal);
        Assert.True(cutIndex > 0, "Expected the restore script's top-level validation block.");
        var prefix = text[..cutIndex];
        var bodyStart = prefix.IndexOf("Set-StrictMode", StringComparison.Ordinal);
        Assert.True(bodyStart > 0, "Expected Set-StrictMode in the restore script header.");
        var helpers = prefix[bodyStart..].Replace("$PSScriptRoot", $"'{Escape(Path.GetDirectoryName(restoreScript)!)}'", StringComparison.Ordinal);
        var helpersPath = Path.Combine(directory, "restore-helpers.ps1");
        File.WriteAllText(helpersPath, helpers, Encoding.UTF8);
        return helpersPath;
    }

    private static void AssertCompleteEvidenceShapes(string directory, string helpersPath, string evidencePath)
    {
        var harnessPath = Path.Combine(directory, "complete-evidence.ps1");
        File.WriteAllText(harnessPath, $$"""
            $ErrorActionPreference = 'Stop'
            $PsqlPath = 'unused-psql.exe'
            $PostgresHost = '127.0.0.1'
            $PostgresPort = 5432
            $ExpectedServerAddr = '127.0.0.1'
            $AdminUser = 'postgres'
            . '{{Escape(helpersPath)}}'
            $fixture = Get-Content -LiteralPath '{{Escape(evidencePath)}}' -Raw
            function New-EvidencePair {
                $src = $fixture | ConvertFrom-Json
                $rst = $fixture | ConvertFrom-Json
                $rst.evidenceOrigin = 'PostRestoreVerification'
                $rst.connection.importedSnapshotId = ''
                return [pscustomobject]@{ SourceEvidence = $src; RestoredEvidence = $rst }
            }
            function Test-EvidencePair($pair) {
                $manifest = [pscustomobject]@{ migrations = $pair.SourceEvidence.migrations; logicalDataChecksum = $pair.SourceEvidence.aggregateSha256 }
                Test-PostRestoreVerification -SourceEvidence $pair.SourceEvidence -RestoredEvidence $pair.RestoredEvidence -Manifest $manifest -ExpectedDatabase 'finvia_test' -ExpectedRuntimeRole 'finvia_app'
            }
            function Set-EvidenceValue($document, $path, $json) {
                $parts = $path.Split('.')
                $record = $document
                for ($i = 0; $i -lt $parts.Count - 1; $i++) {
                    if ($record -is [array]) { $record = $record[[int]$parts[$i]] }
                    else { $record = $record.PSObject.Properties[$parts[$i]].Value }
                }
                $property = $parts[-1]
                if ($json -ceq 'omit') { $record.PSObject.Properties.Remove($property) }
                else {
                    $value = (('{"value":' + $json + '}') | ConvertFrom-Json).value
                    if ($record -is [array]) { $record[[int]$property] = $value }
                    else { $record.PSObject.Properties[$property].Value = $value }
                }
            }
            function Assert-ShapeRejected($pair, $side, $path) {
                $failure = ''
                try { Test-EvidencePair $pair } catch { $failure = $_.Exception.Message }
                $label = "$side.$path" -replace '\.(\d+)(?=\.|$)', '[$1]'
                if (-not $failure.Contains($label)) { throw "$label was not rejected as incomplete or malformed. Actual error: $failure" }
            }
            Test-EvidencePair (New-EvidencePair)
            foreach ($side in @('SourceEvidence', 'RestoredEvidence')) {
                foreach ($case in @(
                    @{ Path = 'securityMetadata.columnAcls'; Json = 'null' }
                    @{ Path = 'securityMetadata.defaultPrivileges'; Json = 'null' }
                    @{ Path = 'securityMetadata.columnAcls'; Json = 'omit' }
                    @{ Path = 'securityMetadata.columnAcls'; Json = '"[]"' }
                    @{ Path = 'securityMetadata.columnAcls'; Json = '[{"tableName":"plt_company","columnName":null,"acl":"","aclState":"explicit_empty","aclTuples":[]}]' }
                    @{ Path = 'securityMetadata.defaultPrivileges'; Json = 'omit' }
                    @{ Path = 'securityMetadata.defaultPrivileges'; Json = '{}' }
                    @{ Path = 'securityMetadata.defaultPrivileges'; Json = '[{"roleName":"postgres","schemaName":"","objType":"invalid","acl":"","aclState":"explicit_empty","aclTuples":[]}]' }
                    @{ Path = 'securityMetadata'; Json = '[]' }
                    @{ Path = 'connection'; Json = 'null' }
                    @{ Path = 'connection.serverPort'; Json = '"5432"' }
                    @{ Path = 'connection.serverPort'; Json = '55432' }
                    @{ Path = 'connection.serverAddr'; Json = '"192.0.2.1"' }
                    @{ Path = 'connection.rolsuper'; Json = '"true"' }
                    @{ Path = 'connection.sessionUser'; Json = 'omit' }
                    @{ Path = 'connection.currentDatabase'; Json = '["finvia_test"]' }
                    @{ Path = 'connection.transactionReadOnly'; Json = '"off"' }
                    @{ Path = 'connection.rowSecurity'; Json = '"on"' }
                    @{ Path = 'connection.importedSnapshotId'; Json = 'null' }
                    @{ Path = 'connection.importedSnapshotId'; Json = '"not-a-snapshot"' }
                    @{ Path = 'capturedAtUtc'; Json = '"not-a-time"' }
                    @{ Path = 'migrations'; Json = '{}' }
                    @{ Path = 'migrations.0'; Json = 'null' }
                    @{ Path = 'tableDigests.0.rowCount'; Json = 'null' }
                    @{ Path = 'tableDigests.0.rowCount'; Json = '1.5' }
                    @{ Path = 'tableDigests.0.rowCount'; Json = '"0"' }
                    @{ Path = 'tableDigests.0.rowCount'; Json = '-1' }
                    @{ Path = 'tableDigests.0.sha256'; Json = 'false' }
                    @{ Path = 'tableDigests.0.sha256'; Json = '"not-a-digest"' }
                    @{ Path = 'aggregateSha256'; Json = 'null' }
                    @{ Path = 'securityMetadata.schemaOwnership.schemaName'; Json = '"private"' }
                    @{ Path = 'securityMetadata.schemaOwnership.owner'; Json = '0' }
                    @{ Path = 'securityMetadata.schemaOwnership.acl'; Json = 'null' }
                    @{ Path = 'securityMetadata.schemaOwnership.aclTuples'; Json = '{}' }
                    @{ Path = 'securityMetadata.schemaOwnership.aclTuples.0.grantor'; Json = '["finvia_owner"]' }
                    @{ Path = 'securityMetadata.schemaOwnership.aclTuples.0.privilegeType'; Json = '"SELECT"' }
                    @{ Path = 'securityMetadata.schemaOwnership.aclTuples.0.isGrantable'; Json = 'null' }
                    @{ Path = 'securityMetadata.tables'; Json = '[null]' }
                    @{ Path = 'securityMetadata.tables'; Json = '[]' }
                    @{ Path = 'securityMetadata.tables.0.rowSecurityEnabled'; Json = '"false"' }
                    @{ Path = 'securityMetadata.tables.0.forceRowSecurity'; Json = 'null' }
                    @{ Path = 'securityMetadata.functions.0.securityDefiner'; Json = '0' }
                    @{ Path = 'securityMetadata.functions.0.definition'; Json = '""' }
                    @{ Path = 'securityMetadata.policies.0.permissive'; Json = 'false' }
                    @{ Path = 'securityMetadata.policies.0.roles'; Json = '"public"' }
                    @{ Path = 'securityMetadata.policies.0.roles.0'; Json = 'null' }
                    @{ Path = 'securityMetadata.policies.0.qual'; Json = 'null' }
                    @{ Path = 'securityMetadata.triggers.0.enabledState'; Json = '"unknown"' }
                    @{ Path = 'securityMetadata.triggers.0.definition'; Json = 'omit' }
                    @{ Path = 'securityMetadata.databaseSecurity'; Json = 'omit' }
                    @{ Path = 'securityMetadata.databaseSecurity.owner'; Json = '"other_owner"' }
                    @{ Path = 'securityMetadata.databaseSecurity.aclState'; Json = 'null' }
                    @{ Path = 'securityMetadata.roleSecurity.roleMemberships'; Json = 'null' }
                    @{ Path = 'securityMetadata.roleSecurity.roles.0.rolsuper'; Json = 'null' }
                    @{ Path = 'securityMetadata.roleSecurity.databaseConnectRoles.0.hasTemp'; Json = '0' }
                    @{ Path = 'securityMetadata.objectInventory.relations'; Json = 'omit' }
                    @{ Path = 'securityMetadata.objectInventory.relations'; Json = '[]' }
                    @{ Path = 'securityMetadata.objectInventory.relations.0.relkind'; Json = '"unknown"' }
                    @{ Path = 'securityMetadata.objectInventory.procedures.0.identityArgs'; Json = 'null' }
                    @{ Path = 'securityMetadata.objectInventory.procedures.0.prokind'; Json = '"unknown"' }
                    @{ Path = 'securityMetadata.effectiveTablePrivileges.0.DELETE'; Json = 'null' }
                    @{ Path = 'securityMetadata.effectiveColumnPrivileges.0.REFERENCES'; Json = '"false"' }
                )) {
                    $pair = New-EvidencePair
                    Set-EvidenceValue $pair.$side $case.Path $case.Json
                    Assert-ShapeRejected $pair $side $case.Path
                }
                $pair = New-EvidencePair
                $sec = $pair.$side.securityMetadata
                $sec.effectiveColumnPrivileges = @($sec.effectiveColumnPrivileges | Where-Object { $_.role -ceq 'finvia_owner' })
                Assert-ShapeRejected $pair $side 'securityMetadata.effectiveColumnPrivileges'
                $pair = New-EvidencePair
                $sec = $pair.$side.securityMetadata
                $sec.roleSecurity.roles += $sec.roleSecurity.roles[0]
                Assert-ShapeRejected $pair $side 'securityMetadata.roleSecurity.roles'
                $pair = New-EvidencePair
                $pair.$side.connection.rolsuper = $false
                $pair.$side.connection.rolbypassrls = $false
                Assert-ShapeRejected $pair $side 'connection.rolbypassrls'
                $pair = New-EvidencePair
                $pair.$side.migrations = @($pair.$side.migrations -join ',')
                Assert-ShapeRejected $pair $side 'migrations'
                $pair = New-EvidencePair
                $pair.$side.migrations = @($pair.$side.migrations[0].ToUpperInvariant()) + $pair.$side.migrations
                Assert-ShapeRejected $pair $side 'migrations'
            }
            $pair = New-EvidencePair
            $extraColumn = @($pair.SourceEvidence.securityMetadata.effectiveColumnPrivileges |
                Where-Object { $_.tableName -ceq 'plt_company' } |
                ForEach-Object {
                    $copy = $_ | ConvertTo-Json -Compress | ConvertFrom-Json
                    $copy.columnName = 'name'
                    $copy
                })
            $pair.SourceEvidence.securityMetadata.effectiveColumnPrivileges += $extraColumn
            Assert-ShapeRejected $pair 'RestoredEvidence' 'securityMetadata.effectiveColumnPrivileges'

            $pair = New-EvidencePair
            $pair.SourceEvidence.evidenceOrigin = 'backupsnapshot'
            Assert-ShapeRejected $pair 'SourceEvidence' 'evidenceOrigin'
            $legacy = New-EvidencePair
            $legacy.SourceEvidence.evidenceOrigin = 'PreservedSourcePostHoc'
            $legacy.SourceEvidence.PSObject.Properties.Remove('capturedAtUtc')
            foreach ($property in @($legacy.SourceEvidence.connection.PSObject.Properties.Name)) {
                if ($property -cnotin @('currentDatabase', 'databaseOwner')) {
                    $legacy.SourceEvidence.connection.PSObject.Properties.Remove($property)
                }
            }
            foreach ($section in @('databaseSecurity', 'roleSecurity', 'objectInventory', 'effectiveTablePrivileges', 'effectiveColumnPrivileges')) {
                $legacy.SourceEvidence.securityMetadata.PSObject.Properties.Remove($section)
            }
            # Exercise legitimate nested empty values and both supported structured legacy ACL forms.
            foreach ($side in @('SourceEvidence', 'RestoredEvidence')) {
                $evidence = $legacy.$side
                $evidence.securityMetadata.policies[0].qual = ''
                $evidence.securityMetadata.policies[0].withCheck = ''
                $evidence.securityMetadata.defaultPrivileges = ('{"rows":[{"roleName":"postgres","schemaName":"","objType":"r","acl":"","aclState":"explicit_empty","aclTuples":[]}]}' | ConvertFrom-Json).rows
                $evidence.securityMetadata.columnAcls = ('{"rows":[{"tableName":"plt_company","columnName":"id","acl":"","aclState":"explicit_empty","aclTuples":[]}]}' | ConvertFrom-Json).rows
                $evidence.tableDigests[0].rowCount = 0
                $evidence.aggregateSha256 = (Test-DigestInventory -Digests $evidence.tableDigests -Label $side).Aggregate
            }
            $legacy.SourceEvidence.securityMetadata.schemaOwnership.PSObject.Properties.Remove('aclState')
            $legacy.SourceEvidence.securityMetadata.schemaOwnership.PSObject.Properties.Remove('acl')
            $legacy.SourceEvidence.securityMetadata.columnAcls[0].PSObject.Properties.Remove('aclTuples')
            $legacy.SourceEvidence.securityMetadata.columnAcls[0].PSObject.Properties.Remove('acl')
            Test-EvidencePair $legacy
            $legacy.SourceEvidence.securityMetadata | Add-Member -NotePropertyName 'roleSecurity' -NotePropertyValue $null
            Assert-ShapeRejected $legacy 'SourceEvidence' 'securityMetadata.roleSecurity'
            $legacy.SourceEvidence.securityMetadata.PSObject.Properties.Remove('roleSecurity')
            $legacy.SourceEvidence.securityMetadata.columnAcls[0] | Add-Member -NotePropertyName 'acl' -NotePropertyValue 'finvia_app=r/finvia_owner'
            Assert-ShapeRejected $legacy 'SourceEvidence' 'securityMetadata.columnAcls.0.acl'
            Write-Output 'COMPLETE_SECURITY_EVIDENCE_OK'
            """, Encoding.UTF8);
        var (exitCode, output) = RunScript(harnessPath, []);
        Assert.True(exitCode == 0, $"Synthetic source and restored evidence shape checks failed: {output}");
        Assert.Contains("COMPLETE_SECURITY_EVIDENCE_OK", output, StringComparison.Ordinal);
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
