#requires -Version 5.1
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$checks = Join-Path $PSScriptRoot 'FinviaPostgresM1RecoveryChecks.ps1'
if (-not (Test-Path -LiteralPath $checks -PathType Leaf)) {
    throw 'Missing isolated recovery acceptance checks.'
}
. (Join-Path $repo 'scripts/FinviaPostgresM1Isolation.ps1')
. $checks

function Assert-Rejected {
    param([scriptblock]$Action, [string]$ExpectedMessage)

    try {
        $null = & $Action
    }
    catch {
        if ($_.Exception.Message -cnotlike $ExpectedMessage) { throw }
        return
    }
    throw "Expected failure matching '$ExpectedMessage'."
}

$cluster = '7674901020418522017'
$source = 'finvia_m1_acceptance_source'
$target = 'finvia_ag01_verify_m1_acceptance'
$idA = '01M8S1Q89XHK8905YA821KSRM0'
$idB = '01M8S1Q89XHK8905YA821KSRM1'
$idC = '01M8S1Q89XHK8905YA821KSRM2'

Assert-FinviaPostgresM1Endpoint '127.0.0.1' 5432 '' 'Source' 'finvia_test'
Assert-FinviaPostgresM1Endpoint '127.0.0.1' 55433 $cluster 'Source' $source
Assert-FinviaPostgresM1Endpoint '127.0.0.1' 55433 $cluster 'Target' $target
Assert-Rejected { Get-FinviaM1LibpqDatabase -Database $source -SystemIdentifier $cluster } '*locked trust anchor*'
if ((Get-FinviaM1LibpqDatabase -Database 'finvia_test') -cne 'finvia_test') {
    throw 'The ordinary PostgreSQL workflow must retain its original database argument.'
}
foreach ($port in @(5432, 55432, 55434)) {
    Assert-Rejected { Assert-FinviaPostgresM1Endpoint '127.0.0.1' $port $cluster 'Target' $target } '*55433*'
}
Assert-Rejected { Assert-FinviaPostgresM1Endpoint '127.0.0.1' 55433 '' 'Target' $target } '*5432*'
Assert-Rejected { Assert-FinviaPostgresM1Endpoint '127.0.0.2' 55433 $cluster 'Target' $target } '*127.0.0.1*'
Assert-Rejected { Assert-FinviaPostgresM1Endpoint '127.0.0.1' 55433 'invalid' 'Target' $target } '*system identifier*'
Assert-Rejected { Assert-FinviaPostgresM1Endpoint '127.0.0.1' 55433 $cluster 'Source' 'finvia_test' } '*database*'
Assert-Rejected { Assert-FinviaPostgresM1Endpoint '127.0.0.1' 55433 $cluster 'Target' 'finvia_ag01_verify_m1_final_20261203' } '*database*'
Assert-Rejected { Assert-FinviaPostgresM1Endpoint '127.0.0.1' 55433 '7674901020418522016' 'Source' $source } '*protected*'
Assert-Rejected { Assert-FinviaPostgresM1Endpoint '127.0.0.1' 55433 '7715034975659633288' 'Source' $source } '*protected*'

Assert-FinviaM1LibpqEnvironment -VariableNames @('SystemRoot', 'PGPASSWORD')
foreach ($override in @('PGHOSTADDR', 'PGSERVICE', 'PGPASSFILE', 'PGOPTIONS', 'FINVIA_MOCK_EXPORT_FAILURE')) {
    Assert-Rejected { Assert-FinviaM1LibpqEnvironment -VariableNames @($override) } '*inherited connection or test override*'
}

$missingTool = Join-Path $PSScriptRoot 'no-offline-mock-postgres-executable.exe'
$backupArgs = @{
    Database = $source
    OutputDirectory = 'unused-offline-backup-directory'
    PgPort = 55432
    ExpectedIsolatedSystemIdentifier = $cluster
    PsqlPath = $missingTool
    PgDumpPath = $missingTool
    PgRestorePath = $missingTool
}
Assert-Rejected { & (Join-Path $repo 'scripts/New-FinviaPostgresConsistentBackup.ps1') @backupArgs } '*55433*'
$backupArgs.PgPort = 55433
Assert-Rejected { & (Join-Path $repo 'scripts/New-FinviaPostgresConsistentBackup.ps1') @backupArgs } '*locked trust anchor*'
$restoreArgs = @{
    BackupPath = 'unused.dump'
    ManifestPath = 'unused.manifest.json'
    SourceEvidencePath = 'unused.evidence.json'
    ExpectedSourceDatabase = $source
    ExpectedSourceEvidenceSha256 = '0' * 64
    ExpectedArtifactSha256 = '0' * 64
    TargetDatabase = $target
    PostgresPort = 5432
    ExpectedIsolatedSystemIdentifier = $cluster
    PsqlPath = $missingTool
    PgRestorePath = $missingTool
}
Assert-Rejected { & (Join-Path $repo 'scripts/Test-FinviaPostgresRestore.ps1') @restoreArgs } '*55433*'
$restoreArgs.PostgresPort = 55433
$restoreArgs.VerifyExistingOnly = $true
Assert-Rejected { & (Join-Path $repo 'scripts/Test-FinviaPostgresRestore.ps1') @restoreArgs } '*fresh*restore*'
$restoreArgs.VerifyExistingOnly = $false
Assert-Rejected { & (Join-Path $repo 'scripts/Test-FinviaPostgresRestore.ps1') @restoreArgs } '*locked trust anchor*'

