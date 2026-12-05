#requires -Version 5.1
<#
.SYNOPSIS
    Runs one owner-approved PostgreSQL 18 clean recovery, populated migration, or kernel verification batch.
.NOTES
    Recovery uses 127.0.0.1:55433 and kernel verification uses 127.0.0.1:55434. RunDirectory must be new.
    The test stops its own cluster and retains the run directory for review.
#>
[CmdletBinding(DefaultParameterSetName = 'Recovery')]
param(
    [Parameter(ParameterSetName = 'Recovery')][string]$ConfirmIsolatedM1Recovery,
    [Parameter(ParameterSetName = 'Recovery')][switch]$VerifyPopulatedMigrations,
    [Parameter(ParameterSetName = 'Recovery', DontShow)][ValidateRange(1, 6)][int]$MigrationProfile = 6,
    [Parameter(ParameterSetName = 'Kernel', Mandatory)][string]$ConfirmIsolatedM1Kernel,
    [Parameter(Mandatory)][string]$PostgresBinDirectory,
    [Parameter(Mandatory)][string]$RunDirectory,
    [Parameter(DontShow)][switch]$SanitizedChild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'scripts/FinviaPostgresM1Isolation.ps1')
$kernel = $PSCmdlet.ParameterSetName -ceq 'Kernel'
$approval = if ($kernel) { Confirm-FinviaM1KernelApproval $ConfirmIsolatedM1Kernel }
    else { Confirm-FinviaM1RecoveryApproval $ConfirmIsolatedM1Recovery }
if ($PSVersionTable.PSVersion.Major -ne 5 -or $PSVersionTable.PSVersion.Minor -ne 1) {
    throw 'Run the isolated M1 recovery harness with Windows PowerShell 5.1.'
}

$RunDirectory = [IO.Path]::GetFullPath($RunDirectory).TrimEnd('\')
$PostgresBinDirectory = [IO.Path]::GetFullPath($PostgresBinDirectory).TrimEnd('\')
if ($RunDirectory -notmatch '^[a-zA-Z]:\\' -or $PostgresBinDirectory -notmatch '^[a-zA-Z]:\\') {
    throw 'RunDirectory and PostgresBinDirectory must be local Windows paths.'
}
. (Join-Path $root 'scripts/FinviaChildProcess.ps1')
. (Join-Path $PSScriptRoot 'FinviaPostgresM1RecoveryChecks.ps1')

$base = @{
    LC_ALL = 'C'
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_NOLOGO = '1'
    DOTNET_ENVIRONMENT = 'Production'
    ASPNETCORE_ENVIRONMENT = 'Production'
    Logging__LogLevel__Default = 'Warning'
}
foreach ($name in @('SystemRoot', 'WINDIR', 'SystemDrive', 'ComSpec', 'PATH', 'PATHEXT', 'TEMP', 'TMP',
        'USERPROFILE', 'LOCALAPPDATA', 'APPDATA', 'ProgramFiles', 'HOMEDRIVE', 'HOMEPATH', 'DOTNET_ROOT')) {
    $value = [Environment]::GetEnvironmentVariable($name, 'Process')
    if ($value) { $base[$name] = $value }
}

# The existing backup and restore scripts launch utilities in their own process environment.
# Give that entire PowerShell process an allowlist before any PostgreSQL command can run.
if (-not $SanitizedChild) {
    $approvalParameter = if ($kernel) { '-ConfirmIsolatedM1Kernel' } else { '-ConfirmIsolatedM1Recovery' }
    if ($VerifyPopulatedMigrations -and $PSBoundParameters.ContainsKey('MigrationProfile')) {
        throw 'The populated batch requires every retained profile.'
    }
    $profiles = if ($VerifyPopulatedMigrations) { 1..6 } else { $MigrationProfile }
    if ($VerifyPopulatedMigrations) {
        if (-not ('Finvia.BackupNative.FsGuard' -as [type])) {
            Add-Type -Path (Join-Path $root 'scripts/FinviaBackupNative.cs')
        }
        [Finvia.BackupNative.FsGuard]::AssertNoReparsePoint($RunDirectory)
        [Finvia.BackupNative.FsGuard]::NewRestrictedDirectoryExclusive($RunDirectory)
    }
    $profileReceipts = @(foreach ($profile in $profiles) {
        $childDirectory = if ($VerifyPopulatedMigrations) { Join-Path $RunDirectory "profile-$profile" } else { $RunDirectory }
        $arguments = @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $PSCommandPath,
            $approvalParameter, $approval, '-PostgresBinDirectory', $PostgresBinDirectory,
            '-RunDirectory', $childDirectory, '-SanitizedChild')
        if (-not $kernel) { $arguments += @('-MigrationProfile', [string]$profile) }
        $launch = @{
            FilePath = Join-Path $PSHOME 'powershell.exe'
            Arguments = ConvertTo-FinviaArgumentString -Arguments $arguments
            ChildEnvironment = $base
            WorkingDirectory = $root
        }
        $child = Invoke-FinviaSanitizedChildProcess @launch
        if ($child.StandardOutput.Trim()) { Write-Host $child.StandardOutput.TrimEnd() }
        $success = if ($kernel) { 'POSTGRES_M1_KERNEL_PASSED:*' }
            else { "POSTGRES_M1_RECOVERY_PASSED: Profile=$profile Current=6 ValidChains=2/2 InvalidChains=0 ExecutionErrors=0 SkippedCompanies=0 *" }
        $markers = @($child.StandardOutput -split '\r?\n' | Where-Object { $_ -clike $success })
        if ($child.ExitCode -ne 0 -or $markers.Count -ne 1) {
            $safeErr = Protect-FinviaDiagnosticText -Text $child.StandardError.Trim()
            throw "Isolated M1 verification failed for profile $profile (exit $($child.ExitCode)). $safeErr"
        }
        if ($VerifyPopulatedMigrations) {
            Read-FinviaM1ProfileReceipt (Join-Path $childDirectory 'evidence') $profile
        } else {
            if (-not $kernel) { $null = Read-FinviaM1ProfileReceipt (Join-Path $childDirectory 'evidence') $profile }
            Write-Output $markers[0]
        }
    })
    if ($VerifyPopulatedMigrations) {
        Assert-FinviaM1ProfileBatch $profileReceipts
        $batch = [ordered]@{ profiles = $profileReceipts; currentProfile = 6; directUpgrades = 5; rollbackCases = 6; validChains = 12 }
        [Finvia.BackupNative.FsGuard]::WriteCreateOnlyUtf8File(
            (Join-Path $RunDirectory 'profile-summary.json'), ($batch | ConvertTo-Json -Depth 6))
        Write-Output "POSTGRES_M1_POPULATED_MIGRATIONS_PASSED: Profiles=1,2,3,4,5,6 Current=6 Upgrades=5 Rollback=6 ValidChains=12/12 evidence=$RunDirectory"
    } else {
        Write-Output $profileReceipts
    }
    return
}

Assert-FinviaM1LibpqEnvironment
if (Test-Path Env:PGPASSWORD) { throw 'The isolated recovery process refuses inherited PostgreSQL credentials.' }

$kernelRunId = if ($kernel) { [Guid]::NewGuid().ToString('N') } else { '' }
$source = if ($kernel) { "finvia_m1_kernel_$kernelRunId" } else { 'finvia_m1_acceptance_source' }
$target = 'finvia_ag01_verify_m1_acceptance'
$port = Get-FinviaM1ProvisioningPort $source $kernelRunId
$dataDirectory = Join-Path $RunDirectory 'pgdata'
$evidenceDirectory = Join-Path $RunDirectory 'evidence'
$diagnosticsDirectory = Join-Path $evidenceDirectory 'diagnostics'
$backupDirectory = Join-Path $RunDirectory 'backup'
$script:m1DiagnosticSequence = 0
$script:m1MarkerSequence = 0
$rootCertificatePath = Join-Path $RunDirectory 'cluster-ca.pem'
$fixture = Join-Path $PSScriptRoot 'Fixtures/Finvia.PostgresM1RecoveryFixture/bin/Release/net10.0/Finvia.PostgresM1RecoveryFixture.dll'
$integration = Join-Path $PSScriptRoot 'Finvia.IntegrationTests/Finvia.IntegrationTests.csproj'
$integrationAssembly = Join-Path $PSScriptRoot 'Finvia.IntegrationTests/bin/Release/net10.0/Finvia.IntegrationTests.dll'
if ($kernel -and -not (Test-Path -LiteralPath $integrationAssembly -PathType Leaf)) {
    throw 'Build the Release integration test project before provisioning the M1 kernel cluster.'
}
$dotnet = (Get-Command dotnet.exe -CommandType Application | Select-Object -First 1).Source
$pg = @{}
$tools = @('postgres', 'initdb', 'pg_controldata', 'psql')
if (-not $kernel) { $tools += @('pg_dump', 'pg_restore') }
foreach ($name in $tools) {
    $pg[$name] = Join-Path $PostgresBinDirectory "$name.exe"
}
foreach ($path in @($fixture) + @($pg.Values)) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Required PostgreSQL 18 tool or Release binary is missing at '$path'."
    }
}

