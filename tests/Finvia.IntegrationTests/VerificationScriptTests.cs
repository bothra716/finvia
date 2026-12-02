using System.Diagnostics;
using System.Text;
using Finvia.Kernel.Primitives;

namespace Finvia.IntegrationTests;

/// <summary>
/// Regression tests for <c>scripts/verify-historical-audit.ps1</c>,
/// <c>scripts/test-disposable-rollback.ps1</c>, and <see cref="PostgresRoleSeparationTests.ValidateDisposableTarget"/>.
/// </summary>
public sealed class VerificationScriptTests
{
    private const string ValidAuth = "I_APPROVE_DISPOSABLE_ROLLBACK_ON_finvia_disposable_m1";

    [Fact]
    public void Import_ValidatedCompanyIds_rejects_empty_incomplete_duplicate_and_malformed_input()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var (emptyExit, emptyOut) = RunImportValidatedCompanyIds([], expectedCount: 112);
        Assert.NotEqual(0, emptyExit);
        Assert.Contains("empty", emptyOut, StringComparison.OrdinalIgnoreCase);

        var ulids111 = Enumerable.Range(0, 111).Select(_ => Ulid.New().Value).ToArray();
        var (incompleteExit, incompleteOut) = RunImportValidatedCompanyIds(ulids111, expectedCount: 112);
        Assert.NotEqual(0, incompleteExit);
        Assert.Contains("Expected exactly 112", incompleteOut, StringComparison.Ordinal);

        var duplicate = ulids111.Append(ulids111[0]).ToArray();
        var (dupExit, dupOut) = RunImportValidatedCompanyIds(duplicate, expectedCount: 112);
        Assert.NotEqual(0, dupExit);
        Assert.Contains("Duplicate company ULID", dupOut, StringComparison.Ordinal);

        var malformed = ulids111.Append("not-a-valid-ulid").ToArray();
        var (malExit, malOut) = RunImportValidatedCompanyIds(malformed, expectedCount: 112);
        Assert.NotEqual(0, malExit);
        Assert.Contains("Malformed company ULID", malOut, StringComparison.Ordinal);

