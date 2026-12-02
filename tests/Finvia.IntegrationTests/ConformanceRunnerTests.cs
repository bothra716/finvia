using System.Diagnostics;
using System.Text;

namespace Finvia.IntegrationTests;

/// <summary>
/// Regression tests for <c>scripts/run-conformance.ps1</c>: verifies that missing, incomplete,
/// skipped, or under-count TRX evidence fails the runner rather than reporting exit code 0, that the TRX
/// counters are normalised against the actual result rows, that administrator credentials stay confined to
/// the authorized phase, and that inherited disposable rollback configuration cannot reach either phase.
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
            WriteTrx(abortedTrx, outcome: "Aborted", total: 60, executed: 2, passed: 2, failed: 0, aborted: 1, notExecuted: 0);
            var (abortedExit, abortedOut) = RunAssertTrxEvidence(abortedTrx, separatedRoles: true);
            Assert.NotEqual(0, abortedExit);
            Assert.Contains("expected 'Completed'", abortedOut, StringComparison.Ordinal);

            var skippedTrx = Path.Combine(tempDir, "skipped.trx");
            // Internally consistent counters, but the separated posture must skip nothing in Phase A: the
            // skip has to be caught even though no counter contradicts a result row.
            WriteTrx(skippedTrx, outcome: "Completed", total: 58, executed: 44, passed: 44, failed: 0, aborted: 0, notExecuted: 0);
            var (skippedExit, skippedOut) = RunAssertTrxEvidence(skippedTrx, separatedRoles: true);
            Assert.NotEqual(0, skippedExit);
            Assert.Contains("expected exactly 0 in Phase A", skippedOut, StringComparison.Ordinal);

            var undercountTrx = Path.Combine(tempDir, "undercount.trx");
            WriteTrx(undercountTrx, outcome: "Completed", total: 56, executed: 56, passed: 56, failed: 0, aborted: 0, notExecuted: 0);
            var (undercountExit, undercountOut) = RunAssertTrxEvidence(undercountTrx, separatedRoles: true);
            Assert.NotEqual(0, undercountExit);
            Assert.Contains("expected exact Phase A inventory 58", undercountOut, StringComparison.Ordinal);

            var validTrx = Path.Combine(tempDir, "valid.trx");
            WriteTrx(validTrx, outcome: "Completed", total: 58, executed: 58, passed: 58, failed: 0, aborted: 0, notExecuted: 0);
            var (validExit, validOut) = RunAssertTrxEvidence(validTrx, separatedRoles: true);
            Assert.True(validExit == 0, $"Expected exit code 0 for valid TRX, got {validExit}: {validOut}");

            var missingIdentityTrx = Path.Combine(tempDir, "missing-identity.trx");
            WriteTrx(
                missingIdentityTrx,
                outcome: "Completed",
                total: 58,
                executed: 58,
                passed: 58,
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
            WriteTrx(mismatchTrx, outcome: "Completed", total: 58, executed: 58, passed: 58, failed: 0, aborted: 0, notExecuted: 0, rowCountOverride: 10);
            var (mismatchExit, mismatchOut) = RunAssertTrxEvidence(mismatchTrx, separatedRoles: true);
            Assert.NotEqual(0, mismatchExit);
            Assert.Contains("Counters.passed=58 but 10 row(s) recorded Passed", mismatchOut, StringComparison.Ordinal);

            var duplicateTrx = Path.Combine(tempDir, "duplicate.trx");
            WriteTrx(duplicateTrx, outcome: "Completed", total: 58, executed: 58, passed: 58, failed: 0, aborted: 0, notExecuted: 0, duplicateFirstTestId: true);
            var (duplicateExit, duplicateOut) = RunAssertTrxEvidence(duplicateTrx, separatedRoles: true);
            Assert.NotEqual(0, duplicateExit);
            Assert.Contains("duplicate testId", duplicateOut, StringComparison.Ordinal);

            var disallowedTrx = Path.Combine(tempDir, "disallowed-outcome.trx");
            WriteTrx(disallowedTrx, outcome: "Completed", total: 58, executed: 58, passed: 58, failed: 0, aborted: 0, notExecuted: 0, overrideLastOutcome: "Inconclusive");
            var (disallowedExit, disallowedOut) = RunAssertTrxEvidence(disallowedTrx, separatedRoles: true);
            Assert.NotEqual(0, disallowedExit);
            Assert.Contains("disallowed outcome", disallowedOut, StringComparison.Ordinal);
            Assert.Contains("Inconclusive", disallowedOut, StringComparison.Ordinal);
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
                total: 58,
                executed: 58,
                passed: 58,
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
            WriteTrx(dupExecTrx, outcome: "Completed", total: 58, executed: 58, passed: 58, failed: 0, aborted: 0, notExecuted: 0, duplicateFirstExecutionId: true);
            var (dupExecExit, dupExecOut) = RunAssertTrxEvidence(dupExecTrx, separatedRoles: true);
            Assert.NotEqual(0, dupExecExit);
            Assert.Contains("duplicate executionId", dupExecOut, StringComparison.Ordinal);

            var undefTestTrx = Path.Combine(tempDir, "undef-test.trx");
            WriteTrx(undefTestTrx, outcome: "Completed", total: 58, executed: 58, passed: 58, failed: 0, aborted: 0, notExecuted: 0, omitLastTestDefinition: true);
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

    [Fact]
    public void Assert_TrxEvidence_normalizes_xunit_skip_rows_and_rejects_executed_counter_contradictions()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-runner-normalize-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            // The pattern Copilot found in the recorded evidence: 13 skipped result rows alongside
            // Counters.notExecuted=0 and Counters.executed reduced by exactly those skips. That is the
            // xUnit adapter's shape, so the single-role posture must accept it instead of reporting a
            // contradiction.
            var observedTrx = Path.Combine(tempDir, "observed.trx");
            WriteTrx(observedTrx, outcome: "Completed", total: 58, executed: 45, passed: 45, failed: 0, aborted: 0, notExecuted: 0);
            var (observedExit, observedOut) = RunAssertTrxEvidence(observedTrx, separatedRoles: false);
            Assert.True(observedExit == 0, $"Expected exit 0 for the observed xUnit skip pattern, got {observedExit}: {observedOut}");

            // A producer claiming more executed tests than the rows it recorded as executed is contradictory.
            var inflatedTrx = Path.Combine(tempDir, "inflated-executed.trx");
            WriteTrx(inflatedTrx, outcome: "Completed", total: 58, executed: 58, passed: 45, failed: 0, aborted: 0, notExecuted: 0);
            var (inflatedExit, inflatedOut) = RunAssertTrxEvidence(inflatedTrx, separatedRoles: false);
            Assert.NotEqual(0, inflatedExit);
            Assert.Contains("Counters.executed=58", inflatedOut, StringComparison.Ordinal);

            // A non-zero notExecuted counter must agree with the rows it summarises.
            var mismatchTrx = Path.Combine(tempDir, "notexecuted-mismatch.trx");
            WriteTrx(mismatchTrx, outcome: "Completed", total: 58, executed: 45, passed: 45, failed: 0, aborted: 0, notExecuted: 20);
            var (mismatchExit, mismatchOut) = RunAssertTrxEvidence(mismatchTrx, separatedRoles: false);
            Assert.NotEqual(0, mismatchExit);
            Assert.Contains("Counters.notExecuted=20", mismatchOut, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void The_runner_isolates_administrator_credentials_to_the_authorized_phase()
    {
        var script = File.ReadAllText(FindRunnerPath());

        var phaseA = ExtractFunction(script, "Invoke-PhaseA");
        var phaseB = ExtractFunction(script, "Invoke-AdminEvidencePhase");

        // Phase A never asks for, sets, verifies or mentions an administrator credential.
        Assert.DoesNotContain("FINVIA_POSTGRES_ADMIN", phaseA, StringComparison.Ordinal);
        Assert.DoesNotContain("Read-Host", phaseA, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-AdministratorIdentity", phaseA, StringComparison.Ordinal);

        // Phase B never prompts for a password itself, runs one narrowly filtered host, and removes the
        // owner and runtime connection strings for its whole lifetime.
        Assert.DoesNotContain("Read-Host", phaseB, StringComparison.Ordinal);
        Assert.Contains("'FINVIA_POSTGRES'", phaseB, StringComparison.Ordinal);
        Assert.Contains("'FINVIA_POSTGRES_OWNER'", phaseB, StringComparison.Ordinal);
        Assert.Contains("--filter", phaseB, StringComparison.Ordinal);

        // The administrator credential is exported exactly once, only after the authorization token, only
        // after the identity check, and only after Phase A has finished.
        Assert.Equal(1, CountOccurrences(script, "$env:FINVIA_POSTGRES_ADMIN = New-ConnectionString"));

        var authorization = script.IndexOf("$adminPhaseAuthorization", StringComparison.Ordinal);
        var identityCheck = script.IndexOf("Assert-AdministratorIdentity -Password $adminSecret", StringComparison.Ordinal);
        var adminExport = script.IndexOf("$env:FINVIA_POSTGRES_ADMIN = New-ConnectionString", StringComparison.Ordinal);
        var phaseAInvocation = script.IndexOf("$records += Invoke-PhaseA", StringComparison.Ordinal);

        Assert.True(authorization > 0, "Expected the administrator phase authorization token.");
        Assert.True(identityCheck > 0, "Expected the administrator identity preflight call.");
        Assert.True(adminExport > 0, "Expected one administrator credential export.");
        Assert.True(phaseAInvocation > 0, "Expected the Phase A invocation.");
        Assert.True(authorization < adminExport, "The authorization check must precede the administrator export.");
        Assert.True(identityCheck < adminExport, "The administrator identity must be verified before it is exported.");
        Assert.True(phaseAInvocation < adminExport, "Phase A must complete before an administrator credential is set.");

        // The validated psql is propagated to the test hosts instead of being rediscovered there.
        Assert.Contains("$env:FINVIA_PSQL_PATH = $PsqlPath", script, StringComparison.Ordinal);
    }

    [Fact]
    public void The_runner_clears_inherited_disposable_configuration_before_any_test_host_starts()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var script = File.ReadAllText(FindRunnerPath());

        // Neither phase may assign the disposable rollback configuration, in any form.
        Assert.DoesNotContain("$env:FINVIA_POSTGRES_DISPOSABLE", script, StringComparison.Ordinal);
        // Neither phase may carry the authorization token, without which the destructive branch refuses.
        Assert.DoesNotContain("I_APPROVE_DISPOSABLE_ROLLBACK_ON_finvia_disposable_m1", script, StringComparison.Ordinal);

        var clearCall = script.IndexOf("\nClear-InheritedDisposableEnvironment\n", StringComparison.Ordinal);
        var phaseAInvocation = script.IndexOf("$records += Invoke-PhaseA", StringComparison.Ordinal);

        Assert.True(clearCall > 0, "Expected the runner to clear inherited disposable configuration.");
        Assert.True(clearCall < phaseAInvocation, "Inherited disposable configuration must be cleared before Phase A runs.");

        // Behaviourally: a value exported by the caller is gone after the clearing function runs.
        var (exitCode, output) = RunRunnerFunction(
            "Clear-InheritedDisposableEnvironment",
            string.Join("; ",
                "$env:FINVIA_POSTGRES_DISPOSABLE = 'Host=127.0.0.1;Port=5432;Database=finvia_disposable_m1'",
                "$env:FINVIA_POSTGRES_DISPOSABLE_AUTHORIZED = 'I_APPROVE_DISPOSABLE_ROLLBACK_ON_finvia_disposable_m1'",
                "Clear-InheritedDisposableEnvironment",
                "if (-not [string]::IsNullOrEmpty($env:FINVIA_POSTGRES_DISPOSABLE)) { throw 'FINVIA_POSTGRES_DISPOSABLE survived.' }",
                "if (-not [string]::IsNullOrEmpty($env:FINVIA_POSTGRES_DISPOSABLE_AUTHORIZED)) { throw 'FINVIA_POSTGRES_DISPOSABLE_AUTHORIZED survived.' }",
                "Write-Output 'DISPOSABLE_CLEARED_OK'"));

        Assert.True(exitCode == 0, $"Expected exit 0 clearing disposable configuration, got {exitCode}: {output}");
        Assert.Contains("DISPOSABLE_CLEARED_OK", output, StringComparison.Ordinal);
    }

    private static string ExtractFunction(string script, string name)
    {
        var start = script.IndexOf($"function {name} {{", StringComparison.Ordinal);
        Assert.True(start >= 0, $"Expected the runner to define {name}.");

        var nextFunction = script.IndexOf("\nfunction ", start + 1, StringComparison.Ordinal);
        // The runner's main block starts at column 0; a function-internal 'try {' is indented and must not
        // truncate the extracted text.
        var mainBlock = script.IndexOf("\ntry {\n", start + 1, StringComparison.Ordinal);
        var end = nextFunction < 0
            ? mainBlock
            : (mainBlock < 0 ? nextFunction : Math.Min(nextFunction, mainBlock));

        Assert.True(end > start, $"Expected {name} to end before the runner's main block.");
        return script[start..end];
    }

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

    private static (int ExitCode, string Output) RunRunnerFunction(string functionName, string statements)
    {
        var runnerPath = FindRunnerPath();
        var command = string.Join("; ",
            "$ErrorActionPreference = 'Stop'",
            $"$tokens = $null; $errors = $null; $ast = [System.Management.Automation.Language.Parser]::ParseFile('{runnerPath.Replace("'", "''", StringComparison.Ordinal)}', [ref]$tokens, [ref]$errors)",
            "if ($errors.Count -gt 0) { throw ('Parse error: ' + ($errors | Out-String)) }",
            $"$fn = $ast.Find({{ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq '{functionName}' }}, $true)",
            "if ($null -eq $fn) { throw 'Function not found' }",
            ". ([scriptblock]::Create($fn.Extent.Text))",
            statements);

        return RunPowerShell(command);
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
            $"Assert-TrxEvidence -TrxPath '{trxPath.Replace("'", "''", StringComparison.Ordinal)}' -ProjectName 'Finvia.IntegrationTests' -Phase 'A' -SeparatedRolesMode ${(separatedRoles ? "true" : "false")} -FullSuiteMode $false");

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

                // The native ACL test now runs in Phase A with runtime credentials, so every Phase A TRX
                // must prove it passed.
                "Postgres_restore_native_acl_parse_handles_quoted_identifiers_on_live_postgresql",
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

            if (duplicateTruncatedTheoryDisplayNames && i is 12 or 13)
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
