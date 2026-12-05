#requires -Version 5.1
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path (Split-Path -Parent $PSScriptRoot) 'scripts/FinviaPostgresM1Isolation.ps1')
. (Join-Path $PSScriptRoot 'FinviaPostgresM1RecoveryChecks.ps1')

function Assert-KernelRefusal {
    param([scriptblock]$Action, [string]$Message)
    try { $null = & $Action }
    catch {
        if ($_.Exception.Message -clike $Message) { return }
        throw
    }
    throw "Expected refusal '$Message'."
}

$run = '67daca75b534463ea04c5910fd0f8b19'
$database = "finvia_m1_kernel_$run"
$identity = '7674901020418522017'
$sql = Get-FinviaM1IdentitySql -SystemIdentifier $identity -Database $database -KernelRunId $run
if ($sql -cnotlike "*pg_catalog.pg_control_system()*= '$identity'*inet_server_port() = 55434*" -or
    $sql -cnotlike "*current_database() = '$database'*" -or $sql -cnotlike '*\gset') {
    throw 'The kernel admin SQL must attest the live control identifier and exact endpoint in the operation session.'
}
Assert-KernelRefusal { Confirm-FinviaM1KernelApproval 'I_APPROVE_M1_RECOVERY_ON_NEW_55433_CLUSTER' } '*explicit approval*'
Assert-KernelRefusal { Get-FinviaM1IdentitySql -SystemIdentifier $identity -Database 'finvia_test' -KernelRunId $run } '*disposable run ID and database*'
Assert-KernelRefusal { Get-FinviaM1IdentitySql -SystemIdentifier '7674901020418522016' -Database $database -KernelRunId $run } '*non-protected*'
Assert-KernelRefusal { Get-FinviaM1IdentitySql -SystemIdentifier $identity -Database $database } '*reserved M1 databases*'
if ((Get-FinviaM1IdentitySql $identity 'finvia_m1_acceptance_source') -cnotlike '*inet_server_port() = 55433*') {
    throw 'The recovery identity guard must retain its own port.'
}
$reference = "finvia_m1_kernel_reference_$run"
$referenceGuard = Get-FinviaM1IdentitySql -SystemIdentifier $identity -Database $reference -KernelRunId $run
if ($referenceGuard -cnotlike "*pg_catalog.pg_control_system()*current_database() = '$reference'*inet_server_port() = 55434*") {
    throw 'The reference schema must use the same attested disposable cluster.'
}
Assert-KernelRefusal { Get-FinviaM1IdentitySql -SystemIdentifier $identity -Database $reference } '*reserved M1 databases*'
Assert-KernelRefusal { Get-FinviaM1IdentitySql -SystemIdentifier $identity -Database $reference -KernelRunId ('1' * 32) } '*disposable run ID and database*'

$testNames = @(
    'PostgreSql_denied_mutation_records_one_audit_event_and_no_business_effects',
    'PostgreSql_application_filter_and_write_guard_isolate_two_existing_companies',
    'PostgreSql_runtime_sql_cannot_read_update_or_insert_across_existing_companies',
    'PostgreSql_resolves_active_parameters_by_transaction_date_without_fallback',
    'PostgreSql_audit_insert_failure_rolls_back_the_entire_mutating_command'
)
$rows = @($testNames | ForEach-Object {
    '<UnitTestResult outcome="Passed" testName="Finvia.IntegrationTests.M1KernelVerificationTests.' + $_ + '" />'
}) -join ''
$report = '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>' + $rows +
    '</Results><ResultSummary><Counters total="5" executed="5" passed="5" failed="0" error="0" notExecuted="0" /></ResultSummary></TestRun>'
Assert-FinviaM1KernelResults ([xml]$report)
Assert-KernelRefusal { Assert-FinviaM1KernelResults ([xml]($report.Replace('outcome="Passed"', 'outcome="NotExecuted"'))) } '*five expected*'
Assert-KernelRefusal { Assert-FinviaM1KernelResults ([xml]($report.Replace($testNames[0], $testNames[1]))) } '*five expected*'
Assert-KernelRefusal { Assert-FinviaM1KernelResults ([xml]($report.Replace('executed="5"', 'executed="4"'))) } '*five expected*'

$here = $PSScriptRoot
$admission = [IO.File]::ReadAllText((Join-Path $here 'FinviaPostgresM1KernelAdmission.sql'))
$launcher = [IO.File]::ReadAllText((Join-Path $here 'Test-FinviaPostgresM1Recovery.ps1')).Replace("`r`n", "`n")
$restriction = @'
    $controlAcl = if ($kernel) { 'REVOKE EXECUTE ON FUNCTION pg_catalog.pg_control_system() FROM PUBLIC;' }
'@
$grantOrder = @'
    $grants = @"
BEGIN;
$controlAcl
SET LOCAL ROLE finvia_owner;
'@
if (-not $launcher.Contains($restriction.TrimEnd()) -or -not $launcher.Contains($grantOrder.Replace("`r`n", "`n").TrimEnd()) -or
    $admission -cnotlike "*WHEN has_function_privilege(runtime_oid, 'pg_catalog.pg_control_system()', 'EXECUTE')*THEN 'runtime_control_system_execute'*") {
    throw 'Kernel provisioning must revoke PUBLIC execute as postgres and verify effective runtime denial at admission.'
}

