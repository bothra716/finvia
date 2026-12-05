#requires -Version 5.1
<#
.SYNOPSIS
    Guarded owner-executed PostgreSQL backup restore verification into a new disposable database.

.DESCRIPTION
    BR-01..BR-05 & BR-11 compliant:
    - Protects eight databases from mutation and requires a finvia_ag01_verify name and the exact
      mode-specific authorization token. Existing verification targets may be checked read-only.
    - Verifies the actual address and port. The ordinary workflow uses 127.0.0.1:5432.
    - The isolated M1 acceptance fixture uses 127.0.0.1:55433 with a pinned system identifier.
    - Requires a superuser administrator for restore mode and creates the disposable target with
      CREATE DATABASE ... ALLOW_CONNECTIONS false, so no session can use the default PUBLIC
      CONNECT/TEMPORARY posture while the database ACL is being established.
    - Checks the exact owner-only database ACL in the transaction that enables connections. Runtime
      CONNECT is granted and checked only after pg_restore and read-only evidence verification succeed.
      The restore establishes database privileges separately from the contents restored by pg_restore.
    - Refuses target database-scoped settings, security labels, template status and non-default connection
      limits. Database comments, encoding, collation, locale provider and tablespace are outside the
      equivalence check.
    - Requires independently trusted -ExpectedArtifactSha256, verifies source archive and manifest,
      stages a temporary copy and verifies staging SHA-256 immediately before pg_restore (source untouched).
    - Requires independently trusted -ExpectedManifestSha256 for -VerifyExistingOnly and for BackupSnapshot
      verification, hashes the manifest bytes once and parses exactly those same bytes (F03).
    - Refuses -VerifyExistingOnly combined with -RemappedOwner before any external utility runs (F02).
    - Enforces the approved separated-role contract against complete current security evidence and fails
      closed: LOGIN/NOINHERIT/NOREPLICATION with no elevated attribute, no role memberships in either
      direction, no PUBLIC grant on database/schema/table/function, the exact eight-privilege table and
      column matrices, database CONNECT without CREATE/TEMPORARY, no grant options, no default privileges,
      no explicit column ACLs, no runtime ownership, and the exact approved relation inventory (F04/F05/F06).
    - Uses parameterized psql variables (-v) with zero SQL string interpolation.
    - Collects full read-only restored evidence via Get-FinviaPostgresBackupEvidence.ps1 and compares
      exact 16-table digest inventory + complete security metadata against -SourceEvidencePath.
    - Note on pg_dump scope: pg_dump (custom format) preserves in-database schema, table, column,
      function, default-privilege, RLS/FORCE RLS, policy, trigger, and ACL metadata, whereas
      cluster-wide metadata (pg_roles definitions, role memberships, pg_hba.conf, cluster GUCs)
      is NOT preserved by pg_dump and must be provisioned at the cluster level.
    - Emits POSTGRES_RESTORE_VERIFIED only after all assertions pass; never auto-drops on failure.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BackupPath,

    [Parameter(Mandatory)][string]$ManifestPath,

    [Parameter(Mandatory)][string]$SourceEvidencePath,

    [Parameter(Mandatory)][string]$ExpectedSourceDatabase,

    [Parameter(Mandatory)][string]$ExpectedSourceEvidenceSha256,

    [Parameter(Mandatory)][string]$ExpectedArtifactSha256,

    [string]$ExpectedManifestSha256 = '',

    [Parameter(Mandatory)][string]$TargetDatabase,

    [string]$ConfirmDisposableRestore = '',

    [switch]$VerifyExistingOnly,

    [string]$ConfirmExistingVerify = '',

    [string]$PostgresHost = '127.0.0.1',

    [int]$PostgresPort = 5432,

    [string]$ExpectedIsolatedSystemIdentifier = '',

    [string]$AdminUser = 'postgres',

    [string]$ExpectedServerAddr = '127.0.0.1',

    [string]$ExpectedRuntimeRole = 'finvia_app',

    [switch]$RemappedOwner,

    [string]$PostRestoreEvidenceOutputPath = '',

    [securestring]$AdminPassword,

    [string]$PsqlPath = 'C:\Program Files\PostgreSQL\18\bin\psql.exe',

    [string]$PgRestorePath = 'C:\Program Files\PostgreSQL\18\bin\pg_restore.exe',

    # Accepted for operator-script compatibility but no longer invoked: the target is created with
    # CREATE DATABASE ... ALLOW_CONNECTIONS false so the ACL is established before any connection.
    [string]$CreateDbPath = 'C:\Program Files\PostgreSQL\18\bin\createdb.exe',

    [string]$SqliteAssemblyPath = '',

    [IO.FileStream]$IsolatedTrustAnchor,

    [int]$ExpectedMigrationProfile = 0,

    [string]$ExpectedSchemaCatalogSha256 = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$evidenceScriptPath = Join-Path $PSScriptRoot 'Get-FinviaPostgresBackupEvidence.ps1'
if (-not (Test-Path -LiteralPath $evidenceScriptPath -PathType Leaf)) {
    throw "Missing evidence collector script at '$evidenceScriptPath'."
}
$savedPsqlPath = $PsqlPath
$savedExpectedServerAddr = $ExpectedServerAddr
. $evidenceScriptPath
$PsqlPath = $savedPsqlPath
$ExpectedServerAddr = $savedExpectedServerAddr

function Assert-DisposableRestoreTarget {
    param(
        [Parameter(Mandatory)][string]$DatabaseName,
        [Parameter(Mandatory)][string]$AuthorizationToken,
        [bool]$IsVerifyExistingOnly = $false
    )

    $protected = @(
        'finvia_test',
        'finvia_restore_check',
        'finvia_disposable_m1',
        'finvia_ag01_verify_20261202',
        'finvia_ag01_verify_m1_snapshot',
        'postgres',
        'template0',
        'template1'
    )
    if ([string]::IsNullOrWhiteSpace($DatabaseName)) {
        throw "Refusing protected or empty target database '$DatabaseName'."
    }

    # Protect these databases from mutation. The naming and exact-token checks below still apply
    # to read-only verification, including the two protected verification databases.
    if (-not $IsVerifyExistingOnly -and ($protected -contains $DatabaseName.ToLowerInvariant())) {
        throw "Refusing protected or empty target database '$DatabaseName'."
    }

    if ($DatabaseName -cnotmatch '^finvia_ag01_verify(_[a-z0-9_]+)?$' -or $DatabaseName.Length -gt 63) {
        throw "Target database '$DatabaseName' must match '^finvia_ag01_verify(_[a-z0-9_]+)?$'."
    }

    if ($IsVerifyExistingOnly) {
        $expectedAuth = "I_APPROVE_EXISTING_VERIFY_ON_$DatabaseName"
        if ($AuthorizationToken -cne $expectedAuth) {
            throw "Refusing existing verification without exact authorization token '$expectedAuth'."
        }
    }
    else {
        $expectedAuth = "I_APPROVE_DISPOSABLE_RESTORE_ON_$DatabaseName"
        if ($AuthorizationToken -cne $expectedAuth) {
            throw "Refusing restore without exact authorization token '$expectedAuth'."
        }
    }
}

function New-FinviaRestoreSqlFile {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Content
    )

    if ($ExpectedIsolatedSystemIdentifier -cne '') {
        $guard = Get-FinviaM1IdentitySql -SystemIdentifier $ExpectedIsolatedSystemIdentifier -Database 'postgres'
        $Content = "$guard`n$Content"
    }
    # A single normalised form keeps the generated SQL byte-identical on every host.
    [Finvia.BackupNative.FsGuard]::WriteCreateOnlyUtf8File($Path, ($Content -replace "`r`n", "`n"))
}

function Invoke-FinviaPsqlScript {
    param(
        [Parameter(Mandatory)][string]$SqlPath,
        [Parameter(Mandatory)][string]$DatabaseName,
        [Parameter(Mandatory)][string]$Phase,
        [hashtable]$Variables = @{}
    )

    # Nearest, dbname and role names travel to psql as -v variables; the SQL itself never concatenates them.
    $databaseArgument = Get-FinviaM1LibpqDatabase $DatabaseName $ExpectedIsolatedSystemIdentifier $IsolatedTrustAnchor
    $psqlArgs = @('-X', '-q', '-t', '-A', '-w', '-h', $PostgresHost, '-p', [string]$PostgresPort, '-U', $AdminUser, '-d', $databaseArgument, '-v', 'ON_ERROR_STOP=1')
    foreach ($variableName in @($Variables.Keys | Sort-Object)) {
        $psqlArgs += @('-v', ('{0}={1}' -f $variableName, [string]$Variables[$variableName]))
    }
    $psqlArgs += @('-f', $SqlPath)

    $prevErr = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $PsqlPath @psqlArgs 2>&1
        $exitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevErr
    }

    if ($exitCode -ne 0) {
        throw "$Phase failed (exit $exitCode): $($output -join ' ')"
    }
    return @($output)
}

function Get-FinviaCreateTargetSql {
    # CREATE DATABASE cannot run inside a transaction block. Bind identifiers through psql, then
    # record the OID of the new target for the subsequent guarded transactions.
    return @'
SELECT pg_catalog.format('CREATE DATABASE %I WITH TEMPLATE template0 OWNER %I ALLOW_CONNECTIONS false', :'target_db', :'owner_role') \gexec
SELECT oid FROM pg_catalog.pg_database WHERE datname = :'target_db' AND NOT datallowconn;
'@
}

function Get-FinviaDatabaseAclSql {
    param(
        [Parameter(Mandatory)]
        [ValidateSet('Establish', 'Enable', 'VerifyStaged', 'ReleaseRuntime', 'VerifyExisting', IgnoreCase = $false)]
        [string]$Phase
    )

    $transaction = 'BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;'
    $lock = ''
    $establish = ''
    $afterCheck = '    EXIT;'
    $enable = ''
    if ($Phase -in @('Establish', 'Enable', 'ReleaseRuntime')) {
        # Take the catalog lock in a separate statement before reading the ACL. It serializes changes
        # to pg_database (including GRANT and ALTER DATABASE) through the committed transition.
        $transaction = 'BEGIN TRANSACTION ISOLATION LEVEL READ COMMITTED READ WRITE;'
        $lock = 'LOCK TABLE pg_catalog.pg_database IN SHARE ROW EXCLUSIVE MODE;'
    }

    switch ($Phase) {
        'Establish' {
            $establish = @'
    IF v_target.datacl IS NOT NULL THEN
        RAISE EXCEPTION 'assertion failed: expected the new target to have the default ACL before initial establishment';
    END IF;
    EXECUTE format('REVOKE ALL ON DATABASE %I FROM PUBLIC', v_db);
    EXECUTE format('GRANT CONNECT, CREATE, TEMPORARY ON DATABASE %I TO %I', v_db, v_owner);
'@
        }
        'Enable' {
            $enable = "    EXECUTE format('ALTER DATABASE %I ALLOW_CONNECTIONS true', v_db);"
        }
        'ReleaseRuntime' {
            $afterCheck = @'
        EXIT WHEN v_runtime_connect;
        -- The staged ACL passed. Grant the planned runtime access, then check the final ACL before commit.
        EXECUTE format('GRANT CONNECT ON DATABASE %I TO %I', v_db, v_runtime);
        v_runtime_connect := true;
'@
        }
    }

    # psql does not substitute variables in dollar-quoted blocks. Bind inputs as transaction-local
    # settings and quote dynamic identifiers with format('%I'). Read-only phases contain no mutation SQL.
    $template = @'
__TRANSACTION__
SET LOCAL search_path = pg_catalog;
__LOCK__
SELECT set_config('finvia.target_db', :'target_db', true),
       set_config('finvia.target_oid', :'target_oid', true),
       set_config('finvia.owner_role', :'owner_role', true),
       set_config('finvia.runtime_role', :'runtime_role', true);
DO $finvia_db_acl$
DECLARE
    v_phase text := '__PHASE__';
    v_db text := current_setting('finvia.target_db');
    v_target_oid oid := NULLIF(current_setting('finvia.target_oid'), '')::oid;
    v_owner text := current_setting('finvia.owner_role');
    v_runtime text := current_setting('finvia.runtime_role');
    v_expect_connections boolean := v_phase NOT IN ('Establish', 'Enable');
    v_runtime_connect boolean := v_phase = 'VerifyExisting' AND v_runtime <> '';
    v_target pg_database%ROWTYPE;
    v_owner_oid oid;
    v_runtime_oid oid;
    v_acl aclitem[];
    v_acl_differs boolean;
BEGIN
    IF current_database() <> 'postgres' THEN
        RAISE EXCEPTION 'assertion failed: database ACL checks must run from the maintenance database';
    END IF;
    IF v_db !~ '^finvia_ag01_verify(_[a-z0-9_]+)?$' OR length(v_db) > 63 THEN
        RAISE EXCEPTION 'assertion failed: target is not an authorized disposable database name';
    END IF;
    IF v_phase <> 'VerifyExisting' AND
       v_db IN ('finvia_test', 'finvia_restore_check', 'finvia_disposable_m1',
                'finvia_ag01_verify_20261202', 'finvia_ag01_verify_m1_snapshot',
                'postgres', 'template0', 'template1') THEN
        RAISE EXCEPTION 'assertion failed: % is a protected database', v_db;
    END IF;

    SELECT d.* INTO v_target FROM pg_database d WHERE d.datname = v_db;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'assertion failed: target database % does not exist', v_db;
    END IF;
    IF v_phase <> 'VerifyExisting' AND v_target.oid IS DISTINCT FROM v_target_oid THEN
        RAISE EXCEPTION 'assertion failed: target database OID does not match the database created by this run';
    END IF;
    IF v_target.datallowconn IS DISTINCT FROM v_expect_connections THEN
        RAISE EXCEPTION 'assertion failed: target database connection state does not match the required phase';
    END IF;
    IF v_target.datistemplate OR v_target.datconnlimit <> -1 THEN
        RAISE EXCEPTION 'assertion failed: target must be a non-template database with the default connection limit';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_db_role_setting s WHERE s.setdatabase = v_target.oid AND cardinality(s.setconfig) > 0) THEN
        RAISE EXCEPTION 'assertion failed: unsupported database-scoped settings on the target';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_shseclabel l WHERE l.classoid = 'pg_database'::regclass AND l.objoid = v_target.oid) THEN
        RAISE EXCEPTION 'assertion failed: unsupported database security labels on the target';
    END IF;

    SELECT r.oid INTO v_owner_oid FROM pg_roles r WHERE r.rolname = v_owner;
    IF v_owner_oid IS NULL OR v_target.datdba <> v_owner_oid THEN
        RAISE EXCEPTION 'assertion failed: unexpected database owner, expected %', v_owner;
    END IF;
    IF v_runtime <> '' THEN
        SELECT r.oid INTO v_runtime_oid FROM pg_roles r WHERE r.rolname = v_runtime;
        IF v_runtime_oid IS NULL OR v_runtime_oid = v_owner_oid THEN
            RAISE EXCEPTION 'assertion failed: runtime role must exist and differ from the owner';
        END IF;
        IF EXISTS (SELECT 1 FROM pg_auth_members m
                   WHERE m.member IN (v_owner_oid, v_runtime_oid) OR m.roleid IN (v_owner_oid, v_runtime_oid)) THEN
            RAISE EXCEPTION 'assertion failed: role membership involving the owner or runtime role';
        END IF;
    ELSIF v_phase = 'ReleaseRuntime' THEN
        RAISE EXCEPTION 'assertion failed: a runtime role is required for release';
    END IF;

__ESTABLISH__
    LOOP
        SELECT d.datacl INTO v_acl FROM pg_database d WHERE d.oid = v_target.oid;
        WITH expected_acl(grantor, grantee, privilege_type, is_grantable) AS (
            SELECT v_owner_oid, v_owner_oid, p.privilege_type, false
            FROM unnest(ARRAY['CONNECT', 'CREATE', 'TEMPORARY']) AS p(privilege_type)
            UNION ALL
            SELECT v_owner_oid, v_runtime_oid, 'CONNECT', false WHERE v_runtime_connect
        ), actual_acl AS (
            SELECT a.grantor, a.grantee, a.privilege_type, a.is_grantable FROM aclexplode(v_acl) a
        ), differences AS (
            (SELECT * FROM actual_acl EXCEPT ALL SELECT * FROM expected_acl)
            UNION ALL
            (SELECT * FROM expected_acl EXCEPT ALL SELECT * FROM actual_acl)
        )
        SELECT EXISTS (SELECT 1 FROM differences) INTO v_acl_differs;

        IF v_acl IS NULL OR v_acl_differs THEN
            RAISE EXCEPTION 'assertion failed: target does not match the exact database ACL contract (%)', v_phase;
        END IF;
        IF NOT has_database_privilege(v_owner_oid, v_target.oid, 'CONNECT')
           OR NOT has_database_privilege(v_owner_oid, v_target.oid, 'CREATE')
           OR NOT has_database_privilege(v_owner_oid, v_target.oid, 'TEMPORARY') THEN
            RAISE EXCEPTION 'assertion failed: owner lacks an effective database privilege';
        END IF;
        IF v_runtime_oid IS NOT NULL AND (
           has_database_privilege(v_runtime_oid, v_target.oid, 'CONNECT') IS DISTINCT FROM v_runtime_connect
           OR has_database_privilege(v_runtime_oid, v_target.oid, 'CREATE')
           OR has_database_privilege(v_runtime_oid, v_target.oid, 'TEMPORARY')
           OR has_database_privilege(v_runtime_oid, v_target.oid, 'CONNECT WITH GRANT OPTION')) THEN
            RAISE EXCEPTION 'assertion failed: unexpected effective runtime database privileges';
        END IF;

