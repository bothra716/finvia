#requires -Version 5.1
<#
.SYNOPSIS
    Verifies every company's audit chain on the final M1 PostgreSQL restore.
.NOTES
    Use the reviewed Release build of Finvia.Api and keep writers quiescent during the sweep.
    The postgres role enumerates the companies. The finvia_app role verifies each chain.
    Both operations use read-only transactions and separate credential environments.
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$target = 'finvia_ag01_verify_m1_final_20261203'
$serverAddress = '127.0.0.1'
$serverPort = 5432
$repoRoot = Split-Path -Parent $PSScriptRoot

function Invoke-WithAuditPassword {
    param([string]$Role, [scriptblock]$Action)

    $secret = Read-Host "Password for $Role on $target" -AsSecureString
    $pointer = [IntPtr]::Zero
    try {
        if ($null -eq $secret -or $secret.Length -eq 0) {
            throw 'A password is required for the audit connection.'
        }
        $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
        & $Action ([Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer))
    }
    finally {
        if ($pointer -ne [IntPtr]::Zero) {
            [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
        }
        if ($null -ne $secret) { $secret.Dispose() }
    }
}

$phase = 'local prerequisites'
$companyIds = @()
$inventoryVerified = $false
$workflowErrors = 0
$results = [System.Collections.Generic.List[object]]::new()

try {
    . (Join-Path $PSScriptRoot 'FinviaChildProcess.ps1')

    $psql = 'C:\Program Files\PostgreSQL\18\bin\psql.exe'
    $api = Join-Path $repoRoot 'src\Finvia.Api\bin\Release\net10.0\Finvia.Api.dll'
    foreach ($requiredFile in @($psql, $api)) {
        if (-not (Test-Path -LiteralPath $requiredFile -PathType Leaf)) {
            Write-Warning "Required file missing at '$requiredFile'."
            throw 'Audit prerequisites are incomplete.'
        }
    }
    $dotnet = (Get-Command dotnet.exe -CommandType Application | Select-Object -First 1).Source

    $baseEnvironment = @{
        DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        DOTNET_NOLOGO              = '1'
        DOTNET_ENVIRONMENT         = 'Production'
        ASPNETCORE_ENVIRONMENT     = 'Production'
    }
    foreach ($name in @('SystemRoot', 'WINDIR', 'PATH', 'TEMP', 'TMP', 'USERPROFILE', 'LOCALAPPDATA', 'APPDATA', 'ProgramFiles')) {
        $value = [Environment]::GetEnvironmentVariable($name, 'Process')
        if ($value) { $baseEnvironment[$name] = $value }
    }

    $phase = 'company enumeration'
    $sql = @'
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL search_path = pg_catalog;
SET LOCAL row_security = off;
SELECT concat_ws('|', current_database(), current_user, host(inet_server_addr()),
    inet_server_port(), current_setting('transaction_read_only'),
    CASE WHEN (SELECT rolsuper FROM pg_catalog.pg_roles WHERE rolname = current_user)
         THEN 'superuser' ELSE 'denied' END);
SELECT count(*) FROM public.plt_company;
SELECT company_id FROM public.plt_company ORDER BY company_id;
ROLLBACK;
'@

    $inventory = Invoke-WithAuditPassword -Role 'postgres' -Action {
        param($password)

        $childEnvironment = $baseEnvironment.Clone()
        try {
            $childEnvironment['PGPASSWORD'] = $password
            $argumentList = @(
                '-X', '-w', '-q', '-A', '-t', '-h', $serverAddress, '-p', [string]$serverPort,
                '-U', 'postgres', '-d', $target, '-v', 'ON_ERROR_STOP=1', '-f', '-'
            )
            Invoke-FinviaSanitizedChildProcess -FilePath $psql `
                -Arguments (ConvertTo-FinviaArgumentString -Arguments $argumentList) `
                -ChildEnvironment $childEnvironment -StandardInput $sql -WorkingDirectory $repoRoot
        }
        finally {
            $childEnvironment.Clear()
        }
    }

    $lines = @($inventory.StandardOutput -split '\r?\n' | Where-Object { $_ -ne '' })
    $expectedIdentity = "$target|postgres|$serverAddress|$serverPort|on|superuser"
    if ($inventory.ExitCode -ne 0 -or $lines.Count -lt 3 -or
        $lines[0] -cne $expectedIdentity -or $lines[1] -cnotmatch '\A[1-9][0-9]*\z') {
        throw 'Company enumeration failed the endpoint, database, role, or read-only check.'
    }

    $companyIds = @($lines | Select-Object -Skip 2)
    if ([long]$lines[1] -ne $companyIds.Count -or
        @($companyIds | Sort-Object -Unique).Count -ne $companyIds.Count -or
        @($companyIds | Where-Object { $_ -cnotmatch '\A[0-7][0-9A-HJKMNP-TV-Z]{25}\z' }).Count -ne 0) {
        throw 'The company inventory is incomplete, duplicated, or malformed.'
    }
    $inventoryVerified = $true

    $phase = 'company audit verification'
    Invoke-WithAuditPassword -Role 'finvia_app' -Action {
        param($password)

        $connection = New-Object System.Data.Common.DbConnectionStringBuilder
        $childEnvironment = $baseEnvironment.Clone()
        try {
            $connection['Host'] = $serverAddress
            $connection['Port'] = $serverPort
            $connection['Database'] = $target
            $connection['Username'] = 'finvia_app'
            $connection['Password'] = $password
            $connection['Pooling'] = $false
            # Put the connection in read-only mode before the CLI enters company scope.
            $connection['Options'] = '-c default_transaction_read_only=on'
            $childEnvironment['Finvia__Provider'] = 'postgres'
            $childEnvironment['Finvia__MigrateOnly'] = 'false'
            $childEnvironment['Finvia__ConnectionString'] = $connection.ConnectionString

            $expectedConnection = "CONNECTION: Database=$target, User=finvia_app, ReadOnly=on"
            foreach ($companyId in $companyIds) {
                $identityVerified = $false
                $outcome = 'EXECUTION_ERROR'
                try {
                    $argumentList = @('exec', $api, '--Finvia:MigrateOnly=false', '--verify-audit', '--company', $companyId)
                    $audit = Invoke-FinviaSanitizedChildProcess -FilePath $dotnet `
                        -Arguments (ConvertTo-FinviaArgumentString -Arguments $argumentList) `
                        -ChildEnvironment $childEnvironment -WorkingDirectory $repoRoot
                    $outputLines = @($audit.StandardOutput -split '\r?\n')
                    $identity = @($outputLines | Where-Object { $_ -clike 'CONNECTION:*' })
                    $identityVerified = $identity.Count -eq 1 -and $identity[0] -ceq $expectedConnection
                    $strict = @($outputLines | Where-Object { $_ -clike 'STRICT:*' })
                    if ($identityVerified -and $strict.Count -eq 1) {
                        if ($audit.ExitCode -eq 0 -and
                            $strict[0] -cmatch '\ASTRICT: IsValid=True, Entries=[0-9]+, FirstBrokenSeq=none\z') {
                            $outcome = 'VERIFIED'
                        }
                        elseif ($audit.ExitCode -eq 1 -and
                            $strict[0] -cmatch '\ASTRICT: IsValid=False, Entries=[0-9]+, FirstBrokenSeq=(none|[0-9]+)\z') {
                            $outcome = 'INVALID'
                        }
                    }
                }
                catch {
                    # Report the failure with the company ID, without forwarding child diagnostics.
                    $outcome = 'EXECUTION_ERROR'
                }

                $results.Add([pscustomobject]@{ CompanyId = $companyId; Outcome = $outcome })
                if (-not $identityVerified) {
                    Write-Warning "Required read-only connection identity could not be established for company '$companyId'."
                    break
                }
            }
        }
        finally {
            $childEnvironment.Clear()
            $connection.Clear()
        }
    }
}
catch {
    # Keep credential-bearing process details out of the report.
    $workflowErrors = 1
    Write-Warning "The audit stopped during $phase."
}

foreach ($result in $results) {
    Write-Output ("AUDIT_COMPANY {0} {1}" -f $result.CompanyId, $result.Outcome)
}

$totalCompanies = if ($inventoryVerified) { $companyIds.Count } else { 'unknown' }
$skippedCompanies = if ($inventoryVerified) { $companyIds.Count - $results.Count } else { 'unknown' }
$validChains = @($results | Where-Object Outcome -ceq 'VERIFIED').Count
$invalidChains = @($results | Where-Object Outcome -ceq 'INVALID').Count
$executionErrors = $workflowErrors + @($results | Where-Object Outcome -ceq 'EXECUTION_ERROR').Count
Write-Output ("AUDIT_CONTINUITY_SUMMARY target={0} TotalCompanies={1} ValidChains={2} InvalidChains={3} ExecutionErrors={4} SkippedCompanies={5}" -f
    $target, $totalCompanies, $validChains, $invalidChains, $executionErrors, $skippedCompanies)

if (-not $inventoryVerified -or $validChains -ne $companyIds.Count -or
    $invalidChains -ne 0 -or $executionErrors -ne 0 -or $skippedCompanies -ne 0) {
    throw 'Audit continuity did not pass for every company.'
}

Write-Output "AUDIT_CONTINUITY_VERIFIED $target companies=$totalCompanies"
