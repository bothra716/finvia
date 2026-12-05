<#
.SYNOPSIS
    Collects read-only PostgreSQL source or restored database evidence for AG-01 backup/restore verification.

.DESCRIPTION
    Connects to a local PostgreSQL instance, ordinarily over 127.0.0.1:5432, and opens a single
    REPEATABLE READ READ ONLY transaction with pinned UTC/UTF8/ISO serialization,
    validates server/database/user identity, and captures:
    - Exact EF Core migration identifiers
    - Per-table row counts and deterministic SHA-256 logical digests for all 16 M1 tables
    - Aggregate logical SHA-256 digest
    - Complete schema/table/function ownership, ACLs (including PostgreSQL-native aclState and
      canonical aclexplode privilege tuples with granteeKind='public'|'role'), column ACLs,
      default privileges, RLS/FORCE RLS flags, full policy definitions, audit trigger/function
      definitions, and current databaseSecurity/roleSecurity posture.
    - Effective privilege evidence: per-table has_table_privilege for SELECT, INSERT, UPDATE, DELETE,
      TRUNCATE, REFERENCES, TRIGGER and MAINTAIN, and per-column has_column_privilege for SELECT,
      INSERT, UPDATE and REFERENCES, both for finvia_owner and finvia_app.

    Object inventory scope: 'objectInventory.relations' enumerates schema public for relkind r (ordinary
    table), p (partitioned table), v (view), m (materialized view), f (foreign table) and S (sequence).
    Indexes, TOAST relations, composite types, domains, extensions and event triggers are NOT enumerated
    by this collector and are therefore not claimed as inspected by the verifier.

    Schema compatibility: emits format 'finvia-postgres-evidence-v1' with backward-compatible
    additive fields (aclState, aclTuples, databaseSecurity, roleSecurity). Legacy v1 files
    lacking aclTuples retain their non-empty acl strings; data digests are unchanged.

    Writes the resulting evidence JSON using create-only semantics (FileMode.CreateNew)
    without exposing any raw table rows.
#>
[CmdletBinding()]
param(
    [string]$Database = '',

    [string]$OutputPath = '',

    [string]$PgHost = '127.0.0.1',

    [int]$PgPort = 5432,

    [string]$PgUser = 'finvia_owner',

    [string]$PsqlPath = 'psql',

    [ValidateSet('PreservedSourcePostHoc', 'BackupSnapshot', 'PostRestoreVerification')]
    [string]$EvidenceOrigin = 'PreservedSourcePostHoc',

    [string]$ExpectedDatabase,

    [string]$ExpectedServerAddr = '127.0.0.1',

    [int]$ExpectedServerPort = 5432,

    [string]$ExpectedUser,

    [string[]]$ExpectedMigrations,

    [string]$SnapshotId = '',

    [int]$TimeoutSeconds = 120
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'FinviaPostgresM1Isolation.ps1')
$nativeCsPath = Join-Path $PSScriptRoot 'FinviaBackupNative.cs'
if (-not (Test-Path -LiteralPath $nativeCsPath -PathType Leaf)) {
    throw "Missing native helper at '$nativeCsPath'."
}
if (-not ('Finvia.BackupNative.FsGuard' -as [type])) {
    Add-Type -Path $nativeCsPath
}

function Assert-NoReparsePoint {
    param([Parameter(Mandatory = $true)][string]$PathToCheck)
    [Finvia.BackupNative.FsGuard]::AssertNoReparsePoint($PathToCheck)
}

function Write-CreateOnlyUtf8File {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Content
    )
    $fullPath = [System.IO.Path]::GetFullPath($Path)
    $parentDir = Split-Path -Parent $fullPath
    if (-not $parentDir) {
        throw "Output path must include a parent directory: $Path"
    }
    if (-not (Test-Path -LiteralPath $parentDir)) {
        New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
    }
    Assert-NoReparsePoint -PathToCheck $parentDir
    if (Test-Path -LiteralPath $fullPath) {
        throw "Refusing to overwrite existing evidence file: $fullPath"
    }
    $bytes = [System.Text.UTF8Encoding]::new($false).GetBytes($Content)
    $fs = [System.IO.File]::Open($fullPath, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
    try {
        $fs.Write($bytes, 0, $bytes.Length)
        $fs.Flush()
    }
    finally {
        $fs.Dispose()
    }
}

function Get-Sha256HexFromString {
    param([Parameter(Mandatory = $true)][string]$Text)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [System.Text.UTF8Encoding]::new($false).GetBytes($Text)
        $hash = $sha.ComputeHash($bytes)
        return ([System.BitConverter]::ToString($hash)).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }
}

function Stop-OwnedProcessTree {
    param([Parameter(Mandatory)]$Process)
    if ($null -eq $Process) { return }
    try {
        if (-not $Process.HasExited) {
            $pidToKill = $Process.Id
            & taskkill.exe /PID $pidToKill /T /F 2>&1 | Out-Null
            if (-not $Process.WaitForExit(3000)) {
                $Process.Kill()
            }
        }
    }
    catch {
        try { if (-not $Process.HasExited) { $Process.Kill() } } catch {}
    }
}

