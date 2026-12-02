#requires -Version 5.1
<#
.SYNOPSIS
    Guarded owner-executed PostgreSQL backup restore verification into a new disposable database.

.DESCRIPTION
    BR-01..BR-05 & BR-11 compliant:
    - Refuses protected databases and requires finvia_ag01_verify naming convention + exact authorization token.
    - Requires 127.0.0.1:5432 and verifies actual connected server address and port.
    - Requires independently trusted -ExpectedArtifactSha256, verifies source archive and manifest,
      stages a temporary copy and verifies staging SHA-256 immediately before pg_restore (source untouched).
    - Uses parameterized psql variables (-v) with zero SQL string interpolation.
    - Collects full read-only restored evidence via Get-FinviaPostgresBackupEvidence.ps1 and compares
      exact 16-table digest inventory + complete security metadata against -SourceEvidencePath.
    - Note on pg_dump scope: pg_dump (custom format) preserves in-database schema, table, column,
      function, default-privilege, RLS/FORCE RLS, policy, trigger, and ACL metadata, whereas
      cluster-wide metadata (pg_roles definitions, role memberships, pg_hba.conf, cluster GUCs)
      is NOT preserved by pg_dump and must be provisioned at the cluster level.
    - Emits POSTGRES_RESTORE_VERIFIED only after all assertions pass; never auto-drops on failure.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BackupPath,

    [Parameter(Mandatory)][string]$ManifestPath,

    [Parameter(Mandatory)][string]$SourceEvidencePath,

    [Parameter(Mandatory)][string]$ExpectedSourceDatabase,

    [Parameter(Mandatory)][string]$ExpectedSourceEvidenceSha256,

    [Parameter(Mandatory)][string]$ExpectedArtifactSha256,

    [Parameter(Mandatory)][string]$TargetDatabase,

    [Parameter(Mandatory)][string]$ConfirmDisposableRestore,

    [string]$PostgresHost = '127.0.0.1',

    [int]$PostgresPort = 5432,

    [string]$AdminUser = 'postgres',

    [string]$ExpectedServerAddr = '127.0.0.1',

    [string]$ExpectedRuntimeRole = 'finvia_app',

    [switch]$RemappedOwner,

    [string]$PostRestoreEvidenceOutputPath = '',

    [securestring]$AdminPassword,

    [string]$PsqlPath = 'C:\Program Files\PostgreSQL\18\bin\psql.exe',

    [string]$PgRestorePath = 'C:\Program Files\PostgreSQL\18\bin\pg_restore.exe',

    [string]$CreateDbPath = 'C:\Program Files\PostgreSQL\18\bin\createdb.exe',

    [string]$SqliteAssemblyPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$evidenceScriptPath = Join-Path $PSScriptRoot 'Get-FinviaPostgresBackupEvidence.ps1'
if (-not (Test-Path -LiteralPath $evidenceScriptPath -PathType Leaf)) {
    throw "Missing evidence collector script at '$evidenceScriptPath'."
}
$savedPsqlPath = $PsqlPath
$savedExpectedServerAddr = $ExpectedServerAddr
. $evidenceScriptPath
$PsqlPath = $savedPsqlPath
$ExpectedServerAddr = $savedExpectedServerAddr

function Assert-DisposableRestoreTarget {
    param(
        [Parameter(Mandatory)][string]$DatabaseName,
        [Parameter(Mandatory)][string]$AuthorizationToken
    )

    $protected = @('finvia_test', 'finvia_restore_check', 'finvia_disposable_m1', 'finvia_ag01_verify_20261202', 'postgres', 'template0', 'template1')
    if ([string]::IsNullOrWhiteSpace($DatabaseName) -or ($protected -contains $DatabaseName.ToLowerInvariant())) {
        throw "Refusing protected or empty target database '$DatabaseName'."
    }

    if ($DatabaseName -cnotmatch '^finvia_ag01_verify(_[a-z0-9_]+)?$' -or $DatabaseName.Length -gt 63) {
        throw "Target database '$DatabaseName' must match '^finvia_ag01_verify(_[a-z0-9_]+)?$'."
    }

    $expectedAuth = "I_APPROVE_DISPOSABLE_RESTORE_ON_$DatabaseName"
    if ($AuthorizationToken -cne $expectedAuth) {
        throw "Refusing restore without exact authorization token '$expectedAuth'."
    }
}

function Assert-RestrictedStagingDirectoryAcl {
    param([Parameter(Mandatory)][string]$Path)

    Assert-NoReparsePoint -PathToCheck $Path
    $currentUserSid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User
    $actualAcl = [System.IO.Directory]::GetAccessControl($Path)
    if (-not $actualAcl.AreAccessRulesProtected) {
        throw "Staging directory '$Path' must disable ACL inheritance."
    }

    $rules = @($actualAcl.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier]))
    if ($rules.Count -eq 0) {
        throw "Staging directory '$Path' has no access rules."
    }

    foreach ($rule in $rules) {
        if ($rule.IsInherited) {
            throw "Staging directory '$Path' contains inherited ACL rule for '$($rule.IdentityReference)'."
        }
        if ($rule.IdentityReference -ne $currentUserSid) {
            throw "Staging directory '$Path' grants unexpected ACL access to '$($rule.IdentityReference)' (expected only '$currentUserSid')."
        }
        if ($rule.AccessControlType -ne [System.Security.AccessControl.AccessControlType]::Allow) {
            throw "Staging directory '$Path' contains non-Allow ACL rule."
        }
    }
}