Assert-FinviaM1RecoveredCompanies -SeedIds @($idA, $idB) -RestoredRows @("$idA|1", "$idB|1")
Assert-Rejected { Assert-FinviaM1RecoveredCompanies -SeedIds @($idA, $idA) -RestoredRows @("$idA|1", "$idB|1") } '*two distinct*'
Assert-Rejected { Assert-FinviaM1RecoveredCompanies -SeedIds @($idA, $idB) -RestoredRows @() } '*inventory*'
Assert-Rejected { Assert-FinviaM1RecoveredCompanies -SeedIds @($idA, $idB) -RestoredRows @("$idA|1") } '*inventory*'
Assert-Rejected { Assert-FinviaM1RecoveredCompanies -SeedIds @($idA, $idB) -RestoredRows @("$idA|1", "$idA|1") } '*inventory*'
Assert-Rejected { Assert-FinviaM1RecoveredCompanies -SeedIds @($idA, $idB) -RestoredRows @("$idA|1", "$idC|1") } '*inventory*'
Assert-Rejected { Assert-FinviaM1RecoveredCompanies -SeedIds @($idA, $idB) -RestoredRows @("$idA|1", "$idB|0") } '*inventory*'
Assert-Rejected { Assert-FinviaM1RecoveredCompanies -SeedIds @($idA, $idB) -RestoredRows @("$idA|1", "$idB|1", "$idC|1") } '*inventory*'

$identity = "CONNECTION: Database=$target, User=finvia_app, ReadOnly=on"
$strict = 'STRICT: IsValid=True, Entries=2, FirstBrokenSeq=none'
$valid = [pscustomobject]@{ ExitCode = 0; StandardOutput = "$identity`n$strict" }
$null = Assert-FinviaM1StrictAudit -Result $valid -Target $target -CompanyId $idA
foreach ($bad in @(
        [pscustomobject]@{ ExitCode = 1; StandardOutput = "$identity`n$strict" }
        [pscustomobject]@{ ExitCode = 0; StandardOutput = "$identity`nSTRICT: IsValid=True, Entries=0, FirstBrokenSeq=none" }
        [pscustomobject]@{ ExitCode = 0; StandardOutput = "$identity`nSTRICT: IsValid=False, Entries=2, FirstBrokenSeq=99" }
        [pscustomobject]@{ ExitCode = 0; StandardOutput = "$identity`n$strict`n$strict" }
        [pscustomobject]@{ ExitCode = 0; StandardOutput = "$strict" }
        [pscustomobject]@{ ExitCode = 0; StandardOutput = "CONNECTION: Database=$target, User=finvia_app, ReadOnly=off`n$strict" }
    )) {
    Assert-Rejected { Assert-FinviaM1StrictAudit -Result $bad -Target $target -CompanyId $idA } '*strict audit*'
}

Assert-Rejected { Confirm-FinviaM1RecoveryApproval 'wrong' } '*explicit approval*'

$fakeDataDirectory = 'C:\isolated M1 fixture\pgdata'
Assert-FinviaM1PostmasterPid -Lines @('1234', $fakeDataDirectory, '1830101000', '55433') -DataDirectory $fakeDataDirectory -ExpectedProcessId 1234
Assert-Rejected { Assert-FinviaM1PostmasterPid -Lines @('4321', $fakeDataDirectory, '1830101000', '55433') -DataDirectory $fakeDataDirectory -ExpectedProcessId 1234 } '*does not identify*'
Assert-Rejected { Assert-FinviaM1PostmasterPid -Lines @('1234', 'C:\unrelated\pgdata', '1830101000', '55433') -DataDirectory $fakeDataDirectory -ExpectedProcessId 1234 } '*does not identify*'
Assert-Rejected { Assert-FinviaM1PostmasterPid -Lines @('1234', $fakeDataDirectory, '1830101000', '55432') -DataDirectory $fakeDataDirectory -ExpectedProcessId 1234 } '*does not identify*'
Assert-Rejected { Assert-FinviaM1PostmasterPid -Lines @('1234') -DataDirectory $fakeDataDirectory -ExpectedProcessId 1234 } '*does not identify*'

$snapshotMarker = "POSTGRES_CONSISTENT_BACKUP_CREATED: db=$source snapshotId=00000001-00000002-1 " +
    "publishedDir=C:\isolated M1 fixture\backup backupPath=C:\isolated M1 fixture\backup\test.dump backupSha256=$('a' * 64) " +
    "evidencePath=evidence.json evidenceSha256=$('b' * 64) manifestPath=manifest.json manifestSha256=$('c' * 64) aggregateSha256=$('d' * 64)"