if (-not ('Finvia.BackupNative.FsGuard' -as [type])) {
    Add-Type -Path (Join-Path $root 'scripts/FinviaBackupNative.cs')
}
[Finvia.BackupNative.FsGuard]::AssertNoReparsePoint($PostgresBinDirectory)

function Invoke-M1Process {
    param(
        [string]$File, [string[]]$Argv, [string]$Phase,
        [hashtable]$ChildEnvironment = $base, [string]$Sql, [switch]$AllowFailure,
        [string]$StdoutLogPath = '', [string]$StderrLogPath = '', [string[]]$SecretsToRedact = @()
    )

    $launch = @{
        FilePath = $File
        Arguments = ConvertTo-FinviaArgumentString -Arguments $Argv
        ChildEnvironment = $ChildEnvironment
        WorkingDirectory = $root
        StdoutLogPath = $StdoutLogPath
        StderrLogPath = $StderrLogPath
        SecretsToRedact = $SecretsToRedact
    }
    if ($PSBoundParameters.ContainsKey('Sql')) { $launch.StandardInput = $Sql }
    $result = Invoke-FinviaSanitizedChildProcess @launch
    if (-not $AllowFailure -and $result.ExitCode -ne 0) {
        throw "$Phase failed (exit $($result.ExitCode))."
    }
    return $result
}

function Get-M1DataIdentifier {
    [Finvia.BackupNative.FsGuard]::AssertNoReparsePoint($dataDirectory)
    $control = Invoke-M1Process $pg.pg_controldata @('-D', $dataDirectory) 'Reading isolated cluster control data'
    $identity = [regex]::Matches($control.StandardOutput, '(?m)^Database system identifier:[ \t]+([1-9][0-9]{0,19})[ \t]*\r?$')
    if ($identity.Count -ne 1) { throw 'Could not attest exactly one isolated cluster system identifier.' }
    return $identity[0].Groups[1].Value
}

function New-M1Password {
    $bytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($bytes)
        return [BitConverter]::ToString($bytes).Replace('-', '').ToLowerInvariant()
    }
    finally {
        [Array]::Clear($bytes, 0, $bytes.Length)
        $rng.Dispose()
    }
}