        var ulids112 = Enumerable.Range(0, 112).Select(_ => Ulid.New().Value).ToArray();
        var (okExit, okOut) = RunImportValidatedCompanyIds(ulids112, expectedCount: 112);
        Assert.True(okExit == 0, $"Expected exit 0 for 112 valid ULIDs, got {okExit}: {okOut}");
        Assert.Contains("COUNT=112", okOut, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Host=127.0.0.1;Port=5432;Database=finvia_test;Username=finvia_owner", ValidAuth)]
    [InlineData("Host=127.0.0.1;Port=5432;Database=finvia_restore_check;Username=finvia_owner", ValidAuth)]
    [InlineData("Host=127.0.0.1;Port=5432;Database=postgres;Username=finvia_owner", ValidAuth)]
    [InlineData("Host=127.0.0.1;Port=5432;Database=finvia_disposable_other;Username=finvia_owner", ValidAuth)]
    [InlineData("Host=db.example.com;Port=5432;Database=finvia_disposable_m1;Username=finvia_owner", ValidAuth)]
    [InlineData("Host=127.0.0.1;Port=5433;Database=finvia_disposable_m1;Username=finvia_owner", ValidAuth)]
    [InlineData("Host=127.0.0.1;Port=5432;Database=finvia_disposable_m1;Username=postgres", ValidAuth)]
    [InlineData("Host=127.0.0.1;Port=5432;Database=finvia_disposable_m1;Username=finvia_owner", null)]
    [InlineData("Host=127.0.0.1;Port=5432;Database=finvia_disposable_m1;Username=finvia_owner", "wrong-token")]
    public void ValidateDisposableTarget_rejects_protected_or_unauthorized_targets(
        string connectionString,
        string? authorization) =>
        Assert.Throws<InvalidOperationException>(() =>
            PostgresRoleSeparationTests.ValidateDisposableTarget(connectionString, authorization));

    [Fact]
    public void ValidateDisposableTarget_accepts_authorized_finvia_disposable_m1_target() =>
        PostgresRoleSeparationTests.ValidateDisposableTarget(
            "Host=127.0.0.1;Port=5432;Database=finvia_disposable_m1;Username=finvia_owner",
            ValidAuth);

    [Fact]
    public void Assert_DisposableEvidence_prevents_false_success_without_live_marker_or_exact_migrations()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-disp-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        var exactMigrations = new[]
        {
            "20261130122056_InitialCreate",
            "20261130130343_AddAuditCheckpoint",
            "20261130134050_AddStatutoryParameterRangeChecks",
            "20261201131502_AddSessionFamilyId",
            "20261201134444_AddCommandIdempotencyRequestHash",
        };

        try
        {
            var consolePath = Path.Combine(tempDir, "console.log");
            File.WriteAllText(consolePath, string.Empty, Encoding.UTF8);

            // Missing live marker (SQL-inspection fallback must be rejected).
            var fallbackTrx = Path.Combine(tempDir, "fallback.trx");
            WriteDisposableTrx(fallbackTrx, includeIdentity: true, stdOut: "SQL inspection only");
            var (fallbackExit, fallbackOut) = RunAssertDisposableEvidence(fallbackTrx, consolePath, exactMigrations);
            Assert.NotEqual(0, fallbackExit);
            Assert.Contains("LIVE_DISPOSABLE_ROLLBACK_EVIDENCE", fallbackOut, StringComparison.Ordinal);

            // Missing test identity.
            var missingIdTrx = Path.Combine(tempDir, "missing-id.trx");
            WriteDisposableTrx(missingIdTrx, includeIdentity: false, stdOut: "LIVE_DISPOSABLE_ROLLBACK_EVIDENCE: db=finvia_disposable_m1, initial=5, rollback_to_0_app_tables=0, rollback_to_0_migrations=0, rollback_to_0_fn=0, rollback_to_0_triggers=0, reapplied=5");
            var (missingIdExit, missingIdOut) = RunAssertDisposableEvidence(missingIdTrx, consolePath, exactMigrations);
            Assert.NotEqual(0, missingIdExit);
            Assert.Contains("missing passed test identity", missingIdOut, StringComparison.Ordinal);

            // Wrong migration list.
            var validTrx = Path.Combine(tempDir, "valid.trx");
            WriteDisposableTrx(validTrx, includeIdentity: true, stdOut: "LIVE_DISPOSABLE_ROLLBACK_EVIDENCE: db=finvia_disposable_m1, initial=5, rollback_to_0_app_tables=0, rollback_to_0_migrations=0, rollback_to_0_fn=0, rollback_to_0_triggers=0, reapplied=5");
            var (wrongMigExit, wrongMigOut) = RunAssertDisposableEvidence(validTrx, consolePath, exactMigrations.Take(4).ToArray());
            Assert.NotEqual(0, wrongMigExit);
            Assert.Contains("Applied migrations mismatch", wrongMigOut, StringComparison.Ordinal);

            // Valid evidence.
            var (okExit, okOut) = RunAssertDisposableEvidence(validTrx, consolePath, exactMigrations);
            Assert.True(okExit == 0, $"Expected exit 0 for valid disposable evidence, got {okExit}: {okOut}");

            // Actual TRX structure with XML namespace, ResultSummary/Output/StdOut, and missing console.log.
            var fullTrx = Path.Combine(tempDir, "full-actual-shape.trx");
            var missingConsoleLog = Path.Combine(tempDir, "does-not-exist-console.log");
            WriteFullActualShapeTrx(
                fullTrx,
                "LIVE_DISPOSABLE_ROLLBACK_EVIDENCE: db=finvia_disposable_m1, initial=5, rollback_to_0_app_tables=0, rollback_to_0_migrations=0, rollback_to_0_fn=0, rollback_to_0_triggers=0, reapplied=5");
            var (fullExit, fullOut) = RunAssertDisposableEvidence(fullTrx, missingConsoleLog, exactMigrations);
            Assert.True(fullExit == 0, $"Expected exit 0 for full actual TRX shape, got {fullExit}: {fullOut}");

            // StrictMode safety: UnitTestResult without <Output> element must fail cleanly on missing marker, not StrictMode property error.
            var noOutputTrx = Path.Combine(tempDir, "no-output.trx");
            WriteFullActualShapeTrx(noOutputTrx, stdOut: null);
            var (noOutExit, noOutText) = RunAssertDisposableEvidence(noOutputTrx, missingConsoleLog, exactMigrations);
            Assert.NotEqual(0, noOutExit);
            Assert.Contains("LIVE_DISPOSABLE_ROLLBACK_EVIDENCE", noOutText, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void AssertPostRollbackState_allows_only_empty_EFMigrationsHistory_table() =>
        PostgresRoleSeparationTests.AssertPostRollbackState(["__EFMigrationsHistory"], [], [], []);

    [Theory]
    [InlineData(new[] { "__EFMigrationsHistory", "plt_company" }, new string[0], new string[0], new string[0])]
    [InlineData(new string[0], new string[0], new string[0], new string[0])]
    [InlineData(new[] { "__EFMigrationsHistory" }, new[] { "20261130122056_InitialCreate" }, new string[0], new string[0])]
    [InlineData(new[] { "__EFMigrationsHistory" }, new string[0], new[] { "plt_audit_event_append_only" }, new string[0])]
    [InlineData(new[] { "__EFMigrationsHistory" }, new string[0], new string[0], new[] { "trg_plt_audit_event_no_update" })]
    public void AssertPostRollbackState_rejects_remaining_application_tables_migrations_functions_or_triggers(
        string[] remainingTables,
        string[] appliedMigrations,
        string[] remainingFunctions,
        string[] remainingTriggers) =>
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            PostgresRoleSeparationTests.AssertPostRollbackState(
                remainingTables,
                appliedMigrations,
                remainingFunctions,
                remainingTriggers));

    [Fact]
    public void Get_AuditReconciliationReport_reconciles_valid_and_invalid_entries_and_fails_closed()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // Observed snapshot: 75 strict + 29 historical-compatible (35 valid entries) + 8 invalid (12 invalid entries) = 47 total.
        var (snapExit, snapOut) = RunGetAuditReconciliationReport(
            totalCompanies: 112,
            strictValid: 75,
            historicalCompatible: 29,
            invalid: 8,
            executionErrors: 0,
            validEntries: 35,
            invalidEntries: 12,
            expectedEntries: 47);
        Assert.Equal(0, snapExit);
        Assert.Contains("EXIT=1", snapOut, StringComparison.Ordinal);
        Assert.Contains("TotalVerifiedValidEntries=35", snapOut, StringComparison.Ordinal);
        Assert.Contains("TotalInvalidEntries=12", snapOut, StringComparison.Ordinal);
        Assert.Contains("TotalObservedEntries=47", snapOut, StringComparison.Ordinal);
        Assert.Contains("ExpectedAuditEntries=47", snapOut, StringComparison.Ordinal);
        Assert.Contains("EntryCountReconciled=True", snapOut, StringComparison.Ordinal);

        // Clean run: 0 invalid, 0 execution errors, 47/47 reconciled -> ExitCode=0.
        var (cleanExit, cleanOut) = RunGetAuditReconciliationReport(112, 80, 32, 0, 0, 47, 0, 47);
        Assert.Equal(0, cleanExit);
        Assert.Contains("EXIT=0", cleanOut, StringComparison.Ordinal);

        // Unreconciled entry count -> ExitCode=1.
        var (mismatchExit, mismatchOut) = RunGetAuditReconciliationReport(112, 80, 32, 0, 0, 46, 0, 47);
        Assert.Equal(0, mismatchExit);
        Assert.Contains("EXIT=1", mismatchOut, StringComparison.Ordinal);
        Assert.Contains("EntryCountReconciled=False", mismatchOut, StringComparison.Ordinal);
    }

    [Fact]
    public void New_DisposableChildEnvironment_confines_inherited_credentials_and_requires_authorization()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-disposable-env-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var disposableScript = FindScriptPath("test-disposable-rollback.ps1");
            var helperPath = Path.Combine(Path.GetDirectoryName(disposableScript)!, "FinviaChildProcess.ps1");

            // The workflow never puts the password into its own environment: psql receives it in a child
            // environment built by the sanitising helper.
            var disposableSource = File.ReadAllText(disposableScript);
            Assert.DoesNotContain("$env:PGPASSWORD", disposableSource, StringComparison.Ordinal);
            Assert.Contains("PGPASSWORD = (ConvertFrom-SecureStringToPlain -Secret $Password)", disposableSource, StringComparison.Ordinal);
            var harnessPath = Path.Combine(tempDir, "disposable-env.ps1");

            var escapedScript = disposableScript.Replace("'", "''", StringComparison.Ordinal);
            var escapedHelper = helperPath.Replace("'", "''", StringComparison.Ordinal);
            var escapedHarness = harnessPath.Replace("'", "''", StringComparison.Ordinal);

            File.WriteAllText(harnessPath, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                $". '{escapedHelper}'",
                $"$ast = [System.Management.Automation.Language.Parser]::ParseFile('{escapedScript}', [ref]$null, [ref]$null)",
                "$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'New-DisposableChildEnvironment' }, $true)",
                "if ($null -eq $fn) { throw 'New-DisposableChildEnvironment not found' }",
                ". ([scriptblock]::Create($fn.Extent.Text))",
                "$disposableAuthorizationPhrase = 'I_APPROVE_DISPOSABLE_ROLLBACK_ON_finvia_disposable_m1'",
                // Synthetic sentinels: the workflow itself is never executed by this test.
                "$env:FINVIA_POSTGRES_ADMIN = 'ZZADMINTOKEN'",
                "$env:FINVIA_POSTGRES = 'ZZRUNTIMETOKEN'",
                "$env:FINVIA_POSTGRES_OWNER = 'ZZOWNERTOKEN'",
                "[Environment]::SetEnvironmentVariable('PGPASSWORD', 'ZZPGPROBETOKEN')",
                "$null = Clear-FinviaInheritedCredentialEnvironment",
                "$environment = New-DisposableChildEnvironment -DisposableConnectionString 'Host=127.0.0.1;Port=5432;Database=finvia_disposable_m1;Username=finvia_owner' -AuthorizationToken $disposableAuthorizationPhrase",
                "if ($environment['FINVIA_POSTGRES_DISPOSABLE'] -notmatch 'Database=finvia_disposable_m1') { throw 'The disposable connection string was not passed.' }",
                "if ($environment['FINVIA_POSTGRES_DISPOSABLE_AUTHORIZED'] -cne $disposableAuthorizationPhrase) { throw 'The authorization token was not passed.' }",
                "foreach ($name in @('FINVIA_POSTGRES_ADMIN', 'FINVIA_POSTGRES', 'FINVIA_POSTGRES_OWNER', 'PGPASSWORD')) { if ($environment.ContainsKey($name)) { throw ('The disposable environment carries ' + $name) } }",
                "$message = ''",
                "try { $null = New-DisposableChildEnvironment -DisposableConnectionString 'Host=127.0.0.1;Port=5432;Database=finvia_disposable_m1;Username=finvia_owner' -AuthorizationToken 'wrong-phrase' } catch { $message = $_.Exception.Message }",
                "if ($message -notmatch 'explicit disposable authorization token') { throw ('An unapproved token was accepted: ' + $message) }",
                "$message = ''",
                "try { $null = New-DisposableChildEnvironment -DisposableConnectionString 'Host=127.0.0.1;Port=5432;Database=finvia_test;Username=finvia_owner' -AuthorizationToken $disposableAuthorizationPhrase } catch { $message = $_.Exception.Message }",
                "if ($message -notmatch 'Database=finvia_disposable_m1') { throw ('An unrelated database was accepted: ' + $message) }",
                "Write-Output 'DISPOSABLE_ENVIRONMENT_ISOLATION_OK'"), Encoding.UTF8);

