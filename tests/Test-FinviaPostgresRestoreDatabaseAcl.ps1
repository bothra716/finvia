#requires -Version 5.1
<#
.SYNOPSIS
    Runs the production restore ACL SQL on a separately authorised, fresh PostgreSQL 18 test cluster.
.DESCRIPTION
    Creates test roles and one disposable database. The cluster is retained for inspection.
    Use only a fresh, isolated cluster on 127.0.0.1:55432 with test-role login enabled.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateRange(1024, 65535)][int]$PostgresPort,
    [Parameter(Mandatory)][ValidatePattern('^[1-9][0-9]{0,19}$')][string]$ExpectedSystemIdentifier,
    [Parameter(Mandatory)][string]$ConfirmIsolatedPostgresAclTests,
    [string]$PsqlPath = 'C:\Program Files\PostgreSQL\18\bin\psql.exe'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($PostgresPort -ne 55432) {
    throw 'The PostgreSQL ACL test harness requires -PostgresPort 55432.'
}
if ($ConfirmIsolatedPostgresAclTests -cne "I_APPROVE_POSTGRES_ACL_TESTS_ON_$ExpectedSystemIdentifier") {
    throw 'Use a separately authorised disposable cluster and confirm its exact system identifier.'
}

function Invoke-AclTestSql {
    param(
        [string]$Sql,
        [hashtable]$Variables = @{},
        [string]$DatabaseName = 'postgres',
        [string]$UserName = 'postgres',
        [string]$ExpectedError = ''
    )

    $psqlArgs = @('-X', '-q', '-t', '-A', '-w', '-h', '127.0.0.1', '-p', [string]$PostgresPort,
        '-U', $UserName, '-d', $DatabaseName, '-v', 'ON_ERROR_STOP=1')
    foreach ($name in $Variables.Keys) {
        $psqlArgs += @('-v', ('{0}={1}' -f $name, $Variables[$name]))
    }
    $savedErrorPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = $Sql | & $PsqlPath @psqlArgs 2>&1
        $exitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $savedErrorPreference
    }
    $outputText = $output -join "`n"
    if ($ExpectedError) {
        if ($exitCode -eq 0 -or $outputText -notmatch $ExpectedError) {
            throw "Expected PostgreSQL to reject the operation with '$ExpectedError' (exit $exitCode): $outputText"
        }
        return
    }
    if ($exitCode -ne 0) {
        throw "PostgreSQL test command failed (exit $exitCode): $outputText"
    }
    return $outputText
}

# Extract only the SQL generators. The production restore script's entry point is never invoked.
$restoreScript = Join-Path (Split-Path -Parent $PSScriptRoot) 'scripts\Test-FinviaPostgresRestore.ps1'
$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($restoreScript, [ref]$tokens, [ref]$errors)
if ($errors.Count -gt 0) { throw ($errors | Out-String) }
foreach ($functionName in @('Get-FinviaCreateTargetSql', 'Get-FinviaDatabaseAclSql')) {
    $definition = $ast.Find({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $functionName
    }, $true)
    if (-not $definition) { throw "Missing production SQL generator '$functionName'." }
    . ([scriptblock]::Create($definition.Extent.Text))
}

$identity = Invoke-AclTestSql -Sql @'
BEGIN TRANSACTION READ ONLY;
SET LOCAL search_path = pg_catalog;
SELECT c.system_identifier, host(inet_server_addr()), inet_server_port(), current_database(),
       session_user, current_user, r.rolsuper, current_setting('server_version_num')::int / 10000,
       ARRAY(SELECT datname::text FROM pg_database ORDER BY datname) = ARRAY['postgres', 'template0', 'template1']
FROM pg_control_system() c, pg_roles r WHERE r.rolname = current_user;
COMMIT;
'@
if ($identity -cne "$ExpectedSystemIdentifier|127.0.0.1|$PostgresPort|postgres|postgres|postgres|t|18|t") {
    throw 'The endpoint is not the approved fresh PostgreSQL 18 test cluster.'
}

$suffix = [Guid]::NewGuid().ToString('N').Substring(0, 12)
$target = "finvia_ag01_verify_acl_test_$suffix"
$owner = "m1_acl_owner_$suffix"
$runtime = "m1_acl_runtime_$suffix"
$other = "m1_acl_other_$suffix"
$dbVars = @{ target_db = $target; owner_role = $owner; runtime_role = $runtime; other_role = $other }

