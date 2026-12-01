#requires -Version 5.1
<#
.SYNOPSIS
    Runs the Finvia PostgreSQL conformance and runtime suite against the already-provisioned
    finvia_test database.

.DESCRIPTION
    Testing-only runner. It never provisions, never connects as an administrator, never resets a
    password and never alters the database. It asks for the finvia_test password at the console,
    verifies the database identity and the role's privilege restrictions, then runs the tests with
    FINVIA_POSTGRES set for the child process only.

    The password is never printed, never written to disk, never placed on a command line and never
    persisted to a user or machine environment variable.

.PARAMETER Configuration
    Build configuration. Defaults to Release.

.PARAMETER PsqlPath
    psql executable used for the preflight identity check.

.PARAMETER FullSuite
    Runs every test in the solution with PostgreSQL enabled instead of only the PostgreSQL tests.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [string]$PsqlPath = 'C:\Program Files\PostgreSQL\18\bin\psql.exe',

    [switch]$FullSuite
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# --- repository paths, resolved from the script location, never from the working directory ------
$repoRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $repoRoot 'Finvia.slnx'
$resultsDirectory = Join-Path $repoRoot 'artifacts/postgres'

if (-not (Test-Path -LiteralPath $solution)) {
    throw "Finvia.slnx was not found at '$solution'; run this script from the repository."
}

if (-not (Test-Path -LiteralPath $PsqlPath)) {
    throw "psql was not found at '$PsqlPath'. Pass -PsqlPath with the PostgreSQL 18 bin directory."
}

# --- environment captured before anything is changed, restored in finally ----------------------
$previousPostgres = [Environment]::GetEnvironmentVariable('FINVIA_POSTGRES', 'Process')
$previousPgPassword = [Environment]::GetEnvironmentVariable('PGPASSWORD', 'Process')

$securePassword = $null
$plainPassword = $null
$connectionString = $null
$bstr = [IntPtr]::Zero
$stderrFile = Join-Path ([System.IO.Path]::GetTempPath()) ("finvia-psql-{0}.err" -f [Guid]::NewGuid().ToString('N'))
$exitCode = 1

function Assert-NativeSuccess {
    param(
        [Parameter(Mandatory)][string]$Step,
        [int]$NativeExitCode
    )

    if ($NativeExitCode -ne 0) {
        throw ("{0} failed with exit code {1}." -f $Step, $NativeExitCode)
    }
}

