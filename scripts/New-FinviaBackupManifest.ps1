#requires -Version 5.1
<#
.SYNOPSIS
    Generates a deterministic integrity manifest for a Finvia backup artifact.

.DESCRIPTION
    Windows PowerShell 5.1 compatible. Computes artifact SHA-256, byte length,
    UTC timestamp provenance, migration metadata, optional logical data checksum,
    and (for PostgreSQL) validates archive structure via pg_restore --list before
    writing a tamper-evident manifest with a deterministic manifestSha256.
    Refuses to overwrite an existing manifest file.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BackupPath,

    [Parameter(Mandatory)]
    [ValidateSet('PostgreSql', 'Sqlite')]
    [string]$Provider,

    [Parameter(Mandatory)][string]$DatabaseIdentity,

    [Parameter(Mandatory)][string[]]$Migrations,

    [string]$ManifestPath = '',

    [string]$LogicalDataChecksum = '',

    [string]$PgRestorePath = 'C:\Program Files\PostgreSQL\18\bin\pg_restore.exe',

    [switch]$SkipArchiveValidation
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $BackupPath -PathType Leaf)) {
    throw "Backup artifact not found at '$BackupPath'."
}

$item = Get-Item -LiteralPath $BackupPath
if ($item.Length -le 0) {
    throw "Backup artifact '$BackupPath' is empty (0 bytes)."
}

if ([string]::IsNullOrWhiteSpace($ManifestPath)) {
    $ManifestPath = "$($item.FullName).manifest.json"
}

if (Test-Path -LiteralPath $ManifestPath) {
    throw "Refusing to overwrite existing manifest at '$ManifestPath'."
}

$sortedMigrations = @($Migrations | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Sort-Object -Unique)
if ($sortedMigrations.Count -eq 0) {
    throw 'At least one migration identifier must be supplied.'
}

$artifactSha256 = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToUpperInvariant()
$archiveEntryCount = 0

if ($Provider -eq 'PostgreSql') {
    if (-not $SkipArchiveValidation) {
        if (-not (Test-Path -LiteralPath $PgRestorePath -PathType Leaf)) {
            throw "pg_restore was not found at '$PgRestorePath'. Pass -PgRestorePath or -SkipArchiveValidation explicitly."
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
}
else {
    $stream = [System.IO.File]::OpenRead($item.FullName)
    try {
        $header = New-Object byte[] 16
        $read = $stream.Read($header, 0, 16)
        $magic = if ($read -eq 16) { [System.Text.Encoding]::ASCII.GetString($header, 0, 15) } else { '' }
        if ($read -ne 16 -or $magic -ne 'SQLite format 3' -or $header[15] -ne 0) {
            throw "SQLite backup '$($item.FullName)' does not carry a valid SQLite format 3 header."
        }
    }
    finally {
        $stream.Dispose()
    }
}

$createdAtUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.ffffffZ', [System.Globalization.CultureInfo]::InvariantCulture)
$normalizedLogical = if ([string]::IsNullOrWhiteSpace($LogicalDataChecksum)) { '' } else { $LogicalDataChecksum.Trim().ToUpperInvariant() }

$canonicalPayload = [string]::Join('|', @(
    'finvia-backup-manifest-v1',
    $Provider,
    $DatabaseIdentity.Trim(),
    $item.Name,
    [string]$item.Length,
    $artifactSha256,
    [string]$archiveEntryCount,
    ($sortedMigrations -join ','),
    $normalizedLogical,
    $createdAtUtc
))

$sha = [System.Security.Cryptography.SHA256]::Create()
try {
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($canonicalPayload)
    $manifestSha256 = ([System.BitConverter]::ToString($sha.ComputeHash($bytes)) -replace '-', '').ToUpperInvariant()
}
finally {
    $sha.Dispose()
}

$manifestObject = [ordered]@{
    schemaVersion       = 'finvia-backup-manifest-v1'
    provider            = $Provider
    databaseIdentity    = $DatabaseIdentity.Trim()
    artifactFileName    = $item.Name
    artifactSizeBytes   = [long]$item.Length
    artifactSha256      = $artifactSha256
    archiveEntryCount   = [int]$archiveEntryCount
    migrations          = $sortedMigrations
    logicalDataChecksum = $normalizedLogical
    createdAtUtc        = $createdAtUtc
    manifestSha256      = $manifestSha256
}

$json = $manifestObject | ConvertTo-Json -Depth 4
$parentDir = Split-Path -Parent $ManifestPath
if (-not [string]::IsNullOrWhiteSpace($parentDir) -and -not (Test-Path -LiteralPath $parentDir)) {
    New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
}

[System.IO.File]::WriteAllText($ManifestPath, $json, (New-Object System.Text.UTF8Encoding($false)))
Write-Output ("MANIFEST_CREATED: path={0} artifactSha256={1} manifestSha256={2}" -f $ManifestPath, $artifactSha256, $manifestSha256)
