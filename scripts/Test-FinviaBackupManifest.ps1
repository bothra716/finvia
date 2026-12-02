#requires -Version 5.1
<#
.SYNOPSIS
    Verifies a Finvia backup artifact and its v2 integrity manifest.

.DESCRIPTION
    Windows PowerShell 5.1 compatible. Strictly validates manifest schema, length-prefixed
    canonical manifestSha256, artifact size, artifact SHA-256, reparse-point safety, and
    structural integrity (pg_restore --list for PostgreSQL; SQLite header + PRAGMA integrity_check
    and foreign_key_check for SQLite).

    Note: Passing this script proves manifest integrity and archive catalogue/SQLite structure;
    full PostgreSQL archive payload restorability is established only by Test-FinviaPostgresRestore.ps1.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BackupPath,

    [Parameter(Mandatory)][string]$ManifestPath,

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
            throw "SQLite archive structure invalid: missing SQLite format 3 header in '$DbPath'."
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
Assert-NoReparsePoint -Path $ManifestPath

if (-not (Test-Path -LiteralPath $BackupPath -PathType Leaf)) {
    throw "Backup artifact not found at '$BackupPath'."
}

if (-not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
    throw "Backup manifest not found at '$ManifestPath'."
}

$rawJson = [System.IO.File]::ReadAllText($ManifestPath, [System.Text.Encoding]::UTF8)
if ([string]::IsNullOrWhiteSpace($rawJson)) {
    throw "Backup manifest '$ManifestPath' is empty."
}

$manifest = $rawJson | ConvertFrom-Json
if ($null -eq $manifest) {
    throw "Backup manifest '$ManifestPath' is not valid JSON."
}

if ([string]$manifest.schemaVersion -ne 'finvia-backup-manifest-v2') {
    throw "Unsupported manifest schemaVersion '$($manifest.schemaVersion)'."
}

if ([string]$manifest.provider -notin @('PostgreSql', 'Sqlite')) {
    throw "Unsupported provider '$($manifest.provider)' in manifest."
}

if ([string]$manifest.databaseIdentity -notmatch '^[a-zA-Z0-9_-]{1,64}$') {
    throw "Invalid databaseIdentity '$($manifest.databaseIdentity)' in manifest."
}

if ([string]$manifest.evidenceOrigin -notin @('BackupSnapshot', 'PreservedSourcePostHoc')) {
    throw "Invalid evidenceOrigin '$($manifest.evidenceOrigin)' in manifest."
}

if ([string]$manifest.artifactSha256 -notmatch '^[0-9A-Fa-f]{64}$') {
    throw 'Manifest artifactSha256 is not a valid 64-character SHA-256 hex digest.'
}

if ([string]$manifest.logicalDataChecksum -notmatch '^[0-9A-Fa-f]{64}$') {
    throw 'Manifest logicalDataChecksum is missing or invalid.'
}

if ([string]$manifest.manifestSha256 -notmatch '^[0-9A-Fa-f]{64}$') {
    throw 'Manifest manifestSha256 is not a valid 64-character SHA-256 hex digest.'
}

$migrations = @($manifest.migrations | ForEach-Object { [string]$_ } | Sort-Object -Unique)
if ($migrations.Count -eq 0) {
    throw 'Manifest contains no migration metadata.'
}

foreach ($mig in $migrations) {
    if ($mig -notmatch '^\d{14}_[A-Za-z0-9_]+$') {
        throw "Invalid migration identifier '$mig' in manifest."
    }
}

$hasSnapshotProp = $null -ne $manifest.PSObject.Properties['snapshotId']
$manifestSnapshotId = if ($hasSnapshotProp) { [string]$manifest.snapshotId } else { '' }
if ([string]$manifest.provider -ceq 'PostgreSql' -and [string]$manifest.evidenceOrigin -ceq 'BackupSnapshot') {
    if ([string]::IsNullOrWhiteSpace($manifestSnapshotId) -or ($manifestSnapshotId -notmatch '^[0-9a-fA-F]+-[0-9a-fA-F]+-[0-9]+$')) {
        throw "PostgreSql BackupSnapshot manifest requires a valid snapshotId (got '$manifestSnapshotId')."
    }
}
elseif (-not [string]::IsNullOrWhiteSpace($manifestSnapshotId)) {
    throw "Manifest snapshotId '$manifestSnapshotId' is only permitted for PostgreSql BackupSnapshot manifests."
}