$null = Invoke-AclTestSql -Variables $dbVars -Sql @'
SELECT format('CREATE ROLE %I LOGIN NOINHERIT', role_name)
FROM (VALUES (:'owner_role'), (:'runtime_role'), (:'other_role')) AS roles(role_name)
\gexec
'@
$createdOid = Invoke-AclTestSql -Sql (Get-FinviaCreateTargetSql) -Variables $dbVars
if ($createdOid -cnotmatch '^[1-9][0-9]*$') { throw "Invalid created database OID '$createdOid'." }
$dbVars.target_oid = $createdOid

function Get-TestAclState {
    Invoke-AclTestSql -Variables $dbVars -Sql @'
SELECT d.datallowconn, pg_get_userbyid(d.datdba), COALESCE((
    SELECT string_agg(format('%s:%s:%s:%s', a.grantee::regrole, a.privilege_type, a.grantor::regrole,
                             CASE WHEN a.is_grantable THEN 't' ELSE 'f' END),
                      ',' ORDER BY a.grantee::regrole::text, a.privilege_type)
    FROM aclexplode(d.datacl) a
), 'default')
FROM pg_database d WHERE d.oid = :'target_oid'::oid AND d.datname = :'target_db';
'@
}

function Assert-RejectedTransition {
    param([string]$Phase, [string]$ExpectedError, [hashtable]$Variables = $dbVars)

    $before = Get-TestAclState
    Invoke-AclTestSql -Sql (Get-FinviaDatabaseAclSql -Phase $Phase) -Variables $Variables -ExpectedError $ExpectedError
    if ((Get-TestAclState) -cne $before) { throw "$Phase changed the ACL or connection state on rejection." }
}

$ownerAcl = "$($owner):CONNECT:$($owner):f,$($owner):CREATE:$($owner):f,$($owner):TEMPORARY:$($owner):f"
if ((Get-TestAclState) -cne "f|$owner|default") { throw 'Target was not created with connections disabled.' }
Invoke-AclTestSql -Sql 'SELECT 1;' -DatabaseName $target -ExpectedError 'not currently accepting connections'
Assert-RejectedTransition -Phase Enable -ExpectedError 'exact database ACL'

$null = Invoke-AclTestSql -Sql (Get-FinviaDatabaseAclSql -Phase Establish) -Variables $dbVars
if ((Get-TestAclState) -cne "f|$owner|$ownerAcl") { throw 'Established ACL does not match the owner-only contract.' }

# Introduce real drift after successful establishment. Each failure must leave the target disabled.
$aclDrift = @(
    @{ Change = "GRANT CONNECT ON DATABASE %I TO PUBLIC"; Undo = "REVOKE CONNECT ON DATABASE %I FROM PUBLIC"; Role = 'owner_role' },
    @{ Change = "GRANT CONNECT ON DATABASE %I TO %I"; Undo = "REVOKE CONNECT ON DATABASE %I FROM %I"; Role = 'other_role' },
    @{ Change = "GRANT CREATE ON DATABASE %I TO %I"; Undo = "REVOKE CREATE ON DATABASE %I FROM %I"; Role = 'runtime_role' },
    @{ Change = "GRANT CONNECT ON DATABASE %I TO %I WITH GRANT OPTION"; Undo = "REVOKE CONNECT ON DATABASE %I FROM %I"; Role = 'runtime_role' },
    @{ Change = "REVOKE CREATE ON DATABASE %I FROM %I"; Undo = "GRANT CREATE ON DATABASE %I TO %I"; Role = 'owner_role' },
    @{ Change = "REVOKE TEMPORARY ON DATABASE %I FROM %I"; Undo = "GRANT TEMPORARY ON DATABASE %I TO %I"; Role = 'owner_role' }
)
foreach ($drift in $aclDrift) {
    # Only fixed format strings and the chosen role-variable names above are interpolated.
    $null = Invoke-AclTestSql -Variables $dbVars -Sql "SELECT format('$($drift.Change)', :'target_db', :'$($drift.Role)') \gexec"
    Assert-RejectedTransition -Phase Enable -ExpectedError 'exact database ACL'
    $null = Invoke-AclTestSql -Variables $dbVars -Sql "SELECT format('$($drift.Undo)', :'target_db', :'$($drift.Role)') \gexec"
}
$wrongOwner = $dbVars.Clone()
$wrongOwner.owner_role = $other
Assert-RejectedTransition -Phase Enable -Variables $wrongOwner -ExpectedError 'unexpected database owner'
$wrongOid = $dbVars.Clone()
$wrongOid.target_oid = '1'
Assert-RejectedTransition -Phase Enable -Variables $wrongOid -ExpectedError 'database OID'

