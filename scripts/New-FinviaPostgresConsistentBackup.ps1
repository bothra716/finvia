#requires -Version 5.1
<#
.SYNOPSIS
    Creates a consistent-point PostgreSQL backup, shared-snapshot logical evidence, and verified v2 manifest.

.DESCRIPTION
    Opens a single REPEATABLE READ READ ONLY snapshot-exporting transaction on 127.0.0.1:5432,
    exports its PostgreSQL snapshot via pg_export_snapshot(), and keeps that transaction alive
    while BOTH consumers execute against the identical snapshot:
      1. pg_dump -Fc --snapshot=<id>
      2. Get-FinviaPostgresBackupEvidence.ps1 (SET TRANSACTION SNAPSHOT '<id>')

    Enforces:
    - Pinned 127.0.0.1:5432 server endpoint, database identity, and rolsuper/rolbypassrls privileges
    - Exact 5-migration current M1 schema profile
    - Unique, create-only artifact paths (no overwrite of existing backups, evidence, or manifests)
    - BackupSnapshot provenance only after shared-snapshot dump and evidence collection succeed
    - Independent SHA-256 recording and v2 manifest generation + verification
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

    [int]$SnapshotExportTimeoutSeconds = 30
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$evidenceScriptPath = Join-Path $PSScriptRoot 'Get-FinviaPostgresBackupEvidence.ps1'
$newManifestScriptPath = Join-Path $PSScriptRoot 'New-FinviaBackupManifest.ps1'
$testManifestScriptPath = Join-Path $PSScriptRoot 'Test-FinviaBackupManifest.ps1'

foreach ($scriptFile in @($evidenceScriptPath, $newManifestScriptPath, $testManifestScriptPath)) {
    if (-not (Test-Path -LiteralPath $scriptFile -PathType Leaf)) {
        throw "Missing required helper script at '$scriptFile'."
    }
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

if ($PgHost -ne '127.0.0.1' -or $PgPort -ne 5432) {
    throw "PostgreSQL host and port must be pinned to 127.0.0.1:5432 (got ${PgHost}:${PgPort})."
}
if ($Database -notmatch '^[a-zA-Z0-9_]+$') {
    throw "Invalid PostgreSQL database identifier '$Database'."
}
if ($PgUser -notmatch '^[a-zA-Z0-9_]+$') {
    throw "Invalid PostgreSQL user identifier '$PgUser'."
}

foreach ($exe in @($PsqlPath, $PgDumpPath, $PgRestorePath)) {
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
        throw "Required PostgreSQL tool not found at '$exe'."
    }
}

$resolvedOutDir = [System.IO.Path]::GetFullPath($OutputDirectory)
if (-not (Test-Path -LiteralPath $resolvedOutDir)) {
    New-Item -ItemType Directory -Path $resolvedOutDir -Force | Out-Null
}
Assert-NoReparsePoint -PathToCheck $resolvedOutDir

$stamp = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ')
$uniqueSuffix = [Guid]::NewGuid().ToString('N').Substring(0, 8)
$baseName = "$Database-$stamp-$uniqueSuffix"
$backupPath = Join-Path $resolvedOutDir "$baseName.dump"
$evidencePath = Join-Path $resolvedOutDir "$baseName.evidence.json"
$manifestPath = Join-Path $resolvedOutDir "$baseName.manifest.json"

foreach ($artifact in @($backupPath, $evidencePath, $manifestPath)) {
    if (Test-Path -LiteralPath $artifact) {
        throw "Refusing to overwrite existing artifact '$artifact'."
    }
}

$expectedCurrentM1Migrations = @(
    '20261130122056_InitialCreate',
    '20261130130343_AddAuditCheckpoint',
    '20261130134050_AddStatutoryParameterRangeChecks',
    '20261201131502_AddSessionFamilyId',
    '20261201134444_AddCommandIdempotencyRequestHash'
)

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

