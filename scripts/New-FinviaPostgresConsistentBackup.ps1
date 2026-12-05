#requires -Version 5.1
<#
.SYNOPSIS
    Creates a consistent-point PostgreSQL backup, shared-snapshot logical evidence, and verified v2 manifest.

.DESCRIPTION
    FIX-01..FIX-05 compliant:
    - Exclusive staging directory creation via Win32 CreateDirectoryW (ERROR_ALREADY_EXISTS fails closed)
      with restricted Windows ACLs (inheritance disabled, FullControl solely to current user SID)
      and reparse-point rejection. (Note: Windows user-SID ACLs do not isolate another process running
      under the same Windows identity.)
    - Single monotonic Stopwatch overall deadline; remaining budgets derived for exporter startup,
      pg_dump, evidence collection, exporter commit, manifest generation, manifest verification, and publication.
    - All external processes run inside Win32 Job Objects with JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
      (assigned while CREATE_SUSPENDED before ResumeThread) with concurrent stdout/stderr draining
      and verified termination on timeout/failure.
    - Binary pg_dump stdout streamed directly into a FileMode.CreateNew FileStream.
    - Publishes the complete verified directory via a single same-volume Directory.Move to a unique
      non-existing destination. (Note: Directory.Move provides atomic same-volume publication semantics,
      not power-loss durability.)
    - On failure, preserves incomplete .finvia-stage-<guid> directories for owner inspection rather than
      attempting risky artifact deletion; never emits completion marker for an incomplete set.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Database,

    [Parameter(Mandatory)][string]$OutputDirectory,

    [string]$PgHost = '127.0.0.1',

    [int]$PgPort = 5432,

    [string]$PgUser = 'postgres',

    [securestring]$AdminPassword,

    [string]$PsqlPath = 'C:\Program Files\PostgreSQL\18\bin\psql.exe',

    [string]$PgDumpPath = 'C:\Program Files\PostgreSQL\18\bin\pg_dump.exe',

    [string]$PgRestorePath = 'C:\Program Files\PostgreSQL\18\bin\pg_restore.exe',

    [int]$SnapshotExportTimeoutSeconds = 30,

    [int]$PgDumpTimeoutSeconds = 120,

    [int]$EvidenceCollectionTimeoutSeconds = 120,

    [int]$ManifestTimeoutSeconds = 60,

    [int]$OverallTimeoutSeconds = 300,

    [int]$PostPublishDelayMs = 0,

    [string]$ExpectedIsolatedSystemIdentifier = '',
    [IO.FileStream]$IsolatedTrustAnchor,

    [int]$ExpectedMigrationProfile = 0,

    [string]$ExpectedSchemaCatalogSha256 = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$nativeCsPath = Join-Path $PSScriptRoot 'FinviaBackupNative.cs'
$evidenceScriptPath = Join-Path $PSScriptRoot 'Get-FinviaPostgresBackupEvidence.ps1'
$newManifestScriptPath = Join-Path $PSScriptRoot 'New-FinviaBackupManifest.ps1'
$testManifestScriptPath = Join-Path $PSScriptRoot 'Test-FinviaBackupManifest.ps1'

foreach ($scriptFile in @($nativeCsPath, $evidenceScriptPath, $newManifestScriptPath, $testManifestScriptPath)) {
    if (-not (Test-Path -LiteralPath $scriptFile -PathType Leaf)) {
        throw "Missing required helper file at '$scriptFile'."
    }
}

if (-not ('Finvia.BackupNative.FsGuard' -as [type])) {
    Add-Type -Path $nativeCsPath
}

$savedDatabase = $Database
$savedPgHost = $PgHost
$savedPgPort = $PgPort
$savedPgUser = $PgUser
$savedPsqlPath = $PsqlPath
. $evidenceScriptPath
$Database = $savedDatabase
$PgHost = $savedPgHost
$PgPort = $savedPgPort
$PgUser = $savedPgUser
$PsqlPath = $savedPsqlPath

