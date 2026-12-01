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
            Assert.Contains("skipped test(s)", skippedOut, StringComparison.Ordinal);

            var undercountTrx = Path.Combine(tempDir, "undercount.trx");
            WriteTrx(undercountTrx, outcome: "Completed", total: 30, executed: 30, passed: 30, failed: 0, aborted: 0, notExecuted: 0);
            var (undercountExit, undercountOut) = RunAssertTrxEvidence(undercountTrx, separatedRoles: true);
            Assert.NotEqual(0, undercountExit);
            Assert.Contains("expected at least 35", undercountOut, StringComparison.Ordinal);

            var validTrx = Path.Combine(tempDir, "valid.trx");
            WriteTrx(validTrx, outcome: "Completed", total: 35, executed: 35, passed: 35, failed: 0, aborted: 0, notExecuted: 0);
            var (validExit, validOut) = RunAssertTrxEvidence(validTrx, separatedRoles: true);
            Assert.True(validExit == 0, $"Expected exit code 0 for valid TRX, got {validExit}: {validOut}");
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

    private static void WriteTrx(
        string path,
        string outcome,
        int total,
        int executed,
        int passed,
        int failed,
        int aborted,
        int notExecuted)
    {
        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="{Guid.NewGuid()}" name="test" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <ResultSummary outcome="{outcome}">
                <Counters total="{total}" executed="{executed}" passed="{passed}" failed="{failed}" error="0" timeout="0" aborted="{aborted}" inconclusive="0" passedButRunAborted="0" notRunnable="0" notExecuted="{notExecuted}" disconnected="0" warning="0" completed="0" inProgress="0" pending="0" />
              </ResultSummary>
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