function Invoke-M1AdminSql {
    param([string]$Database, [string]$Sql, [string]$Phase, [switch]$ReadOnly, [switch]$AllowFailure)

    $guard = Get-FinviaM1IdentitySql -SystemIdentifier $systemIdentifier -Database $Database -KernelRunId $kernelRunId
    $databaseArgument = Get-FinviaM1LibpqDatabase $Database $systemIdentifier $trustAnchor $kernelRunId
    $commands = if ($ReadOnly) {
        @('BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;', $guard, 'SET LOCAL row_security = off;', $Sql, 'ROLLBACK;')
    } else { @($guard, $Sql) }
    $envForAdmin = $base.Clone()
    try {
        $envForAdmin.PGPASSWORD = $adminPassword
        $argv = @('-X', '-w', '-q', '-t', '-A', '-h', '127.0.0.1', '-p', [string]$port,
            '-U', 'postgres', '-d', $databaseArgument, '-v', 'ON_ERROR_STOP=1', '-f', '-')
        return Invoke-M1Process $pg.psql $argv $Phase -ChildEnvironment $envForAdmin -Sql ($commands -join [Environment]::NewLine) -AllowFailure:$AllowFailure
    }
    finally { $envForAdmin.Clear() }
}

function Invoke-M1Application {
    param(
        [string]$Database, [string]$Role, [string]$Password, [string[]]$Argv, [switch]$ReadOnly,
        [string]$KernelDatabaseOid
    )

    $connection = New-Object System.Data.Common.DbConnectionStringBuilder
    $appEnvironment = $base.Clone()
    try {
        $connection['Host'] = '127.0.0.1'
        $connection['Port'] = $port
        $connection['Database'] = $Database
        $connection['Username'] = $Role
        $connection['Password'] = $Password
        $connection['Pooling'] = $false
        $connection['Multiplexing'] = $false
        $connection['SSL Mode'] = 'VerifyFull'
        $connection['GSS Encryption Mode'] = 'Disable'
        $connection['Root Certificate'] = Get-FinviaM1TrustAnchorPath $systemIdentifier $trustAnchor
        $connection['Timeout'] = 5
        $connection['Command Timeout'] = 60
        if ($ReadOnly) { $connection['Options'] = '-c default_transaction_read_only=on' }
        $secrets = @($adminPassword, $ownerPassword, $appPassword)
        $script:m1DiagnosticSequence++
        $seq = $script:m1DiagnosticSequence.ToString('D2')
        $opName = if ($KernelDatabaseOid) { 'kernel-test-batch' } elseif ($Argv.Count -ge 3) { [string]$Argv[2] } else { 'fixture' }
        $safeOp = ($opName -replace '[^A-Za-z0-9_-]', '_')
        $profileSuffix = if (-not $kernel) { "-profile-$MigrationProfile" } else { '' }
        $stem = "$seq-$safeOp$profileSuffix"
        $stdoutLogPath = Join-Path $diagnosticsDirectory "$stem.stdout.log"
        $stderrLogPath = Join-Path $diagnosticsDirectory "$stem.stderr.log"
        $processDiagPath = Join-Path $diagnosticsDirectory "$stem.process.json"

        $appEnvironment.FINVIA_M1_EXPECTED_SYSTEM_IDENTIFIER = $systemIdentifier
        if ($KernelDatabaseOid) {
            if (-not $kernel -or $Role -cne 'finvia_app' -or $Database -cne $source -or $ReadOnly -or
                $KernelDatabaseOid -cnotmatch '\A[1-9][0-9]{0,9}\z') {
                throw 'The kernel batch requires the admitted database and its restricted runtime role.'
            }
            $appEnvironment.FINVIA_M1_KERNEL_RUN_ID = $kernelRunId
            $appEnvironment.FINVIA_M1_KERNEL_DATABASE_OID = $KernelDatabaseOid
            $appEnvironment.FINVIA_M1_KERNEL_CA_SHA256 = $rootCertificateHash
            $appEnvironment.FINVIA_M1_KERNEL_POSTGRES = $connection.ConnectionString
            $result = Invoke-M1Process $dotnet $Argv 'Isolated M1 kernel test batch' -ChildEnvironment $appEnvironment -AllowFailure `
                -StdoutLogPath $stdoutLogPath -StderrLogPath $stderrLogPath -SecretsToRedact $secrets
        }
        else {
            $appEnvironment.Finvia__ConnectionString = $connection.ConnectionString
            $result = Invoke-M1Process $dotnet (@('exec') + $Argv) 'Isolated application operation' -ChildEnvironment $appEnvironment -AllowFailure `
                -StdoutLogPath $stdoutLogPath -StderrLogPath $stderrLogPath -SecretsToRedact $secrets
        }
        $diagnosticErrors = New-Object System.Collections.Generic.List[string]
        if (-not [string]::IsNullOrWhiteSpace([string]$result.DiagnosticCaptureError)) {
            $diagnosticErrors.Add([string]$result.DiagnosticCaptureError)
        }
        try {
            $result | Add-Member -NotePropertyName 'StdoutLogPath' -NotePropertyValue $stdoutLogPath -Force
            $result | Add-Member -NotePropertyName 'StderrLogPath' -NotePropertyValue $stderrLogPath -Force
            $result | Add-Member -NotePropertyName 'ProcessDiagnosticPath' -NotePropertyValue $processDiagPath -Force
            $phaseStatus = Get-FinviaM1PhaseStatus -StandardOutput $result.StandardOutput
            $processDiag = [ordered]@{
                operation          = $opName
                profile            = if ($kernel) { $null } else { $MigrationProfile }
                exitCode           = $result.ExitCode
                stdoutLogPath      = $stdoutLogPath
                stderrLogPath      = $stderrLogPath
                lastStartedPhase   = $phaseStatus.lastStartedPhase
                lastCompletedPhase = $phaseStatus.lastCompletedPhase
                incompletePhases   = $phaseStatus.incompletePhases
                invalidPhaseMarkerCount = $phaseStatus.invalidPhaseMarkerCount
                diagnosticCaptureError = if ($diagnosticErrors.Count -gt 0) { $diagnosticErrors -join '; ' } else { $null }
            }
            Write-FinviaCreateOnlyDiagnosticFile -Path $processDiagPath -Content ($processDiag | ConvertTo-Json -Depth 6)
        }
        catch {
            $captureFailure = Protect-FinviaDiagnosticText -Text $_.Exception.Message -SecretsToRedact $secrets
            $diagnosticErrors.Add("process metadata capture failed: $captureFailure")
        }
        if ($diagnosticErrors.Count -gt 0) {
            $result | Add-Member -NotePropertyName 'DiagnosticCaptureError' `
                -NotePropertyValue ($diagnosticErrors -join '; ') -Force
        }
        Assert-FinviaM1DiagnosticRetention -Result $result `
            -RequiredPaths @($stdoutLogPath, $stderrLogPath, $processDiagPath) `
            -Operation $opName -SecretsToRedact $secrets
        return $result
    }
    finally {
        $connection.Clear()
        $appEnvironment.Clear()
    }
}

function Read-M1KernelSchema {
    param([string]$Database, [string]$CatalogQuery, [string]$Phase)

    $sql = @"
SET LOCAL search_path = pg_catalog, public;
SELECT pg_catalog.replace(pg_catalog.encode(pg_catalog.convert_to((
$CatalogQuery
)::text, 'UTF8'), 'base64'), pg_catalog.chr(10), '');
"@
    $result = Invoke-M1AdminSql $Database $sql $Phase -ReadOnly
    return $result.StandardOutput.Trim()
}

function Get-M1CatalogSha256 {
    param([string]$Database, [string]$CatalogQuery)

    $schema = Read-M1KernelSchema $Database $CatalogQuery 'Reading the clean migration reference schema'
    if ([string]::IsNullOrWhiteSpace($schema)) { throw 'The migration reference schema was empty.' }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { ([BitConverter]::ToString($sha.ComputeHash([Convert]::FromBase64String($schema)))).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}

function Write-M1ProfileEvidence {
    param([string]$EvidencePath, [int]$Profile, [string]$CatalogSha256)

    # Keep the collector's parameter defaults local to this function.
    . (Join-Path $root 'scripts/Get-FinviaPostgresBackupEvidence.ps1')
    if (Test-Path Env:PGPASSWORD) { throw 'The upgrade evidence process refuses inherited PostgreSQL credentials.' }
    $evidenceArgs = @{
        Database = $target
        OutputPath = $EvidencePath
        PgPort = $port
        PgUser = 'postgres'
        PsqlPath = $pg.psql
        EvidenceOrigin = 'PostRestoreVerification'
        ExpectedDatabase = $target
        ExpectedServerPort = $port
        ExpectedUser = 'postgres'
        ExpectedIsolatedSystemIdentifier = $systemIdentifier
        IsolatedTrustAnchor = $trustAnchor
        ExpectedMigrationProfile = $Profile
        ExpectedSchemaCatalogSha256 = $CatalogSha256
    }
    try {
        $env:PGPASSWORD = $adminPassword
        Invoke-FinviaPostgresEvidenceCollection @evidenceArgs
    }
    finally { Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue }
}

function Invoke-M1KernelBatch {
    param([string]$CatalogQuery, [string]$ExpectedSchema)

    $actual = Read-M1KernelSchema $source $CatalogQuery 'Reading the kernel target schema'
    $template = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'FinviaPostgresM1KernelAdmission.sql'))
    $sql = Complete-FinviaM1KernelAdmissionSql $template $CatalogQuery $ExpectedSchema $actual
    $phase = 'Verifying and sealing the fresh kernel fixture'
    $admission = Invoke-M1AdminSql $source $sql $phase -AllowFailure
    if ($admission.ExitCode -ne 0) {
        $diagnostic = Get-FinviaM1KernelAdmissionDiagnostic $admission.StandardError
        throw "$phase failed (exit $($admission.ExitCode)). $diagnostic"
    }
    $oid = $admission.StandardOutput.Trim()
    if ($oid -cnotmatch '\A[1-9][0-9]{0,9}\z') { throw 'Kernel admission did not return exactly one database OID.' }

    $testArgs = @('test', $integration, '-c', 'Release', '--no-build', '--no-restore',
        '--filter', 'FullyQualifiedName~Finvia.IntegrationTests.M1KernelVerificationTests.PostgreSql_',
        '--logger', 'trx;LogFileName=kernel.trx', '--results-directory', $evidenceDirectory)
    $result = Invoke-M1Application $source 'finvia_app' $appPassword $testArgs -KernelDatabaseOid $oid
    if ($result.ExitCode -ne 0) { throw "M1 kernel tests failed (exit $($result.ExitCode)). Inspect kernel.trx." }
    $trx = [xml][IO.File]::ReadAllText((Join-Path $evidenceDirectory 'kernel.trx'))
    Assert-FinviaM1KernelResults $trx
}

function Wait-M1OwnedCluster {
    $pidFile = Join-Path $dataDirectory 'postmaster.pid'
    $deadline = [Diagnostics.Stopwatch]::StartNew()
    while ($deadline.Elapsed.TotalSeconds -lt 40) {
        if ($postmaster.HasExited) {
            throw "The owned PostgreSQL process failed to start. $($postmaster.DrainStderrText(1000))"
        }
        if (Test-Path -LiteralPath $pidFile -PathType Leaf) {
            [Finvia.BackupNative.FsGuard]::AssertNoReparsePoint($pidFile)
            $lines = [IO.File]::ReadAllLines($pidFile)
            if ($lines.Count -ge 8 -and $lines[7].Trim() -ceq 'ready') {
                Assert-FinviaM1PostmasterPid -Lines $lines -DataDirectory $dataDirectory `
                    -ExpectedProcessId $postmaster.ProcessId -ExpectedPort $port
                if ((Get-M1DataIdentifier) -cne $systemIdentifier) {
                    throw 'The owned postmaster control file changed during startup.'
                }
                return
            }
        }
        Start-Sleep -Milliseconds 200
    }
    throw 'Timed out waiting for the owned PostgreSQL process to become ready.'
}