Assert-FinviaPostgresM1Endpoint $PgHost $PgPort $ExpectedIsolatedSystemIdentifier 'Source' $Database
if ($ExpectedIsolatedSystemIdentifier -cne '') {
    Assert-FinviaM1LibpqEnvironment
    if ($PgUser -cne 'postgres') { throw 'Isolated M1 snapshot export requires the postgres administrator.' }
}
$databaseArgument = Get-FinviaM1LibpqDatabase $Database $ExpectedIsolatedSystemIdentifier $IsolatedTrustAnchor
Assert-FinviaM1ProfileContract $ExpectedMigrationProfile $ExpectedSchemaCatalogSha256 $ExpectedIsolatedSystemIdentifier
if ($ExpectedIsolatedSystemIdentifier -cne '') { $databaseArgument = '"' + $databaseArgument + '"' }
if ($Database -notmatch '^[a-zA-Z0-9_]+$') {
    throw "Invalid PostgreSQL database identifier '$Database'."
}
if ($PgUser -notmatch '^[a-zA-Z0-9_]+$') {
    throw "Invalid PostgreSQL user identifier '$PgUser'."
}
foreach ($tVal in @($SnapshotExportTimeoutSeconds, $PgDumpTimeoutSeconds, $EvidenceCollectionTimeoutSeconds, $ManifestTimeoutSeconds, $OverallTimeoutSeconds)) {
    if ($tVal -le 0) {
        throw "All timeout parameters must be positive integers."
    }
}

foreach ($exe in @($PsqlPath, $PgDumpPath, $PgRestorePath)) {
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
        throw "Required PostgreSQL tool not found at '$exe'."
    }
}

