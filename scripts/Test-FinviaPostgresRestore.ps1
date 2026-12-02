#requires -Version 5.1
<#
.SYNOPSIS
    Guarded owner-executed PostgreSQL backup restore verification into a new disposable database.

.DESCRIPTION
    BR-01..BR-05 & BR-11 compliant:
    - Refuses protected databases (finvia_test, finvia_restore_check, finvia_disposable_m1, postgres, template0, template1).
    - Validates manifest & archive before connecting.
    - Verifies server identity, connected user, target non-existence, creates target FROM template0.
    - Restores atomically with pg_restore --exit-on-error --single-transaction.
    - Faithfully restores ownership/ACLs by default (no --no-owner/--no-acl unless -RemappedOwner is explicitly passed).
    - Never interpolates manifest migration IDs into SQL; compares returned migration set, table owners,
      ACLs, RLS/FORCE RLS, policies, triggers, and deterministic logical checksum in PowerShell.
    - Emits POSTGRES_RESTORE_VERIFIED only after all assertions pass; never auto-drops on failure.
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

    [string]$ExpectedServerAddr = '127.0.0.1',

    [string]$ExpectedSchemaOwner = 'finvia_owner',

    [string]$ExpectedRuntimeRole = 'finvia_app',

    [switch]$RemappedOwner,

    [string]$PsqlPath = 'C:\Program Files\PostgreSQL\18\bin\psql.exe',

    [string]$PgRestorePath = 'C:\Program Files\PostgreSQL\18\bin\pg_restore.exe',

    [string]$CreateDbPath = 'C:\Program Files\PostgreSQL\18\bin\createdb.exe',

    [string]$SqliteAssemblyPath = ''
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

function Test-PostRestoreVerification {
    param(
        [Parameter(Mandatory)][string]$VerificationOutput,
        [Parameter(Mandatory)]$Manifest,
        [Parameter(Mandatory)][string]$ExpectedDatabase,
        [Parameter(Mandatory)][string]$ExpectedOwner,
        [Parameter(Mandatory)][string]$ExpectedRuntimeRole,
        [bool]$IsRemappedMode = $false
    )

    $lines = @($VerificationOutput -split "`r?`n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $actualDb = $null
    $actualMigrations = New-Object 'System.Collections.Generic.List[string]'
    $actualTables = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([System.StringComparer]::Ordinal)
    $actualRls = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([System.StringComparer]::Ordinal)
    $actualPolicies = 0
    $actualTriggers = 0
    $actualFunctionOwner = $null
    $actualRuntimeDeletePrivs = 0
    $actualLogicalRows = New-Object 'System.Collections.Generic.List[string]'

    foreach ($line in $lines) {
        $parts = $line -split '\|', 3
        $tag = $parts[0]
        switch ($tag) {
            'DB' { $actualDb = $parts[1] }
            'MIG' { $actualMigrations.Add($parts[1]) }
            'TBL' { $actualTables[$parts[1]] = $parts[2] }
            'RLS' { $actualRls[$parts[1]] = $parts[2] }
            'POLCOUNT' { $actualPolicies = [int]$parts[1] }
            'TRGCOUNT' { $actualTriggers = [int]$parts[1] }
            'FNOWNER' { $actualFunctionOwner = $parts[1] }
            'DELPRIV' { $actualRuntimeDeletePrivs = [int]$parts[1] }
            'DIGEST' { $actualLogicalRows.Add($parts[1] + '|' + $parts[2]) }
        }
    }

    if ($actualDb -ne $ExpectedDatabase) {
        throw "Post-restore database identity mismatch: expected '$ExpectedDatabase', actual '$actualDb'."
    }

    $expectedMigs = @($Manifest.migrations | ForEach-Object { [string]$_ } | Sort-Object -Unique)
    $sortedActualMigs = @($actualMigrations | Sort-Object -Unique)
    if (($expectedMigs -join ',') -ne ($sortedActualMigs -join ',')) {
        throw ("Migration set mismatch: expected=[{0}], actual=[{1}]." -f ($expectedMigs -join ','), ($sortedActualMigs -join ','))
    }

    $expectedTables = @(
        'plt_company', 'plt_company_period', 'plt_audit_event', 'plt_audit_chain',
        'plt_audit_checkpoint', 'plt_outbox', 'plt_command_idempotency', 'plt_sequence',
        'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user', 'sec_user_role', 'sec_session',
        '__EFMigrationsHistory'
    )

    foreach ($tbl in $expectedTables) {
        if (-not $actualTables.ContainsKey($tbl)) {
            throw "Post-restore missing expected table '$tbl'."
        }
        if (-not $IsRemappedMode -and $actualTables[$tbl] -ne $ExpectedOwner) {
            throw "Ownership mismatch on '$tbl': expected '$ExpectedOwner', actual '$($actualTables[$tbl])'."
        }
    }

    $expectedTenant = @(
        'plt_company', 'plt_company_period', 'plt_audit_event', 'plt_audit_chain',
        'plt_audit_checkpoint', 'plt_outbox', 'plt_command_idempotency', 'plt_sequence',
        'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user_role', 'sec_session'
    )

    foreach ($tbl in $expectedTenant) {
        if (-not $actualRls.ContainsKey($tbl) -or $actualRls[$tbl] -ne 'true|true') {
            throw "Missing ENABLE/FORCE ROW LEVEL SECURITY on '$tbl'."
        }
    }

    if ($actualPolicies -ne $expectedTenant.Count) {
        throw "RLS policy count mismatch: expected $($expectedTenant.Count), actual $actualPolicies."
    }

    if ($actualTriggers -lt 4) {
        throw "Audit protection trigger count too low: expected at least 4, actual $actualTriggers."
    }

    if (-not $IsRemappedMode -and $actualFunctionOwner -ne $ExpectedOwner) {
        throw "Function plt_audit_event_append_only owner mismatch: expected '$ExpectedOwner', actual '$actualFunctionOwner'."
    }

    if (-not $IsRemappedMode -and $actualRuntimeDeletePrivs -ne 0) {
        throw "Runtime role '$ExpectedRuntimeRole' holds unexpected DELETE privileges ($actualRuntimeDeletePrivs)."
    }

    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $sortedDigestText = (@($actualLogicalRows | Sort-Object) -join "`n")
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($sortedDigestText)
        $actualLogicalChecksum = ([System.BitConverter]::ToString($sha.ComputeHash($bytes)) -replace '-', '').ToUpperInvariant()
    }
    finally {
        $sha.Dispose()
    }

    if ($actualLogicalChecksum -ne ([string]$Manifest.logicalDataChecksum).ToUpperInvariant()) {
        throw ("Logical data checksum mismatch: expected=$($Manifest.logicalDataChecksum), actual=$actualLogicalChecksum.")
    }
}

