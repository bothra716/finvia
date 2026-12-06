#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ResultsDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

. (Join-Path $PSScriptRoot 'FinviaChildProcess.ps1')

$solutionPath = Join-Path $PSScriptRoot '..\Finvia.slnx'
$expectedTestProjects = @(
    'tests/Finvia.AcceptanceTests/Finvia.AcceptanceTests.csproj'
    'tests/Finvia.ArchitectureTests/Finvia.ArchitectureTests.csproj'
    'tests/Finvia.IntegrationTests/Finvia.IntegrationTests.csproj'
    'tests/Finvia.UnitTests/Finvia.UnitTests.csproj'
)
$failures = [System.Collections.Generic.List[string]]::new()
$sensitiveEnvironment = Get-FinviaSensitiveEnvironment -Target 'Process'

try {
    $null = Clear-FinviaInheritedCredentialEnvironment -Target 'Process'

    if (Test-Path -LiteralPath $ResultsDirectory) {
        throw "Test results directory must be new: '$ResultsDirectory'."
    }
    $null = New-Item -ItemType Directory -Path $ResultsDirectory

    $solutionEntries = @(& dotnet sln $solutionPath list)
    if ($LASTEXITCODE -ne 0) {
        throw "Unable to list projects in '$solutionPath'."
    }

    $solutionTestProjects = @(
        $solutionEntries |
            ForEach-Object { $_.Trim().Replace('\', '/') } |
            Where-Object { $_ -match '^tests/.+Tests\.csproj$' } |
            Sort-Object
    )
    $expectedSorted = @($expectedTestProjects | Sort-Object)
    if (($solutionTestProjects.Count -ne $expectedSorted.Count) -or
        (Compare-Object -ReferenceObject $expectedSorted -DifferenceObject $solutionTestProjects -CaseSensitive)) {
        throw "Test project inventory in '$solutionPath' changed. Expected: $($expectedSorted -join ', '); found: $($solutionTestProjects -join ', ')."
    }

    foreach ($projectPath in $expectedSorted) {
        $projectName = [System.IO.Path]::GetFileNameWithoutExtension($projectPath)
        $projectResults = Join-Path $ResultsDirectory $projectName
        $null = New-Item -ItemType Directory -Path $projectResults

        $testArguments = @(
            'test', $projectPath,
            '--no-build', '--no-restore', '--configuration', 'Release',
            '--logger', "trx;LogFileName=$projectName.trx",
            '--results-directory', $projectResults,
            '--settings', 'tests/m1-coverage.runsettings',
            '--collect', 'XPlat Code Coverage'
        )
        Write-Output "Running $projectName with isolated results at '$projectResults'."
        & dotnet @testArguments
        $projectExitCode = $LASTEXITCODE
        if ($projectExitCode -ne 0) {
            $failures.Add("$projectName exited with code $projectExitCode.")
        }
    }

    $expectedTrxFiles = @(
        foreach ($projectPath in $expectedSorted) {
            $projectName = [System.IO.Path]::GetFileNameWithoutExtension($projectPath)
            Join-Path (Join-Path $ResultsDirectory $projectName) "$projectName.trx"
        }
    )
    $trxFiles = @(Get-ChildItem -LiteralPath $ResultsDirectory -Filter '*.trx' -File -Recurse)
    if ($trxFiles.Count -ne $expectedTrxFiles.Count) {
        $failures.Add("Expected exactly $($expectedTrxFiles.Count) TRX files, found $($trxFiles.Count).")
    }

    foreach ($trxPath in $expectedTrxFiles) {
        if (-not (Test-Path -LiteralPath $trxPath -PathType Leaf)) {
            $failures.Add("Missing TRX evidence: '$trxPath'.")
            continue
        }

        try {
            $xmlSettings = [System.Xml.XmlReaderSettings]::new()
            $xmlSettings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
            $xmlSettings.XmlResolver = $null
            $xml = [System.Xml.XmlDocument]::new()
            $xml.XmlResolver = $null
            $reader = [System.Xml.XmlReader]::Create($trxPath, $xmlSettings)
            try { $xml.Load($reader) }
            finally { $reader.Dispose() }

            if ($xml.DocumentElement.LocalName -cne 'TestRun') {
                throw 'Root element is not TestRun.'
            }
            $summaries = $xml.GetElementsByTagName('ResultSummary')
            if ($summaries.Count -ne 1 -or $summaries[0].GetAttribute('outcome') -cne 'Completed') {
                throw "Expected one completed ResultSummary, found $($summaries.Count)."
            }
            $counters = $summaries[0].GetElementsByTagName('Counters')
            if ($counters.Count -ne 1) {
                throw "Expected one result counter set, found $($counters.Count)."
            }
            $totalText = $counters[0].GetAttribute('total')
            $failedText = $counters[0].GetAttribute('failed')
            if ($totalText -cnotmatch '\A[1-9][0-9]*\z' -or $failedText -cnotmatch '\A(0|[1-9][0-9]*)\z') {
                throw 'Result counters are missing or invalid.'
            }
            $total = [int]::Parse($totalText, [Globalization.CultureInfo]::InvariantCulture)
            $failed = [int]::Parse($failedText, [Globalization.CultureInfo]::InvariantCulture)
            if ($failed -ne 0) {
                throw "TRX reports $failed failed tests."
            }

            Write-Output "Verified $([System.IO.Path]::GetFileName($trxPath)): total=$total, failed=$failed."
        }
        catch {
            $failures.Add("Invalid TRX evidence '$trxPath': $($_.Exception.Message)")
        }
    }

    try {
        & (Join-Path $PSScriptRoot 'Test-FinviaM1Coverage.ps1') -ResultsDirectory $ResultsDirectory
    }
    catch {
        $failures.Add("M1 coverage verification failed: $($_.Exception.Message)")
    }
}
finally {
    Restore-FinviaSensitiveEnvironment -Snapshot $sensitiveEnvironment -Target 'Process'
}

if ($failures.Count -gt 0) {
    throw "Offline test or evidence verification failed: $($failures -join ' ')"
}

Write-Output 'FINVIA_OFFLINE_TESTS_AND_EVIDENCE_PASSED'
