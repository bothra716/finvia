#requires -Version 5.1
<#
.SYNOPSIS
    Compares audit evidence for the three invalid chains on the M1 source and restored databases.
.NOTES
    Use the reviewed Release build of Finvia.Api. Keep writers quiescent on both databases
    during the diagnostic because SQL inspection and application verification use separate transactions.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = 'C:\Users\mukes\OneDrive\Desktop\finvia'
. (Join-Path $repo 'scripts\FinviaChildProcess.ps1')
$psql = 'C:\Program Files\PostgreSQL\18\bin\psql.exe'
$api = Join-Path $repo 'src\Finvia.Api\bin\Release\net10.0\Finvia.Api.dll'
$dotnet = (Get-Command dotnet.exe -CommandType Application | Select-Object -First 1).Source
foreach ($file in @($psql, $api)) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing $file" }
}

$expectedSystemIdentifier = '7674901020418522016'
$dbs = 'finvia_test', 'finvia_ag01_verify_m1_final_20261203'
$ids = '01M8S1Q89XHK8905YA821KSRMS', '01M8S20QX7FGBR4A2PGXJGHK2P', '01M8SC3G6EZRKNEQ9E2FAWNSTS'
$base = @{
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_NOLOGO = '1'
    DOTNET_ENVIRONMENT = 'Production'
    ASPNETCORE_ENVIRONMENT = 'Production'
    Logging__LogLevel__Default = 'Warning'
}
foreach ($name in @('SystemRoot', 'WINDIR', 'PATH', 'TEMP', 'TMP', 'USERPROFILE', 'LOCALAPPDATA', 'APPDATA', 'ProgramFiles')) {
    $value = [Environment]::GetEnvironmentVariable($name, 'Process')
    if ($value) { $base[$name] = $value }
}

