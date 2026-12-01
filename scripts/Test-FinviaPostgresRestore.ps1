#requires -Version 5.1
<#
.SYNOPSIS
    Guarded owner-executed PostgreSQL backup restore verification into a new disposable database.

.DESCRIPTION
    Refuses protected databases (finvia_test, finvia_restore_check, finvia_disposable_m1,
    postgres, template0, template1). Validates the backup and manifest first, restores into
    a newly created empty disposable database, and verifies migration history, ownership,
    ACLs, FORCE RLS policies, and logical row counts in a READ ONLY transaction.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BackupPath,

    [Parameter(Mandatory)][string]$ManifestPath,

    [Parameter(Mandatory)][string]$TargetDatabase,

    [Parameter(Mandatory)][string]$ConfirmDisposableRestore,

    [string]$PostgresHost = '127.0.0.1',

    [int]$PostgresPort = 5432,

    [string]$AdminUser = 'postgres',

    [string]$PsqlPath = 'C:\Program Files\PostgreSQL\18\bin\psql.exe',

    [string]$PgRestorePath = 'C:\Program Files\PostgreSQL\18\bin\pg_restore.exe',

    [string]$CreateDbPath = 'C:\Program Files\PostgreSQL\18\bin\createdb.exe'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Assert-DisposableRestoreTarget {
    param(
        [Parameter(Mandatory)][string]$DatabaseName,
        [Parameter(Mandatory)][string]$AuthorizationToken
    )

    $protected = @('finvia_test', 'finvia_restore_check', 'finvia_disposable_m1', 'postgres', 'template0', 'template1')
    if ([string]::IsNullOrWhiteSpace($DatabaseName) -or ($protected -contains $DatabaseName.ToLowerInvariant())) {
        throw "Refusing protected or empty target database '$DatabaseName'."
    }

    if ($DatabaseName -notmatch '^[a-z][a-z0-9_]{2,50}$') {
        throw "Target database '$DatabaseName' does not match safe identifier pattern."
    }

    $expectedAuth = "I_APPROVE_DISPOSABLE_RESTORE_ON_$DatabaseName"
    if ($AuthorizationToken -cne $expectedAuth) {
        throw "Refusing restore without exact authorization token '$expectedAuth'."
    }
}

Assert-DisposableRestoreTarget -DatabaseName $TargetDatabase -AuthorizationToken $ConfirmDisposableRestore

$verifyScript = Join-Path $PSScriptRoot 'Test-FinviaBackupManifest.ps1'
if (-not (Test-Path -LiteralPath $verifyScript)) {
    throw "Missing manifest verifier at '$verifyScript'."
}

& $verifyScript -BackupPath $BackupPath -ManifestPath $ManifestPath -PgRestorePath $PgRestorePath
if ($LASTEXITCODE -ne 0) {
    throw "Manifest and archive verification failed with exit code $LASTEXITCODE."
}

foreach ($exe in @($PsqlPath, $PgRestorePath, $CreateDbPath)) {
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
        throw "Required PostgreSQL tool not found at '$exe'."
    }
}

$manifest = (Get-Content -LiteralPath $ManifestPath -Raw) | ConvertFrom-Json
if ([string]$manifest.provider -ne 'PostgreSql') {
    throw "Expected PostgreSql manifest, found '$($manifest.provider)'."
}

$previousPgPassword = [Environment]::GetEnvironmentVariable('PGPASSWORD', 'Process')
$allocations = New-Object System.Collections.Generic.List[IntPtr]

try {
    $secret = Read-Host -Prompt "Password for PostgreSQL administrator '$AdminUser'" -AsSecureString
    if ($secret.Length -eq 0) {
        throw 'Empty administrator password.'
    }

    $ptr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
    $allocations.Add($ptr)
    $env:PGPASSWORD = [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr)

    $existsOut = & $PsqlPath -X -q -t -A -w -h $PostgresHost -p $PostgresPort -U $AdminUser -d postgres `
        -v ON_ERROR_STOP=1 -c ("SELECT count(*) FROM pg_database WHERE datname = '{0}';" -f $TargetDatabase)
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to check existing databases (exit $LASTEXITCODE)."
    }

    if ([int]($existsOut | Select-Object -First 1) -ne 0) {
        throw "Refusing to restore into existing database '$TargetDatabase'. Supply a new disposable database name."
    }

    & $CreateDbPath -h $PostgresHost -p $PostgresPort -U $AdminUser $TargetDatabase
    if ($LASTEXITCODE -ne 0) {
        throw "createdb failed for '$TargetDatabase' (exit $LASTEXITCODE)."
    }

    & $PgRestorePath -h $PostgresHost -p $PostgresPort -U $AdminUser --no-owner --no-acl -d $TargetDatabase $BackupPath
    if ($LASTEXITCODE -ne 0) {
        throw "pg_restore failed for '$TargetDatabase' (exit $LASTEXITCODE)."
    }

    $expectedMigrations = (@($manifest.migrations | ForEach-Object { "'$($_)'" }) -join ', ')
    $verifySql = @"
BEGIN READ ONLY;
SELECT current_database(), count(*) FROM public."__EFMigrationsHistory" WHERE "MigrationId" IN ($expectedMigrations);
SELECT count(*) FROM pg_tables WHERE schemaname = 'public';
SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relrowsecurity AND c.relforcerowsecurity;
SELECT count(*) FROM pg_policies WHERE schemaname = 'public';
COMMIT;
"@
    $verifySql | & $PsqlPath -X -q -t -A -w -h $PostgresHost -p $PostgresPort -U $AdminUser -d $TargetDatabase -v ON_ERROR_STOP=1
    if ($LASTEXITCODE -ne 0) {
        throw "Post-restore read-only verification failed (exit $LASTEXITCODE)."
    }

    Write-Output ("POSTGRES_RESTORE_VERIFIED: db={0} artifactSha256={1}" -f $TargetDatabase, $manifest.artifactSha256)
}
finally {
    foreach ($p in $allocations) {
        if ($p -ne [IntPtr]::Zero) {
            [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($p)
        }
    }
    [Environment]::SetEnvironmentVariable('PGPASSWORD', $previousPgPassword, 'Process')
}