function Stop-M1OwnedCluster {
    try {
        if ((Get-M1DataIdentifier) -cne $systemIdentifier) {
            throw 'The owned PostgreSQL control file changed before shutdown.'
        }
    }
    finally {
        # The retained kernel job can terminate only this launch and its descendants.
        # Never rediscover a process to signal by PID or directory at shutdown.
        $postmaster.Dispose()
    }
}

$windowsUser = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if ($windowsUser.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Start the isolated M1 harness from a non-elevated Windows PowerShell session.'
}
$version = Invoke-M1Process $pg.postgres @('--version') 'Checking PostgreSQL major version'
if ($version.StandardOutput.Trim() -cnotmatch '\Apostgres \(PostgreSQL\) 18(?:[.\s]|\z)') {
    throw 'A PostgreSQL 18 binary directory is required.'
}
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, $port)
try {
    $listener.ExclusiveAddressUse = $true
    $listener.Start()
}
catch { throw "Port $port is already in use or unavailable. Use a fresh isolated environment." }
finally { $listener.Stop() }

[Finvia.BackupNative.FsGuard]::NewRestrictedDirectoryExclusive($RunDirectory)
[Finvia.BackupNative.FsGuard]::NewRestrictedDirectoryExclusive($evidenceDirectory)
[Finvia.BackupNative.FsGuard]::NewRestrictedDirectoryExclusive($diagnosticsDirectory)
if (-not $kernel) { [Finvia.BackupNative.FsGuard]::NewRestrictedDirectoryExclusive($backupDirectory) }