try {
    Write-Host '=== Finvia PostgreSQL conformance (testing only) ===' -ForegroundColor Cyan
    Write-Host 'The database and role are already provisioned; nothing will be created or altered.'

    $securePassword = Read-Host -Prompt 'Password for PostgreSQL role finvia_test' -AsSecureString
    if ($null -eq $securePassword -or $securePassword.Length -eq 0) {
        throw 'No password was entered.'
    }

    # BSTR is unmanaged memory owned by this process; it is freed in finally with ZeroFreeBSTR.
    $bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePassword)
    $plainPassword = [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)

    if ([string]::IsNullOrWhiteSpace($plainPassword)) {
        throw 'The password was empty after conversion.'
    }

    # DbConnectionStringBuilder quotes and escapes values, so a password containing a semicolon or a
    # double quote is encoded correctly instead of corrupting the string.
    $builder = New-Object System.Data.Common.DbConnectionStringBuilder
    $builder['Host'] = '127.0.0.1'
    $builder['Port'] = 5432
    $builder['Database'] = 'finvia_test'
    $builder['Username'] = 'finvia_test'
    $builder['Password'] = $plainPassword

    $connectionString = $builder.ConnectionString

    # Process-scoped only. PGPASSWORD is read by psql from the child environment, so the secret never
    # appears in an argv, in a log, or in the user's or machine's environment.
    $env:FINVIA_POSTGRES = $connectionString
    $env:PGPASSWORD = $plainPassword

    # --- preflight: identity and privilege restrictions, before any migration or destructive step --
    $preflightSql = "SELECT current_database() || '|' || current_user || '|' || rolsuper::text || '|' || " +
        "rolcreatedb::text || '|' || rolcreaterole::text || '|' || rolbypassrls::text " +
        "FROM pg_roles WHERE rolname = current_user;"

    $preflight = & $PsqlPath -X -q -t -A -w -h 127.0.0.1 -p 5432 -U finvia_test -d finvia_test `
        -v ON_ERROR_STOP=1 -c $preflightSql 2> $stderrFile

    if ($LASTEXITCODE -ne 0) {
        $diagnostic = if (Test-Path -LiteralPath $stderrFile) { Get-Content -LiteralPath $stderrFile -Raw } else { '' }
        throw ("The preflight connection failed with exit code {0}. psql said: {1}" -f $LASTEXITCODE, $diagnostic)
    }

    $line = @($preflight | Where-Object { $_ -match '\|' }) | Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($line)) {
        throw 'The preflight returned no identity row; the role may not exist.'
    }

    $fields = $line -split '\|'
    if ($fields.Count -ne 6) {
        throw "The preflight returned $($fields.Count) fields instead of 6."
    }

    if ($fields[0] -ne 'finvia_test') {
        throw "Connected to database '$($fields[0])', not finvia_test. Refusing to run."
    }

    if ($fields[1] -ne 'finvia_test') {
        throw "Connected as role '$($fields[1])', not finvia_test. Refusing to run."
    }

    $forbidden = @()
    if ($fields[2] -ne 'false') { $forbidden += 'SUPERUSER' }
    if ($fields[3] -ne 'false') { $forbidden += 'CREATEDB' }
    if ($fields[4] -ne 'false') { $forbidden += 'CREATEROLE' }
    if ($fields[5] -ne 'false') { $forbidden += 'BYPASSRLS' }

    if ($forbidden.Count -gt 0) {
        throw ("Role finvia_test holds privileges M1 forbids: {0}. Refusing to run." -f ($forbidden -join ', '))
    }

    Write-Host 'Preflight passed: finvia_test database, finvia_test role, no elevated privilege.' -ForegroundColor Green

    # --- build, then test; the filter never sits downstream of the exit code -----------------------
    & dotnet build $solution --configuration $Configuration --nologo
    Assert-NativeSuccess -Step 'dotnet build' -NativeExitCode $LASTEXITCODE

    if (-not (Test-Path -LiteralPath $resultsDirectory)) {
        New-Item -ItemType Directory -Path $resultsDirectory -Force | Out-Null
    }

    # One assembly per invocation with its own results directory. VSTest names the TRX from the logger,
    # not from the assembly, so running the whole solution makes every project overwrite the same
    # postgres.trx and the last writer wins. That is how a green-looking file with no PostgreSQL tests
    # ended up being read as a result.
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
        if (-not (Test-Path -LiteralPath $projectResults)) {
            New-Item -ItemType Directory -Path $projectResults -Force | Out-Null
        }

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
        # success stream. The file is rewritten as UTF-8 because `*>` defaults to UTF-16, which is
        # unreadable in an ordinary log viewer.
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
    Write-Host "PostgreSQL conformance passed. Results: $resultsDirectory" -ForegroundColor Green
    $exitCode = 0
}
catch {
    Write-Host ''
    Write-Host ("FAILED: {0}" -f $_.Exception.Message) -ForegroundColor Red
    $exitCode = 1
}
finally {
    # Unmanaged memory first, then the managed copy, then the environment.
    if ($bstr -ne [IntPtr]::Zero) {
        [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
        $bstr = [IntPtr]::Zero
    }

    $plainPassword = $null
    $securePassword = $null
    $connectionString = $null

    [Environment]::SetEnvironmentVariable('FINVIA_POSTGRES', $previousPostgres, 'Process')
    [Environment]::SetEnvironmentVariable('PGPASSWORD', $previousPgPassword, 'Process')

    if (Test-Path -LiteralPath $stderrFile) {
        Remove-Item -LiteralPath $stderrFile -Force -ErrorAction SilentlyContinue
    }
}

exit $exitCode
