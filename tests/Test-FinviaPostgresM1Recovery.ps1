#requires -Version 5.1
<#
.SYNOPSIS
    Runs one owner-approved PostgreSQL 18 NFR-DAT-05 clean-fixture recovery test.
.NOTES
    Each run initializes a new cluster on 127.0.0.1:55433. RunDirectory must be new.
    The test stops its own cluster and retains the run directory for review.
#>
[CmdletBinding()]
param(
    [string]$ConfirmIsolatedM1Recovery,
    [Parameter(Mandatory)][string]$PostgresBinDirectory,
    [Parameter(Mandatory)][string]$RunDirectory,
    [Parameter(DontShow)][switch]$SanitizedChild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'scripts/FinviaPostgresM1Isolation.ps1')
$approval = Confirm-FinviaM1RecoveryApproval $ConfirmIsolatedM1Recovery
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
    $arguments = @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $PSCommandPath,
        '-ConfirmIsolatedM1Recovery', $approval, '-PostgresBinDirectory', $PostgresBinDirectory,
        '-RunDirectory', $RunDirectory, '-SanitizedChild')
    $launch = @{
        FilePath = Join-Path $PSHOME 'powershell.exe'
        Arguments = ConvertTo-FinviaArgumentString -Arguments $arguments
        ChildEnvironment = $base
        WorkingDirectory = $root
    }
    $child = Invoke-FinviaSanitizedChildProcess @launch
    if ($child.StandardOutput.Trim()) { Write-Output $child.StandardOutput.TrimEnd() }
    $markers = @($child.StandardOutput -split '\r?\n' | Where-Object { $_ -clike 'POSTGRES_M1_RECOVERY_PASSED:*' })
    if ($child.ExitCode -ne 0 -or $markers.Count -ne 1) {
        throw "Isolated M1 recovery failed (exit $($child.ExitCode)). $($child.StandardError.Trim())"
    }
    return
}

Assert-FinviaM1LibpqEnvironment
if (Test-Path Env:PGPASSWORD) { throw 'The isolated recovery process refuses inherited PostgreSQL credentials.' }

$source = 'finvia_m1_acceptance_source'
$target = 'finvia_ag01_verify_m1_acceptance'
$port = 55433
$dataDirectory = Join-Path $RunDirectory 'pgdata'
$evidenceDirectory = Join-Path $RunDirectory 'evidence'
$backupDirectory = Join-Path $RunDirectory 'backup'
$rootCertificatePath = Join-Path $RunDirectory 'cluster-ca.pem'
$fixture = Join-Path $PSScriptRoot 'Fixtures/Finvia.PostgresM1RecoveryFixture/bin/Release/net10.0/Finvia.PostgresM1RecoveryFixture.dll'
$dotnet = (Get-Command dotnet.exe -CommandType Application | Select-Object -First 1).Source
$pg = @{}
foreach ($name in @('postgres', 'initdb', 'pg_controldata', 'psql', 'pg_dump', 'pg_restore')) {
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
        [hashtable]$ChildEnvironment = $base, [string]$Sql, [switch]$AllowFailure
    )

    $launch = @{
        FilePath = $File
        Arguments = ConvertTo-FinviaArgumentString -Arguments $Argv
        ChildEnvironment = $ChildEnvironment
        WorkingDirectory = $root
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
    param([string]$Database, [string]$Sql, [string]$Phase, [switch]$ReadOnly)

    $guard = Get-FinviaM1IdentitySql -SystemIdentifier $systemIdentifier -Database $Database
    $databaseArgument = Get-FinviaM1LibpqDatabase $Database $systemIdentifier $trustAnchor
    $commands = if ($ReadOnly) {
        @('BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;', $guard, 'SET LOCAL row_security = off;', $Sql, 'ROLLBACK;')
    } else { @($guard, $Sql) }
    $envForAdmin = $base.Clone()
    try {
        $envForAdmin.PGPASSWORD = $adminPassword
        $argv = @('-X', '-w', '-q', '-t', '-A', '-h', '127.0.0.1', '-p', [string]$port,
            '-U', 'postgres', '-d', $databaseArgument, '-v', 'ON_ERROR_STOP=1', '-f', '-')
        return Invoke-M1Process $pg.psql $argv $Phase -ChildEnvironment $envForAdmin -Sql ($commands -join [Environment]::NewLine)
    }
    finally { $envForAdmin.Clear() }
}