$adminPassword = New-M1Password
$ownerPassword = New-M1Password
$appPassword = New-M1Password
$adminSecret = if (-not $kernel) { ConvertTo-SecureString $adminPassword -AsPlainText -Force }
$postmaster = $null
$trustAnchor = $null
$failure = $null
$phase = 'initializing the new SCRAM cluster'

try {
    $passwordFile = Join-Path $RunDirectory 'initdb.password'
    [Finvia.BackupNative.FsGuard]::WriteCreateOnlyUtf8File($passwordFile, "$adminPassword" + [Environment]::NewLine)
    try {
        $null = Invoke-M1Process $pg.initdb @('-D', $dataDirectory, '-U', 'postgres', '--auth=scram-sha-256',
            '--encoding=UTF8', '--locale=C', "--pwfile=$passwordFile") 'Initializing isolated test cluster'
    }
    finally {
        if (-not [Finvia.BackupNative.FsGuard]::IsOwnedByCurrentUserRegularFile($passwordFile)) {
            throw 'The isolated initdb password file failed its ownership guard.'
        }
        [IO.File]::Delete($passwordFile)
    }

    $systemIdentifier = Get-M1DataIdentifier
    if (-not $kernel) {
        Assert-FinviaPostgresM1Endpoint '127.0.0.1' $port $systemIdentifier 'Source' $source
        Assert-FinviaPostgresM1Endpoint '127.0.0.1' $port $systemIdentifier 'Target' $target
    }
    $null = Invoke-M1Process $dotnet @('exec', $fixture, $approval, 'create-tls', $systemIdentifier,
        $dataDirectory, $rootCertificatePath) 'Creating the isolated cluster TLS identity'
    [Finvia.BackupNative.FsGuard]::AssertNoReparsePoint($rootCertificatePath)
    $trustAnchor = [IO.File]::Open($rootCertificatePath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    $null = Get-FinviaM1TrustAnchorPath $systemIdentifier $trustAnchor
    $rootCertificateHash = (Get-FileHash -LiteralPath $rootCertificatePath -Algorithm SHA256).Hash.ToLowerInvariant()
    $config = @"

listen_addresses = '127.0.0.1'
port = $port
cluster_name = 'finvia-m1-$systemIdentifier'
ssl = on
ssl_cert_file = 'server.crt'
ssl_key_file = 'server.key'
logging_collector = on
password_encryption = 'scram-sha-256'
log_statement = 'none'
log_min_error_statement = 'panic'
statement_timeout = '60s'
lock_timeout = '10s'
"@
    [IO.File]::WriteAllText((Join-Path $dataDirectory 'pg_hba.conf'),
        'hostssl all all 127.0.0.1/32 scram-sha-256' + [Environment]::NewLine)
    [IO.File]::AppendAllText((Join-Path $dataDirectory 'postgresql.conf'), $config + [Environment]::NewLine)
    $serverArguments = ConvertTo-FinviaArgumentString -Arguments @('-D', $dataDirectory, '-h', '127.0.0.1', '-p', [string]$port)
    $postmaster = [Finvia.BackupNative.JobContainedProcess]::Start($pg.postgres, $serverArguments)
    $postmaster.CloseStdin()
    Wait-M1OwnedCluster

    $phase = 'creating separated roles and the synthetic source'
    $databases = @($source)
    if ($kernel) {
        $reference = "finvia_m1_kernel_reference_$kernelRunId"
        $databases += $reference
    }
    $createDatabases = foreach ($database in $databases) {
        @"
CREATE DATABASE $database WITH TEMPLATE template0 OWNER finvia_owner ALLOW_CONNECTIONS false;
BEGIN;
SET LOCAL ROLE finvia_owner;
REVOKE ALL ON DATABASE $database FROM PUBLIC;
RESET ROLE;
ALTER DATABASE $database WITH ALLOW_CONNECTIONS true;
COMMIT;
"@
    }
    $setup = @"
BEGIN;
CREATE ROLE finvia_owner LOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD '$ownerPassword';
CREATE ROLE finvia_app LOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD '$appPassword';
COMMIT;
$($createDatabases -join [Environment]::NewLine)
"@
    $null = Invoke-M1AdminSql 'postgres' $setup $phase
    $setup = $null
    $null = Invoke-M1AdminSql $source 'ALTER SCHEMA public OWNER TO finvia_owner;' $phase

    if ($kernel) {
        $phase = 'deriving the schema from migrations on the independent kernel reference'
        $null = Invoke-M1AdminSql $reference 'ALTER SCHEMA public OWNER TO finvia_owner;' $phase
        $referenceMigration = Invoke-M1Application $reference 'finvia_owner' $ownerPassword @(
            $fixture, $approval, 'migrate-reference', $kernelRunId)
        if ($referenceMigration.ExitCode -ne 0) { throw "M1 schema reference migration failed (exit $($referenceMigration.ExitCode))." }
        $catalogQuery = [IO.File]::ReadAllText((Join-Path $root 'scripts/FinviaPostgresM1Catalog.sql'))
        $expectedSchema = Read-M1KernelSchema $reference $catalogQuery 'Reading the migration-derived reference schema'
    }

    $phase = 'applying M1 migrations as the database owner'
    $migrationArgs = @($fixture, $approval, 'migrate')
    if ($kernel) { $migrationArgs += $kernelRunId }
    $migration = Invoke-M1Application $source 'finvia_owner' $ownerPassword $migrationArgs
    if ($migration.ExitCode -ne 0) { throw "M1 fixture migration failed (exit $($migration.ExitCode))." }
    if ($kernel) {
        $ownerPassword = $null
    } else {
        $phase = 'deriving clean migration reference catalogs before inserting fixture rows'
        $catalogQuery = [IO.File]::ReadAllText((Join-Path $root 'scripts/FinviaPostgresM1Catalog.sql'))
        $currentCatalogSha = Get-M1CatalogSha256 $source $catalogQuery
        $sourceCatalogSha = $currentCatalogSha
        if ($MigrationProfile -lt 6) {
            $referenceMigration = Invoke-M1Application $source 'finvia_owner' $ownerPassword @(
                $fixture, $approval, 'migrate-profile', [string]$MigrationProfile)
            if ($referenceMigration.ExitCode -ne 0) { throw "Clean migration profile $MigrationProfile failed." }
            $sourceCatalogSha = Get-M1CatalogSha256 $source $catalogQuery
            $phase = "verifying populated direct upgrade from profile $MigrationProfile"
            $prepared = Invoke-M1Application $source 'finvia_owner' $ownerPassword @(
                $fixture, $approval, 'prepare-populated-migrations', [string]$MigrationProfile)
            $script:m1MarkerSequence++
            Assert-FinviaM1MigrationMarker $prepared "M1_POPULATED_PROFILE: DirectUpgrade=$MigrationProfile->6" `
                -Operation 'prepare-populated-migrations' -Profile $MigrationProfile `
                -DiagnosticPath (Join-Path $diagnosticsDirectory "$($script:m1MarkerSequence.ToString('D2'))-prepare-populated-migrations-direct.marker.json") `
                -SecretsToRedact @($adminPassword, $ownerPassword, $appPassword)
            if ($MigrationProfile -eq 5) {
                $script:m1MarkerSequence++
                Assert-FinviaM1MigrationMarker $prepared 'M1_MIGRATION_ROLLBACK_CASES: historical=2 repair=4' `
                    -Operation 'prepare-populated-migrations' -Profile $MigrationProfile `
                    -DiagnosticPath (Join-Path $diagnosticsDirectory "$($script:m1MarkerSequence.ToString('D2'))-prepare-populated-migrations-rollback.marker.json") `
                    -SecretsToRedact @($adminPassword, $ownerPassword, $appPassword)
            }
        }
    }

    $phase = 'provisioning the existing M1 runtime privilege contract'
    $connect = if (-not $kernel) { "GRANT CONNECT ON DATABASE $source TO finvia_app;" }
    # PostgreSQL grants function EXECUTE to PUBLIC by default. Revoke it as the bootstrap owner.
    $controlAcl = if ($kernel) { 'REVOKE EXECUTE ON FUNCTION pg_catalog.pg_control_system() FROM PUBLIC;' }
    $auditTables = if (-not $kernel -and $MigrationProfile -eq 1) { 'public.plt_audit_event' }
        else { 'public.plt_audit_event, public.plt_audit_checkpoint' }
    $grants = @"
BEGIN;
$controlAcl
SET LOCAL ROLE finvia_owner;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO finvia_app;
GRANT SELECT, INSERT, UPDATE ON public.plt_company, public.plt_company_period,
    public.plt_statutory_parameter, public.plt_statutory_domain_record, public.sec_role,
    public.sec_role_permission, public.sec_user, public.sec_user_role, public.sec_session,
    public.plt_sequence, public.plt_command_idempotency, public.plt_outbox, public.plt_audit_chain TO finvia_app;
GRANT SELECT, INSERT ON $auditTables TO finvia_app;
REVOKE ALL ON FUNCTION public.plt_audit_event_append_only() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.plt_audit_event_append_only() TO finvia_owner, finvia_app;
$connect
COMMIT;
"@
    $null = Invoke-M1AdminSql $source $grants $phase

    if ($kernel) {
        $phase = 'admitting and running the isolated kernel test batch'
        Invoke-M1KernelBatch $catalogQuery $expectedSchema
    } else {
        $phase = 'checking the two synthetic audited companies'
        $seed = if ($MigrationProfile -lt 6) { $prepared }
            else { Invoke-M1Application $source 'finvia_app' $appPassword @($fixture, $approval, 'seed') }
        if ($seed.ExitCode -ne 0) { throw "Synthetic company seeding failed (exit $($seed.ExitCode))." }
        $seedIds = @($seed.StandardOutput -split '\r?\n' |
            Where-Object { $_ -clike 'M1_RECOVERY_COMPANY *' } |
            ForEach-Object { $_.Substring('M1_RECOVERY_COMPANY '.Length) })
        $inventorySql = @'
SELECT c.company_id || '|' || count(p.checkpoint_id)
FROM public.plt_company c LEFT JOIN public.plt_audit_checkpoint p ON p.company_id = c.company_id
GROUP BY c.company_id ORDER BY c.company_id;
'@
        $checkpointCount = if ($MigrationProfile -eq 1) { 0 } else { 1 }
        $profileInventorySql = if ($MigrationProfile -eq 1) {
            "SELECT company_id || '|0' FROM public.plt_company ORDER BY company_id;"
        } else { $inventorySql }
        $sourceInventory = Invoke-M1AdminSql $source $profileInventorySql 'Verifying the seeded inventory' -ReadOnly
        Assert-FinviaM1RecoveredCompanies -SeedIds $seedIds -RestoredRows @($sourceInventory.StandardOutput.Trim() -split '\r?\n') -ExpectedCheckpoints $checkpointCount

        $phase = 'publishing the shared-snapshot backup and trusted hashes'
        $backupArgs = @{
            Database = $source
            OutputDirectory = $backupDirectory
            PgPort = $port
            ExpectedIsolatedSystemIdentifier = $systemIdentifier
            IsolatedTrustAnchor = $trustAnchor
            AdminPassword = $adminSecret
            PsqlPath = $pg.psql
            PgDumpPath = $pg.pg_dump
            PgRestorePath = $pg.pg_restore
            ExpectedMigrationProfile = $MigrationProfile
            ExpectedSchemaCatalogSha256 = $sourceCatalogSha
        }
        $published = @(& (Join-Path $root 'scripts/New-FinviaPostgresConsistentBackup.ps1') @backupArgs)
        $trusted = Read-FinviaM1BackupMarker -OutputLines $published
        $bundles = @([IO.Directory]::GetDirectories($backupDirectory))
        if ($bundles.Count -ne 1) { throw 'Expected one published bundle in the new backup directory.' }
        $bundle = $bundles[0]
        $bundleName = Split-Path -Leaf $bundle
        [Finvia.BackupNative.FsGuard]::AssertExactRegularFilesInDirectory(
            $bundle, @("$bundleName.dump", "$bundleName.evidence.json", "$bundleName.manifest.json"))

        $phase = 'testing manifest rejection before restore'
        $restoreScript = Join-Path $root 'scripts/Test-FinviaPostgresRestore.ps1'
        $restoredEvidence = Join-Path $evidenceDirectory 'restored.evidence.json'
        $restoreArgs = @{
            BackupPath = Join-Path $bundle "$bundleName.dump"
            SourceEvidencePath = Join-Path $bundle "$bundleName.evidence.json"
            ManifestPath = Join-Path $bundle "$bundleName.manifest.json"
            ExpectedSourceDatabase = $source
            ExpectedSourceEvidenceSha256 = $trusted.sourceEvidenceSha256
            ExpectedArtifactSha256 = $trusted.archiveSha256
            ExpectedManifestSha256 = '0' * 64
            TargetDatabase = $target
            ConfirmDisposableRestore = "I_APPROVE_DISPOSABLE_RESTORE_ON_$target"
            PostgresPort = $port
            ExpectedIsolatedSystemIdentifier = $systemIdentifier
            IsolatedTrustAnchor = $trustAnchor
            AdminPassword = $adminSecret
            PostRestoreEvidenceOutputPath = $restoredEvidence
            PgRestorePath = $pg.pg_restore
            PsqlPath = $pg.psql
            ExpectedMigrationProfile = $MigrationProfile
            ExpectedSchemaCatalogSha256 = $sourceCatalogSha
        }
        $wrongManifestRejected = $false
        try { $null = & $restoreScript @restoreArgs }
        catch {
            if ($_.Exception.Message -cnotlike 'Manifest SHA-256 * does not match trusted ExpectedManifestSha256 *') { throw }
            $wrongManifestRejected = $true
        }
        $targetCount = Invoke-M1AdminSql 'postgres' "SELECT count(*) FROM pg_database WHERE datname = '$target';" 'Checking failed restore containment' -ReadOnly
        if (-not $wrongManifestRejected -or $targetCount.StandardOutput.Trim() -cne '0' -or (Test-Path -LiteralPath $restoredEvidence)) {
            throw 'Untrusted manifest preflight did not leave an absent target and no restored evidence.'
        }

        $phase = 'running the ownership-preserving guarded restore'
        $restoreArgs.ExpectedManifestSha256 = $trusted.manifestFileSha256
        $restored = @(& $restoreScript @restoreArgs)
        $expectedMarker = "POSTGRES_RESTORE_VERIFIED: db=$target sourceOrigin=BackupSnapshot restoredOrigin=PostRestoreVerification artifactSha256=$($trusted.archiveSha256) aggregateSha256=$($trusted.aggregateSha256)"
        $restoreMarkers = @($restored | Where-Object { $_ -clike 'POSTGRES_RESTORE_VERIFIED:*' })
        if ($restoreMarkers.Count -ne 1 -or $restoreMarkers[0] -cne $expectedMarker) {
            throw 'Guarded restore did not attest the published archive and aggregate hashes.'
        }
        [IO.File]::Copy($restoreArgs.SourceEvidencePath, (Join-Path $evidenceDirectory 'source.evidence.json'))
        [IO.File]::Copy($restoreArgs.ManifestPath, (Join-Path $evidenceDirectory 'backup.manifest.json'))

        $phase = 'verifying the admitted target and upgrading it as the isolated owner'
        $restoredInventory = Invoke-M1AdminSql $target $profileInventorySql 'Verifying the restored inventory' -ReadOnly
        Assert-FinviaM1RecoveredCompanies -SeedIds $seedIds -RestoredRows @($restoredInventory.StandardOutput.Trim() -split '\r?\n') -ExpectedCheckpoints $checkpointCount
        $preUpgradePath = Join-Path $evidenceDirectory 'admitted.evidence.json'
        $beforeUpgrade = Write-M1ProfileEvidence $preUpgradePath $MigrationProfile $sourceCatalogSha
        if ($beforeUpgrade.aggregateSha256 -cne $trusted.aggregateSha256) { throw 'Admitted target data differs from the verified restore.' }

        if ($MigrationProfile -lt 6) {
            $upgraded = Invoke-M1Application $target 'finvia_owner' $ownerPassword @(
                $fixture, $approval, 'upgrade-restored-prior', [string]$MigrationProfile)
            $script:m1MarkerSequence++
            Assert-FinviaM1MigrationMarker $upgraded "M1_RESTORED_PRIOR_UPGRADE: from=$MigrationProfile to=6 preserved=true" `
                -Operation 'upgrade-restored-prior' -Profile $MigrationProfile `
                -DiagnosticPath (Join-Path $diagnosticsDirectory "$($script:m1MarkerSequence.ToString('D2'))-upgrade-restored-prior.marker.json") `
                -SecretsToRedact @($adminPassword, $ownerPassword, $appPassword)
        } else {
            $upgraded = Invoke-M1Application $target 'finvia_owner' $ownerPassword @($fixture, $approval, 'verify-restored-current')
            if ($upgraded.ExitCode -ne 0) { throw 'Reapplying the current profile failed.' }
        }
        $ownerPassword = $null
        if ($MigrationProfile -eq 1) {
            # This was created by the upgrade. Every pre-existing grant is verified below.
            $null = Invoke-M1AdminSql $target (
                'BEGIN; SET LOCAL ROLE finvia_owner; GRANT SELECT, INSERT ON public.plt_audit_checkpoint TO finvia_app; COMMIT;'
            ) 'Provisioning the newly created checkpoint table'
        }
        $upgradedEvidence = Join-Path $evidenceDirectory 'upgraded.evidence.json'
        $afterUpgrade = Write-M1ProfileEvidence $upgradedEvidence 6 $currentCatalogSha
        Assert-FinviaM1UpgradedEvidence $beforeUpgrade $afterUpgrade $MigrationProfile

        $phase = 'verifying every upgraded company in strict read-only mode'
        $upgradedInventory = Invoke-M1AdminSql $target $inventorySql 'Verifying the upgraded inventory' -ReadOnly
        Assert-FinviaM1RecoveredCompanies -SeedIds $seedIds -RestoredRows @($upgradedInventory.StandardOutput.Trim() -split '\r?\n') -ExpectedCheckpoints $checkpointCount
        $audits = @(foreach ($companyId in $seedIds) {
            $audit = Invoke-M1Application $target 'finvia_app' $appPassword @($fixture, $approval, 'audit', $companyId) -ReadOnly
            Assert-FinviaM1StrictAudit -Result $audit -Target $target -CompanyId $companyId -ExpectedCheckpoints $checkpointCount
        })
        if ($audits.Count -ne 2) { throw 'Expected exactly two strict audit verification results.' }
        $report = [ordered]@{
            requirement = 'NFR-DAT-05'
            capturedAtUtc = [DateTimeOffset]::UtcNow.ToString('o')
            systemIdentifier = $systemIdentifier
            trustAnchorSha256 = $rootCertificateHash
            serverPort = $port
            sourceDatabase = $source
            targetDatabase = $target
            profile = $MigrationProfile
            currentProfile = 6
            sourceCatalogSha256 = $sourceCatalogSha
            currentCatalogSha256 = $currentCatalogSha
            directUpgradeVerified = [bool]($MigrationProfile -lt 6)
            rollbackCases = if ($MigrationProfile -eq 5) { 6 } else { 0 }
            backup = $trusted
            guardedRestore = $expectedMarker
            restoredEvidenceSha256 = (Get-FileHash -LiteralPath $restoredEvidence -Algorithm SHA256).Hash.ToLowerInvariant()
            admittedEvidenceSha256 = (Get-FileHash -LiteralPath $preUpgradePath -Algorithm SHA256).Hash.ToLowerInvariant()
            upgradedEvidenceSha256 = (Get-FileHash -LiteralPath $upgradedEvidence -Algorithm SHA256).Hash.ToLowerInvariant()
            wrongManifestRejectedBeforeTargetCreation = $wrongManifestRejected
            totalCompanies = $seedIds.Count
            validChains = $audits.Count
            invalidChains = 0
            executionErrors = 0
            skippedCompanies = 0
            audits = $audits
        }
    }
}
catch {
    $failure = $_
    Write-Warning "Isolated M1 verification failed while $phase."
}
finally {
    if ($null -ne $postmaster) {
        try { Stop-M1OwnedCluster }
        catch {
            if ($null -eq $failure) { $failure = $_ }
            Write-Warning "Isolated cluster shutdown failed. Inspect the owned run directory '$RunDirectory'."
        }
    }
    if ($null -ne $trustAnchor) { $trustAnchor.Dispose() }
    if ($null -ne $adminSecret) { $adminSecret.Dispose() }
    $adminPassword = $ownerPassword = $appPassword = $setup = $null
}

if ($null -ne $failure) { throw $failure }
if ($kernel) {
    Write-Output "POSTGRES_M1_KERNEL_PASSED: Passed=5 Failed=0 Skipped=0 cluster=$systemIdentifier run=$kernelRunId evidence=$evidenceDirectory"
    return
}
[Finvia.BackupNative.FsGuard]::WriteCreateOnlyUtf8File(
    (Join-Path $evidenceDirectory 'recovery-summary.json'), ($report | ConvertTo-Json -Depth 8))
Write-Output "POSTGRES_M1_RECOVERY_PASSED: Profile=$MigrationProfile Current=6 ValidChains=2/2 InvalidChains=0 ExecutionErrors=0 SkippedCompanies=0 evidence=$evidenceDirectory"
