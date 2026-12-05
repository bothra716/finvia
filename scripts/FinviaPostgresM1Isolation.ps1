#requires -Version 5.1

function Get-FinviaM1MigrationIds {
    @(
        '20261130122056_InitialCreate',
        '20261130130343_AddAuditCheckpoint',
        '20261130134050_AddStatutoryParameterRangeChecks',
        '20261201131502_AddSessionFamilyId',
        '20261201134444_AddCommandIdempotencyRequestHash',
        '20261205100000_RepairLegacySessionFamilies'
    )
}

function Assert-FinviaM1ProfileContract {
    param([int]$Profile, [string]$CatalogSha256, [string]$SystemIdentifier)

    if ($Profile -eq 0) {
        if ($CatalogSha256 -ne '' -or $SystemIdentifier -ne '') {
            throw 'This recovery requires an explicit PostgreSQL migration profile and trusted schema catalog SHA-256.'
        }
        return
    }
    if ($Profile -lt 1 -or $Profile -gt 6) { throw 'Unsupported PostgreSQL migration profile.' }
    if ($Profile -ne 6 -and $SystemIdentifier -eq '') {
        throw 'Only the guarded isolated PostgreSQL workflow can select a prior migration profile.'
    }
    if ($CatalogSha256 -cnotmatch '\A[0-9a-f]{64}\z') {
        throw 'The PostgreSQL migration profile requires a trusted lowercase schema catalog SHA-256.'
    }
}

function Assert-FinviaM1CatalogEvidence {
    param($Evidence, [string]$ExpectedSha256, [string]$Label)

    $receipt = if ($Evidence -is [System.Collections.IDictionary]) { $Evidence['schemaCatalogSha256'] }
        else { $property = $Evidence.PSObject.Properties['schemaCatalogSha256']; if ($null -ne $property) { $property.Value } }
    if ($receipt -isnot [string] -or $receipt -cnotmatch '\A[0-9a-f]{64}\z' -or $receipt -cne $ExpectedSha256) {
        throw "$Label schema catalog does not match the independently trusted SHA-256."
    }
}

function Get-ExpectedM1Tables {
    param([int]$Profile = 0)

    $tables = @(
        '__EFMigrationsHistory',
        'plt_audit_chain',
        'plt_audit_checkpoint',
        'plt_audit_event',
        'plt_command_idempotency',
        'plt_company',
        'plt_company_period',
        'plt_outbox',
        'plt_sequence',
        'plt_statutory_domain_record',
        'plt_statutory_parameter',
        'sec_role',
        'sec_role_permission',
        'sec_session',
        'sec_user',
        'sec_user_role'
    )
    $tables | Where-Object { $Profile -ne 1 -or $_ -cne 'plt_audit_checkpoint' }
}

function Confirm-FinviaM1RecoveryApproval {
    param([string]$Confirmation)

    $approval = 'I_APPROVE_M1_RECOVERY_ON_NEW_55433_CLUSTER'
    if ($Confirmation -cne $approval) {
        throw "Isolated M1 PostgreSQL recovery requires explicit approval '$approval'."
    }
    return $approval
}

function Confirm-FinviaM1KernelApproval {
    param([string]$Confirmation)

    $approval = 'I_APPROVE_M1_KERNEL_ON_NEW_55434_CLUSTER'
    if ($Confirmation -cne $approval) {
        throw "Isolated M1 PostgreSQL kernel verification requires explicit approval '$approval'."
    }
    return $approval
}

function Assert-FinviaPostgresM1Endpoint {
    param(
        [string]$Address,
        [int]$Port,
        [string]$SystemIdentifier,
        [ValidateSet('Source', 'Target')][string]$Purpose,
        [string]$Database
    )

    if ($Address -cne '127.0.0.1') { throw 'PostgreSQL address must be 127.0.0.1.' }
    if ($SystemIdentifier -ceq '') {
        if ($Port -ne 5432) { throw 'The ordinary PostgreSQL workflow requires 127.0.0.1:5432.' }
        return
    }
    if ($Port -ne 55433) { throw 'Isolated M1 recovery requires 127.0.0.1:55433.' }
    if ($SystemIdentifier -cnotmatch '\A[1-9][0-9]{0,19}\z') { throw 'Invalid isolated PostgreSQL system identifier.' }
    if ($SystemIdentifier -cin @('7674901020418522016', '7715034975659633288')) {
        throw 'Isolated M1 recovery refuses a protected cluster system identifier.'
    }
    $allowed = if ($Purpose -ceq 'Source') { 'finvia_m1_acceptance_source' } else { 'finvia_ag01_verify_m1_acceptance' }
    if ($Database -cne $allowed) { throw "Isolated M1 recovery requires the dedicated $Purpose database '$allowed'." }
}

function Assert-FinviaM1LibpqEnvironment {
    param([string[]]$VariableNames = @([Environment]::GetEnvironmentVariables('Process').Keys))

    foreach ($name in $VariableNames) {
        if (($name -like 'PG*' -and $name -ine 'PGPASSWORD') -or $name -like 'FINVIA_MOCK_*') {
            throw "Isolated M1 recovery refuses inherited connection or test override '$name'."
        }
    }
}