$trusted = Read-FinviaM1BackupMarker -OutputLines @('non-marker output', $snapshotMarker)
if ($trusted.manifestFileSha256 -cne ('c' * 64) -or $trusted.aggregateSha256 -cne ('d' * 64)) {
    throw 'Expected trusted file and aggregate hashes from the publication marker.'
}
Assert-Rejected { Read-FinviaM1BackupMarker -OutputLines @($snapshotMarker, $snapshotMarker) } '*exactly one*'
Assert-Rejected { Read-FinviaM1BackupMarker -OutputLines @($snapshotMarker -replace 'aggregateSha256=', 'missing=') } '*Malformed*'

$workflowPath = Join-Path $repo '.github/workflows/postgres-m1-recovery.yml'
$workflow = [IO.File]::ReadAllText($workflowPath)
$actionLines = @($workflow -split '\r?\n' | Where-Object { $_ -match '^\s*(?:-\s*)?uses:' } | ForEach-Object { $_.Trim() -replace '^-\s*', '' })
$expectedPins = @(
    'uses: actions/checkout@11bd71901bbe5b1630ceea73d27597364c9af683 # v4.2.2'
    'uses: actions/setup-dotnet@67a3573c9a986a3f9c594539f4ab511d57bb3ce9 # v4.3.1'
    'uses: actions/upload-artifact@ea165f8d65b6e75b540449e92b4886f43607fa02 # v4.6.2'
)
if (($actionLines -join '|') -cne ($expectedPins -join '|')) {
    throw 'The recovery workflow must use the verified immutable release pins.'
}

$fixture = Join-Path $PSScriptRoot 'Fixtures/Finvia.PostgresM1RecoveryFixture/bin/Release/net10.0/Finvia.PostgresM1RecoveryFixture.dll'
if (-not (Test-Path -LiteralPath $fixture -PathType Leaf)) { throw 'Build the Release recovery fixture before running its offline checks.' }
& dotnet.exe exec $fixture --test-isolation
if ($LASTEXITCODE -ne 0) { throw 'Offline fixture identity checks failed.' }

$scratch = Join-Path ([IO.Path]::GetTempPath()) ('finvia-m1-tls-' + [Guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($scratch)
$caFile = Join-Path $scratch "root's ca.pem"
$anchor = $null
try {
    & dotnet.exe exec $fixture I_APPROVE_M1_RECOVERY_ON_NEW_55433_CLUSTER create-tls $cluster $scratch $caFile
    if ($LASTEXITCODE -ne 0) { throw 'Offline TLS fixture generation failed.' }
    $anchor = [IO.File]::Open($caFile, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    foreach ($database in @('postgres', $source, $target)) {
        $argument = Get-FinviaM1LibpqDatabase $database $cluster $anchor
        $expectedPath = $caFile.Replace('\', '/').Replace("'", "\'")
        if ($argument -cne "host=127.0.0.1 hostaddr=127.0.0.1 port=55433 user=postgres dbname=$database sslmode=verify-full gssencmode=disable sslrootcert='$expectedPath'") {
            throw 'The native client argument omitted a pinned connection option.'
        }
    }
    Assert-Rejected { Get-FinviaM1LibpqDatabase $source '7674901020418522018' $anchor } '*does not attest the expected cluster system identifier*'
    $backupArgs.ExpectedIsolatedSystemIdentifier = '7674901020418522018'
    $backupArgs.IsolatedTrustAnchor = $anchor
    Assert-Rejected { & (Join-Path $repo 'scripts/New-FinviaPostgresConsistentBackup.ps1') @backupArgs } '*does not attest the expected cluster system identifier*'
    $restoreArgs.ExpectedIsolatedSystemIdentifier = '7674901020418522018'
    $restoreArgs.IsolatedTrustAnchor = $anchor
    Assert-Rejected { & (Join-Path $repo 'scripts/Test-FinviaPostgresRestore.ps1') @restoreArgs } '*does not attest the expected cluster system identifier*'
    $writeBlocked = $false
    try {
        $writer = [IO.File]::Open($caFile, [IO.FileMode]::Open, [IO.FileAccess]::Write, [IO.FileShare]::ReadWrite)
        $writer.Dispose()
    }
    catch [IO.IOException] { $writeBlocked = $true }
    if (-not $writeBlocked) { throw 'A writer opened the in-use CA file.' }
}
finally {
    if ($null -ne $anchor) { $anchor.Dispose() }
    foreach ($name in @("root's ca.pem", 'server.key', 'server.crt')) {
        [IO.File]::Delete((Join-Path $scratch $name))
    }
    [IO.Directory]::Delete($scratch)
}

Write-Output 'POSTGRES_M1_RECOVERY_OFFLINE_TESTS_PASSED'