function Invoke-FinviaPostgresEvidenceCollection {
    param(
        [Parameter(Mandatory = $true)][string]$Database,
        [Parameter(Mandatory = $true)][string]$OutputPath,
        [string]$PgHost = '127.0.0.1',
        [int]$PgPort = 5432,
        [string]$PgUser = 'finvia_owner',
        [string]$PsqlPath = 'psql',
        [string]$EvidenceOrigin = 'PreservedSourcePostHoc',
        [string]$ExpectedDatabase,
        [string]$ExpectedServerAddr = '127.0.0.1',
        [int]$ExpectedServerPort = 5432,
        [string]$ExpectedUser,
        [string[]]$ExpectedMigrations,
        [string]$SnapshotId = '',
        [int]$TimeoutSeconds = 120,
        [string]$ExpectedIsolatedSystemIdentifier = '',
        [IO.FileStream]$IsolatedTrustAnchor,
        [int]$ExpectedMigrationProfile = 0,
        [string]$ExpectedSchemaCatalogSha256 = ''
    )

    if ($TimeoutSeconds -le 0) {
        throw "TimeoutSeconds must be positive (got $TimeoutSeconds)."
    }

    if ($EvidenceOrigin -ceq 'BackupSnapshot') {
        if ([string]::IsNullOrWhiteSpace($SnapshotId)) {
            throw "EvidenceOrigin 'BackupSnapshot' requires a valid exported -SnapshotId."
        }
    }
    elseif ($EvidenceOrigin -ceq 'PreservedSourcePostHoc' -or $EvidenceOrigin -ceq 'PostRestoreVerification') {
        if (-not [string]::IsNullOrWhiteSpace($SnapshotId)) {
            throw "EvidenceOrigin '$EvidenceOrigin' cannot be combined with -SnapshotId."
        }
    }
    else {
        throw "Unsupported EvidenceOrigin '$EvidenceOrigin'."
    }

    if (-not [string]::IsNullOrWhiteSpace($SnapshotId) -and ($SnapshotId -notmatch '^[0-9a-fA-F]+-[0-9a-fA-F]+-[0-9]+$')) {
        throw "Invalid PostgreSQL snapshot identifier '$SnapshotId'."
    }

    if ($Database -notmatch '^[a-zA-Z0-9_]+$') {
        throw "Invalid PostgreSQL database identifier '$Database'."
    }
    if ($PgUser -notmatch '^[a-zA-Z0-9_]+$') {
        throw "Invalid PostgreSQL user identifier '$PgUser'."
    }

    $targetExpectedDb = if ([string]::IsNullOrWhiteSpace($ExpectedDatabase)) { $Database } else { $ExpectedDatabase }
    $targetExpectedUser = if ([string]::IsNullOrWhiteSpace($ExpectedUser)) { $PgUser } else { $ExpectedUser }
    $purpose = if ($EvidenceOrigin -ceq 'PostRestoreVerification') { 'Target' } else { 'Source' }
    Assert-FinviaPostgresM1Endpoint $PgHost $PgPort $ExpectedIsolatedSystemIdentifier $purpose $Database
    Assert-FinviaPostgresM1Endpoint $ExpectedServerAddr $ExpectedServerPort $ExpectedIsolatedSystemIdentifier $purpose $targetExpectedDb
    if ($ExpectedIsolatedSystemIdentifier -cne '') {
        Assert-FinviaM1LibpqEnvironment
        if ($EvidenceOrigin -ceq 'PreservedSourcePostHoc' -or $PgUser -cne 'postgres' -or $targetExpectedUser -cne $PgUser) {
            throw 'Isolated M1 recovery requires current evidence collected as postgres.'
        }
    }
    $databaseArgument = Get-FinviaM1LibpqDatabase $Database $ExpectedIsolatedSystemIdentifier $IsolatedTrustAnchor
    if ($ExpectedIsolatedSystemIdentifier -cne '') { $databaseArgument = '"' + $databaseArgument + '"' }
    Assert-FinviaM1ProfileContract $ExpectedMigrationProfile $ExpectedSchemaCatalogSha256 $ExpectedIsolatedSystemIdentifier

    $normalizedMigrations = @()
    if ($ExpectedMigrations) {
        foreach ($entry in $ExpectedMigrations) {
            foreach ($part in ($entry -split ',')) {
                $trimmed = $part.Trim()
                if ($trimmed) {
                    $normalizedMigrations += $trimmed
                }
            }
        }
    }
    $catalogSetup = ''
    $catalogEvidence = ''
    if ($ExpectedMigrationProfile -gt 0) {
        $profileMigrations = @((Get-FinviaM1MigrationIds)[0..($ExpectedMigrationProfile - 1)])
        if ($normalizedMigrations.Count -gt 0 -and ($normalizedMigrations -join ',') -cne ($profileMigrations -join ',')) {
            throw 'Explicit migration IDs disagree with the recovery profile.'
        }
        $normalizedMigrations = $profileMigrations
        $catalogQuery = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'FinviaPostgresM1Catalog.sql')).Trim()
        $catalogSetup = 'SET LOCAL search_path = pg_catalog, public;'
        $catalogEvidence = "'schemaCatalogSha256', pg_catalog.encode(pg_catalog.sha256(pg_catalog.convert_to(($catalogQuery)::text, 'UTF8')), 'hex'),"
    }
    $checkpointDigest = ''
    if ($ExpectedMigrationProfile -ne 1) {
        $checkpointDigest = @'
        (SELECT json_build_object('tableName', 'plt_audit_checkpoint', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.company_id, t.checkpoint_id), ''), 'UTF8')), 'hex')) FROM public.plt_audit_checkpoint t),