$diagnosticChecks = @([regex]::Matches($admission, "THEN '(?<check>[a-z_]+)'") |
    ForEach-Object { $_.Groups['check'].Value })
if ($diagnosticChecks.Count -lt 12) { throw 'Missing separate diagnostics for the kernel admission preconditions.' }
foreach ($check in $diagnosticChecks) {
    $stderr = "psql:<stdin>:39: ERROR:  M1 kernel admission precondition failed [$check]" +
        [Environment]::NewLine + 'DETAIL: synthetic credential-shaped text that must stay private'
    if ((Get-FinviaM1KernelAdmissionDiagnostic $stderr) -cne "M1 kernel admission precondition failed [$check].") {
        throw "Admission diagnostic did not safely report '$check'."
    }
}
foreach ($stderr in @(
    'psql:<stdin>:39: ERROR:  M1 kernel admission precondition failed [unrecognised_detail]',
    'psql:<stdin>:39: ERROR:  M1 kernel admission precondition failed [database_owner] synthetic unexpected detail',
    'psql: error: synthetic authentication failure detail'
)) {
    if ((Get-FinviaM1KernelAdmissionDiagnostic $stderr) -cne 'See the PostgreSQL server log in the disposable run directory.') {
        throw 'Admission diagnostic forwarded unrecognised process output.'
    }
}
Write-Output "POSTGRES_M1_KERNEL_ADMISSION_OFFLINE_PASSED: Diagnostics=$($diagnosticChecks.Count)"

$inventory = '{"columns":[["t",1,"id","integer",true,null],["t",2,"note","text",false,"''''::text"]],' +
    '"constraints":[["t","pk","PRIMARY KEY (id)"],["t","ck","CHECK ((id > 0))"]],' +
    '"indexes":[["t","pk","CREATE UNIQUE INDEX pk ON public.t USING btree (id)"]]}'
$expected = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($inventory))
$catalog = [IO.File]::ReadAllText((Join-Path (Split-Path -Parent $here) 'scripts/FinviaPostgresM1Catalog.sql'))
$bound = Complete-FinviaM1KernelAdmissionSql $admission $catalog $expected $expected
$digest = [Security.Cryptography.SHA256]::Create()
try {
    $expectedHash = [BitConverter]::ToString($digest.ComputeHash([Text.Encoding]::UTF8.GetBytes($inventory))).
        Replace('-', '').ToLowerInvariant()
}
finally { $digest.Dispose() }
if ($bound -cnotlike "*IF pg_catalog.encode(pg_catalog.sha256*IS DISTINCT FROM '$expectedHash'*GRANT CONNECT ON DATABASE*" -or
    $bound -cnotlike '*BEGIN ISOLATION LEVEL REPEATABLE READ;*IF pg_catalog.encode*' -or -not $bound.Contains($catalog)) {
    throw 'The preliminary schema comparison must be rechecked inside the admission transaction before CONNECT.'
}

$drift = [ordered]@{
    'unexpected index' = $inventory.Replace('btree (id)"]]', 'btree (id)"],["t","extra","CREATE INDEX extra ON public.t USING btree (note)"]]')
    'missing index' = $inventory.Replace('[["t","pk","CREATE UNIQUE INDEX pk ON public.t USING btree (id)"]]', '[]')
    'index definition' = $inventory.Replace('btree (id)', 'btree (id DESC) WHERE (id > 5)')
    'column type' = $inventory.Replace('"integer"', '"bigint"')
    'column nullability' = $inventory.Replace('"text",false', '"text",true')
    'column default' = $inventory.Replace("''::text", "'changed'::text")
    'missing column' = $inventory.Replace(',["t",2,"note","text",false,"''''::text"]', '')
    'missing constraint' = $inventory.Replace(',["t","ck","CHECK ((id > 0))"]', '')
    'constraint definition' = $inventory.Replace('CHECK ((id > 0))', 'CHECK ((id >= 0))')
}
foreach ($case in $drift.GetEnumerator()) {
    if ($case.Value -ceq $inventory) { throw "Drift fixture '$($case.Key)' did not modify the inventory." }
    $actual = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($case.Value))
    Assert-KernelRefusal { Complete-FinviaM1KernelAdmissionSql $admission $catalog $expected $actual } '*schema differs*'
}
Assert-KernelRefusal { Complete-FinviaM1KernelAdmissionSql $admission $catalog '' '' } '*schema inventory*'
Assert-KernelRefusal { Complete-FinviaM1KernelAdmissionSql 'SELECT 1;' $catalog $expected $expected } '*schema guard*'
Write-Output "POSTGRES_M1_KERNEL_SCHEMA_OFFLINE_PASSED: DriftCases=$($drift.Count)"

Write-Output 'POSTGRES_M1_KERNEL_OFFLINE_TESTS_PASSED'
