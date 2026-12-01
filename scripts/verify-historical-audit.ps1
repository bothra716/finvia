#requires -Version 5.1
<#
.SYNOPSIS
    Read-only historical audit chain verification against localhost:5432/finvia_restore_check.

.DESCRIPTION
    Connects ONLY to 127.0.0.1:5432/finvia_restore_check, prefers the existing non-superuser
    finvia_test role, enforces read-only transactions, validates all 112 unique company ULIDs,
    reconciles total verified audit entries against 47, and runs Finvia.Api --verify-audit
    --historical for every company.

    Reports strict-valid, historical-compatible, invalid, and execution-error counts separately
    and preserves full logs under artifacts/audit-verification/<UTC run stamp>/.

    Never modifies historical records, hashes, chains, or schema.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [string]$Role = 'finvia_test',

    [string]$CompanyIdsFile = '',

    [int]$ExpectedCompanyCount = 112,

    [int]$ExpectedAuditEntries = 47,

    [string]$PsqlPath = 'C:\Program Files\PostgreSQL\18\bin\psql.exe'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$apiProject = Join-Path $repoRoot 'src/Finvia.Api/Finvia.Api.csproj'
$apiDll = Join-Path $repoRoot "src/Finvia.Api/bin/$Configuration/net10.0/Finvia.Api.dll"
$runStamp = (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ', [System.Globalization.CultureInfo]::InvariantCulture)
$evidenceDir = Join-Path $repoRoot "artifacts/audit-verification/$runStamp"

if (-not (Test-Path -LiteralPath $apiProject)) {
    throw "Finvia.Api.csproj was not found at '$apiProject'."
}

if (-not (Test-Path -LiteralPath $PsqlPath)) {
    throw "psql was not found at '$PsqlPath'."
}

if ($Role -eq 'postgres') {
    throw "Refusing superuser role 'postgres'. Use the existing non-superuser role 'finvia_test'."
}

$previousPgPassword = [Environment]::GetEnvironmentVariable('PGPASSWORD', 'Process')
$previousProvider = [Environment]::GetEnvironmentVariable('Finvia__Provider', 'Process')
$previousConnStr = [Environment]::GetEnvironmentVariable('Finvia__ConnectionString', 'Process')

$allocations = New-Object System.Collections.Generic.List[IntPtr]
$stderrFile = Join-Path ([System.IO.Path]::GetTempPath()) ("finvia-audit-psql-{0}.err" -f [Guid]::NewGuid().ToString('N'))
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

    $builder = New-Object System.Data.Common.DbConnectionStringBuilder
    $builder['Host'] = '127.0.0.1'
    $builder['Port'] = 5432
    $builder['Database'] = 'finvia_restore_check'
    $builder['Username'] = $User
    $builder['Password'] = ConvertFrom-SecureStringToPlain -Secret $Password
    return $builder.ConnectionString
}

function Import-ValidatedCompanyIds {
    param(
        [Parameter(Mandatory)][string[]]$RawLines,
        [Parameter(Mandatory)][int]$ExpectedCount
    )

    $cleaned = @()
    $lineNumber = 0
    foreach ($line in $RawLines) {
        $lineNumber++
        $trimmed = $line.Trim()
        if ([string]::IsNullOrWhiteSpace($trimmed)) {
            continue
        }

        if ($trimmed -notmatch '^[0-9A-HJKMNP-TV-Z]{26}$') {
            throw "Malformed company ULID at line ${lineNumber}: '$trimmed'."
        }

        $cleaned += $trimmed
    }

    if ($cleaned.Count -eq 0) {
        throw 'Company ID list is empty.'
    }

    $unique = @($cleaned | Select-Object -Unique)
    if ($unique.Count -ne $cleaned.Count) {
        throw "Duplicate company ULID(s) detected (total=$($cleaned.Count), unique=$($unique.Count))."
    }

    if ($unique.Count -ne $ExpectedCount) {
        throw "Expected exactly $ExpectedCount unique company ULID(s), found $($unique.Count)."
    }

    return $unique
}

