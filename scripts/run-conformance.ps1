#requires -Version 5.1
<#
.SYNOPSIS
    Runs the Finvia PostgreSQL conformance and runtime suite.

.DESCRIPTION
    Testing-only runner. It never provisions, never connects as an administrator, never resets a
    password and never alters the database.

    Two postures are supported:

      Single role (default)   one role, finvia_test, owns the schema and runs the application. This is
                              the posture the suite was first verified against.
      Separated roles         finvia_owner applies migrations, finvia_app runs the application, and the
                              suite asserts that the runtime role owns nothing. Enable with
                              -SeparatedRoles after scripts/provision-postgres-roles.sql has been run
                              and both passwords have been set with psql \password.

    The suite runs in two explicitly separated execution phases that never share credentials:

      Phase A (default, or with -SeparatedRoles)
                              Owner/runtime conformance. It never receives FINVIA_POSTGRES_ADMIN and never
                              prompts for an administrator password. The two administrator-backed evidence
                              tests are excluded by name from the filter, so they are not even discovered;
                              the native ACL parsing test runs here with the ordinary runtime credentials.

      Phase B (-AdminEvidencePhase)
                              Only the two administrator-backed, strictly read-only evidence tests, in their
                              own narrowly filtered test-host process. It requires the explicit token
                              I_APPROVE_ADMIN_EVIDENCE_PHASE_ON_finvia_test and an administrator password,
                              and it removes the owner and runtime connection strings from the process
                              environment for its whole lifetime.

    Phase B is opt-in and is normally its own invocation. Passing -SeparatedRoles -AdminEvidencePhase in
    one call runs Phase A first and only then obtains the administrator password.

    Every password is read with Read-Host -AsSecureString, held in unmanaged memory only for the life of
    the run, and freed with ZeroFreeBSTR in finally. No password is ever printed, written to a file,
    placed on a command line, or stored in a user or machine environment variable.

    Environment isolation (scripts/FinviaChildProcess.ps1)

      Every credential-bearing or connection-override variable the caller exported is captured and then
      removed from this process before any build, discovery pass, preflight or test host starts. Children
      do not inherit the ambient environment block at all: each is started with an explicit dictionary
      that contains no sensitive name, plus only the additions that one operation is authorised to see.

        build, Phase A preflight      no administrator credential, no inherited PGPASSWORD/PG*/override
        Phase A test host             FINVIA_POSTGRES (and FINVIA_POSTGRES_OWNER in the separated posture)
        Phase B test host             FINVIA_POSTGRES_ADMIN only

      psql receives one credential (PGPASSWORD) through its own explicit environment for one query. The
      caller's environment is restored in finally, after every child has exited, so a restored value can
      never reach a later child.

    Limitation: a connection string still travels through the environment block of the test host this
    script starts, so any process running as the same account can read it while that phase is in progress.
    That same-account exposure cannot be removed without an external secret store.

    Inherited FINVIA_POSTGRES_DISPOSABLE and FINVIA_POSTGRES_DISPOSABLE_AUTHORIZED are removed before any
    test host starts, so neither phase can reach the destructive disposable rollback branch. The separately
    guarded workflow in scripts/test-disposable-rollback.ps1 is unaffected.

    Revision linkage: authoritative evidence records HEAD, the HEAD tree and tracked-tree cleanliness
    before execution and verifies all three again before it publishes success, and refuses to run at all
    when the tracked tree or index is dirty. Git metadata links evidence to a revision; it is not a
    cryptographic attestation of the process that executed the tests.

    Results are written under artifacts/postgres/<UTC run stamp>/, so a later run can never overwrite
    the evidence of an earlier one.

.PARAMETER Configuration
    Build configuration. Defaults to Release.

.PARAMETER PsqlPath
    psql executable used for the preflight identity check.

.PARAMETER FullSuite
    Runs every test project instead of only the PostgreSQL tests.

.PARAMETER SeparatedRoles
    Prompts for finvia_owner and finvia_app instead of finvia_test.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [string]$PsqlPath = 'C:\Program Files\PostgreSQL\18\bin\psql.exe',

    [switch]$FullSuite,

    [switch]$SeparatedRoles,

    [switch]$AdminEvidencePhase,

    [string]$ConfirmAdminEvidencePhase = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $repoRoot 'Finvia.slnx'
$artifactsRoot = Join-Path $repoRoot 'artifacts/postgres'
$runStamp = (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ', [System.Globalization.CultureInfo]::InvariantCulture)
$runId = "{0}-{1}" -f $runStamp, [Guid]::NewGuid().ToString('N').Substring(0, 8)
$resultsDirectory = Join-Path $artifactsRoot $runId

if (Test-Path -LiteralPath $resultsDirectory) {
    throw "Refusing to reuse existing evidence directory '$resultsDirectory'."
}

if (-not (Test-Path -LiteralPath $solution)) {
    throw "Finvia.slnx was not found at '$solution'; run this script from the repository."
}

if (-not (Test-Path -LiteralPath $PsqlPath)) {
    throw "psql was not found at '$PsqlPath'. Pass -PsqlPath with the PostgreSQL 18 bin directory."
}

$adminPhaseAuthorization = 'I_APPROVE_ADMIN_EVIDENCE_PHASE_ON_finvia_test'
if ($AdminEvidencePhase -and $ConfirmAdminEvidencePhase -cne $adminPhaseAuthorization) {
    throw ("-AdminEvidencePhase requires -ConfirmAdminEvidencePhase '{0}': administrator-backed evidence collection needs explicit owner authorization." -f $adminPhaseAuthorization)
}

if (-not $AdminEvidencePhase -and -not [string]::IsNullOrWhiteSpace($ConfirmAdminEvidencePhase)) {
    throw '-ConfirmAdminEvidencePhase was supplied without -AdminEvidencePhase.'
}

# The two administrator-backed evidence tests. Every Phase A invocation excludes them by name; only the
# authorized Phase B invocation selects them.
$adminBackedTestNames = @(
    'Postgres_collector_returns_complete_separated_security_metadata'
    'Postgres_restore_separated_role_invariants_hold_for_live_collected_evidence'
)

$phaseAExclusions = ($adminBackedTestNames | ForEach-Object { "FullyQualifiedName!~$_" }) -join '&'
$phaseBFilter = ($adminBackedTestNames | ForEach-Object { "FullyQualifiedName~$_" }) -join '|'

$childProcessHelper = Join-Path $PSScriptRoot 'FinviaChildProcess.ps1'
if (-not (Test-Path -LiteralPath $childProcessHelper)) {
    throw "FinviaChildProcess.ps1 was not found at '$childProcessHelper'; it carries the credential-sanitised child-process plumbing."
}

. $childProcessHelper

function Get-GitLineageState {
    <#
    .SYNOPSIS
        Captures the commit, the HEAD tree and the tracked-tree cleanliness of one repository.

    .DESCRIPTION
        Only tracked state counts: untracked scratch files are reported as excluded, never deleted,
        staged or cleaned, because they are not part of the revision the evidence claims.
    #>
    param(
        [Parameter(Mandatory)][string]$RepositoryRoot
    )

    if ($null -eq (Get-Command git -ErrorAction SilentlyContinue)) {
        throw 'git was not found on PATH; an authoritative evidence run requires Git revision linkage.'
    }

    # Deliberately not piped through Select-Object: stopping a native command's pipeline early makes the
    # captured value and $LASTEXITCODE unreliable. rev-parse --verify fails with a non-zero exit code when
    # the reference does not resolve, which is exactly the condition to refuse.
    $head = [string](& git -C $RepositoryRoot rev-parse --verify HEAD 2>$null)
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($head)) {
        throw "git rev-parse HEAD failed in '$RepositoryRoot'; authoritative evidence requires a Git work tree."
    }

    $tree = [string](& git -C $RepositoryRoot rev-parse --verify 'HEAD^{tree}' 2>$null)
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($tree)) {
        throw "git rev-parse HEAD^{tree} failed in '$RepositoryRoot'."
    }

    $status = @(& git -C $RepositoryRoot status --porcelain --untracked-files=no 2>$null)
    if ($LASTEXITCODE -ne 0) {
        throw "git status failed in '$RepositoryRoot' (exit $LASTEXITCODE)."
    }

    $trackedChanges = @($status | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) })

    return [pscustomobject]@{
        Head              = ([string]$head).Trim()
        Tree              = ([string]$tree).Trim()
        TrackedChanges    = $trackedChanges
        TrackedTreeClean  = ($trackedChanges.Count -eq 0)
        UntrackedExcluded = $true
    }
}