function With-AuditPassword([string]$role, [scriptblock]$action) {
    $secret = Read-Host "Password for $role on 127.0.0.1:5432" -AsSecureString
    $ptr = [IntPtr]::Zero
    try {
        if ($null -eq $secret -or $secret.Length -eq 0) { throw 'Password required.' }
        $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
        & $action ([Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr))
    }
    finally {
        if ($ptr -ne [IntPtr]::Zero) { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
        if ($null -ne $secret) { $secret.Dispose() }
    }
}

$sql = @'
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL search_path = pg_catalog;
SET LOCAL row_security = off;
SET LOCAL TimeZone = 'UTC';
SET LOCAL client_encoding = 'UTF8';
SET LOCAL statement_timeout = '30s';
SET LOCAL lock_timeout = '5s';
SELECT COALESCE(current_database() = :'audit_db' AND current_user = 'postgres'
    AND session_user = current_user AND host(inet_server_addr()) = '127.0.0.1'
    AND inet_server_port() = 5432 AND current_setting('transaction_read_only') = 'on'
    AND (SELECT system_identifier::text FROM pg_control_system()) = :'expected_system_identifier'
    AND EXISTS (SELECT 1 FROM pg_roles WHERE rolname = current_user AND rolsuper), false) AS identity_ok
\gset
\if :identity_ok
SELECT system_identifier FROM pg_control_system();
WITH ids(id) AS (VALUES (:'id1'), (:'id2'), (:'id3'))
SELECT json_build_object(
    'companyId', i.id,
    'exists', EXISTS (SELECT 1 FROM public.plt_company c WHERE c.company_id = i.id),
    'events', COALESCE((
        SELECT json_agg(json_build_object('seq', e.seq, 'utc', e.occurred_at,
            'prevHash', e.prev_hash, 'entryHash', e.entry_hash,
            'rowSha256', encode(sha256(convert_to(row_to_json(e)::text, 'UTF8')), 'hex'),
            'forged99', e.seq = 99 AND e.module = 'PLT' AND e.entity_type = 'forged'
                AND e.entity_id = '1' AND e.operation = 'CREATE' AND e.field_delta_json = '{}'
                AND e.prev_hash = repeat('0', 64)
                AND e.after_hash = encode(sha256(convert_to('x', 'UTF8')), 'hex')
                AND e.entry_hash = encode(sha256(convert_to('forged', 'UTF8')), 'hex'))
            ORDER BY e.seq, e.event_id)
        FROM public.plt_audit_event e WHERE e.company_id = i.id), '[]'::json),
    'head', (
        SELECT json_build_object('seq', h.head_seq, 'hash', h.head_hash,
            'rowSha256', encode(sha256(convert_to(row_to_json(h)::text, 'UTF8')), 'hex'))
        FROM public.plt_audit_chain h WHERE h.company_id = i.id),
    'checkpoints', COALESCE((
        SELECT json_agg(json_build_object('seq', c.checkpoint_seq, 'count', c.entry_count, 'hash', c.chain_hash,
            'rowSha256', encode(sha256(convert_to(row_to_json(c)::text, 'UTF8')), 'hex'))
            ORDER BY c.checkpoint_seq, c.checkpoint_id)
        FROM public.plt_audit_checkpoint c WHERE c.company_id = i.id), '[]'::json))
FROM ids i ORDER BY i.id;
\endif
ROLLBACK;
'@

$rows = @{}
With-AuditPassword -Role 'postgres' -Action {
    param($password)
    $child = $base.Clone()
    try {
        $child['PGPASSWORD'] = $password
        $child['PGOPTIONS'] = '-c default_transaction_read_only=on'
        $child['PGCONNECT_TIMEOUT'] = '10'
        foreach ($db in $dbs) {
            $argv = @(
                '-X', '-w', '-q', '-A', '-t', '-h', '127.0.0.1', '-p', '5432', '-U', 'postgres',
                '-d', $db, '-v', 'ON_ERROR_STOP=1', '-v', "audit_db=$db", '-v', "id1=$($ids[0])",
                '-v', "id2=$($ids[1])", '-v', "id3=$($ids[2])",
                '-v', "expected_system_identifier=$expectedSystemIdentifier", '-f', '-'
            )
            $launch = @{
                FilePath = $psql
                Arguments = ConvertTo-FinviaArgumentString -Arguments $argv
                ChildEnvironment = $child
                StandardInput = $sql
                WorkingDirectory = $repo
            }
            try { $result = Invoke-FinviaSanitizedChildProcess @launch }
            catch { throw "Could not run the read-only SQL child on $db." }
            $lines = @($result.StandardOutput -split '\r?\n' | Where-Object { $_ })
            if ($result.ExitCode -ne 0 -or $lines.Count -ne 4 -or $lines[0] -cne $expectedSystemIdentifier) {
                throw "SQL diagnostic failed the read-only identity, pinned cluster, or output check on $db."
            }
            $rows[$db] = @{}
            foreach ($line in $lines[1..3]) {
                $row = ConvertFrom-Json -InputObject $line
                if ($ids -cnotcontains $row.companyId -or $rows[$db].ContainsKey($row.companyId)) {
                    throw "Unexpected or duplicate company evidence on $db."
                }
                $rows[$db][$row.companyId] = [pscustomobject]@{ Json = $line; Exists = $row.exists }
            }
        }
    }
    finally { $child.Clear() }
}

foreach ($id in $ids) {
    $source = $rows[$dbs[0]][$id].Json
    $restore = $rows[$dbs[1]][$id].Json
    '{0} {1}' -f $dbs[0], $source
    '{0} {1}' -f $dbs[1], $restore
    'AUDIT_ROWS_MATCH {0} {1}' -f $id, ($source -ceq $restore)
}

With-AuditPassword -Role 'finvia_app' -Action {
    param($password)
    $child = $base.Clone()
    $connection = New-Object System.Data.Common.DbConnectionStringBuilder
    try {
        $connection['Host'] = '127.0.0.1'
        $connection['Port'] = 5432
        $connection['Username'] = 'finvia_app'
        $connection['Password'] = $password
        $connection['Pooling'] = $false
        $connection['Options'] = '-c default_transaction_read_only=on'
        $connection['Timeout'] = 10
        $connection['Command Timeout'] = 30
        $child['Finvia__Provider'] = 'postgres'
        foreach ($db in $dbs) {
            $connection['Database'] = $db
            $child['Finvia__ConnectionString'] = $connection.ConnectionString
            foreach ($id in $ids) {
                if (-not $rows[$db][$id].Exists) {
                    "COMPANY_ABSENT $db $id"
                    continue
                }
                $argv = @('exec', $api, '--Finvia:MigrateOnly=false', '--verify-audit', '--company', $id, '--historical')
                $launch = @{
                    FilePath = $dotnet
                    Arguments = ConvertTo-FinviaArgumentString -Arguments $argv
                    ChildEnvironment = $child
                    WorkingDirectory = $repo
                }
                try { $result = Invoke-FinviaSanitizedChildProcess @launch }
                catch { throw "Could not run the read-only verifier on $db for $id." }
                $lines = $result.StandardOutput -split '\r?\n'
                $identity = @($lines | Where-Object { $_ -clike 'CONNECTION:*' })
                $strict = @($lines | Where-Object { $_ -clike 'STRICT:*' })
                $historical = @($lines | Where-Object { $_ -clike 'HISTORICAL_COMPAT:*' })
                if ($identity.Count -ne 1 -or $identity[0] -cne "CONNECTION: Database=$db, User=finvia_app, ReadOnly=on" -or
                    $strict.Count -ne 1 -or $strict[0] -cnotmatch '^STRICT: IsValid=(True|False), Entries=[0-9]+, FirstBrokenSeq=(none|-?[0-9]+)$' -or
                    $historical.Count -ne 1 -or
                    $historical[0] -cnotmatch '^HISTORICAL_COMPAT: IsValid=(True|False), Entries=[0-9]+, FirstBrokenSeq=(none|-?[0-9]+), LegacySubMicrosecondMatches=[0-9]+$') {
                    throw "Verifier identity or output check failed on $db for $id."
                }
                $expectedExit = if ($historical[0] -clike 'HISTORICAL_COMPAT: IsValid=True,*') { 0 } else { 1 }
                if ($result.ExitCode -ne $expectedExit) { throw "Unexpected verifier exit on $db for $id." }
                "$db $id $($strict[0])"
                "$db $id $($historical[0])"
            }
        }
    }
    finally {
        $child.Clear()
        $connection.Clear()
    }
}
