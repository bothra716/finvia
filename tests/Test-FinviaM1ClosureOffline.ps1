#requires -Version 5.1
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'FinviaPostgresM1RecoveryChecks.ps1')
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'scripts/FinviaPostgresM1Isolation.ps1')

function Require-Rejection {
    param([scriptblock]$Action, [string]$Reason)

    try { $null = & $Action }
    catch {
        if ($_.Exception.Message -cnotlike $Reason) { throw }
        $script:checks++
        return
    }
    throw "Expected refusal matching '$Reason'."
}

function New-Package {
    param([string]$Assembly, [string]$Class, [int[]]$Covered)

    $lines = foreach ($number in 1..10) {
        $hits = [int]($number -in $Covered)
        "<line number='$number' hits='$hits'/>"
    }
    "<package name='$Assembly'><classes><class name='$Class' filename='$Assembly.cs'><lines>$($lines -join '')</lines></class></classes></package>"
}

function Import-RestoreEvidenceChecks {
    $tokens = $null
    $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile(
        (Join-Path $root 'scripts/Test-FinviaPostgresRestore.ps1'), [ref]$tokens, [ref]$errors)
    if ($errors.Count -ne 0) { throw $errors[0] }
    $functions = $ast.FindAll({
        param($node)
        $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
            $node.Name -cin @('Test-SupportedMigrationProfile', 'Assert-EvidenceStrings', 'Assert-EvidenceFields',
                'Assert-PostgresRestoreEvidence', 'ConvertTo-CanonicalMetadataJson',
                'Get-RequiredAuditProtectionTriggers', 'Test-AuditProtectionTriggers')
    }, $false)
    foreach ($function in $functions) { $function.Extent.Text }
}

function New-UpgradeEvidence {
    param([int]$Profile)

    $columns = @(
        @{ table = 'sec_session'; column = 'session_id' },
        @{ table = 'plt_command_idempotency'; column = 'command_id' },
        @{ table = 'plt_audit_event'; column = 'event_id' }
    )
    if ($Profile -ge 4) { $columns += @{ table = 'sec_session'; column = 'family_id' } }
    if ($Profile -ge 5) { $columns += @{ table = 'plt_command_idempotency'; column = 'request_hash' } }
    if ($Profile -ge 2) {
        $columns += @(foreach ($column in @('company_id', 'checkpoint_id', 'checkpoint_seq', 'chain_hash', 'entry_count', 'created_at', 'created_by')) {
            @{ table = 'plt_audit_checkpoint'; column = $column }
        })
    }

    $security = [ordered]@{}
    foreach ($name in @('schemaOwnership', 'tables', 'columnAcls', 'functions', 'defaultPrivileges', 'policies',
            'triggers', 'databaseSecurity', 'roleSecurity', 'effectiveTablePrivileges')) {
        $security[$name] = @()
    }
    $security['objectInventory'] = [pscustomobject]@{ relations = @(); procedures = @() }
    foreach ($table in @('plt_audit_event', 'plt_audit_checkpoint' | Where-Object { $Profile -ge 2 -or $_ -ceq 'plt_audit_event' })) {
        $security.tables += [pscustomobject]@{
            tableName = $table; owner = 'finvia_owner'; aclState = 'explicit'; aclTuples = @()
            rowSecurityEnabled = $true; forceRowSecurity = $true
        }
        $security.objectInventory.relations += [pscustomobject]@{ name = $table; relkind = 'r'; owner = 'finvia_owner' }
        $security.policies += [pscustomobject]@{ tableName = $table; policyName = "${table}_company_scope" }
        $security.triggers += [pscustomobject]@{ tableName = $table; triggerName = "trg_${table}_no_update" }
        $security.triggers += [pscustomobject]@{ tableName = $table; triggerName = "trg_${table}_no_delete" }
        foreach ($role in @('finvia_owner', 'finvia_app')) {
            $owner = $role -ceq 'finvia_owner'
            $security.effectiveTablePrivileges += [pscustomobject]@{
                tableName = $table; role = $role; SELECT = $true; INSERT = $true; UPDATE = $owner
                DELETE = $owner; TRUNCATE = $owner; REFERENCES = $owner; TRIGGER = $owner; MAINTAIN = $owner
            }
        }
    }
    $security['effectiveColumnPrivileges'] = @(foreach ($column in $columns) {
        foreach ($role in @('finvia_owner', 'finvia_app')) {
            [pscustomobject]@{
                tableName = $column.table
                columnName = $column.column
                role = $role
                SELECT = $true
                INSERT = $true
                UPDATE = $role -ceq 'finvia_owner' -or $column.table -cnotlike 'plt_audit_*'
                REFERENCES = $role -ceq 'finvia_owner'
            }
        }
    })
    [pscustomobject]@{
        migrations = @( (Get-FinviaM1MigrationIds)[0..($Profile - 1)] )
        tableDigests = @(foreach ($table in Get-ExpectedM1Tables $Profile) {
            $rows = switch -CaseSensitive ($table) {
                '__EFMigrationsHistory' { $Profile }
                'plt_audit_checkpoint' { 0 }
                default { 4 }
            }
            $hash = if ($rows -eq 0) { 'e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855' } else { 'a' * 64 }
            [pscustomobject]@{ tableName = $table; rowCount = $rows; sha256 = $hash }
        })
        securityMetadata = [pscustomobject]$security
    }
}