function New-RestrictedStagingDirectory {
    param([Parameter(Mandatory)][string]$Path)

    [Finvia.BackupNative.FsGuard]::NewRestrictedDirectoryExclusive($Path)
}

function Get-FileSha256Hex {
    param([Parameter(Mandatory)][string]$Path)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $hash = $sha.ComputeHash($stream)
        return ([System.BitConverter]::ToString($hash)).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $stream.Dispose()
        $sha.Dispose()
    }
}

function ConvertTo-CanonicalMetadataJson {
    param($Value)
    return ($Value | ConvertTo-Json -Depth 12 -Compress)
}

function Test-DigestInventory {
    param(
        [Parameter(Mandatory)]$Digests,
        [Parameter(Mandatory)][string]$Label
    )

    $expectedTables = @(Get-ExpectedM1Tables | Sort-Object)
    $list = @($Digests)
    if ($list.Count -ne $expectedTables.Count) {
        throw "$Label table digest count mismatch: expected $($expectedTables.Count), actual $($list.Count)."
    }

    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
    $byName = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([System.StringComparer]::Ordinal)

    foreach ($item in $list) {
        $tbl = [string]$item.tableName
        if ([string]::IsNullOrWhiteSpace($tbl)) {
            throw "$Label contains a digest record with empty tableName."
        }
        if (-not $seen.Add($tbl)) {
            throw "$Label contains duplicate digest record for '$tbl'."
        }
        $countVal = [long]$item.rowCount
        if ($countVal -lt 0 -or ([double]$item.rowCount -ne [double]$countVal)) {
            throw "$Label contains invalid rowCount '$($item.rowCount)' for '$tbl'."
        }
        $hashVal = [string]$item.sha256
        if ($hashVal -cnotmatch '^[0-9a-f]{64}$') {
            throw "$Label contains malformed SHA-256 '$hashVal' for '$tbl'."
        }
        $byName[$tbl] = $item
    }

    $actualNames = @($byName.Keys | Sort-Object)
    for ($i = 0; $i -lt $expectedTables.Count; $i++) {
        if ($actualNames[$i] -cne $expectedTables[$i]) {
            throw "$Label table digest inventory mismatch: expected '$($expectedTables[$i])', actual '$($actualNames[$i])'."
        }
    }

    $canonicalLines = @($expectedTables | ForEach-Object {
            $d = $byName[$_]
            "{0}:{1}:{2}" -f $_, [long]$d.rowCount, [string]$d.sha256
        })
    $aggregate = Get-Sha256HexFromString -Text ($canonicalLines -join "`n")

    return [pscustomobject]@{
        ByName    = $byName
        Aggregate = $aggregate
    }
}