$null = Invoke-AclTestSql -Variables $dbVars -Sql "SELECT format('ALTER DATABASE %I SET statement_timeout TO 1', :'target_db') \gexec"
Assert-RejectedTransition -Phase Enable -ExpectedError 'database-scoped settings'
$null = Invoke-AclTestSql -Variables $dbVars -Sql "SELECT format('ALTER DATABASE %I RESET statement_timeout', :'target_db') \gexec"

$null = Invoke-AclTestSql -Sql (Get-FinviaDatabaseAclSql -Phase Enable) -Variables $dbVars
if ((Get-TestAclState) -cne "t|$owner|$ownerAcl") { throw 'Enable did not preserve the staged ACL.' }
Assert-RejectedTransition -Phase Enable -ExpectedError 'connection state'
if ((Invoke-AclTestSql -Sql 'SELECT current_user;' -DatabaseName $target -UserName $owner) -cne $owner) {
    throw 'Owner could not connect to the enabled target.'
}
Invoke-AclTestSql -Sql 'SELECT 1;' -DatabaseName $target -UserName $runtime -ExpectedError 'permission denied for database'
Invoke-AclTestSql -Sql 'SELECT 1;' -DatabaseName $target -UserName $other -ExpectedError 'permission denied for database'

$null = Invoke-AclTestSql -Variables $dbVars -Sql "SELECT format('GRANT TEMPORARY ON DATABASE %I TO %I', :'target_db', :'runtime_role') \gexec"
Assert-RejectedTransition -Phase VerifyStaged -ExpectedError 'exact database ACL'
Assert-RejectedTransition -Phase ReleaseRuntime -ExpectedError 'exact database ACL'
$null = Invoke-AclTestSql -Variables $dbVars -Sql "SELECT format('REVOKE TEMPORARY ON DATABASE %I FROM %I', :'target_db', :'runtime_role') \gexec"

$null = Invoke-AclTestSql -Sql (Get-FinviaDatabaseAclSql -Phase VerifyStaged) -Variables $dbVars
$null = Invoke-AclTestSql -Sql (Get-FinviaDatabaseAclSql -Phase ReleaseRuntime) -Variables $dbVars
$finalAcl = "$ownerAcl,$($runtime):CONNECT:$($owner):f"
if ((Get-TestAclState) -cne "t|$owner|$finalAcl") { throw 'Final database ACL does not match the approved contract.' }
$access = Invoke-AclTestSql -DatabaseName $target -UserName $runtime -Sql @'
SELECT current_user, has_database_privilege(current_user, current_database(), 'CONNECT'),
       has_database_privilege(current_user, current_database(), 'CREATE'),
       has_database_privilege(current_user, current_database(), 'TEMPORARY'),
       has_database_privilege(current_user, current_database(), 'CONNECT WITH GRANT OPTION');
'@
if ($access -cne "$runtime|t|f|f|f") { throw "Unexpected runtime access: $access" }
Invoke-AclTestSql -Sql 'SELECT 1;' -DatabaseName $target -UserName $other -ExpectedError 'permission denied for database'
$null = Invoke-AclTestSql -Sql (Get-FinviaDatabaseAclSql -Phase VerifyExisting) -Variables $dbVars
$null = Invoke-AclTestSql -Variables $dbVars -Sql "SELECT format('GRANT CONNECT ON DATABASE %I TO %I WITH GRANT OPTION', :'target_db', :'runtime_role') \gexec"
Assert-RejectedTransition -Phase VerifyExisting -ExpectedError 'exact database ACL'
$null = Invoke-AclTestSql -Variables $dbVars -Sql "SELECT format('REVOKE GRANT OPTION FOR CONNECT ON DATABASE %I FROM %I', :'target_db', :'runtime_role') \gexec"
if ((Get-TestAclState) -cne "t|$owner|$finalAcl") { throw 'Final database ACL did not match the approved contract after the test reverted the injected grant option.' }

Write-Output "POSTGRES_RESTORE_DATABASE_ACL_TESTS_PASSED: target=$target cluster=$ExpectedSystemIdentifier"