function Assert-FinviaM1RollbackContract {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [int]$HistoricalCases,

        [Parameter(Mandatory = $true)]
        [int]$RepairCases,

        [Parameter(Mandatory = $true)]
        [int]$TotalCases,

        [Parameter(Mandatory = $true)]
        [int]$Profile5RollbackCases,

        [Parameter(Mandatory = $true)]
        [int]$OtherProfileRollbackCases
        ,

        [Parameter(Mandatory = $false)]
        [hashtable]$ContractContent
    )

    if ($HistoricalCases -ne 2 -or $RepairCases -ne 4 -or $TotalCases -ne 6 -or
        $Profile5RollbackCases -ne 6 -or $OtherProfileRollbackCases -ne 0) {
        throw "Rollback contract counts are not canonical: historical=2 repair=4 total=6 profile5=6 other=0"
    }

    $root = Split-Path -Parent $PSScriptRoot
    if ($null -eq $ContractContent) {
        $ContractContent = @{
            Fixture = Get-Content (Join-Path $PSScriptRoot 'Fixtures/Finvia.PostgresM1RecoveryFixture/Program.cs') -Raw
            Recovery = Get-Content (Join-Path $PSScriptRoot 'Test-FinviaPostgresM1Recovery.ps1') -Raw
            Validator = Get-Content (Join-Path $PSScriptRoot 'FinviaPostgresM1RecoveryChecks.ps1') -Raw
            CI = Get-Content (Join-Path $root '.github/workflows/postgres-m1-recovery.yml') -Raw
            Acceptance = Get-Content (Join-Path $root 'docs/phase4-development/M1-ACCEPTANCE.md') -Raw
        }
    }

    foreach ($name in @('Fixture', 'Recovery', 'Validator', 'CI', 'Acceptance')) {
        if (-not $ContractContent.ContainsKey($name) -or [string]::IsNullOrEmpty($ContractContent[$name])) {
            throw "Rollback contract expectation is missing from $name content"
        }
    }

    $fixture = $ContractContent.Fixture
    $fixtureMarkers = [regex]::Matches($fixture, 'M1_MIGRATION_ROLLBACK_CASES:[^\r\n]*')
    if ($fixtureMarkers.Count -ne 1) {
        throw "Fixture rollback marker is missing or ambiguous"
    }
    if ($fixtureMarkers[0].Value -cnotmatch 'M1_MIGRATION_ROLLBACK_CASES:\s*historical=2\s+repair=4') {
        throw "Fixture rollback marker is missing or ambiguous"
    }

    $recovery = $ContractContent.Recovery
    $batchSummaries = [regex]::Matches($recovery, '\$batch\s*=.*?rollbackCases\s*=\s*6\b')
    if ($batchSummaries.Count -ne 1) {
        throw "Recovery launcher batch rollbackCases=6 is missing or ambiguous"
    }
    $rollbackTotals = [regex]::Matches($recovery, '\$batch\s*=.*?rollbackCases\s*=\s*\d+\b')
    if ($rollbackTotals.Count -ne 1 -or $rollbackTotals[0].Value -cnotmatch 'rollbackCases\s*=\s*6\b') {
        throw "Recovery launcher batch rollbackCases conflicts with total=6"
    }
    $successMarkers = [regex]::Matches($recovery, 'Rollback=6\b')
    if ($successMarkers.Count -ne 1) {
        throw "Recovery launcher success Rollback=6 marker is missing or ambiguous"
    }
    $conflictingSuccessMarkers = [regex]::Matches($recovery, 'Rollback=\d+\b')
    if ($conflictingSuccessMarkers.Count -ne 1) {
        throw "Recovery launcher success Rollback marker is conflicting or duplicated"
    }
    $assertionMarkers = [regex]::Matches($recovery, [regex]::Escape('M1_MIGRATION_ROLLBACK_CASES: historical=2 repair=4'))
    if ($assertionMarkers.Count -ne 1) {
        throw "Recovery launcher assertion marker is missing or ambiguous"
    }

    $recoveryProfile5 = [regex]::Matches($recovery, 'rollbackCases\s*=\s*if\s*\(\s*\$MigrationProfile\s*-eq\s*5\s*\)\s*\{\s*(\d+)\s*\}')
    if ($recoveryProfile5.Count -ne 1) {
        throw "Receipt generation profile-5 rollbackCases expectation is missing or ambiguous"
    }
    if ($recoveryProfile5[0].Groups[1].Value -ne '6') {
        throw "Receipt generation profile-5 rollbackCases conflicts with profile5=6"
    }
    $recoveryOtherProfiles = [regex]::Matches($recovery, 'rollbackCases\s*=\s*if\s*\(\s*\$MigrationProfile\s*-eq\s*5\s*\)\s*\{\s*6\s*\}\s*else\s*\{\s*(\d+)\s*\}')
    if ($recoveryOtherProfiles.Count -ne 1 -or $recoveryOtherProfiles[0].Groups[1].Value -ne '0') {
        throw "Receipt generation other-profile rollbackCases is missing or nonzero"
    }

    $validator = $ContractContent.Validator
    $validatorProfile5 = [regex]::Matches($validator, 'rollbackCases\s*=\s*if\s*\(\s*\$Profile\s*-eq\s*5\s*\)\s*\{\s*(\d+)\s*\}')
    if ($validatorProfile5.Count -ne 1) {
        throw "Receipt validator profile-5 rollbackCases expectation is missing or ambiguous"
    }
    if ($validatorProfile5[0].Groups[1].Value -ne '6') {
        throw "Receipt validator profile-5 rollbackCases conflicts with profile5=6"
    }
    $validatorOtherProfiles = [regex]::Matches($validator, 'rollbackCases\s*=\s*if\s*\(\s*\$Profile\s*-eq\s*5\s*\)\s*\{\s*6\s*\}\s*else\s*\{\s*(\d+)\s*\}')
    if ($validatorOtherProfiles.Count -ne 1 -or $validatorOtherProfiles[0].Groups[1].Value -ne '0') {
        throw "Receipt validator other-profile rollbackCases is missing or nonzero"
    }

    $ci = $ContractContent.CI
    $ciAssertions = [regex]::Matches($ci, '\$batch\.rollbackCases\s*-ne\s*6\b')
    if ($ciAssertions.Count -ne 1) {
        throw "CI rollbackCases=6 assertion is missing or ambiguous"
    }
    $ciConflicts = [regex]::Matches($ci, '\$batch\.rollbackCases\s*-ne\s*\d+\b')
    if ($ciConflicts.Count -ne 1) {
        throw "CI rollbackCases assertion conflicts or is duplicated"
    }

    $acceptance = $ContractContent.Acceptance
    $acceptanceMarkers = [regex]::Matches($acceptance, 'Rollback=6\b')
    if ($acceptanceMarkers.Count -ne 1) {
        throw "Acceptance documentation Rollback=6 marker is missing or ambiguous"
    }
    $acceptanceConflicts = [regex]::Matches($acceptance, 'Rollback=\d+\b')
    if ($acceptanceConflicts.Count -ne 1) {
        throw "Acceptance documentation Rollback marker conflicts or is duplicated"
    }
    $acceptanceRollbackPhrase = (
        [regex]::Matches($acceptance, '(?i)\b6 rollback cases\b').Count -ge 1 -or
        [regex]::Matches($acceptance, '(?i)\brollback=6\b').Count -ge 1 -or
        [regex]::Matches($acceptance, '(?i)\brollback\s*cases\b[^`r`n]*\b6\b').Count -ge 1 -or
        [regex]::Matches($acceptance, '(?i)\b6[^`r`n]*rollback\b').Count -ge 1
    )
    if (-not $acceptanceRollbackPhrase) {
        throw "Acceptance documentation is missing the 6 rollback cases expectation"
    }

    Write-Output "ROLLBACK_CONTRACT_VERIFIED: historical=$HistoricalCases repair=$RepairCases total=$TotalCases profile5=$Profile5RollbackCases other=$OtherProfileRollbackCases"
}