Assert-DisposableRestoreTarget -DatabaseName $TargetDatabase -AuthorizationToken $ConfirmDisposableRestore

$verifyScript = Join-Path $PSScriptRoot 'Test-FinviaBackupManifest.ps1'
if (-not (Test-Path -LiteralPath $verifyScript -PathType Leaf)) {
    throw "Missing manifest verifier at '$verifyScript'."
}

$verifyArgs = @('-BackupPath', $BackupPath, '-ManifestPath', $ManifestPath, '-PgRestorePath', $PgRestorePath)
if (-not [string]::IsNullOrWhiteSpace($SqliteAssemblyPath)) {
    $verifyArgs += @('-SqliteAssemblyPath', $SqliteAssemblyPath)
}

& $verifyScript @verifyArgs
if ($LASTEXITCODE -ne 0) {
    throw "Manifest and archive verification failed with exit code $LASTEXITCODE."
}

foreach ($exe in @($PsqlPath, $PgRestorePath, $CreateDbPath)) {
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
        throw "Required PostgreSQL tool not found at '$exe'."
    }
}

$manifest = ([System.IO.File]::ReadAllText($ManifestPath, [System.Text.Encoding]::UTF8)) | ConvertFrom-Json
if ([string]$manifest.provider -ne 'PostgreSql') {
    throw "Expected PostgreSql manifest, found '$($manifest.provider)'."
}

$previousPgPassword = [Environment]::GetEnvironmentVariable('PGPASSWORD', 'Process')
$allocations = New-Object System.Collections.Generic.List[IntPtr]
$restoreStarted = $false