__AFTER_CHECK__
    END LOOP;
__ENABLE__
END;
$finvia_db_acl$;
COMMIT;
'@
    $sql = $template.Replace('__TRANSACTION__', $transaction).Replace('__LOCK__', $lock)
    $sql = $sql.Replace('__PHASE__', $Phase).Replace('__ESTABLISH__', $establish)
    return $sql.Replace('__AFTER_CHECK__', $afterCheck).Replace('__ENABLE__', $enable)
}

function Assert-RestrictedStagingDirectoryAcl {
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
            throw "Staging directory '$Path' grants unexpected ACL access to '$($rule.IdentityReference)' (expected only '$currentUserSid')."
        }
        if ($rule.AccessControlType -ne [System.Security.AccessControl.AccessControlType]::Allow) {
            throw "Staging directory '$Path' contains non-Allow ACL rule."
        }
    }
}

function New-RestrictedStagingDirectory {
    param([Parameter(Mandatory)][string]$Path)

    [Finvia.BackupNative.FsGuard]::NewRestrictedDirectoryExclusive($Path)
}

function Get-BytesSha256Hex {
    param([byte[]]$Bytes = @())
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        return ([System.BitConverter]::ToString($sha.ComputeHash($Bytes))).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }
}

function Get-FileSha256Hex {
    param([Parameter(Mandatory)][string]$Path)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $hash = $sha.ComputeHash($stream)
        return ([System.BitConverter]::ToString($hash)).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $stream.Dispose()
        $sha.Dispose()
    }
}

function ConvertTo-CanonicalMetadataJson {
    param($Value)
    return ($Value | ConvertTo-Json -Depth 12 -Compress)
}

function Assert-EvidenceFields {
    param($Record, [string]$Path, [hashtable]$Fields)

    if ($Record -isnot [pscustomobject]) {
        throw "$Path must be a JSON object."
    }
    foreach ($name in $Fields.Keys) {
        $property = $Record.PSObject.Properties[$name]
        if ($null -eq $property -or $property.Name -cne $name -or $null -eq $property.Value) {
            throw "$Path.$name is missing or null."
        }
        $value = $property.Value
        $rule = $Fields[$name]
        if ($rule -is [array]) {
            if ($value -isnot [string] -or $value -cnotin $rule) {
                throw "$Path.$name must be one of [$($rule -join ', ')]."
            }
            continue
        }
        $valid = switch ($rule) {
            'object' { $value -is [pscustomobject] }
            'array' { $value -is [array] }
            'non-empty array' { $value -is [array] -and $value.Count -gt 0 }
            'text' { $value -is [string] }
            'string' { $value -is [string] -and -not [string]::IsNullOrEmpty($value) }
            'non-blank string' { $value -is [string] -and -not [string]::IsNullOrWhiteSpace($value) }
            'boolean' { $value -is [bool] }
            'integer' { ($value -is [int] -or $value -is [long]) -and $value -ge 0 }
            'SHA-256' { $value -is [string] -and $value -match '\A[0-9a-f]{64}\z' }
            'UTC timestamp' {
                $timestamp = [DateTimeOffset]::MinValue
                $value -is [string] -and $value -cmatch '\A\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d{1,7})?(?:Z|\+00:00)\z' -and
                    [DateTimeOffset]::TryParse($value, [Globalization.CultureInfo]::InvariantCulture,
                    [Globalization.DateTimeStyles]::None, [ref]$timestamp)
            }
            default { throw "Unknown evidence field type '$rule'." }
        }
        if (-not $valid) {
            throw "$Path.$name contains malformed $rule evidence."
        }
    }
}

function Assert-EvidenceRecords {
    param($Rows, [string]$Path, [hashtable]$Fields, [string[]]$Identity = @())

    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
    for ($i = 0; $i -lt $Rows.Count; $i++) {
        $row = $Rows[$i]
        Assert-EvidenceFields $row "$Path[$i]" $Fields
        if ($Identity.Count -gt 0) {
            $key = ConvertTo-Json -InputObject @($Identity | ForEach-Object { $row.PSObject.Properties[$_].Value }) -Compress
            if (-not $seen.Add($key)) {
                throw "$Path[$i] duplicates an evidence record."
            }
        }
    }
}

function Assert-EvidenceStrings {
    param($Values, [string]$Path, [switch]$Distinct)

    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
    for ($i = 0; $i -lt $Values.Count; $i++) {
        if ($Values[$i] -isnot [string] -or [string]::IsNullOrEmpty($Values[$i])) {
            throw "$Path[$i] must be a non-empty JSON string."
        }
        if ($Distinct -and -not $seen.Add($Values[$i])) {
            throw "$Path[$i] duplicates an evidence value."
        }
    }
}

function Assert-PostgresAclEvidence {
    param($Entry, [string]$Path, [string]$ObjectKind, [switch]$Historical, [switch]$DefaultPrivileges)

    $fields = @{}
    $hasRawAcl = $null -ne $Entry.PSObject.Properties['acl']
    $hasState = $null -ne $Entry.PSObject.Properties['aclState']
    $hasTuples = $null -ne $Entry.PSObject.Properties['aclTuples']
    if ((-not $Historical -and $ObjectKind -cne 'd') -or $hasRawAcl) { $fields['acl'] = 'text' }
    if (-not $Historical -or $hasState) {
        $fields['aclState'] = @('explicit', 'explicit_empty')
        if ($ObjectKind -cne 'c') { $fields['aclState'] += 'default' }
    }
    if (-not $Historical -or $hasTuples) { $fields['aclTuples'] = 'array' }
    Assert-EvidenceFields $Entry $Path $fields

    $state = if ($hasState) { $Entry.aclState } else { '' }
    if ($state -ceq 'explicit_empty' -and $hasRawAcl -and $Entry.acl -cne '') {
        throw "$Path.acl contradicts aclState 'explicit_empty'."
    }
    if (-not $hasTuples) {
        if ($state -cne 'explicit_empty' -and (-not $hasRawAcl -or [string]::IsNullOrWhiteSpace($Entry.acl))) {
            throw "$Path.acl is missing or ambiguous legacy empty ACL evidence."
        }
        return
    }
    $emptyTuples = $Entry.aclTuples.Count -eq 0
    if (($state -ceq 'explicit_empty' -and -not $emptyTuples) -or
        ($emptyTuples -and ($state -ceq 'explicit' -or ($state -ceq 'default' -and -not $DefaultPrivileges)))) {
        throw "$Path.aclTuples contradict aclState '$state'."
    }
    if (-not $Historical -and $hasRawAcl -and
        ([string]::IsNullOrWhiteSpace($Entry.acl) -ne $emptyTuples)) {
        throw "$Path.acl contradicts the emptiness of aclTuples."
    }
    $privileges = @(switch -CaseSensitive ($ObjectKind) {
        'c' { 'SELECT', 'INSERT', 'UPDATE', 'REFERENCES' }
        'd' { 'CONNECT', 'CREATE', 'TEMPORARY' }
        'f' { 'EXECUTE' }
        'L' { 'SELECT', 'UPDATE' }
        'n' { 'CREATE', 'USAGE' }
        'r' { 'SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER', 'MAINTAIN' }
        'S' { 'SELECT', 'UPDATE', 'USAGE' }
        'T' { 'USAGE' }
    })
    Assert-EvidenceRecords $Entry.aclTuples "$Path.aclTuples" @{
        grantor = 'string'; granteeKind = @('public', 'role'); grantee = 'string'
        privilegeType = $privileges; isGrantable = 'boolean'
    } @('grantor', 'granteeKind', 'grantee', 'privilegeType')
    for ($i = 0; $i -lt $Entry.aclTuples.Count; $i++) {
        $tuple = $Entry.aclTuples[$i]
        if ($tuple.granteeKind -ceq 'public' -and $tuple.grantee -cne 'PUBLIC') {
            throw "$Path.aclTuples[$i].grantee must be 'PUBLIC' when granteeKind is 'public'."
        }
    }
}

function Assert-RoleMembershipEvidence {
    param($RoleSecurity, [string]$Path)

    Assert-EvidenceFields $RoleSecurity $Path @{ roleMemberships = 'array' }
    Assert-EvidenceRecords $RoleSecurity.roleMemberships "$Path.roleMemberships" @{
        role = 'string'; member = 'string'; grantor = 'string'
        adminOption = 'boolean'; inheritOption = 'boolean'; setOption = 'boolean'
    } @('role', 'member', 'grantor')
}

function Assert-PostgresSecurityEvidence {
    param($Security, [string]$Path, [switch]$Historical)

    Assert-EvidenceFields $Security $Path @{
        schemaOwnership = 'object'
        tables = 'non-empty array'; columnAcls = 'array'; functions = 'non-empty array'; defaultPrivileges = 'array'
        policies = 'non-empty array'; triggers = 'non-empty array'
    }
    Assert-EvidenceFields $Security.schemaOwnership "$Path.schemaOwnership" @{ schemaName = @('public'); owner = 'string' }
    Assert-PostgresAclEvidence $Security.schemaOwnership "$Path.schemaOwnership" 'n' -Historical:$Historical

    foreach ($group in @(
        @{ Name = 'tables'; Kind = 'r'; Key = @('tableName'); Fields = @{ tableName = 'string'; owner = 'string'; rowSecurityEnabled = 'boolean'; forceRowSecurity = 'boolean' } },
        @{ Name = 'columnAcls'; Kind = 'c'; Key = @('tableName', 'columnName'); Fields = @{ tableName = 'string'; columnName = 'string' } },
        @{ Name = 'functions'; Kind = 'f'; Key = @('functionName', 'identityArgs'); Fields = @{ functionName = 'string'; identityArgs = 'text'; owner = 'string'; securityDefiner = 'boolean'; definition = 'non-blank string' } },
        @{ Name = 'defaultPrivileges'; Key = @('roleName', 'schemaName', 'objType'); Fields = @{ roleName = 'string'; schemaName = @('', 'public'); objType = @('r', 'S', 'f', 'T', 'n', 'L') } }
    )) {
        $name = $group.Name
        $rows = $Security.$name
        Assert-EvidenceRecords $rows "$Path.$name" $group.Fields $group.Key
        $defaults = $name -ceq 'defaultPrivileges'
        for ($i = 0; $i -lt $rows.Count; $i++) {
            $kind = if ($defaults) { $rows[$i].objType } else { $group.Kind }
            Assert-PostgresAclEvidence $rows[$i] "$Path.$name[$i]" $kind -Historical:$Historical -DefaultPrivileges:$defaults
        }
    }
    Assert-EvidenceRecords $Security.policies "$Path.policies" @{
        tableName = 'string'; policyName = 'string'; permissive = @('PERMISSIVE', 'RESTRICTIVE'); roles = 'array'
        cmd = @('ALL', 'SELECT', 'INSERT', 'UPDATE', 'DELETE'); qual = 'text'; withCheck = 'text'
    } @('tableName', 'policyName')
    for ($i = 0; $i -lt $Security.policies.Count; $i++) {
        Assert-EvidenceStrings $Security.policies[$i].roles "$Path.policies[$i].roles"
    }
    Assert-EvidenceRecords $Security.triggers "$Path.triggers" @{
        tableName = 'string'; triggerName = 'string'; enabledState = @('O', 'D', 'R', 'A'); definition = 'non-blank string'
    } @('tableName', 'triggerName')

    $additive = @{
        databaseSecurity = 'object'; roleSecurity = 'object'; objectInventory = 'object'
        effectiveTablePrivileges = 'array'; effectiveColumnPrivileges = 'array'
    }
    foreach ($name in $additive.Keys) {
        if (-not $Historical -or $null -ne $Security.PSObject.Properties[$name]) {
            Assert-EvidenceFields $Security $Path @{ $name = $additive[$name] }
        }
    }
    if ($null -ne $Security.PSObject.Properties['databaseSecurity']) {
        Assert-EvidenceFields $Security.databaseSecurity "$Path.databaseSecurity" @{ owner = 'string' }
        Assert-PostgresAclEvidence $Security.databaseSecurity "$Path.databaseSecurity" 'd'
    }
    if ($null -ne $Security.PSObject.Properties['roleSecurity']) {
        $roles = $Security.roleSecurity
        Assert-EvidenceFields $roles "$Path.roleSecurity" @{ roles = 'array'; databaseConnectRoles = 'array' }
        Assert-RoleMembershipEvidence $roles "$Path.roleSecurity"
        Assert-EvidenceRecords $roles.roles "$Path.roleSecurity.roles" @{
            rolname = 'string'; rolsuper = 'boolean'; rolinherit = 'boolean'; rolcreaterole = 'boolean'
            rolcreatedb = 'boolean'; rolcanlogin = 'boolean'; rolreplication = 'boolean'; rolbypassrls = 'boolean'
        } @('rolname')
        Assert-EvidenceRecords $roles.databaseConnectRoles "$Path.roleSecurity.databaseConnectRoles" @{
            rolname = 'string'; hasConnect = 'boolean'; hasCreate = 'boolean'; hasTemp = 'boolean'
        } @('rolname')
    }
    if ($null -ne $Security.PSObject.Properties['objectInventory']) {
        $inventory = $Security.objectInventory
        Assert-EvidenceFields $inventory "$Path.objectInventory" @{ relations = 'non-empty array'; procedures = 'non-empty array' }
        Assert-EvidenceRecords $inventory.relations "$Path.objectInventory.relations" @{
            name = 'string'; relkind = @('r', 'p', 'v', 'm', 'f', 'S'); owner = 'string'
        } @('name')
        Assert-EvidenceRecords $inventory.procedures "$Path.objectInventory.procedures" @{
            name = 'string'; identityArgs = 'text'; prokind = @('f', 'p', 'a', 'w'); owner = 'string'
        } @('name', 'identityArgs')
    }
    if ($null -ne $Security.PSObject.Properties['effectiveTablePrivileges']) {
        Assert-EvidenceRecords $Security.effectiveTablePrivileges "$Path.effectiveTablePrivileges" @{
            tableName = 'string'; role = 'string'; SELECT = 'boolean'; INSERT = 'boolean'; UPDATE = 'boolean'
            DELETE = 'boolean'; TRUNCATE = 'boolean'; REFERENCES = 'boolean'; TRIGGER = 'boolean'; MAINTAIN = 'boolean'
        } @('tableName', 'role')
    }
    if ($null -ne $Security.PSObject.Properties['effectiveColumnPrivileges']) {
        Assert-EvidenceRecords $Security.effectiveColumnPrivileges "$Path.effectiveColumnPrivileges" @{
            tableName = 'string'; columnName = 'string'; role = 'string'
            SELECT = 'boolean'; INSERT = 'boolean'; UPDATE = 'boolean'; REFERENCES = 'boolean'
        } @('tableName', 'columnName', 'role')
    }
}