function Test-FinviaM1RollbackContractNegatives {
    $recoveryPath = Join-Path $PSScriptRoot 'Test-FinviaPostgresM1Recovery.ps1'
    $recoveryContent = Get-Content $recoveryPath -Raw
    $root = Split-Path -Parent $PSScriptRoot
    $valid = @{
        Fixture = Get-Content (Join-Path $PSScriptRoot 'Fixtures/Finvia.PostgresM1RecoveryFixture/Program.cs') -Raw
        Recovery = $recoveryContent
        Validator = Get-Content (Join-Path $PSScriptRoot 'FinviaPostgresM1RecoveryChecks.ps1') -Raw
        CI = Get-Content (Join-Path $root '.github/workflows/postgres-m1-recovery.yml') -Raw
        Acceptance = Get-Content (Join-Path $root 'docs/phase4-development/M1-ACCEPTANCE.md') -Raw
    }

    function Require-NegativeContract {
        param([hashtable]$Content, [string]$Reason)
        Require-Rejection {
            Assert-FinviaM1RollbackContract -HistoricalCases 2 -RepairCases 4 -TotalCases 6 -Profile5RollbackCases 6 -OtherProfileRollbackCases 0 -ContractContent $Content
        } "*$Reason*"
    }

    $synthetic = $valid.Clone()
    $synthetic.Recovery = $synthetic.Recovery -replace 'rollbackCases = 6', 'rollbackCases = 99'
    Require-NegativeContract $synthetic 'Recovery launcher batch rollbackCases=6 is missing or ambiguous'

    $synthetic = $valid.Clone()
    $synthetic.Fixture = $synthetic.Fixture.Replace(
        'M1_MIGRATION_ROLLBACK_CASES: historical=2 repair=4',
        'M1_MIGRATION_ROLLBACK_CASES marker removed')
    Require-NegativeContract $synthetic 'Fixture rollback marker is missing or ambiguous'

    $synthetic = $valid.Clone()
    $synthetic.Recovery = $synthetic.Recovery -replace 'Rollback=6', 'Rollback=99'
    Require-NegativeContract $synthetic 'Recovery launcher success Rollback=6 marker is missing or ambiguous'

    $synthetic = $valid.Clone()
    $synthetic.Recovery = [regex]::Replace(
        $synthetic.Recovery,
        'rollbackCases\s*=\s*if\s*\(\s*\$MigrationProfile\s*-eq\s*5\s*\)\s*\{\s*6\s*\}',
        'rollbackCases = if ($MigrationProfile -eq 5) { }')
    Require-NegativeContract $synthetic 'Receipt generation profile-5 rollbackCases expectation is missing or ambiguous'

    $synthetic = $valid.Clone()
    $synthetic.Recovery = [regex]::Replace(
        $synthetic.Recovery,
        'else\s*\{\s*0\s*\}',
        'else { 99 }')
    Require-NegativeContract $synthetic 'Receipt generation other-profile rollbackCases is missing or nonzero'

    $synthetic = $valid.Clone()
    $synthetic.Validator = [regex]::Replace(
        $synthetic.Validator,
        'rollbackCases\s*=\s*if\s*\(\s*\$Profile\s*-eq\s*5\s*\)\s*\{\s*6\s*\}',
        'rollbackCases = if ($Profile -eq 5) { 99 }')
    Require-NegativeContract $synthetic 'Receipt validator profile-5 rollbackCases conflicts with profile5=6'

    $synthetic = $valid.Clone()
    $synthetic.CI = [regex]::Replace(
        $synthetic.CI,
        '\$batch\.rollbackCases\s*-ne\s*6',
        '$batch.rollbackCases -ne 99')
    Require-NegativeContract $synthetic 'CI rollbackCases=6 assertion is missing or ambiguous'

    $synthetic = $valid.Clone()
    $synthetic.Acceptance = $synthetic.Acceptance -replace 'Rollback=6', 'Rollback=99'
    Require-NegativeContract $synthetic 'Acceptance documentation Rollback=6 marker is missing or ambiguous'

    $synthetic = $valid.Clone()
    $synthetic.Fixture = $synthetic.Fixture + "`r`nM1_MIGRATION_ROLLBACK_CASES: historical=2 repair=4"
    Require-NegativeContract $synthetic 'Fixture rollback marker is missing or ambiguous'

    Write-Output "ROLLBACK_CONTRACT_NEGATIVE_TESTS_PASSED: 9 synthetic rejection checks"
}