$sb = New-Object System.Text.StringBuilder
foreach ($key in @(
    'schemaVersion', 'provider', 'databaseIdentity', 'evidenceOrigin',
    'artifactFileName', 'artifactSizeBytes', 'artifactSha256',
    'archiveEntryCount', 'migrations', 'logicalDataChecksum',
    'backupCreatedAtUtc', 'manifestCreatedAtUtc'
)) {
    [void]$sb.Append((Format-CanonicalToken -Value $key))
    if ($key -eq 'migrations') {
        [void]$sb.Append((Format-CanonicalToken -Value ([string]$migrations.Count)))
        foreach ($m in $migrations) {
            [void]$sb.Append((Format-CanonicalToken -Value $m))
        }
    }
    elseif ($key -in @('artifactSha256', 'logicalDataChecksum')) {
        [void]$sb.Append((Format-CanonicalToken -Value ([string]$manifest.$key).ToUpperInvariant()))
    }
    else {
        [void]$sb.Append((Format-CanonicalToken -Value ([string]$manifest.$key)))
    }
}
if (-not [string]::IsNullOrWhiteSpace($manifestSnapshotId)) {
    [void]$sb.Append((Format-CanonicalToken -Value 'snapshotId'))
    [void]$sb.Append((Format-CanonicalToken -Value $manifestSnapshotId))
}

$sha = [System.Security.Cryptography.SHA256]::Create()
try {
    $payloadBytes = [System.Text.Encoding]::UTF8.GetBytes($sb.ToString())
    $computedManifestHash = ([System.BitConverter]::ToString($sha.ComputeHash($payloadBytes)) -replace '-', '').ToUpperInvariant()
}
finally {
    $sha.Dispose()
}

if ($computedManifestHash -ne ([string]$manifest.manifestSha256).ToUpperInvariant()) {
    throw ("Manifest integrity check failed: expected manifestSha256={0}, computed={1}." -f $manifest.manifestSha256, $computedManifestHash)
}

$item = Get-Item -LiteralPath $BackupPath
if ($item.Length -le 0) {
    throw "Backup artifact '$BackupPath' is empty (0 bytes)."
}

if ([long]$item.Length -ne [long]$manifest.artifactSizeBytes) {
    throw ("Artifact size mismatch: manifest={0} bytes, actual={1} bytes." -f $manifest.artifactSizeBytes, $item.Length)
}

$actualArtifactHash = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToUpperInvariant()
if ($actualArtifactHash -ne ([string]$manifest.artifactSha256).ToUpperInvariant()) {
    throw ("Artifact SHA-256 mismatch: manifest={0}, actual={1}." -f $manifest.artifactSha256, $actualArtifactHash)
}

$provider = [string]$manifest.provider
if ($provider -eq 'PostgreSql') {
    if (-not (Test-Path -LiteralPath $PgRestorePath -PathType Leaf)) {
        throw "pg_restore was not found at '$PgRestorePath'. Cannot validate PostgreSQL archive structure."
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
        throw ("PostgreSQL archive structure invalid (pg_restore --list exit {0}): {1}" -f $pgExit, ($listOutput -join ' '))
    }

    $entries = @($listOutput | Where-Object { $_ -match '^\d+;\s+\d+\s+\d+\s+' })
    if ($entries.Count -le 0) {
        throw 'PostgreSQL archive contains zero restorable entries.'
    }

    if ([int]$manifest.archiveEntryCount -le 0 -or $entries.Count -ne [int]$manifest.archiveEntryCount) {
        throw ("Archive entry count mismatch: manifest={0}, actual={1}." -f $manifest.archiveEntryCount, $entries.Count)
    }
}
else {
    Test-SqliteArtifactIntegrity -DbPath $item.FullName -AssemblyPath $SqliteAssemblyPath
}

$verifiedAtUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.ffffffZ', [System.Globalization.CultureInfo]::InvariantCulture)
Write-Output ("MANIFEST_VERIFIED: provider={0} db={1} origin={2} size={3} sha256={4} verifiedAtUtc={5}" -f $provider, $manifest.databaseIdentity, $manifest.evidenceOrigin, $item.Length, $actualArtifactHash, $verifiedAtUtc)