function Get-AuditReconciliationReport {
    param(
        [Parameter(Mandatory)][int]$TotalCompanies,
        [Parameter(Mandatory)][int]$StrictValid,
        [Parameter(Mandatory)][int]$HistoricalCompatible,
        [Parameter(Mandatory)][int]$Invalid,
        [Parameter(Mandatory)][int]$ExecutionErrors,
        [Parameter(Mandatory)][int]$TotalVerifiedValidEntries,
        [Parameter(Mandatory)][int]$TotalInvalidEntries,
        [Parameter(Mandatory)][int]$ExpectedAuditEntries
    )

    $totalObservedEntries = $TotalVerifiedValidEntries + $TotalInvalidEntries
    $entriesMatch = ($totalObservedEntries -eq $ExpectedAuditEntries)
    $passed = ($Invalid -eq 0 -and $ExecutionErrors -eq 0 -and $entriesMatch)

    return [pscustomobject]@{
        ExitCode = if ($passed) { 0 } else { 1 }
        Lines = @(
            "TotalCompanies=$TotalCompanies",
            "StrictValid=$StrictValid",
            "HistoricalCompatible=$HistoricalCompatible",
            "Invalid=$Invalid",
            "ExecutionErrors=$ExecutionErrors",
            "TotalVerifiedValidEntries=$TotalVerifiedValidEntries",
            "TotalInvalidEntries=$TotalInvalidEntries",
            "TotalObservedEntries=$totalObservedEntries",
            "ExpectedAuditEntries=$ExpectedAuditEntries",
            "EntryCountReconciled=$entriesMatch"
        )
    }
}

