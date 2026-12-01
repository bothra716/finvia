using System.Diagnostics;
using System.Text;

namespace Finvia.IntegrationTests;

/// <summary>
/// Regression tests for <c>scripts/run-conformance.ps1</c>: verifies that missing, incomplete,
/// skipped, or under-count TRX evidence fails the runner rather than reporting exit code 0.
/// </summary>
public sealed class ConformanceRunnerTests
{
    [Fact]
    public void The_runner_does_not_use_powershell_star_redirection_and_validates_trx_evidence()
    {
        var scriptPath = FindRunnerPath();
        var script = File.ReadAllText(scriptPath);

        Assert.DoesNotContain("*>", script, StringComparison.Ordinal);
        Assert.Contains("Invoke-DotnetTest", script, StringComparison.Ordinal);
        Assert.Contains("Assert-TrxEvidence", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Preflight_quotes_mixed_case_identifiers_with_format_and_avoids_cli_quote_stripping()
    {
        var scriptPath = FindRunnerPath();
        var script = File.ReadAllText(scriptPath);

        // Windows PowerShell strips embedded double quotes when passing -c $sql to native psql.exe,
        // which would fold "public.\"__EFMigrationsHistory\"" to lowercase public.__efmigrationshistory.
        Assert.DoesNotContain("public.\"__EFMigrationsHistory\"", script, StringComparison.Ordinal);
        Assert.Contains("format('%I.%I', 'public', '__EFMigrationsHistory')", script, StringComparison.Ordinal);
        Assert.Contains("$sql | & $PsqlPath", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Assert_TrxEvidence_rejects_missing_incomplete_skipped_and_undercount_trx_files()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-runner-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var missingTrx = Path.Combine(tempDir, "missing.trx");
            var (missingExit, missingOut) = RunAssertTrxEvidence(missingTrx, separatedRoles: true);
            Assert.NotEqual(0, missingExit);
            Assert.Contains("Missing TRX evidence", missingOut, StringComparison.Ordinal);

            var abortedTrx = Path.Combine(tempDir, "aborted.trx");
            WriteTrx(abortedTrx, outcome: "Aborted", total: 35, executed: 2, passed: 2, failed: 0, aborted: 1, notExecuted: 0);
            var (abortedExit, abortedOut) = RunAssertTrxEvidence(abortedTrx, separatedRoles: true);
            Assert.NotEqual(0, abortedExit);
            Assert.Contains("expected 'Completed'", abortedOut, StringComparison.Ordinal);

            var skippedTrx = Path.Combine(tempDir, "skipped.trx");
            WriteTrx(skippedTrx, outcome: "Completed", total: 35, executed: 35, passed: 22, failed: 0, aborted: 0, notExecuted: 13);
            var (skippedExit, skippedOut) = RunAssertTrxEvidence(skippedTrx, separatedRoles: true);
            Assert.NotEqual(0, skippedExit);
            Assert.Contains("NotExecuted", skippedOut, StringComparison.Ordinal);

            var undercountTrx = Path.Combine(tempDir, "undercount.trx");
            WriteTrx(undercountTrx, outcome: "Completed", total: 30, executed: 30, passed: 30, failed: 0, aborted: 0, notExecuted: 0);
            var (undercountExit, undercountOut) = RunAssertTrxEvidence(undercountTrx, separatedRoles: true);
            Assert.NotEqual(0, undercountExit);
            Assert.Contains("expected exact inventory 35", undercountOut, StringComparison.Ordinal);

            var validTrx = Path.Combine(tempDir, "valid.trx");
            WriteTrx(validTrx, outcome: "Completed", total: 35, executed: 35, passed: 35, failed: 0, aborted: 0, notExecuted: 0);
            var (validExit, validOut) = RunAssertTrxEvidence(validTrx, separatedRoles: true);
            Assert.True(validExit == 0, $"Expected exit code 0 for valid TRX, got {validExit}: {validOut}");

            var missingIdentityTrx = Path.Combine(tempDir, "missing-identity.trx");
            WriteTrx(
                missingIdentityTrx,
                outcome: "Completed",
                total: 35,
                executed: 35,
                passed: 35,
                failed: 0,
                aborted: 0,
                notExecuted: 0,
                includeRequiredIdentities: false);
            var (missingIdExit, missingIdOut) = RunAssertTrxEvidence(missingIdentityTrx, separatedRoles: true);
            Assert.NotEqual(0, missingIdExit);
            Assert.Contains("missing required passed test identity", missingIdOut, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Assert_TrxEvidence_rejects_contradictory_counters_duplicate_results_and_disallowed_outcomes()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-runner-contradict-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var mismatchTrx = Path.Combine(tempDir, "row-mismatch.trx");
            WriteTrx(mismatchTrx, outcome: "Completed", total: 35, executed: 35, passed: 35, failed: 0, aborted: 0, notExecuted: 0, rowCountOverride: 10);
            var (mismatchExit, mismatchOut) = RunAssertTrxEvidence(mismatchTrx, separatedRoles: true);
            Assert.NotEqual(0, mismatchExit);
            Assert.Contains("10 result row(s), expected 35", mismatchOut, StringComparison.Ordinal);

            var duplicateTrx = Path.Combine(tempDir, "duplicate.trx");
            WriteTrx(duplicateTrx, outcome: "Completed", total: 35, executed: 35, passed: 35, failed: 0, aborted: 0, notExecuted: 0, duplicateFirstTestId: true);
            var (duplicateExit, duplicateOut) = RunAssertTrxEvidence(duplicateTrx, separatedRoles: true);
            Assert.NotEqual(0, duplicateExit);
            Assert.Contains("duplicate testId", duplicateOut, StringComparison.Ordinal);

            var disallowedTrx = Path.Combine(tempDir, "disallowed-outcome.trx");
            WriteTrx(disallowedTrx, outcome: "Completed", total: 35, executed: 35, passed: 35, failed: 0, aborted: 0, notExecuted: 0, overrideLastOutcome: "Inconclusive");
            var (disallowedExit, disallowedOut) = RunAssertTrxEvidence(disallowedTrx, separatedRoles: true);
            Assert.NotEqual(0, disallowedExit);
            Assert.Contains("disallowed outcome 'Inconclusive'", disallowedOut, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Assert_TrxEvidence_accepts_distinct_parameterized_tests_with_identical_truncated_display_names()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-runner-theory-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var theoryTrx = Path.Combine(tempDir, "theory-truncated.trx");
            WriteTrx(
                theoryTrx,
                outcome: "Completed",
                total: 35,
                executed: 35,
                passed: 35,
                failed: 0,
                aborted: 0,
                notExecuted: 0,
                duplicateTruncatedTheoryDisplayNames: true);

            var (exit, output) = RunAssertTrxEvidence(theoryTrx, separatedRoles: true);
            Assert.True(exit == 0, $"Expected exit 0 for distinct parameterized testIds sharing truncated display name, got {exit}: {output}");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Assert_TrxEvidence_rejects_duplicate_executionId_and_undefined_testId()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-runner-execid-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var dupExecTrx = Path.Combine(tempDir, "dup-exec.trx");
            WriteTrx(dupExecTrx, outcome: "Completed", total: 35, executed: 35, passed: 35, failed: 0, aborted: 0, notExecuted: 0, duplicateFirstExecutionId: true);
            var (dupExecExit, dupExecOut) = RunAssertTrxEvidence(dupExecTrx, separatedRoles: true);
            Assert.NotEqual(0, dupExecExit);
            Assert.Contains("duplicate executionId", dupExecOut, StringComparison.Ordinal);

            var undefTestTrx = Path.Combine(tempDir, "undef-test.trx");
            WriteTrx(undefTestTrx, outcome: "Completed", total: 35, executed: 35, passed: 35, failed: 0, aborted: 0, notExecuted: 0, omitLastTestDefinition: true);
            var (undefExit, undefOut) = RunAssertTrxEvidence(undefTestTrx, separatedRoles: true);
            Assert.NotEqual(0, undefExit);
            Assert.Contains("absent from TestDefinitions", undefOut, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void New_ConformanceEvidenceDirectory_creates_unique_timestamp_guid_dirs_and_refuses_reuse()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-runner-dir-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var runnerPath = FindRunnerPath();
            var escapedRunner = runnerPath.Replace("'", "''", StringComparison.Ordinal);
            var escapedRoot = tempDir.Replace("'", "''", StringComparison.Ordinal);

            var createScript = string.Join("; ",
                "$ErrorActionPreference = 'Stop'",
                "$ProgressPreference = 'SilentlyContinue'",
                $"$tokens = $null; $errors = $null; $ast = [System.Management.Automation.Language.Parser]::ParseFile('{escapedRunner}', [ref]$tokens, [ref]$errors)",
                "if ($errors.Count -gt 0) { throw ('Parse error: ' + ($errors | Out-String)) }",
                "$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'New-ConformanceEvidenceDirectory' }, $true)",
                ". ([scriptblock]::Create($fn.Extent.Text))",
                $"$d1 = New-ConformanceEvidenceDirectory -RootDirectory '{escapedRoot}'",
                $"$d2 = New-ConformanceEvidenceDirectory -RootDirectory '{escapedRoot}'",
                "Write-Output ('DIR:' + $d1)",
                "Write-Output ('DIR:' + $d2)");

            var (createExit, createOut) = RunPowerShell(createScript);
            Assert.True(createExit == 0, $"Expected exit 0 creating evidence dirs, got {createExit}: {createOut}");
            var lines = createOut
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.StartsWith("DIR:", StringComparison.Ordinal))
                .Select(line => line["DIR:".Length..])
                .ToArray();
            Assert.Equal(2, lines.Length);
            Assert.NotEqual(lines[0], lines[1]);
            Assert.Matches(@"^\d{8}T\d{6}Z-[0-9a-f]{8}$", Path.GetFileName(lines[0]));
            Assert.Matches(@"^\d{8}T\d{6}Z-[0-9a-f]{8}$", Path.GetFileName(lines[1]));

            var existingRunId = Path.GetFileName(lines[0]);
            var reuseScript = string.Join("; ",
                "$ErrorActionPreference = 'Stop'",
                $"$tokens = $null; $errors = $null; $ast = [System.Management.Automation.Language.Parser]::ParseFile('{escapedRunner}', [ref]$tokens, [ref]$errors)",
                "$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'New-ConformanceEvidenceDirectory' }, $true)",
                ". ([scriptblock]::Create($fn.Extent.Text))",
                $"New-ConformanceEvidenceDirectory -RootDirectory '{escapedRoot}' -RunId '{existingRunId}'");

            var (reuseExit, reuseOut) = RunPowerShell(reuseScript);
            Assert.NotEqual(0, reuseExit);
            Assert.Contains("Refusing to reuse existing evidence directory", reuseOut, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static (int ExitCode, string Output) RunAssertTrxEvidence(string trxPath, bool separatedRoles)
    {
        var runnerPath = FindRunnerPath();
        var command = string.Join("; ",
            "$ErrorActionPreference = 'Stop'",
            $"$tokens = $null; $errors = $null; $ast = [System.Management.Automation.Language.Parser]::ParseFile('{runnerPath.Replace("'", "''", StringComparison.Ordinal)}', [ref]$tokens, [ref]$errors)",
            "if ($errors.Count -gt 0) { throw ('Parse error: ' + ($errors | Out-String)) }",
            "$fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Assert-TrxEvidence' }, $true)",
            "if ($null -eq $fn) { throw 'Assert-TrxEvidence not found' }",
            ". ([scriptblock]::Create($fn.Extent.Text))",
            $"Assert-TrxEvidence -TrxPath '{trxPath.Replace("'", "''", StringComparison.Ordinal)}' -ProjectName 'Finvia.IntegrationTests' -SeparatedRolesMode ${(separatedRoles ? "true" : "false")} -FullSuiteMode $false");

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

        var stdoutTask = process!.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();

        return (process.ExitCode, stdoutTask.GetAwaiter().GetResult() + Environment.NewLine + stderrTask.GetAwaiter().GetResult());
    }

    private static void WriteTrx(
        string path,
        string outcome,
        int total,
        int executed,
        int passed,
        int failed,
        int aborted,
        int notExecuted,
        bool includeRequiredIdentities = true,
        int? rowCountOverride = null,
        bool duplicateFirstTestId = false,
        bool duplicateFirstExecutionId = false,
        bool duplicateTruncatedTheoryDisplayNames = false,
        bool omitLastTestDefinition = false,
        string? overrideLastOutcome = null)
    {
        var requiredNames = includeRequiredIdentities
            ? new[]
            {
                "The_ping_pipeline_behaves_identically_on_postgresql",
                "Every_tenant_table_enables_and_forces_row_level_security",
                "Every_migration_is_applied_and_none_is_pending",
                "Postgres_InitialCreate_rollback_script_drops_append_only_trigger_function",
                "The_runtime_role_holds_exactly_the_approved_grants",
                "The_runtime_role_owns_nothing_in_schema_public",
                "InitialCreate_rollback_drops_append_only_function_and_reapplication_succeeds",
                "Api_starts_under_runtime_role_without_migration_privileges_and_serves_ready",
                "Session_login_refresh_ping_and_logout_work_under_rls_and_isolate_pooled_connections",
                "Concurrent_refresh_and_replay_over_http_revoke_token_family_on_postgresql",
            }
            : Array.Empty<string>();

        var targetRows = rowCountOverride ?? total;
        var rows = new List<string>(targetRows);
        var definitions = new List<string>(targetRows);
        var firstTestId = Guid.NewGuid();
        var firstExecutionId = Guid.NewGuid();

        for (var i = 0; i < targetRows; i++)
        {
            var testName = i < requiredNames.Length
                ? $"Finvia.IntegrationTests.{requiredNames[i]}"
                : $"Finvia.IntegrationTests.SyntheticTest_{i}";

            if (duplicateTruncatedTheoryDisplayNames && i is 10 or 11)
            {
                testName = "Finvia.IntegrationTests.VerificationScriptTests.ValidateDisposableTarget_rejects_protected_or_unauthorized_targets(connectionString: \"Host=127.0.0.1;Port=5432;Database=finvia_disposabl\"···)";
            }

            var testId = i == 0 ? firstTestId : (duplicateFirstTestId && i == 1 ? firstTestId : Guid.NewGuid());
            var executionId = i == 0 ? firstExecutionId : (duplicateFirstExecutionId && i == 1 ? firstExecutionId : Guid.NewGuid());

            var rowOutcome = i < passed ? "Passed" : "NotExecuted";
            if (overrideLastOutcome is not null && i == targetRows - 1)
            {
                rowOutcome = overrideLastOutcome;
            }

            var escapedName = System.Security.SecurityElement.Escape(testName);
            rows.Add($"    <UnitTestResult executionId=\"{executionId}\" testId=\"{testId}\" testName=\"{escapedName}\" outcome=\"{rowOutcome}\" />");

            if (!(omitLastTestDefinition && i == targetRows - 1))
            {
                definitions.Add($"    <UnitTest name=\"{escapedName}\" storage=\"Finvia.IntegrationTests.dll\" id=\"{testId}\" />");
            }
        }

        var resultsXml = string.Join(Environment.NewLine, rows);
        var definitionsXml = string.Join(Environment.NewLine, definitions);

        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="{Guid.NewGuid()}" name="test" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <ResultSummary outcome="{outcome}">
                <Counters total="{total}" executed="{executed}" passed="{passed}" failed="{failed}" error="0" timeout="0" aborted="{aborted}" inconclusive="0" passedButRunAborted="0" notRunnable="0" notExecuted="{notExecuted}" disconnected="0" warning="0" completed="0" inProgress="0" pending="0" />
              </ResultSummary>
              <TestDefinitions>
            {definitionsXml}
              </TestDefinitions>
              <Results>
            {resultsXml}
              </Results>
            </TestRun>
            """;

        File.WriteAllText(path, xml, Encoding.UTF8);
    }

    private static string FindRunnerPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Finvia.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);

        var path = Path.Combine(directory!.FullName, "scripts", "run-conformance.ps1");
        Assert.True(File.Exists(path), $"Expected runner at '{path}'.");
        return path;
    }
}