function Get-FileSha256HexLocal {
    param([Parameter(Mandatory)][string]$Path)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = [System.IO.File]::OpenRead($Path)
    try {
        return ([System.BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $stream.Dispose()
        $sha.Dispose()
    }
}

function Get-RemainingBudgetMs {
    param(
        [Parameter(Mandatory)][System.Diagnostics.Stopwatch]$Stopwatch,
        [Parameter(Mandatory)][int]$OverallTimeoutMs,
        [Parameter(Mandatory)][int]$PhaseMaxSeconds
    )
    $remainingMs = $OverallTimeoutMs - [int]$Stopwatch.ElapsedMilliseconds
    if ($remainingMs -le 0) {
        throw "Overall shared-snapshot backup orchestration deadline exceeded (${OverallTimeoutMs}ms)."
    }
    return [Math]::Min($remainingMs, $PhaseMaxSeconds * 1000)
}

$resolvedOutDir = [System.IO.Path]::GetFullPath($OutputDirectory)
if (-not (Test-Path -LiteralPath $resolvedOutDir)) {
    [Finvia.BackupNative.FsGuard]::CreateDirectoryExclusive($resolvedOutDir)
}
[Finvia.BackupNative.FsGuard]::AssertNoReparsePoint($resolvedOutDir)

$invocationGuid = [Guid]::NewGuid().ToString('N')
$stamp = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ')
$baseName = "$Database-$stamp-$invocationGuid"

$stagingDir = Join-Path $resolvedOutDir (".finvia-stage-$invocationGuid")
$publishedDir = Join-Path $resolvedOutDir $baseName

$stagedBackupPath = Join-Path $stagingDir "$baseName.dump"
$stagedEvidencePath = Join-Path $stagingDir "$baseName.evidence.json"
$stagedManifestPath = Join-Path $stagingDir "$baseName.manifest.json"

if (Test-Path -LiteralPath $publishedDir) {
    throw "Refusing to overwrite pre-existing publication directory '$publishedDir'."
}

# Keep the previously approved five-migration compatibility command. The new
# current profile and isolated historical profiles require an independent catalog.
$migrationCount = if ($ExpectedMigrationProfile -eq 0) { 5 } else { $ExpectedMigrationProfile }
$expectedMigrations = @((Get-FinviaM1MigrationIds)[0..($migrationCount - 1)])

$previousPgPassword = [Environment]::GetEnvironmentVariable('PGPASSWORD', 'Process')
$allocations = New-Object System.Collections.Generic.List[IntPtr]
$snapshotProc = $null
$snapshotCommitted = $false
$published = $false
$overallSw = [System.Diagnostics.Stopwatch]::StartNew()
$overallTimeoutMs = $OverallTimeoutSeconds * 1000

try {
    [Finvia.BackupNative.FsGuard]::NewRestrictedDirectoryExclusive($stagingDir)

    $secret = if ($AdminPassword -and $AdminPassword.Length -gt 0) {
        $AdminPassword
    } else {
        Read-Host -Prompt "Password for PostgreSQL user '$PgUser'" -AsSecureString
    }
    if (-not $secret -or $secret.Length -eq 0) {
        throw 'Empty PostgreSQL password.'
    }

    $ptr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
    $allocations.Add($ptr)
    $env:PGPASSWORD = [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr)

    # Start Job-Object-contained persistent psql snapshot-exporting transaction.
    $psqlExporterArgs = "-X -q -t -A -w -h $PgHost -p $PgPort -U $PgUser -d $databaseArgument -v ON_ERROR_STOP=1"
    $snapshotProc = [Finvia.BackupNative.JobContainedProcess]::Start($PsqlPath, $psqlExporterArgs)

    $exportCommands = @(
        "BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;",
        "SET LOCAL TimeZone = 'UTC';",
        "SET LOCAL client_encoding = 'UTF8';",
        "SET LOCAL default_transaction_read_only = on;"
    )
    if ($ExpectedIsolatedSystemIdentifier -cne '') {
        $exportCommands += Get-FinviaM1IdentitySql -SystemIdentifier $ExpectedIsolatedSystemIdentifier -Database $Database
    }
    $exportCommands += "SELECT current_database() || '|' || current_user || '|' || COALESCE(host(inet_server_addr()), '') || '|' || COALESCE(inet_server_port()::text, '') || '|' || (SELECT r.rolsuper::text FROM pg_roles r WHERE r.rolname = current_user) || '|' || (SELECT r.rolbypassrls::text FROM pg_roles r WHERE r.rolname = current_user) || '|' || pg_export_snapshot();"

    $snapshotProc.WriteStdinLine(($exportCommands -join "`n"))

    $exportBudgetMs = Get-RemainingBudgetMs -Stopwatch $overallSw -OverallTimeoutMs $overallTimeoutMs -PhaseMaxSeconds $SnapshotExportTimeoutSeconds
    $exportLine = $null
    try {
        while ($true) {
            $rem = Get-RemainingBudgetMs -Stopwatch $overallSw -OverallTimeoutMs $overallTimeoutMs -PhaseMaxSeconds $SnapshotExportTimeoutSeconds
            $line = $snapshotProc.ReadStdoutLine([Math]::Min($exportBudgetMs, $rem))
            if ($null -eq $line) {
                break
            }
            if ($line -match '\|') {
                $exportLine = $line.Trim()
                break
            }
        }
    }
    catch [System.TimeoutException] {
        $snapshotProc.TerminateAndVerify(3000)
        throw "Timed out waiting for PostgreSQL snapshot export."
    }

    if ([string]::IsNullOrWhiteSpace($exportLine)) {
        $errDetail = ''
        try { $errDetail = $snapshotProc.DrainStderrText(2000) } catch {}
        throw "PostgreSQL snapshot export failed: $errDetail"
    }

    $parts = $exportLine -split '\|'
    if ($parts.Count -ne 7) {
        throw "Unexpected snapshot export metadata format: '$exportLine'."
    }
    if ($parts[0] -cne $Database -or $parts[1] -cne $PgUser) {
        throw "Snapshot session identity mismatch: expected '${Database}/${PgUser}', got '$($parts[0])/$($parts[1])'."
    }
    if ($parts[2] -cne $PgHost -or [int]$parts[3] -ne $PgPort) {
        throw "Snapshot session endpoint mismatch: '$($parts[2]):$($parts[3])' (expected ${PgHost}:${PgPort})."
    }
    if ($parts[4] -cne 'true' -and $parts[4] -cne 't' -and $parts[5] -cne 'true' -and $parts[5] -cne 't') {
        throw "Snapshot session role '$PgUser' lacks rolsuper and rolbypassrls."
    }

    $snapshotId = $parts[6].Trim()
    if ($snapshotId -notmatch '^[0-9a-fA-F]+-[0-9a-fA-F]+-[0-9]+$') {
        throw "Invalid exported snapshot identifier '$snapshotId'."
    }

    if ($snapshotProc.HasExited) {
        throw "Snapshot-exporting transaction exited prematurely before dump and evidence collection."
    }

    # Consumer 1: Stream binary pg_dump stdout directly into FileMode.CreateNew FileStream inside Job Object.
    $dumpBudgetMs = Get-RemainingBudgetMs -Stopwatch $overallSw -OverallTimeoutMs $overallTimeoutMs -PhaseMaxSeconds $PgDumpTimeoutSeconds
    $backupCreatedAtUtc = [DateTimeOffset]::UtcNow.ToString('yyyyMMdd\THHmmss.ffffff\Z')
    $backupCreatedAtUtc = [DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.ffffffZ')

    $dumpProc = [Finvia.BackupNative.JobContainedProcess]::Start($PgDumpPath, "-h $PgHost -p $PgPort -U $PgUser -d $databaseArgument -Fc --snapshot=$snapshotId")
    try {
        $fs = [System.IO.File]::Open($stagedBackupPath, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        try {
            $dumpProc.CopyStdoutBinaryTo($fs, $dumpBudgetMs)
            $fs.Flush()
        }
        catch [System.TimeoutException] {
            $dumpProc.TerminateAndVerify(3000)
            throw "pg_dump --snapshot=$snapshotId timed out."
        }
        finally {
            $fs.Dispose()
        }

        $dumpStderr = ''
        try { $dumpStderr = $dumpProc.DrainStderrText(5000) } catch {}
        try {
            $dumpExit = $dumpProc.WaitForExit(5000)
        }
        catch [System.TimeoutException] {
            $dumpProc.TerminateAndVerify(3000)
            throw "pg_dump --snapshot=$snapshotId did not exit cleanly after stdout EOF."
        }
    }
    finally {
        $dumpProc.Dispose()
    }

    if ($dumpExit -ne 0 -or (Get-Item -LiteralPath $stagedBackupPath).Length -le 0) {
        throw "pg_dump --snapshot=$snapshotId failed (exit $dumpExit): $($dumpStderr.Trim())"
    }

    if ($snapshotProc.HasExited) {
        throw "Snapshot-exporting transaction exited before evidence collection could import snapshot '$snapshotId'."
    }

    # Consumer 2: Read-only evidence collection importing the exact same snapshot.
    $evBudgetMs = Get-RemainingBudgetMs -Stopwatch $overallSw -OverallTimeoutMs $overallTimeoutMs -PhaseMaxSeconds $EvidenceCollectionTimeoutSeconds
    $evTimeoutSec = [Math]::Max(1, [int][Math]::Ceiling($evBudgetMs / 1000.0))
    $evidence = Invoke-FinviaPostgresEvidenceCollection `
        -Database $Database `
        -OutputPath $stagedEvidencePath `
        -PgHost $PgHost `
        -PgPort $PgPort `
        -PgUser $PgUser `
        -PsqlPath $PsqlPath `
        -EvidenceOrigin 'BackupSnapshot' `
        -ExpectedDatabase $Database `
        -ExpectedServerAddr '127.0.0.1' `
        -ExpectedServerPort $PgPort `
        -ExpectedIsolatedSystemIdentifier $ExpectedIsolatedSystemIdentifier `
        -IsolatedTrustAnchor $IsolatedTrustAnchor `
        -ExpectedUser $PgUser `
        -ExpectedMigrations $expectedMigrations `
        -ExpectedMigrationProfile $ExpectedMigrationProfile `
        -ExpectedSchemaCatalogSha256 $ExpectedSchemaCatalogSha256 `
        -SnapshotId $snapshotId `
        -TimeoutSeconds $evTimeoutSec

    if ($snapshotProc.HasExited) {
        throw "Snapshot-exporting transaction terminated unexpectedly while consumers were active."
    }

    # Both consumers finished on the shared snapshot; commit and drain exporter within remaining budget.
    $commitBudgetMs = Get-RemainingBudgetMs -Stopwatch $overallSw -OverallTimeoutMs $overallTimeoutMs -PhaseMaxSeconds 10
    $snapshotProc.WriteStdinLine("COMMIT;")
    $snapshotProc.WriteStdinLine("\q")
    $snapshotProc.CloseStdin()
    $expOut = ''
    $expErr = ''
    $expExit = $snapshotProc.RunAndDrainText($commitBudgetMs, [ref]$expOut, [ref]$expErr)
    if ($expExit -ne 0) {
        throw "Snapshot-exporting psql process exited with code ${expExit}: $expErr"
    }
    $snapshotCommitted = $true

    # Manifest generation bounded by Job Object & monotonic overall deadline.
    $manGenBudgetMs = Get-RemainingBudgetMs -Stopwatch $overallSw -OverallTimeoutMs $overallTimeoutMs -PhaseMaxSeconds $ManifestTimeoutSeconds
    $psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $migArg = (@($evidence.migrations) -join ',')
    $newManCmdArgs = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$newManifestScriptPath`" " +
        "-Provider PostgreSql " +
        "-BackupPath `"$stagedBackupPath`" " +
        "-ManifestPath `"$stagedManifestPath`" " +
        "-DatabaseIdentity `"$Database`" " +
        "-EvidenceOrigin BackupSnapshot " +
        "-SnapshotId `"$snapshotId`" " +
        "-BackupCreatedAtUtc `"$backupCreatedAtUtc`" " +
        "-LogicalDataChecksum `"$($evidence.aggregateSha256)`" " +
        "-Migrations `"$migArg`" " +
        "-PgRestorePath `"$PgRestorePath`""

    $manGenProc = [Finvia.BackupNative.JobContainedProcess]::Start($psExe, $newManCmdArgs)
    try {
        $mgOut = ''
        $mgErr = ''
        try {
            $mgExit = $manGenProc.RunAndDrainText($manGenBudgetMs, [ref]$mgOut, [ref]$mgErr)
        }
        catch [System.TimeoutException] {
            throw "Manifest generation timed out."
        }
        if ($mgExit -ne 0 -or -not (Test-Path -LiteralPath $stagedManifestPath -PathType Leaf)) {
            throw "Manifest generation failed (exit $mgExit): $($mgErr.Trim()) $($mgOut.Trim())"
        }
    }
    finally {
        $manGenProc.Dispose()
    }

    # Manifest verification bounded by Job Object & monotonic overall deadline.
    $manVerBudgetMs = Get-RemainingBudgetMs -Stopwatch $overallSw -OverallTimeoutMs $overallTimeoutMs -PhaseMaxSeconds $ManifestTimeoutSeconds
    $verManCmdArgs = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$testManifestScriptPath`" " +
        "-BackupPath `"$stagedBackupPath`" " +
        "-ManifestPath `"$stagedManifestPath`" " +
        "-PgRestorePath `"$PgRestorePath`""

    $manVerProc = [Finvia.BackupNative.JobContainedProcess]::Start($psExe, $verManCmdArgs)
    try {
        $mvOut = ''
        $mvErr = ''
        try {
            $mvExit = $manVerProc.RunAndDrainText($manVerBudgetMs, [ref]$mvOut, [ref]$mvErr)
        }
        catch [System.TimeoutException] {
            throw "Manifest verification timed out."
        }
        if ($mvExit -ne 0) {
            throw "Manifest verification failed (exit $mvExit): $($mvErr.Trim()) $($mvOut.Trim())"
        }
    }
    finally {
        $manVerProc.Dispose()
    }

    # Verify exact three regular files inside staging (no unexpected files, subdirectories, or reparse points)
    # and compute all required SHA-256 hashes BEFORE publication, bounded by overall deadline.
    $null = Get-RemainingBudgetMs -Stopwatch $overallSw -OverallTimeoutMs $overallTimeoutMs -PhaseMaxSeconds 10
    [Finvia.BackupNative.FsGuard]::AssertExactRegularFilesInDirectory($stagingDir, @("$baseName.dump", "$baseName.evidence.json", "$baseName.manifest.json"))

    $backupSha256 = Get-FileSha256HexLocal -Path $stagedBackupPath
    $evidenceSha256 = Get-FileSha256HexLocal -Path $stagedEvidencePath
    $manifestFileSha256 = Get-FileSha256HexLocal -Path $stagedManifestPath

    # Check overall deadline before publication; verify destination does not exist, then rename staging directory atomically.
    $null = Get-RemainingBudgetMs -Stopwatch $overallSw -OverallTimeoutMs $overallTimeoutMs -PhaseMaxSeconds 10
    if (Test-Path -LiteralPath $publishedDir) {
        throw "Refusing to overwrite pre-existing publication directory '$publishedDir'."
    }

    [System.IO.Directory]::Move($stagingDir, $publishedDir)
    $published = $true
    if ($PostPublishDelayMs -gt 0) {
        Start-Sleep -Milliseconds $PostPublishDelayMs
    }

    # Enforce overall deadline immediately after Directory.Move and before emitting success.
    if (($overallTimeoutMs - [int]$overallSw.ElapsedMilliseconds) -le 0) {
        throw "Overall deadline expired after publication of '$publishedDir'; directory preserved for owner inspection."
    }

    $publishedBackupPath = Join-Path $publishedDir "$baseName.dump"
    $publishedEvidencePath = Join-Path $publishedDir "$baseName.evidence.json"
    $publishedManifestPath = Join-Path $publishedDir "$baseName.manifest.json"

    Write-Output ("POSTGRES_CONSISTENT_BACKUP_CREATED: db={0} snapshotId={1} publishedDir={2} backupPath={3} backupSha256={4} evidencePath={5} evidenceSha256={6} manifestPath={7} manifestSha256={8} aggregateSha256={9}" -f `
            $Database, $snapshotId, $publishedDir, $publishedBackupPath, $backupSha256, $publishedEvidencePath, $evidenceSha256, $publishedManifestPath, $manifestFileSha256, $evidence.aggregateSha256)
}
catch {
    if ($snapshotProc -and -not $snapshotProc.HasExited) {
        try {
            if (-not $snapshotCommitted) {
                $snapshotProc.WriteStdinLine("ROLLBACK;")
                $snapshotProc.WriteStdinLine("\q")
                $snapshotProc.CloseStdin()
                try {
                    $null = $snapshotProc.WaitForExit(2000)
                }
                catch {
                    $snapshotProc.TerminateAndVerify(3000)
                }
            }
            else {
                $snapshotProc.TerminateAndVerify(3000)
            }
        }
        catch {
            try { $snapshotProc.TerminateAndVerify(3000) } catch {}
        }
    }
    if (-not $published -and (Test-Path -LiteralPath $stagingDir)) {
        Write-Warning "INCOMPLETE_BACKUP_STAGING_PRESERVED: '$stagingDir' was preserved for owner inspection and NOT published."
    }
    throw
}
finally {
    if ($snapshotProc) {
        $snapshotProc.Dispose()
    }
    foreach ($p in $allocations) {
        if ($p -ne [IntPtr]::Zero) {
            [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($p)
        }
    }
    [Environment]::SetEnvironmentVariable('PGPASSWORD', $previousPgPassword, 'Process')
}
