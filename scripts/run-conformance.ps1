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

    Every password is read with Read-Host -AsSecureString, held in unmanaged memory only for the life of
    the run, and freed with ZeroFreeBSTR in finally. No password is ever printed, written to a file,
    placed on a command line, or stored in a user or machine environment variable.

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

    [switch]$SeparatedRoles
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

# --- environment captured before anything is changed, restored in finally ----------------------
$previousPostgres = [Environment]::GetEnvironmentVariable('FINVIA_POSTGRES', 'Process')
$previousOwnerPostgres = [Environment]::GetEnvironmentVariable('FINVIA_POSTGRES_OWNER', 'Process')
$previousAdminPostgres = [Environment]::GetEnvironmentVariable('FINVIA_POSTGRES_ADMIN', 'Process')
$previousPgPassword = [Environment]::GetEnvironmentVariable('PGPASSWORD', 'Process')

# Unmanaged allocations, freed in finally. Nothing here is a managed copy that can be zeroed reliably.
$allocations = New-Object System.Collections.Generic.List[IntPtr]
$stderrFile = Join-Path ([System.IO.Path]::GetTempPath()) ("finvia-psql-{0}.err" -f [Guid]::NewGuid().ToString('N'))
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

    $env:PGPASSWORD = ConvertFrom-SecureStringToPlain -Secret $Password

    $sql = "SELECT current_database() || '|' || current_user || '|' || rolsuper::text || '|' || " +
        "rolcreatedb::text || '|' || rolcreaterole::text || '|' || rolbypassrls::text " +
        "FROM pg_roles WHERE rolname = current_user;"

    $output = & $PsqlPath -X -q -t -A -w -h 127.0.0.1 -p 5432 -U $User -d finvia_test `
        -v ON_ERROR_STOP=1 -c $sql 2> $stderrFile

    if ($LASTEXITCODE -ne 0) {
        $diagnostic = if (Test-Path -LiteralPath $stderrFile) { Get-Content -LiteralPath $stderrFile -Raw } else { '' }
        throw ("The preflight for {0} failed with exit code {1}. psql said: {2}" -f $User, $LASTEXITCODE, $diagnostic)
    }

    $line = @($output | Where-Object { $_ -match '\|' }) | Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($line)) {
        throw "The preflight for $User returned no identity row."
    }

    $fields = $line -split '\|'
    if ($fields.Count -ne 6) {
        throw "The preflight for $User returned $($fields.Count) fields instead of 6."
    }

    if ($fields[0] -ne 'finvia_test') {
        throw "Connected to database '$($fields[0])', not finvia_test. Refusing to run."
    }

    if ($fields[1] -ne $ExpectedRole) {
        throw "Connected as '$($fields[1])', expected '$ExpectedRole'. Refusing to run."
    }

    $forbidden = @()
    if ($fields[2] -ne 'false') { $forbidden += 'SUPERUSER' }
    if ($fields[3] -ne 'false') { $forbidden += 'CREATEDB' }
    if ($fields[4] -ne 'false') { $forbidden += 'CREATEROLE' }
    if ($fields[5] -ne 'false') { $forbidden += 'BYPASSRLS' }

    if ($forbidden.Count -gt 0) {
        throw ("Role {0} holds privileges M1 forbids: {1}. Refusing to run." -f $ExpectedRole, ($forbidden -join ', '))
    }
}

function Assert-SeparatedPosturePreflight {
    param(
        [Parameter(Mandatory)][System.Security.SecureString]$AppPassword
    )

    $env:PGPASSWORD = ConvertFrom-SecureStringToPlain -Secret $AppPassword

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

    $sql | & $PsqlPath -X -q -t -A -w -h 127.0.0.1 -p 5432 -U finvia_app -d finvia_test `
        -v ON_ERROR_STOP=1 2> $stderrFile

    if ($LASTEXITCODE -ne 0) {
        $diagnostic = if (Test-Path -LiteralPath $stderrFile) { Get-Content -LiteralPath $stderrFile -Raw } else { '' }
        throw ("Separated-role preflight failed (exit {0}): {1}" -f $LASTEXITCODE, $diagnostic)
    }
}