function Assert-GitLineageClean {
    <#
    .SYNOPSIS
        Refuses to produce authoritative evidence from a modified tracked tree or index.
    #>
    param(
        [Parameter(Mandatory)]$Lineage,
        [Parameter(Mandatory)][string]$Stage
    )

    if (-not $Lineage.TrackedTreeClean) {
        throw ("The tracked working tree or index has {0} uncommitted change(s) {1}: {2}. Authoritative evidence must describe the commit it ran, so commit or revert them first. Untracked files are ignored and are never staged or removed." -f
            $Lineage.TrackedChanges.Count, $Stage, ($Lineage.TrackedChanges -join '; '))
    }
}

function Assert-GitLineageUnchanged {
    <#
    .SYNOPSIS
        Proves the tracked sources did not move while the evidence was being produced.
    #>
    param(
        [Parameter(Mandatory)]$Before,
        [Parameter(Mandatory)]$After
    )

    if ($After.Head -cne $Before.Head) {
        throw ("HEAD changed during execution: {0} -> {1}. The evidence would not describe the revision that was verified." -f $Before.Head, $After.Head)
    }

    if ($After.Tree -cne $Before.Tree) {
        throw ("The HEAD tree changed during execution: {0} -> {1}." -f $Before.Tree, $After.Tree)
    }

    Assert-GitLineageClean -Lineage $After -Stage 'after execution'
}

function Clear-InheritedCredentialEnvironment {
    <#
    .SYNOPSIS
        Removes every inherited credential, connection override and disposable rollback setting.

    .DESCRIPTION
        No phase of this script may inherit an administrator credential, a libpq override or the
        destructive disposable rollback configuration. The caller's values are captured before this runs
        and restored in finally, after every child has exited.
    #>
    return (Clear-FinviaInheritedCredentialEnvironment -Target 'Process')
}

# --- environment captured before anything is changed, restored in finally ----------------------
# Every credential-bearing or connection-override variable the caller exported is captured here and then
# removed from this process, so no build, preflight or test host can inherit it.
$previousSensitiveEnvironment = Get-FinviaSensitiveEnvironment -Target 'Process'
$previousPsqlPathVariable = [Environment]::GetEnvironmentVariable('FINVIA_PSQL_PATH', 'Process')

# Before anything else: no phase of this script may inherit an administrator credential, a libpq override,
# or the destructive disposable rollback configuration.
$clearedSensitiveEnvironment = Clear-InheritedCredentialEnvironment

# Unmanaged allocations, freed in finally. Nothing here is a managed copy that can be zeroed reliably.
$allocations = New-Object System.Collections.Generic.List[IntPtr]
$exitCode = 1

function ConvertFrom-SecureStringToPlain {
    param([Parameter(Mandatory)][System.Security.SecureString]$Secret)

    $pointer = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($Secret)
    $allocations.Add($pointer)

    return [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
}

function New-ConnectionString {
    param(
        [Parameter(Mandatory)][string]$User,
        [Parameter(Mandatory)][System.Security.SecureString]$Password
    )

    # DbConnectionStringBuilder quotes and escapes the value, so a password containing a semicolon or a
    # double quote cannot corrupt the string.
    $builder = New-Object System.Data.Common.DbConnectionStringBuilder
    $builder['Host'] = '127.0.0.1'
    $builder['Port'] = 5432
    $builder['Database'] = 'finvia_test'
    $builder['Username'] = $User
    $builder['Password'] = ConvertFrom-SecureStringToPlain -Secret $Password

    return $builder.ConnectionString
}

function Assert-DatabaseIdentity {
    param(
        [Parameter(Mandatory)][string]$User,
        [Parameter(Mandatory)][System.Security.SecureString]$Password,
        [Parameter(Mandatory)][string]$ExpectedRole
    )

    # Identity, endpoint and attributes in one read: the database, the role actually connected, the
    # server address and port the connection really reached, then the attributes M1 forbids. host() yields
    # the bare address text: the inet type's own text form appends the netmask ('127.0.0.1/32') on
    # PostgreSQL 18, which is not the plain loopback address this check requires.
    $sql = "SELECT current_database() || '|' || current_user || '|' || COALESCE(host(inet_server_addr()), '') || '|' || " +
        "COALESCE(inet_server_port(), 0)::text || '|' || rolsuper::text || '|' || " +
        "rolcreatedb::text || '|' || rolcreaterole::text || '|' || rolbypassrls::text " +
        "FROM pg_roles WHERE rolname = current_user;"

    # psql is the one process that needs this credential, so it is the only process that receives it, in
    # an explicit environment that carries nothing else the caller exported.
    $result = Invoke-FinviaSanitizedChildProcess `
        -FilePath $PsqlPath `
        -Arguments (ConvertTo-FinviaArgumentString -Arguments @(
            '-X', '-q', '-t', '-A', '-w', '-h', '127.0.0.1', '-p', '5432', '-U', $User, '-d', 'finvia_test',
            '-v', 'ON_ERROR_STOP=1', '-c', $sql)) `
        -ChildEnvironment (New-FinviaSanitizedChildEnvironment -Additions @{
            PGPASSWORD = (ConvertFrom-SecureStringToPlain -Secret $Password) }) `
        -WorkingDirectory $repoRoot

    if ($result.ExitCode -ne 0) {
        throw ("The preflight for {0} failed with exit code {1}. psql said: {2}" -f $User, $result.ExitCode, $result.StandardError)
    }

    $line = @($result.StandardOutput -split "`r?`n" | Where-Object { $_ -match '\|' }) | Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($line)) {
        throw "The preflight for $User returned no identity row."
    }

    $fields = $line -split '\|'
    if ($fields.Count -ne 8) {
        throw "The preflight for $User returned $($fields.Count) fields instead of 8."
    }

    if ($fields[0] -ne 'finvia_test') {
        throw "Connected to database '$($fields[0])', not finvia_test. Refusing to run."
    }

    if ($fields[1] -ne $ExpectedRole) {
        throw "Connected as '$($fields[1])', expected '$ExpectedRole'. Refusing to run."
    }

    if ($fields[2] -ne '127.0.0.1') {
        throw "Connected to server address '$($fields[2])', not 127.0.0.1. Refusing to run."
    }

    if ($fields[3] -ne '5432') {
        throw "Connected to port '$($fields[3])', not 5432. Refusing to run."
    }

    $forbidden = @()
    if ($fields[4] -ne 'false') { $forbidden += 'SUPERUSER' }
    if ($fields[5] -ne 'false') { $forbidden += 'CREATEDB' }
    if ($fields[6] -ne 'false') { $forbidden += 'CREATEROLE' }
    if ($fields[7] -ne 'false') { $forbidden += 'BYPASSRLS' }

    if ($forbidden.Count -gt 0) {
        throw ("Role {0} holds privileges M1 forbids: {1}. Refusing to run." -f $ExpectedRole, ($forbidden -join ', '))
    }
}

