using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Finvia.IntegrationTests;

/// <summary>
/// Regression tests for <c>scripts/run-conformance.ps1</c> and its credential-sanitising helper
/// <c>scripts/FinviaChildProcess.ps1</c>: verifies that missing, incomplete, skipped, under-count, undefined
/// or self-contradictory TRX evidence fails the runner rather than reporting exit code 0, that TRX counters
/// are normalised against the actual result rows, that administrator credentials stay confined to the
/// authorized phase and never reach another child process, that inherited credentials and disposable
/// rollback configuration cannot reach any phase, and that authoritative evidence is tied to a clean,
/// unchanged revision.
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
    public void Preflight_projects_a_plain_host_address_and_quotes_mixed_case_identifiers_without_cli_quote_stripping()
    {
        var scriptPath = FindRunnerPath();
        var script = File.ReadAllText(scriptPath);

        // Windows PowerShell strips embedded double quotes when passing -c $sql to native psql.exe,
        // which would fold "public.\"__EFMigrationsHistory\"" to lowercase public.__efmigrationshistory.
        Assert.DoesNotContain("public.\"__EFMigrationsHistory\"", script, StringComparison.Ordinal);
        Assert.Contains("format('%I.%I', 'public', '__EFMigrationsHistory')", script, StringComparison.Ordinal);
        Assert.Contains("-StandardInput $sql", script, StringComparison.Ordinal);

        // The server address must be projected as a bare host, not as the inet type's text form: PostgreSQL 18
        // renders an inet value with its netmask ('127.0.0.1/32'), which the strict loopback comparison would
        // reject. Phase A and Phase B share the projection, so both preflights are pinned here.
        foreach (var preflightName in new[] { "Assert-DatabaseIdentity", "Assert-AdministratorIdentity" })
        {
            var preflight = ExtractFunction(script, preflightName);
            Assert.Contains("host(inet_server_addr())", preflight, StringComparison.Ordinal);
            Assert.DoesNotContain("inet_server_addr()::text", preflight, StringComparison.Ordinal);
        }

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // Behaviourally: the bare loopback address passes, and the netmask-qualified form the old projection
        // produced is still refused. The fix therefore stays in the projection instead of widening the address
        // check to accept a CIDR range.
        var (exitCode, output) = RunRunnerFunction("Assert-DatabaseIdentity", string.Join("; ",
            "$PsqlPath = 'psql.exe'",
            "$repoRoot = (Get-Location).Path",
            "function ConvertFrom-SecureStringToPlain { param([System.Security.SecureString]$Secret) return 'ZZSYNTHETIC' }",
            "function ConvertTo-FinviaArgumentString { param($Arguments) return ($Arguments -join '|') }",
            "function New-FinviaSanitizedChildEnvironment { param($Additions) return @{} }",
            "function Invoke-FinviaSanitizedChildProcess { param($FilePath, $Arguments, $ChildEnvironment, $WorkingDirectory) $global:preflightArguments = $Arguments; return [pscustomobject]@{ ExitCode = 0; StandardOutput = $global:identityLine; StandardError = '' } }",
            "$global:identityLine = 'finvia_test|finvia_test|127.0.0.1|5432|false|false|false|false'",
            "Assert-DatabaseIdentity -User 'finvia_test' -Password (ConvertTo-SecureString 'ZZSYNTHETIC' -AsPlainText -Force) -ExpectedRole 'finvia_test'",
            "if ($global:preflightArguments -notlike '*host(inet_server_addr())*') { throw 'The preflight did not project the bare host address.' }",
            "Write-Output 'PLAIN_LOOPBACK_OK'",
            "$global:identityLine = 'finvia_test|finvia_test|127.0.0.1/32|5432|false|false|false|false'",
            "try { Assert-DatabaseIdentity -User 'finvia_test' -Password (ConvertTo-SecureString 'ZZSYNTHETIC' -AsPlainText -Force) -ExpectedRole 'finvia_test'; throw 'The preflight accepted a netmask-qualified address.' } catch { if ($_.Exception.Message -notlike '*not 127.0.0.1*') { throw }; Write-Output 'NETMASK_REJECTED_OK' }"));

        Assert.True(exitCode == 0, $"Expected exit 0 from the address-representation preflight harness, got {exitCode}: {output}");
        Assert.Contains("PLAIN_LOOPBACK_OK", output, StringComparison.Ordinal);
        Assert.Contains("NETMASK_REJECTED_OK", output, StringComparison.Ordinal);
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
            WriteTrx(skippedTrx, outcome: "Completed", total: 60, executed: 46, passed: 46, failed: 0, aborted: 0, notExecuted: 0);
            var (skippedExit, skippedOut) = RunAssertTrxEvidence(skippedTrx, separatedRoles: true);
            Assert.NotEqual(0, skippedExit);
            Assert.Contains("expected exactly 0 in Phase A", skippedOut, StringComparison.Ordinal);

            var undercountTrx = Path.Combine(tempDir, "undercount.trx");
            WriteTrx(undercountTrx, outcome: "Completed", total: 56, executed: 56, passed: 56, failed: 0, aborted: 0, notExecuted: 0);
            var (undercountExit, undercountOut) = RunAssertTrxEvidence(undercountTrx, separatedRoles: true);
            Assert.NotEqual(0, undercountExit);
            Assert.Contains("expected exact Phase A inventory 60", undercountOut, StringComparison.Ordinal);

            var validTrx = Path.Combine(tempDir, "valid.trx");
            WriteTrx(validTrx, outcome: "Completed", total: 60, executed: 60, passed: 60, failed: 0, aborted: 0, notExecuted: 0);
            var (validExit, validOut) = RunAssertTrxEvidence(validTrx, separatedRoles: true);
            Assert.True(validExit == 0, $"Expected exit code 0 for valid TRX, got {validExit}: {validOut}");

            var missingIdentityTrx = Path.Combine(tempDir, "missing-identity.trx");
            WriteTrx(
                missingIdentityTrx,
                outcome: "Completed",
                total: 60,
                executed: 60,
                passed: 60,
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
            WriteTrx(mismatchTrx, outcome: "Completed", total: 60, executed: 60, passed: 60, failed: 0, aborted: 0, notExecuted: 0, rowCountOverride: 10);
            var (mismatchExit, mismatchOut) = RunAssertTrxEvidence(mismatchTrx, separatedRoles: true);
            Assert.NotEqual(0, mismatchExit);
            Assert.Contains("Counters.passed=60 but 10 row(s) recorded Passed", mismatchOut, StringComparison.Ordinal);

            var duplicateTrx = Path.Combine(tempDir, "duplicate.trx");
            WriteTrx(duplicateTrx, outcome: "Completed", total: 60, executed: 60, passed: 60, failed: 0, aborted: 0, notExecuted: 0, duplicateFirstTestId: true);
            var (duplicateExit, duplicateOut) = RunAssertTrxEvidence(duplicateTrx, separatedRoles: true);
            Assert.NotEqual(0, duplicateExit);
            Assert.Contains("duplicate testId", duplicateOut, StringComparison.Ordinal);

            var disallowedTrx = Path.Combine(tempDir, "disallowed-outcome.trx");
            WriteTrx(disallowedTrx, outcome: "Completed", total: 60, executed: 60, passed: 60, failed: 0, aborted: 0, notExecuted: 0, overrideLastOutcome: "Inconclusive");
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
                total: 60,
                executed: 60,
                passed: 60,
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
            WriteTrx(dupExecTrx, outcome: "Completed", total: 60, executed: 60, passed: 60, failed: 0, aborted: 0, notExecuted: 0, duplicateFirstExecutionId: true);
            var (dupExecExit, dupExecOut) = RunAssertTrxEvidence(dupExecTrx, separatedRoles: true);
            Assert.NotEqual(0, dupExecExit);
            Assert.Contains("duplicate executionId", dupExecOut, StringComparison.Ordinal);

            var undefTestTrx = Path.Combine(tempDir, "undef-test.trx");
            WriteTrx(undefTestTrx, outcome: "Completed", total: 60, executed: 60, passed: 60, failed: 0, aborted: 0, notExecuted: 0, omitLastTestDefinition: true);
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
    public void Assert_TrxEvidence_requires_valid_test_definitions_for_every_result_row()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-runner-definitions-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var missingDefinitionsTrx = Path.Combine(tempDir, "missing-definitions.trx");
            WriteTrx(missingDefinitionsTrx, outcome: "Completed", total: 60, executed: 60, passed: 60, failed: 0, aborted: 0, notExecuted: 0, omitTestDefinitions: true);
            var (missingExit, missingOut) = RunAssertTrxEvidence(missingDefinitionsTrx, separatedRoles: true);
            Assert.NotEqual(0, missingExit);
            Assert.Contains("no TestDefinitions element", missingOut, StringComparison.Ordinal);

            var emptyDefinitionsTrx = Path.Combine(tempDir, "empty-definitions.trx");
            WriteTrx(emptyDefinitionsTrx, outcome: "Completed", total: 60, executed: 60, passed: 60, failed: 0, aborted: 0, notExecuted: 0, emptyTestDefinitions: true);
            var (emptyExit, emptyOut) = RunAssertTrxEvidence(emptyDefinitionsTrx, separatedRoles: true);
            Assert.NotEqual(0, emptyExit);
            Assert.Contains("no valid test definitions", emptyOut, StringComparison.Ordinal);

            var blankDefinitionTrx = Path.Combine(tempDir, "blank-definition.trx");
            WriteTrx(blankDefinitionTrx, outcome: "Completed", total: 60, executed: 60, passed: 60, failed: 0, aborted: 0, notExecuted: 0, blankDefinitionId: true);
            var (blankExit, blankOut) = RunAssertTrxEvidence(blankDefinitionTrx, separatedRoles: true);
            Assert.NotEqual(0, blankExit);
            Assert.Contains("missing id", blankOut, StringComparison.Ordinal);

            var duplicateDefinitionTrx = Path.Combine(tempDir, "duplicate-definition.trx");
            WriteTrx(duplicateDefinitionTrx, outcome: "Completed", total: 60, executed: 60, passed: 60, failed: 0, aborted: 0, notExecuted: 0, duplicateDefinitionId: true);
            var (duplicateExit, duplicateOut) = RunAssertTrxEvidence(duplicateDefinitionTrx, separatedRoles: true);
            Assert.NotEqual(0, duplicateExit);
            Assert.Contains("duplicate definition id", duplicateOut, StringComparison.Ordinal);

            var validDefinitionsTrx = Path.Combine(tempDir, "valid-definitions.trx");
            WriteTrx(validDefinitionsTrx, outcome: "Completed", total: 60, executed: 60, passed: 60, failed: 0, aborted: 0, notExecuted: 0);
            var (validExit, validOut) = RunAssertTrxEvidence(validDefinitionsTrx, separatedRoles: true);
            Assert.True(validExit == 0, $"Expected exit 0 for a TRX whose definitions satisfy every row, got {validExit}: {validOut}");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Assert_TrxEvidence_rejects_missing_and_contradictory_execution_mappings()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-runner-mapping-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var missingMappingTrx = Path.Combine(tempDir, "missing-mapping.trx");
            WriteTrx(missingMappingTrx, outcome: "Completed", total: 60, executed: 60, passed: 60, failed: 0, aborted: 0, notExecuted: 0, omitLastExecutionMapping: true);
            var (missingExit, missingOut) = RunAssertTrxEvidence(missingMappingTrx, separatedRoles: true);
            Assert.NotEqual(0, missingExit);
            Assert.Contains("no Execution mapping", missingOut, StringComparison.Ordinal);

            // Two definitions whose Execution ids are swapped: every id is unique, yet a result row now
            // resolves to a different test than the one it claims.
            var crossedMappingTrx = Path.Combine(tempDir, "crossed-mapping.trx");
            WriteTrx(crossedMappingTrx, outcome: "Completed", total: 60, executed: 60, passed: 60, failed: 0, aborted: 0, notExecuted: 0, crossFirstExecutionMapping: true);
            var (crossedExit, crossedOut) = RunAssertTrxEvidence(crossedMappingTrx, separatedRoles: true);
            Assert.NotEqual(0, crossedExit);
            Assert.Contains("contradictory execution mapping", crossedOut, StringComparison.Ordinal);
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
            WriteTrx(observedTrx, outcome: "Completed", total: 60, executed: 47, passed: 47, failed: 0, aborted: 0, notExecuted: 0);
            var (observedExit, observedOut) = RunAssertTrxEvidence(observedTrx, separatedRoles: false);
            Assert.True(observedExit == 0, $"Expected exit 0 for the observed xUnit skip pattern, got {observedExit}: {observedOut}");

            // A producer claiming more executed tests than the rows it recorded as executed is contradictory.
            var inflatedTrx = Path.Combine(tempDir, "inflated-executed.trx");
            WriteTrx(inflatedTrx, outcome: "Completed", total: 60, executed: 60, passed: 47, failed: 0, aborted: 0, notExecuted: 0);
            var (inflatedExit, inflatedOut) = RunAssertTrxEvidence(inflatedTrx, separatedRoles: false);
            Assert.NotEqual(0, inflatedExit);
            Assert.Contains("Counters.executed=60", inflatedOut, StringComparison.Ordinal);

            // A non-zero notExecuted counter must agree with the rows it summarises.
            var mismatchTrx = Path.Combine(tempDir, "notexecuted-mismatch.trx");
            WriteTrx(mismatchTrx, outcome: "Completed", total: 60, executed: 47, passed: 47, failed: 0, aborted: 0, notExecuted: 20);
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
    public void The_runner_confines_administrator_credentials_to_the_authorized_phase_environment()
    {
        var script = File.ReadAllText(FindRunnerPath());

        var phaseA = ExtractFunction(script, "Invoke-PhaseA");
        var phaseB = ExtractFunction(script, "Invoke-AdminEvidencePhase");

        // Phase A never asks for, sets, verifies or mentions an administrator credential.
        Assert.DoesNotContain("FINVIA_POSTGRES_ADMIN", phaseA, StringComparison.Ordinal);
        Assert.DoesNotContain("Read-Host", phaseA, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-AdministratorIdentity", phaseA, StringComparison.Ordinal);
        Assert.Contains("-ChildEnvironment", phaseA, StringComparison.Ordinal);

        // Phase B never prompts for a password itself, runs one narrowly filtered host, and receives its
        // credential only through the explicit child environment.
        Assert.DoesNotContain("Read-Host", phaseB, StringComparison.Ordinal);
        Assert.Contains("-ChildEnvironment", phaseB, StringComparison.Ordinal);
        Assert.Contains("--filter", phaseB, StringComparison.Ordinal);

        // No phase writes a credential into this process's environment any more: each child gets an explicit
        // dictionary, so an inherited value can neither be relied on nor leaked onwards.
        Assert.DoesNotContain("$env:FINVIA_POSTGRES", script, StringComparison.Ordinal);
        Assert.DoesNotContain("$env:PGPASSWORD", script, StringComparison.Ordinal);

        // The administrator credential is built exactly once, inside the Phase B environment dictionary,
        // only after the authorization token, the identity check and Phase A have all been satisfied.
        Assert.Equal(1, CountOccurrences(script, "FINVIA_POSTGRES_ADMIN = (New-ConnectionString"));

        var authorization = script.IndexOf("$adminPhaseAuthorization", StringComparison.Ordinal);
        var identityCheck = script.IndexOf("Assert-AdministratorIdentity -Password $adminSecret", StringComparison.Ordinal);
        var adminExport = script.IndexOf("FINVIA_POSTGRES_ADMIN = (New-ConnectionString", StringComparison.Ordinal);
        var phaseAInvocation = script.IndexOf("$records += Invoke-PhaseA", StringComparison.Ordinal);

        Assert.True(authorization > 0, "Expected the administrator phase authorization token.");
        Assert.True(identityCheck > 0, "Expected the administrator identity preflight call.");
        Assert.True(adminExport > 0, "Expected one administrator credential export.");
        Assert.True(phaseAInvocation > 0, "Expected the Phase A invocation.");
        Assert.True(authorization < adminExport, "The authorization check must precede the administrator export.");
        Assert.True(identityCheck < adminExport, "The administrator identity must be verified before it is exported.");
        Assert.True(phaseAInvocation < adminExport, "Phase A must complete before an administrator credential is set.");

        // The validated psql is propagated to the test hosts instead of being rediscovered there.
        Assert.Contains("FINVIA_PSQL_PATH      = $PsqlPath", script, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void ExtractFunction_handles_lf_and_crlf_before_the_runner_main_block(string newline)
    {
        var script = string.Join(newline,
            "function Invoke-AdminEvidencePhase {",
            "    $phase = 'authorized'",
            "}",
            "try {",
            "    Invoke-AdminEvidencePhase",
            "}");

        var extracted = ExtractFunction(script, "Invoke-AdminEvidencePhase");

        Assert.Contains("$phase = 'authorized'", extracted, StringComparison.Ordinal);
        Assert.DoesNotContain($"{newline}try {{", extracted, StringComparison.Ordinal);
    }

    [Fact]
    public void Windows_PowerShell_loads_its_security_module_with_a_PowerShell_7_only_parent_module_path()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Windows PowerShell module loading requires Windows.");

        var inheritedModulePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "PowerShell",
            "7",
            "Modules");
        var (exitCode, output) = RunPowerShell(
            "$ErrorActionPreference = 'Stop'; Import-Module Microsoft.PowerShell.Security -ErrorAction Stop; $secret = ConvertTo-SecureString 'synthetic-only' -AsPlainText -Force; if ($secret -isnot [System.Security.SecureString]) { throw 'SecureString was not created.' }; Write-Output 'WINDOWS_POWERSHELL_SECURITY_MODULE_OK'",
            inheritedModulePath);

        Assert.True(exitCode == 0, $"Expected Windows PowerShell to load its security module, got {exitCode}: {output}");
        Assert.Contains("WINDOWS_POWERSHELL_SECURITY_MODULE_OK", output, StringComparison.Ordinal);
    }

    [Fact]
    public void The_runner_clears_inherited_credentials_and_disposable_configuration_before_any_test_host_starts()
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
        // Sanitisation happens before the build, which is the first child process this script starts.
        var clearCall = script.IndexOf("\n$clearedSensitiveEnvironment = Clear-InheritedCredentialEnvironment", StringComparison.Ordinal);
        var build = script.IndexOf("$buildResult = Invoke-FinviaSanitizedChildProcess", StringComparison.Ordinal);
        var phaseAInvocation = script.IndexOf("$records += Invoke-PhaseA", StringComparison.Ordinal);

        Assert.True(clearCall > 0, "Expected the runner to clear inherited credential variables.");
        Assert.True(build > 0, "Expected the build to run through the sanitising child-process helper.");
        Assert.True(clearCall < build, "Inherited credentials must be cleared before the first child process starts.");
        Assert.True(clearCall < phaseAInvocation, "Inherited credentials must be cleared before Phase A runs.");

        // Behaviourally: values exported by the caller are gone after the clearing function runs, while a
        // harmless variable survives.
        var (exitCode, output) = RunHelper(string.Join("; ",
            "$env:FINVIA_POSTGRES_DISPOSABLE = 'Host=127.0.0.1;Port=5432;Database=finvia_disposable_m1'",
            "$env:FINVIA_POSTGRES_DISPOSABLE_AUTHORIZED = 'I_APPROVE_DISPOSABLE_ROLLBACK_ON_finvia_disposable_m1'",
            "$env:FINVIA_POSTGRES_ADMIN = 'Host=127.0.0.1;Port=5432;Database=finvia_test;Username=postgres;Password=ZZADMINTOKEN'",
            "$env:FINVIA_TEST_MARKER = 'marker-sentinel'",
            "$null = Clear-FinviaInheritedCredentialEnvironment",
            "if (-not [string]::IsNullOrEmpty($env:FINVIA_POSTGRES_DISPOSABLE)) { throw 'FINVIA_POSTGRES_DISPOSABLE survived.' }",
            "if (-not [string]::IsNullOrEmpty($env:FINVIA_POSTGRES_DISPOSABLE_AUTHORIZED)) { throw 'FINVIA_POSTGRES_DISPOSABLE_AUTHORIZED survived.' }",
            "if (-not [string]::IsNullOrEmpty($env:FINVIA_POSTGRES_ADMIN)) { throw 'FINVIA_POSTGRES_ADMIN survived.' }",
            "if ($env:FINVIA_TEST_MARKER -cne 'marker-sentinel') { throw 'A harmless variable was removed.' }",
            "Write-Output 'DISPOSABLE_CLEARED_OK'"));

        Assert.True(exitCode == 0, $"Expected exit 0 clearing disposable configuration, got {exitCode}: {output}");
        Assert.Contains("DISPOSABLE_CLEARED_OK", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Sanitised_child_environments_keep_phase_credentials_out_of_harmless_child_processes()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "The harmless child process is cmd.exe, which requires Windows.");

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-runner-child-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var harnessPath = Path.Combine(tempDir, "child-isolation.ps1");
            File.WriteAllText(harnessPath, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                $". '{Escape(FindHelperPath())}'",
                // Synthetic sentinels, never real credentials: the values only have to be unique strings.
                // The names are deliberately cased the way an operator or a tool might export them. Windows
                // environment-variable names are case-insensitive, so 'finvia_postgres_admin', 'pgpassword'
                // and 'connectionstrings__default' are the same variables as their uppercase spellings.
                // One casing per variable: on Windows these names are case-insensitive, so a second spelling
                // would overwrite the first rather than add a second sentinel.
                "[Environment]::SetEnvironmentVariable('finvia_postgres_admin', 'ZZADMINTOKEN')",
                "[Environment]::SetEnvironmentVariable('FINVIA_POSTGRES', 'ZZRUNTIMETOKEN')",
                "[Environment]::SetEnvironmentVariable('FINVIA_POSTGRES_OWNER', 'ZZOWNERTOKEN')",
                "[Environment]::SetEnvironmentVariable('FINVIA_POSTGRES_EXTRA', 'ZZEXTRATOKEN')",
                "[Environment]::SetEnvironmentVariable('pgpassword', 'ZZPGPROBETOKEN')",
                "[Environment]::SetEnvironmentVariable('PgHost', 'ZZMIXEDCASEHOSTTOKEN')",
                "[Environment]::SetEnvironmentVariable('PgSslMode', 'ZZMIXEDCASESSLMODETOKEN')",
                "[Environment]::SetEnvironmentVariable('connectionstrings__default', 'ZZCONNECTIONTOKEN')",
                "[Environment]::SetEnvironmentVariable('FINVIA_MOCK_TEST_OVERRIDE', 'ZZMOCKOVERRIDETOKEN')",
                "$env:FINVIA_TEST_MARKER = 'marker-sentinel'",
                // The snapshot is taken while the caller's values are still present, exactly as the runner does.
                "$snapshot = Get-FinviaSensitiveEnvironment",
                "$null = Clear-FinviaInheritedCredentialEnvironment",
                // No sensitive variable survives in this process, whatever its casing and prefix family.
                "foreach ($entry in [Environment]::GetEnvironmentVariables().GetEnumerator()) {",
                "  if (Test-FinviaSensitiveEnvironmentName -Name ([string]$entry.Key)) { throw ('Inherited ' + $entry.Key + ' survived sanitisation.') }",
                "}",
                "if (-not [string]::IsNullOrEmpty([Environment]::GetEnvironmentVariable('FINVIA_MOCK_TEST_OVERRIDE'))) { throw 'A Finvia test override survived sanitisation.' }",
                "if ($env:FINVIA_TEST_MARKER -cne 'marker-sentinel') { throw 'A harmless variable was removed.' }",
                // Restoration puts the captured values back, removes what was introduced after capture, and
                // leaves unrelated variables alone. Twice: once normally, once out of a simulated failure.
                "[Environment]::SetEnvironmentVariable('PGPASSFILE', 'ZZLATEPASSFILETOKEN')",
                "[Environment]::SetEnvironmentVariable('pgservice', 'ZZLATESERVICETOKEN')",
                "Restore-FinviaSensitiveEnvironment -Snapshot $snapshot",
                "if ([Environment]::GetEnvironmentVariable('FINVIA_POSTGRES_ADMIN') -cne 'ZZADMINTOKEN') { throw 'A caller administrator credential was not restored.' }",
                "if ([Environment]::GetEnvironmentVariable('PGPASSWORD') -cne 'ZZPGPROBETOKEN') { throw 'A caller libpq password was not restored.' }",
                "if ([Environment]::GetEnvironmentVariable('FINVIA_MOCK_TEST_OVERRIDE') -cne 'ZZMOCKOVERRIDETOKEN') { throw 'A caller test override was not restored.' }",
                "if (-not [string]::IsNullOrEmpty([Environment]::GetEnvironmentVariable('PGPASSFILE'))) { throw 'A PGPASSFILE introduced after capture survived restoration.' }",
                "if (-not [string]::IsNullOrEmpty([Environment]::GetEnvironmentVariable('PGSERVICE'))) { throw 'A PGSERVICE introduced after capture survived restoration.' }",
                "if ($env:FINVIA_TEST_MARKER -cne 'marker-sentinel') { throw 'Restoration disturbed an unrelated variable.' }",
                "$snapshotAfterFailure = Get-FinviaSensitiveEnvironment",
                "try {",
                "  $null = Clear-FinviaInheritedCredentialEnvironment",
                "  [Environment]::SetEnvironmentVariable('PGOPTIONS', 'ZZFAILEDOPTIONSTOKEN')",
                "  throw 'simulated child-process failure'",
                "}",
                "catch { }",
                "finally { Restore-FinviaSensitiveEnvironment -Snapshot $snapshotAfterFailure }",
                "if ([Environment]::GetEnvironmentVariable('PGPASSWORD') -cne 'ZZPGPROBETOKEN') { throw 'Restoration after a simulated failure did not restore the caller value.' }",
                "if (-not [string]::IsNullOrEmpty([Environment]::GetEnvironmentVariable('PGOPTIONS'))) { throw 'A variable introduced during a failed operation survived restoration.' }",
                "$null = Clear-FinviaInheritedCredentialEnvironment",
                "$phaseA = New-FinviaSanitizedChildEnvironment -Additions @{ FINVIA_POSTGRES = 'Host=phase-a-connection'; FINVIA_PSQL_PATH = 'psql.exe' }",
                "$phaseB = New-FinviaSanitizedChildEnvironment -Additions @{ FINVIA_POSTGRES_ADMIN = 'Host=phase-b-connection' }",
                "foreach ($entry in @($phaseA.Keys)) { if ((Test-FinviaSensitiveEnvironmentName -Name $entry) -and ($entry -ine 'FINVIA_POSTGRES')) { throw ('The Phase A environment carries ' + $entry) } }",
                "foreach ($entry in @($phaseB.Keys)) { if ((Test-FinviaSensitiveEnvironmentName -Name $entry) -and ($entry -ine 'FINVIA_POSTGRES_ADMIN')) { throw ('The Phase B environment carries ' + $entry) } }",
                "$logA = Join-Path $env:TEMP ('finvia-phase-a-' + [Guid]::NewGuid().ToString('N') + '.log')",
                "$logB = Join-Path $env:TEMP ('finvia-phase-b-' + [Guid]::NewGuid().ToString('N') + '.log')",
                "try {",
                "  $resultA = Invoke-FinviaSanitizedChildProcess -FilePath 'cmd.exe' -Arguments '/c set' -ChildEnvironment $phaseA -LogPath $logA",
                "  $resultB = Invoke-FinviaSanitizedChildProcess -FilePath 'cmd.exe' -Arguments '/c set' -ChildEnvironment $phaseB -LogPath $logB",
                "  if ($resultA.ExitCode -ne 0 -or $resultB.ExitCode -ne 0) { throw 'A harmless child process failed.' }",
                "  $textA = Get-Content -LiteralPath $logA -Raw",
                "  $textB = Get-Content -LiteralPath $logB -Raw",
                "  if ($textA -notmatch 'FINVIA_POSTGRES=Host=phase-a-connection') { throw 'The Phase A child did not receive its runtime connection string.' }",
                "  if ($textB -notmatch 'FINVIA_POSTGRES_ADMIN=Host=phase-b-connection') { throw 'The Phase B child did not receive its administrator connection string.' }",
                "  if ($textA -imatch 'ZZ[A-Z]*TOKEN') { throw 'A sentinel credential reached the Phase A child.' }",
                "  if ($textB -imatch 'ZZ[A-Z]*TOKEN') { throw 'A sentinel credential reached the Phase B child.' }",
                "  if ($textA -inotmatch 'FINVIA_TEST_MARKER=marker-sentinel') { throw 'A harmless variable did not reach the child.' }",
                "}",
                "finally {",
                "  Remove-Item -LiteralPath $logA, $logB -Force -ErrorAction SilentlyContinue",
                "}",
                "Write-Output 'CHILD_ENVIRONMENT_ISOLATION_OK'"), Encoding.UTF8);

            var (exitCode, output) = RunScriptFile(harnessPath);
            Assert.True(exitCode == 0, $"Expected exit 0 isolating child environments, got {exitCode}: {output}");
            Assert.Contains("CHILD_ENVIRONMENT_ISOLATION_OK", output, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Git_lineage_refuses_a_dirty_tracked_tree_and_ignores_untracked_files()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "The runner's lineage helper is exercised through Windows PowerShell 5.1.");

        var tempDir = Path.Combine(Path.GetTempPath(), $"finvia-runner-lineage-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var harnessPath = Path.Combine(tempDir, "lineage.ps1");
            var repository = Path.Combine(tempDir, "repository");
            var trackedPath = Path.Combine(repository, "tracked.txt");
            var untrackedPath = Path.Combine(repository, "untracked.txt");

            File.WriteAllText(harnessPath, string.Join(Environment.NewLine,
                "$ErrorActionPreference = 'Stop'",
                $"$repository = '{Escape(repository)}'",
                "New-Item -ItemType Directory -Path $repository -Force | Out-Null",
                "& git -C $repository init --quiet",
                "Set-Content -LiteralPath (Join-Path $repository 'tracked.txt') -Value 'one' -Encoding UTF8",
                "& git -C $repository -c user.email=regression@example.invalid -c user.name=Regression add tracked.txt",
                "& git -C $repository -c user.email=regression@example.invalid -c user.name=Regression commit --quiet --message 'initial'",
                "if ($LASTEXITCODE -ne 0) { throw 'Failed to create the scratch repository.' }",
                "$clean = Get-GitLineageState -RepositoryRoot $repository",
                "if (-not $clean.TrackedTreeClean) { throw 'A clean tracked tree was reported dirty.' }",
                "if ($clean.Head -cnotmatch '^[0-9a-f]{40}$') { throw ('Unexpected HEAD: ' + $clean.Head) }",
                "if ($clean.Tree -cnotmatch '^[0-9a-f]{40}$') { throw ('Unexpected tree: ' + $clean.Tree) }",
                // Untracked scratch files are excluded from the cleanliness decision and are never removed.
                "Set-Content -LiteralPath (Join-Path $repository 'untracked.txt') -Value 'scratch' -Encoding UTF8",
                "$withUntracked = Get-GitLineageState -RepositoryRoot $repository",
                "if (-not $withUntracked.TrackedTreeClean) { throw 'An untracked file made the tracked tree dirty.' }",
                "Assert-GitLineageClean -Lineage $withUntracked -Stage 'before authoritative execution'",
                // A modified tracked file must be refused.
                "Set-Content -LiteralPath (Join-Path $repository 'tracked.txt') -Value 'two' -Encoding UTF8",
                "$dirty = Get-GitLineageState -RepositoryRoot $repository",
                "if ($dirty.TrackedTreeClean) { throw 'A modified tracked file was reported clean.' }",
                "$message = ''",
                "try { Assert-GitLineageClean -Lineage $dirty -Stage 'before authoritative execution' } catch { $message = $_.Exception.Message }",
                "if ($message -notmatch 'uncommitted change') { throw ('A dirty tracked tree was not refused: ' + $message) }",
                // A revision that moved during execution must be refused too.
                "$message = ''",
                "try { Assert-GitLineageUnchanged -Before $clean -After $dirty } catch { $message = $_.Exception.Message }",
                "if ($message -notmatch 'uncommitted change') { throw ('A modified tracked tree was accepted after execution: ' + $message) }",
                "& git -C $repository checkout -- tracked.txt",
                "$restored = Get-GitLineageState -RepositoryRoot $repository",
                "Assert-GitLineageUnchanged -Before $restored -After $restored",
                "Write-Output 'GIT_LINEAGE_OK'"), Encoding.UTF8);

            var (exitCode, output) = RunRunnerFunctions(
                ["Get-GitLineageState", "Assert-GitLineageClean", "Assert-GitLineageUnchanged"],
                harnessPath);

            Assert.True(exitCode == 0, $"Expected exit 0 exercising Git lineage, got {exitCode}: {output}");
            Assert.Contains("GIT_LINEAGE_OK", output, StringComparison.Ordinal);
            Assert.True(File.Exists(untrackedPath), "The untracked scratch file must never be removed.");
            Assert.Contains("one", File.ReadAllText(trackedPath), StringComparison.Ordinal);
        }
        finally
        {
            DeleteScratchDirectory(tempDir);
        }
    }

    private static string ExtractFunction(string script, string name)
    {
        var normalizedScript = script.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var start = normalizedScript.IndexOf($"function {name} {{", StringComparison.Ordinal);
        Assert.True(start >= 0, $"Expected the runner to define {name}.");

        var nextFunction = normalizedScript.IndexOf("\nfunction ", start + 1, StringComparison.Ordinal);
        // The runner's main block starts at column 0; a function-internal 'try {' is indented and must not
        // truncate the extracted text.
        var mainBlock = normalizedScript.IndexOf("\ntry {\n", start + 1, StringComparison.Ordinal);
        var end = nextFunction < 0
            ? mainBlock
            : (mainBlock < 0 ? nextFunction : Math.Min(nextFunction, mainBlock));

        Assert.True(end > start, $"Expected {name} to end before the runner's main block.");
        return normalizedScript[start..end];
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

    private static (int ExitCode, string Output) RunRunnerFunctions(string[] functionNames, string scriptPath)
    {
        var runnerPath = FindRunnerPath();
        var statements = new List<string>
        {
            "$ErrorActionPreference = 'Stop'",
            $"$tokens = $null; $errors = $null; $ast = [System.Management.Automation.Language.Parser]::ParseFile('{runnerPath.Replace("'", "''", StringComparison.Ordinal)}', [ref]$tokens, [ref]$errors)",
            "if ($errors.Count -gt 0) { throw ('Parse error: ' + ($errors | Out-String)) }",
        };

        foreach (var name in functionNames)
        {
            statements.Add($"$fn = $ast.Find({{ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq '{name}' }}, $true)");
            statements.Add($"if ($null -eq $fn) {{ throw '{name} not found' }}");
            statements.Add(". ([scriptblock]::Create($fn.Extent.Text))");
        }

        statements.Add($"& '{scriptPath.Replace("'", "''", StringComparison.Ordinal)}'");

        return RunPowerShell(string.Join("; ", statements));
    }

    private static (int ExitCode, string Output) RunHelper(string statements)
    {
        var command = string.Join("; ",
            "$ErrorActionPreference = 'Stop'",
            $". '{FindHelperPath().Replace("'", "''", StringComparison.Ordinal)}'",
            statements);

        return RunPowerShell(command);
    }

    private static (int ExitCode, string Output) RunScriptFile(string scriptPath)
    {
        var command = string.Join("; ",
            "$ErrorActionPreference = 'Stop'",
            $"& '{scriptPath.Replace("'", "''", StringComparison.Ordinal)}'");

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

    private static (int ExitCode, string Output) RunPowerShell(string command, string? inheritedModulePath = null)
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

        if (inheritedModulePath is not null)
        {
            startInfo.Environment["PSModulePath"] = inheritedModulePath;
        }

        if (OperatingSystem.IsWindows())
        {
            startInfo.Environment["PSModulePath"] = Path.Combine(
                Environment.SystemDirectory,
                "WindowsPowerShell",
                "v1.0",
                "Modules");
        }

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
        string? overrideLastOutcome = null,
        bool omitTestDefinitions = false,
        bool emptyTestDefinitions = false,
        bool duplicateDefinitionId = false,
        bool blankDefinitionId = false,
        bool omitLastExecutionMapping = false,
        bool crossFirstExecutionMapping = false)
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
        var definitions = new List<(string Name, string TestId, string ExecutionId)>(targetRows);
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

            // The definition mirrors the row unless a defect is being simulated. A duplicated result testId
            // keeps a unique definition id, so the row-level contradiction is the one that fails.
            var definitionTestId = duplicateFirstTestId && i == 1 ? Guid.NewGuid().ToString() : testId.ToString();
            if (duplicateDefinitionId && i == 1)
            {
                definitionTestId = firstTestId.ToString();
            }
            if (blankDefinitionId && i == targetRows - 1)
            {
                definitionTestId = string.Empty;
            }

            definitions.Add((escapedName, definitionTestId, executionId.ToString()));
        }

        if (emptyTestDefinitions)
        {
            definitions.Clear();
        }

        if (omitLastTestDefinition && definitions.Count > 0)
        {
            definitions.RemoveAt(definitions.Count - 1);
        }

        // Two definitions whose Execution ids are swapped: every id stays unique, but each of those two
        // result rows now resolves to the other test. VSTest never produces this.
        if (crossFirstExecutionMapping && definitions.Count >= 2)
        {
            var first = definitions[0];
            var second = definitions[1];
            definitions[0] = (first.Name, first.TestId, second.ExecutionId);
            definitions[1] = (second.Name, second.TestId, first.ExecutionId);
        }

        var definitionLines = new List<string>(definitions.Count);
        for (var i = 0; i < definitions.Count; i++)
        {
            var (name, testId, executionId) = definitions[i];
            var executionXml = omitLastExecutionMapping && i == definitions.Count - 1
                ? string.Empty
                : $"<Execution id=\"{executionId}\" />";
            definitionLines.Add($"    <UnitTest name=\"{name}\" storage=\"Finvia.IntegrationTests.dll\" id=\"{testId}\">{executionXml}</UnitTest>");
        }

        var builder = new StringBuilder();
        builder.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "<TestRun id=\"{0}\" name=\"test\" xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\">",
            Guid.NewGuid()));
        builder.AppendLine(string.Format(CultureInfo.InvariantCulture, "  <ResultSummary outcome=\"{0}\">", outcome));
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "    <Counters total=\"{0}\" executed=\"{1}\" passed=\"{2}\" failed=\"{3}\" error=\"0\" timeout=\"0\" aborted=\"{4}\" inconclusive=\"0\" passedButRunAborted=\"0\" notRunnable=\"0\" notExecuted=\"{5}\" disconnected=\"0\" warning=\"0\" completed=\"0\" inProgress=\"0\" pending=\"0\" />",
            total,
            executed,
            passed,
            failed,
            aborted,
            notExecuted));
        builder.AppendLine("  </ResultSummary>");

        if (!omitTestDefinitions)
        {
            builder.AppendLine("  <TestDefinitions>");
            foreach (var line in definitionLines)
            {
                builder.AppendLine(line);
            }
            builder.AppendLine("  </TestDefinitions>");
        }

        builder.AppendLine("  <Results>");
        foreach (var line in rows)
        {
            builder.AppendLine(line);
        }
        builder.AppendLine("  </Results>");
        builder.AppendLine("</TestRun>");

        File.WriteAllText(path, builder.ToString(), Encoding.UTF8);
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

    private static string FindHelperPath()
    {
        var path = Path.Combine(Path.GetDirectoryName(FindRunnerPath())!, "FinviaChildProcess.ps1");
        Assert.True(File.Exists(path), $"Expected the credential-sanitising helper at '{path}'.");
        return path;
    }

    private static void DeleteScratchDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        // Git's object files are read-only, which blocks Directory.Delete until the attribute is cleared.
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, recursive: true);
    }

    private static string Escape(string value) => value.Replace("'", "''", StringComparison.Ordinal);
}