'@
    }

    $snapshotDirective = if ([string]::IsNullOrWhiteSpace($SnapshotId)) { '' } else { "SET TRANSACTION SNAPSHOT '$SnapshotId';" }
    $snapshotJsonExpr = if ([string]::IsNullOrWhiteSpace($SnapshotId)) { "''" } else { "'$SnapshotId'" }
    $isolationSql = ''
    $isolationJson = ''
    if ($ExpectedIsolatedSystemIdentifier -cne '') {
        $isolationSql = Get-FinviaM1IdentitySql -SystemIdentifier $ExpectedIsolatedSystemIdentifier -Database $Database
        $isolationJson = "'systemIdentifier', (SELECT system_identifier::text FROM pg_catalog.pg_control_system()),"
    }

    $sql = @"
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
$snapshotDirective
SET LOCAL TimeZone = 'UTC';
SET LOCAL client_encoding = 'UTF8';
SET LOCAL DateStyle = 'ISO, YMD';
SET LOCAL bytea_output = 'hex';
SET LOCAL default_transaction_read_only = on;
SET LOCAL row_security = off;
$catalogSetup
$isolationSql

SELECT json_build_object(
    $catalogEvidence
    'connection', json_build_object(
        $isolationJson
        'currentDatabase', current_database(),
        'databaseOwner', (SELECT pg_get_userbyid(d.datdba) FROM pg_database d WHERE d.datname = current_database()),
        'currentUser', current_user,
        'sessionUser', session_user,
        'rolsuper', (SELECT r.rolsuper FROM pg_roles r WHERE r.rolname = current_user),
        'rolbypassrls', (SELECT r.rolbypassrls FROM pg_roles r WHERE r.rolname = current_user),
        'rowSecurity', current_setting('row_security'),
        'importedSnapshotId', $snapshotJsonExpr,
        'serverAddr', COALESCE(host(inet_server_addr()), ''),
        'serverPort', COALESCE(inet_server_port(), 0),
        'serverVersion', current_setting('server_version'),
        'timeZone', current_setting('TimeZone'),
        'clientEncoding', current_setting('client_encoding'),
        'transactionReadOnly', current_setting('transaction_read_only'),
        'transactionIsolation', current_setting('transaction_isolation')
    ),
    'migrations', COALESCE((
        SELECT json_agg(m."MigrationId" ORDER BY m."MigrationId")
        FROM public."__EFMigrationsHistory" m
    ), '[]'::json),
    'tableDigests', json_build_array(
        (SELECT json_build_object('tableName', '__EFMigrationsHistory', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t."MigrationId"), ''), 'UTF8')), 'hex')) FROM public."__EFMigrationsHistory" t),
        (SELECT json_build_object('tableName', 'plt_audit_chain', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.company_id), ''), 'UTF8')), 'hex')) FROM public.plt_audit_chain t),