$script:checks = 0
$ciWorkflow = Get-Content (Join-Path $root '.github/workflows/ci.yml') -Raw
$ciStepMatch = [regex]::Match(
    $ciWorkflow,
    '(?ms)^\s{6}- name: Verify M1 evidence and coverage gate checks(?<step>.*?)(?=^\s{6}- name:|\z)')
if (-not $ciStepMatch.Success) { throw 'CI must retain the M1 offline verification step.' }
$ciStep = $ciStepMatch.Groups['step'].Value
$sanitizationCommands = @(
    '. ./scripts/FinviaChildProcess.ps1',
    '$sensitiveEnvironment = Get-FinviaSensitiveEnvironment -Target ''Process''',
    '$null = Clear-FinviaInheritedCredentialEnvironment -Target ''Process''',
    './tests/Test-FinviaM1ClosureOffline.ps1',
    'Restore-FinviaSensitiveEnvironment -Snapshot $sensitiveEnvironment -Target ''Process'''
)
$previousCommandIndex = -1
foreach ($command in $sanitizationCommands) {
    $commandIndex = $ciStep.IndexOf($command, [StringComparison]::Ordinal)
    if ($commandIndex -le $previousCommandIndex) {
        throw 'CI must capture, clear, run offline verification, and restore the complete sensitive environment in order.'
    }
    $previousCommandIndex = $commandIndex
}
if ($ciStep -notmatch '(?s)try\s*\{.*?Clear-FinviaInheritedCredentialEnvironment.*?Test-FinviaM1ClosureOffline\.ps1.*?\}\s*finally\s*\{.*?Restore-FinviaSensitiveEnvironment') {
    throw 'CI must restore sensitive environment values in a finally block after offline verification.'
}
$script:checks++