            var (exitCode, output) = RunPowerShell(string.Join("; ",
                "$ErrorActionPreference = 'Stop'",
                $"& '{escapedHarness}'"));

            Assert.True(exitCode == 0, $"Expected exit 0 isolating the disposable environment, got {exitCode}: {output}");
            Assert.Contains("DISPOSABLE_ENVIRONMENT_ISOLATION_OK", output, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static (int ExitCode, string Output) RunImportValidatedCompanyIds(string[] lines, int expectedCount)
    {
        var scriptPath = FindScriptPath("verify-historical-audit.ps1");
        var arrayLiteral = lines.Length == 0
            ? "@()"
            : "@(" + string.Join(", ", lines.Select(l => "'" + l.Replace("'", "''", StringComparison.Ordinal) + "'")) + ")";

        var command = string.Join("; ",
            "$ErrorActionPreference = 'Stop'",
            $"$tokens = $null; $errors = $null; $ast = [System.Management.Automation.Language.Parser]::ParseFile('{scriptPath.Replace("'", "''", StringComparison.Ordinal)}', [ref]$tokens, [ref]$errors)",
            "if ($errors.Count -gt 0) { throw ('Parse error: ' + ($errors | Out-String)) }",
            "$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Import-ValidatedCompanyIds' }, $true)",
            "if ($null -eq $fn) { throw 'Import-ValidatedCompanyIds not found' }",
            ". ([scriptblock]::Create($fn.Extent.Text))",
            $"$result = Import-ValidatedCompanyIds -RawLines {arrayLiteral} -ExpectedCount {expectedCount}",
            "Write-Output ('COUNT=' + $result.Count)");

        return RunPowerShell(command);
    }