function Test-SecurityMetadataMatch {
    param(
        [Parameter(Mandatory)]$SourceSec,
        [Parameter(Mandatory)]$RestoredSec,
        [Parameter(Mandatory)][string]$ExpectedRuntimeRole,
        [bool]$IsRemappedMode = $false
    )

    if (-not $IsRemappedMode) {
        $srcSchema = ConvertTo-CanonicalMetadataJson $SourceSec.schemaOwnership
        $rstSchema = ConvertTo-CanonicalMetadataJson $RestoredSec.schemaOwnership
        if ($srcSchema -cne $rstSchema) {
            throw "Schema ownership/ACL mismatch: source=$srcSchema restored=$rstSchema"
        }
    }

    $expectedTenant = @(
        'plt_audit_chain', 'plt_audit_checkpoint', 'plt_audit_event',
        'plt_command_idempotency', 'plt_company', 'plt_company_period',
        'plt_outbox', 'plt_sequence', 'plt_statutory_domain_record',
        'plt_statutory_parameter', 'sec_role', 'sec_role_permission',
        'sec_session', 'sec_user_role'
    )

    $srcTables = @($SourceSec.tables | Sort-Object -Property tableName)
    $rstTables = @($RestoredSec.tables | Sort-Object -Property tableName)
    if ($srcTables.Count -ne $rstTables.Count) {
        throw "Table metadata count mismatch: source=$($srcTables.Count) restored=$($rstTables.Count)."
    }

    if (-not $IsRemappedMode) {
        foreach ($tblEntry in $rstTables) {
            $aclParts = @([string]$tblEntry.acl -split ',')
            foreach ($part in $aclParts) {
                if ($part -cmatch ("^" + [regex]::Escape($ExpectedRuntimeRole) + "=[^/]*d")) {
                    throw "Runtime role '$ExpectedRuntimeRole' holds unexpected DELETE privilege on '$($tblEntry.tableName)' ($part)."
                }
            }
        }
    }

    $rstTableMap = @{}
    for ($i = 0; $i -lt $srcTables.Count; $i++) {
        $s = $srcTables[$i]
        $r = $rstTables[$i]
        $rstTableMap[[string]$r.tableName] = $r

        if ([string]$s.tableName -cne [string]$r.tableName) {
            throw "Table metadata name mismatch: source='$($s.tableName)' restored='$($r.tableName)'."
        }
        if ([bool]$s.rowSecurityEnabled -ne [bool]$r.rowSecurityEnabled -or
            [bool]$s.forceRowSecurity -ne [bool]$r.forceRowSecurity) {
            throw "RLS flag mismatch on '$($r.tableName)': source=($($s.rowSecurityEnabled),$($s.forceRowSecurity)) restored=($($r.rowSecurityEnabled),$($r.forceRowSecurity))."
        }
        if (-not $IsRemappedMode) {
            if ([string]$s.owner -cne [string]$r.owner) {
                throw "Table owner mismatch on '$($r.tableName)': source='$($s.owner)' restored='$($r.owner)'."
            }
            if ([string]$s.acl -cne [string]$r.acl) {
                throw "Table ACL mismatch on '$($r.tableName)': source='$($s.acl)' restored='$($r.acl)'."
            }
        }
    }

    foreach ($tenantTbl in $expectedTenant) {
        if (-not $rstTableMap.ContainsKey($tenantTbl)) {
            throw "Missing tenant table '$tenantTbl' in restored metadata."
        }
        $entry = $rstTableMap[$tenantTbl]
        if (-not ([bool]$entry.rowSecurityEnabled) -or -not ([bool]$entry.forceRowSecurity)) {
            throw "Missing ENABLE/FORCE ROW LEVEL SECURITY on '$tenantTbl'."
        }
    }

    if (-not $IsRemappedMode) {
        $srcColAcls = ConvertTo-CanonicalMetadataJson @($SourceSec.columnAcls | Sort-Object tableName, columnName)
        $rstColAcls = ConvertTo-CanonicalMetadataJson @($RestoredSec.columnAcls | Sort-Object tableName, columnName)
        if ($srcColAcls -cne $rstColAcls) {
            throw "Column ACL mismatch between source and restored databases."
        }

        $srcDefPriv = ConvertTo-CanonicalMetadataJson @($SourceSec.defaultPrivileges | Sort-Object roleName, schemaName, objType)
        $rstDefPriv = ConvertTo-CanonicalMetadataJson @($RestoredSec.defaultPrivileges | Sort-Object roleName, schemaName, objType)
        if ($srcDefPriv -cne $rstDefPriv) {
            throw "Default privileges mismatch between source and restored databases."
        }
    }

    $srcFuncs = @($SourceSec.functions | Sort-Object functionName, identityArgs)
    $rstFuncs = @($RestoredSec.functions | Sort-Object functionName, identityArgs)
    if ($srcFuncs.Count -ne $rstFuncs.Count) {
        throw "Function count mismatch: source=$($srcFuncs.Count) restored=$($rstFuncs.Count)."
    }
    $hasAppendOnlyFn = $false
    for ($i = 0; $i -lt $srcFuncs.Count; $i++) {
        $sf = $srcFuncs[$i]
        $rf = $rstFuncs[$i]
        if ([string]$rf.functionName -eq 'plt_audit_event_append_only') {
            $hasAppendOnlyFn = $true
        }
        if ([string]$sf.functionName -cne [string]$rf.functionName -or
            [string]$sf.identityArgs -cne [string]$rf.identityArgs -or
            [bool]$sf.securityDefiner -ne [bool]$rf.securityDefiner -or
            [string]$sf.definition -cne [string]$rf.definition) {
            throw "Function definition/signature mismatch on '$($sf.functionName)'."
        }
        if (-not $IsRemappedMode) {
            if ([string]$sf.owner -cne [string]$rf.owner -or [string]$sf.acl -cne [string]$rf.acl) {
                throw "Function owner/ACL mismatch on '$($sf.functionName)'."
            }
        }
    }
    if (-not $hasAppendOnlyFn) {
        throw "Missing required audit function 'plt_audit_event_append_only'."
    }

    $srcPolicies = @($SourceSec.policies | Sort-Object tableName, policyName)
    $rstPolicies = @($RestoredSec.policies | Sort-Object tableName, policyName)
    if ($rstPolicies.Count -ne $expectedTenant.Count) {
        throw "RLS policy count mismatch: expected $($expectedTenant.Count), actual $($rstPolicies.Count)."
    }
    if ((ConvertTo-CanonicalMetadataJson $srcPolicies) -cne (ConvertTo-CanonicalMetadataJson $rstPolicies)) {
        throw "RLS policy definitions mismatch between source and restored databases."
    }

    $srcTriggers = @($SourceSec.triggers | Sort-Object tableName, triggerName)
    $rstTriggers = @($RestoredSec.triggers | Sort-Object tableName, triggerName)
    if ($rstTriggers.Count -lt 4) {
        throw "Audit protection trigger count too low: expected at least 4, actual $($rstTriggers.Count)."
    }
    if ((ConvertTo-CanonicalMetadataJson $srcTriggers) -cne (ConvertTo-CanonicalMetadataJson $rstTriggers)) {
        throw "Trigger definitions or enabled states mismatch between source and restored databases."
    }
}