$previousPgPassword = [Environment]::GetEnvironmentVariable('PGPASSWORD', 'Process')
$allocations = New-Object System.Collections.Generic.List[IntPtr]
$snapshotProc = $null
$snapshotCommitted = $false

try {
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

    # Start a persistent psql session that exports a REPEATABLE READ READ ONLY snapshot
    # and stays open until both pg_dump and evidence collection complete.
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $PsqlPath
    $psi.Arguments = "-X -q -t -A -w -h $PgHost -p $PgPort -U $PgUser -d $Database -v ON_ERROR_STOP=1"
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true

    $snapshotProc = [System.Diagnostics.Process]::Start($psi)
    if (-not $snapshotProc) {
        throw 'Failed to start PostgreSQL snapshot-exporting psql process.'
    }

    $exportCommands = @(
        "BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;",
        "SET LOCAL TimeZone = 'UTC';",
        "SET LOCAL client_encoding = 'UTF8';",
        "SET LOCAL default_transaction_read_only = on;",
        "SELECT current_database() || '|' || current_user || '|' || COALESCE(host(inet_server_addr()), '') || '|' || COALESCE(inet_server_port()::text, '') || '|' || (SELECT r.rolsuper::text FROM pg_roles r WHERE r.rolname = current_user) || '|' || (SELECT r.rolbypassrls::text FROM pg_roles r WHERE r.rolname = current_user) || '|' || pg_export_snapshot();"
    ) -join "`n"

    $snapshotProc.StandardInput.WriteLine($exportCommands)
    $snapshotProc.StandardInput.Flush()

    $exportLine = $null
    $deadline = [DateTime]::UtcNow.AddSeconds($SnapshotExportTimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        $readTask = $snapshotProc.StandardOutput.ReadLineAsync()
        $remainingMs = [int][Math]::Max(100, ($deadline - [DateTime]::UtcNow).TotalMilliseconds)
        if (-not $readTask.Wait($remainingMs)) {
            throw "Timed out waiting for PostgreSQL snapshot export after ${SnapshotExportTimeoutSeconds}s."
        }
        $line = $readTask.Result
        if ($null -eq $line) {
            break
        }
        if ($line -match '\|') {
            $exportLine = $line.Trim()
            break
        }
    }

    if ([string]::IsNullOrWhiteSpace($exportLine)) {
        $errOut = $snapshotProc.StandardError.ReadToEnd()
        throw "PostgreSQL snapshot export failed: $errOut"
    }

    $parts = $exportLine -split '\|'
    if ($parts.Count -ne 7) {
        throw "Unexpected snapshot export metadata format: '$exportLine'."
    }
    if ($parts[0] -cne $Database -or $parts[1] -cne $PgUser) {
        throw "Snapshot session identity mismatch: expected '${Database}/${PgUser}', got '$($parts[0])/$($parts[1])'."
    }
    if ($parts[2] -cne '127.0.0.1' -or [int]$parts[3] -ne 5432) {
        throw "Snapshot session endpoint mismatch: '$($parts[2]):$($parts[3])' (expected 127.0.0.1:5432)."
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

    # Consumer 1: pg_dump --snapshot=<id> into unique create-only path.
    $backupCreatedAtUtc = [DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.ffffffZ')
    $prevErr = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $dumpOut = & $PgDumpPath -h $PgHost -p $PgPort -U $PgUser -d $Database -Fc "--snapshot=$snapshotId" -f $backupPath 2>&1
        $dumpExit = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevErr
    }
    if ($dumpExit -ne 0 -or -not (Test-Path -LiteralPath $backupPath -PathType Leaf) -or (Get-Item -LiteralPath $backupPath).Length -le 0) {
        if (Test-Path -LiteralPath $backupPath) {
            Remove-Item -LiteralPath $backupPath -Force -ErrorAction SilentlyContinue
        }
        throw "pg_dump --snapshot=$snapshotId failed (exit $dumpExit): $($dumpOut -join ' ')"
    }

    if ($snapshotProc.HasExited) {
        throw "Snapshot-exporting transaction exited before evidence collection could import snapshot '$snapshotId'."
    }

    # Consumer 2: read-only evidence collection importing the exact same snapshot.
    $evidence = Invoke-FinviaPostgresEvidenceCollection `
        -Database $Database `
        -OutputPath $evidencePath `
        -PgHost $PgHost `
        -PgPort $PgPort `
        -PgUser $PgUser `
        -PsqlPath $PsqlPath `
        -EvidenceOrigin 'BackupSnapshot' `
        -ExpectedDatabase $Database `
        -ExpectedServerAddr '127.0.0.1' `
        -ExpectedServerPort 5432 `
        -ExpectedUser $PgUser `
        -ExpectedMigrations $expectedCurrentM1Migrations `
        -SnapshotId $snapshotId

    if ($snapshotProc.HasExited) {
        throw "Snapshot-exporting transaction terminated unexpectedly while consumers were active."
    }

    # Both consumers finished on the shared snapshot; close the exporting transaction cleanly.
    $snapshotProc.StandardInput.WriteLine("COMMIT;")
    $snapshotProc.StandardInput.WriteLine("\q")
    $snapshotProc.StandardInput.Flush()
    $snapshotProc.StandardInput.Close()
    if (-not $snapshotProc.WaitForExit(10000)) {
        throw 'Snapshot-exporting psql process did not exit cleanly after COMMIT.'
    }
    if ($snapshotProc.ExitCode -ne 0) {
        $errOut = $snapshotProc.StandardError.ReadToEnd()
        throw "Snapshot-exporting psql process exited with code $($snapshotProc.ExitCode): $errOut"
    }
    $snapshotCommitted = $true

    $backupSha256 = Get-FileSha256HexLocal -Path $backupPath
    $evidenceSha256 = Get-FileSha256HexLocal -Path $evidencePath

    # Generate and verify v2 manifest with BackupSnapshot provenance.
    $newManifestArgs = @{
        Provider            = 'PostgreSql'
        BackupPath          = $backupPath
        ManifestPath        = $manifestPath
        DatabaseIdentity    = $Database
        EvidenceOrigin      = 'BackupSnapshot'
        BackupCreatedAtUtc  = $backupCreatedAtUtc
        LogicalDataChecksum = $evidence.aggregateSha256
        Migrations          = @($evidence.migrations)
        PgRestorePath       = $PgRestorePath
    }
    $prevErr = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $newManifestScriptPath @newManifestArgs | Out-Null
        $newManExit = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevErr
    }
    if ($newManExit -ne 0 -or -not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
        throw "Manifest generation failed (exit $newManExit)."
    }

    $verifyManifestArgs = @{
        BackupPath    = $backupPath
        ManifestPath  = $manifestPath
        PgRestorePath = $PgRestorePath
    }
    $prevErr = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $testManifestScriptPath @verifyManifestArgs | Out-Null
        $verManExit = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevErr
    }
    if ($verManExit -ne 0) {
        throw "Manifest verification failed (exit $verManExit)."
    }

    Write-Output ("POSTGRES_CONSISTENT_BACKUP_CREATED: db={0} snapshotId={1} backupPath={2} backupSha256={3} evidencePath={4} evidenceSha256={5} manifestPath={6} aggregateSha256={7}" -f `
            $Database, $snapshotId, $backupPath, $backupSha256, $evidencePath, $evidenceSha256, $manifestPath, $evidence.aggregateSha256)
}
catch {
    if ($snapshotProc -and -not $snapshotProc.HasExited) {
        try { $snapshotProc.Kill() } catch {}
    }
    if (-not $snapshotCommitted) {
        foreach ($partial in @($backupPath, $evidencePath, $manifestPath)) {
            if (Test-Path -LiteralPath $partial) {
                Remove-Item -LiteralPath $partial -Force -ErrorAction SilentlyContinue
            }
        }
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