function Assert-SeparatedEvidenceCoverage {
    param($Security, [string]$Path, [int]$Profile = 0)

    $tables = @(Get-ExpectedM1Tables -Profile $Profile)
    $roles = @('finvia_owner', 'finvia_app')
    foreach ($table in $tables) {
        if ($Security.tables.tableName -cnotcontains $table) {
            throw "$Path.tables omits '$table'."
        }
        if ($Security.objectInventory.relations.name -cnotcontains $table) {
            throw "$Path.objectInventory.relations omits '$table'."
        }
    }
    if ($Security.objectInventory.procedures.name -cnotcontains 'plt_audit_event_append_only') {
        throw "$Path.objectInventory.procedures omits the append-only audit function."
    }
    foreach ($role in $roles) {
        if ($Security.roleSecurity.roles.rolname -cnotcontains $role) {
            throw "$Path.roleSecurity.roles omits '$role'."
        }
        if ($Security.roleSecurity.databaseConnectRoles.rolname -cnotcontains $role) {
            throw "$Path.roleSecurity.databaseConnectRoles omits '$role'."
        }
    }
    foreach ($name in @('effectiveTablePrivileges', 'effectiveColumnPrivileges')) {
        foreach ($row in $Security.$name) {
            if ($tables -cnotcontains $row.tableName -or $roles -cnotcontains $row.role) {
                throw "$Path.$name contains a row outside the separated-role inventory."
            }
        }
    }
    # Type and uniqueness checks already establish an upper bound of one row per role and object.
    if ($Security.effectiveTablePrivileges.Count -ne ($tables.Count * $roles.Count)) {
        throw "$Path.effectiveTablePrivileges must cover both roles on every approved table."
    }
    $columnKeys = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
    $coveredTables = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
    foreach ($row in $Security.effectiveColumnPrivileges) {
        [void]$columnKeys.Add("$($row.tableName)/$($row.columnName)")
        [void]$coveredTables.Add($row.tableName)
    }
    if ($coveredTables.Count -ne $tables.Count -or $Security.effectiveColumnPrivileges.Count -ne ($columnKeys.Count * $roles.Count)) {
        throw "$Path.effectiveColumnPrivileges must cover both roles for each column and every approved table."
    }
    if ($Profile -gt 0 -and (
        $columnKeys.Contains('sec_session/family_id') -ne ($Profile -ge 4) -or
        $columnKeys.Contains('plt_command_idempotency/request_hash') -ne ($Profile -ge 5))) {
        throw "$Path.effectiveColumnPrivileges does not match the migration profile's session and idempotency columns."
    }
}

function Assert-PostgresRestoreEvidence {
    param(
        $Evidence, [string]$Path, [switch]$SeparatedRoles,
        [int]$ExpectedServerPort = 5432, [string]$ExpectedIsolatedSystemIdentifier = '',
        [int]$ExpectedMigrationProfile = 0, [string]$ExpectedSchemaCatalogSha256 = ''
    )

    # The live collector returns the envelope as an ordered dictionary. Its nested records are parsed JSON objects.
    if ($Evidence -is [System.Collections.IDictionary]) { $Evidence = [pscustomobject]$Evidence }
    Assert-EvidenceFields $Evidence $Path @{
        format = 'string'; evidenceOrigin = 'string'; connection = 'object'; securityMetadata = 'object'
        migrations = 'non-empty array'; tableDigests = 'non-empty array'; aggregateSha256 = 'SHA-256'
    }
    if ($ExpectedMigrationProfile -gt 0) {
        Assert-FinviaM1CatalogEvidence $Evidence $ExpectedSchemaCatalogSha256 $Path
    }
    elseif ($null -ne $Evidence.PSObject.Properties['schemaCatalogSha256']) {
        throw "$Path is catalog-bound and requires the explicit profile and trusted catalog SHA-256."
    }
    if ($Evidence.format -cne 'finvia-postgres-evidence-v1') {
        throw "Unexpected $Path.format '$($Evidence.format)'."
    }
    if ($Path -ceq 'SourceEvidence' -and $Evidence.evidenceOrigin -cnotin @('BackupSnapshot', 'PreservedSourcePostHoc')) {
        throw "Evidence origin mismatch: unsupported $Path.evidenceOrigin '$($Evidence.evidenceOrigin)'."
    }
    if ($Path -ceq 'RestoredEvidence' -and $Evidence.evidenceOrigin -cne 'PostRestoreVerification') {
        throw "$Path.evidenceOrigin is invalid. Restored evidence origin must be 'PostRestoreVerification'."
    }
    $historical = $Evidence.evidenceOrigin -ceq 'PreservedSourcePostHoc'
    if (-not $historical -or $null -ne $Evidence.PSObject.Properties['capturedAtUtc']) {
        Assert-EvidenceFields $Evidence $Path @{ capturedAtUtc = 'UTC timestamp' }
    }
    Assert-EvidenceFields $Evidence.connection "$Path.connection" @{ currentDatabase = 'string'; databaseOwner = 'string' }
    $sessionFields = @{
        currentUser = 'string'; sessionUser = 'string'; rolsuper = 'boolean'; rolbypassrls = 'boolean'
        rowSecurity = @('off'); importedSnapshotId = 'text'; serverAddr = @('127.0.0.1'); serverPort = 'integer'
        serverVersion = 'non-blank string'; timeZone = @('UTC'); clientEncoding = @('UTF8')
        transactionReadOnly = @('on'); transactionIsolation = @('repeatable read')
    }
    foreach ($name in $sessionFields.Keys) {
        if (-not $historical -or $null -ne $Evidence.connection.PSObject.Properties[$name]) {
            Assert-EvidenceFields $Evidence.connection "$Path.connection" @{ $name = $sessionFields[$name] }
        }
    }
    $connection = $Evidence.connection
    if ($null -ne $connection.PSObject.Properties['serverPort'] -and $connection.serverPort -ne $ExpectedServerPort) {
        throw "$Path.connection.serverPort must be $ExpectedServerPort."
    }
    if ($ExpectedIsolatedSystemIdentifier -cne '') {
        Assert-EvidenceFields $connection "$Path.connection" @{ systemIdentifier = 'string' }
        if ($connection.systemIdentifier -cne $ExpectedIsolatedSystemIdentifier) {
            throw "$Path.connection.systemIdentifier does not attest the isolated M1 cluster."
        }
    }
    if ($null -ne $connection.PSObject.Properties['rolsuper'] -and $null -ne $connection.PSObject.Properties['rolbypassrls'] -and
        -not ($connection.rolsuper -or $connection.rolbypassrls)) {
        throw "$Path.connection.rolsuper or $Path.connection.rolbypassrls must be true for unfiltered evidence."
    }
    if ($Evidence.evidenceOrigin -ceq 'BackupSnapshot') {
        if ($connection.importedSnapshotId -notmatch '\A[0-9a-f]+-[0-9a-f]+-[0-9]+\z') {
            throw "BackupSnapshot source evidence requires a valid importedSnapshotId in $Path.connection.importedSnapshotId."
        }
    }
    elseif ($null -ne $connection.PSObject.Properties['importedSnapshotId'] -and $connection.importedSnapshotId -cne '') {
        throw "$Path.connection.importedSnapshotId must be empty for '$($Evidence.evidenceOrigin)'."
    }
    Assert-EvidenceStrings $Evidence.migrations "$Path.migrations" -Distinct
    Assert-EvidenceRecords $Evidence.tableDigests "$Path.tableDigests" @{
        tableName = 'string'; rowCount = 'integer'; sha256 = 'SHA-256'
    }
    Assert-PostgresSecurityEvidence $Evidence.securityMetadata "$Path.securityMetadata" -Historical:$historical
    if ($null -ne $Evidence.securityMetadata.PSObject.Properties['databaseSecurity'] -and
        $Evidence.securityMetadata.databaseSecurity.owner -cne $connection.databaseOwner) {
        throw "$Path.securityMetadata.databaseSecurity.owner disagrees with connection.databaseOwner."
    }
    if ($SeparatedRoles -or $Evidence.evidenceOrigin -ceq 'BackupSnapshot') {
        Assert-SeparatedEvidenceCoverage $Evidence.securityMetadata "$Path.securityMetadata" $ExpectedMigrationProfile
    }
}

function Test-DigestInventory {
    param(
        [Parameter(Mandatory)]$Digests,
        [Parameter(Mandatory)][string]$Label,
        [int]$Profile = 0
    )

    $expectedTables = @(Get-ExpectedM1Tables -Profile $Profile | Sort-Object)
    $list = @($Digests)
    if ($list.Count -ne $expectedTables.Count) {
        throw "$Label table digest count mismatch: expected $($expectedTables.Count), actual $($list.Count)."
    }

    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
    $byName = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([System.StringComparer]::Ordinal)

    foreach ($item in $list) {
        $tbl = [string]$item.tableName
        if ([string]::IsNullOrWhiteSpace($tbl)) {
            throw "$Label contains a digest record with empty tableName."
        }
        if (-not $seen.Add($tbl)) {
            throw "$Label contains duplicate digest record for '$tbl'."
        }
        $countVal = [long]$item.rowCount
        if ($countVal -lt 0 -or ([double]$item.rowCount -ne [double]$countVal)) {
            throw "$Label contains invalid rowCount '$($item.rowCount)' for '$tbl'."
        }
        $hashVal = [string]$item.sha256
        if ($hashVal -cnotmatch '\A[0-9a-f]{64}\z') {
            throw "$Label contains malformed SHA-256 '$hashVal' for '$tbl'."
        }
        $byName[$tbl] = $item
    }

    $actualNames = @($byName.Keys | Sort-Object)
    for ($i = 0; $i -lt $expectedTables.Count; $i++) {
        if ($actualNames[$i] -cne $expectedTables[$i]) {
            throw "$Label table digest inventory mismatch: expected '$($expectedTables[$i])', actual '$($actualNames[$i])'."
        }
    }

    $canonicalLines = @($expectedTables | ForEach-Object {
            $d = $byName[$_]
            "{0}:{1}:{2}" -f $_, [long]$d.rowCount, [string]$d.sha256
        })
    $aggregate = Get-Sha256HexFromString -Text ($canonicalLines -join "`n")

    return [pscustomobject]@{
        ByName    = $byName
        Aggregate = $aggregate
    }
}

function Assert-AclGrantableBoolean {
    <#
    .SYNOPSIS
        Requires isGrantable to be an actual JSON boolean, in native and supplied ACL tuples alike.

    .DESCRIPTION
        PostgreSQL's aclexplode emits a real boolean, and a canonical tuple set is JSON, so "true", 1,
        an empty array, an object, a missing property and null are all malformed evidence rather than
        truthy or falsy values. Nothing here coerces: a string is never converted to a boolean.
    #>
    param(
        [Parameter(Mandatory)]$Tuple,
        [Parameter(Mandatory)][string]$ObjectLabel,
        [Parameter(Mandatory)][string]$Origin
    )

    $property = $Tuple.PSObject.Properties['isGrantable']
    if ($null -eq $property) {
        throw "Malformed ACL tuple on '$ObjectLabel': $Origin tuple is missing isGrantable."
    }

    $value = $property.Value
    if ($value -is [bool]) {
        return
    }

    $actualType = if ($null -eq $value) { 'null' } else { $value.GetType().Name }
    throw ("Malformed ACL tuple on '{0}': {1} isGrantable must be a JSON boolean, got {2} ('{3}')." -f
        $ObjectLabel, $Origin, $actualType, [string]$value)
}

function Resolve-ObjectAclTuples {
    param(
        [Parameter(Mandatory)]$Entry,
        [Parameter(Mandatory)][string]$ObjectLabel,
        [string]$PsqlPath = '',
        [string]$PostgresHost = '127.0.0.1',
        [int]$PostgresPort = 5432,
        [string]$AdminUser = 'postgres',
        [string]$TargetDatabase = 'postgres'
    )

    $hasTuples = ($null -ne $Entry.PSObject.Properties['aclTuples'])
    $hasState = ($null -ne $Entry.PSObject.Properties['aclState'])
    if ($hasState -and $Entry.aclState -isnot [string]) {
        throw "Malformed aclState on '$ObjectLabel': expected a JSON string."
    }
    if ($null -ne $Entry.PSObject.Properties['acl'] -and $Entry.acl -isnot [string]) {
        throw "Malformed acl on '$ObjectLabel': expected a JSON string."
    }
    $aclState = if ($hasState) { [string]$Entry.aclState } else { '' }

    $knownAclStates = @('', 'default', 'explicit', 'explicit_empty')
    if ($aclState -cnotin $knownAclStates) {
        throw "Unrecognized aclState '$aclState' on '$ObjectLabel' (expected default, explicit or explicit_empty)."
    }

    if ($hasTuples) {
        if ($null -eq $Entry.aclTuples) {
            throw "Malformed aclTuples (null) on '$ObjectLabel'."
        }
        if ($Entry.aclTuples -isnot [array]) {
            throw "Malformed aclTuples on '$ObjectLabel': expected a JSON array."
        }
        if ([string]::IsNullOrWhiteSpace($aclState)) { $aclState = 'explicit' }
        if ($aclState -ceq 'explicit_empty' -and @($Entry.aclTuples).Count -gt 0) {
            throw "Contradictory ACL evidence on '$ObjectLabel': aclState='explicit_empty' with $(@($Entry.aclTuples).Count) tuple(s)."
        }
        foreach ($tp in @($Entry.aclTuples)) {
            Assert-EvidenceFields $tp "Malformed ACL tuple on '$ObjectLabel'" @{
                grantor = 'string'; granteeKind = 'string'; grantee = 'string'; privilegeType = 'string'
            }
            if ($tp.granteeKind -cnotin @('public', 'role') -or ($tp.granteeKind -ceq 'public' -and $tp.grantee -cne 'PUBLIC')) {
                throw "Malformed ACL tuple on '$ObjectLabel'."
            }
            Assert-AclGrantableBoolean -Tuple $tp -ObjectLabel $ObjectLabel -Origin 'supplied aclTuples'
        }
        $sorted = @($Entry.aclTuples | Sort-Object grantor, granteeKind, grantee, privilegeType, isGrantable)
        return [pscustomobject]@{ AclState = $aclState; Tuples = $sorted }
    }

    if ($aclState -ceq 'explicit_empty') {
        return [pscustomobject]@{ AclState = 'explicit_empty'; Tuples = @() }
    }

    if ($PostgresPort -eq 55433) {
        throw 'Isolated M1 recovery requires collected ACL tuples and cannot connect through the legacy ACL parser.'
    }
    $aclText = if ($null -ne $Entry.PSObject.Properties['acl']) { $Entry.acl } else { '' }
    if ([string]::IsNullOrWhiteSpace($aclText)) {
        throw "Ambiguous legacy empty ACL on '$ObjectLabel': cannot distinguish NULL/default from explicitly empty '{}' without aclState/aclTuples."
    }

    if ([string]::IsNullOrWhiteSpace($PsqlPath) -or -not (Test-Path -LiteralPath $PsqlPath -PathType Leaf)) {
        throw "Cannot canonicalize legacy non-empty ACL on '$ObjectLabel': valid PostgreSQL psql executable is required (fail-closed)."
    }

    $aclSql = @"
BEGIN TRANSACTION READ ONLY;
SET LOCAL finvia.acl_text = :'acl_text';
SELECT COALESCE(json_agg(json_build_object(
    'grantor', pg_get_userbyid(a.grantor),
    'granteeKind', CASE WHEN a.grantee = 0 THEN 'public' ELSE 'role' END,
    'grantee', CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END,
    'privilegeType', a.privilege_type,
    'isGrantable', a.is_grantable
) ORDER BY pg_get_userbyid(a.grantor), CASE WHEN a.grantee = 0 THEN 'public' ELSE 'role' END, CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END, a.privilege_type, a.is_grantable), '[]'::json)::text
FROM aclexplode(('{' || current_setting('finvia.acl_text') || '}')::aclitem[]) AS a;
ROLLBACK;
"@
    $prevErr = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $pgOut = $aclSql | & $PsqlPath -X -q -t -A -w -h $PostgresHost -p $PostgresPort -U $AdminUser -d $TargetDatabase -v 'ON_ERROR_STOP=1' -v "acl_text=$aclText" 2>&1
        $pgExit = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevErr
    }
    if ($pgExit -ne 0) {
        throw "PostgreSQL-native legacy ACL canonicalization failed for '$ObjectLabel' (exit $pgExit): $($pgOut -join ' ')"
    }

    $jsonLine = @($pgOut | Where-Object { ([string]$_).Trim().StartsWith('[') }) | Select-Object -Last 1
    if ([string]::IsNullOrWhiteSpace($jsonLine)) {
        throw "PostgreSQL-native legacy ACL canonicalization returned no JSON array for '$ObjectLabel'."
    }
    try {
        $parsedRaw = $jsonLine | ConvertFrom-Json
    }
    catch {
        throw "PostgreSQL-native legacy ACL canonicalization returned invalid JSON for '$ObjectLabel': $($_.Exception.Message)"
    }
    if ($null -eq $parsedRaw) {
        throw "PostgreSQL-native legacy ACL canonicalization returned null JSON for '$ObjectLabel'."
    }
    $parsedList = @($parsedRaw)
    if ($parsedList.Count -eq 0) {
        throw "PostgreSQL-native legacy ACL canonicalization returned empty tuple set for non-empty ACL on '$ObjectLabel'."
    }
    foreach ($tp in $parsedList) {
        Assert-EvidenceFields $tp "PostgreSQL-native legacy ACL canonicalization returned unexpected tuple shape for '$ObjectLabel'" @{
            grantor = 'string'; granteeKind = 'string'; grantee = 'string'; privilegeType = 'string'
        }
        if ($tp.granteeKind -cnotin @('public', 'role') -or
            ($tp.granteeKind -ceq 'public' -and $tp.grantee -cne 'PUBLIC') -or
            $null -eq $tp.PSObject.Properties['isGrantable']) {
            throw "PostgreSQL-native legacy ACL canonicalization returned unexpected tuple shape for '$ObjectLabel'."
        }
        Assert-AclGrantableBoolean -Tuple $tp -ObjectLabel $ObjectLabel -Origin 'PostgreSQL-native aclexplode output'
    }
    $sorted = @($parsedList | Sort-Object grantor, granteeKind, grantee, privilegeType, isGrantable)
    return [pscustomobject]@{ AclState = 'legacy_non_empty'; Tuples = $sorted }
}