function Test-SupportedMigrationProfile {
    param(
        [Parameter(Mandatory)]$Migrations,
        [Parameter(Mandatory)][string]$Label
    )

    $actual = @($Migrations | ForEach-Object { [string]$_ } | Sort-Object -Unique)
    $historical3 = @(
        '20261130122056_InitialCreate',
        '20261130130343_AddAuditCheckpoint',
        '20261130134050_AddStatutoryParameterRangeChecks'
    ) | Sort-Object
    $current5 = @(
        '20261130122056_InitialCreate',
        '20261130130343_AddAuditCheckpoint',
        '20261130134050_AddStatutoryParameterRangeChecks',
        '20261201131502_AddSessionFamilyId',
        '20261201134444_AddCommandIdempotencyRequestHash'
    ) | Sort-Object

    $actualJoined = $actual -join ','
    if (($actualJoined -ceq ($historical3 -join ',')) -or ($actualJoined -ceq ($current5 -join ','))) {
        return
    }
    throw "$Label contains unsupported migration profile: [$actualJoined]."
}

function Test-PostRestoreVerification {
    param(
        [Parameter(Mandatory)]$RestoredEvidence,
        [Parameter(Mandatory)]$SourceEvidence,
        [Parameter(Mandatory)]$Manifest,
        [Parameter(Mandatory)][string]$ExpectedDatabase,
        [Parameter(Mandatory)][string]$ExpectedRuntimeRole,
        [bool]$IsRemappedMode = $false
    )

    if ([string]$RestoredEvidence.connection.currentDatabase -cne $ExpectedDatabase) {
        throw "Post-restore database identity mismatch: expected '$ExpectedDatabase', actual '$($RestoredEvidence.connection.currentDatabase)'."
    }

    if ([string]$SourceEvidence.evidenceOrigin -notin @('BackupSnapshot', 'PreservedSourcePostHoc')) {
        throw "Source evidence origin '$($SourceEvidence.evidenceOrigin)' is not an accepted source provenance (expected BackupSnapshot or PreservedSourcePostHoc)."
    }
    if ([string]$RestoredEvidence.evidenceOrigin -cne 'PostRestoreVerification') {
        throw "Restored evidence origin must be 'PostRestoreVerification', got '$($RestoredEvidence.evidenceOrigin)'."
    }
    if (-not [string]::IsNullOrWhiteSpace($RestoredEvidence.connection.importedSnapshotId)) {
        throw "PostRestoreVerification evidence must not claim an importedSnapshotId."
    }

    if (-not $IsRemappedMode) {
        $expectedDbOwner = [string]$SourceEvidence.connection.databaseOwner
        $actualDbOwner = [string]$RestoredEvidence.connection.databaseOwner
        if ([string]::IsNullOrWhiteSpace($expectedDbOwner) -or $actualDbOwner -cne $expectedDbOwner) {
            throw "Database owner mismatch: expected '$expectedDbOwner', actual '$actualDbOwner'."
        }
    }

    Test-SupportedMigrationProfile -Migrations $SourceEvidence.migrations -Label 'SourceEvidence'
    Test-SupportedMigrationProfile -Migrations $Manifest.migrations -Label 'Manifest'
    Test-SupportedMigrationProfile -Migrations $RestoredEvidence.migrations -Label 'RestoredEvidence'

    $manifestMigs = @($Manifest.migrations | ForEach-Object { [string]$_ } | Sort-Object -Unique)
    $sourceMigs = @($SourceEvidence.migrations | ForEach-Object { [string]$_ } | Sort-Object -Unique)
    $restoredMigs = @($RestoredEvidence.migrations | ForEach-Object { [string]$_ } | Sort-Object -Unique)
    if ($restoredMigs.Count -eq 0 -or
        (($manifestMigs -join ',') -cne ($restoredMigs -join ',')) -or
        (($sourceMigs -join ',') -cne ($restoredMigs -join ','))) {
        throw ("Migration set mismatch: manifest=[{0}], source=[{1}], restored=[{2}]." -f ($manifestMigs -join ','), ($sourceMigs -join ','), ($restoredMigs -join ','))
    }

    $srcInv = Test-DigestInventory -Digests $SourceEvidence.tableDigests -Label 'SourceEvidence'
    $rstInv = Test-DigestInventory -Digests $RestoredEvidence.tableDigests -Label 'RestoredEvidence'

    foreach ($tbl in $srcInv.ByName.Keys) {
        $s = $srcInv.ByName[$tbl]
        $r = $rstInv.ByName[$tbl]
        if ([long]$s.rowCount -ne [long]$r.rowCount -or [string]$s.sha256 -cne [string]$r.sha256) {
            throw ("Per-table logical digest mismatch on '{0}': source=({1},{2}) restored=({3},{4})." -f $tbl, $s.rowCount, $s.sha256, $r.rowCount, $r.sha256)
        }
    }

    $expectedChecksum = ([string]$Manifest.logicalDataChecksum).ToLowerInvariant()
    if ($srcInv.Aggregate -cne ([string]$SourceEvidence.aggregateSha256).ToLowerInvariant() -or
        $rstInv.Aggregate -cne ([string]$RestoredEvidence.aggregateSha256).ToLowerInvariant() -or
        $rstInv.Aggregate -cne $expectedChecksum) {
        throw ("Aggregate logical checksum mismatch: manifest={0}, source={1}, restored={2}." -f $expectedChecksum, $srcInv.Aggregate, $rstInv.Aggregate)
    }

    Test-SecurityMetadataMatch `
        -SourceSec $SourceEvidence.securityMetadata `
        -RestoredSec $RestoredEvidence.securityMetadata `
        -ExpectedRuntimeRole $ExpectedRuntimeRole `
        -IsRemappedMode $IsRemappedMode
}