$checkpointDigest
        (SELECT json_build_object('tableName', 'plt_audit_event', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.company_id, t.seq), ''), 'UTF8')), 'hex')) FROM public.plt_audit_event t),
        (SELECT json_build_object('tableName', 'plt_command_idempotency', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.company_id, t.command_id), ''), 'UTF8')), 'hex')) FROM public.plt_command_idempotency t),
        (SELECT json_build_object('tableName', 'plt_company', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.company_id), ''), 'UTF8')), 'hex')) FROM public.plt_company t),
        (SELECT json_build_object('tableName', 'plt_company_period', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.company_id, t.period_id), ''), 'UTF8')), 'hex')) FROM public.plt_company_period t),
        (SELECT json_build_object('tableName', 'plt_outbox', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.company_id, t.seq), ''), 'UTF8')), 'hex')) FROM public.plt_outbox t),
        (SELECT json_build_object('tableName', 'plt_sequence', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.company_id, t.name), ''), 'UTF8')), 'hex')) FROM public.plt_sequence t),
        (SELECT json_build_object('tableName', 'plt_statutory_domain_record', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.company_id, t.domain), ''), 'UTF8')), 'hex')) FROM public.plt_statutory_domain_record t),
        (SELECT json_build_object('tableName', 'plt_statutory_parameter', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.company_id, t.parameter_id), ''), 'UTF8')), 'hex')) FROM public.plt_statutory_parameter t),
        (SELECT json_build_object('tableName', 'sec_role', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.company_id, t.role_id), ''), 'UTF8')), 'hex')) FROM public.sec_role t),
        (SELECT json_build_object('tableName', 'sec_role_permission', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.company_id, t.role_id, t.permission_code), ''), 'UTF8')), 'hex')) FROM public.sec_role_permission t),
        (SELECT json_build_object('tableName', 'sec_session', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.company_id, t.session_id), ''), 'UTF8')), 'hex')) FROM public.sec_session t),
        (SELECT json_build_object('tableName', 'sec_user', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.user_id), ''), 'UTF8')), 'hex')) FROM public.sec_user t),
        (SELECT json_build_object('tableName', 'sec_user_role', 'rowCount', COUNT(*)::bigint, 'sha256', encode(sha256(convert_to(COALESCE(string_agg(row_to_json(t)::text, E'\n' ORDER BY t.company_id, t.user_id, t.role_id), ''), 'UTF8')), 'hex')) FROM public.sec_user_role t)
    ),
    'securityMetadata', json_build_object(
        'schemaOwnership', (
            SELECT json_build_object(
                'schemaName', n.nspname,
                'owner', pg_get_userbyid(n.nspowner),
                'acl', COALESCE(array_to_string(COALESCE(n.nspacl, acldefault('n', n.nspowner)), ','), ''),
                'aclState', CASE WHEN n.nspacl IS NULL THEN 'default' WHEN cardinality(n.nspacl) = 0 THEN 'explicit_empty' ELSE 'explicit' END,
                'aclTuples', COALESCE((
                    SELECT json_agg(json_build_object(
                        'grantor', pg_get_userbyid(a.grantor),
                        'granteeKind', CASE WHEN a.grantee = 0 THEN 'public' ELSE 'role' END,
                        'grantee', CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END,
                        'privilegeType', a.privilege_type,
                        'isGrantable', a.is_grantable
                    ) ORDER BY pg_get_userbyid(a.grantor), CASE WHEN a.grantee = 0 THEN 'public' ELSE 'role' END, CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END, a.privilege_type, a.is_grantable)
                    FROM aclexplode(COALESCE(n.nspacl, acldefault('n', n.nspowner))) AS a
                ), '[]'::json)
            )
            FROM pg_namespace n
            WHERE n.nspname = 'public'
        ),
        'tables', COALESCE((
            SELECT json_agg(json_build_object(
                'tableName', c.relname,
                'owner', pg_get_userbyid(c.relowner),
                'rowSecurityEnabled', c.relrowsecurity,
                'forceRowSecurity', c.relforcerowsecurity,
                'acl', COALESCE(array_to_string(COALESCE(c.relacl, acldefault('r', c.relowner)), ','), ''),
                'aclState', CASE WHEN c.relacl IS NULL THEN 'default' WHEN cardinality(c.relacl) = 0 THEN 'explicit_empty' ELSE 'explicit' END,
                'aclTuples', COALESCE((
                    SELECT json_agg(json_build_object(
                        'grantor', pg_get_userbyid(a.grantor),
                        'granteeKind', CASE WHEN a.grantee = 0 THEN 'public' ELSE 'role' END,
                        'grantee', CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END,
                        'privilegeType', a.privilege_type,
                        'isGrantable', a.is_grantable
                    ) ORDER BY pg_get_userbyid(a.grantor), CASE WHEN a.grantee = 0 THEN 'public' ELSE 'role' END, CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END, a.privilege_type, a.is_grantable)
                    FROM aclexplode(COALESCE(c.relacl, acldefault('r', c.relowner))) AS a
                ), '[]'::json)
            ) ORDER BY c.relname)
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p')
        ), '[]'::json),
        'columnAcls', COALESCE((
            SELECT json_agg(json_build_object(
                'tableName', c.relname,
                'columnName', col.attname,
                'acl', COALESCE(array_to_string(col.attacl, ','), ''),
                'aclState', CASE WHEN cardinality(col.attacl) = 0 THEN 'explicit_empty' ELSE 'explicit' END,
                'aclTuples', COALESCE((
                    SELECT json_agg(json_build_object(
                        'grantor', pg_get_userbyid(a.grantor),
                        'granteeKind', CASE WHEN a.grantee = 0 THEN 'public' ELSE 'role' END,
                        'grantee', CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END,
                        'privilegeType', a.privilege_type,
                        'isGrantable', a.is_grantable
                    ) ORDER BY pg_get_userbyid(a.grantor), CASE WHEN a.grantee = 0 THEN 'public' ELSE 'role' END, CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END, a.privilege_type, a.is_grantable)
                    FROM aclexplode(col.attacl) AS a
                ), '[]'::json)
            ) ORDER BY c.relname, col.attnum)
            FROM pg_attribute col
            JOIN pg_class c ON c.oid = col.attrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public'
              AND c.relkind IN ('r', 'p')
              AND col.attnum > 0
              AND NOT col.attisdropped
              AND col.attacl IS NOT NULL
        ), '[]'::json),
        'functions', COALESCE((
            SELECT json_agg(json_build_object(
                'functionName', p.proname,
                'identityArgs', pg_get_function_identity_arguments(p.oid),
                'owner', pg_get_userbyid(p.proowner),
                'securityDefiner', p.prosecdef,
                'acl', COALESCE(array_to_string(COALESCE(p.proacl, acldefault('f', p.proowner)), ','), ''),
                'aclState', CASE WHEN p.proacl IS NULL THEN 'default' WHEN cardinality(p.proacl) = 0 THEN 'explicit_empty' ELSE 'explicit' END,
                'aclTuples', COALESCE((
                    SELECT json_agg(json_build_object(
                        'grantor', pg_get_userbyid(a.grantor),
                        'granteeKind', CASE WHEN a.grantee = 0 THEN 'public' ELSE 'role' END,
                        'grantee', CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END,
                        'privilegeType', a.privilege_type,
                        'isGrantable', a.is_grantable
                    ) ORDER BY pg_get_userbyid(a.grantor), CASE WHEN a.grantee = 0 THEN 'public' ELSE 'role' END, CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END, a.privilege_type, a.is_grantable)
                    FROM aclexplode(COALESCE(p.proacl, acldefault('f', p.proowner))) AS a
                ), '[]'::json),
                'definition', pg_get_functiondef(p.oid)
            ) ORDER BY p.proname, pg_get_function_identity_arguments(p.oid))
            FROM pg_proc p
            JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = 'public'
              AND p.prokind = 'f'
        ), '[]'::json),
        'defaultPrivileges', COALESCE((
            SELECT json_agg(json_build_object(
                'roleName', pg_get_userbyid(d.defaclrole),
                'schemaName', COALESCE(n.nspname, ''),
                'objType', d.defaclobjtype::text,
                'acl', COALESCE(array_to_string(d.defaclacl, ','), ''),
                'aclState', CASE WHEN d.defaclacl IS NULL THEN 'default' WHEN cardinality(d.defaclacl) = 0 THEN 'explicit_empty' ELSE 'explicit' END,
                'aclTuples', COALESCE((
                    SELECT json_agg(json_build_object(
                        'grantor', pg_get_userbyid(a.grantor),
                        'granteeKind', CASE WHEN a.grantee = 0 THEN 'public' ELSE 'role' END,
                        'grantee', CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END,
                        'privilegeType', a.privilege_type,
                        'isGrantable', a.is_grantable
                    ) ORDER BY pg_get_userbyid(a.grantor), CASE WHEN a.grantee = 0 THEN 'public' ELSE 'role' END, CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END, a.privilege_type, a.is_grantable)
                    FROM aclexplode(d.defaclacl) AS a
                ), '[]'::json)
            ) ORDER BY pg_get_userbyid(d.defaclrole), COALESCE(n.nspname, ''), d.defaclobjtype::text)
            FROM pg_default_acl d
            LEFT JOIN pg_namespace n ON n.oid = d.defaclnamespace
            WHERE d.defaclnamespace = 0 OR n.nspname = 'public'
        ), '[]'::json),
        'policies', COALESCE((
            SELECT json_agg(json_build_object(
                'tableName', p.tablename,
                'policyName', p.policyname,
                'permissive', p.permissive,
                'roles', COALESCE((SELECT json_agg(r ORDER BY r) FROM unnest(p.roles) AS r), '[]'::json),
                'cmd', p.cmd,
                'qual', COALESCE(p.qual, ''),
                'withCheck', COALESCE(p.with_check, '')
            ) ORDER BY p.tablename, p.policyname)
            FROM pg_policies p
            WHERE p.schemaname = 'public'
        ), '[]'::json),
        'triggers', COALESCE((
            SELECT json_agg(json_build_object(
                'tableName', c.relname,
                'triggerName', t.tgname,
                'enabledState', t.tgenabled::text,
                'definition', pg_get_triggerdef(t.oid, true)
            ) ORDER BY c.relname, t.tgname)
            FROM pg_trigger t
            JOIN pg_class c ON c.oid = t.tgrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public'
              AND NOT t.tgisinternal
        ), '[]'::json),
        'databaseSecurity', (
            SELECT json_build_object(
                'owner', pg_get_userbyid(d.datdba),
                'aclState', CASE WHEN d.datacl IS NULL THEN 'default' WHEN cardinality(d.datacl) = 0 THEN 'explicit_empty' ELSE 'explicit' END,
                'aclTuples', COALESCE((
                    SELECT json_agg(json_build_object(
                        'grantor', pg_get_userbyid(a.grantor),
                        'granteeKind', CASE WHEN a.grantee = 0 THEN 'public' ELSE 'role' END,
                        'grantee', CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END,
                        'privilegeType', a.privilege_type,
                        'isGrantable', a.is_grantable
                    ) ORDER BY pg_get_userbyid(a.grantor), CASE WHEN a.grantee = 0 THEN 'public' ELSE 'role' END, CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END, a.privilege_type, a.is_grantable)
                    FROM aclexplode(COALESCE(d.datacl, acldefault('d', d.datdba))) AS a
                ), '[]'::json)
            )
            FROM pg_database d
            WHERE d.datname = current_database()
        ),
        'roleSecurity', json_build_object(
            'roles', COALESCE((
                SELECT json_agg(json_build_object(
                    'rolname', r.rolname,
                    'rolsuper', r.rolsuper,
                    'rolinherit', r.rolinherit,
                    'rolcreaterole', r.rolcreaterole,
                    'rolcreatedb', r.rolcreatedb,
                    'rolcanlogin', r.rolcanlogin,
                    'rolreplication', r.rolreplication,
                    'rolbypassrls', r.rolbypassrls
                ) ORDER BY r.rolname)
                FROM pg_roles r
                WHERE r.rolname IN ('finvia_owner', 'finvia_app', 'finvia_test', 'postgres')
            ), '[]'::json),
            'roleMemberships', COALESCE((
                SELECT json_agg(json_build_object(
                    'role', r.rolname,
                    'member', m.rolname,
                    'grantor', g.rolname,
                    'adminOption', am.admin_option,
                    'inheritOption', am.inherit_option,
                    'setOption', am.set_option
                ) ORDER BY r.rolname, m.rolname)
                FROM pg_auth_members am
                JOIN pg_roles r ON r.oid = am.roleid
                JOIN pg_roles m ON m.oid = am.member
                JOIN pg_roles g ON g.oid = am.grantor
            ), '[]'::json),
            'databaseConnectRoles', COALESCE((
                SELECT json_agg(json_build_object(
                    'rolname', r.rolname,
                    'hasConnect', has_database_privilege(r.rolname, current_database(), 'CONNECT'),
                    'hasCreate', has_database_privilege(r.rolname, current_database(), 'CREATE'),
                    'hasTemp', has_database_privilege(r.rolname, current_database(), 'TEMPORARY')
                ) ORDER BY r.rolname)
                FROM pg_roles r
                WHERE r.rolname NOT LIKE 'pg_%' AND NOT r.rolsuper
            ), '[]'::json)
        ),
        'objectInventory', json_build_object(
            'relations', COALESCE((
                SELECT json_agg(json_build_object(
                    'name', c.relname,
                    'relkind', c.relkind::text,
                    'owner', pg_get_userbyid(c.relowner)
                ) ORDER BY c.relname, c.relkind::text)
                FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p', 'v', 'm', 'f', 'S')
            ), '[]'::json),
            'procedures', COALESCE((
                SELECT json_agg(json_build_object(
                    'name', p.proname,
                    'identityArgs', pg_get_function_identity_arguments(p.oid),
                    'prokind', p.prokind::text,
                    'owner', pg_get_userbyid(p.proowner)
                ) ORDER BY p.proname, pg_get_function_identity_arguments(p.oid))
                FROM pg_proc p
                JOIN pg_namespace n ON n.oid = p.pronamespace
                WHERE n.nspname = 'public'
            ), '[]'::json)
        ),
        'effectiveTablePrivileges', COALESCE((
            SELECT json_agg(json_build_object(
                'tableName', c.relname,
                'role', r.rolname,
                'SELECT', has_table_privilege(r.rolname, format('public.%I', c.relname), 'SELECT'),
                'INSERT', has_table_privilege(r.rolname, format('public.%I', c.relname), 'INSERT'),
                'UPDATE', has_table_privilege(r.rolname, format('public.%I', c.relname), 'UPDATE'),
                'DELETE', has_table_privilege(r.rolname, format('public.%I', c.relname), 'DELETE'),
                'TRUNCATE', has_table_privilege(r.rolname, format('public.%I', c.relname), 'TRUNCATE'),
                'REFERENCES', has_table_privilege(r.rolname, format('public.%I', c.relname), 'REFERENCES'),
                'TRIGGER', has_table_privilege(r.rolname, format('public.%I', c.relname), 'TRIGGER'),
                'MAINTAIN', has_table_privilege(r.rolname, format('public.%I', c.relname), 'MAINTAIN')
            ) ORDER BY c.relname, r.rolname)
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_roles r ON r.rolname IN ('finvia_owner', 'finvia_app')
            WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p')
        ), '[]'::json),
        'effectiveColumnPrivileges', COALESCE((
            SELECT json_agg(json_build_object(
                'tableName', c.relname,
                'columnName', a.attname,
                'role', r.rolname,
                'SELECT', has_column_privilege(r.rolname, format('public.%I', c.relname), a.attname, 'SELECT'),
                'INSERT', has_column_privilege(r.rolname, format('public.%I', c.relname), a.attname, 'INSERT'),
                'UPDATE', has_column_privilege(r.rolname, format('public.%I', c.relname), a.attname, 'UPDATE'),
                'REFERENCES', has_column_privilege(r.rolname, format('public.%I', c.relname), a.attname, 'REFERENCES')
            ) ORDER BY c.relname, a.attnum, r.rolname)
            FROM pg_attribute a
            JOIN pg_class c ON c.oid = a.attrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_roles r ON r.rolname IN ('finvia_owner', 'finvia_app')
            WHERE n.nspname = 'public'
              AND c.relkind IN ('r', 'p')
              AND a.attnum > 0
              AND NOT a.attisdropped
        ), '[]'::json)
    )
)::text;

