#requires -Version 5.1
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Use the real harness functions with an in-process transport double. No database or real secret is needed.
$harnessPath = Join-Path $PSScriptRoot 'Test-FinviaPostgresRestoreDatabaseAcl.ps1'
. (Join-Path (Split-Path -Parent $PSScriptRoot) 'scripts\FinviaChildProcess.ps1')
$tokens = $null
$parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($harnessPath, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors.Count) { throw ($parseErrors | Out-String) }
foreach ($name in @('Invoke-AclTestSql', 'New-AclTestRoleCredential', 'New-AclTestRoles', 'Disable-AclTestRoles')) {
    $definition = $ast.Find({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name
    }, $true)
    if (-not $definition) { throw "Missing ACL harness function '$name'." }
    . ([scriptblock]::Create($definition.Extent.Text))
}

$PostgresPort = 55432
$ExpectedSystemIdentifier = '123456789'
$PsqlPath = 'unused-psql.exe'
$AdminPassword = ConvertTo-SecureString 'synthetic-admin-only' -AsPlainText -Force
$rolePasswords = [System.Collections.Generic.Dictionary[string, securestring]]::new([StringComparer]::Ordinal)
$script:aclCalls = [System.Collections.Generic.List[object]]::new()
$script:aclReply = @{ ExitCode = 0; StandardOutput = ''; StandardError = '' }
$script:simulatePartialRun = $false

function Invoke-FinviaSanitizedChildProcess {
    param([string]$FilePath, [string]$Arguments, [string]$StandardInput, [hashtable]$ChildEnvironment)

    $script:aclCalls.Add([pscustomobject]@{
        Arguments   = $Arguments
        Input       = $StandardInput
        HasInput    = $PSBoundParameters.ContainsKey('StandardInput')
        Environment = $ChildEnvironment.Clone()
    })
    if ($script:simulatePartialRun) {
        if ($StandardInput.Contains('FROM pg_control_system() c, pg_roles r')) {
            return @{ ExitCode = 0; StandardOutput = "$ExpectedSystemIdentifier|127.0.0.1|55432|postgres|postgres|postgres|t|18|t"; StandardError = '' }
        }
        if ($StandardInput.Contains('CREATE ROLE %I LOGIN NOINHERIT PASSWORD')) { return $script:aclReply }
        if ($StandardInput.Contains('simulated target creation')) {
            return @{ ExitCode = 1; StandardOutput = ''; StandardError = 'synthetic target creation failure' }
        }
        if ($StandardInput.Contains('ALTER ROLE %I NOLOGIN PASSWORD NULL')) {
            return @{ ExitCode = 0; StandardOutput = "0`n"; StandardError = '' }
        }
        throw 'Unexpected SQL in the partial-run mock.'
    }
    return $script:aclReply
}

function Get-FinviaCreateTargetSql { return '-- simulated target creation' }

$dbVars = @{
    owner_role = 'm1_acl_owner_fixture'
    runtime_role = 'm1_acl_runtime_fixture'
    other_role = 'm1_acl_other_fixture'
    role_marker = 'finvia-m1-acl-test:fixture'
    cluster_id = $ExpectedSystemIdentifier
}
try {
    $rolePasswords.Add('postgres', $AdminPassword.Copy())
    New-AclTestRoles -Variables $dbVars
    $creation = $script:aclCalls[0]
    if ([regex]::Matches($creation.Input, 'SCRAM-SHA-256\$4096:[A-Za-z0-9+/=]+\$[A-Za-z0-9+/=]+:[A-Za-z0-9+/=]+').Count -ne 3 -or
        $creation.Arguments.Contains('SCRAM-SHA-256')) {
        throw 'Role provisioning must send three SCRAM verifiers through stdin.'
    }

    $distinct = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($role in @('postgres', $dbVars.owner_role, $dbVars.runtime_role, $dbVars.other_role)) {
        $null = Invoke-AclTestSql -ProbeConnection -UserName $role
        $call = $script:aclCalls[$script:aclCalls.Count - 1]
        $password = [System.Net.NetworkCredential]::new('', $rolePasswords[$role]).Password
        if (-not $distinct.Add($password) -or $call.Environment.PGPASSWORD -cne $password -or
            (($call.Environment.Keys | Sort-Object) -join ',') -cne 'PGPASSWORD,PGREQUIREAUTH,SystemRoot' -or
            $call.Environment.PGREQUIREAUTH -cne 'scram-sha-256' -or $call.HasInput -or
            -not $call.Arguments.Contains("-U $role ") -or -not $call.Arguments.Contains('-h 127.0.0.1 -p 55432') -or
            $call.Arguments.Contains($password) -or $creation.Arguments.Contains($password) -or $creation.Input.Contains($password)) {
            throw "Credential isolation or SCRAM configuration failed for role '$role'."
        }
    }

    $script:aclReply = @{ ExitCode = 2; StandardOutput = ''; StandardError = 'FATAL: password authentication failed' }
    $reason = ''
    try {
        Invoke-AclTestSql -ProbeConnection -UserName $dbVars.runtime_role -ExpectedError 'permission denied for database'
    }
    catch { $reason = $_.Exception.Message }
    if ($reason -notlike '*password authentication failed*') {
        throw 'An authentication failure must fail the ACL denial assertion.'
    }
    $script:aclReply.StandardError = 'FATAL: permission denied for database'
    Invoke-AclTestSql -ProbeConnection -UserName $dbVars.runtime_role -ExpectedError 'permission denied for database'

    foreach ($secret in $rolePasswords.Values) { $secret.Dispose() }
    $rolePasswords.Clear()
    $script:aclCalls.Clear()
    $script:aclReply = @{ ExitCode = 0; StandardOutput = ''; StandardError = '' }
    $script:simulatePartialRun = $true
    $roleProvisioningAttempted = $false
    $testCompleted = $false
    $workflow = @($ast.EndBlock.Statements | Where-Object { $_ -is [System.Management.Automation.Language.TryStatementAst] })
    if ($workflow.Count -ne 1) { throw 'Expected one guarded ACL workflow.' }
    $reason = ''
    try { . ([scriptblock]::Create($workflow[0].Extent.Text)) }
    catch { $reason = $_.Exception.Message }
    $cleanup = $script:aclCalls[$script:aclCalls.Count - 1]
    if ($reason -notlike '*synthetic target creation failure*' -or $rolePasswords.Count -ne 0 -or
        $cleanup.Input -notlike '*ALTER ROLE %I NOLOGIN PASSWORD NULL*' -or
        $cleanup.Input -notlike '*pg_control_system()*' -or $cleanup.Input -notlike '*shobj_description*' -or
        $cleanup.Environment.PGPASSWORD -cne 'synthetic-admin-only') {
        throw 'Failed target creation must trigger scoped cleanup and preserve the original error.'
    }
}
finally {
    foreach ($secret in $rolePasswords.Values) { $secret.Dispose() }
    $rolePasswords.Clear()
    $AdminPassword.Dispose()
    $script:aclCalls.Clear()
}

Write-Output 'POSTGRES_RESTORE_ACL_AUTHENTICATION_REGRESSION_PASSED'