if ($PostgresHost -ne '127.0.0.1' -or $PostgresPort -ne 5432 -or $ExpectedServerAddr -ne '127.0.0.1') {
    throw "PostgreSQL host, port, and expected server address must be pinned to 127.0.0.1:5432."
}
if ($AdminUser -notmatch '^[a-zA-Z0-9_]+$') {
    throw "Invalid PostgreSQL admin user '$AdminUser'."
}
if ($ExpectedSourceDatabase -notmatch '^[a-zA-Z0-9_]+$') {
    throw "Invalid ExpectedSourceDatabase identifier '$ExpectedSourceDatabase'."
}
if ($ExpectedSourceEvidenceSha256 -notmatch '^[0-9a-fA-F]{64}$') {
    throw "ExpectedSourceEvidenceSha256 must be a 64-character SHA-256 hex string."
}
$expectedSourceEvidenceShaNormalized = $ExpectedSourceEvidenceSha256.ToLowerInvariant()

if ($ExpectedArtifactSha256 -notmatch '^[0-9a-fA-F]{64}$') {
    throw "ExpectedArtifactSha256 must be a 64-character SHA-256 hex string."
}
$expectedShaNormalized = $ExpectedArtifactSha256.ToLowerInvariant()

Assert-DisposableRestoreTarget -DatabaseName $TargetDatabase -AuthorizationToken $ConfirmDisposableRestore

if (-not (Test-Path -LiteralPath $SourceEvidencePath -PathType Leaf)) {
    throw "Missing source evidence file at '$SourceEvidencePath'."
}

# Read source evidence bytes once, verify against ExpectedSourceEvidenceSha256, and parse those exact bytes.
$sourceEvidenceBytes = [System.IO.File]::ReadAllBytes($SourceEvidencePath)
$shaEv = [System.Security.Cryptography.SHA256]::Create()
try {
    $actualSourceEvidenceSha = ([System.BitConverter]::ToString($shaEv.ComputeHash($sourceEvidenceBytes))).Replace('-', '').ToLowerInvariant()
}
finally {
    $shaEv.Dispose()
}
if ($actualSourceEvidenceSha -cne $expectedSourceEvidenceShaNormalized) {
    throw "Source evidence SHA-256 '$actualSourceEvidenceSha' does not match trusted ExpectedSourceEvidenceSha256 '$expectedSourceEvidenceShaNormalized'."
}
$sourceEvidence = ([System.Text.Encoding]::UTF8.GetString($sourceEvidenceBytes)) | ConvertFrom-Json
if ([string]$sourceEvidence.format -cne 'finvia-postgres-evidence-v1') {
    throw "Unexpected source evidence format '$($sourceEvidence.format)'."
}

$manifest = ([System.IO.File]::ReadAllText($ManifestPath, [System.Text.Encoding]::UTF8)) | ConvertFrom-Json
if ([string]$manifest.provider -ne 'PostgreSql') {
    throw "Expected PostgreSql manifest, found '$($manifest.provider)'."
}
if ([string]$sourceEvidence.connection.currentDatabase -cne $ExpectedSourceDatabase) {
    throw "Source evidence database '$($sourceEvidence.connection.currentDatabase)' does not match ExpectedSourceDatabase '$ExpectedSourceDatabase'."
}
if ([string]$manifest.databaseIdentity -cne $ExpectedSourceDatabase) {
    throw "Manifest databaseIdentity '$($manifest.databaseIdentity)' does not match ExpectedSourceDatabase '$ExpectedSourceDatabase'."
}
if ([string]$sourceEvidence.evidenceOrigin -cne [string]$manifest.evidenceOrigin) {
    throw "Evidence origin mismatch: sourceEvidence='$($sourceEvidence.evidenceOrigin)' manifest='$($manifest.evidenceOrigin)'."
}
if ([string]$sourceEvidence.evidenceOrigin -notin @('PreservedSourcePostHoc', 'BackupSnapshot')) {
    throw "Unsupported evidenceOrigin '$($sourceEvidence.evidenceOrigin)'."
}

