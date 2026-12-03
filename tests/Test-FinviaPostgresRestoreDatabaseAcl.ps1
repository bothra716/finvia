#requires -Version 5.1
<#
.SYNOPSIS
    Runs the production restore ACL SQL on a separately authorised, fresh PostgreSQL 18 test cluster.
.DESCRIPTION
    Use only a fresh, isolated PostgreSQL 18 cluster with SCRAM on 127.0.0.1:55432.
    Enter the postgres password at the secure prompt or supply -AdminPassword as a SecureString.
    Creates three temporary logins and one disposable database. Cleanup disables the test logins
    and clears their passwords. The roles and database are retained for inspection.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateRange(1024, 65535)][int]$PostgresPort,
    [Parameter(Mandatory)][ValidatePattern('^[1-9][0-9]{0,19}$')][string]$ExpectedSystemIdentifier,
    [Parameter(Mandatory)][string]$ConfirmIsolatedPostgresAclTests,
    [string]$PsqlPath = 'C:\Program Files\PostgreSQL\18\bin\psql.exe',
    [securestring]$AdminPassword
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($PostgresPort -ne 55432) {
    throw 'The PostgreSQL ACL test harness requires -PostgresPort 55432.'
}
if ($ConfirmIsolatedPostgresAclTests -cne "I_APPROVE_POSTGRES_ACL_TESTS_ON_$ExpectedSystemIdentifier") {
    throw 'Use a separately authorised disposable cluster and confirm its exact system identifier.'
}

$scriptsDir = Join-Path (Split-Path -Parent $PSScriptRoot) 'scripts'
. (Join-Path $scriptsDir 'FinviaChildProcess.ps1')

