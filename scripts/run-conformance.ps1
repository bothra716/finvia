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
$runStamp = (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ', [System.Globalization.CultureInfo]::InvariantCulture)
$resultsDirectory = Join-Path $repoRoot "artifacts/postgres/$runStamp"

if (-not (Test-Path -LiteralPath $solution)) {
    throw "Finvia.slnx was not found at '$solution'; run this script from the repository."
}

if (-not (Test-Path -LiteralPath $PsqlPath)) {
    throw "psql was not found at '$PsqlPath'. Pass -PsqlPath with the PostgreSQL 18 bin directory."
}

# --- environment captured before anything is changed, restored in finally ----------------------
$previousPostgres = [Environment]::GetEnvironmentVariable('FINVIA_POSTGRES', 'Process')
$previousOwnerPostgres = [Environment]::GetEnvironmentVariable('FINVIA_POSTGRES_OWNER', 'Process')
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
        [Parameter(Mandatory)][string]$Password
    )

    # DbConnectionStringBuilder quotes and escapes the value, so a password containing a semicolon or a
    # double quote cannot corrupt the string.
    $builder = New-Object System.Data.Common.DbConnectionStringBuilder
    $builder['Host'] = '127.0.0.1'
    $builder['Port'] = 5432
    $builder['Database'] = 'finvia_test'
    $builder['Username'] = $User
    $builder['Password'] = $Password

    return $builder.ConnectionString
}

function Assert-DatabaseIdentity {
    param(
        [Parameter(Mandatory)][string]$User,
        [Parameter(Mandatory)][string]$Password,
        [Parameter(Mandatory)][string]$ExpectedRole
    )

    $env:PGPASSWORD = $Password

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

        $ownerPassword = ConvertFrom-SecureStringToPlain -Secret $ownerSecret
        $appPassword = ConvertFrom-SecureStringToPlain -Secret $appSecret

        $ownerConnectionString = New-ConnectionString -User 'finvia_owner' -Password $ownerPassword
        $appConnectionString = New-ConnectionString -User 'finvia_app' -Password $appPassword

        Assert-DatabaseIdentity -User 'finvia_owner' -Password $ownerPassword -ExpectedRole 'finvia_owner'
        Assert-DatabaseIdentity -User 'finvia_app' -Password $appPassword -ExpectedRole 'finvia_app'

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

        $plainPassword = ConvertFrom-SecureStringToPlain -Secret $securePassword
        $connectionString = New-ConnectionString -User 'finvia_test' -Password $plainPassword

        Assert-DatabaseIdentity -User 'finvia_test' -Password $plainPassword -ExpectedRole 'finvia_test'

        $env:FINVIA_POSTGRES = $connectionString

        Write-Host 'Preflight passed: finvia_test database, finvia_test role, no elevated privilege.' -ForegroundColor Green
    }

    & dotnet build $solution --configuration $Configuration --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE."
    }

    New-Item -ItemType Directory -Path $resultsDirectory -Force | Out-Null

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

        # All streams go to a file rather than through a pipeline: a tee would put the exit code behind a
        # pipeline, and PowerShell 5.1 turns native stderr into an error record when it is merged into the
        # success stream. The file is rewritten as UTF-8 because `*>` defaults to UTF-16.
        & dotnet @testArguments *> $consoleLog
        $projectExitCode = $LASTEXITCODE

        if (Test-Path -LiteralPath $consoleLog) {
            $plain = Get-Content -LiteralPath $consoleLog -Raw
            Set-Content -LiteralPath $consoleLog -Value $plain -Encoding UTF8
            Get-Content -LiteralPath $consoleLog -Tail 25 | Write-Host
        }

        if ($projectExitCode -ne 0) {
            $failedProjects += $projectName
        }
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
    [Environment]::SetEnvironmentVariable('PGPASSWORD', $previousPgPassword, 'Process')

    if (Test-Path -LiteralPath $stderrFile) {
        Remove-Item -LiteralPath $stderrFile -Force -ErrorAction SilentlyContinue
    }
}

exit $exitCode
