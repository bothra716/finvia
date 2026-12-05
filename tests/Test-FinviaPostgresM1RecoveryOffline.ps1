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
. (Join-Path $repo 'scripts/FinviaChildProcess.ps1')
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
foreach ($override in @('PGUSER', 'PGHOSTADDR', 'PGSERVICE', 'PGPASSFILE', 'PGOPTIONS', 'FINVIA_MOCK_EXPORT_FAILURE')) {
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

$diagScratch = Join-Path ([IO.Path]::GetTempPath()) ('finvia-m1-diag-' + [Guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($diagScratch)
try {
    $psExe = Join-Path $PSHOME 'powershell.exe'
    $childEnv = New-FinviaSanitizedChildEnvironment

    # 1. Nonzero process exit retains sanitized separate stdout/stderr create-only files and marker metadata.
    $nzOut = Join-Path $diagScratch '01-nonzero.stdout.log'
    $nzErr = Join-Path $diagScratch '01-nonzero.stderr.log'
    $nzMeta = Join-Path $diagScratch '01-nonzero.marker.json'
    $nzCmd = "Write-Output 'M1_PHASE_STARTED: profile=5 scenario=malformed-family-rejection step=rejection'; " +
        "[Console]::Error.WriteLine('Exception.Type: Npgsql.PostgresException'); " +
        "[Console]::Error.WriteLine('Exception.SqlState: 23505'); " +
        "exit 7"
    $nzRes = Invoke-FinviaSanitizedChildProcess -FilePath $psExe `
        -Arguments (ConvertTo-FinviaArgumentString -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $nzCmd)) `
        -ChildEnvironment $childEnv -StdoutLogPath $nzOut -StderrLogPath $nzErr
    if ($nzRes.ExitCode -ne 7 -or -not (Test-Path -LiteralPath $nzOut -PathType Leaf) -or -not (Test-Path -LiteralPath $nzErr -PathType Leaf)) {
        throw 'Nonzero child execution did not retain separate stdout and stderr diagnostic files.'
    }
    if (([IO.File]::ReadAllText($nzErr)) -notmatch 'Npgsql\.PostgresException' -or ([IO.File]::ReadAllText($nzErr)) -notmatch '23505') {
        throw 'Stderr diagnostic file did not preserve exception type and SQLSTATE.'
    }
    Assert-Rejected {
        Assert-FinviaM1MigrationMarker $nzRes 'M1_POPULATED_PROFILE: DirectUpgrade=5->6' -Operation 'prepare-populated-migrations' -Profile 5 -DiagnosticPath $nzMeta
    } '*Populated migration verification failed*exit 7*'
    $nzJson = [IO.File]::ReadAllText($nzMeta) | ConvertFrom-Json
    if ($nzJson.operation -cne 'prepare-populated-migrations' -or $nzJson.profile -ne 5 -or $nzJson.exitCode -ne 7 -or
        $nzJson.expectedMarker -cne 'M1_POPULATED_PROFILE: DirectUpgrade=5->6' -or $nzJson.actualMarkerStatus -cne 'Missing') {
        throw 'Marker diagnostic metadata did not record operation, profile, exit code, expected marker, and actual status.'
    }

    # 2. Missing success marker on exit 0 fails and records status=Missing; successful run also retains files.
    $missOut = Join-Path $diagScratch '02-missing.stdout.log'
    $missErr = Join-Path $diagScratch '02-missing.stderr.log'
    $missMeta = Join-Path $diagScratch '02-missing.marker.json'
    $missRes = Invoke-FinviaSanitizedChildProcess -FilePath $psExe `
        -Arguments (ConvertTo-FinviaArgumentString -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', "Write-Output 'M1_PHASE_STARTED: profile=5 scenario=normal-upgrade step=prepare'; Write-Output 'M1_PHASE_COMPLETED: profile=5 scenario=normal-upgrade step=prepare'; exit 0")) `
        -ChildEnvironment $childEnv -StdoutLogPath $missOut -StderrLogPath $missErr
    Assert-Rejected {
        Assert-FinviaM1MigrationMarker $missRes 'M1_POPULATED_PROFILE: DirectUpgrade=5->6' -Operation 'prepare-populated-migrations' -Profile 5 -DiagnosticPath $missMeta
    } '*Populated migration verification failed*status=Missing*'
    $missJson = [IO.File]::ReadAllText($missMeta) | ConvertFrom-Json
    if ($missJson.exitCode -ne 0 -or $missJson.actualMarkerStatus -cne 'Missing') {
        throw 'Missing marker diagnostic did not record exit 0 and Missing status.'
    }

    $okOut = Join-Path $diagScratch '03-ok.stdout.log'
    $okErr = Join-Path $diagScratch '03-ok.stderr.log'
    $okMeta = Join-Path $diagScratch '03-ok.marker.json'
    $okRes = Invoke-FinviaSanitizedChildProcess -FilePath $psExe `
        -Arguments (ConvertTo-FinviaArgumentString -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', "Write-Output 'M1_POPULATED_PROFILE: DirectUpgrade=5->6'; exit 0")) `
        -ChildEnvironment $childEnv -StdoutLogPath $okOut -StderrLogPath $okErr
    Assert-FinviaM1MigrationMarker $okRes 'M1_POPULATED_PROFILE: DirectUpgrade=5->6' -Operation 'prepare-populated-migrations' -Profile 5 -DiagnosticPath $okMeta
    if (-not (Test-Path -LiteralPath $okOut -PathType Leaf) -or -not (Test-Path -LiteralPath $okErr -PathType Leaf) -or -not (Test-Path -LiteralPath $okMeta -PathType Leaf)) {
        throw 'Successful execution did not retain separate stdout, stderr, and marker diagnostic files.'
    }

    # 3. Started versus completed phases.
    $phaseSample = @(
        'M1_PHASE_STARTED: profile=5 scenario=malformed-family-rejection step=rejection',
        'M1_PHASE_COMPLETED: profile=5 scenario=malformed-family-rejection step=rejection',
        'M1_PHASE_STARTED: profile=5 scenario=malformed-family-rejection step=rollback-verification'
    ) -join "`n"
    $phaseStatus = Get-FinviaM1PhaseStatus -StandardOutput $phaseSample
    if ($phaseStatus.lastCompletedPhase -cne 'profile=5 scenario=malformed-family-rejection step=rejection' -or
        $phaseStatus.lastStartedPhase -cne 'profile=5 scenario=malformed-family-rejection step=rollback-verification' -or
        $phaseStatus.incompletePhases.Count -ne 1 -or
        $phaseStatus.incompletePhases[0] -cne 'profile=5 scenario=malformed-family-rejection step=rollback-verification') {
        throw 'Phase marker tracking did not distinguish started versus completed phases.'
    }
    Assert-Rejected {
        Assert-FinviaM1DiagnosticRetention $okRes `
            -RequiredPaths @($okOut, $okErr, (Join-Path $diagScratch 'missing.process.json')) `
            -Operation 'synthetic-missing-process-metadata'
    } '*missing.process.json*'
    $rollbackScenarios = @(
        'failed-upgrade-conflict',
        'failed-upgrade-interrupted',
        'repair-rollback-collision',
        'repair-rollback-interrupted',
        'malformed-family-rejection',
        'malformed-session-id-rejection'
    )
    $rollbackSteps = @('prepare', 'rejection', 'rollback-verification', 'retry', 'reset')
    $rollbackPhaseLines = foreach ($scenario in $rollbackScenarios) {
        foreach ($step in $rollbackSteps) {
            "M1_PHASE_STARTED: profile=5 scenario=$scenario step=$step"
            "M1_PHASE_COMPLETED: profile=5 scenario=$scenario step=$step"
        }
    }
    $rollbackStatus = Get-FinviaM1PhaseStatus -StandardOutput ($rollbackPhaseLines -join "`n")
    if ($rollbackStatus.invalidPhaseMarkerCount -ne 0 -or
        $rollbackStatus.startedPhases.Count -ne 30 -or
        $rollbackStatus.completedPhases.Count -ne 30 -or
        $rollbackStatus.incompletePhases.Count -ne 0) {
        throw 'Rollback phase allowlisting did not preserve all six scenarios and their step boundaries.'
    }
    foreach ($scenario in $rollbackScenarios) {
        foreach ($step in $rollbackSteps) {
            $phase = "profile=5 scenario=$scenario step=$step"
            if (-not $rollbackStatus.startedPhases.Contains($phase) -or
                -not $rollbackStatus.completedPhases.Contains($phase)) {
                throw "Rollback phase tracking omitted '$phase'."
            }
        }
    }

    # 4. Create-only diagnostic files refuse overwrite.
    Assert-Rejected { Write-FinviaCreateOnlyDiagnosticFile -Path $okOut -Content 'overwrite' } '*exists*'

    # 5. Sensitive information exclusion while preserving SQLSTATE, exception type, and column identifiers.
    $rawSecret = 'SuperSecretM1PasswordValue123' # secret-scan:allow synthetic redaction test fixture
    $sensitiveText = @(
        "Password=$rawSecret",
        "Host=127.0.0.1;Port=55433;Database=finvia_m1_acceptance_source;Username=finvia_owner;Password=$rawSecret;SSL Mode=VerifyFull",
        "postgresql://finvia_owner:$rawSecret@127.0.0.1:55433/finvia_m1_acceptance_source",
        "PGPASSWORD=$rawSecret",
        'Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.secretpayload.signature', # secret-scan:allow synthetic JWT redaction test fixture
        "-----BEGIN RSA PRIVATE KEY-----`nMIIEowIBAAKCAQEAtestkey`n-----END RSA PRIVATE KEY-----", # secret-scan:allow synthetic private key redaction test fixture
        'Exception.Type: Npgsql.PostgresException',
        'Exception.SqlState: 23505',
        'ConstraintName: IX_sec_session_company_id_refresh_token_hash'
    ) -join "`n"
    $sanitized = Protect-FinviaDiagnosticText -Text $sensitiveText -SecretsToRedact @($rawSecret)
    foreach ($forbidden in @($rawSecret, 'eyJhbGciOiJIUzI1NiJ9', 'MIIEowIBAAKCAQEAtestkey', 'postgresql://')) {
        if ($sanitized.Contains($forbidden)) {
            throw "Diagnostic sanitization failed to redact sensitive content '$forbidden'."
        }
    }
    foreach ($preserved in @('Npgsql.PostgresException', 'SqlState: 23505', 'IX_sec_session_company_id_refresh_token_hash')) {
        if (-not $sanitized.Contains($preserved)) {
            throw "Diagnostic sanitization removed non-sensitive diagnostic detail '$preserved'."
        }
    }

    # 6. Redaction covers structured, escaped, multiline, and encoded representations.
    $encodedSecret = 'synthetic/encoded credential-75' # secret-scan:allow synthetic redaction test fixture
    $encodedSecretUrl = [Uri]::EscapeDataString($encodedSecret)
    $encodedSecretUrlLower = [regex]::Replace($encodedSecretUrl, '%[0-9A-F]{2}', {
        param($match)
        $match.Value.ToLowerInvariant()
    })
    $encodedSecretBase64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($encodedSecret))
    $redactionCases = @(
        [pscustomobject]@{ Name = 'JSON quoted'; Text = '{"Password":"json-credential-76"}'; Secret = ''; Forbidden = 'json-credential-76' }
        [pscustomobject]@{ Name = 'escaped quote'; Text = 'Password="escaped\"credential-77"'; Secret = ''; Forbidden = 'credential-77' } # secret-scan:allow synthetic redaction test fixture
        [pscustomobject]@{ Name = 'multiline'; Text = "Password=synthetic/`nmultiline-credential-78"; Secret = 'synthetic/multiline-credential-78'; Forbidden = 'multiline-credential-78' } # secret-scan:allow synthetic redaction test fixture
        [pscustomobject]@{ Name = 'URL encoded'; Text = "opaque=$encodedSecretUrl"; Secret = $encodedSecret; Forbidden = $encodedSecretUrl }
        [pscustomobject]@{ Name = 'lowercase URL encoded'; Text = "opaque=$encodedSecretUrlLower"; Secret = $encodedSecret; Forbidden = $encodedSecretUrlLower }
        [pscustomobject]@{ Name = 'Base64 encoded'; Text = "opaque=$encodedSecretBase64"; Secret = $encodedSecret; Forbidden = $encodedSecretBase64 }
    )
    foreach ($case in $redactionCases) {
        $caseSecrets = if ($case.Secret) { @($case.Secret) } else { @() }
        $caseSafe = Protect-FinviaDiagnosticText -Text $case.Text -SecretsToRedact $caseSecrets
        if ($caseSafe.Contains($case.Forbidden)) {
            throw "Diagnostic sanitization leaked the $($case.Name) credential representation."
        }
    }

    # 7. A phase value from child output must not be copied verbatim into diagnostic JSON.
    $phaseSecret = 'phase-credential-79' # secret-scan:allow synthetic redaction test fixture
    $phaseJsonPath = Join-Path $diagScratch '04-phase.marker.json'
    $phaseResult = [pscustomobject]@{
        ExitCode = 0
        StandardError = ''
        StandardOutput = "M1_POPULATED_PROFILE: DirectUpgrade=5->6`nM1_PHASE_STARTED: profile=5 scenario=malformed-family-rejection credential=$phaseSecret step=rejection"
    }
    Assert-Rejected {
        Assert-FinviaM1MigrationMarker $phaseResult 'M1_POPULATED_PROFILE: DirectUpgrade=5->6' `
            -Operation 'prepare-populated-migrations' -Profile 5 -DiagnosticPath $phaseJsonPath
    } '*invalid phase marker*'
    if (([IO.File]::ReadAllText($phaseJsonPath)).Contains($phaseSecret)) {
        throw 'Diagnostic marker JSON persisted an untrusted phase field.'
    }

    # 8. Diagnostic capture failure must not conceal the original failure semantics.
    $existingPathRes = Invoke-FinviaSanitizedChildProcess -FilePath $psExe `
        -Arguments (ConvertTo-FinviaArgumentString -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', 'exit 9')) `
        -ChildEnvironment $childEnv -StdoutLogPath $okOut -StderrLogPath $okErr 3>$null
    if ($existingPathRes.ExitCode -ne 9 -or [string]::IsNullOrWhiteSpace($existingPathRes.DiagnosticCaptureError)) {
        throw 'Diagnostic write failure concealed the child exit code or failed to record DiagnosticCaptureError.'
    }
    Assert-Rejected {
        Assert-FinviaM1DiagnosticRetention $existingPathRes -RequiredPaths @($okOut, $okErr) -Operation 'synthetic-nonzero'
    } '*exit 9*diagnostic capture failed*'
    $successWithoutLogs = [pscustomobject]@{
        ExitCode = 0
        StandardError = ''
        DiagnosticCaptureError = ''
    }
    Assert-Rejected {
        Assert-FinviaM1DiagnosticRetention $successWithoutLogs `
            -RequiredPaths @(
                (Join-Path $diagScratch 'missing.stdout.log'),
                (Join-Path $diagScratch 'missing.stderr.log'),
                (Join-Path $diagScratch 'missing.process.json')
            ) `
            -Operation 'synthetic-success'
    } '*Required M1 diagnostics were not retained*exit 0*'

    $markerOverwriteResult = [pscustomobject]@{
        ExitCode = 0
        StandardOutput = 'M1_POPULATED_PROFILE: DirectUpgrade=5->6'
        StandardError = ''
    }
    Assert-Rejected {
        Assert-FinviaM1MigrationMarker $markerOverwriteResult 'M1_POPULATED_PROFILE: DirectUpgrade=5->6' `
            -Operation 'prepare-populated-migrations' -Profile 5 -DiagnosticPath $okMeta
    } '*diagnostic marker retention failed*'

    $badDiagPath = Join-Path $diagScratch 'nonexistent-subdir\marker.json'
    $longFailure = [pscustomobject]@{
        ExitCode = 7
        StandardOutput = ''
        StandardError = "Exception.Type: SyntheticFailure`n" + ('x' * 2300) +
            "`nInnerException[1].Type: SyntheticSqlFailure`nInnerException[1].SqlState: 23505`nInnerException[1].StackTrace: synthetic-stack-frame"
    }
    Assert-Rejected {
        Assert-FinviaM1MigrationMarker $longFailure 'M1_POPULATED_PROFILE: DirectUpgrade=5->6' `
            -Operation 'prepare-populated-migrations' -Profile 5 -DiagnosticPath $badDiagPath
    } '*SqlState: 23505*synthetic-stack-frame*'

    & dotnet.exe exec $fixture --test-diagnostic-redaction
    if ($LASTEXITCODE -ne 0) { throw 'C# fixture exception diagnostics failed redaction or detail-retention checks.' }
}
finally {
    if (Test-Path -LiteralPath $diagScratch) {
        [IO.Directory]::Delete($diagScratch, $true)
    }
}

Write-Output 'POSTGRES_M1_RECOVERY_OFFLINE_TESTS_PASSED'