function Invoke-M1Application {
    param([string]$Database, [string]$Role, [string]$Password, [string[]]$Argv, [switch]$ReadOnly)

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
        $appEnvironment.FINVIA_M1_EXPECTED_SYSTEM_IDENTIFIER = $systemIdentifier
        $appEnvironment.Finvia__ConnectionString = $connection.ConnectionString
        return Invoke-M1Process $dotnet (@('exec') + $Argv) 'Isolated application operation' -ChildEnvironment $appEnvironment -AllowFailure
    }
    finally {
        $connection.Clear()
        $appEnvironment.Clear()
    }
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
                Assert-FinviaM1PostmasterPid -Lines $lines -DataDirectory $dataDirectory -ExpectedProcessId $postmaster.ProcessId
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
catch { throw 'Port 55433 is already in use or unavailable. Use a fresh isolated environment.' }
finally { $listener.Stop() }

[Finvia.BackupNative.FsGuard]::NewRestrictedDirectoryExclusive($RunDirectory)
[Finvia.BackupNative.FsGuard]::NewRestrictedDirectoryExclusive($evidenceDirectory)
[Finvia.BackupNative.FsGuard]::NewRestrictedDirectoryExclusive($backupDirectory)

$adminPassword = New-M1Password
$ownerPassword = New-M1Password
$appPassword = New-M1Password
$adminSecret = ConvertTo-SecureString $adminPassword -AsPlainText -Force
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
    Assert-FinviaPostgresM1Endpoint '127.0.0.1' $port $systemIdentifier 'Source' $source
    Assert-FinviaPostgresM1Endpoint '127.0.0.1' $port $systemIdentifier 'Target' $target
    $null = Invoke-M1Process $dotnet @('exec', $fixture, $approval, 'create-tls', $systemIdentifier,
        $dataDirectory, $rootCertificatePath) 'Creating the isolated cluster TLS identity'
    [Finvia.BackupNative.FsGuard]::AssertNoReparsePoint($rootCertificatePath)
    $trustAnchor = [IO.File]::Open($rootCertificatePath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    $null = Get-FinviaM1TrustAnchorPath $systemIdentifier $trustAnchor
    $rootCertificateHash = (Get-FileHash -LiteralPath $rootCertificatePath -Algorithm SHA256).Hash.ToLowerInvariant()
    $config = @"

listen_addresses = '127.0.0.1'
port = 55433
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
    $serverArguments = ConvertTo-FinviaArgumentString -Arguments @('-D', $dataDirectory, '-h', '127.0.0.1', '-p', '55433')
    $postmaster = [Finvia.BackupNative.JobContainedProcess]::Start($pg.postgres, $serverArguments)
    $postmaster.CloseStdin()
    Wait-M1OwnedCluster

    $phase = 'creating separated roles and the synthetic source'
    $setup = @"
BEGIN;
CREATE ROLE finvia_owner LOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD '$ownerPassword';
CREATE ROLE finvia_app LOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD '$appPassword';
COMMIT;
CREATE DATABASE finvia_m1_acceptance_source WITH TEMPLATE template0 OWNER finvia_owner ALLOW_CONNECTIONS false;
BEGIN;
SET LOCAL ROLE finvia_owner;
REVOKE ALL ON DATABASE finvia_m1_acceptance_source FROM PUBLIC;
RESET ROLE;
ALTER DATABASE finvia_m1_acceptance_source WITH ALLOW_CONNECTIONS true;
COMMIT;
"@
    $null = Invoke-M1AdminSql 'postgres' $setup $phase
    $setup = $null
    $null = Invoke-M1AdminSql $source 'ALTER SCHEMA public OWNER TO finvia_owner;' $phase

    $phase = 'applying M1 migrations as the database owner'
    $migration = Invoke-M1Application $source 'finvia_owner' $ownerPassword @($fixture, $approval, 'migrate')
    if ($migration.ExitCode -ne 0) { throw "M1 fixture migration failed (exit $($migration.ExitCode))." }
    $ownerPassword = $null

    $phase = 'provisioning the existing M1 runtime privilege contract'
    $grants = @'
BEGIN;
SET LOCAL ROLE finvia_owner;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO finvia_app;
GRANT SELECT, INSERT, UPDATE ON public.plt_company, public.plt_company_period,
    public.plt_statutory_parameter, public.plt_statutory_domain_record, public.sec_role,
    public.sec_role_permission, public.sec_user, public.sec_user_role, public.sec_session,
    public.plt_sequence, public.plt_command_idempotency, public.plt_outbox, public.plt_audit_chain TO finvia_app;
GRANT SELECT, INSERT ON public.plt_audit_event, public.plt_audit_checkpoint TO finvia_app;
REVOKE ALL ON FUNCTION public.plt_audit_event_append_only() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.plt_audit_event_append_only() TO finvia_owner, finvia_app;
GRANT CONNECT ON DATABASE finvia_m1_acceptance_source TO finvia_app;
COMMIT;
'@
    $null = Invoke-M1AdminSql $source $grants $phase

    $phase = 'seeding two audited companies through the application'
    $seed = Invoke-M1Application $source 'finvia_app' $appPassword @($fixture, $approval, 'seed')
    if ($seed.ExitCode -ne 0) { throw "Synthetic company seeding failed (exit $($seed.ExitCode))." }
    $seedIds = @($seed.StandardOutput -split '\r?\n' |
        Where-Object { $_ -clike 'M1_RECOVERY_COMPANY *' } |
        ForEach-Object { $_.Substring('M1_RECOVERY_COMPANY '.Length) })
    $inventorySql = @'
SELECT c.company_id || '|' || count(p.checkpoint_id)
FROM public.plt_company c LEFT JOIN public.plt_audit_checkpoint p ON p.company_id = c.company_id
GROUP BY c.company_id ORDER BY c.company_id;
'@
    $sourceInventory = Invoke-M1AdminSql $source $inventorySql 'Verifying the seeded inventory' -ReadOnly
    Assert-FinviaM1RecoveredCompanies -SeedIds $seedIds -RestoredRows @($sourceInventory.StandardOutput.Trim() -split '\r?\n')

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

    $phase = 'verifying every restored company in strict read-only mode'
    $restoredInventory = Invoke-M1AdminSql $target $inventorySql 'Verifying the restored inventory' -ReadOnly
    Assert-FinviaM1RecoveredCompanies -SeedIds $seedIds -RestoredRows @($restoredInventory.StandardOutput.Trim() -split '\r?\n')
    $audits = @(foreach ($companyId in $seedIds) {
        $audit = Invoke-M1Application $target 'finvia_app' $appPassword @($fixture, $approval, 'audit', $companyId) -ReadOnly
        Assert-FinviaM1StrictAudit -Result $audit -Target $target -CompanyId $companyId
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
        backup = $trusted
        guardedRestore = $expectedMarker
        restoredEvidenceSha256 = (Get-FileHash -LiteralPath $restoredEvidence -Algorithm SHA256).Hash.ToLowerInvariant()
        wrongManifestRejectedBeforeTargetCreation = $wrongManifestRejected
        totalCompanies = $seedIds.Count
        validChains = $audits.Count
        invalidChains = 0
        executionErrors = 0
        skippedCompanies = 0
        audits = $audits
    }
}
catch {
    $failure = $_
    Write-Warning "Isolated M1 recovery failed while $phase."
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
    $adminSecret.Dispose()
    $adminPassword = $ownerPassword = $appPassword = $setup = $null
}

if ($null -ne $failure) { throw $failure }
[Finvia.BackupNative.FsGuard]::WriteCreateOnlyUtf8File(
    (Join-Path $evidenceDirectory 'recovery-summary.json'), ($report | ConvertTo-Json -Depth 8))
Write-Output "POSTGRES_M1_RECOVERY_PASSED: ValidChains=2/2 InvalidChains=0 ExecutionErrors=0 SkippedCompanies=0 evidence=$evidenceDirectory"
