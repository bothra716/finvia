#requires -Version 5.1
<#
.SYNOPSIS
    Generates a deterministic, tamper-evident integrity manifest for a Finvia backup artifact.

.DESCRIPTION
    Windows PowerShell 5.1 compatible. Uses unambiguous length-prefixed canonical serialization
    (finvia-backup-manifest-v2), atomic FileMode.CreateNew manifest creation, reparse-point
    rejection, strict input validation, and mandatory structural archive validation
    (pg_restore --list for PostgreSQL; SQLite header + PRAGMA integrity_check/foreign_key_check).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BackupPath,

    [Parameter(Mandatory)]
    [ValidateSet('PostgreSql', 'Sqlite')]
    [string]$Provider,

    [Parameter(Mandatory)][string]$DatabaseIdentity,

    [Parameter(Mandatory)][string[]]$Migrations,

    [Parameter(Mandatory)][string]$LogicalDataChecksum,

    [Parameter(Mandatory)][string]$BackupCreatedAtUtc,

    [ValidateSet('BackupSnapshot', 'PreservedSourcePostHoc')]
    [string]$EvidenceOrigin = 'BackupSnapshot',

    [string]$ManifestPath = '',

    [string]$SnapshotId = '',

    [string]$PgRestorePath = 'C:\Program Files\PostgreSQL\18\bin\pg_restore.exe',

    [string]$SqliteAssemblyPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Assert-NoReparsePoint {
    param([Parameter(Mandatory)][string]$Path)

    $full = [System.IO.Path]::GetFullPath($Path)
    $current = $full
    while (-not [string]::IsNullOrWhiteSpace($current)) {
        if (Test-Path -LiteralPath $current) {
            $attrs = [System.IO.File]::GetAttributes($current)
            if (($attrs -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing reparse point / symbolic link at '$current'."
            }
        }
        $parent = Split-Path -Parent $current
        if ($parent -eq $current) { break }
        $current = $parent
    }
}

function Format-CanonicalToken {
    param([AllowEmptyString()][string]$Value)

    if ($null -eq $Value) { $Value = '' }
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($Value)
    return ("{0}:{1};" -f $bytes.Length, $Value)
}

function Get-CanonicalManifestHash {
    param([Parameter(Mandatory)][System.Collections.IDictionary]$Fields)

    $sb = New-Object System.Text.StringBuilder
    foreach ($key in @(
        'schemaVersion', 'provider', 'databaseIdentity', 'evidenceOrigin',
        'artifactFileName', 'artifactSizeBytes', 'artifactSha256',
        'archiveEntryCount', 'migrations', 'logicalDataChecksum',
        'backupCreatedAtUtc', 'manifestCreatedAtUtc'
    )) {
        [void]$sb.Append((Format-CanonicalToken -Value $key))
        if ($key -eq 'migrations') {
            $migList = @($Fields['migrations'])
            [void]$sb.Append((Format-CanonicalToken -Value ([string]$migList.Count)))
            foreach ($m in $migList) {
                [void]$sb.Append((Format-CanonicalToken -Value ([string]$m)))
            }
        }
        else {
            [void]$sb.Append((Format-CanonicalToken -Value ([string]$Fields[$key])))
        }
    }
    if ($Fields.Contains('snapshotId') -and -not [string]::IsNullOrWhiteSpace([string]$Fields['snapshotId'])) {
        [void]$sb.Append((Format-CanonicalToken -Value 'snapshotId'))
        [void]$sb.Append((Format-CanonicalToken -Value ([string]$Fields['snapshotId'])))
    }

    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $payloadBytes = [System.Text.Encoding]::UTF8.GetBytes($sb.ToString())
        return ([System.BitConverter]::ToString($sha.ComputeHash($payloadBytes)) -replace '-', '').ToUpperInvariant()
    }
    finally {
        $sha.Dispose()
    }
}