function Test-NormalizedAclEquality {
    param(
        [Parameter(Mandatory)]$SourceAcl,
        [Parameter(Mandatory)]$RestoredAcl,
        [Parameter(Mandatory)][string]$ObjectLabel
    )

    $srcEmpty = ($SourceAcl.AclState -ceq 'explicit_empty')
    $rstEmpty = ($RestoredAcl.AclState -ceq 'explicit_empty')
    if ($srcEmpty -ne $rstEmpty) {
        throw "ACL empty-state mismatch on '$ObjectLabel': source=$($SourceAcl.AclState) restored=$($RestoredAcl.AclState)."
    }

    $srcJson = ConvertTo-CanonicalMetadataJson @($SourceAcl.Tuples | Select-Object grantor, granteeKind, grantee, privilegeType, isGrantable)
    $rstJson = ConvertTo-CanonicalMetadataJson @($RestoredAcl.Tuples | Select-Object grantor, granteeKind, grantee, privilegeType, isGrantable)
    if ($srcJson -cne $rstJson) {
        throw "Canonical ACL mismatch on '$ObjectLabel': source=$srcJson restored=$rstJson."
    }
}

function Get-RequiredAuditProtectionTriggers {
    param(
        [Parameter(Mandatory)][array]$Migrations,
        [Parameter(Mandatory)][ValidateRange(1, 6)][int]$Profile
    )

    Test-SupportedMigrationProfile -Migrations $Migrations -Label 'AuditTriggerHistory' -ExpectedProfile $Profile

    $required = @(
        [pscustomobject]@{
            tableName = 'plt_audit_event'
            triggerName = 'trg_plt_audit_event_no_update'
            enabledState = 'O'
            definition = 'CREATE TRIGGER trg_plt_audit_event_no_update BEFORE UPDATE ON public.plt_audit_event FOR EACH ROW EXECUTE FUNCTION public.plt_audit_event_append_only()'
        },
        [pscustomobject]@{
            tableName = 'plt_audit_event'
            triggerName = 'trg_plt_audit_event_no_delete'
            enabledState = 'O'
            definition = 'CREATE TRIGGER trg_plt_audit_event_no_delete BEFORE DELETE ON public.plt_audit_event FOR EACH ROW EXECUTE FUNCTION public.plt_audit_event_append_only()'
        }
    )
    if ($Profile -ge 2) {
        $required += @(
            [pscustomobject]@{
                tableName = 'plt_audit_checkpoint'
                triggerName = 'trg_plt_audit_checkpoint_no_update'
                enabledState = 'O'
                definition = 'CREATE TRIGGER trg_plt_audit_checkpoint_no_update BEFORE UPDATE ON public.plt_audit_checkpoint FOR EACH ROW EXECUTE FUNCTION public.plt_audit_event_append_only()'
            },
            [pscustomobject]@{
                tableName = 'plt_audit_checkpoint'
                triggerName = 'trg_plt_audit_checkpoint_no_delete'
                enabledState = 'O'
                definition = 'CREATE TRIGGER trg_plt_audit_checkpoint_no_delete BEFORE DELETE ON public.plt_audit_checkpoint FOR EACH ROW EXECUTE FUNCTION public.plt_audit_event_append_only()'
            }
        )
    }
    return $required
}

function Test-AuditProtectionTriggers {
    param(
        [Parameter(Mandatory)]$SourceSec,
        [Parameter(Mandatory)]$RestoredSec,
        [Parameter(Mandatory)][array]$Migrations,
        [Parameter(Mandatory)][ValidateRange(1, 6)][int]$Profile
    )

    $required = @(Get-RequiredAuditProtectionTriggers -Migrations $Migrations -Profile $Profile)
    foreach ($section in @(
        @{ Name = 'SourceEvidence'; Security = $SourceSec },
        @{ Name = 'RestoredEvidence'; Security = $RestoredSec }
    )) {
        $triggers = @($section.Security.triggers)
        if ($triggers.Count -ne $required.Count) {
            throw ("Audit trigger count mismatch for {0}: expected {1}, actual {2}." -f $section.Name, $required.Count, $triggers.Count)
        }

        $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
        foreach ($trigger in $triggers) {
            if ($null -eq $trigger.PSObject.Properties['tableName'] -or
                $null -eq $trigger.PSObject.Properties['triggerName'] -or
                $null -eq $trigger.PSObject.Properties['enabledState'] -or
                $null -eq $trigger.PSObject.Properties['definition']) {
                throw "Security evidence is incomplete: '$($section.Name).securityMetadata.triggers' is missing required fields."
            }
            $key = "$($trigger.tableName)/$($trigger.triggerName)"
            if (-not $seen.Add($key)) {
                throw "Duplicate audit trigger identity '$key' in $($section.Name)."
            }
        }


        foreach ($trigger in $triggers) {
            $recognized = @($required | Where-Object {
                [string]$_.tableName -ceq [string]$trigger.tableName -and
                [string]$_.triggerName -ceq [string]$trigger.triggerName
            })
            if ($recognized.Count -eq 0) {
                throw "Unexpected trigger identity '$($trigger.tableName)/$($trigger.triggerName)' in $($section.Name)."
            }
        }

        foreach ($expect in $required) {
            $matches = @($triggers | Where-Object {
                [string]$_.tableName -ceq $expect.tableName -and
                [string]$_.triggerName -ceq $expect.triggerName
            })
            if ($matches.Count -eq 0) {
                throw "Missing required audit trigger '$($expect.tableName)/$($expect.triggerName)' in $($section.Name)."
            }
            if ($matches.Count -ne 1) {
                throw "Ambiguous or duplicate audit trigger '$($expect.tableName)/$($expect.triggerName)' in $($section.Name)."
            }
            $actual = $matches[0]
            if ([string]$actual.enabledState -cne 'O') {
                throw "Audit trigger '$($expect.tableName)/$($expect.triggerName)' is disabled or not in enabled state 'O' in $($section.Name)."
            }
            $operation = if ($expect.triggerName -cmatch 'no_update') { 'UPDATE' } else { 'DELETE' }
            $definition = [string]$actual.definition
            if ($definition -cnotmatch "(?is)\bBEFORE\s+$operation\b") {
                throw "Audit trigger '$($expect.tableName)/$($expect.triggerName)' in $($section.Name) has conflicting timing or operation."
            }
            if ($definition -cnotmatch ("(?is)\bON\s+(?:public\.)?" + [regex]::Escape($expect.tableName) + "\b")) {
                throw "Audit trigger '$($expect.tableName)/$($expect.triggerName)' in $($section.Name) has an unexpected trigger table."
            }
            if ($definition -cnotmatch '(?is)\bEXECUTE\s+(?:FUNCTION|PROCEDURE)\s+(?:public\.)?plt_audit_event_append_only\s*\(\s*\)') {
                throw "Audit trigger '$($expect.tableName)/$($expect.triggerName)' in $($section.Name) does not bind the required append-only function."
            }
        }

    }

    $sourceTriggers = @($SourceSec.triggers | Sort-Object tableName, triggerName)
    $restoredTriggers = @($RestoredSec.triggers | Sort-Object tableName, triggerName)
    if ((ConvertTo-CanonicalMetadataJson $sourceTriggers) -cne (ConvertTo-CanonicalMetadataJson $restoredTriggers)) {
        throw "Trigger definitions or enabled states mismatch between source and restored databases."
    }
}

