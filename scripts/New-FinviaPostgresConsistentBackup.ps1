#requires -Version 5.1
<#
.SYNOPSIS
    Creates a consistent-point PostgreSQL backup, shared-snapshot logical evidence, and verified v2 manifest.

.DESCRIPTION
    SNAP-01..SNAP-04 compliant:
    - Bounded execution with finite timeouts for snapshot export, pg_dump, evidence collection,
      and overall orchestration deadline; concurrent stdout/stderr draining to prevent deadlocks;
      safe owned process-tree termination on timeout; rollback/close on every failure path.
    - Streams binary pg_dump stdout directly into a FileStream opened with FileMode.CreateNew
      inside an exclusive per-invocation restricted staging directory (Windows ACL inheritance
      disabled, FullControl granted only to current Windows user SID).
      Note: Windows user-SID ACLs isolate other Windows accounts, not another process running
      under the same Windows identity.
    - Publishes BackupSnapshot provenance and final artifacts only after BOTH consumers succeed
      against the same exported snapshot AND manifest generation + verification succeed.
    - Tracks created files explicitly; never overwrites pre-existing files and never recursively
      deletes caller-supplied directories or foreign files.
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

    [int]$OverallTimeoutSeconds = 300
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
foreach ($tVal in @($SnapshotExportTimeoutSeconds, $PgDumpTimeoutSeconds, $EvidenceCollectionTimeoutSeconds, $OverallTimeoutSeconds)) {
    if ($tVal -le 0) {
        throw "All timeout parameters must be positive integers."
    }
}

foreach ($exe in @($PsqlPath, $PgDumpPath, $PgRestorePath)) {
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
        throw "Required PostgreSQL tool not found at '$exe'."
    }
}

function Assert-RestrictedDirectoryAclLocal {
    param([Parameter(Mandatory)][string]$Path)

    Assert-NoReparsePoint -PathToCheck $Path
    $currentUserSid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User
    $actualAcl = [System.IO.Directory]::GetAccessControl($Path)
    if (-not $actualAcl.AreAccessRulesProtected) {
        throw "Staging directory '$Path' must disable ACL inheritance."
    }
    $rules = @($actualAcl.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier]))
    if ($rules.Count -eq 0) {
        throw "Staging directory '$Path' has no access rules."
    }
    foreach ($rule in $rules) {
        if ($rule.IsInherited) {
            throw "Staging directory '$Path' contains inherited ACL rule for '$($rule.IdentityReference)'."
        }
        if ($rule.IdentityReference -ne $currentUserSid) {
            throw "Staging directory '$Path' grants unexpected ACL access to '$($rule.IdentityReference)'."
        }
        if ($rule.AccessControlType -ne [System.Security.AccessControl.AccessControlType]::Allow) {
            throw "Staging directory '$Path' contains non-Allow ACL rule."
        }
    }
}

