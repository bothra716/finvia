#requires -Version 5.1
<#
.SYNOPSIS
    Verifies a Finvia backup artifact and its integrity manifest.

.DESCRIPTION
    Windows PowerShell 5.1 compatible. Verifies deterministic manifestSha256,
    artifact byte size, artifact SHA-256, AND structural archive validity
    (pg_restore --list for PostgreSQL; SQLite format 3 header for SQLite).
    A checksum match alone never marks a corrupt archive as valid.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BackupPath,

    [Parameter(Mandatory)][string]$ManifestPath,

    [string]$PgRestorePath = 'C:\Program Files\PostgreSQL\18\bin\pg_restore.exe',

    [switch]$SkipPgRestoreCheck
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $BackupPath -PathType Leaf)) {
    throw "Backup artifact not found at '$BackupPath'."
}

if (-not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
    throw "Backup manifest not found at '$ManifestPath'."
}

$rawJson = Get-Content -LiteralPath $ManifestPath -Raw
if ([string]::IsNullOrWhiteSpace($rawJson)) {
    throw "Backup manifest '$ManifestPath' is empty."
}

$manifest = $rawJson | ConvertFrom-Json
if ($null -eq $manifest) {
    throw "Backup manifest '$ManifestPath' is not valid JSON."
}

if ([string]$manifest.schemaVersion -ne 'finvia-backup-manifest-v1') {
    throw "Unsupported manifest schemaVersion '$($manifest.schemaVersion)'."
}

$migrations = @($manifest.migrations | ForEach-Object { [string]$_ } | Sort-Object -Unique)
if ($migrations.Count -eq 0) {
    throw 'Manifest contains no migration metadata.'
}

$logicalChecksum = if ($null -eq $manifest.logicalDataChecksum) { '' } else { [string]$manifest.logicalDataChecksum }

$canonicalPayload = [string]::Join('|', @(
    [string]$manifest.schemaVersion,
    [string]$manifest.provider,
    [string]$manifest.databaseIdentity,
    [string]$manifest.artifactFileName,
    [string]$manifest.artifactSizeBytes,
    ([string]$manifest.artifactSha256).ToUpperInvariant(),
    [string]$manifest.archiveEntryCount,
    ($migrations -join ','),
    $logicalChecksum.ToUpperInvariant(),
    [string]$manifest.createdAtUtc
))

$sha = [System.Security.Cryptography.SHA256]::Create()
try {
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($canonicalPayload)
    $computedManifestHash = ([System.BitConverter]::ToString($sha.ComputeHash($bytes)) -replace '-', '').ToUpperInvariant()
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
    if (-not $SkipPgRestoreCheck) {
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

        if ([int]$manifest.archiveEntryCount -gt 0 -and $entries.Count -ne [int]$manifest.archiveEntryCount) {
            throw ("Archive entry count mismatch: manifest={0}, actual={1}." -f $manifest.archiveEntryCount, $entries.Count)
        }
    }
}
elseif ($provider -eq 'Sqlite') {
    $stream = [System.IO.File]::OpenRead($item.FullName)
    try {
        $header = New-Object byte[] 16
        $read = $stream.Read($header, 0, 16)
        $magic = if ($read -eq 16) { [System.Text.Encoding]::ASCII.GetString($header, 0, 15) } else { '' }
        if ($read -ne 16 -or $magic -ne 'SQLite format 3' -or $header[15] -ne 0) {
            throw "SQLite archive structure invalid: missing SQLite format 3 header in '$($item.FullName)'."
        }
    }
    finally {
        $stream.Dispose()
    }
}
else {
    throw "Unsupported provider '$provider' in manifest."
}

Write-Output ("MANIFEST_VERIFIED: provider={0} db={1} size={2} sha256={3}" -f $provider, $manifest.databaseIdentity, $item.Length, $actualArtifactHash)