function Assert-AdministratorIdentity {
    <#
    .SYNOPSIS
        Proves the Phase B password really is the loopback administrator on finvia_test.

    .DESCRIPTION
        Read-only: one catalogue query. It confirms the database, the connected role, the server address
        and port actually reached, and superuser status, before any administrator-backed evidence test is
        allowed to start.
    #>
    param(
        [Parameter(Mandatory)][System.Security.SecureString]$Password
    )

    $sql = "SELECT current_database() || '|' || current_user || '|' || COALESCE(host(inet_server_addr()), '') || '|' || " +
        "COALESCE(inet_server_port(), 0)::text || '|' || rolsuper::text " +
        "FROM pg_roles WHERE rolname = current_user;"

    $result = Invoke-FinviaSanitizedChildProcess `
        -FilePath $PsqlPath `
        -Arguments (ConvertTo-FinviaArgumentString -Arguments @(
            '-X', '-q', '-t', '-A', '-w', '-h', '127.0.0.1', '-p', '5432', '-U', 'postgres', '-d', 'finvia_test',
            '-v', 'ON_ERROR_STOP=1', '-c', $sql)) `
        -ChildEnvironment (New-FinviaSanitizedChildEnvironment -Additions @{
            PGPASSWORD = (ConvertFrom-SecureStringToPlain -Secret $Password) }) `
        -WorkingDirectory $repoRoot

    if ($result.ExitCode -ne 0) {
        throw ("The administrator preflight failed with exit code {0}. psql said: {1}" -f $result.ExitCode, $result.StandardError)
    }

    $line = @($result.StandardOutput -split "`r?`n" | Where-Object { $_ -match '\|' }) | Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($line)) {
        throw 'The administrator preflight returned no identity row.'
    }

    $fields = $line -split '\|'
    if ($fields.Count -ne 5) {
        throw "The administrator preflight returned $($fields.Count) fields instead of 5."
    }

    if ($fields[0] -ne 'finvia_test') {
        throw "The administrator preflight connected to database '$($fields[0])', not finvia_test."
    }

    if ($fields[1] -ne 'postgres') {
        throw "The administrator preflight connected as '$($fields[1])', not postgres."
    }

    if ($fields[2] -ne '127.0.0.1') {
        throw "The administrator preflight reached server address '$($fields[2])', not 127.0.0.1."
    }

    if ($fields[3] -ne '5432') {
        throw "The administrator preflight reached port '$($fields[3])', not 5432."
    }

    if ($fields[4] -ne 'true') {
        throw 'The supplied administrator password did not authenticate a superuser; Phase B needs the administrator.'
    }
}

function Assert-SeparatedPosturePreflight {
    param(
        [Parameter(Mandatory)][System.Security.SecureString]$AppPassword
    )

    $sql = @"
DO `$preflight`$
DECLARE
    amendable constant text[] := ARRAY[
        'plt_company', 'plt_company_period', 'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user', 'sec_user_role', 'sec_session',
        'plt_sequence', 'plt_command_idempotency', 'plt_outbox', 'plt_audit_chain'
    ];
    append_only constant text[] := ARRAY['plt_audit_event', 'plt_audit_checkpoint'];
    tenant constant text[] := ARRAY[
        'plt_company', 'plt_company_period', 'plt_audit_event', 'plt_audit_chain',
        'plt_audit_checkpoint', 'plt_outbox', 'plt_command_idempotency', 'plt_sequence',
        'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user_role', 'sec_session'
    ];
    tbl text;
    offender text;
    missing text;
    policy_count int;
BEGIN
    SELECT string_agg(t, ', ' ORDER BY t) INTO missing
    FROM unnest(amendable || append_only || ARRAY['__EFMigrationsHistory']) AS t
    WHERE NOT EXISTS (
        SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relname = t);
    IF missing IS NOT NULL THEN
        RAISE EXCEPTION 'Preflight failed: missing table(s) in public: %', missing;
    END IF;

    SELECT string_agg(format('%s (%s)', c.relname, pg_get_userbyid(c.relowner)), ', ' ORDER BY c.relname) INTO offender
    FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind = 'r'
      AND c.relname = ANY (amendable || append_only || ARRAY['__EFMigrationsHistory'])
      AND pg_get_userbyid(c.relowner) <> 'finvia_owner';
    IF offender IS NOT NULL THEN
        RAISE EXCEPTION 'Preflight failed: invalid table ownership (expected finvia_owner): %', offender;
    END IF;

    SELECT string_agg(c.relname, ', ' ORDER BY c.relname) INTO offender
    FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relname = ANY (tenant)
      AND (NOT c.relrowsecurity OR NOT c.relforcerowsecurity);
    IF offender IS NOT NULL THEN
        RAISE EXCEPTION 'Preflight failed: missing ENABLE/FORCE ROW LEVEL SECURITY on: %', offender;
    END IF;

    SELECT count(*) INTO policy_count FROM pg_policies WHERE schemaname = 'public';
    IF policy_count <> array_length(tenant, 1) THEN
        RAISE EXCEPTION 'Preflight failed: expected % RLS policies, found %', array_length(tenant, 1), policy_count;
    END IF;

    FOREACH tbl IN ARRAY amendable LOOP
        IF NOT has_table_privilege('finvia_app', format('public.%I', tbl), 'SELECT')
           OR NOT has_table_privilege('finvia_app', format('public.%I', tbl), 'INSERT')
           OR NOT has_table_privilege('finvia_app', format('public.%I', tbl), 'UPDATE')
           OR has_table_privilege('finvia_app', format('public.%I', tbl), 'DELETE') THEN
            RAISE EXCEPTION 'Preflight failed: missing or invalid finvia_app grants on %', tbl;
        END IF;
    END LOOP;

    FOREACH tbl IN ARRAY append_only LOOP
        IF NOT has_table_privilege('finvia_app', format('public.%I', tbl), 'SELECT')
           OR NOT has_table_privilege('finvia_app', format('public.%I', tbl), 'INSERT')
           OR has_table_privilege('finvia_app', format('public.%I', tbl), 'UPDATE')
           OR has_table_privilege('finvia_app', format('public.%I', tbl), 'DELETE') THEN
            RAISE EXCEPTION 'Preflight failed: missing or invalid finvia_app grants on append-only table %', tbl;
        END IF;
    END LOOP;

    IF has_table_privilege('finvia_app', format('%I.%I', 'public', '__EFMigrationsHistory'), 'SELECT')
       OR has_table_privilege('finvia_app', format('%I.%I', 'public', '__EFMigrationsHistory'), 'INSERT')
       OR has_table_privilege('finvia_app', format('%I.%I', 'public', '__EFMigrationsHistory'), 'UPDATE')
       OR has_table_privilege('finvia_app', format('%I.%I', 'public', '__EFMigrationsHistory'), 'DELETE')
       OR has_table_privilege('finvia_app', format('%I.%I', 'public', '__EFMigrationsHistory'), 'TRUNCATE')
       OR has_table_privilege('finvia_app', format('%I.%I', 'public', '__EFMigrationsHistory'), 'REFERENCES')
       OR has_table_privilege('finvia_app', format('%I.%I', 'public', '__EFMigrationsHistory'), 'TRIGGER')
       OR has_table_privilege('finvia_app', format('%I.%I', 'public', '__EFMigrationsHistory'), 'MAINTAIN') THEN
        RAISE EXCEPTION 'Preflight failed: finvia_app must have no access to __EFMigrationsHistory';
    END IF;
END
`$preflight`$;
"@

    $result = Invoke-FinviaSanitizedChildProcess `
        -FilePath $PsqlPath `
        -Arguments (ConvertTo-FinviaArgumentString -Arguments @(
            '-X', '-q', '-t', '-A', '-w', '-h', '127.0.0.1', '-p', '5432', '-U', 'finvia_app', '-d', 'finvia_test',
            '-v', 'ON_ERROR_STOP=1')) `
        -ChildEnvironment (New-FinviaSanitizedChildEnvironment -Additions @{
            PGPASSWORD = (ConvertFrom-SecureStringToPlain -Secret $AppPassword) }) `
        -StandardInput $sql `
        -WorkingDirectory $repoRoot

    if ($result.ExitCode -ne 0) {
        throw ("Separated-role preflight failed (exit {0}): {1}" -f $result.ExitCode, $result.StandardError)
    }
}

function Invoke-DotnetTest {
    <#
    .SYNOPSIS
        Runs one dotnet test host with an explicit, credential-sanitised environment.

    .DESCRIPTION
        The child is started with exactly the dictionary the caller supplies, never with the ambient
        environment block, so an inherited administrator credential, PGPASSWORD or libpq override cannot
        reach it. The caller decides which connection string that one process is allowed to see.
    #>
    param(
        [Parameter(Mandatory)][string[]]$Arguments,
        [Parameter(Mandatory)][string]$LogPath,
        [Parameter(Mandatory)][hashtable]$ChildEnvironment
    )

    $result = Invoke-FinviaSanitizedChildProcess `
        -FilePath 'dotnet' `
        -Arguments (ConvertTo-FinviaArgumentString -Arguments $Arguments) `
        -ChildEnvironment $ChildEnvironment `
        -LogPath $LogPath `
        -WorkingDirectory $repoRoot

    if ($null -eq $result) {
        throw 'dotnet test did not exit cleanly.'
    }

    return [int]$result.ExitCode
}