function Test-SecurityMetadataMatch {
    param(
        [Parameter(Mandatory)]$SourceSec,
        [Parameter(Mandatory)]$RestoredSec,
        [Parameter(Mandatory)][string]$ExpectedRuntimeRole,
        [Parameter(Mandatory)][string]$EvidenceOrigin,
        [bool]$IsRemappedMode = $false,
        [string]$PsqlPath = '',
        [string]$PostgresHost = '127.0.0.1',
        [int]$PostgresPort = 5432,
        [string]$AdminUser = 'postgres',
        [string]$TargetDatabase = 'postgres',
        [int]$Profile = 0,
        [array]$Migrations = @()
    )

    Assert-EvidenceFields $SourceSec 'SourceEvidence.securityMetadata' @{ columnAcls = 'array'; defaultPrivileges = 'array' }
    Assert-EvidenceFields $RestoredSec 'RestoredEvidence.securityMetadata' @{ columnAcls = 'array'; defaultPrivileges = 'array' }

    $aclCtx = @{
        PsqlPath       = $PsqlPath
        PostgresHost   = $PostgresHost
        PostgresPort   = $PostgresPort
        AdminUser      = $AdminUser
        TargetDatabase = $TargetDatabase
    }
    $isSeparatedProfile = ($EvidenceOrigin -ceq 'BackupSnapshot')

    if (-not $IsRemappedMode) {
        if ([string]$SourceSec.schemaOwnership.schemaName -cne [string]$RestoredSec.schemaOwnership.schemaName -or
            [string]$SourceSec.schemaOwnership.owner -cne [string]$RestoredSec.schemaOwnership.owner) {
            throw "Schema ownership mismatch: source=$($SourceSec.schemaOwnership.owner) restored=$($RestoredSec.schemaOwnership.owner)."
        }
        $srcSchemaAcl = Resolve-ObjectAclTuples -Entry $SourceSec.schemaOwnership -ObjectLabel 'schema:public' @aclCtx
        $rstSchemaAcl = Resolve-ObjectAclTuples -Entry $RestoredSec.schemaOwnership -ObjectLabel 'schema:public' @aclCtx
        Test-NormalizedAclEquality -SourceAcl $srcSchemaAcl -RestoredAcl $rstSchemaAcl -ObjectLabel 'schema:public'
        if ($isSeparatedProfile -and (@($rstSchemaAcl.Tuples | Where-Object { $_.granteeKind -ceq 'public' }).Count -gt 0)) {
            throw "Unexpected PUBLIC privilege on schema 'public'."
        }
    }

    $expectedTenant = @(
        'plt_audit_chain', 'plt_audit_checkpoint', 'plt_audit_event',
        'plt_command_idempotency', 'plt_company', 'plt_company_period',
        'plt_outbox', 'plt_sequence', 'plt_statutory_domain_record',
        'plt_statutory_parameter', 'sec_role', 'sec_role_permission',
        'sec_session', 'sec_user_role'
    )
    if ($Profile -eq 1) { $expectedTenant = @($expectedTenant | Where-Object { $_ -cne 'plt_audit_checkpoint' }) }

    $srcTables = @($SourceSec.tables | Sort-Object -Property tableName)
    $rstTables = @($RestoredSec.tables | Sort-Object -Property tableName)
    if ($srcTables.Count -ne $rstTables.Count) {
        throw "Table metadata count mismatch: source=$($srcTables.Count) restored=$($rstTables.Count)."
    }

    $rstTableMap = @{}
    for ($i = 0; $i -lt $srcTables.Count; $i++) {
        $s = $srcTables[$i]
        $r = $rstTables[$i]
        $rstTableMap[[string]$r.tableName] = $r

        if ([string]$s.tableName -cne [string]$r.tableName) {
            throw "Table metadata name mismatch: source='$($s.tableName)' restored='$($r.tableName)'."
        }
        if ([bool]$s.rowSecurityEnabled -ne [bool]$r.rowSecurityEnabled -or
            [bool]$s.forceRowSecurity -ne [bool]$r.forceRowSecurity) {
            throw "RLS flag mismatch on '$($r.tableName)': source=($($s.rowSecurityEnabled),$($s.forceRowSecurity)) restored=($($r.rowSecurityEnabled),$($r.forceRowSecurity))."
        }
        if (-not $IsRemappedMode) {
            if ([string]$s.owner -cne [string]$r.owner) {
                throw "Table owner mismatch on '$($r.tableName)': source='$($s.owner)' restored='$($r.owner)'."
            }
            $srcTblAcl = Resolve-ObjectAclTuples -Entry $s -ObjectLabel "table:$($r.tableName)" @aclCtx
            $rstTblAcl = Resolve-ObjectAclTuples -Entry $r -ObjectLabel "table:$($r.tableName)" @aclCtx

            if ([string]$r.owner -cne $ExpectedRuntimeRole) {
                if (@($rstTblAcl.Tuples | Where-Object { $_.granteeKind -ceq 'role' -and $_.grantee -ceq $ExpectedRuntimeRole -and $_.privilegeType -ceq 'DELETE' }).Count -gt 0) {
                    throw "Runtime role '$ExpectedRuntimeRole' holds unexpected DELETE privilege on '$($r.tableName)'."
                }
            }

            Test-NormalizedAclEquality -SourceAcl $srcTblAcl -RestoredAcl $rstTblAcl -ObjectLabel "table:$($r.tableName)"

            if ($isSeparatedProfile) {
                if (@($rstTblAcl.Tuples | Where-Object { $_.granteeKind -ceq 'public' }).Count -gt 0) {
                    throw "Unexpected PUBLIC privilege on table '$($r.tableName)'."
                }
                $ownerPrivs = @($rstTblAcl.Tuples | Where-Object { $_.granteeKind -ceq 'role' -and $_.grantee -ceq [string]$r.owner })
                if ($ownerPrivs.Count -eq 0) {
                    throw "Owner '$([string]$r.owner)' holds no privileges on table '$($r.tableName)'."
                }
            }
        }
    }

    foreach ($tenantTbl in $expectedTenant) {
        if (-not $rstTableMap.ContainsKey($tenantTbl)) {
            throw "Missing tenant table '$tenantTbl' in restored metadata."
        }
        $entry = $rstTableMap[$tenantTbl]
        if (-not ([bool]$entry.rowSecurityEnabled) -or -not ([bool]$entry.forceRowSecurity)) {
            throw "Missing ENABLE/FORCE ROW LEVEL SECURITY on '$tenantTbl'."
        }
    }

    if (-not $IsRemappedMode) {
        $srcCols = @($SourceSec.columnAcls | Sort-Object tableName, columnName)
        $rstCols = @($RestoredSec.columnAcls | Sort-Object tableName, columnName)
        if ($srcCols.Count -ne $rstCols.Count) {
            throw "Column ACL mismatch (count): source=$($srcCols.Count) restored=$($rstCols.Count)."
        }
        for ($i = 0; $i -lt $srcCols.Count; $i++) {
            $sc = $srcCols[$i]; $rc = $rstCols[$i]
            if ([string]$sc.tableName -cne [string]$rc.tableName -or [string]$sc.columnName -cne [string]$rc.columnName) {
                throw "Column ACL identity mismatch between source and restored databases."
            }
            $sColAcl = Resolve-ObjectAclTuples -Entry $sc -ObjectLabel "column:$($rc.tableName).$($rc.columnName)" @aclCtx
            $rColAcl = Resolve-ObjectAclTuples -Entry $rc -ObjectLabel "column:$($rc.tableName).$($rc.columnName)" @aclCtx
            Test-NormalizedAclEquality -SourceAcl $sColAcl -RestoredAcl $rColAcl -ObjectLabel "column:$($rc.tableName).$($rc.columnName)"
        }

        $srcDefs = @($SourceSec.defaultPrivileges | Sort-Object roleName, schemaName, objType)
        $rstDefs = @($RestoredSec.defaultPrivileges | Sort-Object roleName, schemaName, objType)
        if ($srcDefs.Count -ne $rstDefs.Count) {
            throw "Default privileges count mismatch: source=$($srcDefs.Count) restored=$($rstDefs.Count)."
        }
        for ($i = 0; $i -lt $srcDefs.Count; $i++) {
            $sd = $srcDefs[$i]; $rd = $rstDefs[$i]
            if ([string]$sd.roleName -cne [string]$rd.roleName -or [string]$sd.schemaName -cne [string]$rd.schemaName -or [string]$sd.objType -cne [string]$rd.objType) {
                throw "Default privileges identity mismatch between source and restored databases."
            }
            $sDefAcl = Resolve-ObjectAclTuples -Entry $sd -ObjectLabel "defaultPriv:$($rd.roleName).$($rd.schemaName).$($rd.objType)" @aclCtx
            $rDefAcl = Resolve-ObjectAclTuples -Entry $rd -ObjectLabel "defaultPriv:$($rd.roleName).$($rd.schemaName).$($rd.objType)" @aclCtx
            Test-NormalizedAclEquality -SourceAcl $sDefAcl -RestoredAcl $rDefAcl -ObjectLabel "defaultPriv:$($rd.roleName).$($rd.schemaName).$($rd.objType)"
        }
    }

    $srcFuncs = @($SourceSec.functions | Sort-Object functionName, identityArgs)
    $rstFuncs = @($RestoredSec.functions | Sort-Object functionName, identityArgs)
    if ($srcFuncs.Count -ne $rstFuncs.Count) {
        throw "Function count mismatch: source=$($srcFuncs.Count) restored=$($rstFuncs.Count)."
    }
    $hasAppendOnlyFn = $false
    for ($i = 0; $i -lt $srcFuncs.Count; $i++) {
        $sf = $srcFuncs[$i]
        $rf = $rstFuncs[$i]
        if ([string]$rf.functionName -eq 'plt_audit_event_append_only') {
            $hasAppendOnlyFn = $true
        }
        if ([string]$sf.functionName -cne [string]$rf.functionName -or
            [string]$sf.identityArgs -cne [string]$rf.identityArgs -or
            [bool]$sf.securityDefiner -ne [bool]$rf.securityDefiner -or
            [string]$sf.definition -cne [string]$rf.definition) {
            throw "Function definition/signature mismatch on '$($sf.functionName)'."
        }
        if (-not $IsRemappedMode) {
            if ([string]$sf.owner -cne [string]$rf.owner) {
                throw "Function owner mismatch on '$($sf.functionName)': source='$($sf.owner)' restored='$($rf.owner)'."
            }
            $sFnAcl = Resolve-ObjectAclTuples -Entry $sf -ObjectLabel "function:$($rf.functionName)" @aclCtx
            $rFnAcl = Resolve-ObjectAclTuples -Entry $rf -ObjectLabel "function:$($rf.functionName)" @aclCtx
            Test-NormalizedAclEquality -SourceAcl $sFnAcl -RestoredAcl $rFnAcl -ObjectLabel "function:$($rf.functionName)"
            if ($isSeparatedProfile -and (@($rFnAcl.Tuples | Where-Object { $_.granteeKind -ceq 'public' }).Count -gt 0)) {
                throw "Unexpected PUBLIC privilege on function '$($rf.functionName)'."
            }
        }
    }
    if (-not $hasAppendOnlyFn) {
        throw "Missing required audit function 'plt_audit_event_append_only'."
    }

    $srcPolicies = @($SourceSec.policies | Sort-Object tableName, policyName)
    $rstPolicies = @($RestoredSec.policies | Sort-Object tableName, policyName)
    if ($rstPolicies.Count -ne $expectedTenant.Count) {
        throw "RLS policy count mismatch: expected $($expectedTenant.Count), actual $($rstPolicies.Count)."
    }
    if ((ConvertTo-CanonicalMetadataJson $srcPolicies) -cne (ConvertTo-CanonicalMetadataJson $rstPolicies)) {
        throw "RLS policy definitions mismatch between source and restored databases."
    }

    if ($Profile -gt 0) {
        if ($Migrations -isnot [array] -or $Migrations.Count -eq 0) {
            throw "Migration history is missing for migration-profile-aware audit trigger validation."
        }
        Test-AuditProtectionTriggers -SourceSec $SourceSec -RestoredSec $RestoredSec `
            -Migrations $Migrations -Profile $Profile
    } else {
        $srcTriggers = @($SourceSec.triggers | Sort-Object tableName, triggerName)
        $rstTriggers = @($RestoredSec.triggers | Sort-Object tableName, triggerName)
        if ($rstTriggers.Count -lt 4) {
            throw "Audit protection trigger count too low: expected at least 4, actual $($rstTriggers.Count)."
        }
        if ((ConvertTo-CanonicalMetadataJson $srcTriggers) -cne (ConvertTo-CanonicalMetadataJson $rstTriggers)) {
            throw "Trigger definitions or enabled states mismatch between source and restored databases."
        }
    }
}

function Test-DatabaseAndRoleSecurityInvariants {
    param(
        [Parameter(Mandatory)]$RestoredSec,
        [Parameter(Mandatory)][string]$ExpectedOwnerRole,
        [Parameter(Mandatory)][string]$ExpectedRuntimeRole,
        [Parameter(Mandatory)][string]$EvidenceOrigin,
        [bool]$RuntimeAccessWithheld = $false,
        [int]$Profile = 0
    )

    # The separated-role contract is authoritative for evidence captured from the separated finvia_test
    # database. Historical PreservedSourcePostHoc evidence keeps its legacy shape and is still validated
    # for every section it actually carries, but is not held to the separated contract.
    $requireContract = ($EvidenceOrigin -ceq 'BackupSnapshot')

    $amendableTables = @(
        'plt_company', 'plt_company_period', 'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user', 'sec_user_role', 'sec_session',
        'plt_sequence', 'plt_command_idempotency', 'plt_outbox', 'plt_audit_chain'
    )
    $appendOnlyTables = @('plt_audit_event')
    if ($Profile -ne 1) { $appendOnlyTables += 'plt_audit_checkpoint' }
    $historyTable = '__EFMigrationsHistory'
    $approvedTables = @($amendableTables + $appendOnlyTables + $historyTable)
    $tablePrivileges = @('SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER', 'MAINTAIN')

    function Get-RequiredPropertyValue {
        param($Container, [string]$PropertyName, [string]$SectionLabel, [bool]$Mandatory)
        $prop = $Container.PSObject.Properties[$PropertyName]
        if ($null -eq $prop -or $null -eq $prop.Value) {
            if ($Mandatory) {
                throw "Security evidence is incomplete: '$SectionLabel' is missing from the evidence (fail-closed)."
            }
            return $null
        }
        return $prop.Value
    }

    function Get-EffectivePrivilegeRows {
        param($Rows, [string]$TableName, [string]$RoleName)
        return @($Rows | Where-Object { [string]$_.tableName -ceq $TableName -and [string]$_.role -ceq $RoleName })
    }

    # --- Database-level security ----------------------------------------------------------------
    $dbSec = Get-RequiredPropertyValue -Container $RestoredSec -PropertyName 'databaseSecurity' -SectionLabel 'databaseSecurity' -Mandatory $requireContract
    if ($null -ne $dbSec) {
        if ([string]$dbSec.owner -cne $ExpectedOwnerRole) {
            throw "Database owner invariant failed: expected '$ExpectedOwnerRole', actual '$($dbSec.owner)'."
        }
        $dbAclStateProp = $dbSec.PSObject.Properties['aclState']
        $dbAclState = if ($null -ne $dbAclStateProp) { [string]$dbSec.aclState } else { '' }
        if ($requireContract -and $dbAclState -ceq 'default') {
            throw "Database ACL invariant failed: database ACL is still the default, so PUBLIC retains CONNECT/TEMPORARY."
        }
        if ($requireContract -and $dbAclState -cne 'explicit') {
            throw "Database ACL invariant failed: an explicit database ACL is required."
        }
        $dbTuples = @(if ($null -ne $dbSec.PSObject.Properties['aclTuples'] -and $null -ne $dbSec.aclTuples) { $dbSec.aclTuples })
        if (@($dbTuples | Where-Object { $_.granteeKind -ceq 'public' }).Count -gt 0) {
            throw "Database ACL invariant failed: PUBLIC holds privileges on target database."
        }
        $badAppDbPrivs = @($dbTuples | Where-Object {
                $_.granteeKind -ceq 'role' -and $_.grantee -ceq $ExpectedRuntimeRole -and $_.privilegeType -in @('CREATE', 'TEMPORARY')
            })
        if ($badAppDbPrivs.Count -gt 0) {
            throw "Database ACL invariant failed: runtime role '$ExpectedRuntimeRole' holds CREATE or TEMPORARY privilege on database."
        }
        if ($requireContract) {
            foreach ($tuple in $dbTuples) {
                Assert-AclGrantableBoolean -Tuple $tuple -ObjectLabel 'database' -Origin 'databaseSecurity'
            }
            $grantableDbPrivs = @($dbTuples | Where-Object { [bool]$_.isGrantable })
            if ($grantableDbPrivs.Count -gt 0) {
                throw "Database ACL invariant failed: database privilege held WITH GRANT OPTION by '$($grantableDbPrivs[0].grantee)'."
            }
            $unexpectedDbGrantees = @($dbTuples | Where-Object {
                    $_.granteeKind -cne 'role' -or ([string]$_.grantee -cne $ExpectedOwnerRole -and [string]$_.grantee -cne $ExpectedRuntimeRole)
                })
            if ($unexpectedDbGrantees.Count -gt 0) {
                throw "Database ACL invariant failed: unexpected grantee '$($unexpectedDbGrantees[0].grantee)' holds a database privilege."
            }
            if (@($dbTuples | Where-Object { $_.grantor -cne $ExpectedOwnerRole }).Count -gt 0) {
                throw "Database ACL invariant failed: a database privilege has an unexpected grantor."
            }
            $ownerDbPrivs = @($dbTuples | Where-Object { $_.grantee -ceq $ExpectedOwnerRole } |
                    ForEach-Object { [string]$_.privilegeType } | Sort-Object)
            if (($ownerDbPrivs -join ',') -cne 'CONNECT,CREATE,TEMPORARY') {
                throw "Database ACL invariant failed: the owner must hold exactly CONNECT, CREATE and TEMPORARY."
            }
            $runtimeDbPrivs = @($dbTuples | Where-Object { $_.grantee -ceq $ExpectedRuntimeRole } |
                    ForEach-Object { [string]$_.privilegeType })
            if ($RuntimeAccessWithheld) {
                if ($runtimeDbPrivs.Count -ne 0) {
                    throw "Database ACL invariant failed: runtime privileges must be withheld during restore verification."
                }
            }
            elseif (($runtimeDbPrivs -join ',') -cne 'CONNECT') {
                throw "Database ACL invariant failed: role '$ExpectedRuntimeRole' does not hold CONNECT as its sole database privilege."
            }
        }
    }

    # --- Cluster role attributes and memberships ------------------------------------------------
    $roleSec = Get-RequiredPropertyValue -Container $RestoredSec -PropertyName 'roleSecurity' -SectionLabel 'roleSecurity' -Mandatory $requireContract
    if ($null -ne $roleSec) {
        $roleRows = @(if ($null -ne $roleSec.PSObject.Properties['roles'] -and $null -ne $roleSec.roles) { $roleSec.roles })
        foreach ($rn in @($ExpectedOwnerRole, $ExpectedRuntimeRole)) {
            $rObj = @($roleRows | Where-Object { $_.rolname -ceq $rn }) | Select-Object -First 1
            if ($null -eq $rObj) {
                throw "Cluster role invariant failed: expected role '$rn' not found."
            }
            if ([bool]$rObj.rolsuper -or [bool]$rObj.rolcreatedb -or [bool]$rObj.rolcreaterole -or [bool]$rObj.rolbypassrls -or [bool]$rObj.rolreplication) {
                throw "Cluster role invariant failed: role '$rn' holds elevated privilege (SUPERUSER/CREATEDB/CREATEROLE/BYPASSRLS/REPLICATION)."
            }
            if ($requireContract) {
                if (-not [bool]$rObj.rolcanlogin) {
                    throw "Cluster role invariant failed: role '$rn' does not hold LOGIN."
                }
                if ([bool]$rObj.rolinherit) {
                    throw "Cluster role invariant failed: role '$rn' must be NOINHERIT."
                }
            }
        }

        Assert-RoleMembershipEvidence $roleSec 'roleSecurity'
        $memberships = $roleSec.roleMemberships

        $badMembership = @($memberships | Where-Object {
                ($_.member -ceq $ExpectedRuntimeRole -and $_.role -in @($ExpectedOwnerRole, 'postgres')) -or
                ($_.member -ceq $ExpectedOwnerRole -and $_.role -ceq $ExpectedRuntimeRole)
            })
        if ($badMembership.Count -gt 0) {
            throw "Cluster role invariant failed: unexpected role membership '$($badMembership[0].member)' -> '$($badMembership[0].role)'."
        }

        if ($requireContract) {
            $anyMembership = @($memberships | Where-Object {
                    $_.member -in @($ExpectedOwnerRole, $ExpectedRuntimeRole) -or $_.role -in @($ExpectedOwnerRole, $ExpectedRuntimeRole)
                })
            if ($anyMembership.Count -gt 0) {
                throw "Cluster role invariant failed: role membership exists in either direction ('$($anyMembership[0].member)' -> '$($anyMembership[0].role)'); the approved roles hold no memberships."
            }

            $connectRows = @(Get-RequiredPropertyValue -Container $roleSec -PropertyName 'databaseConnectRoles' -SectionLabel 'roleSecurity.databaseConnectRoles' -Mandatory $true)
            foreach ($rn in @($ExpectedOwnerRole, $ExpectedRuntimeRole)) {
                $connectRow = @($connectRows | Where-Object { $_.rolname -ceq $rn }) | Select-Object -First 1
                if ($null -eq $connectRow) {
                    throw "Database privilege invariant failed: no effective database privileges were recorded for role '$rn'."
                }
                if ($RuntimeAccessWithheld -and $rn -ceq $ExpectedRuntimeRole) {
                    if ([bool]$connectRow.hasConnect) {
                        throw "Database privilege invariant failed: runtime CONNECT must be withheld during restore verification."
                    }
                }
                elseif (-not [bool]$connectRow.hasConnect) {
                    throw "Database privilege invariant failed: role '$rn' cannot connect to the target database."
                }
                if ($rn -ceq $ExpectedOwnerRole -and (-not [bool]$connectRow.hasCreate -or -not [bool]$connectRow.hasTemp)) {
                    throw "Database privilege invariant failed: the owner lacks effective CREATE or TEMPORARY."
                }
            }
            $appConnectRow = @($connectRows | Where-Object { $_.rolname -ceq $ExpectedRuntimeRole }) | Select-Object -First 1
            if ([bool]$appConnectRow.hasCreate) {
                throw "Database privilege invariant failed: runtime role '$ExpectedRuntimeRole' can create schemas in the database."
            }
            if ([bool]$appConnectRow.hasTemp) {
                throw "Database privilege invariant failed: runtime role '$ExpectedRuntimeRole' can create temporary objects."
            }
        }
    }

    if (-not $requireContract) {
        return
    }

    # --- Schema ownership and ACL ---------------------------------------------------------------
    $schemaSec = Get-RequiredPropertyValue -Container $RestoredSec -PropertyName 'schemaOwnership' -SectionLabel 'schemaOwnership' -Mandatory $true
    if ([string]$schemaSec.owner -cne $ExpectedOwnerRole) {
        throw "Schema owner invariant failed: expected '$ExpectedOwnerRole', actual '$($schemaSec.owner)'."
    }
    $schemaTuples = @(if ($null -ne $schemaSec.PSObject.Properties['aclTuples'] -and $null -ne $schemaSec.aclTuples) { $schemaSec.aclTuples })
    if (@($schemaTuples | Where-Object { $_.granteeKind -ceq 'public' }).Count -gt 0) {
        throw "Schema ACL invariant failed: PUBLIC holds privileges on schema 'public'."
    }
    if (@($schemaTuples | Where-Object { $_.granteeKind -ceq 'role' -and $_.grantee -ceq $ExpectedRuntimeRole -and $_.privilegeType -ceq 'USAGE' }).Count -eq 0) {
        throw "Schema ACL invariant failed: runtime role '$ExpectedRuntimeRole' cannot use schema 'public'."
    }
    if (@($schemaTuples | Where-Object { $_.granteeKind -ceq 'role' -and $_.grantee -ceq $ExpectedRuntimeRole -and $_.privilegeType -ceq 'CREATE' }).Count -gt 0) {
        throw "Schema ACL invariant failed: runtime role '$ExpectedRuntimeRole' can create objects in schema 'public'."
    }

    # --- Functions: exactly the append-only guard, no PUBLIC EXECUTE ---------------------------
    $functions = @(if ($null -ne $RestoredSec.PSObject.Properties['functions'] -and $null -ne $RestoredSec.functions) { $RestoredSec.functions })
    if ($functions.Count -ne 1 -or [string]$functions[0].functionName -cne 'plt_audit_event_append_only') {
        throw "Function inventory invariant failed: expected exactly 'plt_audit_event_append_only', actual [$(@($functions | ForEach-Object { [string]$_.functionName }) -join ', ')]."
    }
    if ([string]$functions[0].owner -cne $ExpectedOwnerRole) {
        throw "Function owner invariant failed: 'plt_audit_event_append_only' is owned by '$($functions[0].owner)', expected '$ExpectedOwnerRole'."
    }
    $fnAclStateProp = $functions[0].PSObject.Properties['aclState']
    if ($null -eq $fnAclStateProp -or [string]$functions[0].aclState -ceq 'default') {
        throw "Function ACL invariant failed: the append-only trigger function ACL is still the default, so PUBLIC may hold EXECUTE."
    }
    $fnTuples = @(if ($null -ne $functions[0].PSObject.Properties['aclTuples'] -and $null -ne $functions[0].aclTuples) { $functions[0].aclTuples })
    if (@($fnTuples | Where-Object { $_.granteeKind -ceq 'public' }).Count -gt 0) {
        throw "Function ACL invariant failed: PUBLIC holds EXECUTE on the append-only trigger function."
    }
    if (@($fnTuples | Where-Object { $_.granteeKind -ceq 'role' -and $_.grantee -ceq $ExpectedRuntimeRole -and $_.privilegeType -ceq 'EXECUTE' }).Count -eq 0) {
        throw "Function ACL invariant failed: runtime role '$ExpectedRuntimeRole' cannot execute the append-only trigger function."
    }

    # --- Relation inventory ----------------------------------------------------------------------
    # Scope: the collector enumerates relkind r (table), p (partitioned table), v (view),
    # m (materialized view), f (foreign table) and S (sequence) in schema public. Indexes, TOAST
    # relations and composite types are NOT enumerated and are therefore not claimed as inspected.
    $inventory = Get-RequiredPropertyValue -Container $RestoredSec -PropertyName 'objectInventory' -SectionLabel 'objectInventory' -Mandatory $true
    $relations = @(if ($null -ne $inventory.PSObject.Properties['relations'] -and $null -ne $inventory.relations) { $inventory.relations })
    $unexpectedRelKinds = @($relations | Where-Object { [string]$_.relkind -cne 'r' })
    if ($unexpectedRelKinds.Count -gt 0) {
        throw "Object inventory invariant failed: unexpected relation class '$($unexpectedRelKinds[0].relkind)' for '$($unexpectedRelKinds[0].name)' in schema public (only ordinary tables are approved)."
    }
    $relationNames = @($relations | ForEach-Object { [string]$_.name } | Sort-Object)
    $approvedSorted = @($approvedTables | Sort-Object)
    if ($relations.Count -ne $approvedSorted.Count) {
        throw "Object inventory invariant failed: expected $($approvedSorted.Count) relations in schema public, actual $($relations.Count) [$($relationNames -join ', ')] (indexes and TOAST objects are not enumerated)."
    }
    for ($i = 0; $i -lt $approvedSorted.Count; $i++) {
        if ($relationNames[$i] -cne $approvedSorted[$i]) {
            throw "Object inventory invariant failed: expected '$($approvedSorted[$i])', actual '$($relationNames[$i])'."
        }
    }
    $wrongOwners = @($relations | Where-Object { [string]$_.owner -cne $ExpectedOwnerRole })
    if ($wrongOwners.Count -gt 0) {
        throw "Object inventory invariant failed: relation '$($wrongOwners[0].name)' is owned by '$($wrongOwners[0].owner)', expected '$ExpectedOwnerRole'."
    }
    $procedures = @(if ($null -ne $inventory.PSObject.Properties['procedures'] -and $null -ne $inventory.procedures) { $inventory.procedures })
    if ($procedures.Count -ne 1 -or [string]$procedures[0].name -cne 'plt_audit_event_append_only' -or [string]$procedures[0].prokind -cne 'f') {
        throw "Object inventory invariant failed: expected exactly one ordinary function 'plt_audit_event_append_only' in schema public, actual [$(@($procedures | ForEach-Object { [string]$_.name }) -join ', ')]."
    }
    if ([string]$procedures[0].owner -cne $ExpectedOwnerRole) {
        throw "Object inventory invariant failed: function 'plt_audit_event_append_only' is owned by '$($procedures[0].owner)', expected '$ExpectedOwnerRole'."
    }

    # --- Exact effective privilege matrix --------------------------------------------------------
    $effectiveRows = @(Get-RequiredPropertyValue -Container $RestoredSec -PropertyName 'effectiveTablePrivileges' -SectionLabel 'effectiveTablePrivileges' -Mandatory $true)
    $strayEffective = @($effectiveRows | Where-Object { $approvedTables -notcontains [string]$_.tableName })
    if ($strayEffective.Count -gt 0) {
        throw "Effective privilege matrix invariant failed: unexpected relation '$($strayEffective[0].tableName)' in the collected privilege inventory."
    }
    foreach ($tbl in $approvedTables) {
        $appRows = @(Get-EffectivePrivilegeRows -Rows $effectiveRows -TableName $tbl -RoleName $ExpectedRuntimeRole)
        if ($appRows.Count -ne 1) {
            throw "Effective privilege matrix invariant failed: expected exactly one privilege row for '$ExpectedRuntimeRole' on '$tbl', actual $($appRows.Count)."
        }
        $ownerRows = @(Get-EffectivePrivilegeRows -Rows $effectiveRows -TableName $tbl -RoleName $ExpectedOwnerRole)
        if ($ownerRows.Count -ne 1) {
            throw "Effective privilege matrix invariant failed: expected exactly one privilege row for '$ExpectedOwnerRole' on '$tbl', actual $($ownerRows.Count)."
        }
        foreach ($priv in $tablePrivileges) {
            $expected = (($amendableTables -contains $tbl) -and ($priv -in @('SELECT', 'INSERT', 'UPDATE'))) -or
                        (($appendOnlyTables -contains $tbl) -and ($priv -in @('SELECT', 'INSERT')))
            if ($null -eq $appRows[0].PSObject.Properties[$priv]) {
                throw "Effective privilege matrix invariant failed: privilege '$priv' was not collected for '$tbl'."
            }
            if ([bool]$appRows[0].$priv -ne $expected) {
                throw "Effective privilege matrix invariant failed: '$tbl'/'$priv' expected $expected for '$ExpectedRuntimeRole', actual $([bool]$appRows[0].$priv)."
            }
            if (-not [bool]$ownerRows[0].$priv) {
                throw "Effective privilege matrix invariant failed: '$tbl'/'$priv' is missing for '$ExpectedOwnerRole'."
            }
        }
    }

    # --- Effective column privileges --------------------------------------------------------------
    $columnRows = @(Get-RequiredPropertyValue -Container $RestoredSec -PropertyName 'effectiveColumnPrivileges' -SectionLabel 'effectiveColumnPrivileges' -Mandatory $true)
    if ($columnRows.Count -eq 0) {
        throw "Effective column privilege invariant failed: no column privileges were collected."
    }
    foreach ($colRow in $columnRows) {
        if ([string]$colRow.role -cne $ExpectedRuntimeRole) {
            continue
        }
        $colTable = [string]$colRow.tableName
        foreach ($colPriv in @('SELECT', 'INSERT', 'UPDATE', 'REFERENCES')) {
            $expected = (($amendableTables -contains $colTable) -and ($colPriv -in @('SELECT', 'INSERT', 'UPDATE'))) -or
                        (($appendOnlyTables -contains $colTable) -and ($colPriv -in @('SELECT', 'INSERT')))
            if ($null -eq $colRow.PSObject.Properties[$colPriv]) {
                throw "Effective column privilege invariant failed: privilege '$colPriv' was not collected for '$colTable'."
            }
            if ([bool]$colRow.$colPriv -ne $expected) {
                throw "Effective column privilege invariant failed: '$colTable.$($colRow.columnName)'/'$colPriv' expected $expected for '$ExpectedRuntimeRole', actual $([bool]$colRow.$colPriv)."
            }
        }
    }

    # --- Explicit column ACLs, default privileges, grant options -------------------------------
    Assert-EvidenceFields $RestoredSec 'securityMetadata' @{ columnAcls = 'array'; defaultPrivileges = 'array' }
    $columnAcls = $RestoredSec.columnAcls
    if ($columnAcls.Count -gt 0) {
        throw "Column ACL invariant failed: explicit column-level ACLs exist on '$($columnAcls[0].tableName).$($columnAcls[0].columnName)'."
    }

    $defaultPrivileges = $RestoredSec.defaultPrivileges
    $badDefaults = @($defaultPrivileges | Where-Object { [string]$_.roleName -in @($ExpectedOwnerRole, $ExpectedRuntimeRole) })
    if ($badDefaults.Count -gt 0) {
        throw "Default privilege invariant failed: default privileges exist for '$($badDefaults[0].roleName)' in schema '$($badDefaults[0].schemaName)'."
    }

    $tableTuples = @()
    $tableList = @(if ($null -ne $RestoredSec.PSObject.Properties['tables'] -and $null -ne $RestoredSec.tables) { $RestoredSec.tables })
    foreach ($tblEntry in $tableList) {
        if ($null -ne $tblEntry.PSObject.Properties['aclTuples'] -and $null -ne $tblEntry.aclTuples) {
            $tableTuples += @($tblEntry.aclTuples)
        }
        if ([string]$tblEntry.owner -ceq $ExpectedRuntimeRole) {
            throw "Ownership invariant failed: runtime role '$ExpectedRuntimeRole' owns table '$($tblEntry.tableName)'."
        }
    }
    $allAclTuples = @($schemaTuples + $fnTuples + $tableTuples)
    $runtimeGrantOptions = @($allAclTuples | Where-Object { $_.isGrantable -and $_.granteeKind -ceq 'role' -and $_.grantee -ceq $ExpectedRuntimeRole })
    if ($runtimeGrantOptions.Count -gt 0) {
        throw "Grant option invariant failed: runtime role '$ExpectedRuntimeRole' holds '$($runtimeGrantOptions[0].privilegeType)' WITH GRANT OPTION."
    }
    $delegatedGrantOptions = @($allAclTuples | Where-Object { $_.isGrantable -and [string]$_.grantor -cne [string]$_.grantee })
    if ($delegatedGrantOptions.Count -gt 0) {
        throw "Grant option invariant failed: delegated grant option '$($delegatedGrantOptions[0].grantor)' -> '$($delegatedGrantOptions[0].grantee)' on '$($delegatedGrantOptions[0].privilegeType)'."
    }

    if ($null -ne $dbSec -and [string]$dbSec.owner -ceq $ExpectedRuntimeRole) {
        throw "Ownership invariant failed: runtime role '$ExpectedRuntimeRole' owns the database."
    }
    if ([string]$schemaSec.owner -ceq $ExpectedRuntimeRole) {
        throw "Ownership invariant failed: runtime role '$ExpectedRuntimeRole' owns schema 'public'."
    }
    if ([string]$functions[0].owner -ceq $ExpectedRuntimeRole) {
        throw "Ownership invariant failed: runtime role '$ExpectedRuntimeRole' owns 'plt_audit_event_append_only'."
    }
}

function Test-SupportedMigrationProfile {
    param(
        [Parameter(Mandatory)]$Migrations,
        [Parameter(Mandatory)][string]$Label,
        [int]$ExpectedProfile = 0
    )

    if ($Migrations -isnot [array]) { throw "$Label.migrations must be a JSON array." }
    Assert-EvidenceStrings $Migrations "$Label.migrations" -Distinct
    $approved = @(Get-FinviaM1MigrationIds)
    if ($ExpectedProfile -eq 0) {
        $actual = @($Migrations | Sort-Object -CaseSensitive)
        $allowedCounts = @(3, 5)
    } else {
        $actual = $Migrations
        $allowedCounts = @($ExpectedProfile)
    }
    if ($actual.Count -gt 0 -and $actual.Count -le $approved.Count -and $actual.Count -in $allowedCounts) {
        $expected = $approved[0..($actual.Count - 1)]
        if (($actual -join ',') -ceq ($expected -join ',')) { return }
    }
    throw "$Label.migrations contains an unsupported migration profile."
}

function Test-PostRestoreVerification {
    param(
        [Parameter(Mandatory)]$RestoredEvidence,
        [Parameter(Mandatory)]$SourceEvidence,
        [Parameter(Mandatory)]$Manifest,
        [Parameter(Mandatory)][string]$ExpectedDatabase,
        [Parameter(Mandatory)][string]$ExpectedRuntimeRole,
        [string]$ExpectedOwnerRole = '',
        [bool]$IsRemappedMode = $false,
        [bool]$RuntimeAccessWithheld = $false,
        [int]$ExpectedServerPort = 5432,
        [string]$ExpectedIsolatedSystemIdentifier = '',
        [int]$ExpectedMigrationProfile = 0,
        [string]$ExpectedSchemaCatalogSha256 = ''
    )

    $identity = @{
        ExpectedServerPort = $ExpectedServerPort
        ExpectedIsolatedSystemIdentifier = $ExpectedIsolatedSystemIdentifier
        ExpectedMigrationProfile = $ExpectedMigrationProfile
        ExpectedSchemaCatalogSha256 = $ExpectedSchemaCatalogSha256
    }
    Assert-PostgresRestoreEvidence $SourceEvidence 'SourceEvidence' @identity
    $separated = $SourceEvidence.evidenceOrigin -ceq 'BackupSnapshot'
    Assert-PostgresRestoreEvidence $RestoredEvidence 'RestoredEvidence' -SeparatedRoles:$separated @identity

    if ([string]$RestoredEvidence.connection.currentDatabase -cne $ExpectedDatabase) {
        throw "Post-restore database identity mismatch: expected '$ExpectedDatabase', actual '$($RestoredEvidence.connection.currentDatabase)'."
    }

    if (-not $IsRemappedMode) {
        $expectedDbOwner = [string]$SourceEvidence.connection.databaseOwner
        $actualDbOwner = [string]$RestoredEvidence.connection.databaseOwner
        if ([string]::IsNullOrWhiteSpace($expectedDbOwner) -or $actualDbOwner -cne $expectedDbOwner) {
            throw "Database owner mismatch: expected '$expectedDbOwner', actual '$actualDbOwner'."
        }
    }

    Test-SupportedMigrationProfile -Migrations $SourceEvidence.migrations -Label 'SourceEvidence' -ExpectedProfile $ExpectedMigrationProfile
    Test-SupportedMigrationProfile -Migrations $Manifest.migrations -Label 'Manifest' -ExpectedProfile $ExpectedMigrationProfile
    Test-SupportedMigrationProfile -Migrations $RestoredEvidence.migrations -Label 'RestoredEvidence' -ExpectedProfile $ExpectedMigrationProfile

    $manifestMigs = @($Manifest.migrations | ForEach-Object { [string]$_ } | Sort-Object -Unique)
    $sourceMigs = @($SourceEvidence.migrations | ForEach-Object { [string]$_ } | Sort-Object -Unique)
    $restoredMigs = @($RestoredEvidence.migrations | ForEach-Object { [string]$_ } | Sort-Object -Unique)
    if ($restoredMigs.Count -eq 0 -or
        (($manifestMigs -join ',') -cne ($restoredMigs -join ',')) -or
        (($sourceMigs -join ',') -cne ($restoredMigs -join ','))) {
        throw ("Migration set mismatch: manifest=[{0}], source=[{1}], restored=[{2}]." -f ($manifestMigs -join ','), ($sourceMigs -join ','), ($restoredMigs -join ','))
    }

    $srcInv = Test-DigestInventory -Digests $SourceEvidence.tableDigests -Label 'SourceEvidence' -Profile $ExpectedMigrationProfile
    $rstInv = Test-DigestInventory -Digests $RestoredEvidence.tableDigests -Label 'RestoredEvidence' -Profile $ExpectedMigrationProfile

    foreach ($tbl in $srcInv.ByName.Keys) {
        $s = $srcInv.ByName[$tbl]
        $r = $rstInv.ByName[$tbl]
        if ([long]$s.rowCount -ne [long]$r.rowCount -or [string]$s.sha256 -cne [string]$r.sha256) {
            throw ("Per-table logical digest mismatch on '{0}': source=({1},{2}) restored=({3},{4})." -f $tbl, $s.rowCount, $s.sha256, $r.rowCount, $r.sha256)
        }
    }

    $expectedChecksum = ([string]$Manifest.logicalDataChecksum).ToLowerInvariant()
    if ($srcInv.Aggregate -cne ([string]$SourceEvidence.aggregateSha256).ToLowerInvariant() -or
        $rstInv.Aggregate -cne ([string]$RestoredEvidence.aggregateSha256).ToLowerInvariant() -or
        $rstInv.Aggregate -cne $expectedChecksum) {
        throw ("Aggregate logical checksum mismatch: manifest={0}, source={1}, restored={2}." -f $expectedChecksum, $srcInv.Aggregate, $rstInv.Aggregate)
    }

    if ($separated) {
        $sourceColumns = @($SourceEvidence.securityMetadata.effectiveColumnPrivileges | ForEach-Object { "$($_.tableName)/$($_.columnName)" } | Sort-Object -CaseSensitive -Unique)
        $restoredColumns = @($RestoredEvidence.securityMetadata.effectiveColumnPrivileges | ForEach-Object { "$($_.tableName)/$($_.columnName)" } | Sort-Object -CaseSensitive -Unique)
        if (@(Compare-Object -ReferenceObject $sourceColumns -DifferenceObject $restoredColumns -CaseSensitive).Count -gt 0) {
            throw 'RestoredEvidence.securityMetadata.effectiveColumnPrivileges inventory differs from SourceEvidence.'
        }
    }

    Test-SecurityMetadataMatch `
        -SourceSec $SourceEvidence.securityMetadata `
        -RestoredSec $RestoredEvidence.securityMetadata `
        -ExpectedRuntimeRole $ExpectedRuntimeRole `
        -EvidenceOrigin ([string]$SourceEvidence.evidenceOrigin) `
        -IsRemappedMode $IsRemappedMode `
        -PsqlPath $PsqlPath `
        -PostgresHost $PostgresHost `
        -PostgresPort $PostgresPort `
        -AdminUser $AdminUser `
        -Profile $ExpectedMigrationProfile `
        -Migrations $SourceEvidence.migrations `
        -TargetDatabase $ExpectedDatabase

    $ownerForInvariants = if ([string]::IsNullOrWhiteSpace($ExpectedOwnerRole)) {
        [string]$SourceEvidence.connection.databaseOwner
    }
    else {
        $ExpectedOwnerRole
    }

    Test-DatabaseAndRoleSecurityInvariants `
        -RestoredSec $RestoredEvidence.securityMetadata `
        -ExpectedOwnerRole $ownerForInvariants `
        -ExpectedRuntimeRole $ExpectedRuntimeRole `
        -EvidenceOrigin ([string]$SourceEvidence.evidenceOrigin) `
        -RuntimeAccessWithheld $RuntimeAccessWithheld -Profile $ExpectedMigrationProfile
}

# Validate the invocation before reading evidence or contacting PostgreSQL.
Assert-FinviaPostgresM1Endpoint $PostgresHost $PostgresPort $ExpectedIsolatedSystemIdentifier 'Target' $TargetDatabase
Assert-FinviaPostgresM1Endpoint $ExpectedServerAddr $PostgresPort $ExpectedIsolatedSystemIdentifier 'Source' $ExpectedSourceDatabase
if ($ExpectedIsolatedSystemIdentifier -cne '') {
    if ($VerifyExistingOnly -or $RemappedOwner -or $AdminUser -cne 'postgres' -or $ExpectedRuntimeRole -cne 'finvia_app') {
        throw 'Isolated M1 recovery requires a fresh, ownership-preserving restore with the separated-role contract.'
    }
    Assert-FinviaM1LibpqEnvironment
}
$maintenanceArgument = Get-FinviaM1LibpqDatabase 'postgres' $ExpectedIsolatedSystemIdentifier $IsolatedTrustAnchor
$targetArgument = Get-FinviaM1LibpqDatabase $TargetDatabase $ExpectedIsolatedSystemIdentifier $IsolatedTrustAnchor
Assert-FinviaM1ProfileContract $ExpectedMigrationProfile $ExpectedSchemaCatalogSha256 $ExpectedIsolatedSystemIdentifier
if ($AdminUser -notmatch '^[a-zA-Z0-9_]+$') {
    throw "Invalid PostgreSQL admin user '$AdminUser'."
}
if ($ExpectedSourceDatabase -notmatch '^[a-zA-Z0-9_]+$') {
    throw "Invalid ExpectedSourceDatabase identifier '$ExpectedSourceDatabase'."
}
if ($ExpectedSourceEvidenceSha256 -notmatch '^[0-9a-fA-F]{64}$') {
    throw "ExpectedSourceEvidenceSha256 must be a 64-character SHA-256 hex string."
}
$expectedSourceEvidenceShaNormalized = $ExpectedSourceEvidenceSha256.ToLowerInvariant()

if ($ExpectedArtifactSha256 -notmatch '^[0-9a-fA-F]{64}$') {
    throw "ExpectedArtifactSha256 must be a 64-character SHA-256 hex string."
}
$expectedShaNormalized = $ExpectedArtifactSha256.ToLowerInvariant()

if (-not [string]::IsNullOrWhiteSpace($ExpectedManifestSha256) -and $ExpectedManifestSha256 -cnotmatch '^[0-9a-fA-F]{64}$') {
    throw "ExpectedManifestSha256 must be a 64-character SHA-256 hex string."
}
$expectedManifestShaNormalized = if ([string]::IsNullOrWhiteSpace($ExpectedManifestSha256)) { '' } else { $ExpectedManifestSha256.ToLowerInvariant() }

# F02: a remapped-owner restore always targets a database this run creates. Verifying an existing database
# with a remapped owner would suppress the owner and ACL comparisons that give the verification meaning,
# so refuse the combination before any external utility (psql, createdb, pg_restore) is invoked.
if ($VerifyExistingOnly -and $RemappedOwner) {
    throw "Refusing -VerifyExistingOnly combined with -RemappedOwner: existing-database verification requires the original owner and ACL evidence."
}

$authToken = if ($VerifyExistingOnly) { $ConfirmExistingVerify } else { $ConfirmDisposableRestore }
Assert-DisposableRestoreTarget -DatabaseName $TargetDatabase -AuthorizationToken $authToken -IsVerifyExistingOnly ([bool]$VerifyExistingOnly)

if (-not (Test-Path -LiteralPath $SourceEvidencePath -PathType Leaf)) {
    throw "Missing source evidence file at '$SourceEvidencePath'."
}

# Read source evidence bytes once, verify against ExpectedSourceEvidenceSha256, and parse those exact bytes.
$sourceEvidenceBytes = [System.IO.File]::ReadAllBytes($SourceEvidencePath)
$shaEv = [System.Security.Cryptography.SHA256]::Create()
try {
    $actualSourceEvidenceSha = ([System.BitConverter]::ToString($shaEv.ComputeHash($sourceEvidenceBytes))).Replace('-', '').ToLowerInvariant()
}
finally {
    $shaEv.Dispose()
}
if ($actualSourceEvidenceSha -cne $expectedSourceEvidenceShaNormalized) {
    throw "Source evidence SHA-256 '$actualSourceEvidenceSha' does not match trusted ExpectedSourceEvidenceSha256 '$expectedSourceEvidenceShaNormalized'."
}
$sourceEvidenceText = [System.Text.Encoding]::UTF8.GetString($sourceEvidenceBytes)
if (-not $sourceEvidenceText.TrimStart([char]0xfeff).TrimStart().StartsWith('{', [System.StringComparison]::Ordinal)) {
    throw 'SourceEvidence must be a JSON object.'
}
$jsonParameters = @{ InputObject = $sourceEvidenceText }
if ((Get-Command ConvertFrom-Json).Parameters.ContainsKey('DateKind')) {
    # Recent PowerShell versions otherwise convert ISO strings to DateTime before shape validation.
    $jsonParameters['DateKind'] = 'String'
}
$sourceEvidence = ConvertFrom-Json @jsonParameters
Assert-PostgresRestoreEvidence $sourceEvidence 'SourceEvidence' -ExpectedServerPort $PostgresPort `
    -ExpectedIsolatedSystemIdentifier $ExpectedIsolatedSystemIdentifier -ExpectedMigrationProfile $ExpectedMigrationProfile `
    -ExpectedSchemaCatalogSha256 $ExpectedSchemaCatalogSha256
if ($ExpectedMigrationProfile -gt 0) {
    if ($sourceEvidence.evidenceOrigin -cne 'BackupSnapshot' -or $sourceEvidence.connection.databaseOwner -cne 'finvia_owner' -or
        $RemappedOwner -or $ExpectedRuntimeRole -cne 'finvia_app') {
        throw 'A catalog-bound restore requires an original-owner BackupSnapshot and the separated-role contract.'
    }
    Test-DatabaseAndRoleSecurityInvariants -RestoredSec $sourceEvidence.securityMetadata `
        -ExpectedOwnerRole 'finvia_owner' -ExpectedRuntimeRole 'finvia_app' -EvidenceOrigin 'BackupSnapshot' -Profile $ExpectedMigrationProfile
    Test-AuditProtectionTriggers -SourceSec $sourceEvidence.securityMetadata -RestoredSec $sourceEvidence.securityMetadata `
        -Migrations $sourceEvidence.migrations -Profile $ExpectedMigrationProfile
    $sourceDigests = Test-DigestInventory -Digests $sourceEvidence.tableDigests -Label 'SourceEvidence' -Profile $ExpectedMigrationProfile
    if ($sourceDigests.Aggregate -cne $sourceEvidence.aggregateSha256) {
        throw 'SourceEvidence aggregate checksum does not match its profile table digests.'
    }
}

# Read the manifest bytes once, hash exactly those bytes, and parse those same bytes. The trusted
# manifest hash is required for -VerifyExistingOnly and for BackupSnapshot verification once the evidence
# origin is known, so this comparison always covers the bytes that were actually parsed.
if (-not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
    throw "Missing manifest file at '$ManifestPath'."
}
$manifestBytes = [System.IO.File]::ReadAllBytes($ManifestPath)
$actualManifestSha = Get-BytesSha256Hex -Bytes $manifestBytes
$manifest = ([System.Text.Encoding]::UTF8.GetString($manifestBytes)) | ConvertFrom-Json
if ([string]$manifest.provider -ne 'PostgreSql') {
    throw "Expected PostgreSql manifest, found '$($manifest.provider)'."
}
if ([string]$sourceEvidence.connection.currentDatabase -cne $ExpectedSourceDatabase) {
    throw "Source evidence database '$($sourceEvidence.connection.currentDatabase)' does not match ExpectedSourceDatabase '$ExpectedSourceDatabase'."
}
if ([string]$manifest.databaseIdentity -cne $ExpectedSourceDatabase) {
    throw "Manifest databaseIdentity '$($manifest.databaseIdentity)' does not match ExpectedSourceDatabase '$ExpectedSourceDatabase'."
}
if ([string]$sourceEvidence.evidenceOrigin -cne [string]$manifest.evidenceOrigin) {
    throw "Evidence origin mismatch: sourceEvidence='$($sourceEvidence.evidenceOrigin)' manifest='$($manifest.evidenceOrigin)'."
}

$manifestShaRequired = ($VerifyExistingOnly -or [string]$sourceEvidence.evidenceOrigin -ceq 'BackupSnapshot')
if ($manifestShaRequired -and [string]::IsNullOrWhiteSpace($expectedManifestShaNormalized)) {
    throw "ExpectedManifestSha256 is required for -VerifyExistingOnly and for BackupSnapshot verification; supply the independently trusted manifest SHA-256."
}
if (-not [string]::IsNullOrWhiteSpace($expectedManifestShaNormalized) -and $actualManifestSha -cne $expectedManifestShaNormalized) {
    throw "Manifest SHA-256 '$actualManifestSha' does not match trusted ExpectedManifestSha256 '$expectedManifestShaNormalized'."
}

$srcSnapProp = $sourceEvidence.connection.PSObject.Properties['importedSnapshotId']
$srcSnapshotId = if ($srcSnapProp) { [string]$sourceEvidence.connection.importedSnapshotId } else { '' }
$manSnapProp = $manifest.PSObject.Properties['snapshotId']
$manSnapshotId = if ($manSnapProp) { [string]$manifest.snapshotId } else { '' }

if ([string]$sourceEvidence.evidenceOrigin -ceq 'BackupSnapshot') {
    if ([string]::IsNullOrWhiteSpace($manSnapshotId) -or ($manSnapshotId -notmatch '^[0-9a-fA-F]+-[0-9a-fA-F]+-[0-9]+$')) {
        throw "BackupSnapshot manifest requires a valid snapshotId (got '$manSnapshotId')."
    }
    if ($srcSnapshotId -cne $manSnapshotId) {
        throw "Snapshot identity mismatch: sourceEvidence='$srcSnapshotId' manifest='$manSnapshotId'."
    }
}
elseif (-not [string]::IsNullOrWhiteSpace($srcSnapshotId) -or -not [string]::IsNullOrWhiteSpace($manSnapshotId)) {
    throw "PreservedSourcePostHoc evidence and manifest must not carry snapshotId (source='$srcSnapshotId', manifest='$manSnapshotId')."
}

if (-not [string]::IsNullOrWhiteSpace($PostRestoreEvidenceOutputPath)) {
    [Finvia.BackupNative.FsGuard]::AssertNoReparsePoint($PostRestoreEvidenceOutputPath)
    $restoredEvDir = [System.IO.Path]::GetFullPath((Split-Path -Parent ([System.IO.Path]::GetFullPath($PostRestoreEvidenceOutputPath)))).TrimEnd('\') + '\'
    foreach ($srcArt in @($BackupPath, $ManifestPath, $SourceEvidencePath)) {
        $srcArtDir = [System.IO.Path]::GetFullPath((Split-Path -Parent ([System.IO.Path]::GetFullPath($srcArt)))).TrimEnd('\') + '\'
        if ($restoredEvDir.StartsWith($srcArtDir, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "PostRestoreEvidenceOutputPath '$PostRestoreEvidenceOutputPath' must be outside the source backup directory '$srcArtDir'."
        }
    }
}
Test-SupportedMigrationProfile -Migrations $sourceEvidence.migrations -Label 'SourceEvidence' -ExpectedProfile $ExpectedMigrationProfile
Test-SupportedMigrationProfile -Migrations $manifest.migrations -Label 'Manifest' -ExpectedProfile $ExpectedMigrationProfile
$srcMigsSorted = (@($sourceEvidence.migrations | ForEach-Object { [string]$_ } | Sort-Object -Unique) -join ',')
$manMigsSorted = (@($manifest.migrations | ForEach-Object { [string]$_ } | Sort-Object -Unique) -join ',')
if ($srcMigsSorted -cne $manMigsSorted) {
    throw "Source evidence migrations [$srcMigsSorted] do not match manifest migrations [$manMigsSorted]."
}

$expectedDbOwner = if ($RemappedOwner) { $AdminUser } else { [string]$sourceEvidence.connection.databaseOwner }
if ([string]::IsNullOrWhiteSpace($expectedDbOwner) -or $expectedDbOwner -notmatch '^[a-zA-Z0-9_]+$') {
    throw "Invalid or missing expected database owner '$expectedDbOwner' in source evidence."
}

# The database ACL contract grants CONNECT to the runtime role only when the verified source evidence carries
# the separated-role contract (BackupSnapshot). Historical PreservedSourcePostHoc evidence cannot establish
# that contract, so it gets the single-role baseline: only the effective owner holds database privileges.
$runtimeContractRole = if ([string]$sourceEvidence.evidenceOrigin -ceq 'BackupSnapshot') { $ExpectedRuntimeRole } else { '' }
if ([string]$sourceEvidence.evidenceOrigin -ceq 'BackupSnapshot' -and
    ([string]::IsNullOrWhiteSpace($runtimeContractRole) -or $runtimeContractRole -ceq $expectedDbOwner)) {
    throw 'BackupSnapshot verification requires an expected runtime role distinct from the database owner.'
}
$runtimeAccessWithheld = -not $VerifyExistingOnly -and $runtimeContractRole -cne ''

if (([string]$manifest.artifactSha256).ToLowerInvariant() -cne $expectedShaNormalized) {
    throw "Manifest artifactSha256 '$($manifest.artifactSha256)' does not match trusted ExpectedArtifactSha256 '$expectedShaNormalized'."
}

$sourceArchiveSha = Get-FileSha256Hex -Path $BackupPath
if ($sourceArchiveSha -cne $expectedShaNormalized) {
    throw "Source archive SHA-256 '$sourceArchiveSha' does not match trusted ExpectedArtifactSha256 '$expectedShaNormalized'."
}

$verifyScript = Join-Path $PSScriptRoot 'Test-FinviaBackupManifest.ps1'
if (-not (Test-Path -LiteralPath $verifyScript -PathType Leaf)) {
    throw "Missing manifest verifier at '$verifyScript'."
}

$verifyArgs = @{
    BackupPath    = $BackupPath
    ManifestPath  = $ManifestPath
    PgRestorePath = $PgRestorePath
}
if (-not [string]::IsNullOrWhiteSpace($SqliteAssemblyPath)) {
    $verifyArgs['SqliteAssemblyPath'] = $SqliteAssemblyPath
}

$prevErr = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try {
    & $verifyScript @verifyArgs
    $verifyExit = $LASTEXITCODE
}
finally {
    $ErrorActionPreference = $prevErr
}
if ($verifyExit -ne 0) {
    throw "Manifest and archive verification failed with exit code $verifyExit."
}

$requiredTools = @($PsqlPath, $PgRestorePath)
foreach ($exe in $requiredTools) {
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
        throw "Required PostgreSQL tool not found at '$exe'."
    }
}

$previousPgPassword = [Environment]::GetEnvironmentVariable('PGPASSWORD', 'Process')
$allocations = New-Object System.Collections.Generic.List[IntPtr]
$restoreStarted = $false
$stagingDir = Join-Path ([System.IO.Path]::GetTempPath()) ("finvia-stage-" + [Guid]::NewGuid().ToString('N'))
$stagingBackupPath = Join-Path $stagingDir "restore.dump"
$preflightSqlPath = Join-Path $stagingDir "preflight.sql"
$createTargetSqlPath = Join-Path $stagingDir "create-target.sql"
$aclEnforceSqlPath = Join-Path $stagingDir "database-acl-enforce.sql"
$aclVerifySqlPath = Join-Path $stagingDir "database-acl-verify.sql"
$enableConnectionsSqlPath = Join-Path $stagingDir "enable-connections.sql"
$aclReleaseSqlPath = Join-Path $stagingDir "database-acl-release.sql"
$restoredEvidencePath = if ([string]::IsNullOrWhiteSpace($PostRestoreEvidenceOutputPath)) {
    if ($VerifyExistingOnly) {
        $evStamp = (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ', [System.Globalization.CultureInfo]::InvariantCulture)
        Join-Path ([System.IO.Path]::GetTempPath()) ("finvia-existing-verify-$evStamp-" + [Guid]::NewGuid().ToString('N').Substring(0, 8) + ".json")
    } else {
        Join-Path ([System.IO.Path]::GetTempPath()) ("finvia-restored-evidence-" + [Guid]::NewGuid().ToString('N') + ".json")
    }
} else {
    $PostRestoreEvidenceOutputPath
}

try {
    New-RestrictedStagingDirectory -Path $stagingDir
    Assert-RestrictedStagingDirectoryAcl -Path $stagingDir

    $secret = if ($AdminPassword -and $AdminPassword.Length -gt 0) {
        $AdminPassword
    } else {
        Read-Host -Prompt "Password for PostgreSQL administrator '$AdminUser'" -AsSecureString
    }
    if (-not $secret -or $secret.Length -eq 0) {
        throw 'Empty administrator password.'
    }

    $ptr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
    $allocations.Add($ptr)
    $env:PGPASSWORD = [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr)

    # Parameterized read-only identity, target, and expected-owner role check via create-only -f SQL file.
    $preflightIdentity = if ($ExpectedIsolatedSystemIdentifier -cne '') {
        Get-FinviaM1IdentitySql -SystemIdentifier $ExpectedIsolatedSystemIdentifier -Database 'postgres'
    } else { '' }
    $preflightSql = @"
BEGIN TRANSACTION READ ONLY;
SET LOCAL search_path = pg_catalog;
$preflightIdentity
SELECT current_database() || '|' || current_user || '|' || COALESCE(host(inet_server_addr()), '') || '|' || COALESCE(inet_server_port()::text, '') || '|' || (SELECT count(*) FROM pg_database WHERE datname = :'target_db') || '|' || (SELECT count(*) FROM pg_roles WHERE rolname = :'expected_owner') || '|' || (SELECT r.rolsuper::text FROM pg_roles r WHERE r.rolname = current_user);
COMMIT;
"@
    [Finvia.BackupNative.FsGuard]::WriteCreateOnlyUtf8File($preflightSqlPath, $preflightSql)

    $prevErr = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $preflightOut = & $PsqlPath -X -q -t -A -w -h $PostgresHost -p $PostgresPort -U $AdminUser -d $maintenanceArgument -v 'ON_ERROR_STOP=1' -v "target_db=$TargetDatabase" -v "expected_owner=$expectedDbOwner" -f $preflightSqlPath 2>&1
        $pfExit = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevErr
    }
    if ($pfExit -ne 0) {
        throw "Preflight identity query failed (exit $pfExit): $($preflightOut -join ' ')"
    }

    $pfParts = (@($preflightOut | Where-Object { $_ -match '\|' }) | Select-Object -First 1) -split '\|'
    if ($pfParts.Count -ne 7 -or $pfParts[0] -cne 'postgres' -or $pfParts[1] -cne $AdminUser) {
        throw "Unexpected server/admin identity during preflight: '$($pfParts -join '|')'."
    }
    if ($pfParts[2] -cne $ExpectedServerAddr -or [int]$pfParts[3] -ne $PostgresPort) {
        throw "Unexpected server endpoint '$($pfParts[2]):$($pfParts[3])' (expected '${ExpectedServerAddr}:${PostgresPort}')."
    }
    if ($VerifyExistingOnly) {
        if ([int]$pfParts[4] -ne 1) {
            throw "Target database '$TargetDatabase' does not exist for -VerifyExistingOnly."
        }
    }
    elseif ([int]$pfParts[4] -ne 0) {
        throw "Refusing to restore into existing database '$TargetDatabase'. Supply a new disposable database name."
    }
    if ([int]$pfParts[5] -ne 1) {
        throw "Expected database owner role '$expectedDbOwner' does not exist in PostgreSQL cluster."
    }
    # Restore uses a superuser so the administrator can establish the ACL and connect while runtime
    # access is withheld. The database owner also retains its privileges when connections are enabled.
    if (-not $VerifyExistingOnly -and $pfParts[6] -notin @('true', 't')) {
        throw "Administrator '$AdminUser' is not a superuser; establishing the disposable target's database ACL before restore requires one."
    }

    $dbAclVars = @{
        target_db    = $TargetDatabase
        target_oid   = ''
        owner_role   = $expectedDbOwner
        runtime_role = $runtimeContractRole
    }
    if (-not $VerifyExistingOnly) {
        # Copy backup to restricted staging directory and verify hash.
        [System.IO.File]::Copy($BackupPath, $stagingBackupPath, $true)
        $stagingSha = Get-FileSha256Hex -Path $stagingBackupPath
        if ($stagingSha -cne $expectedShaNormalized) {
            throw "Staging archive SHA-256 '$stagingSha' does not match trusted ExpectedArtifactSha256 '$expectedShaNormalized'."
        }

        # Create the disposable target with connections disabled so the default PUBLIC CONNECT/TEMPORARY
        # posture is never reachable by a session, then establish the database ACL through the maintenance
        # database and enable connections only after those postconditions pass.
        New-FinviaRestoreSqlFile -Path $createTargetSqlPath -Content (Get-FinviaCreateTargetSql)
        $createdOid = @(Invoke-FinviaPsqlScript -SqlPath $createTargetSqlPath -DatabaseName 'postgres' -Phase "Disposable target creation for '$TargetDatabase'" -Variables $dbAclVars)

        # Record incomplete restore state immediately after successful target creation: every later failure,
        # including one before pg_restore, leaves this disposable database for owner inspection.
        $restoreStarted = $true
        if ($createdOid.Count -ne 1 -or [string]$createdOid[0] -cnotmatch '^[1-9][0-9]*$') {
            throw "Could not identify the newly created database '$TargetDatabase' by OID."
        }
        $dbAclVars.target_oid = [string]$createdOid[0]

        New-FinviaRestoreSqlFile -Path $aclEnforceSqlPath -Content (Get-FinviaDatabaseAclSql -Phase Establish)
        $null = Invoke-FinviaPsqlScript -SqlPath $aclEnforceSqlPath -DatabaseName 'postgres' -Phase "Pre-restore database ACL establishment for '$TargetDatabase'" -Variables $dbAclVars

        New-FinviaRestoreSqlFile -Path $enableConnectionsSqlPath -Content (Get-FinviaDatabaseAclSql -Phase Enable)
        $null = Invoke-FinviaPsqlScript -SqlPath $enableConnectionsSqlPath -DatabaseName 'postgres' -Phase "Checking the staged ACL and enabling connections on '$TargetDatabase'" -Variables $dbAclVars

        $emptyCheckSql = "SELECT current_database() || '|' || current_user || '|' || COALESCE(host(inet_server_addr()), '') || '|' || COALESCE(inet_server_port()::text, '') || '|' || (SELECT count(*) FROM pg_tables WHERE schemaname = 'public');"
        if ($ExpectedIsolatedSystemIdentifier -cne '') {
            $emptyCheckSql = $emptyCheckSql.TrimEnd(';') + " WHERE (SELECT system_identifier::text FROM pg_catalog.pg_control_system()) = '$ExpectedIsolatedSystemIdentifier';"
        }
        $prevErr = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            $emptyCheckOut = & $PsqlPath -X -q -t -A -w -h $PostgresHost -p $PostgresPort -U $AdminUser -d $targetArgument -v 'ON_ERROR_STOP=1' -c $emptyCheckSql 2>&1
            $emptyExit = $LASTEXITCODE
        }
        finally {
            $ErrorActionPreference = $prevErr
        }
        $expectedEmptyLine = "$TargetDatabase|$AdminUser|$ExpectedServerAddr|$PostgresPort|0"
        if ($emptyExit -ne 0 -or (@($emptyCheckOut | Where-Object { $_ -ceq $expectedEmptyLine }).Count -eq 0)) {
            throw "New target database '$TargetDatabase' failed identity/empty-state precondition."
        }

        # Revalidate staged archive SHA-256 immediately before invoking pg_restore.
        $preRestoreStageSha = Get-FileSha256Hex -Path $stagingBackupPath
        if ($preRestoreStageSha -cne $expectedShaNormalized) {
            throw "Pre-restore staging archive SHA-256 '$preRestoreStageSha' does not match trusted ExpectedArtifactSha256 '$expectedShaNormalized'."
        }

        $restoreArgs = @('-h', $PostgresHost, '-p', [string]$PostgresPort, '-U', $AdminUser, '--exit-on-error', '--single-transaction', '-d', $targetArgument)
        if ($RemappedOwner) {
            $restoreArgs += @('--no-owner', '--no-acl')
        }
        $restoreArgs += $stagingBackupPath

        $prevErr = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            & $PgRestorePath @restoreArgs 2>&1 | Out-Null
            $restoreExit = $LASTEXITCODE
        }
        finally {
            $ErrorActionPreference = $prevErr
        }
        if ($restoreExit -ne 0) {
            throw "pg_restore failed for '$TargetDatabase' (exit $restoreExit). INCOMPLETE_RESTORE_STATE: manual owner inspection required."
        }
    }

    # Verify the applicable ACL and target preconditions before opening an evidence connection.
    $verifyAclPhase = if ($VerifyExistingOnly) { 'VerifyExisting' } else { 'VerifyStaged' }
    $verifyAclLabel = if ($VerifyExistingOnly) { 'Existing database ACL verification' } else { 'Post-restore database ACL verification' }
    New-FinviaRestoreSqlFile -Path $aclVerifySqlPath -Content (Get-FinviaDatabaseAclSql -Phase $verifyAclPhase)
    $null = Invoke-FinviaPsqlScript -SqlPath $aclVerifySqlPath -DatabaseName 'postgres' -Phase "$verifyAclLabel for '$TargetDatabase'" -Variables $dbAclVars

    $restoredEvidence = Invoke-FinviaPostgresEvidenceCollection `
        -Database $TargetDatabase `
        -OutputPath $restoredEvidencePath `
        -PgHost $PostgresHost `
        -PgPort $PostgresPort `
        -PgUser $AdminUser `
        -PsqlPath $PsqlPath `
        -EvidenceOrigin 'PostRestoreVerification' `
        -ExpectedDatabase $TargetDatabase `
        -ExpectedServerAddr $ExpectedServerAddr `
        -ExpectedServerPort $PostgresPort `
        -ExpectedIsolatedSystemIdentifier $ExpectedIsolatedSystemIdentifier `
        -IsolatedTrustAnchor $IsolatedTrustAnchor `
        -ExpectedMigrationProfile $ExpectedMigrationProfile `
        -ExpectedSchemaCatalogSha256 $ExpectedSchemaCatalogSha256 `
        -ExpectedUser $AdminUser

    Test-PostRestoreVerification `
        -RestoredEvidence $restoredEvidence `
        -SourceEvidence $sourceEvidence `
        -Manifest $manifest `
        -ExpectedDatabase $TargetDatabase `
        -ExpectedRuntimeRole $ExpectedRuntimeRole `
        -ExpectedOwnerRole $expectedDbOwner `
        -IsRemappedMode ([bool]$RemappedOwner) `
        -RuntimeAccessWithheld $runtimeAccessWithheld `
        -ExpectedServerPort $PostgresPort `
        -ExpectedIsolatedSystemIdentifier $ExpectedIsolatedSystemIdentifier `
        -ExpectedMigrationProfile $ExpectedMigrationProfile `
        -ExpectedSchemaCatalogSha256 $ExpectedSchemaCatalogSha256

    if ($runtimeAccessWithheld) {
        New-FinviaRestoreSqlFile -Path $aclReleaseSqlPath -Content (Get-FinviaDatabaseAclSql -Phase ReleaseRuntime)
        $null = Invoke-FinviaPsqlScript -SqlPath $aclReleaseSqlPath -DatabaseName 'postgres' -Phase "Releasing verified target '$TargetDatabase' to the runtime role" -Variables $dbAclVars
    }

    if ($VerifyExistingOnly) {
        Write-Output ("POSTGRES_EXISTING_RESTORE_VERIFIED: db={0} sourceOrigin={1} restoredOrigin={2} artifactSha256={3} aggregateSha256={4} evidencePath={5}" -f $TargetDatabase, $sourceEvidence.evidenceOrigin, $restoredEvidence.evidenceOrigin, $expectedShaNormalized, $restoredEvidence.aggregateSha256, $restoredEvidencePath)
    }
    elseif ($RemappedOwner) {
        Write-Output ("POSTGRES_REMAPPED_RESTORE_VERIFIED: db={0} sourceOrigin={1} restoredOrigin={2} artifactSha256={3} aggregateSha256={4}" -f $TargetDatabase, $sourceEvidence.evidenceOrigin, $restoredEvidence.evidenceOrigin, $expectedShaNormalized, $restoredEvidence.aggregateSha256)
    }
    else {
        Write-Output ("POSTGRES_RESTORE_VERIFIED: db={0} sourceOrigin={1} restoredOrigin={2} artifactSha256={3} aggregateSha256={4}" -f $TargetDatabase, $sourceEvidence.evidenceOrigin, $restoredEvidence.evidenceOrigin, $expectedShaNormalized, $restoredEvidence.aggregateSha256)
    }
}
catch {
    if ($restoreStarted) {
        Write-Warning "INCOMPLETE_RESTORE_STATE: disposable database '$TargetDatabase' was not dropped automatically."
    }
    throw
}
finally {
    foreach ($ownedFile in @($stagingBackupPath, $preflightSqlPath, $createTargetSqlPath, $aclEnforceSqlPath, $aclVerifySqlPath, $enableConnectionsSqlPath, $aclReleaseSqlPath)) {
        if ([Finvia.BackupNative.FsGuard]::IsOwnedByCurrentUserRegularFile($ownedFile)) {
            Remove-Item -LiteralPath $ownedFile -Force -ErrorAction SilentlyContinue
        }
    }
    if (Test-Path -LiteralPath $stagingDir) {
        try { [System.IO.Directory]::Delete($stagingDir, $false) } catch {}
    }
    if (-not $VerifyExistingOnly -and [string]::IsNullOrWhiteSpace($PostRestoreEvidenceOutputPath) -and (Test-Path -LiteralPath $restoredEvidencePath)) {
        Remove-Item -LiteralPath $restoredEvidencePath -Force -ErrorAction SilentlyContinue
    }
    foreach ($p in $allocations) {
        if ($p -ne [IntPtr]::Zero) {
            [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($p)
        }
    }
    [Environment]::SetEnvironmentVariable('PGPASSWORD', $previousPgPassword, 'Process')
}