$srcSnapProp = $sourceEvidence.connection.PSObject.Properties['importedSnapshotId']
$srcSnapshotId = if ($srcSnapProp) { [string]$sourceEvidence.connection.importedSnapshotId } else { '' }
$manSnapProp = $manifest.PSObject.Properties['snapshotId']
$manSnapshotId = if ($manSnapProp) { [string]$manifest.snapshotId } else { '' }

if ([string]$sourceEvidence.evidenceOrigin -ceq 'BackupSnapshot') {
    if ([string]::IsNullOrWhiteSpace($srcSnapshotId) -or ($srcSnapshotId -notmatch '^[0-9a-fA-F]+-[0-9a-fA-F]+-[0-9]+$')) {
        throw "BackupSnapshot source evidence requires a valid importedSnapshotId (got '$srcSnapshotId')."
    }
    if ([string]::IsNullOrWhiteSpace($manSnapshotId) -or ($manSnapshotId -notmatch '^[0-9a-fA-F]+-[0-9a-fA-F]+-[0-9]+$')) {
        throw "BackupSnapshot manifest requires a valid snapshotId (got '$manSnapshotId')."
    }
    if ($srcSnapshotId -cne $manSnapshotId) {
        throw "Snapshot identity mismatch: sourceEvidence='$srcSnapshotId' manifest='$manSnapshotId'."
    }
}
elseif (-not [string]::IsNullOrWhiteSpace($srcSnapshotId) -or -not [string]::IsNullOrWhiteSpace($manSnapshotId)) {
    throw "PreservedSourcePostHoc evidence and manifest must not carry snapshotId (source='$srcSnapshotId', manifest='$manSnapshotId')."
}