function Invoke-DotnetTest {
    param(
        [Parameter(Mandatory)][string[]]$Arguments,
        [Parameter(Mandatory)][string]$LogPath
    )

    $quoted = $Arguments | ForEach-Object {
        if ($_ -match '[\s";]') {
            '"' + ($_ -replace '"', '\"') + '"'
        }
        else {
            $_
        }
    }

    $stdoutFile = "$LogPath.stdout"
    $stderrFile = "$LogPath.stderr"

    try {
        $proc = Start-Process -FilePath 'dotnet' `
            -ArgumentList ($quoted -join ' ') `
            -NoNewWindow -Wait -PassThru `
            -RedirectStandardOutput $stdoutFile `
            -RedirectStandardError $stderrFile

        $combined = @()
        if (Test-Path -LiteralPath $stdoutFile) {
            $stdoutText = Get-Content -LiteralPath $stdoutFile -Raw
            if (-not [string]::IsNullOrEmpty($stdoutText)) {
                $combined += $stdoutText.TrimEnd("`r", "`n")
            }
        }
        if (Test-Path -LiteralPath $stderrFile) {
            $stderrText = Get-Content -LiteralPath $stderrFile -Raw
            if (-not [string]::IsNullOrWhiteSpace($stderrText)) {
                $combined += $stderrText.TrimEnd("`r", "`n")
            }
        }

        Set-Content -LiteralPath $LogPath -Value ($combined -join [Environment]::NewLine) -Encoding UTF8

        if ($null -eq $proc -or -not $proc.HasExited) {
            throw 'dotnet test did not exit cleanly.'
        }

        return [int]$proc.ExitCode
    }
    finally {
        Remove-Item -LiteralPath $stdoutFile, $stderrFile -Force -ErrorAction SilentlyContinue
    }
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
        [Parameter(Mandatory)][bool]$SeparatedRolesMode,
        [Parameter(Mandatory)][bool]$FullSuiteMode,
        [int]$ExpectedTotalOverride = 0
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

    $outcome = [string]$trx.TestRun.ResultSummary.outcome
    if ($outcome -ne 'Completed') {
        throw "TRX outcome for $ProjectName was '$outcome', expected 'Completed'."
    }

    $counters = $trx.TestRun.ResultSummary.Counters
    if ($null -eq $counters) {
        throw "Incomplete TRX evidence for $ProjectName at '$TrxPath': missing Counters."
    }

    $total = [int]$counters.total
    $executed = [int]$counters.executed
    $passed = [int]$counters.passed
    $failed = [int]$counters.failed
    $errorCount = [int]$counters.error
    $timeout = [int]$counters.timeout
    $aborted = [int]$counters.aborted
    $notExecuted = [int]$counters.notExecuted

    if ($total -le 0 -or $executed -le 0) {
        throw "TRX for $ProjectName recorded no executed tests (total=$total, executed=$executed)."
    }

    if ($failed -ne 0 -or $errorCount -ne 0 -or $timeout -ne 0 -or $aborted -ne 0) {
        throw ("TRX for {0} recorded failures (failed={1}, error={2}, timeout={3}, aborted={4})." -f `
            $ProjectName, $failed, $errorCount, $timeout, $aborted)
    }

    if (($passed + $notExecuted) -ne $total) {
        throw "TRX for $ProjectName has contradictory counters (passed=$passed + notExecuted=$notExecuted != total=$total)."
    }

    $resultNodes = @($trx.SelectNodes('//trx:Results/trx:UnitTestResult', $ns))
    if ($resultNodes.Count -eq 0) {
        $resultNodes = @($trx.SelectNodes('//Results/UnitTestResult'))
    }

    if ($resultNodes.Count -ne $total) {
        throw "TRX for $ProjectName has $($resultNodes.Count) result row(s), expected $total matching Counters.total."
    }

    $definitionNodes = @($trx.SelectNodes('//trx:TestDefinitions/trx:UnitTest', $ns))
    if ($definitionNodes.Count -eq 0) {
        $definitionNodes = @($trx.SelectNodes('//TestDefinitions/UnitTest'))
    }

    $definedTestIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($defNode in $definitionNodes) {
        $defId = [string]$defNode.GetAttribute('id')
        if (-not [string]::IsNullOrWhiteSpace($defId)) {
            [void]$definedTestIds.Add($defId)
        }
    }

    $seenExecutionIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $seenTestIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $passedNames = New-Object 'System.Collections.Generic.List[string]'
    $rowPassed = 0
    $rowNotExecuted = 0

    $allowNotExecuted = (-not $SeparatedRolesMode) -and ($ProjectName -eq 'Finvia.IntegrationTests')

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

        if ($definedTestIds.Count -gt 0 -and -not $definedTestIds.Contains($testId)) {
            throw "TRX for $ProjectName contains result row '$testName' whose testId '$testId' is absent from TestDefinitions."
        }

        if ($rowOutcome -eq 'Passed') {
            $rowPassed++
            $passedNames.Add($testName)
        }
        elseif ($rowOutcome -eq 'NotExecuted') {
            if (-not $allowNotExecuted) {
                throw "TRX for $ProjectName contains disallowed NotExecuted row '$testName'."
            }
            $rowNotExecuted++
        }
        else {
            throw "TRX for $ProjectName contains disallowed outcome '$rowOutcome' on '$testName'."
        }
    }

    if ($rowPassed -ne $passed -or $rowNotExecuted -ne $notExecuted) {
        throw "TRX for $ProjectName has contradictory row outcomes (rowPassed=$rowPassed vs passed=$passed, rowNotExecuted=$rowNotExecuted vs notExecuted=$notExecuted)."
    }

    # Exact expected inventory per assembly and execution mode.
    $expectedTotal = if ($ExpectedTotalOverride -gt 0) {
        $ExpectedTotalOverride
    }
    else {
        switch ($ProjectName) {
            'Finvia.UnitTests' { 49 }
            'Finvia.ArchitectureTests' { 30 }
            'Finvia.AcceptanceTests' { 14 }
            'Finvia.IntegrationTests' { if ($FullSuiteMode) { 141 } else { 60 } }
            default { throw "Unexpected test project '$ProjectName'." }
        }
    }

    if ($total -ne $expectedTotal) {
        throw "TRX for $ProjectName recorded total=$total; expected exact inventory $expectedTotal."
    }

    if ($ProjectName -eq 'Finvia.IntegrationTests') {
        # 16 integration tests skip in the single-role posture: the 13 PostgreSQL role-separation and
        # database-dependent tests plus the 3 credential-gated backup/restore security evidence tests.
        $singleRoleSkips = 16

        $expectedPassed = if ($SeparatedRolesMode) {
            $expectedTotal
        }
        else {
            $expectedTotal - $singleRoleSkips
        }

        if ($SeparatedRolesMode -and $notExecuted -ne 0) {
            throw "TRX for $ProjectName in -SeparatedRoles mode had $notExecuted skipped test(s); expected 0."
        }

        if ($passed -ne $expectedPassed) {
            throw "TRX for $ProjectName recorded $passed passed test(s); expected exact count $expectedPassed."
        }

        $requiredIdentities = @(
            'The_ping_pipeline_behaves_identically_on_postgresql',
            'Every_tenant_table_enables_and_forces_row_level_security',
            'Every_migration_is_applied_and_none_is_pending',
            'Postgres_InitialCreate_rollback_script_drops_append_only_trigger_function'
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
    }
    elseif ($notExecuted -ne 0 -or $passed -ne $total) {
        throw "TRX for $ProjectName recorded passed=$passed, notExecuted=$notExecuted out of total=$total."
    }
}

try {
    Write-Host '=== Finvia PostgreSQL conformance (testing only) ===' -ForegroundColor Cyan
    Write-Host "Evidence: $resultsDirectory"

    if ($SeparatedRoles) {
        Write-Host 'Posture: finvia_owner migrates, finvia_app runs.'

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

        # The credential-gated backup/restore evidence tests read catalogue and ACL metadata as the
        # administrator. They are strictly read-only: no createdb, no pg_restore, no DDL, no DML.
        $adminSecret = Read-Host -Prompt 'Password for PostgreSQL administrator postgres (backup/restore evidence tests)' -AsSecureString
        if ($adminSecret.Length -eq 0) {
            throw 'No administrator password was entered.'
        }

        $env:FINVIA_POSTGRES_ADMIN = New-ConnectionString -User 'postgres' -Password $adminSecret

        # Process-scoped only: the tests see both, and neither survives this script.
        $env:FINVIA_POSTGRES_OWNER = $ownerConnectionString
        $env:FINVIA_POSTGRES = $appConnectionString

        Write-Host 'Preflight passed: finvia_owner and finvia_app, no elevated privilege.' -ForegroundColor Green
    }
    else {
        Write-Host 'Posture: single role, finvia_test.'

        $securePassword = Read-Host -Prompt 'Password for PostgreSQL role finvia_test' -AsSecureString
        if ($securePassword.Length -eq 0) {
            throw 'No password was entered.'
        }

        $connectionString = New-ConnectionString -User 'finvia_test' -Password $securePassword

        Assert-DatabaseIdentity -User 'finvia_test' -Password $securePassword -ExpectedRole 'finvia_test'

        $env:FINVIA_POSTGRES = $connectionString

        Write-Host 'Preflight passed: finvia_test database, finvia_test role, no elevated privilege.' -ForegroundColor Green
    }

    & dotnet build $solution --configuration $Configuration --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE."
    }

    $resultsDirectory = New-ConformanceEvidenceDirectory -RootDirectory $artifactsRoot -RunId $runId

    # One assembly per invocation, each with its own results directory and TRX name. VSTest takes the TRX
    # name from the logger rather than the assembly, so running the whole solution makes every project
    # overwrite the same file and the last writer silently wins.
    $testProjects = @(
        (Join-Path $repoRoot 'tests/Finvia.IntegrationTests/Finvia.IntegrationTests.csproj'),
        (Join-Path $repoRoot 'tests/Finvia.UnitTests/Finvia.UnitTests.csproj'),
        (Join-Path $repoRoot 'tests/Finvia.ArchitectureTests/Finvia.ArchitectureTests.csproj'),
        (Join-Path $repoRoot 'tests/Finvia.AcceptanceTests/Finvia.AcceptanceTests.csproj')
    )

    $failedProjects = @()

    foreach ($project in $testProjects) {
        $projectName = [System.IO.Path]::GetFileNameWithoutExtension($project)

        if (-not $FullSuite -and $projectName -ne 'Finvia.IntegrationTests') {
            continue
        }

        $projectResults = Join-Path $resultsDirectory $projectName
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

        if (-not $FullSuite) {
            $testArguments += @('--filter', 'FullyQualifiedName~Postgres')
        }

        $projectExitCode = Invoke-DotnetTest -Arguments $testArguments -LogPath $consoleLog

        if (Test-Path -LiteralPath $consoleLog) {
            Get-Content -LiteralPath $consoleLog -Tail 25 | Write-Host
        }

        if ($projectExitCode -ne 0) {
            $failedProjects += $projectName
            continue
        }

        Assert-TrxEvidence `
            -TrxPath $trxPath `
            -ProjectName $projectName `
            -SeparatedRolesMode ([bool]$SeparatedRoles) `
            -FullSuiteMode ([bool]$FullSuite)
    }

    if ($failedProjects.Count -gt 0) {
        throw ("dotnet test failed for: {0}" -f ($failedProjects -join ', '))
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

    [Environment]::SetEnvironmentVariable('FINVIA_POSTGRES', $previousPostgres, 'Process')
    [Environment]::SetEnvironmentVariable('FINVIA_POSTGRES_OWNER', $previousOwnerPostgres, 'Process')
    [Environment]::SetEnvironmentVariable('FINVIA_POSTGRES_ADMIN', $previousAdminPostgres, 'Process')
    [Environment]::SetEnvironmentVariable('PGPASSWORD', $previousPgPassword, 'Process')

    if (Test-Path -LiteralPath $stderrFile) {
        Remove-Item -LiteralPath $stderrFile -Force -ErrorAction SilentlyContinue
    }
}

exit $exitCode