    private static (int ExitCode, string Output) RunAssertDisposableEvidence(
        string trxPath,
        string consolePath,
        string[] appliedMigrations)
    {
        var scriptPath = FindScriptPath("test-disposable-rollback.ps1");
        var migLiteral = "@(" + string.Join(", ", appliedMigrations.Select(m => "'" + m.Replace("'", "''", StringComparison.Ordinal) + "'")) + ")";

        var command = string.Join("; ",
            "$ErrorActionPreference = 'Stop'",
            $"$tokens = $null; $errors = $null; $ast = [System.Management.Automation.Language.Parser]::ParseFile('{scriptPath.Replace("'", "''", StringComparison.Ordinal)}', [ref]$tokens, [ref]$errors)",
            "if ($errors.Count -gt 0) { throw ('Parse error: ' + ($errors | Out-String)) }",
            "$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Assert-DisposableEvidence' }, $true)",
            "if ($null -eq $fn) { throw 'Assert-DisposableEvidence not found' }",
            ". ([scriptblock]::Create($fn.Extent.Text))",
            $"Assert-DisposableEvidence -TrxPath '{trxPath.Replace("'", "''", StringComparison.Ordinal)}' -ConsoleLogPath '{consolePath.Replace("'", "''", StringComparison.Ordinal)}' -AppliedMigrations {migLiteral}");