function New-ConformanceEvidenceDirectory {
    param(
        [Parameter(Mandatory)][string]$RootDirectory,
        [string]$RunId = ''
    )

    if ([string]::IsNullOrWhiteSpace($RunId)) {
        $stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ', [System.Globalization.CultureInfo]::InvariantCulture)
        $RunId = "{0}-{1}" -f $stamp, [Guid]::NewGuid().ToString('N').Substring(0, 8)
    }

    $target = Join-Path $RootDirectory $RunId
    if (Test-Path -LiteralPath $target) {
        throw "Refusing to reuse existing evidence directory '$target'."
    }

    New-Item -ItemType Directory -Path $target -Force | Out-Null
    return $target
}

function Assert-TrxEvidence {
    param(
        [Parameter(Mandatory)][string]$TrxPath,
        [Parameter(Mandatory)][string]$ProjectName,
        [ValidateSet('A', 'B')][string]$Phase = 'A',
        [bool]$SeparatedRolesMode = $false,
        [bool]$FullSuiteMode = $false
    )

    # The two administrator-backed evidence tests. They are declared here rather than read from script
    # scope so this function stays independently loadable by the runner regression tests.
    $adminBackedTests = @(
        'Postgres_collector_returns_complete_separated_security_metadata'
        'Postgres_restore_separated_role_invariants_hold_for_live_collected_evidence'
    )

    if (-not (Test-Path -LiteralPath $TrxPath)) {
        throw "Missing TRX evidence for $ProjectName at '$TrxPath'. The test host did not complete."
    }

    [xml]$trx = Get-Content -LiteralPath $TrxPath -Raw
    if ($null -eq $trx -or $null -eq $trx.TestRun -or $null -eq $trx.TestRun.ResultSummary) {
        throw "Incomplete TRX evidence for $ProjectName at '$TrxPath': missing TestRun/ResultSummary."
    }

    $ns = New-Object System.Xml.XmlNamespaceManager($trx.NameTable)
    $ns.AddNamespace('trx', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')

    $summaryOutcome = [string]$trx.TestRun.ResultSummary.outcome
    if ($summaryOutcome -ne 'Completed') {
        throw "TRX outcome for $ProjectName was '$summaryOutcome', expected 'Completed'."
    }

    $counters = $trx.TestRun.ResultSummary.Counters
    if ($null -eq $counters) {
        throw "Incomplete TRX evidence for $ProjectName at '$TrxPath': missing Counters."
    }

    # Raw producer counters are recorded verbatim as evidence. They are not the source of truth for the
    # outcome counts, because the xUnit adapter reports skips in a way that leaves notExecuted at 0.
    $rawCounters = [ordered]@{}
    foreach ($counterName in @(
            'total', 'executed', 'passed', 'failed', 'error', 'timeout', 'aborted',
            'inconclusive', 'notRunnable', 'notExecuted', 'disconnected', 'warning')) {
        $rawCounters[$counterName] = [int]$counters.GetAttribute($counterName)
    }

    $resultNodes = @($trx.SelectNodes('//trx:Results/trx:UnitTestResult', $ns))
    if ($resultNodes.Count -eq 0) {
        $resultNodes = @($trx.SelectNodes('//Results/UnitTestResult'))
    }

    if ($resultNodes.Count -eq 0) {
        throw "TRX for $ProjectName at '$TrxPath' contains no result rows."
    }

    # TestDefinitions are mandatory. A result row that cannot be tied to a defined test is not evidence:
    # it could describe a test that no longer exists, a hand-written row, or a definition set that was
    # truncated, so the run fails instead of normalising what it cannot verify.
    $definitionContainer = $trx.SelectSingleNode('//trx:TestDefinitions', $ns)
    if ($null -eq $definitionContainer) {
        $definitionContainer = $trx.SelectSingleNode('//TestDefinitions')
    }

    if ($null -eq $definitionContainer) {
        throw "TRX for $ProjectName at '$TrxPath' has no TestDefinitions element; result rows cannot be tied to defined tests."
    }

    $definitionNodes = @($definitionContainer.SelectNodes('trx:UnitTest', $ns))
    if ($definitionNodes.Count -eq 0) {
        $definitionNodes = @($definitionContainer.SelectNodes('UnitTest'))
    }

    if ($definitionNodes.Count -eq 0) {
        throw "TRX for $ProjectName at '$TrxPath' has $($resultNodes.Count) result row(s) but no valid test definitions; refusing evidence that cannot be verified against TestDefinitions."
    }

    $vstestIdPattern = '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$'
    $definedTestIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $definedExecutionIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $executionToTestId = New-Object 'System.Collections.Generic.Dictionary[string, string]' ([System.StringComparer]::OrdinalIgnoreCase)

    foreach ($defNode in $definitionNodes) {
        $defName = [string]$defNode.GetAttribute('name')
        $defId = [string]$defNode.GetAttribute('id')

        if ([string]::IsNullOrWhiteSpace($defId)) {
            throw "TRX for $ProjectName contains a test definition with a missing id ('$defName')."
        }

        if ($defId -cnotmatch $vstestIdPattern) {
            throw "TRX for $ProjectName contains a test definition with an invalid id '$defId' ('$defName'); VSTest records GUID test ids."
        }

        if (-not $definedTestIds.Add($defId)) {
            throw "TRX for $ProjectName contains a duplicate definition id '$defId' ('$defName')."
        }

        $executionNode = $defNode.SelectSingleNode('trx:Execution', $ns)
        if ($null -eq $executionNode) {
            $executionNode = $defNode.SelectSingleNode('Execution')
        }

        if ($null -eq $executionNode) {
            throw "TRX for $ProjectName contains a test definition '$defName' with no Execution mapping."
        }

        $defExecutionId = [string]$executionNode.GetAttribute('id')
        if ([string]::IsNullOrWhiteSpace($defExecutionId)) {
            throw "TRX for $ProjectName contains a test definition '$defName' with a missing Execution id."
        }

        if ($defExecutionId -cnotmatch $vstestIdPattern) {
            throw "TRX for $ProjectName contains a test definition '$defName' with an invalid Execution id '$defExecutionId'."
        }

        if (-not $definedExecutionIds.Add($defExecutionId)) {
            throw "TRX for $ProjectName contains duplicate executionId '$defExecutionId' in TestDefinitions."
        }

        $executionToTestId[$defExecutionId] = $defId
    }

    $seenExecutionIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $seenTestIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $passedNames = New-Object 'System.Collections.Generic.List[string]'
    $skippedNames = New-Object 'System.Collections.Generic.List[string]'
    $otherOutcomes = New-Object 'System.Collections.Generic.List[string]'
    $rowPassed = 0
    $rowFailed = 0
    $rowNotExecuted = 0
    $rowOther = 0

    foreach ($node in $resultNodes) {
        $executionId = [string]$node.GetAttribute('executionId')
        $testId = [string]$node.GetAttribute('testId')
        $testName = [string]$node.GetAttribute('testName')
        $rowOutcome = [string]$node.GetAttribute('outcome')

        if ([string]::IsNullOrWhiteSpace($executionId)) {
            throw "TRX for $ProjectName contains a result row with an empty executionId."
        }

        if ([string]::IsNullOrWhiteSpace($testId)) {
            throw "TRX for $ProjectName contains a result row with an empty testId."
        }

        if ([string]::IsNullOrWhiteSpace($testName)) {
            throw "TRX for $ProjectName contains a result row with an empty testName."
        }

        if (-not $seenExecutionIds.Add($executionId)) {
            throw "TRX for $ProjectName contains duplicate executionId '$executionId' ('$testName')."
        }

        if (-not $seenTestIds.Add($testId)) {
            throw "TRX for $ProjectName contains duplicate testId '$testId' ('$testName')."
        }

        if (-not $definedTestIds.Contains($testId)) {
            throw "TRX for $ProjectName contains result row '$testName' whose testId '$testId' is absent from TestDefinitions."
        }

        $mappedTestId = $null
        if (-not $executionToTestId.TryGetValue($executionId, [ref]$mappedTestId)) {
            throw "TRX for $ProjectName contains result row '$testName' whose executionId '$executionId' has no Execution mapping in TestDefinitions."
        }

        if ($mappedTestId -cne $testId) {
            throw ("TRX for {0} contains a contradictory execution mapping: executionId '{1}' is defined for testId '{2}' but result row '{3}' claims testId '{4}'." -f
                $ProjectName, $executionId, $mappedTestId, $testName, $testId)
        }

        switch ($rowOutcome) {
            'Passed' {
                $rowPassed++
                $passedNames.Add($testName)
            }
            'Failed' {
                $rowFailed++
            }
            'NotExecuted' {
                $rowNotExecuted++
                $skippedNames.Add($testName)
            }
            default {
                $rowOther++
                $otherOutcomes.Add(('{0} ({1})' -f $rowOutcome, $testName))
            }
        }
    }

    if ($rowOther -gt 0) {
        throw ("TRX for {0} contains {1} result row(s) with an unknown, missing or disallowed outcome: {2}." -f `
            $ProjectName, $rowOther, ($otherOutcomes -join ', '))
    }

    if ($rawCounters['passed'] -ne $rowPassed) {
        throw "TRX for $ProjectName has contradictory counters: Counters.passed=$($rawCounters['passed']) but $rowPassed row(s) recorded Passed."
    }

    if ($rawCounters['failed'] -ne $rowFailed) {
        throw "TRX for $ProjectName has contradictory counters: Counters.failed=$($rawCounters['failed']) but $rowFailed row(s) recorded Failed."
    }

    if ($rawCounters['total'] -ne $resultNodes.Count) {
        throw "TRX for $ProjectName has $($resultNodes.Count) result row(s), expected Counters.total=$($rawCounters['total'])."
    }

    if ($rawCounters['total'] -ne ($rowPassed + $rowFailed + $rowNotExecuted)) {
        throw "TRX for $ProjectName row outcomes (passed=$rowPassed, failed=$rowFailed, skipped=$rowNotExecuted) do not sum to Counters.total=$($rawCounters['total'])."
    }

    # Producer semantics, verified against the recorded TRX files rather than assumed: VSTest's xUnit
    # adapter emits outcome="NotExecuted" result rows for skipped tests and subtracts them from
    # Counters.executed instead of incrementing Counters.notExecuted. A run with 36 skips therefore
    # legitimately reads total=141, executed=105, passed=105, failed=0, notExecuted=0. Normalised skipped
    # counts come from the rows; the counters that must still agree are cross-checked here, so a producer
    # that reports an executed test it never ran, or a skip it never recorded, fails.
    if ($rawCounters['executed'] -ne ($rowPassed + $rowFailed)) {
        throw "TRX for $ProjectName has contradictory counters: Counters.executed=$($rawCounters['executed']) but $($rowPassed + $rowFailed) row(s) actually executed."
    }

    if ($rawCounters['notExecuted'] -ne 0 -and $rawCounters['notExecuted'] -ne $rowNotExecuted) {
        throw "TRX for $ProjectName has contradictory counters: Counters.notExecuted=$($rawCounters['notExecuted']) but $rowNotExecuted row(s) recorded NotExecuted."
    }

    if ($rawCounters['error'] -ne 0 -or $rawCounters['timeout'] -ne 0 -or $rawCounters['aborted'] -ne 0) {
        throw ("TRX for {0} recorded abnormal results (error={1}, timeout={2}, aborted={3})." -f `
            $ProjectName, $rawCounters['error'], $rawCounters['timeout'], $rawCounters['aborted'])
    }

    $normalization = [pscustomobject]@{
        ProjectName       = $ProjectName
        TrxPath           = $TrxPath
        Phase             = $Phase
        SeparatedRoles    = $SeparatedRolesMode
        Total             = $resultNodes.Count
        Passed            = $rowPassed
        Failed            = $rowFailed
        Skipped           = $rowNotExecuted
        RawCounters       = $rawCounters
        PassedNames       = $passedNames
        SkippedNames      = $skippedNames
    }

    if ($Phase -eq 'B') {
        if ($ProjectName -ne 'Finvia.IntegrationTests') {
            throw "The administrator evidence phase only runs Finvia.IntegrationTests; got '$ProjectName'."
        }

        if ($normalization.Total -ne 2) {
            throw "Administrator evidence phase TRX for $ProjectName recorded total=$($normalization.Total); expected exactly the 2 administrator-backed tests."
        }

        if ($normalization.Passed -ne 2 -or $normalization.Failed -ne 0 -or $normalization.Skipped -ne 0) {
            throw ("Administrator evidence phase TRX for {0} recorded passed={1}, failed={2}, skipped={3}; the " +
                'administrator credentials are present by construction, so nothing may skip.') -f `
                $ProjectName, $normalization.Passed, $normalization.Failed, $normalization.Skipped
        }

        foreach ($required in $adminBackedTests) {
            if (@($passedNames | Where-Object { $_ -like "*$required*" }).Count -eq 0) {
                throw "Administrator evidence phase TRX is missing required passed test identity '$required'."
            }
        }

        return $normalization
    }

    # Exact expected Phase A inventory per assembly and execution mode. The two administrator-backed tests
    # are excluded by name from every Phase A invocation, so the full integration inventory is 149, not 151.
    # Phase B adds those 2 back: 149 + 2 = 151 unique integration tests, 244 unique tests overall.
    $expectedTotal = switch ($ProjectName) {
        'Finvia.UnitTests' { 49 }
        'Finvia.ArchitectureTests' { 30 }
        'Finvia.AcceptanceTests' { 14 }
        'Finvia.IntegrationTests' { if ($FullSuiteMode) { 149 } else { 60 } }
        default { throw "Unexpected test project '$ProjectName'." }
    }

    if ($normalization.Total -ne $expectedTotal) {
        throw "TRX for $ProjectName recorded total=$($normalization.Total); expected exact Phase A inventory $expectedTotal."
    }

    if ($normalization.Failed -ne 0) {
        throw "TRX for $ProjectName recorded $($normalization.Failed) failed test(s)."
    }

    if ($ProjectName -ne 'Finvia.IntegrationTests') {
        if ($normalization.Skipped -ne 0 -or $normalization.Passed -ne $expectedTotal) {
            throw "TRX for $ProjectName recorded passed=$($normalization.Passed), skipped=$($normalization.Skipped) out of total=$expectedTotal."
        }

        return $normalization
    }

    # 13 integration tests skip in Phase A of the single-role posture: the 10 PostgresRoleSeparationTests
    # plus the 3 PostgresApiIntegrationTests that run under the runtime role, all of which need
    # FINVIA_POSTGRES_OWNER for a boundary that does not exist in one role. The separated posture supplies
    # them and must skip nothing. The native ACL test runs with runtime credentials, so it passes in both
    # postures and its absence from the passed set fails this check.
    $expectedSkips = if ($SeparatedRolesMode) { 0 } else { 13 }
    $expectedPassed = $expectedTotal - $expectedSkips

    if ($normalization.Skipped -ne $expectedSkips) {
        throw "TRX for $ProjectName recorded $($normalization.Skipped) skipped test(s); expected exactly $expectedSkips in Phase A."
    }

    if ($normalization.Passed -ne $expectedPassed) {
        throw "TRX for $ProjectName recorded $($normalization.Passed) passed test(s); expected exact count $expectedPassed."
    }

    foreach ($required in $adminBackedTests) {
        if (@($skippedNames | Where-Object { $_ -like "*$required*" }).Count -gt 0) {
            throw "TRX for $ProjectName skipped '$required'; Phase A must exclude it with a filter, never run it and skip it."
        }
    }

    $requiredIdentities = @(
        'The_ping_pipeline_behaves_identically_on_postgresql',
        'Every_tenant_table_enables_and_forces_row_level_security',
        'Every_migration_is_applied_and_none_is_pending',
        'Postgres_InitialCreate_rollback_script_drops_append_only_trigger_function',
        'Postgres_restore_native_acl_parse_handles_quoted_identifiers_on_live_postgresql'
    )

    if ($SeparatedRolesMode) {
        $requiredIdentities += @(
            'The_runtime_role_holds_exactly_the_approved_grants',
            'The_runtime_role_owns_nothing_in_schema_public',
            'InitialCreate_rollback_drops_append_only_function_and_reapplication_succeeds',
            'Api_starts_under_runtime_role_without_migration_privileges_and_serves_ready',
            'Session_login_refresh_ping_and_logout_work_under_rls_and_isolate_pooled_connections',
            'Concurrent_refresh_and_replay_over_http_revoke_token_family_on_postgresql'
        )
    }

    if ($FullSuiteMode) {
        $requiredIdentities += @(
            'Idempotency_replay_rejects_different_actor_and_different_command_type',
            'Concurrent_conflicting_replay_allows_at_most_one_execution_and_refuses_conflict',
            'Verify_detects_tampered_audit_payload_even_when_stored_hashes_are_untouched',
            'Verify_accepts_sequence_zero_checkpoint_on_empty_chain',
            'The_database_refuses_an_amount_outside_the_portable_domain'
        )
    }

    foreach ($required in $requiredIdentities) {
        $matched = @($passedNames | Where-Object { $_ -like "*$required*" })
        if ($matched.Count -eq 0) {
            throw "TRX for $ProjectName is missing required passed test identity '$required'."
        }
    }

    return $normalization
}

function Write-TrxEvidenceRecord {
    <#
    .SYNOPSIS
        Writes normalised, machine-checkable evidence next to one raw TRX file.

    .DESCRIPTION
        The raw TRX is never modified. Alongside it this writes trx-evidence.json holding the file's
        SHA-256, the producer counters verbatim, and the outcome counts derived from the actual result
        rows, with the producer-counter difference explained rather than hidden.
    #>
    param(
        [Parameter(Mandatory)]$Normalization,
        [Parameter(Mandatory)][string]$ResultsDirectory,
        [Parameter(Mandatory)][string]$Posture
    )

    $trxFullPath = [System.IO.Path]::GetFullPath($Normalization.TrxPath)
    $rootFullPath = [System.IO.Path]::GetFullPath($ResultsDirectory)
    $relativeTrx = $trxFullPath.Substring($rootFullPath.Length).TrimStart('\', '/') -replace '\\', '/'

    $record = [ordered]@{
        project      = $Normalization.ProjectName
        phase        = $Normalization.Phase
        posture      = $Posture
        trxFile      = $relativeTrx
        trxSha256    = (Get-FileHash -LiteralPath $trxFullPath -Algorithm SHA256).Hash.ToLowerInvariant()
        rawCounters  = $Normalization.RawCounters
        normalized   = [ordered]@{
            total        = $Normalization.Total
            passed       = $Normalization.Passed
            failed       = $Normalization.Failed
            skipped      = $Normalization.Skipped
            executedRows = ($Normalization.Passed + $Normalization.Failed)
        }
        skippedTests = @($Normalization.SkippedNames)
        producerCounterNotes = @(
            'VSTest''s xUnit adapter records a skipped test as a NotExecuted result row and subtracts it from Counters.executed instead of incrementing Counters.notExecuted.'
            'Normalised skipped counts are therefore derived from result rows; Counters.total, passed, failed and executed are each cross-checked against those rows.'
            'A raw Counters.notExecuted of 0 alongside NotExecuted rows is the expected producer pattern, not a discrepancy.'
        )
    }

    $recordPath = Join-Path (Split-Path -Parent $trxFullPath) 'trx-evidence.json'
    $record | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $recordPath -Encoding UTF8
    return $recordPath
}

function Invoke-PhaseA {
    <#
    .SYNOPSIS
        Runs the ordinary owner/runtime conformance phase.

    .DESCRIPTION
        Never sets, reads or prompts for administrator credentials, and never sets the disposable rollback
        configuration. The caller supplies the exact child environment: the runtime connection string (and
        the owner string in the separated posture) plus FINVIA_PSQL_PATH. Nothing here adds a credential,
        and no child inherits one.
    #>
    param(
        [Parameter(Mandatory)][string]$ResultsDirectory,
        [Parameter(Mandatory)][string]$TestFilter,
        [Parameter(Mandatory)][bool]$FullSuiteMode,
        [Parameter(Mandatory)][bool]$SeparatedRolesMode,
        [Parameter(Mandatory)][hashtable]$ChildEnvironment
    )

    $testProjects = @(
        (Join-Path $repoRoot 'tests/Finvia.IntegrationTests/Finvia.IntegrationTests.csproj')
        (Join-Path $repoRoot 'tests/Finvia.UnitTests/Finvia.UnitTests.csproj')
        (Join-Path $repoRoot 'tests/Finvia.ArchitectureTests/Finvia.ArchitectureTests.csproj')
        (Join-Path $repoRoot 'tests/Finvia.AcceptanceTests/Finvia.AcceptanceTests.csproj')
    )

    $failedProjects = @()
    $records = @()

    foreach ($project in $testProjects) {
        $projectName = [System.IO.Path]::GetFileNameWithoutExtension($project)

        if (-not $FullSuiteMode -and $projectName -ne 'Finvia.IntegrationTests') {
            continue
        }

        $projectResults = Join-Path $ResultsDirectory $projectName
        New-Item -ItemType Directory -Path $projectResults -Force | Out-Null

        $consoleLog = Join-Path $projectResults 'console.log'
        $trxPath = Join-Path $projectResults "$projectName.trx"

        $testArguments = @(
            'test', $project,
            '--configuration', $Configuration,
            '--no-build',
            '--logger', "trx;LogFileName=$projectName.trx",
            '--results-directory', $projectResults
        )

        if (-not [string]::IsNullOrWhiteSpace($TestFilter)) {
            $testArguments += @('--filter', $TestFilter)
        }

        $projectExitCode = Invoke-DotnetTest -Arguments $testArguments -LogPath $consoleLog -ChildEnvironment $ChildEnvironment

        if (Test-Path -LiteralPath $consoleLog) {
            Get-Content -LiteralPath $consoleLog -Tail 25 | Write-Host
        }

        if ($projectExitCode -ne 0) {
            $failedProjects += $projectName
            continue
        }

        $records += Assert-TrxEvidence `
            -TrxPath $trxPath `
            -ProjectName $projectName `
            -Phase 'A' `
            -SeparatedRolesMode $SeparatedRolesMode `
            -FullSuiteMode $FullSuiteMode
    }

    if ($failedProjects.Count -gt 0) {
        throw ("dotnet test failed for: {0}" -f ($failedProjects -join ', '))
    }

    return $records
}

function Invoke-AdminEvidencePhase {
    <#
    .SYNOPSIS
        Runs only the two administrator-backed, strictly read-only evidence tests.

    .DESCRIPTION
        A separate, narrowly filtered test-host process. The owner and runtime connection strings are
        removed from the process environment for its whole lifetime, so the child process cannot inherit
        them, and the disposable rollback configuration is removed as well. The caller supplies the exact
        child environment, which carries FINVIA_POSTGRES_ADMIN and FINVIA_PSQL_PATH and nothing else.
    #>
    param(
        [Parameter(Mandatory)][string]$ResultsDirectory,
        [Parameter(Mandatory)][string]$TestFilter,
        [Parameter(Mandatory)][hashtable]$ChildEnvironment
    )

    $scrubbedNames = @(
        'FINVIA_POSTGRES'
        'FINVIA_POSTGRES_OWNER'
        'FINVIA_POSTGRES_DISPOSABLE'
        'FINVIA_POSTGRES_DISPOSABLE_AUTHORIZED'
    )
    $saved = @{}

    foreach ($name in $scrubbedNames) {
        $saved[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        [Environment]::SetEnvironmentVariable($name, $null, 'Process')
    }

    try {
        $projectResults = Join-Path $ResultsDirectory 'AdminEvidencePhase'
        New-Item -ItemType Directory -Path $projectResults -Force | Out-Null

        $consoleLog = Join-Path $projectResults 'console.log'
        $trxName = 'Finvia.IntegrationTests.AdminEvidencePhase.trx'
        $trxPath = Join-Path $projectResults $trxName

        $testArguments = @(
            'test', (Join-Path $repoRoot 'tests/Finvia.IntegrationTests/Finvia.IntegrationTests.csproj'),
            '--configuration', $Configuration,
            '--no-build',
            '--logger', "trx;LogFileName=$trxName",
            '--results-directory', $projectResults,
            '--filter', $TestFilter
        )

        $projectExitCode = Invoke-DotnetTest -Arguments $testArguments -LogPath $consoleLog -ChildEnvironment $ChildEnvironment

        if (Test-Path -LiteralPath $consoleLog) {
            Get-Content -LiteralPath $consoleLog -Tail 25 | Write-Host
        }

        if ($projectExitCode -ne 0) {
            throw "The administrator evidence phase failed with exit code $projectExitCode."
        }

        return (Assert-TrxEvidence -TrxPath $trxPath -ProjectName 'Finvia.IntegrationTests' -Phase 'B')
    }
    finally {
        foreach ($name in $scrubbedNames) {
            [Environment]::SetEnvironmentVariable($name, $saved[$name], 'Process')
        }
    }
}

try {
    Write-Host '=== Finvia PostgreSQL conformance (testing only) ===' -ForegroundColor Cyan
    Write-Host "Evidence: $resultsDirectory"
    Write-Host ("Phase A excludes: {0}" -f ($adminBackedTestNames -join ', '))

    # Revision linkage, captured before anything executes. The tracked tree and index must be clean: evidence
    # may not claim a commit while the sources that produced it were modified.
    $lineageBefore = Get-GitLineageState -RepositoryRoot $repoRoot
    Assert-GitLineageClean -Lineage $lineageBefore -Stage 'before authoritative execution'
    $gitHead = $lineageBefore.Head
    $gitTree = $lineageBefore.Tree
    Write-Host ("Revision: {0} (tree {1}); tracked working tree and index are clean." -f $gitHead, $gitTree)

    $clearedCount = @($clearedSensitiveEnvironment).Count
    if ($clearedCount -gt 0) {
        Write-Host ("Sanitised {0} inherited credential/connection variable(s) before launching any process." -f $clearedCount)
    }

    $buildLog = Join-Path ([System.IO.Path]::GetTempPath()) ("finvia-build-{0}.log" -f [Guid]::NewGuid().ToString('N'))
    try {
        $buildResult = Invoke-FinviaSanitizedChildProcess `
            -FilePath 'dotnet' `
            -Arguments (ConvertTo-FinviaArgumentString -Arguments @('build', $solution, '--configuration', $Configuration, '--nologo')) `
            -ChildEnvironment (New-FinviaSanitizedChildEnvironment) `
            -LogPath $buildLog `
            -WorkingDirectory $repoRoot

        if (Test-Path -LiteralPath $buildLog) {
            Get-Content -LiteralPath $buildLog -Tail 10 | Write-Host
        }

        if ($buildResult.ExitCode -ne 0) {
            throw ("dotnet build failed with exit code {0}: {1}" -f $buildResult.ExitCode, $buildResult.StandardError)
        }
    }
    finally {
        if (Test-Path -LiteralPath $buildLog) {
            Remove-Item -LiteralPath $buildLog -Force -ErrorAction SilentlyContinue
        }
    }

    $resultsDirectory = New-ConformanceEvidenceDirectory -RootDirectory $artifactsRoot -RunId $runId

    $records = @()

    # Phase B is opt-in. Without it this invocation is a Phase A run, and no administrator credential is
    # requested, set or visible anywhere in the process or its children.
    $runPhaseA = (-not $AdminEvidencePhase) -or $SeparatedRoles
    $runPhaseB = [bool]$AdminEvidencePhase

    if ($runPhaseA) {
        $phaseAFilter = if ($FullSuite) {
            $phaseAExclusions
        }
        else {
            "FullyQualifiedName~Postgres&$phaseAExclusions"
        }

        if ($SeparatedRoles) {
            Write-Host 'Phase A posture: finvia_owner migrates, finvia_app runs.'

            $ownerSecret = Read-Host -Prompt 'Password for PostgreSQL role finvia_owner' -AsSecureString
            $appSecret = Read-Host -Prompt 'Password for PostgreSQL role finvia_app' -AsSecureString

            if ($ownerSecret.Length -eq 0 -or $appSecret.Length -eq 0) {
                throw 'A password was empty.'
            }

            $ownerConnectionString = New-ConnectionString -User 'finvia_owner' -Password $ownerSecret
            $appConnectionString = New-ConnectionString -User 'finvia_app' -Password $appSecret

            Assert-DatabaseIdentity -User 'finvia_owner' -Password $ownerSecret -ExpectedRole 'finvia_owner'
            Assert-DatabaseIdentity -User 'finvia_app' -Password $appSecret -ExpectedRole 'finvia_app'
            Assert-SeparatedPosturePreflight -AppPassword $appSecret

            # Explicit child environment only: the Phase A test hosts see both strings and nothing else,
            # and neither string is ever written into this process's environment.
            $phaseAEnvironment = New-FinviaSanitizedChildEnvironment -Additions @{
                FINVIA_POSTGRES_OWNER = $ownerConnectionString
                FINVIA_POSTGRES       = $appConnectionString
                FINVIA_PSQL_PATH      = $PsqlPath
            }

            Write-Host 'Phase A preflight passed: finvia_owner and finvia_app on finvia_test at 127.0.0.1:5432, no elevated privilege.' -ForegroundColor Green
        }
        else {
            Write-Host 'Phase A posture: single role, finvia_test.'

            $securePassword = Read-Host -Prompt 'Password for PostgreSQL role finvia_test' -AsSecureString
            if ($securePassword.Length -eq 0) {
                throw 'No password was entered.'
            }

            $connectionString = New-ConnectionString -User 'finvia_test' -Password $securePassword

            Assert-DatabaseIdentity -User 'finvia_test' -Password $securePassword -ExpectedRole 'finvia_test'

            $phaseAEnvironment = New-FinviaSanitizedChildEnvironment -Additions @{
                FINVIA_POSTGRES  = $connectionString
                FINVIA_PSQL_PATH = $PsqlPath
            }

            Write-Host 'Phase A preflight passed: finvia_test database, finvia_test role, no elevated privilege.' -ForegroundColor Green
        }

        Write-Host ''
        Write-Host '--- Phase A: owner/runtime conformance, no administrator credentials ---' -ForegroundColor Cyan
        $records += Invoke-PhaseA `
            -ResultsDirectory $resultsDirectory `
            -TestFilter $phaseAFilter `
            -FullSuiteMode ([bool]$FullSuite) `
            -SeparatedRolesMode ([bool]$SeparatedRoles) `
            -ChildEnvironment $phaseAEnvironment
    }

    if ($runPhaseB) {
        Write-Host ''
        Write-Host '--- Phase B: administrator-backed evidence tests, strictly read-only ---' -ForegroundColor Cyan

        $adminSecret = Read-Host -Prompt 'Password for PostgreSQL administrator postgres (read-only evidence phase)' -AsSecureString
        if ($adminSecret.Length -eq 0) {
            throw 'No administrator password was entered.'
        }

        Assert-AdministratorIdentity -Password $adminSecret

        # One credential, one phase, one child process: the administrator connection string exists only in
        # the environment dictionary of the narrowly filtered Phase B test host.
        $phaseBEnvironment = New-FinviaSanitizedChildEnvironment -Additions @{
            FINVIA_POSTGRES_ADMIN = (New-ConnectionString -User 'postgres' -Password $adminSecret)
            FINVIA_PSQL_PATH      = $PsqlPath
        }

        Write-Host 'Phase B preflight passed: postgres on finvia_test at 127.0.0.1:5432.' -ForegroundColor Green

        $records += Invoke-AdminEvidencePhase `
            -ResultsDirectory $resultsDirectory `
            -TestFilter $phaseBFilter `
            -ChildEnvironment $phaseBEnvironment
    }

    $evidenceRecords = @()
    foreach ($record in $records) {
        $postureLabel = if ($record.SeparatedRoles) {
            'separated roles'
        }
        elseif ($record.Phase -eq 'B') {
            'administrator read-only'
        }
        else {
            'single role'
        }

        $evidenceRecords += Write-TrxEvidenceRecord `
            -Normalization $record `
            -ResultsDirectory $resultsDirectory `
            -Posture $postureLabel
    }

    # Revision linkage is verified again before success is published, so evidence can never claim a
    # revision while the tracked sources that produced it had moved.
    $lineageAfter = Get-GitLineageState -RepositoryRoot $repoRoot
    Assert-GitLineageUnchanged -Before $lineageBefore -After $lineageAfter

    $runManifest = [ordered]@{
        generatedAtUtc = (Get-Date).ToUniversalTime().ToString('o')
        gitHead        = $gitHead
        gitTree        = $gitTree
        lineage        = [ordered]@{
            head                   = $lineageAfter.Head
            tree                   = $lineageAfter.Tree
            trackedTreeCleanBefore = $lineageBefore.TrackedTreeClean
            trackedTreeCleanAfter  = $lineageAfter.TrackedTreeClean
            headUnchanged          = ($lineageAfter.Head -ceq $lineageBefore.Head)
            treeUnchanged          = ($lineageAfter.Tree -ceq $lineageBefore.Tree)
            untrackedFilesExcluded = $true
            attestation            = 'Git metadata links this evidence to the revision that produced it; it is not a cryptographic attestation of the executing process.'
        }
        configuration  = $Configuration
        phases         = @(
            if ($runPhaseA) { 'A' }
            if ($runPhaseB) { 'B' }
        )
        evidence       = @($evidenceRecords)
        results        = @($records | ForEach-Object {
                [ordered]@{
                    project = $_.ProjectName
                    phase   = $_.Phase
                    total   = $_.Total
                    passed  = $_.Passed
                    failed  = $_.Failed
                    skipped = $_.Skipped
                }
            })
    }

    $runManifest | ConvertTo-Json -Depth 6 |
        Set-Content -LiteralPath (Join-Path $resultsDirectory 'run-evidence.json') -Encoding UTF8

    Write-Host ''
    foreach ($record in $records) {
        Write-Host ("{0} [phase {1}]: total={2} passed={3} failed={4} skipped={5}" -f `
                $record.ProjectName, $record.Phase, $record.Total, $record.Passed, $record.Failed, $record.Skipped)
    }

    Write-Host ''
    Write-Host "PostgreSQL conformance passed. Evidence: $resultsDirectory" -ForegroundColor Green
    $exitCode = 0
}
catch {
    Write-Host ''
    Write-Host ("FAILED: {0}" -f $_.Exception.Message) -ForegroundColor Red
    $exitCode = 1
}

finally {
    # Unmanaged memory first, then the environment.
    foreach ($pointer in $allocations) {
        if ($pointer -ne [IntPtr]::Zero) {
            [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
        }
    }

    $allocations.Clear()

    # Restored only now, after every child process has exited, so a restored credential can never reach a
    # later child. Nothing after this starts a process.
    Restore-FinviaSensitiveEnvironment -Snapshot $previousSensitiveEnvironment -Target 'Process'
    [Environment]::SetEnvironmentVariable('FINVIA_PSQL_PATH', $previousPsqlPathVariable, 'Process')
}

exit $exitCode