function New-RestrictedStagingDirectoryLocal {
    param([Parameter(Mandatory)][string]$Path)

    if (Test-Path -LiteralPath $Path) {
        throw "Staging directory '$Path' already exists."
    }
    [System.IO.Directory]::CreateDirectory($Path) | Out-Null
    Assert-NoReparsePoint -PathToCheck $Path

    $currentUserSid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl = [System.IO.Directory]::GetAccessControl($Path)
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($existingRule in @($acl.GetAccessRules($true, $false, [System.Security.Principal.SecurityIdentifier]))) {
        $acl.RemoveAccessRule($existingRule) | Out-Null
    }
    $rule = New-Object System.Security.AccessControl.FileSystemAccessRule(
        $currentUserSid,
        [System.Security.AccessControl.FileSystemRights]::FullControl,
        ([System.Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [System.Security.AccessControl.InheritanceFlags]::ObjectInherit),
        [System.Security.AccessControl.PropagationFlags]::None,
        [System.Security.AccessControl.AccessControlType]::Allow
    )
    $acl.SetAccessRule($rule)
    [System.IO.Directory]::SetAccessControl($Path, $acl)

    Assert-RestrictedDirectoryAclLocal -Path $Path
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

function Get-RemainingBudgetSeconds {
    param([Parameter(Mandatory)][DateTime]$DeadlineUtc, [Parameter(Mandatory)][int]$MaxSeconds)
    $remaining = [int][Math]::Floor(($DeadlineUtc - [DateTime]::UtcNow).TotalSeconds)
    if ($remaining -le 0) {
        throw "Overall shared-snapshot backup orchestration deadline exceeded."
    }
    return [Math]::Min($remaining, $MaxSeconds)
}

$resolvedOutDir = [System.IO.Path]::GetFullPath($OutputDirectory)
if (-not (Test-Path -LiteralPath $resolvedOutDir)) {
    New-Item -ItemType Directory -Path $resolvedOutDir -Force | Out-Null
}
Assert-NoReparsePoint -PathToCheck $resolvedOutDir

$invocationGuid = [Guid]::NewGuid().ToString('N')
$stamp = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ')
$baseName = "$Database-$stamp-$invocationGuid"

$stagingDir = Join-Path $resolvedOutDir (".finvia-stage-$invocationGuid")
$stagedBackupPath = Join-Path $stagingDir "$baseName.dump"
$stagedEvidencePath = Join-Path $stagingDir "$baseName.evidence.json"
$stagedManifestPath = Join-Path $stagingDir "$baseName.manifest.json"

$finalBackupPath = Join-Path $resolvedOutDir "$baseName.dump"
$finalEvidencePath = Join-Path $resolvedOutDir "$baseName.evidence.json"
$finalManifestPath = Join-Path $resolvedOutDir "$baseName.manifest.json"

foreach ($finalPath in @($finalBackupPath, $finalEvidencePath, $finalManifestPath)) {
    if (Test-Path -LiteralPath $finalPath) {
        throw "Refusing to overwrite pre-existing artifact '$finalPath'."
    }
}

$expectedCurrentM1Migrations = @(
    '20261130122056_InitialCreate',
    '20261130130343_AddAuditCheckpoint',
    '20261130134050_AddStatutoryParameterRangeChecks',
    '20261201131502_AddSessionFamilyId',
    '20261201134444_AddCommandIdempotencyRequestHash'
)

$previousPgPassword = [Environment]::GetEnvironmentVariable('PGPASSWORD', 'Process')
$allocations = New-Object System.Collections.Generic.List[IntPtr]
$createdStagedFiles = New-Object 'System.Collections.Generic.List[string]'
$publishedFiles = New-Object 'System.Collections.Generic.List[string]'
$stagingDirCreated = $false
$snapshotProc = $null
$snapshotStderrTask = $null
$snapshotCommitted = $false
$publishedAll = $false
$overallDeadline = [DateTime]::UtcNow.AddSeconds($OverallTimeoutSeconds)

try {
    New-RestrictedStagingDirectoryLocal -Path $stagingDir
    $stagingDirCreated = $true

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

    # Start persistent psql snapshot-exporting transaction with concurrent stderr draining.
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
    $snapshotStderrTask = $snapshotProc.StandardError.ReadToEndAsync()

    $exportCommands = @(
        "BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;",
        "SET LOCAL TimeZone = 'UTC';",
        "SET LOCAL client_encoding = 'UTF8';",
        "SET LOCAL default_transaction_read_only = on;",
        "SELECT current_database() || '|' || current_user || '|' || COALESCE(host(inet_server_addr()), '') || '|' || COALESCE(inet_server_port()::text, '') || '|' || (SELECT r.rolsuper::text FROM pg_roles r WHERE r.rolname = current_user) || '|' || (SELECT r.rolbypassrls::text FROM pg_roles r WHERE r.rolname = current_user) || '|' || pg_export_snapshot();"
    ) -join "`n"

    $snapshotProc.StandardInput.WriteLine($exportCommands)
    $snapshotProc.StandardInput.Flush()

    $exportBudgetSec = Get-RemainingBudgetSeconds -DeadlineUtc $overallDeadline -MaxSeconds $SnapshotExportTimeoutSeconds
    $exportDeadline = [DateTime]::UtcNow.AddSeconds($exportBudgetSec)
    $exportLine = $null
    while ([DateTime]::UtcNow -lt $exportDeadline) {
        $readTask = $snapshotProc.StandardOutput.ReadLineAsync()
        $remainingMs = [int][Math]::Max(50, ($exportDeadline - [DateTime]::UtcNow).TotalMilliseconds)
        if (-not $readTask.Wait($remainingMs)) {
            Stop-OwnedProcessTree -Process $snapshotProc
            throw "Timed out waiting for PostgreSQL snapshot export after ${exportBudgetSec}s."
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
        $errDetail = if ($snapshotStderrTask.Wait(2000)) { $snapshotStderrTask.Result } else { '' }
        throw "PostgreSQL snapshot export failed: $errDetail"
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

    # Consumer 1: Stream binary pg_dump stdout directly into FileMode.CreateNew FileStream with concurrent stderr draining.
    $dumpBudgetSec = Get-RemainingBudgetSeconds -DeadlineUtc $overallDeadline -MaxSeconds $PgDumpTimeoutSeconds
    $backupCreatedAtUtc = [DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.ffffffZ')

    $dumpPsi = New-Object System.Diagnostics.ProcessStartInfo
    $dumpPsi.FileName = $PgDumpPath
    $dumpPsi.Arguments = "-h $PgHost -p $PgPort -U $PgUser -d $Database -Fc --snapshot=$snapshotId"
    $dumpPsi.UseShellExecute = $false
    $dumpPsi.RedirectStandardOutput = $true
    $dumpPsi.RedirectStandardError = $true
    $dumpPsi.CreateNoWindow = $true

    $dumpProc = [System.Diagnostics.Process]::Start($dumpPsi)
    if (-not $dumpProc) {
        throw 'Failed to start pg_dump process.'
    }
    try {
        $dumpStderrTask = $dumpProc.StandardError.ReadToEndAsync()
        $fs = [System.IO.File]::Open($stagedBackupPath, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        $createdStagedFiles.Add($stagedBackupPath)
        try {
            $copyTask = $dumpProc.StandardOutput.BaseStream.CopyToAsync($fs)
            if (-not $copyTask.Wait($dumpBudgetSec * 1000)) {
                Stop-OwnedProcessTree -Process $dumpProc
                throw "pg_dump --snapshot=$snapshotId timed out after ${dumpBudgetSec}s."
            }
            $fs.Flush()
        }
        finally {
            $fs.Dispose()
        }

        if (-not $dumpProc.WaitForExit(5000)) {
            Stop-OwnedProcessTree -Process $dumpProc
            throw "pg_dump --snapshot=$snapshotId did not exit cleanly after stdout EOF."
        }
        [System.Threading.Tasks.Task]::WaitAll(@($dumpStderrTask), 5000) | Out-Null
        $dumpExit = $dumpProc.ExitCode
        $dumpStderr = $dumpStderrTask.Result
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
    $evBudgetSec = Get-RemainingBudgetSeconds -DeadlineUtc $overallDeadline -MaxSeconds $EvidenceCollectionTimeoutSeconds
    $createdStagedFiles.Add($stagedEvidencePath)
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
        -ExpectedServerPort 5432 `
        -ExpectedUser $PgUser `
        -ExpectedMigrations $expectedCurrentM1Migrations `
        -SnapshotId $snapshotId `
        -TimeoutSeconds $evBudgetSec

    if ($snapshotProc.HasExited) {
        throw "Snapshot-exporting transaction terminated unexpectedly while consumers were active."
    }

    # Both consumers finished on the shared snapshot; close the exporting transaction cleanly.
    $snapshotProc.StandardInput.WriteLine("COMMIT;")
    $snapshotProc.StandardInput.WriteLine("\q")
    $snapshotProc.StandardInput.Flush()
    $snapshotProc.StandardInput.Close()
    $stdoutDrainTask = $snapshotProc.StandardOutput.ReadToEndAsync()
    if (-not $snapshotProc.WaitForExit(10000)) {
        Stop-OwnedProcessTree -Process $snapshotProc
        throw 'Snapshot-exporting psql process did not exit cleanly after COMMIT.'
    }
    [System.Threading.Tasks.Task]::WaitAll(@($stdoutDrainTask, $snapshotStderrTask), 5000) | Out-Null
    if ($snapshotProc.ExitCode -ne 0) {
        throw "Snapshot-exporting psql process exited with code $($snapshotProc.ExitCode): $($snapshotStderrTask.Result)"
    }
    $snapshotCommitted = $true

    # Generate and verify v2 manifest inside staging before publishing.
    $createdStagedFiles.Add($stagedManifestPath)
    $newManifestArgs = @{
        Provider            = 'PostgreSql'
        BackupPath          = $stagedBackupPath
        ManifestPath        = $stagedManifestPath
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
    if ($newManExit -ne 0 -or -not (Test-Path -LiteralPath $stagedManifestPath -PathType Leaf)) {
        throw "Manifest generation failed (exit $newManExit)."
    }

    $verifyManifestArgs = @{
        BackupPath    = $stagedBackupPath
        ManifestPath  = $stagedManifestPath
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

    # Re-check final destination non-existence, then publish atomically.
    foreach ($finalPath in @($finalBackupPath, $finalEvidencePath, $finalManifestPath)) {
        if (Test-Path -LiteralPath $finalPath) {
            throw "Refusing to overwrite pre-existing artifact '$finalPath'."
        }
    }

    [System.IO.File]::Move($stagedBackupPath, $finalBackupPath)
    $publishedFiles.Add($finalBackupPath)
    [System.IO.File]::Move($stagedEvidencePath, $finalEvidencePath)
    $publishedFiles.Add($finalEvidencePath)
    [System.IO.File]::Move($stagedManifestPath, $finalManifestPath)
    $publishedFiles.Add($finalManifestPath)
    $publishedAll = $true

    $backupSha256 = Get-FileSha256HexLocal -Path $finalBackupPath
    $evidenceSha256 = Get-FileSha256HexLocal -Path $finalEvidencePath

    Write-Output ("POSTGRES_CONSISTENT_BACKUP_CREATED: db={0} snapshotId={1} backupPath={2} backupSha256={3} evidencePath={4} evidenceSha256={5} manifestPath={6} aggregateSha256={7}" -f `
            $Database, $snapshotId, $finalBackupPath, $backupSha256, $finalEvidencePath, $evidenceSha256, $finalManifestPath, $evidence.aggregateSha256)
}
catch {
    if ($snapshotProc -and -not $snapshotProc.HasExited) {
        try {
            if (-not $snapshotCommitted) {
                $snapshotProc.StandardInput.WriteLine("ROLLBACK;")
                $snapshotProc.StandardInput.WriteLine("\q")
                $snapshotProc.StandardInput.Flush()
                $snapshotProc.StandardInput.Close()
                if (-not $snapshotProc.WaitForExit(2000)) {
                    Stop-OwnedProcessTree -Process $snapshotProc
                }
            }
            else {
                Stop-OwnedProcessTree -Process $snapshotProc
            }
        }
        catch {
            Stop-OwnedProcessTree -Process $snapshotProc
        }
    }
    throw
}
finally {
    if ($snapshotProc) {
        $snapshotProc.Dispose()
    }
    if (-not $publishedAll) {
        foreach ($pub in $publishedFiles) {
            if (Test-Path -LiteralPath $pub) {
                Remove-Item -LiteralPath $pub -Force -ErrorAction SilentlyContinue
            }
        }
        foreach ($staged in $createdStagedFiles) {
            if (Test-Path -LiteralPath $staged) {
                Remove-Item -LiteralPath $staged -Force -ErrorAction SilentlyContinue
            }
        }
    }
    if ($stagingDirCreated -and (Test-Path -LiteralPath $stagingDir)) {
        try {
            # Non-recursive delete preserves any foreign files that might exist.
            [System.IO.Directory]::Delete($stagingDir, $false)
        }
        catch {
            # Leave directory intact if non-empty due to foreign files.
        }
    }
    foreach ($p in $allocations) {
        if ($p -ne [IntPtr]::Zero) {
            [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($p)
        }
    }
    [Environment]::SetEnvironmentVariable('PGPASSWORD', $previousPgPassword, 'Process')
}