        return RunPowerShell(command);
    }

    private static (int ExitCode, string Output) RunGetAuditReconciliationReport(
        int totalCompanies,
        int strictValid,
        int historicalCompatible,
        int invalid,
        int executionErrors,
        int validEntries,
        int invalidEntries,
        int expectedEntries)
    {
        var scriptPath = FindScriptPath("verify-historical-audit.ps1");
        var command = string.Join("; ",
            "$ErrorActionPreference = 'Stop'",
            $"$tokens = $null; $errors = $null; $ast = [System.Management.Automation.Language.Parser]::ParseFile('{scriptPath.Replace("'", "''", StringComparison.Ordinal)}', [ref]$tokens, [ref]$errors)",
            "if ($errors.Count -gt 0) { throw ('Parse error: ' + ($errors | Out-String)) }",
            "$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Get-AuditReconciliationReport' }, $true)",
            "if ($null -eq $fn) { throw 'Get-AuditReconciliationReport not found' }",
            ". ([scriptblock]::Create($fn.Extent.Text))",
            $"$r = Get-AuditReconciliationReport -TotalCompanies {totalCompanies} -StrictValid {strictValid} -HistoricalCompatible {historicalCompatible} -Invalid {invalid} -ExecutionErrors {executionErrors} -TotalVerifiedValidEntries {validEntries} -TotalInvalidEntries {invalidEntries} -ExpectedAuditEntries {expectedEntries}",
            "Write-Output ('EXIT=' + $r.ExitCode)",
            "$r.Lines | ForEach-Object { Write-Output $_ }");

        return RunPowerShell(command);
    }

    private static (int ExitCode, string Output) RunPowerShell(string command)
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

        var stdout = process!.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        return (process.ExitCode, stdout + Environment.NewLine + stderr);
    }

    private static void WriteDisposableTrx(string path, bool includeIdentity, string stdOut)
    {
        var testName = includeIdentity
            ? "Finvia.IntegrationTests.PostgresRoleSeparationTests.InitialCreate_rollback_drops_append_only_function_and_reapplication_succeeds"
            : "Finvia.IntegrationTests.PostgresRoleSeparationTests.Other_test";

        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="{Guid.NewGuid()}" name="test" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <ResultSummary outcome="Completed">
                <Counters total="1" executed="1" passed="1" failed="0" error="0" timeout="0" aborted="0" inconclusive="0" passedButRunAborted="0" notRunnable="0" notExecuted="0" disconnected="0" warning="0" completed="0" inProgress="0" pending="0" />
              </ResultSummary>
              <Results>
                <UnitTestResult executionId="{Guid.NewGuid()}" testId="{Guid.NewGuid()}" testName="{testName}" outcome="Passed">
                  <Output>
                    <StdOut>{stdOut}</StdOut>
                  </Output>
                </UnitTestResult>
              </Results>
            </TestRun>
            """;

        File.WriteAllText(path, xml, Encoding.UTF8);
    }

    private static void WriteFullActualShapeTrx(string path, string? stdOut)
    {
        var outputXml = stdOut is null
            ? string.Empty
            : $"""
                  <Output>
                    <StdOut>{stdOut}</StdOut>
                  </Output>
                """;

        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="{Guid.NewGuid()}" name="test-run" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Times creation="2026-12-01T23:14:50.8534241+05:30" queuing="2026-12-01T23:14:50.8534244+05:30" start="2026-12-01T23:14:47.1101743+05:30" finish="2026-12-01T23:14:50.8598945+05:30" />
              <TestSettings name="default" id="{Guid.NewGuid()}">
                <Deployment runDeploymentRoot="test_deploy" />
              </TestSettings>
              <Results>
                <UnitTestResult executionId="{Guid.NewGuid()}" testId="{Guid.NewGuid()}" testName="Finvia.IntegrationTests.PostgresRoleSeparationTests.InitialCreate_rollback_drops_append_only_function_and_reapplication_succeeds" computerName="TESTHOST" duration="00:00:01.9402738" startTime="2026-12-01T23:14:48.7926249+05:30" endTime="2026-12-01T23:14:50.7550092+05:30" testType="{Guid.NewGuid()}" outcome="Passed" testListId="{Guid.NewGuid()}" relativeResultsDirectory="{Guid.NewGuid()}">
            {outputXml}
                </UnitTestResult>
              </Results>
              <TestDefinitions>
                <UnitTest name="Finvia.IntegrationTests.PostgresRoleSeparationTests.InitialCreate_rollback_drops_append_only_function_and_reapplication_succeeds" storage="Finvia.IntegrationTests.dll" id="{Guid.NewGuid()}">
                  <Execution id="{Guid.NewGuid()}" />
                  <TestMethod codeBase="Finvia.IntegrationTests.dll" adapterTypeName="executor://xunit/VsTestRunner3/netcore/" className="Finvia.IntegrationTests.PostgresRoleSeparationTests" name="InitialCreate_rollback_drops_append_only_function_and_reapplication_succeeds" />
                </UnitTest>
              </TestDefinitions>
              <TestEntries />
              <TestLists>
                <TestList name="Results Not in a List" id="{Guid.NewGuid()}" />
              </TestLists>
              <ResultSummary outcome="Completed">
                <Counters total="1" executed="1" passed="1" failed="0" error="0" timeout="0" aborted="0" inconclusive="0" passedButRunAborted="0" notRunnable="0" notExecuted="0" disconnected="0" warning="0" completed="0" inProgress="0" pending="0" />
                <Output>
                  <StdOut>[xUnit.net 00:00:00.00] xUnit.net VSTest Adapter</StdOut>
                </Output>
              </ResultSummary>
            </TestRun>
            """;

        File.WriteAllText(path, xml, Encoding.UTF8);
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
