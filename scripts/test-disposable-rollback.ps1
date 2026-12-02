#requires -Version 5.1
<#
.SYNOPSIS
    Runs live PostgreSQL migration rollback and reapplication verification against finvia_disposable_m1.

.DESCRIPTION
    Targets ONLY a newly created, empty finvia_disposable_m1 database on 127.0.0.1:5432 owned by
    finvia_owner. Refuses finvia_test, finvia_restore_check, postgres, template0, template1, or any
    non-empty database.

    Removes any inherited FINVIA_POSTGRES / FINVIA_POSTGRES_OWNER environment variables from the
    test subprocess, requires explicit disposable authorization, requires live rollback/reapplication
    evidence (not SQL-inspection fallback), verifies the exact 5 migration IDs and all 4 enabled
    append-only triggers, and preserves finvia_disposable_m1 afterward.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [string]$Database = 'finvia_disposable_m1',

    [string]$ValidateOnlyEvidenceDir = '',

    [string]$PsqlPath = 'C:\Program Files\PostgreSQL\18\bin\psql.exe'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$integrationProject = Join-Path $repoRoot 'tests/Finvia.IntegrationTests/Finvia.IntegrationTests.csproj'
$runStamp = (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ', [System.Globalization.CultureInfo]::InvariantCulture)
$evidenceDir = Join-Path $repoRoot "artifacts/postgres-disposable/$runStamp"

$childProcessHelper = Join-Path $PSScriptRoot 'FinviaChildProcess.ps1'
if (-not (Test-Path -LiteralPath $childProcessHelper)) {
    throw "FinviaChildProcess.ps1 was not found at '$childProcessHelper'; it carries the credential-sanitised child-process plumbing."
}

. $childProcessHelper

# The only token that may activate the destructive branch. It is written into the environment of exactly
# one child process, by New-DisposableChildEnvironment, and nowhere else.
$disposableAuthorizationPhrase = 'I_APPROVE_DISPOSABLE_ROLLBACK_ON_finvia_disposable_m1'

if (-not (Test-Path -LiteralPath $integrationProject)) {
    throw "Finvia.IntegrationTests.csproj was not found at '$integrationProject'."
}

if (-not (Test-Path -LiteralPath $PsqlPath)) {
    throw "psql was not found at '$PsqlPath'."
}

$protected = @('finvia_test', 'finvia_restore_check', 'postgres', 'template0', 'template1')
if ($protected -contains $Database.ToLowerInvariant() -or $Database -ne 'finvia_disposable_m1') {
    throw "Refusing target database '$Database'. This script targets only 'finvia_disposable_m1'."
}

# Every inherited credential, connection override and disposable setting is captured here and then removed
# before any child process starts, so the test host can never see an unrelated credential.
$previousSensitiveEnvironment = Get-FinviaSensitiveEnvironment -Target 'Process'
$null = Clear-FinviaInheritedCredentialEnvironment -Target 'Process'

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
        [Parameter(Mandatory)][System.Security.SecureString]$Password,
        [Parameter(Mandatory)][string]$DatabaseName
    )

    $builder = New-Object System.Data.Common.DbConnectionStringBuilder
    $builder['Host'] = '127.0.0.1'
    $builder['Port'] = 5432
    $builder['Database'] = $DatabaseName
    $builder['Username'] = $User
    $builder['Password'] = ConvertFrom-SecureStringToPlain -Secret $Password
    return $builder.ConnectionString
}