function Test-SqliteArtifactIntegrity {
    param(
        [Parameter(Mandatory)][string]$DbPath,
        [string]$AssemblyPath
    )

    $stream = [System.IO.File]::OpenRead($DbPath)
    try {
        $header = New-Object byte[] 16
        $read = $stream.Read($header, 0, 16)
        $magic = if ($read -eq 16) { [System.Text.Encoding]::ASCII.GetString($header, 0, 15) } else { '' }
        if ($read -ne 16 -or $magic -ne 'SQLite format 3' -or $header[15] -ne 0) {
            throw "SQLite archive '$DbPath' does not carry a valid SQLite format 3 header."
        }
    }
    finally {
        $stream.Dispose()
    }

    $sqliteCmd = Get-Command sqlite3.exe -ErrorAction SilentlyContinue
    if ($null -eq $sqliteCmd) {
        throw 'sqlite3.exe was not found on PATH to run PRAGMA integrity_check/foreign_key_check.'
    }

    $prevErr = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $integrityOut = & $sqliteCmd.Source -readonly $DbPath 'PRAGMA integrity_check;' 2>&1
        $rc1 = $LASTEXITCODE
        $fkOut = & $sqliteCmd.Source -readonly $DbPath 'PRAGMA foreign_key_check;' 2>&1
        $rc2 = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevErr
    }

    $integrityText = ($integrityOut | Out-String).Trim()
    if ($rc1 -ne 0 -or $integrityText -ne 'ok') {
        throw ("SQLite PRAGMA integrity_check failed: '{0}' (exit {1})." -f $integrityText, $rc1)
    }

    $fkText = ($fkOut | Out-String).Trim()
    if ($rc2 -ne 0 -or -not [string]::IsNullOrWhiteSpace($fkText)) {
        throw ("SQLite PRAGMA foreign_key_check failed: '{0}' (exit {1})." -f $fkText, $rc2)
    }
}

Assert-NoReparsePoint -Path $BackupPath
if (-not (Test-Path -LiteralPath $BackupPath -PathType Leaf)) {
    throw "Backup artifact not found at '$BackupPath'."
}

if ($DatabaseIdentity -notmatch '^[a-zA-Z0-9_-]{1,64}$') {
    throw "Invalid DatabaseIdentity '$DatabaseIdentity'."
}

if ($LogicalDataChecksum -notmatch '^[0-9A-Fa-f]{64}$') {
    throw "LogicalDataChecksum must be a 64-character hex SHA-256 digest."
}

$parsedBackupTs = [DateTimeOffset]::MinValue
$acceptedFormats = [string[]]@('yyyy-MM-ddTHH:mm:ssZ', 'yyyy-MM-ddTHH:mm:ss.ffffffZ', 'yyyy-MM-ddTHH:mm:ss.fffffffZ', 'o')
if (-not [DateTimeOffset]::TryParseExact(
        $BackupCreatedAtUtc,
        $acceptedFormats,
        [System.Globalization.CultureInfo]::InvariantCulture,
        [System.Globalization.DateTimeStyles]::AssumeUniversal,
        [ref]$parsedBackupTs)) {
    throw "BackupCreatedAtUtc '$BackupCreatedAtUtc' is not a valid UTC ISO-8601 timestamp."
}

$item = Get-Item -LiteralPath $BackupPath
if ($item.Length -le 0) {
    throw "Backup artifact '$BackupPath' is empty (0 bytes)."
}

if ([string]::IsNullOrWhiteSpace($ManifestPath)) {
    $ManifestPath = "$($item.FullName).manifest.json"
}

Assert-NoReparsePoint -Path $ManifestPath

$sortedMigrations = @($Migrations | ForEach-Object { $_ -split ',' } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.Trim() } | Sort-Object -Unique)
if ($sortedMigrations.Count -eq 0) {
    throw 'At least one migration identifier must be supplied.'
}

foreach ($mig in $sortedMigrations) {
    if ($mig -notmatch '^\d{14}_[A-Za-z0-9_]+$') {
        throw "Invalid migration identifier '$mig'."
    }
}