try {
    Write-Host '=== Finvia Read-Only Historical Audit Verification ===' -ForegroundColor Cyan
    Write-Host "Target:   127.0.0.1:5432/finvia_restore_check (role: $Role)"
    Write-Host "Evidence: $evidenceDir"

    $secret = Read-Host -Prompt "Password for PostgreSQL role $Role on finvia_restore_check" -AsSecureString
    if ($secret.Length -eq 0) {
        throw 'Password was empty.'
    }

    $env:PGPASSWORD = ConvertFrom-SecureStringToPlain -Secret $secret

    $identitySql = "BEGIN READ ONLY; SELECT current_database() || '|' || current_user || '|' || rolsuper::text || '|' || rolbypassrls::text FROM pg_roles WHERE rolname = current_user; COMMIT;"
    $identityOut = $identitySql | & $PsqlPath -X -q -t -A -w -h 127.0.0.1 -p 5432 -U $Role -d finvia_restore_check -v ON_ERROR_STOP=1 2> $stderrFile
    if ($LASTEXITCODE -ne 0) {
        $diag = if (Test-Path -LiteralPath $stderrFile) { Get-Content -LiteralPath $stderrFile -Raw } else { '' }
        throw ("Database identity check failed (exit {0}): {1}" -f $LASTEXITCODE, $diag)
    }

    $idRow = @($identityOut | Where-Object { $_ -match '\|' }) | Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($idRow)) {
        throw 'Identity check returned no row.'
    }

    $fields = $idRow -split '\|'
    if ($fields.Count -ne 4) {
        throw "Identity check returned $($fields.Count) fields instead of 4."
    }

    if ($fields[0] -ne 'finvia_restore_check') {
        throw "Connected to '$($fields[0])', expected 'finvia_restore_check'. Refusing to run."
    }

    if ($fields[1] -ne $Role) {
        throw "Connected as '$($fields[1])', expected '$Role'. Refusing to run."
    }

    if ($fields[2] -ne 'false') {
        throw "Role '$Role' is SUPERUSER. Refusing superuser execution."
    }

    $rawCompanyLines = @()
    if (-not [string]::IsNullOrWhiteSpace($CompanyIdsFile)) {
        if (-not (Test-Path -LiteralPath $CompanyIdsFile)) {
            throw "CompanyIdsFile not found at '$CompanyIdsFile'."
        }

        $rawCompanyLines = @(Get-Content -LiteralPath $CompanyIdsFile)
    }
    else {
        $listSql = "BEGIN READ ONLY; SELECT company_id FROM public.plt_company ORDER BY company_id; COMMIT;"
        $listOut = $listSql | & $PsqlPath -X -q -t -A -w -h 127.0.0.1 -p 5432 -U $Role -d finvia_restore_check -v ON_ERROR_STOP=1 2> $stderrFile
        if ($LASTEXITCODE -ne 0) {
            $diag = if (Test-Path -LiteralPath $stderrFile) { Get-Content -LiteralPath $stderrFile -Raw } else { '' }
            throw ("Company enumeration failed (exit {0}): {1}" -f $LASTEXITCODE, $diag)
        }

        $rawCompanyLines = @($listOut)
        if (@($rawCompanyLines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count -eq 0) {
            $estSql = "BEGIN READ ONLY; SELECT coalesce(n_live_tup, 0) FROM pg_stat_user_tables WHERE schemaname = 'public' AND relname = 'plt_company'; COMMIT;"
            $estOut = ($estSql | & $PsqlPath -X -q -t -A -w -h 127.0.0.1 -p 5432 -U $Role -d finvia_restore_check -v ON_ERROR_STOP=1 2> $stderrFile) | Select-Object -First 1
            if ($LASTEXITCODE -ne 0) {
                throw "Failed to inspect pg_stat_user_tables (exit $LASTEXITCODE)."
            }

            if ([int]$estOut -gt 0 -and $fields[3] -eq 'false') {
                throw ("Role '$Role' has rolbypassrls=false, so FORCE ROW LEVEL SECURITY returned 0 company_id rows from plt_company (estimated live rows: $estOut). Export all $ExpectedCompanyCount company IDs read-only and pass -CompanyIdsFile <path>.")
            }
        }
    }

    $companyIds = Import-ValidatedCompanyIds -RawLines $rawCompanyLines -ExpectedCount $ExpectedCompanyCount
    Write-Host ("Validated {0} unique company ULID(s)." -f $companyIds.Count) -ForegroundColor Green

    & dotnet build $apiProject --configuration $Configuration --no-restore -m:1 -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE."
    }

    if (-not (Test-Path -LiteralPath $apiDll)) {
        throw "Built API assembly not found at '$apiDll'."
    }

    New-Item -ItemType Directory -Path $evidenceDir -Force | Out-Null
    $summaryLog = Join-Path $evidenceDir 'summary.log'
    $detailsLog = Join-Path $evidenceDir 'details.log'

    $env:Finvia__Provider = 'postgres'
    $env:Finvia__ConnectionString = New-ConnectionString -User $Role -Password $secret

    $strictValid = 0
    $historicalCompat = 0
    $invalid = 0
    $executionErrors = 0
    $totalVerifiedValidEntries = 0
    $totalInvalidEntries = 0

    foreach ($cid in $companyIds) {
        $stdoutFile = Join-Path $evidenceDir ("verify-{0}.out" -f $cid)
        $procErrFile = Join-Path $evidenceDir ("verify-{0}.err" -f $cid)

        $proc = Start-Process -FilePath 'dotnet' `
            -ArgumentList "exec `"$apiDll`" --verify-audit --company $cid --historical" `
            -NoNewWindow -Wait -PassThru `
            -RedirectStandardOutput $stdoutFile `
            -RedirectStandardError $procErrFile

        $outText = if (Test-Path -LiteralPath $stdoutFile) { Get-Content -LiteralPath $stdoutFile -Raw } else { '' }
        $errText = if (Test-Path -LiteralPath $procErrFile) { Get-Content -LiteralPath $procErrFile -Raw } else { '' }
        Remove-Item -LiteralPath $stdoutFile, $procErrFile -Force -ErrorAction SilentlyContinue

        Add-Content -LiteralPath $detailsLog -Value ("[{0}] exit={1}`n{2}{3}" -f $cid, $proc.ExitCode, $outText, $errText)

        $connMatch = [regex]::Match($outText, 'CONNECTION:\s*Database=([^,]+),\s*User=([^,]+),\s*ReadOnly=([^\r\n]+)')
        $strictMatch = [regex]::Match($outText, 'STRICT:\s*IsValid=(True|False),\s*Entries=(\d+),\s*FirstBrokenSeq=([^\r\n]+)')
        $histMatch = [regex]::Match($outText, 'HISTORICAL_COMPAT:\s*IsValid=(True|False),\s*Entries=(\d+),\s*FirstBrokenSeq=([^,]+),\s*LegacySubMicrosecondMatches=(\d+)')

        if ($proc.ExitCode -notin @(0, 1) -or -not $connMatch.Success -or -not $strictMatch.Success -or -not $histMatch.Success) {
            $executionErrors++
            Add-Content -LiteralPath $summaryLog -Value ("{0}`tEXECUTION_ERROR`texit={1}" -f $cid, $proc.ExitCode)
            continue
        }

        if ($connMatch.Groups[1].Value -ne 'finvia_restore_check' -or $connMatch.Groups[2].Value -ne $Role -or $connMatch.Groups[3].Value -ne 'on') {
            $executionErrors++
            Add-Content -LiteralPath $summaryLog -Value ("{0}`tEXECUTION_ERROR`tconnection_mismatch" -f $cid)
            continue
        }

        $isStrictValid = $strictMatch.Groups[1].Value -eq 'True'
        $isHistValid = $histMatch.Groups[1].Value -eq 'True'
        $entries = [int]$histMatch.Groups[2].Value
        $legacyMatches = [int]$histMatch.Groups[4].Value

        # Enforce consistent CLI exit code vs parsed verification outcome.
        if (($proc.ExitCode -eq 0 -and -not $isHistValid) -or ($proc.ExitCode -eq 1 -and $isHistValid)) {
            $executionErrors++
            Add-Content -LiteralPath $summaryLog -Value ("{0}`tEXECUTION_ERROR`texit_result_mismatch" -f $cid)
            continue
        }

        if ($isStrictValid) {
            $strictValid++
            $totalVerifiedValidEntries += $entries
            Add-Content -LiteralPath $summaryLog -Value ("{0}`tSTRICT_VALID`tentries={1}" -f $cid, $entries)
        }
        elseif ($isHistValid) {
            $historicalCompat++
            $totalVerifiedValidEntries += $entries
            Add-Content -LiteralPath $summaryLog -Value ("{0}`tHISTORICAL_COMPATIBLE`tentries={1}`tlegacy_matches={2}" -f $cid, $entries, $legacyMatches)
        }
        else {
            $invalid++
            $totalInvalidEntries += $entries
            Add-Content -LiteralPath $summaryLog -Value ("{0}`tINVALID`tentries={1}`tfirst_broken={2}" -f $cid, $entries, $histMatch.Groups[3].Value)
        }
    }

    $reconciliation = Get-AuditReconciliationReport `
        -TotalCompanies $companyIds.Count `
        -StrictValid $strictValid `
        -HistoricalCompatible $historicalCompat `
        -Invalid $invalid `
        -ExecutionErrors $executionErrors `
        -TotalVerifiedValidEntries $totalVerifiedValidEntries `
        -TotalInvalidEntries $totalInvalidEntries `
        -ExpectedAuditEntries $ExpectedAuditEntries

    Set-Content -LiteralPath (Join-Path $evidenceDir 'counts.txt') -Value $reconciliation.Lines -Encoding UTF8

    Write-Host ''
    Write-Host '=== Historical Audit Verification Summary ===' -ForegroundColor Cyan
    $reconciliation.Lines | ForEach-Object { Write-Host $_ }
    Write-Host "Evidence saved to: $evidenceDir"

    $exitCode = $reconciliation.ExitCode
}
catch {
    Write-Host ''
    Write-Host ("FAILED: {0}" -f $_.Exception.Message) -ForegroundColor Red
    $exitCode = 1
}
finally {
    foreach ($pointer in $allocations) {
        if ($pointer -ne [IntPtr]::Zero) {
            [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
        }
    }

    $allocations.Clear()

    [Environment]::SetEnvironmentVariable('PGPASSWORD', $previousPgPassword, 'Process')
    [Environment]::SetEnvironmentVariable('Finvia__Provider', $previousProvider, 'Process')
    [Environment]::SetEnvironmentVariable('Finvia__ConnectionString', $previousConnStr, 'Process')

    if (Test-Path -LiteralPath $stderrFile) {
        Remove-Item -LiteralPath $stderrFile -Force -ErrorAction SilentlyContinue
    }
}

exit $exitCode