function Invoke-DisposablePsql {
    <#
    .SYNOPSIS
        Runs one psql statement set as a sanitised child process.

    .DESCRIPTION
        psql is the only process that needs the owner password, so it is the only process that receives it, in
        an explicit environment that carries nothing else the caller exported. PGPASSWORD is never assigned in
        this workflow's own process, so an interrupted run cannot leave it behind for a later child.
    #>
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$Sql,
        [Parameter(Mandatory)][System.Security.SecureString]$Password
    )

    return Invoke-FinviaSanitizedChildProcess `
        -FilePath $PsqlPath `
        -Arguments (ConvertTo-FinviaArgumentString -Arguments @(
            '-X', '-q', '-t', '-A', '-w', '-h', '127.0.0.1', '-p', '5432', '-U', 'finvia_owner',
            '-d', $Database, '-v', 'ON_ERROR_STOP=1')) `
        -ChildEnvironment (New-FinviaSanitizedChildEnvironment -Additions @{
            PGPASSWORD = (ConvertFrom-SecureStringToPlain -Secret $Password) }) `
        -StandardInput $Sql `
        -WorkingDirectory $repoRoot
}

function New-DisposableChildEnvironment {
    <#
    .SYNOPSIS
        Builds the exact child environment that may activate the destructive disposable branch.

    .DESCRIPTION
        The environment carries the validated disposable connection string and the authorization token and
        nothing else: every inherited administrator, owner, runtime, PGPASSWORD or libpq override has
        already been removed and is not re-added here. Both inputs are validated before the dictionary is
        built, so a caller cannot activate the branch with an unrelated database or an unapproved token.
    #>
    param(
        [Parameter(Mandatory)][string]$DisposableConnectionString,
        [Parameter(Mandatory)][string]$AuthorizationToken
    )

    if ($AuthorizationToken -cne $disposableAuthorizationPhrase) {
        throw 'Refusing to build the disposable test-host environment without the explicit disposable authorization token.'
    }

    if ($DisposableConnectionString -notmatch '(^|;)Database=finvia_disposable_m1(;|$)') {
        throw 'Refusing to build the disposable test-host environment for a connection string that does not name Database=finvia_disposable_m1.'
    }

    return New-FinviaSanitizedChildEnvironment -Additions @{
        FINVIA_POSTGRES_DISPOSABLE            = $DisposableConnectionString
        FINVIA_POSTGRES_DISPOSABLE_AUTHORIZED = $AuthorizationToken
    }
}

function Assert-DisposableEvidence {
    param(
        [Parameter(Mandatory)][string]$TrxPath,
        [Parameter(Mandatory)][string]$ConsoleLogPath,
        [Parameter(Mandatory)][string[]]$AppliedMigrations
    )

    if (-not (Test-Path -LiteralPath $TrxPath)) {
        throw "Missing TRX evidence at '$TrxPath'."
    }

    [xml]$trx = Get-Content -LiteralPath $TrxPath -Raw
    $ns = New-Object System.Xml.XmlNamespaceManager($trx.NameTable)
    $ns.AddNamespace('trx', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')

    $summaryNode = $trx.SelectSingleNode('/trx:TestRun/trx:ResultSummary', $ns)
    $counters = $trx.SelectSingleNode('/trx:TestRun/trx:ResultSummary/trx:Counters', $ns)
    if ($null -eq $summaryNode -or $null -eq $counters) {
        throw "Incomplete TRX at '$TrxPath': missing ResultSummary or Counters."
    }

    if ($summaryNode.GetAttribute('outcome') -ne 'Completed' -or [int]$counters.GetAttribute('passed') -ne 1 -or [int]$counters.GetAttribute('failed') -ne 0 -or [int]$counters.GetAttribute('notExecuted') -ne 0) {
        throw "Unexpected TRX counters: outcome=$($summaryNode.GetAttribute('outcome')), passed=$($counters.GetAttribute('passed')), failed=$($counters.GetAttribute('failed')), notExecuted=$($counters.GetAttribute('notExecuted'))."
    }

    $results = @($trx.SelectNodes('/trx:TestRun/trx:Results/trx:UnitTestResult', $ns))
    $targetResult = $results | Where-Object {
        $_.GetAttribute('outcome') -eq 'Passed' -and $_.GetAttribute('testName') -like '*InitialCreate_rollback_drops_append_only_function_and_reapplication_succeeds*'
    } | Select-Object -First 1

    if ($null -eq $targetResult) {
        throw 'TRX is missing passed test identity InitialCreate_rollback_drops_append_only_function_and_reapplication_succeeds.'
    }

    $stdOut = ''
    $stdOutNode = $targetResult.SelectSingleNode('trx:Output/trx:StdOut', $ns)
    if ($null -ne $stdOutNode) {
        $stdOut = [string]$stdOutNode.InnerText
    }
    elseif (-not [string]::IsNullOrWhiteSpace($ConsoleLogPath) -and (Test-Path -LiteralPath $ConsoleLogPath)) {
        $stdOut = [string](Get-Content -LiteralPath $ConsoleLogPath -Raw)
    }

    $expectedMarker = 'LIVE_DISPOSABLE_ROLLBACK_EVIDENCE: db=finvia_disposable_m1, initial=5, rollback_to_0_app_tables=0, rollback_to_0_migrations=0, rollback_to_0_fn=0, rollback_to_0_triggers=0, reapplied=5'
    if ($stdOut -notlike "*$expectedMarker*") {
        throw "Missing or incomplete live rollback evidence marker (expected '$expectedMarker'); refusing SQL-inspection fallback as live verification."
    }

    $expectedMigrations = @(
        '20261130122056_InitialCreate',
        '20261130130343_AddAuditCheckpoint',
        '20261130134050_AddStatutoryParameterRangeChecks',
        '20261201131502_AddSessionFamilyId',
        '20261201134444_AddCommandIdempotencyRequestHash'
    )

    $actualMigrations = @($AppliedMigrations | ForEach-Object { $_.Trim() } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    if (($actualMigrations -join ',') -ne ($expectedMigrations -join ',')) {
        throw ("Applied migrations mismatch. Expected [{0}], found [{1}]." -f ($expectedMigrations -join ', '), ($actualMigrations -join ', '))
    }
}

try {
    Write-Host '=== Finvia Disposable PostgreSQL Rollback & Reapplication Test ===' -ForegroundColor Cyan
    Write-Host "Target:   127.0.0.1:5432/$Database (owner: finvia_owner)"
    Write-Host "Evidence: $evidenceDir"

    $ownerSecret = Read-Host -Prompt 'Password for PostgreSQL role finvia_owner' -AsSecureString
    if ($ownerSecret.Length -eq 0) {
        throw 'Password was empty.'
    }

    if (-not [string]::IsNullOrWhiteSpace($ValidateOnlyEvidenceDir)) {
        $resolvedEvidence = (Resolve-Path -LiteralPath $ValidateOnlyEvidenceDir).Path
        $trxPath = Join-Path $resolvedEvidence 'DisposableRollback.trx'
        $consoleLog = Join-Path $resolvedEvidence 'console.log'
        Write-Host "Validate-only mode (read-only): inspecting '$resolvedEvidence' and '$Database'." -ForegroundColor Yellow
    }
    else {
        # Verify server, database identity, owner, non-privileged role attributes, and empty public schema.
        $preflightSql = @"
DO `$preflight`$
DECLARE
    db_owner text;
    is_super boolean;
    is_createdb boolean;
    is_createrole boolean;
    is_bypassrls boolean;
    obj_count int;
BEGIN
    IF current_database() <> 'finvia_disposable_m1' THEN
        RAISE EXCEPTION 'Refusing: connected to %, expected finvia_disposable_m1', current_database();
    END IF;

    IF current_user <> 'finvia_owner' THEN
        RAISE EXCEPTION 'Refusing: connected as %, expected finvia_owner', current_user;
    END IF;

    SELECT pg_get_userbyid(datdba) INTO db_owner FROM pg_database WHERE datname = current_database();
    IF db_owner <> 'finvia_owner' THEN
        RAISE EXCEPTION 'Refusing: database owner is %, expected finvia_owner', db_owner;
    END IF;

    SELECT rolsuper, rolcreatedb, rolcreaterole, rolbypassrls
    INTO is_super, is_createdb, is_createrole, is_bypassrls
    FROM pg_roles WHERE rolname = 'finvia_owner';

    IF is_super OR is_createdb OR is_createrole OR is_bypassrls THEN
        RAISE EXCEPTION 'Refusing: finvia_owner holds elevated privileges';
    END IF;

    SELECT count(*) INTO obj_count
    FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p', 'v', 'm', 'f', 'S');
    IF obj_count > 0 THEN
        RAISE EXCEPTION 'Refusing: finvia_disposable_m1 is not empty (% relation(s) in schema public)', obj_count;
    END IF;

    SELECT count(*) INTO obj_count
    FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
    WHERE n.nspname = 'public';
    IF obj_count > 0 THEN
        RAISE EXCEPTION 'Refusing: finvia_disposable_m1 is not empty (% function(s) in schema public)', obj_count;
    END IF;
END
`$preflight`$;
"@

        $preflightResult = Invoke-DisposablePsql -Sql $preflightSql -Password $ownerSecret
        if ($preflightResult.ExitCode -ne 0) {
            throw ("Disposable preflight failed (exit {0}): {1}" -f $preflightResult.ExitCode, $preflightResult.StandardError)
        }

        Write-Host 'Preflight passed: finvia_disposable_m1 is empty and owned by finvia_owner.' -ForegroundColor Green

        $buildLog = Join-Path ([System.IO.Path]::GetTempPath()) ("finvia-disposable-build-{0}.log" -f [Guid]::NewGuid().ToString('N'))
        try {
            $buildResult = Invoke-FinviaSanitizedChildProcess `
                -FilePath 'dotnet' `
                -Arguments (ConvertTo-FinviaArgumentString -Arguments @(
                    'build', $integrationProject, '--configuration', $Configuration, '--no-restore',
                    '-m:1', '-p:UseSharedCompilation=false')) `
                -ChildEnvironment (New-FinviaSanitizedChildEnvironment) `
                -LogPath $buildLog `
                -WorkingDirectory $repoRoot

            if ($buildResult.ExitCode -ne 0) {
                throw ("dotnet build failed with exit code {0}: {1}" -f $buildResult.ExitCode, $buildResult.StandardError)
            }
        }
        finally {
            if (Test-Path -LiteralPath $buildLog) {
                Remove-Item -LiteralPath $buildLog -Force -ErrorAction SilentlyContinue
            }
        }

        New-Item -ItemType Directory -Path $evidenceDir -Force | Out-Null
        $trxPath = Join-Path $evidenceDir 'DisposableRollback.trx'
        $consoleLog = Join-Path $evidenceDir 'console.log'

        # The destructive branch is activated in this one child process only, through an explicit environment
        # that carries the validated disposable connection string, the authorization token and nothing else.
        $disposableEnvironment = New-DisposableChildEnvironment `
            -DisposableConnectionString (New-ConnectionString -User 'finvia_owner' -Password $ownerSecret -DatabaseName $Database) `
            -AuthorizationToken $disposableAuthorizationPhrase

        $testArguments = @(
            'test', $integrationProject,
            '--configuration', $Configuration,
            '--no-build', '--no-restore',
            '--filter', 'FullyQualifiedName~InitialCreate_rollback_drops_append_only_function_and_reapplication_succeeds',
            '--logger', 'trx;LogFileName=DisposableRollback.trx',
            '--results-directory', $evidenceDir
        )

        $testResult = Invoke-FinviaSanitizedChildProcess `
            -FilePath 'dotnet' `
            -Arguments (ConvertTo-FinviaArgumentString -Arguments $testArguments) `
            -ChildEnvironment $disposableEnvironment `
            -LogPath $consoleLog `
            -WorkingDirectory $repoRoot

        if ($testResult.ExitCode -ne 0) {
            throw "dotnet test failed with exit code $($testResult.ExitCode). See '$consoleLog'."
        }
    }

    # Verify post-reapplication migrations, tables, function, and enabled triggers on intended tables (read-only).
    $postVerifySql = @"
BEGIN READ ONLY;
DO `$verify`$
DECLARE
    mig_count int;
    tbl_count int;
    fn_owner text;
    trg_count int;
BEGIN
    IF current_database() <> 'finvia_disposable_m1' THEN
        RAISE EXCEPTION 'Post-test check failed: connected to %, expected finvia_disposable_m1', current_database();
    END IF;

    SELECT count(*) INTO mig_count FROM public."__EFMigrationsHistory";
    IF mig_count <> 5 THEN
        RAISE EXCEPTION 'Post-test check failed: expected 5 migrations, found %', mig_count;
    END IF;

    SELECT count(*) INTO tbl_count
    FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind = 'r' AND pg_get_userbyid(c.relowner) = 'finvia_owner';
    IF tbl_count <> 16 THEN
        RAISE EXCEPTION 'Post-test check failed: expected 16 tables owned by finvia_owner, found %', tbl_count;
    END IF;

    SELECT pg_get_userbyid(p.proowner) INTO fn_owner
    FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
    WHERE n.nspname = 'public' AND p.oid::regprocedure::text = 'plt_audit_event_append_only()';
    IF fn_owner IS DISTINCT FROM 'finvia_owner' THEN
        RAISE EXCEPTION 'Post-test check failed: plt_audit_event_append_only() owner is %', coalesce(fn_owner, '<missing>');
    END IF;

    SELECT count(*) INTO trg_count
    FROM pg_trigger t
    JOIN pg_class c ON c.oid = t.tgrelid
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public'
      AND NOT t.tgisinternal
      AND t.tgenabled = 'O'
      AND ((c.relname = 'plt_audit_event' AND t.tgname IN ('trg_plt_audit_event_no_update', 'trg_plt_audit_event_no_delete'))
        OR (c.relname = 'plt_audit_checkpoint' AND t.tgname IN ('trg_plt_audit_checkpoint_no_update', 'trg_plt_audit_checkpoint_no_delete')));
    IF trg_count <> 4 THEN
        RAISE EXCEPTION 'Post-test check failed: expected 4 enabled append-only triggers on intended tables, found %', trg_count;
    END IF;
END
`$verify`$;
SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId";
COMMIT;
"@

    $postResult = Invoke-DisposablePsql -Sql $postVerifySql -Password $ownerSecret
    if ($postResult.ExitCode -ne 0) {
        throw ("Post-reapplication verification failed (exit {0}): {1}" -f $postResult.ExitCode, $postResult.StandardError)
    }

    $postOut = @($postResult.StandardOutput -split "`r?`n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })

    Assert-DisposableEvidence -TrxPath $trxPath -ConsoleLogPath $consoleLog -AppliedMigrations $postOut
    if ([string]::IsNullOrWhiteSpace($ValidateOnlyEvidenceDir)) {
        Set-Content -LiteralPath (Join-Path $evidenceDir 'post-migrations.txt') -Value $postOut -Encoding UTF8
    }

    Write-Host ''
    Write-Host "Disposable rollback and reapplication passed. Evidence: $(Split-Path -Parent $trxPath)" -ForegroundColor Green
    Write-Host "Database '$Database' was preserved for inspection (not automatically dropped)."
    $exitCode = 0
}
catch {
    Write-Host ''
    Write-Host ("FAILED at line {0}: {1}" -f $_.InvocationInfo.ScriptLineNumber, $_.Exception.Message) -ForegroundColor Red
    if (-not [string]::IsNullOrWhiteSpace($_.ScriptStackTrace)) {
        Write-Host $_.ScriptStackTrace -ForegroundColor DarkRed
    }
    $exitCode = 1
}
finally {
    foreach ($pointer in $allocations) {
        if ($pointer -ne [IntPtr]::Zero) {
            [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
        }
    }

    $allocations.Clear()

    # Restored only now, after every child process has exited, so a restored credential can never reach a
    # later child. Nothing after this starts a process.
    Restore-FinviaSensitiveEnvironment -Snapshot $previousSensitiveEnvironment -Target 'Process'
}

exit $exitCode