try {
    $secret = Read-Host -Prompt "Password for PostgreSQL administrator '$AdminUser'" -AsSecureString
    if ($secret.Length -eq 0) {
        throw 'Empty administrator password.'
    }

    $ptr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
    $allocations.Add($ptr)
    $env:PGPASSWORD = [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr)

    # Fixed read-only identity & target check (no untrusted manifest interpolation).
    $preflightSql = "SELECT current_database() || '|' || current_user || '|' || COALESCE(host(inet_server_addr()),'local') || '|' || COALESCE(inet_server_port()::text,'') || '|' || (SELECT count(*) FROM pg_database WHERE datname = '$TargetDatabase');"
    $preflightOut = & $PsqlPath -X -q -t -A -w -h $PostgresHost -p $PostgresPort -U $AdminUser -d postgres -v ON_ERROR_STOP=1 -c $preflightSql
    if ($LASTEXITCODE -ne 0) {
        throw "Preflight identity query failed (exit $LASTEXITCODE)."
    }

    $pfParts = (@($preflightOut | Where-Object { $_ -match '\|' }) | Select-Object -First 1) -split '\|'
    if ($pfParts.Count -ne 5 -or $pfParts[0] -ne 'postgres' -or $pfParts[1] -ne $AdminUser) {
        throw "Unexpected server/admin identity during preflight: '$($pfParts -join '|')'."
    }

    if (-not [string]::IsNullOrWhiteSpace($ExpectedServerAddr) -and $pfParts[2] -notin @($ExpectedServerAddr, 'local', '::1', '127.0.0.1')) {
        throw "Unexpected server address '$($pfParts[2])' (expected '$ExpectedServerAddr')."
    }

    if ([int]$pfParts[4] -ne 0) {
        throw "Refusing to restore into existing database '$TargetDatabase'. Supply a new disposable database name."
    }

    & $CreateDbPath -h $PostgresHost -p $PostgresPort -U $AdminUser -T template0 $TargetDatabase
    if ($LASTEXITCODE -ne 0) {
        throw "createdb from template0 failed for '$TargetDatabase' (exit $LASTEXITCODE)."
    }

    $emptyCheckOut = & $PsqlPath -X -q -t -A -w -h $PostgresHost -p $PostgresPort -U $AdminUser -d $TargetDatabase -v ON_ERROR_STOP=1 -c "SELECT current_database() || '|' || (SELECT count(*) FROM pg_tables WHERE schemaname = 'public');"
    if ($LASTEXITCODE -ne 0 -or (@($emptyCheckOut | Where-Object { $_ -eq "$TargetDatabase|0" }).Count -eq 0)) {
        throw "New target database '$TargetDatabase' failed empty-state precondition."
    }

    $restoreStarted = $true
    $restoreArgs = @('-h', $PostgresHost, '-p', [string]$PostgresPort, '-U', $AdminUser, '--exit-on-error', '--single-transaction', '-d', $TargetDatabase)
    if ($RemappedOwner) {
        $restoreArgs += @('--no-owner', '--no-acl')
    }
    $restoreArgs += $BackupPath

    & $PgRestorePath @restoreArgs
    if ($LASTEXITCODE -ne 0) {
        throw "pg_restore failed for '$TargetDatabase' (exit $LASTEXITCODE). INCOMPLETE_RESTORE_STATE: manual owner inspection required."
    }

    # Fixed verification SQL (no untrusted manifest strings interpolated).
    $verifySql = @"
BEGIN READ ONLY;
SELECT 'DB|' || current_database();
SELECT 'MIG|' || "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId";
SELECT 'TBL|' || tablename || '|' || tableowner FROM pg_tables WHERE schemaname = 'public' ORDER BY tablename;
SELECT 'RLS|' || c.relname || '|' || c.relrowsecurity::text || '|' || c.relforcerowsecurity::text
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public' AND c.relkind = 'r' ORDER BY c.relname;
SELECT 'POLCOUNT|' || count(*) FROM pg_policies WHERE schemaname = 'public';
SELECT 'TRGCOUNT|' || count(*) FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public' AND NOT t.tgisinternal;
SELECT 'FNOWNER|' || COALESCE(pg_get_userbyid(p.proowner), '') FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
WHERE n.nspname = 'public' AND p.proname = 'plt_audit_event_append_only';
SELECT 'DELPRIV|' || count(*) FROM pg_tables t
WHERE t.schemaname = 'public' AND has_table_privilege('$ExpectedRuntimeRole', format('public.%I', t.tablename), 'DELETE');
SELECT 'DIGEST|__EFMigrationsHistory|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY "MigrationId"), ''), 'UTF8')), 'hex') FROM public."__EFMigrationsHistory" t;
SELECT 'DIGEST|plt_company|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY company_id), ''), 'UTF8')), 'hex') FROM public.plt_company t;
SELECT 'DIGEST|plt_company_period|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY company_id, period_id), ''), 'UTF8')), 'hex') FROM public.plt_company_period t;
SELECT 'DIGEST|plt_audit_event|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY company_id, seq), ''), 'UTF8')), 'hex') FROM public.plt_audit_event t;
SELECT 'DIGEST|plt_audit_chain|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY company_id), ''), 'UTF8')), 'hex') FROM public.plt_audit_chain t;
SELECT 'DIGEST|plt_audit_checkpoint|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY company_id, checkpoint_id), ''), 'UTF8')), 'hex') FROM public.plt_audit_checkpoint t;
SELECT 'DIGEST|plt_outbox|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY company_id, seq), ''), 'UTF8')), 'hex') FROM public.plt_outbox t;
SELECT 'DIGEST|plt_command_idempotency|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY company_id, command_id), ''), 'UTF8')), 'hex') FROM public.plt_command_idempotency t;
SELECT 'DIGEST|plt_sequence|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY company_id, name), ''), 'UTF8')), 'hex') FROM public.plt_sequence t;
SELECT 'DIGEST|plt_statutory_parameter|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY company_id, parameter_id), ''), 'UTF8')), 'hex') FROM public.plt_statutory_parameter t;
SELECT 'DIGEST|plt_statutory_domain_record|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY company_id, domain), ''), 'UTF8')), 'hex') FROM public.plt_statutory_domain_record t;
SELECT 'DIGEST|sec_user|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY user_id), ''), 'UTF8')), 'hex') FROM public.sec_user t;
SELECT 'DIGEST|sec_role|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY company_id, role_id), ''), 'UTF8')), 'hex') FROM public.sec_role t;
SELECT 'DIGEST|sec_role_permission|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY company_id, role_id, permission_code), ''), 'UTF8')), 'hex') FROM public.sec_role_permission t;
SELECT 'DIGEST|sec_user_role|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY company_id, user_id, role_id), ''), 'UTF8')), 'hex') FROM public.sec_user_role t;
SELECT 'DIGEST|sec_session|' || count(*) || ':' || encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY company_id, session_id), ''), 'UTF8')), 'hex') FROM public.sec_session t;
COMMIT;
"@
    $verifyOut = $verifySql | & $PsqlPath -X -q -t -A -w -h $PostgresHost -p $PostgresPort -U $AdminUser -d $TargetDatabase -v ON_ERROR_STOP=1
    if ($LASTEXITCODE -ne 0) {
        throw "Post-restore read-only verification failed (exit $LASTEXITCODE)."
    }

    Test-PostRestoreVerification `
        -VerificationOutput ($verifyOut -join "`n") `
        -Manifest $manifest `
        -ExpectedDatabase $TargetDatabase `
        -ExpectedOwner $ExpectedSchemaOwner `
        -ExpectedRuntimeRole $ExpectedRuntimeRole `
        -IsRemappedMode ([bool]$RemappedOwner)

    if ($RemappedOwner) {
        Write-Output ("POSTGRES_REMAPPED_RESTORE_VERIFIED: db={0} artifactSha256={1}" -f $TargetDatabase, $manifest.artifactSha256)
    }
    else {
        Write-Output ("POSTGRES_RESTORE_VERIFIED: db={0} artifactSha256={1}" -f $TargetDatabase, $manifest.artifactSha256)
    }
}
catch {
    if ($restoreStarted) {
        Write-Warning "INCOMPLETE_RESTORE_STATE: disposable database '$TargetDatabase' was not dropped automatically."
    }
    throw
}
finally {
    foreach ($p in $allocations) {
        if ($p -ne [IntPtr]::Zero) {
            [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($p)
        }
    }
    [Environment]::SetEnvironmentVariable('PGPASSWORD', $previousPgPassword, 'Process')
}