function Get-FinviaM1TrustAnchorPath {
    param([string]$SystemIdentifier, [IO.FileStream]$TrustAnchor)

    if ($SystemIdentifier -cnotmatch '\A[1-9][0-9]{0,19}\z' -or $null -eq $TrustAnchor -or
        -not $TrustAnchor.CanRead -or $TrustAnchor.CanWrite -or $TrustAnchor.Length -lt 1 -or $TrustAnchor.Length -gt 8192) {
        throw 'Isolated M1 recovery requires the locked trust anchor for the expected cluster.'
    }
    $path = $TrustAnchor.Name
    if ($path -cnotmatch '\A[A-Za-z]:\\[^"\r\n]+\z') {
        throw 'The isolated trust anchor must be a local Windows file.'
    }
    $TrustAnchor.Position = 0
    $reader = [IO.StreamReader]::new($TrustAnchor, [Text.Encoding]::ASCII, $false, 4096, $true)
    try { $pem = $reader.ReadToEnd() }
    finally { $reader.Dispose() }
    if ($pem -cnotmatch '\A-----BEGIN CERTIFICATE-----\s+([A-Za-z0-9+/=\r\n]+)-----END CERTIFICATE-----\s*\z') {
        throw 'The isolated trust anchor must contain exactly one PEM certificate.'
    }
    $certificate = [Security.Cryptography.X509Certificates.X509Certificate2]::new([Convert]::FromBase64String($Matches[1]))
    try {
        if ($certificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false) -cne "finvia-m1-$SystemIdentifier" -or
            $certificate.Subject -cne $certificate.Issuer) {
            throw 'The isolated trust anchor does not attest the expected cluster system identifier.'
        }
    }
    finally { $certificate.Dispose() }
    return $path
}

function Get-FinviaM1ProvisioningPort {
    param([string]$Database, [string]$KernelRunId)

    if ($KernelRunId -cne '') {
        if ($KernelRunId -cnotmatch '\A[0-9a-f]{32}\z' -or $KernelRunId -ceq ('0' * 32) -or
            $Database -cnotin @('postgres', "finvia_m1_kernel_$KernelRunId", "finvia_m1_kernel_reference_$KernelRunId")) {
            throw 'Kernel provisioning requires its exact disposable run ID and database.'
        }
        return 55434
    }
    if ($Database -cnotin @('postgres', 'finvia_m1_acceptance_source', 'finvia_ag01_verify_m1_acceptance')) {
        throw 'The isolated trust anchor may only be used for the reserved M1 databases.'
    }
    return 55433
}

function Get-FinviaM1LibpqDatabase {
    param([string]$Database, [string]$SystemIdentifier, [IO.FileStream]$TrustAnchor, [string]$KernelRunId = '')

    if ($SystemIdentifier -ceq '') {
        if ($null -ne $TrustAnchor -or $KernelRunId -cne '') { throw 'A trust anchor requires an isolated M1 system identifier.' }
        return $Database
    }
    $port = Get-FinviaM1ProvisioningPort $Database $KernelRunId
    $rootPath = (Get-FinviaM1TrustAnchorPath $SystemIdentifier $TrustAnchor).Replace('\', '/').Replace("'", "\'")
    # Explicit libpq options bind each independent client before it sends any SQL.
    # GSS encryption can otherwise take precedence over certificate verification.
    return "host=127.0.0.1 hostaddr=127.0.0.1 port=$port user=postgres dbname=$Database sslmode=verify-full gssencmode=disable sslrootcert='$rootPath'"
}

function Get-FinviaM1IdentitySql {
    param(
        [ValidatePattern('\A[1-9][0-9]{0,19}\z')][string]$SystemIdentifier,
        [string]$Database,
        [string]$KernelRunId = ''
    )

    if ($SystemIdentifier -cnotmatch '\A[1-9][0-9]{0,19}\z' -or
        $SystemIdentifier -cin @('7674901020418522016', '7715034975659633288')) {
        throw 'Isolated M1 provisioning requires a non-protected PostgreSQL system identifier.'
    }
    $port = Get-FinviaM1ProvisioningPort $Database $KernelRunId
    # ON_ERROR_STOP makes false, NULL or a failed control query abort before the following SQL.
    # gset keeps the guard out of the evidence/marker output stream.
    @"
SELECT 1 / COALESCE((
    (SELECT system_identifier::text FROM pg_catalog.pg_control_system()) = '$SystemIdentifier'
    AND current_setting('cluster_name') = 'finvia-m1-$SystemIdentifier'
    AND current_database() = '$Database'
    AND current_user = 'postgres' AND session_user = current_user
    AND host(inet_server_addr()) = '127.0.0.1' AND inet_server_port() = $port
    AND current_setting('server_version_num')::integer BETWEEN 180000 AND 189999
    AND EXISTS (SELECT 1 FROM pg_catalog.pg_stat_ssl WHERE pid = pg_backend_pid() AND ssl)
)::integer, 0) AS isolated_identity_verified
\gset
"@
}