function Invoke-AclTestSql {
    param(
        [Parameter(Mandatory, ParameterSetName = 'Script')][string]$Sql,
        [Parameter(Mandatory, ParameterSetName = 'Probe')][switch]$ProbeConnection,
        [hashtable]$Variables = @{},
        [string]$DatabaseName = 'postgres',
        [string]$UserName = 'postgres',
        [string]$ExpectedError = '',
        [switch]$SensitiveSql
    )

    if (-not $rolePasswords.ContainsKey($UserName)) {
        throw "No test credential is available for PostgreSQL role '$UserName'."
    }
    $psqlArgs = @('-X', '-q', '-t', '-A', '-w', '-h', '127.0.0.1', '-p', [string]$PostgresPort,
        '-U', $UserName, '-d', $DatabaseName, '-v', 'ON_ERROR_STOP=1')
    foreach ($name in $Variables.Keys) {
        $psqlArgs += @('-v', ('{0}={1}' -f $name, $Variables[$name]))
    }
    $childEnvironment = @{
        SystemRoot    = $env:SystemRoot
        PGREQUIREAUTH = 'scram-sha-256'
    }
    $processArgs = @{ FilePath = $PsqlPath; ChildEnvironment = $childEnvironment }
    if ($ProbeConnection) {
        # psql can exit on a denied connection before reading stdin.
        $psqlArgs += @('-c', 'SELECT 1;')
    } else {
        $processArgs.StandardInput = "$Sql`n"
    }
    $processArgs.Arguments = ConvertTo-FinviaArgumentString -Arguments $psqlArgs

    $passwordBuffer = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($rolePasswords[$UserName])
    try {
        $childEnvironment.PGPASSWORD = [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($passwordBuffer)
        $result = Invoke-FinviaSanitizedChildProcess @processArgs
    }
    finally {
        $childEnvironment.Clear()
        [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($passwordBuffer)
    }
    $exitCode = $result.ExitCode
    if ($SensitiveSql -and $exitCode -ne 0) {
        throw "PostgreSQL test role provisioning failed (exit $exitCode). Server details omitted because the SQL contains password verifiers."
    }
    $outputText = ($result.StandardOutput + $result.StandardError).TrimEnd("`r", "`n")
    if ($ExpectedError) {
        if ($exitCode -eq 0 -or $result.StandardError -notmatch $ExpectedError) {
            throw "Expected PostgreSQL to reject the operation with '$ExpectedError' (exit $exitCode): $outputText"
        }
        return
    }
    if ($exitCode -ne 0) {
        throw "PostgreSQL test command failed (exit $exitCode): $outputText"
    }
    return $outputText
}

function New-AclTestRoleCredential {
    $entropy = [byte[]]::new(32)
    $salt = [byte[]]::new(16)
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($entropy)
        $rng.GetBytes($salt)
        $password = [Convert]::ToBase64String($entropy)
    }
    finally {
        [Array]::Clear($entropy, 0, $entropy.Length)
        $rng.Dispose()
    }

    # Send the PostgreSQL SCRAM verifier so the cleartext password stays out of SQL and server logs.
    $iterations = 4096
    $pbkdf2 = [System.Security.Cryptography.Rfc2898DeriveBytes]::new(
        $password, $salt, $iterations, [System.Security.Cryptography.HashAlgorithmName]::SHA256)
    try {
        $saltedPassword = $pbkdf2.GetBytes(32)
    }
    finally {
        $pbkdf2.Dispose()
    }
    $hmac = [System.Security.Cryptography.HMACSHA256]::new($saltedPassword)
    $sha256 = [System.Security.Cryptography.SHA256]::Create()
    try {
        $clientKey = $hmac.ComputeHash([System.Text.Encoding]::ASCII.GetBytes('Client Key'))
        $storedKey = $sha256.ComputeHash($clientKey)
        $serverKey = $hmac.ComputeHash([System.Text.Encoding]::ASCII.GetBytes('Server Key'))
        return [pscustomobject]@{
            Password = ConvertTo-SecureString $password -AsPlainText -Force
            Verifier = 'SCRAM-SHA-256${0}:{1}${2}:{3}' -f $iterations, [Convert]::ToBase64String($salt),
                [Convert]::ToBase64String($storedKey), [Convert]::ToBase64String($serverKey)
        }
    }
    finally {
        [Array]::Clear($saltedPassword, 0, $saltedPassword.Length)
        $hmac.Dispose()
        $sha256.Dispose()
    }
}

function New-AclTestRoles {
    param([hashtable]$Variables)

    $rows = foreach ($roleVariable in @('owner_role', 'runtime_role', 'other_role')) {
        $credential = New-AclTestRoleCredential
        $rolePasswords.Add($Variables[$roleVariable], $credential.Password)
        # Verifiers generated above contain only fixed delimiters, digits and Base64 characters.
        "(:'$roleVariable', '$($credential.Verifier)')"
    }
    $sql = @'
BEGIN;
SET LOCAL search_path = pg_catalog;
SELECT format('CREATE ROLE %I LOGIN NOINHERIT PASSWORD %L VALID UNTIL %L',
              role_name, verifier, CURRENT_TIMESTAMP + interval '1 hour'),
       format('COMMENT ON ROLE %I IS %L', role_name, :'role_marker')
FROM (VALUES __ROLE_ROWS__) AS roles(role_name, verifier)
\gexec
COMMIT;
'@
    $null = Invoke-AclTestSql -Sql $sql.Replace('__ROLE_ROWS__', ($rows -join ",`n")) -Variables $Variables -SensitiveSql
}

function Disable-AclTestRoles {
    param([hashtable]$Variables)

    # Guard cleanup separately because it connects again and may run after a failed or incomplete setup.
    $remainingLogins = Invoke-AclTestSql -Variables $Variables -Sql @'
BEGIN;
SET LOCAL search_path = pg_catalog;
SELECT c.system_identifier::text = :'cluster_id' AND host(inet_server_addr()) = '127.0.0.1'
       AND inet_server_port() = 55432 AND current_database() = 'postgres'
       AND session_user = 'postgres' AND current_user = 'postgres' AS finvia_acl_cleanup_cluster
FROM pg_control_system() c
\gset
\if :finvia_acl_cleanup_cluster
SELECT format('ALTER ROLE %I NOLOGIN PASSWORD NULL', r.rolname)
FROM pg_roles r
WHERE r.rolname IN (:'owner_role', :'runtime_role', :'other_role')
  AND shobj_description(r.oid, 'pg_authid') = :'role_marker'
\gexec
SELECT count(*) FROM pg_authid r
WHERE r.rolname IN (:'owner_role', :'runtime_role', :'other_role')
  AND shobj_description(r.oid, 'pg_authid') = :'role_marker'
  AND (r.rolcanlogin OR r.rolpassword IS NOT NULL);
\else
DO $$ BEGIN RAISE EXCEPTION 'Refusing credential cleanup outside the approved ACL test cluster'; END; $$;
\endif
COMMIT;
'@
    if ($remainingLogins -cne '0') {
        throw 'Could not verify that all test-run login credentials were cleared.'
    }
}

# Extract only the SQL generators. The production restore script's entry point is never invoked.
$restoreScript = Join-Path $scriptsDir 'Test-FinviaPostgresRestore.ps1'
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

$rolePasswords = [System.Collections.Generic.Dictionary[string, securestring]]::new([StringComparer]::Ordinal)
$roleProvisioningAttempted = $false
$testCompleted = $false
try {
    $administratorSecret = if ($null -eq $AdminPassword) {
        Read-Host -Prompt 'Password for postgres on the authorised ACL test cluster' -AsSecureString
    } else {
        $AdminPassword.Copy()
    }
    if ($null -eq $administratorSecret) { throw 'An administrator password is required.' }
    $rolePasswords.Add('postgres', $administratorSecret)
    if ($administratorSecret.Length -eq 0) { throw 'An administrator password is required.' }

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

    $runId = [Guid]::NewGuid().ToString('N')
    $suffix = $runId.Substring(0, 12)
    $target = "finvia_ag01_verify_acl_test_$suffix"
    $owner = "m1_acl_owner_$suffix"
    $runtime = "m1_acl_runtime_$suffix"
    $other = "m1_acl_other_$suffix"
    $dbVars = @{
        target_db    = $target
        owner_role   = $owner
        runtime_role = $runtime
        other_role   = $other
        role_marker  = "finvia-m1-acl-test:$runId"
        cluster_id   = $ExpectedSystemIdentifier
    }

    $roleProvisioningAttempted = $true
    New-AclTestRoles -Variables $dbVars
    $createdOid = Invoke-AclTestSql -Sql (Get-FinviaCreateTargetSql) -Variables $dbVars
    if ($createdOid -cnotmatch '^[1-9][0-9]*$') { throw "Invalid created database OID '$createdOid'." }
    $dbVars.target_oid = $createdOid

    $ownerAcl = "$($owner):CONNECT:$($owner):f,$($owner):CREATE:$($owner):f,$($owner):TEMPORARY:$($owner):f"
    if ((Get-TestAclState) -cne "f|$owner|default") { throw 'Target was not created with connections disabled.' }
    Invoke-AclTestSql -ProbeConnection -DatabaseName $target -ExpectedError 'not currently accepting connections'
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
    Invoke-AclTestSql -ProbeConnection -DatabaseName $target -UserName $runtime -ExpectedError 'permission denied for database'
    Invoke-AclTestSql -ProbeConnection -DatabaseName $target -UserName $other -ExpectedError 'permission denied for database'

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
    Invoke-AclTestSql -ProbeConnection -DatabaseName $target -UserName $other -ExpectedError 'permission denied for database'
    $null = Invoke-AclTestSql -Sql (Get-FinviaDatabaseAclSql -Phase VerifyExisting) -Variables $dbVars
    $null = Invoke-AclTestSql -Variables $dbVars -Sql "SELECT format('GRANT CONNECT ON DATABASE %I TO %I WITH GRANT OPTION', :'target_db', :'runtime_role') \gexec"
    Assert-RejectedTransition -Phase VerifyExisting -ExpectedError 'exact database ACL'
    $null = Invoke-AclTestSql -Variables $dbVars -Sql "SELECT format('REVOKE GRANT OPTION FOR CONNECT ON DATABASE %I FROM %I', :'target_db', :'runtime_role') \gexec"
    if ((Get-TestAclState) -cne "t|$owner|$finalAcl") { throw 'Final database ACL did not match the approved contract after the test reverted the injected grant option.' }

    $testCompleted = $true
}
finally {
    try {
        if ($roleProvisioningAttempted) {
            Disable-AclTestRoles -Variables $dbVars
        }
    }
    catch {
        if ($testCompleted) { throw }
        Write-Warning "Test role credential cleanup failed on the approved cluster: $($_.Exception.Message)"
    }
    finally {
        foreach ($secret in $rolePasswords.Values) { $secret.Dispose() }
        $rolePasswords.Clear()
    }
}

Write-Output "POSTGRES_RESTORE_DATABASE_ACL_TESTS_PASSED: target=$target cluster=$ExpectedSystemIdentifier"