if (-not [string]::IsNullOrWhiteSpace($PostRestoreEvidenceOutputPath)) {
    [Finvia.BackupNative.FsGuard]::AssertNoReparsePoint($PostRestoreEvidenceOutputPath)
    $restoredEvDir = [System.IO.Path]::GetFullPath((Split-Path -Parent ([System.IO.Path]::GetFullPath($PostRestoreEvidenceOutputPath)))).TrimEnd('\') + '\'
    foreach ($srcArt in @($BackupPath, $ManifestPath, $SourceEvidencePath)) {
        $srcArtDir = [System.IO.Path]::GetFullPath((Split-Path -Parent ([System.IO.Path]::GetFullPath($srcArt)))).TrimEnd('\') + '\'
        if ($restoredEvDir.StartsWith($srcArtDir, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "PostRestoreEvidenceOutputPath '$PostRestoreEvidenceOutputPath' must be outside the source backup directory '$srcArtDir'."
        }
    }
}
Test-SupportedMigrationProfile -Migrations $sourceEvidence.migrations -Label 'SourceEvidence'
Test-SupportedMigrationProfile -Migrations $manifest.migrations -Label 'Manifest'
$srcMigsSorted = (@($sourceEvidence.migrations | ForEach-Object { [string]$_ } | Sort-Object -Unique) -join ',')
$manMigsSorted = (@($manifest.migrations | ForEach-Object { [string]$_ } | Sort-Object -Unique) -join ',')
if ($srcMigsSorted -cne $manMigsSorted) {
    throw "Source evidence migrations [$srcMigsSorted] do not match manifest migrations [$manMigsSorted]."
}

$expectedDbOwner = if ($RemappedOwner) { $AdminUser } else { [string]$sourceEvidence.connection.databaseOwner }
if ([string]::IsNullOrWhiteSpace($expectedDbOwner) -or $expectedDbOwner -notmatch '^[a-zA-Z0-9_]+$') {
    throw "Invalid or missing expected database owner '$expectedDbOwner' in source evidence."
}

if (([string]$manifest.artifactSha256).ToLowerInvariant() -cne $expectedShaNormalized) {
    throw "Manifest artifactSha256 '$($manifest.artifactSha256)' does not match trusted ExpectedArtifactSha256 '$expectedShaNormalized'."
}

$sourceArchiveSha = Get-FileSha256Hex -Path $BackupPath
if ($sourceArchiveSha -cne $expectedShaNormalized) {
    throw "Source archive SHA-256 '$sourceArchiveSha' does not match trusted ExpectedArtifactSha256 '$expectedShaNormalized'."
}

$verifyScript = Join-Path $PSScriptRoot 'Test-FinviaBackupManifest.ps1'
if (-not (Test-Path -LiteralPath $verifyScript -PathType Leaf)) {
    throw "Missing manifest verifier at '$verifyScript'."
}

$verifyArgs = @{
    BackupPath    = $BackupPath
    ManifestPath  = $ManifestPath
    PgRestorePath = $PgRestorePath
}
if (-not [string]::IsNullOrWhiteSpace($SqliteAssemblyPath)) {
    $verifyArgs['SqliteAssemblyPath'] = $SqliteAssemblyPath
}

$prevErr = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try {
    & $verifyScript @verifyArgs
    $verifyExit = $LASTEXITCODE
}
finally {
    $ErrorActionPreference = $prevErr
}
if ($verifyExit -ne 0) {
    throw "Manifest and archive verification failed with exit code $verifyExit."
}

foreach ($exe in @($PsqlPath, $PgRestorePath, $CreateDbPath)) {
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
        throw "Required PostgreSQL tool not found at '$exe'."
    }
}

$previousPgPassword = [Environment]::GetEnvironmentVariable('PGPASSWORD', 'Process')
$allocations = New-Object System.Collections.Generic.List[IntPtr]
$restoreStarted = $false
$stagingDir = Join-Path ([System.IO.Path]::GetTempPath()) ("finvia-stage-" + [Guid]::NewGuid().ToString('N'))
$stagingBackupPath = Join-Path $stagingDir "restore.dump"
$preflightSqlPath = Join-Path $stagingDir "preflight.sql"
$restoredEvidencePath = if ([string]::IsNullOrWhiteSpace($PostRestoreEvidenceOutputPath)) {
    Join-Path ([System.IO.Path]::GetTempPath()) ("finvia-restored-evidence-" + [Guid]::NewGuid().ToString('N') + ".json")
} else {
    $PostRestoreEvidenceOutputPath
}

try {
    New-RestrictedStagingDirectory -Path $stagingDir
    Assert-RestrictedStagingDirectoryAcl -Path $stagingDir

    $secret = if ($AdminPassword -and $AdminPassword.Length -gt 0) {
        $AdminPassword
    } else {
        Read-Host -Prompt "Password for PostgreSQL administrator '$AdminUser'" -AsSecureString
    }
    if (-not $secret -or $secret.Length -eq 0) {
        throw 'Empty administrator password.'
    }

    $ptr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
    $allocations.Add($ptr)
    $env:PGPASSWORD = [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr)

    # Parameterized read-only identity, target, and expected-owner role check via create-only -f SQL file.
    $preflightSql = "SELECT current_database() || '|' || current_user || '|' || COALESCE(host(inet_server_addr()), '') || '|' || COALESCE(inet_server_port()::text, '') || '|' || (SELECT count(*) FROM pg_database WHERE datname = :'target_db') || '|' || (SELECT count(*) FROM pg_roles WHERE rolname = :'expected_owner');"
    [Finvia.BackupNative.FsGuard]::WriteCreateOnlyUtf8File($preflightSqlPath, $preflightSql)

    $prevErr = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $preflightOut = & $PsqlPath -X -q -t -A -w -h $PostgresHost -p $PostgresPort -U $AdminUser -d postgres -v 'ON_ERROR_STOP=1' -v "target_db=$TargetDatabase" -v "expected_owner=$expectedDbOwner" -f $preflightSqlPath 2>&1
        $pfExit = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevErr
    }
    if ($pfExit -ne 0) {
        throw "Preflight identity query failed (exit $pfExit): $($preflightOut -join ' ')"
    }

    $pfParts = (@($preflightOut | Where-Object { $_ -match '\|' }) | Select-Object -First 1) -split '\|'
    if ($pfParts.Count -ne 6 -or $pfParts[0] -cne 'postgres' -or $pfParts[1] -cne $AdminUser) {
        throw "Unexpected server/admin identity during preflight: '$($pfParts -join '|')'."
    }
    if ($pfParts[2] -cne $ExpectedServerAddr -or [int]$pfParts[3] -ne $PostgresPort) {
        throw "Unexpected server endpoint '$($pfParts[2]):$($pfParts[3])' (expected '${ExpectedServerAddr}:${PostgresPort}')."
    }
    if ([int]$pfParts[4] -ne 0) {
        throw "Refusing to restore into existing database '$TargetDatabase'. Supply a new disposable database name."
    }
    if ([int]$pfParts[5] -ne 1) {
        throw "Expected database owner role '$expectedDbOwner' does not exist in PostgreSQL cluster."
    }

    # Copy backup to restricted staging directory and verify hash.
    [System.IO.File]::Copy($BackupPath, $stagingBackupPath, $true)
    $stagingSha = Get-FileSha256Hex -Path $stagingBackupPath
    if ($stagingSha -cne $expectedShaNormalized) {
        throw "Staging archive SHA-256 '$stagingSha' does not match trusted ExpectedArtifactSha256 '$expectedShaNormalized'."
    }

    $prevErr = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $CreateDbPath -h $PostgresHost -p $PostgresPort -U $AdminUser -T template0 -O $expectedDbOwner $TargetDatabase 2>&1 | Out-Null
        $createDbExit = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevErr
    }
    if ($createDbExit -ne 0) {
        throw "createdb from template0 failed for '$TargetDatabase' (exit $createDbExit)."
    }

    $emptyCheckSql = "SELECT current_database() || '|' || current_user || '|' || COALESCE(host(inet_server_addr()), '') || '|' || COALESCE(inet_server_port()::text, '') || '|' || (SELECT count(*) FROM pg_tables WHERE schemaname = 'public');"
    $prevErr = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $emptyCheckOut = & $PsqlPath -X -q -t -A -w -h $PostgresHost -p $PostgresPort -U $AdminUser -d $TargetDatabase -v 'ON_ERROR_STOP=1' -c $emptyCheckSql 2>&1
        $emptyExit = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevErr
    }
    $expectedEmptyLine = "$TargetDatabase|$AdminUser|$ExpectedServerAddr|$PostgresPort|0"
    if ($emptyExit -ne 0 -or (@($emptyCheckOut | Where-Object { $_ -ceq $expectedEmptyLine }).Count -eq 0)) {
        throw "New target database '$TargetDatabase' failed identity/empty-state precondition."
    }

    # Revalidate staged archive SHA-256 immediately before invoking pg_restore.
    $preRestoreStageSha = Get-FileSha256Hex -Path $stagingBackupPath
    if ($preRestoreStageSha -cne $expectedShaNormalized) {
        throw "Pre-restore staging archive SHA-256 '$preRestoreStageSha' does not match trusted ExpectedArtifactSha256 '$expectedShaNormalized'."
    }

    $restoreStarted = $true
    $restoreArgs = @('-h', $PostgresHost, '-p', [string]$PostgresPort, '-U', $AdminUser, '--exit-on-error', '--single-transaction', '-d', $TargetDatabase)
    if ($RemappedOwner) {
        $restoreArgs += @('--no-owner', '--no-acl')
    }
    $restoreArgs += $stagingBackupPath

    $prevErr = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $PgRestorePath @restoreArgs 2>&1 | Out-Null
        $restoreExit = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevErr
    }
    if ($restoreExit -ne 0) {
        throw "pg_restore failed for '$TargetDatabase' (exit $restoreExit). INCOMPLETE_RESTORE_STATE: manual owner inspection required."
    }

    $restoredEvidence = Invoke-FinviaPostgresEvidenceCollection `
        -Database $TargetDatabase `
        -OutputPath $restoredEvidencePath `
        -PgHost $PostgresHost `
        -PgPort $PostgresPort `
        -PgUser $AdminUser `
        -PsqlPath $PsqlPath `
        -EvidenceOrigin 'PostRestoreVerification' `
        -ExpectedDatabase $TargetDatabase `
        -ExpectedServerAddr $ExpectedServerAddr `
        -ExpectedServerPort $PostgresPort `
        -ExpectedUser $AdminUser

    Test-PostRestoreVerification `
        -RestoredEvidence $restoredEvidence `
        -SourceEvidence $sourceEvidence `
        -Manifest $manifest `
        -ExpectedDatabase $TargetDatabase `
        -ExpectedRuntimeRole $ExpectedRuntimeRole `
        -IsRemappedMode ([bool]$RemappedOwner)

    if ($RemappedOwner) {
        Write-Output ("POSTGRES_REMAPPED_RESTORE_VERIFIED: db={0} sourceOrigin={1} restoredOrigin={2} artifactSha256={3} aggregateSha256={4}" -f $TargetDatabase, $sourceEvidence.evidenceOrigin, $restoredEvidence.evidenceOrigin, $expectedShaNormalized, $restoredEvidence.aggregateSha256)
    }
    else {
        Write-Output ("POSTGRES_RESTORE_VERIFIED: db={0} sourceOrigin={1} restoredOrigin={2} artifactSha256={3} aggregateSha256={4}" -f $TargetDatabase, $sourceEvidence.evidenceOrigin, $restoredEvidence.evidenceOrigin, $expectedShaNormalized, $restoredEvidence.aggregateSha256)
    }
}
catch {
    if ($restoreStarted) {
        Write-Warning "INCOMPLETE_RESTORE_STATE: disposable database '$TargetDatabase' was not dropped automatically."
    }
    throw
}
finally {
    foreach ($ownedFile in @($stagingBackupPath, $preflightSqlPath)) {
        if ([Finvia.BackupNative.FsGuard]::IsOwnedByCurrentUserRegularFile($ownedFile)) {
            Remove-Item -LiteralPath $ownedFile -Force -ErrorAction SilentlyContinue
        }
    }
    if (Test-Path -LiteralPath $stagingDir) {
        try { [System.IO.Directory]::Delete($stagingDir, $false) } catch {}
    }
    if ([string]::IsNullOrWhiteSpace($PostRestoreEvidenceOutputPath) -and (Test-Path -LiteralPath $restoredEvidencePath)) {
        Remove-Item -LiteralPath $restoredEvidencePath -Force -ErrorAction SilentlyContinue
    }
    foreach ($p in $allocations) {
        if ($p -ne [IntPtr]::Zero) {
            [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($p)
        }
    }
    [Environment]::SetEnvironmentVariable('PGPASSWORD', $previousPgPassword, 'Process')
}