COMMIT;
"@

    $sqlDir = Join-Path ([System.IO.Path]::GetTempPath()) ("finvia-ev-sql-" + [Guid]::NewGuid().ToString('N'))
    $tempSql = Join-Path $sqlDir "evidence.sql"
    $sqlDirCreated = $false
    $tempSqlCreated = $false
    $proc = $null
    try {
        [Finvia.BackupNative.FsGuard]::NewRestrictedDirectoryExclusive($sqlDir)
        $sqlDirCreated = $true
        [Finvia.BackupNative.FsGuard]::WriteCreateOnlyUtf8File($tempSql, $sql)
        $tempSqlCreated = $true

        $psqlArgs = "-h $PgHost -p $PgPort -U $PgUser -d $databaseArgument -X -v ON_ERROR_STOP=1 -q -t -A -f `"$tempSql`""
        $proc = [Finvia.BackupNative.JobContainedProcess]::Start($PsqlPath, $psqlArgs)
        $stdoutText = ''
        $stderrText = ''
        $exitCode = $proc.RunAndDrainText($TimeoutSeconds * 1000, [ref]$stdoutText, [ref]$stderrText)

        if ($exitCode -ne 0) {
            $detail = ($stderrText + "`n" + $stdoutText).Trim()
            throw "Read-only PostgreSQL evidence collection failed (exit $exitCode): $detail"
        }

        $rawOut = @($stdoutText -split "`r?`n")
        $jsonLine = ($rawOut | Where-Object { $_ -and $_.ToString().Trim().StartsWith('{') } | Select-Object -Last 1)
        if (-not $jsonLine) {
            throw "PostgreSQL evidence query returned no JSON payload."
        }

        $payload = $jsonLine.ToString().Trim() | ConvertFrom-Json

        if ($payload.connection.currentDatabase -ne $targetExpectedDb) {
            throw "Connected database '$($payload.connection.currentDatabase)' does not match expected '$targetExpectedDb'."
        }
        if ($payload.connection.currentUser -ne $targetExpectedUser) {
            throw "Connected user '$($payload.connection.currentUser)' does not match expected '$targetExpectedUser'."
        }
        if ($payload.connection.serverAddr -ne $ExpectedServerAddr) {
            throw "Connected server address '$($payload.connection.serverAddr)' does not match expected '$ExpectedServerAddr'."
        }
        if ([int]$payload.connection.serverPort -ne $ExpectedServerPort) {
            throw "Connected server port '$($payload.connection.serverPort)' does not match expected '$ExpectedServerPort'."
        }
        if ($ExpectedIsolatedSystemIdentifier -cne '' -and
            ($null -eq $payload.connection.PSObject.Properties['systemIdentifier'] -or
                $payload.connection.systemIdentifier -cne $ExpectedIsolatedSystemIdentifier)) {
            throw 'Collected evidence did not attest the isolated M1 system identifier.'
        }
        if ([string]::IsNullOrWhiteSpace($payload.connection.databaseOwner)) {
            throw "Evidence collection did not return databaseOwner."
        }
        if ((-not ([bool]$payload.connection.rolsuper)) -and (-not ([bool]$payload.connection.rolbypassrls))) {
            throw "Connected role '$($payload.connection.currentUser)' lacks rolsuper and rolbypassrls; refusing potentially RLS-filtered evidence."
        }
        if ($payload.connection.rowSecurity -cne 'off') {
            throw "Expected row_security=off during evidence collection, got '$($payload.connection.rowSecurity)'."
        }
        if ($payload.connection.transactionReadOnly -ne 'on') {
            throw "Transaction was not read-only ('$($payload.connection.transactionReadOnly)')."
        }
        if ($payload.connection.transactionIsolation -ne 'repeatable read') {
            throw "Transaction isolation was not repeatable read ('$($payload.connection.transactionIsolation)')."
        }
        if ($payload.connection.timeZone -ne 'UTC') {
            throw "Transaction TimeZone was not UTC ('$($payload.connection.timeZone)')."
        }
        if ($payload.connection.clientEncoding -cne 'UTF8') {
            throw "Transaction client_encoding was not UTF8 ('$($payload.connection.clientEncoding)')."
        }
        if (-not [string]::IsNullOrWhiteSpace($SnapshotId) -and ($payload.connection.importedSnapshotId -cne $SnapshotId)) {
            throw "Imported snapshot mismatch: expected '$SnapshotId', got '$($payload.connection.importedSnapshotId)'."
        }
        if ($EvidenceOrigin -ceq 'PostRestoreVerification' -and -not [string]::IsNullOrWhiteSpace($payload.connection.importedSnapshotId)) {
            throw "PostRestoreVerification evidence must never claim an importedSnapshotId."
        }

        $expectedTables = @(Get-ExpectedM1Tables -Profile $ExpectedMigrationProfile)
        $digests = @($payload.tableDigests | Sort-Object -Property tableName)
        if ($digests.Count -ne $expectedTables.Count) {
            throw "Expected $($expectedTables.Count) table digests, got $($digests.Count)."
        }

        $actualNames = @($digests | ForEach-Object { $_.tableName })
        for ($i = 0; $i -lt $expectedTables.Count; $i++) {
            if ($actualNames[$i] -ne $expectedTables[$i]) {
                throw "Table digest inventory mismatch at index ${i}: expected '$($expectedTables[$i])', got '$($actualNames[$i])'."
            }
            if ([long]$digests[$i].rowCount -lt 0) {
                throw "Negative row count for '$($digests[$i].tableName)'."
            }
            if ($digests[$i].sha256 -notmatch '^[0-9a-f]{64}$') {
                throw "Malformed SHA-256 digest for '$($digests[$i].tableName)'."
            }
        }

        if ($normalizedMigrations.Count -gt 0) {
            $actualMigrations = @($payload.migrations)
            $expectedSorted = @($normalizedMigrations | Sort-Object)
            $actualSorted = @($actualMigrations | Sort-Object)
            if (($expectedSorted -join ',') -ne ($actualSorted -join ',')) {
                throw "Migration mismatch: expected [$($expectedSorted -join ', ')], got [$($actualSorted -join ', ')]."
            }
        }

        $canonicalDigestLines = @($digests | ForEach-Object { "$($_.tableName):$($_.rowCount):$($_.sha256)" })
        $aggregateSha256 = Get-Sha256HexFromString -Text ($canonicalDigestLines -join "`n")

        $evidence = [ordered]@{
            format           = 'finvia-postgres-evidence-v1'
            evidenceOrigin   = $EvidenceOrigin
            capturedAtUtc    = [DateTimeOffset]::UtcNow.ToString('o')
            connection       = $payload.connection
            migrations       = @($payload.migrations)
            tableDigests     = $digests
            aggregateSha256  = $aggregateSha256
            securityMetadata = $payload.securityMetadata
        }
        if ($ExpectedMigrationProfile -gt 0) {
            Assert-FinviaM1CatalogEvidence $payload $ExpectedSchemaCatalogSha256 'Collected evidence'
            $evidence['schemaCatalogSha256'] = $payload.schemaCatalogSha256
        }

        $jsonOut = $evidence | ConvertTo-Json -Depth 12
        Write-CreateOnlyUtf8File -Path $OutputPath -Content $jsonOut
        return $evidence
    }
    finally {
        if ($proc) {
            $proc.Dispose()
        }
        if ($tempSqlCreated -and [Finvia.BackupNative.FsGuard]::IsOwnedByCurrentUserRegularFile($tempSql)) {
            Remove-Item -LiteralPath $tempSql -Force -ErrorAction SilentlyContinue
        }
        if ($sqlDirCreated -and (Test-Path -LiteralPath $sqlDir)) {
            try { [System.IO.Directory]::Delete($sqlDir, $false) } catch {}
        }
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    if ([string]::IsNullOrWhiteSpace($Database)) {
        throw 'Parameter -Database is required.'
    }
    if ([string]::IsNullOrWhiteSpace($OutputPath)) {
        throw 'Parameter -OutputPath is required.'
    }
    $result = Invoke-FinviaPostgresEvidenceCollection `
        -Database $Database `
        -OutputPath $OutputPath `
        -PgHost $PgHost `
        -PgPort $PgPort `
        -PgUser $PgUser `
        -PsqlPath $PsqlPath `
        -EvidenceOrigin $EvidenceOrigin `
        -ExpectedDatabase $ExpectedDatabase `
        -ExpectedServerAddr $ExpectedServerAddr `
        -ExpectedServerPort $ExpectedServerPort `
        -ExpectedUser $ExpectedUser `
        -ExpectedMigrations $ExpectedMigrations `
        -SnapshotId $SnapshotId `
        -TimeoutSeconds $TimeoutSeconds

    Write-Output "POSTGRES_EVIDENCE_COLLECTED: db=$($result.connection.currentDatabase), origin=$($result.evidenceOrigin), tables=$($result.tableDigests.Count), aggregate_sha256=$($result.aggregateSha256), output=$OutputPath"
}