$coverage = Join-Path (Split-Path -Parent $PSScriptRoot) 'scripts/Test-FinviaM1Coverage.ps1'
$temp = Join-Path ([IO.Path]::GetTempPath()) ('finvia-m1-offline-' + [Guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($temp)
$first = Join-Path $temp 'coverage.cobertura.xml'
$secondDirectory = Join-Path $temp 'second'
$second = Join-Path $secondDirectory 'coverage.cobertura.xml'
try {
    Require-Rejection { & $coverage -ResultsDirectory $temp } '*No Cobertura*'
    $kernel = New-Package 'Finvia.Kernel' 'KernelType' (1..7)
    [IO.File]::WriteAllText($first, "<coverage><packages>$kernel</packages></coverage>")
    Require-Rejection { & $coverage -ResultsDirectory $temp } '*missing*Finvia.Modules.Platform*'

    $packages = @($kernel,
        (New-Package 'Finvia.Modules.Platform' 'Finvia.Modules.Platform.Infrastructure.PingCommandHandler' (1..9)),
        (New-Package 'Finvia.Modules.Security' 'SecurityType' (1..8)),
        (New-Package 'Finvia.Persistence' 'PersistenceType' (1..7)))
    [IO.File]::WriteAllText($first, "<coverage><packages>$($packages -join '')</packages></coverage>")
    Require-Rejection { & $coverage -ResultsDirectory $temp } '*below*Finvia.Kernel*'

    $null = [IO.Directory]::CreateDirectory($secondDirectory)
    $extra = New-Package 'Finvia.Kernel' 'KernelType' @(8)
    [IO.File]::WriteAllText($second, "<coverage><packages>$extra</packages></coverage>")
    $result = @(& $coverage -ResultsDirectory $temp)
    if ($result -cnotcontains 'Finvia.Kernel 8/10 lines (80.00%) required=80%' -or
        $result -cnotcontains 'FINVIA_M1_COVERAGE_PASSED') { throw 'Coverage union did not enforce the exact floor.' }
    $script:checks++

    $invalidHits = $extra.Replace("hits='1'", "hits='-1'")
    [IO.File]::WriteAllText($second, "<coverage><packages>$invalidHits</packages></coverage>")
    Require-Rejection { & $coverage -ResultsDirectory $temp } '*invalid line number or hit count*'
}
finally {
    if ([IO.File]::Exists($first)) { [IO.File]::Delete($first) }
    if ([IO.File]::Exists($second)) { [IO.File]::Delete($second) }
    if ([IO.Directory]::Exists($secondDirectory)) { [IO.Directory]::Delete($secondDirectory) }
    [IO.Directory]::Delete($temp)
}

$marker = 'M1_RESTORED_PRIOR_UPGRADE: from=3 to=6 preserved=true'
Assert-FinviaM1MigrationMarker ([pscustomobject]@{ ExitCode = 0; StandardOutput = $marker }) $marker
$script:checks++
Require-Rejection { Assert-FinviaM1MigrationMarker ([pscustomobject]@{ ExitCode = 1; StandardOutput = $marker }) $marker } '*exit 1*'
Require-Rejection {
    Assert-FinviaM1MigrationMarker ([pscustomobject]@{ ExitCode = 0; StandardOutput = ($marker + [Environment]::NewLine + $marker) }) $marker
} '*verification failed*'

foreach ($functionText in Import-RestoreEvidenceChecks) { . ([scriptblock]::Create($functionText)) }
foreach ($profile in 1..6) {
    $before = New-UpgradeEvidence $profile
    Test-SupportedMigrationProfile -Migrations $before.migrations -Label 'Synthetic' -ExpectedProfile $profile
    $script:checks++
    Assert-FinviaM1UpgradedEvidence $before (New-UpgradeEvidence 6) $profile
    $script:checks++
}

# Migration-profile-aware audit protection trigger regressions
foreach ($profile in 1..6) {
    $migrations = @((Get-FinviaM1MigrationIds)[0..($profile - 1)])
    $required = @(Get-RequiredAuditProtectionTriggers -Migrations $migrations -Profile $profile)
    $expectedCount = if ($profile -eq 1) { 2 } else { 4 }
    if ($required.Count -ne $expectedCount) {
        throw "Synthetic audit trigger inventory mismatch for profile $profile."
    }
    $triggers = @($required | ForEach-Object {
        [pscustomobject]@{
            tableName = $_.tableName
            triggerName = $_.triggerName
            enabledState = $_.enabledState
            definition = $_.definition
        }
    })
    $security = [pscustomobject]@{ triggers = $triggers }
    Test-AuditProtectionTriggers -SourceSec $security -RestoredSec $security `
        -Migrations $migrations -Profile $profile
    $script:checks++
}

$profile1Migrations = @((Get-FinviaM1MigrationIds)[0])
Require-Rejection {
    $required = @(Get-RequiredAuditProtectionTriggers -Migrations $profile1Migrations -Profile 1)
    $bad = [pscustomobject]@{ triggers = @($required | Select-Object -Skip 1) }
    Test-AuditProtectionTriggers -SourceSec $bad -RestoredSec $bad `
        -Migrations $profile1Migrations -Profile 1
} '*Audit trigger count mismatch*'
$script:checks++
Require-Rejection {
    $required = @(Get-RequiredAuditProtectionTriggers -Migrations $profile1Migrations -Profile 1)
    $badTrigger = $required[0].PSObject.Copy()
    $badTrigger.enabledState = 'D'
    $bad = [pscustomobject]@{ triggers = @([pscustomobject]@{ tableName=$badTrigger.tableName; triggerName=$badTrigger.triggerName; enabledState=$badTrigger.enabledState; definition=$badTrigger.definition }, $required[1]) }
    Test-AuditProtectionTriggers -SourceSec $bad -RestoredSec $bad `
        -Migrations $profile1Migrations -Profile 1
} '*disabled*'
$script:checks++

Require-Rejection {
    $migrations = @((Get-FinviaM1MigrationIds)[0..1])
    $required = @(Get-RequiredAuditProtectionTriggers -Migrations $migrations -Profile 2)
    $badTrigger = $required[0].PSObject.Copy()
    $badTrigger.tableName = 'plt_audit_chain'
    $bad = [pscustomobject]@{ triggers = @([pscustomobject]@{ tableName=$badTrigger.tableName; triggerName=$badTrigger.triggerName; enabledState=$badTrigger.enabledState; definition=$badTrigger.definition }) + @($required | Select-Object -Skip 1) }
    Test-AuditProtectionTriggers -SourceSec $bad -RestoredSec $bad `
        -Migrations $migrations -Profile 2
} '*Unexpected trigger identity*'
$script:checks++

Require-Rejection {
    $migrations = @((Get-FinviaM1MigrationIds)[0..1])
    $required = @(Get-RequiredAuditProtectionTriggers -Migrations $migrations -Profile 2)
    $badTrigger = $required[0].PSObject.Copy()
    $badTrigger.definition = 'BEFORE UPDATE ON plt_audit_event EXECUTE FUNCTION wrong_function()'
    $bad = [pscustomobject]@{ triggers = @([pscustomobject]@{ tableName=$badTrigger.tableName; triggerName=$badTrigger.triggerName; enabledState=$badTrigger.enabledState; definition=$badTrigger.definition }) + @($required | Select-Object -Skip 1) }
    Test-AuditProtectionTriggers -SourceSec $bad -RestoredSec $bad `
        -Migrations $migrations -Profile 2
} '*does not bind the required append-only function*'
$script:checks++

Require-Rejection {
    $migrations = @((Get-FinviaM1MigrationIds)[0], '20261299_unknown')
    Get-RequiredAuditProtectionTriggers -Migrations $migrations -Profile 1
} '*unsupported migration profile*'
$script:checks++
$before = New-UpgradeEvidence 3
Require-Rejection { Test-SupportedMigrationProfile -Migrations ($before.migrations -join ',') -Label Synthetic -ExpectedProfile 3 } '*must be a JSON array*'
Require-Rejection { Test-SupportedMigrationProfile -Migrations $before.migrations -Label Synthetic -ExpectedProfile 4 } '*unsupported migration profile*'
Require-Rejection { Test-SupportedMigrationProfile -Migrations $before.migrations[2,1,0] -Label Synthetic -ExpectedProfile 3 } '*unsupported migration profile*'
Require-Rejection { Test-SupportedMigrationProfile -Migrations @($before.migrations[0], $before.migrations[1], $before.migrations[1]) -Label Synthetic -ExpectedProfile 3 } '*duplicate*'
$wrongCase = @($before.migrations[0].ToUpperInvariant(), $before.migrations[1], $before.migrations[2])
Require-Rejection { Test-SupportedMigrationProfile -Migrations $wrongCase -Label Synthetic -ExpectedProfile 3 } '*unsupported migration profile*'
$after = New-UpgradeEvidence 6
($after.securityMetadata.effectiveColumnPrivileges | Where-Object { $_.columnName -ceq 'request_hash' -and $_.role -ceq 'finvia_app' }).REFERENCES = $true
Require-Rejection { Assert-FinviaM1UpgradedEvidence $before $after 3 } '*Unexpected effective grant*'
$after = New-UpgradeEvidence 6
($after.tableDigests | Where-Object { $_.tableName -ceq 'plt_audit_event' }).sha256 = 'b' * 64
Require-Rejection { Assert-FinviaM1UpgradedEvidence $before $after 3 } '*changed data*'
$after = New-UpgradeEvidence 6
($after.securityMetadata.tables | Where-Object { $_.tableName -ceq 'plt_audit_event' }).forceRowSecurity = $false
Require-Rejection { Assert-FinviaM1UpgradedEvidence $before $after 3 } '*changed security metadata*'
$after = New-UpgradeEvidence 6
$after.tableDigests = @($after.tableDigests | Where-Object { $_.tableName -cne 'plt_audit_checkpoint' })
Require-Rejection { Assert-FinviaM1UpgradedEvidence (New-UpgradeEvidence 1) $after 1 } '*table digest inventory*'
$before = New-UpgradeEvidence 1
$after = New-UpgradeEvidence 6
($after.securityMetadata.tables | Where-Object { $_.tableName -ceq 'plt_audit_checkpoint' }).forceRowSecurity = $false
Require-Rejection { Assert-FinviaM1UpgradedEvidence $before $after 1 } '*checkpoint security*'
$after = New-UpgradeEvidence 6
($after.tableDigests | Where-Object { $_.tableName -ceq 'sec_session' }).sha256 = 'b' * 64
Require-Rejection { Assert-FinviaM1UpgradedEvidence (New-UpgradeEvidence 6) $after 6 } '*changed data*'

$backup = Join-Path $root 'scripts/New-FinviaPostgresConsistentBackup.ps1'
$missingUtility = Join-Path $temp 'no-offline-postgresql-tool.exe'
$priorProfile = @{
    Database = 'finvia_m1_acceptance_source'
    OutputDirectory = $temp
    PsqlPath = $missingUtility
    PgDumpPath = $missingUtility
    PgRestorePath = $missingUtility
    ExpectedMigrationProfile = 1
    ExpectedSchemaCatalogSha256 = 'a' * 64
}
Require-Rejection { & $backup @priorProfile } '*Only the guarded isolated*prior migration profile*'
$priorProfile.ExpectedIsolatedSystemIdentifier = '7674901020418522017'
Require-Rejection { & $backup @priorProfile -PgPort 5432 } '*requires 127.0.0.1:55433*'
Require-Rejection { & $backup @priorProfile -PgPort 55433 } '*locked trust anchor*'
if ([IO.Directory]::Exists($temp)) { throw 'A refused backup created a directory.' }

Require-Rejection { Assert-FinviaM1ProfileContract 7 ('a' * 64) '' } '*Unsupported PostgreSQL migration profile*'
Require-Rejection { Assert-FinviaM1ProfileContract 6 '' '' } '*requires a trusted lowercase schema catalog*'
Require-Rejection { Assert-FinviaM1CatalogEvidence ([pscustomobject]@{}) ('a' * 64) 'Synthetic' } '*does not match*'
Require-Rejection { Assert-FinviaM1CatalogEvidence ([pscustomobject]@{ schemaCatalogSha256 = 'b' * 64 }) ('a' * 64) 'Synthetic' } '*does not match*'
Require-Rejection { Assert-FinviaM1ProfileContract 0 ('a' * 64) '' } '*requires an explicit*'
$catalogBoundEvidence = [pscustomobject]@{
    format = 'finvia-postgres-evidence-v1'; evidenceOrigin = 'BackupSnapshot'
    connection = [pscustomobject]@{}; securityMetadata = [pscustomobject]@{}
    migrations = @((Get-FinviaM1MigrationIds)[0]); tableDigests = @([pscustomobject]@{})
    aggregateSha256 = 'a' * 64; schemaCatalogSha256 = 'b' * 64
}
Require-Rejection { Assert-PostgresRestoreEvidence $catalogBoundEvidence 'SourceEvidence' } '*catalog-bound and requires*'
Require-Rejection { Assert-PostgresRestoreEvidence $catalogBoundEvidence 'RestoredEvidence' -ExpectedMigrationProfile 1 -ExpectedSchemaCatalogSha256 ('c' * 64) } '*does not match the independently trusted SHA-256*'

function ConvertTo-M1MixedHexCase {
    param([string]$Value)

    $characters = $Value.ToCharArray()
    for ($index = 0; $index -lt $characters.Length; $index++) {
        if ([char]::IsLetter($characters[$index])) {
            $characters[$index] = if ($index % 2 -eq 0) {
                [char]::ToUpperInvariant($characters[$index])
            } else {
                [char]::ToLowerInvariant($characters[$index])
            }
        }
    }
    return -join $characters
}

function Write-FinviaM1ReceiptFixture {
    param(
        [string]$EvidenceDirectory,
        [ValidateRange(1, 6)][int]$Profile,
        [string]$ManifestArchive,
        [string]$ManifestAggregate,
        [string]$ReceiptArchive,
        [string]$ReceiptAggregate
    )

    $migrations = @(Get-FinviaM1MigrationIds)
    $source = 'finvia_m1_acceptance_source'
    $target = 'finvia_ag01_verify_m1_acceptance'
    $identity = '10000000000000000001'
    $sourceCatalog = 'c' * 64
    $currentCatalog = 'd' * 64
    $snapshot = '00000001-00000002-1'
    $manifestPath = Join-Path $EvidenceDirectory 'backup.manifest.json'
    $manifest = @{
        artifactSha256 = $ManifestArchive
        logicalDataChecksum = $ManifestAggregate
        migrations = @($migrations[0..($Profile - 1)])
    }
    [IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 5))

    $hashes = @{}
    foreach ($stage in @('source', 'restored', 'admitted', 'upgraded')) {
        $isSource = $stage -ceq 'source'
        $isUpgraded = $stage -ceq 'upgraded'
        $database = if ($isSource) { $source } else { $target }
        $origin = if ($isSource) { 'BackupSnapshot' } else { 'PostRestoreVerification' }
        $history = if ($isUpgraded) { $migrations } else { @($migrations[0..($Profile - 1)]) }
        $catalog = if ($isUpgraded) { $currentCatalog } else { $sourceCatalog }
        $stageAggregate = if ($isUpgraded -and $Profile -lt 6) { 'e' * 64 } else { $ReceiptAggregate }
        $connection = @{
            currentDatabase = $database
            serverPort = 55433
            systemIdentifier = $identity
        }
        if ($isSource) { $connection.importedSnapshotId = $snapshot }
        $evidence = @{
            format = 'finvia-postgres-evidence-v1'
            evidenceOrigin = $origin
            schemaCatalogSha256 = $catalog
            migrations = @($history)
            aggregateSha256 = $stageAggregate
            connection = $connection
        }
        $path = Join-Path $EvidenceDirectory "$stage.evidence.json"
        [IO.File]::WriteAllText($path, ($evidence | ConvertTo-Json -Depth 8))
        $hashes[$stage] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    }

    $checkpointCount = if ($Profile -eq 1) { 0 } else { 1 }
    $manifestFileSha256 = (Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $summary = @{
        requirement = 'NFR-DAT-05'
        profile = $Profile
        currentProfile = 6
        serverPort = 55433
        systemIdentifier = $identity
        trustAnchorSha256 = 'f' * 64
        sourceDatabase = $source
        targetDatabase = $target
        directUpgradeVerified = [bool]($Profile -lt 6)
        rollbackCases = if ($Profile -eq 5) { 6 } else { 0 }
        wrongManifestRejectedBeforeTargetCreation = $true
        totalCompanies = 2
        validChains = 2
        invalidChains = 0
        executionErrors = 0
        skippedCompanies = 0
        sourceCatalogSha256 = $sourceCatalog
        currentCatalogSha256 = $currentCatalog
        backup = @{
            snapshotId = $snapshot
            archiveSha256 = $ReceiptArchive
            aggregateSha256 = $ReceiptAggregate
            sourceEvidenceSha256 = $hashes.source
            manifestFileSha256 = $manifestFileSha256
        }
        guardedRestore = "POSTGRES_RESTORE_VERIFIED: db=$target sourceOrigin=BackupSnapshot restoredOrigin=PostRestoreVerification artifactSha256=$ReceiptArchive aggregateSha256=$ReceiptAggregate"
        restoredEvidenceSha256 = $hashes.restored
        admittedEvidenceSha256 = $hashes.admitted
        upgradedEvidenceSha256 = $hashes.upgraded
        audits = @(foreach ($id in @('00000000000000000000000100', '00000000000000000000000200')) {
            @{
                companyId = $id
                checkpoints = $checkpointCount
                entries = 2
                strict = 'STRICT: IsValid=True, Entries=2, FirstBrokenSeq=none'
                connection = "CONNECTION: Database=$target, User=finvia_app, ReadOnly=on"
            }
        })
    }
    [IO.File]::WriteAllText(
        (Join-Path $EvidenceDirectory 'recovery-summary.json'),
        ($summary | ConvertTo-Json -Depth 10))
}

function Set-FinviaM1ReceiptManifestField {
    param(
        [string]$EvidenceDirectory,
        [string]$Field,
        [AllowNull()][object]$Value,
        [switch]$RemoveField
    )

    $manifestPath = Join-Path $EvidenceDirectory 'backup.manifest.json'
    $manifest = [IO.File]::ReadAllText($manifestPath) | ConvertFrom-Json
    if ($RemoveField) {
        $null = $manifest.PSObject.Properties.Remove($Field)
    } else {
        $manifest.$Field = $Value
    }
    [IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 5))

    $summaryPath = Join-Path $EvidenceDirectory 'recovery-summary.json'
    $summary = [IO.File]::ReadAllText($summaryPath) | ConvertFrom-Json
    $summary.backup.manifestFileSha256 = (Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText($summaryPath, ($summary | ConvertTo-Json -Depth 10))
}

$receiptDir = Join-Path ([IO.Path]::GetTempPath()) ('finvia-m1-receipt-test-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $receiptDir -ErrorAction Stop
$receiptFiles = @('recovery-summary.json', 'backup.manifest.json', 'source.evidence.json',
    'restored.evidence.json', 'admitted.evidence.json', 'upgraded.evidence.json')
try {
    $migrations = @(Get-FinviaM1MigrationIds)
    $archive = 'a' * 64
    $aggregate = 'b' * 64
    for ($profile = 1; $profile -le 6; $profile++) {
        $manifestArchive = switch ($profile) {
            1 { $archive.ToUpperInvariant() }
            2 { $archive.ToLowerInvariant() }
            3 { ConvertTo-M1MixedHexCase $archive }
            default { $archive.ToUpperInvariant() }
        }
        $manifestAggregate = switch ($profile) {
            1 { $aggregate.ToUpperInvariant() }
            2 { $aggregate.ToLowerInvariant() }
            3 { ConvertTo-M1MixedHexCase $aggregate }
            default { $aggregate.ToUpperInvariant() }
        }
        $receiptArchive = if ($profile -eq 2) { $archive.ToUpperInvariant() } else { $archive }
        $receiptAggregate = if ($profile -eq 2) { $aggregate.ToUpperInvariant() } else { $aggregate }
        Write-FinviaM1ReceiptFixture $receiptDir $profile $manifestArchive $manifestAggregate $receiptArchive $receiptAggregate
        $summary = [IO.File]::ReadAllText((Join-Path $receiptDir 'recovery-summary.json')) | ConvertFrom-Json
        $expectedRollbackCases = if ($profile -eq 5) { 6 } else { 0 }
        if ($summary.rollbackCases -ne $expectedRollbackCases) {
            throw "Incorrect offline rollback fixture for profile $profile."
        }
        $null = Read-FinviaM1ProfileReceipt $receiptDir $profile
        $script:checks++

        if ($profile -eq 1) {
            $manifestFixture = [IO.File]::ReadAllText((Join-Path $receiptDir 'backup.manifest.json')) | ConvertFrom-Json
            $upgradedFixture = [IO.File]::ReadAllText((Join-Path $receiptDir 'upgraded.evidence.json')) | ConvertFrom-Json
            if ($manifestFixture.migrations.Count -ne 1 -or $upgradedFixture.migrations.Count -ne 6) {
                throw 'Profile 1 must bind a one-migration backup manifest to six-migration upgraded evidence.'
            }
        }
    }

    $invalidDigestCases = @(
        [pscustomobject]@{ field = 'artifactSha256'; kind = 'missing'; value = $null }
        [pscustomobject]@{ field = 'logicalDataChecksum'; kind = 'missing'; value = $null }
        [pscustomobject]@{ field = 'artifactSha256'; kind = 'malformed'; value = 'not-a-digest' }
        [pscustomobject]@{ field = 'logicalDataChecksum'; kind = 'malformed'; value = 'not-a-digest' }
        [pscustomobject]@{ field = 'artifactSha256'; kind = 'truncated'; value = 'a' * 63 }
        [pscustomobject]@{ field = 'logicalDataChecksum'; kind = 'truncated'; value = 'b' * 63 }
        [pscustomobject]@{ field = 'artifactSha256'; kind = 'non-hexadecimal'; value = 'g' * 64 }
        [pscustomobject]@{ field = 'logicalDataChecksum'; kind = 'non-hexadecimal'; value = 'g' * 64 }
        [pscustomobject]@{ field = 'artifactSha256'; kind = 'different'; value = 'f' * 64 }
        [pscustomobject]@{ field = 'logicalDataChecksum'; kind = 'different'; value = 'e' * 64 }
    )
    foreach ($case in $invalidDigestCases) {
        Write-FinviaM1ReceiptFixture $receiptDir 1 $archive.ToUpperInvariant() $aggregate.ToUpperInvariant() $archive $aggregate
        Set-FinviaM1ReceiptManifestField $receiptDir $case.field $case.value -RemoveField:($case.kind -eq 'missing')
        Require-Rejection { Read-FinviaM1ProfileReceipt $receiptDir 1 } '*Inconsistent recovery manifest for profile 1*'
    }

    Write-FinviaM1ReceiptFixture $receiptDir 1 $archive.ToUpperInvariant() $aggregate.ToUpperInvariant() $archive $aggregate
    Set-FinviaM1ReceiptManifestField $receiptDir 'migrations' @($migrations[0], '20261299999999_WrongHistory')
    Require-Rejection { Read-FinviaM1ProfileReceipt $receiptDir 1 } '*Inconsistent recovery manifest for profile 1*'

    Write-FinviaM1ReceiptFixture $receiptDir 1 $archive.ToUpperInvariant() $aggregate.ToUpperInvariant() $archive $aggregate
    $upgradedPath = Join-Path $receiptDir 'upgraded.evidence.json'
    [IO.File]::AppendAllText($upgradedPath, ' ')
    Require-Rejection { Read-FinviaM1ProfileReceipt $receiptDir 1 } '*mismatched recovery evidence*upgraded*'
    [IO.File]::Delete($upgradedPath)
    Require-Rejection { Read-FinviaM1ProfileReceipt $receiptDir 1 } '*Missing or mismatched recovery evidence*upgraded*'
}
finally {
    foreach ($name in $receiptFiles) { [IO.File]::Delete((Join-Path $receiptDir $name)) }
    [IO.Directory]::Delete($receiptDir)
}

$receipts = @(foreach ($profile in 1..6) {
    [pscustomobject]@{ profile = $profile; systemIdentifier = "1000000000000000000$profile"; summarySha256 = [string]$profile * 64 }
})
Assert-FinviaM1ProfileBatch $receipts
$script:checks++
Require-Rejection { Assert-FinviaM1ProfileBatch $receipts[0..4] } '*six distinct*'
$receipts[5].systemIdentifier = $receipts[0].systemIdentifier
Require-Rejection { Assert-FinviaM1ProfileBatch $receipts } '*six distinct*'

# Verify rollback contract consistency
Assert-FinviaM1RollbackContract -HistoricalCases 2 -RepairCases 4 -TotalCases 6 -Profile5RollbackCases 6 -OtherProfileRollbackCases 0
$script:checks++

# Run negative tests for rollback contract
Test-FinviaM1RollbackContractNegatives
$script:checks++

Write-Output "M1_CLOSURE_OFFLINE_PASSED: Checks=$script:checks"