$artifactSha256 = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToUpperInvariant()
$archiveEntryCount = 0

if ($Provider -eq 'PostgreSql') {
    if (-not (Test-Path -LiteralPath $PgRestorePath -PathType Leaf)) {
        throw "pg_restore was not found at '$PgRestorePath'."
    }

    $prevErr = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $listOutput = & $PgRestorePath --list $item.FullName 2>&1
        $pgExit = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevErr
    }

    if ($pgExit -ne 0) {
        throw ("pg_restore --list rejected '{0}' (exit {1}): {2}" -f $item.FullName, $pgExit, ($listOutput -join ' '))
    }

    $entries = @($listOutput | Where-Object { $_ -match '^\d+;\s+\d+\s+\d+\s+' })
    if ($entries.Count -le 0) {
        throw "pg_restore --list found zero archive entries in '$($item.FullName)'."
    }
    $archiveEntryCount = $entries.Count
}
else {
    Test-SqliteArtifactIntegrity -DbPath $item.FullName -AssemblyPath $SqliteAssemblyPath
}

if ($Provider -eq 'PostgreSql' -and $EvidenceOrigin -ceq 'BackupSnapshot') {
    if ([string]::IsNullOrWhiteSpace($SnapshotId) -or ($SnapshotId -notmatch '^[0-9a-fA-F]+-[0-9a-fA-F]+-[0-9]+$')) {
        throw "PostgreSql BackupSnapshot manifest requires a valid exported -SnapshotId (got '$SnapshotId')."
    }
}
elseif (-not [string]::IsNullOrWhiteSpace($SnapshotId)) {
    throw "SnapshotId '$SnapshotId' is only permitted for PostgreSql BackupSnapshot manifests."
}

$manifestCreatedAtUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.ffffffZ', [System.Globalization.CultureInfo]::InvariantCulture)

$manifestObject = [ordered]@{
    schemaVersion        = 'finvia-backup-manifest-v2'
    provider             = $Provider
    databaseIdentity     = $DatabaseIdentity.Trim()
    evidenceOrigin       = $EvidenceOrigin
    artifactFileName     = $item.Name
    artifactSizeBytes    = [long]$item.Length
    artifactSha256       = $artifactSha256
    archiveEntryCount    = [int]$archiveEntryCount
    migrations           = $sortedMigrations
    logicalDataChecksum  = $LogicalDataChecksum.Trim().ToUpperInvariant()
    backupCreatedAtUtc   = $parsedBackupTs.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.ffffffZ', [System.Globalization.CultureInfo]::InvariantCulture)
    manifestCreatedAtUtc = $manifestCreatedAtUtc
}
if (-not [string]::IsNullOrWhiteSpace($SnapshotId)) {
    $manifestObject['snapshotId'] = $SnapshotId.Trim()
}

$manifestSha256 = Get-CanonicalManifestHash -Fields $manifestObject
$manifestObject['manifestSha256'] = $manifestSha256

$json = $manifestObject | ConvertTo-Json -Depth 4
$parentDir = Split-Path -Parent $ManifestPath
if (-not [string]::IsNullOrWhiteSpace($parentDir) -and -not (Test-Path -LiteralPath $parentDir)) {
    New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
}

# Atomic create-only write (eliminates TOCTOU overwrite race).
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
try {
    $fs = [System.IO.File]::Open($ManifestPath, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
    try {
        $writer = New-Object System.IO.StreamWriter($fs, $utf8NoBom)
        $writer.Write($json)
        $writer.Flush()
    }
    finally {
        $fs.Dispose()
    }
}
catch [System.IO.IOException] {
    throw "Refusing to overwrite existing manifest at '$ManifestPath': $($_.Exception.Message)"
}

Write-Output ("MANIFEST_CREATED: path={0} artifactSha256={1} manifestSha256={2}" -f $ManifestPath, $artifactSha256, $manifestSha256)
