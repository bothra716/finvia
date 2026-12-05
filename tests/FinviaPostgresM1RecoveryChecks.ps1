#requires -Version 5.1

function Assert-FinviaM1RecoveredCompanies {
    param([string[]]$SeedIds, [string[]]$RestoredRows, [ValidateRange(0, 1)][int]$ExpectedCheckpoints = 1)

    if ($SeedIds.Count -ne 2 -or $SeedIds[0] -ceq $SeedIds[1] -or
        @($SeedIds | Where-Object { $_ -cnotmatch '\A[0-7][0-9A-HJKMNP-TV-Z]{25}\z' }).Count -ne 0) {
        throw 'The fixture must produce exactly two distinct canonical company IDs.'
    }
    $expected = @($SeedIds | ForEach-Object { "$_|$ExpectedCheckpoints" } | Sort-Object -CaseSensitive)
    $actual = @($RestoredRows | Sort-Object -CaseSensitive)
    if ($actual.Count -ne 2 -or ($actual -join ',') -cne ($expected -join ',')) {
        throw 'Restored company and checkpoint inventory does not match the two seeded companies.'
    }
}

function Get-FinviaM1PhaseStatus {
    param([AllowEmptyString()][string]$StandardOutput = '')

    $started = New-Object System.Collections.Generic.List[string]
    $completed = New-Object System.Collections.Generic.List[string]
    $open = New-Object System.Collections.Generic.List[string]
    $invalidCount = 0
    $allowedSteps = @{
        'normal-upgrade' = @('reset-initial', 'prepare', 'upgrade', 'reset')
        'failed-upgrade-conflict' = @('prepare', 'rejection', 'rollback-verification', 'retry', 'reset')
        'failed-upgrade-interrupted' = @('prepare', 'rejection', 'rollback-verification', 'retry', 'reset')
        'repair-rollback-collision' = @('prepare', 'rejection', 'rollback-verification', 'retry', 'reset')
        'repair-rollback-interrupted' = @('prepare', 'rejection', 'rollback-verification', 'retry', 'reset')
        'malformed-family-rejection' = @('prepare', 'rejection', 'rollback-verification', 'retry', 'reset')
        'malformed-session-id-rejection' = @('prepare', 'rejection', 'rollback-verification', 'retry', 'reset')
        'final-prepare' = @('prepare')
        'upgrade-restored-prior' = @('upgrade')
    }

    foreach ($rawLine in ($StandardOutput -split '\r?\n')) {
        $line = $rawLine.Trim()
        $kind = if ($line.StartsWith('M1_PHASE_STARTED:', [StringComparison]::Ordinal)) {
            'STARTED'
        } elseif ($line.StartsWith('M1_PHASE_COMPLETED:', [StringComparison]::Ordinal)) {
            'COMPLETED'
        } else {
            continue
        }

        $match = [regex]::Match($line, "^M1_PHASE_${kind}: profile=(?<profile>[1-5]) scenario=(?<scenario>[a-z-]+) step=(?<step>[a-z-]+)$")
        if (-not $match.Success) {
            $invalidCount++
            continue
        }
        $profile = [int]$match.Groups['profile'].Value
        $scenario = $match.Groups['scenario'].Value
        $step = $match.Groups['step'].Value
        if (-not $allowedSteps.ContainsKey($scenario) -or $step -cnotin $allowedSteps[$scenario] -or
            (($scenario -notin @('normal-upgrade', 'final-prepare', 'upgrade-restored-prior')) -and $profile -ne 5)) {
            $invalidCount++
            continue
        }

        $phase = "profile=$profile scenario=$scenario step=$step"
        if ($kind -ceq 'STARTED') {
            if ($open.Contains($phase)) {
                $invalidCount++
                continue
            }
            $started.Add($phase)
            $open.Add($phase)
        } else {
            $idx = $open.IndexOf($phase)
            if ($idx -lt 0) {
                $invalidCount++
                continue
            }
            $completed.Add($phase)
            $open.RemoveAt($idx)
        }
    }

    [pscustomobject][ordered]@{
        startedPhases      = @($started)
        completedPhases    = @($completed)
        incompletePhases   = @($open)
        invalidPhaseMarkerCount = $invalidCount
        lastStartedPhase   = if ($started.Count -gt 0) { $started[$started.Count - 1] } else { $null }
        lastCompletedPhase = if ($completed.Count -gt 0) { $completed[$completed.Count - 1] } else { $null }
    }
}

function Assert-FinviaM1DiagnosticRetention {
    param(
        $Result,
        [string[]]$RequiredPaths,
        [string]$Operation = '',
        [string[]]$SecretsToRedact = @()
    )

    $missing = @($RequiredPaths | Where-Object { -not (Test-Path -LiteralPath $_ -PathType Leaf) })
    $captureError = if ($null -ne $Result.PSObject.Properties['DiagnosticCaptureError']) {
        [string]$Result.DiagnosticCaptureError
    } else {
        ''
    }
    if ($missing.Count -eq 0 -and [string]::IsNullOrWhiteSpace($captureError)) { return }

    $stderr = if ($null -ne $Result.PSObject.Properties['StandardError']) { [string]$Result.StandardError } else { '' }
    $safeStderr = if (Get-Command Protect-FinviaDiagnosticText -ErrorAction SilentlyContinue) {
        Protect-FinviaDiagnosticText -Text $stderr -SecretsToRedact $SecretsToRedact
    } else {
        '[stderr omitted: diagnostic sanitizer unavailable]'
    }
    $safeCaptureError = if (Get-Command Protect-FinviaDiagnosticText -ErrorAction SilentlyContinue) {
        Protect-FinviaDiagnosticText -Text $captureError -SecretsToRedact $SecretsToRedact
    } else {
        '[capture error omitted: diagnostic sanitizer unavailable]'
    }
    $details = @("exit $($Result.ExitCode)")
    if (-not [string]::IsNullOrWhiteSpace($Operation)) { $details += "operation=$Operation" }
    if ($missing.Count -gt 0) { $details += "missing=$($missing -join ';')" }
    if (-not [string]::IsNullOrWhiteSpace($safeCaptureError)) { $details += "diagnostic capture failed: $safeCaptureError" }
    if (-not [string]::IsNullOrWhiteSpace($safeStderr)) { $details += "stderr=$safeStderr" }
    throw "Required M1 diagnostics were not retained ($($details -join ', '))."
}

function Assert-FinviaM1MigrationMarker {
    param(
        $Result,
        [string]$Marker,
        [string]$Operation = '',
        [int]$Profile = 0,
        [string]$DiagnosticPath = '',
        [string[]]$SecretsToRedact = @()
    )

    $prefix = $Marker.Substring(0, $Marker.IndexOf(':') + 1)
    $stdoutText = if ($null -ne $Result.StandardOutput) { [string]$Result.StandardOutput } else { '' }
    $stderrText = if ($null -ne $Result.PSObject.Properties['StandardError'] -and $null -ne $Result.StandardError) { [string]$Result.StandardError } else { '' }
    $lines = @($stdoutText -split '\r?\n' | Where-Object { $_.StartsWith($prefix, [StringComparison]::Ordinal) })
    $actualStatus = if ($lines.Count -eq 0) {
        'Missing'
    } elseif ($lines.Count -gt 1) {
        'MultipleMatches'
    } elseif ($lines[0] -cne $Marker) {
        'Mismatch'
    } else {
        'Matched'
    }

    $phaseStatus = Get-FinviaM1PhaseStatus -StandardOutput $stdoutText
    $diagnosticCaptureError = if ($null -ne $Result.PSObject.Properties['DiagnosticCaptureError']) {
        [string]$Result.DiagnosticCaptureError
    } else {
        ''
    }
    $sanitizedStderr = if (Get-Command Protect-FinviaDiagnosticText -ErrorAction SilentlyContinue) {
        Protect-FinviaDiagnosticText -Text $stderrText -SecretsToRedact $SecretsToRedact
    } else {
        '[stderr omitted: diagnostic sanitizer unavailable]'
    }
    if (-not [string]::IsNullOrWhiteSpace($DiagnosticPath)) {
        try {
            if (-not (Get-Command Protect-FinviaDiagnosticText -ErrorAction SilentlyContinue)) {
                throw 'diagnostic sanitizer unavailable'
            }
            $sanitizedLines = @(foreach ($l in $lines) {
                Protect-FinviaDiagnosticText -Text $l -SecretsToRedact $SecretsToRedact
            })
            $record = [ordered]@{
                operation          = $Operation
                profile            = $Profile
                exitCode           = $Result.ExitCode
                expectedMarker     = $Marker
                actualMarkerStatus = $actualStatus
                actualMarkerLines  = $sanitizedLines
                lastStartedPhase   = $phaseStatus.lastStartedPhase
                lastCompletedPhase = $phaseStatus.lastCompletedPhase
                incompletePhases   = $phaseStatus.incompletePhases
                invalidPhaseMarkerCount = $phaseStatus.invalidPhaseMarkerCount
                stdoutLogPath      = if ($null -ne $Result.PSObject.Properties['StdoutLogPath']) { $Result.StdoutLogPath } else { $null }
                stderrLogPath      = if ($null -ne $Result.PSObject.Properties['StderrLogPath']) { $Result.StderrLogPath } else { $null }
                stderrPreview      = $sanitizedStderr
            }
            $json = $record | ConvertTo-Json -Depth 6
            if (Get-Command Write-FinviaCreateOnlyDiagnosticFile -ErrorAction SilentlyContinue) {
                Write-FinviaCreateOnlyDiagnosticFile -Path $DiagnosticPath -Content $json
            } else {
                $fullPath = [IO.Path]::GetFullPath($DiagnosticPath)
                $bytes = [System.Text.UTF8Encoding]::new($false).GetBytes($json)
                $stream = [IO.File]::Open($fullPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
                try { $stream.Write($bytes, 0, $bytes.Length); $stream.Flush() } finally { $stream.Dispose() }
            }
        }
        catch {
            $captureFailure = if (Get-Command Protect-FinviaDiagnosticText -ErrorAction SilentlyContinue) {
                Protect-FinviaDiagnosticText -Text $_.Exception.Message -SecretsToRedact $SecretsToRedact
            } else {
                '[diagnostic error omitted: sanitizer unavailable]'
            }
            if ($null -eq $Result.PSObject.Properties['DiagnosticCaptureError']) {
                $Result | Add-Member -NotePropertyName 'DiagnosticCaptureError' -NotePropertyValue $captureFailure -Force
            } else {
                $Result.DiagnosticCaptureError = (@([string]$Result.DiagnosticCaptureError, $captureFailure) |
                    Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) -join '; '
            }
            $diagnosticCaptureError = [string]$Result.DiagnosticCaptureError
        }
    }

    if ($phaseStatus.invalidPhaseMarkerCount -gt 0) {
        $actualStatus = 'InvalidPhaseMarker'
    }
    if ($Result.ExitCode -eq 0 -and $actualStatus -ceq 'Matched' -and
        -not [string]::IsNullOrWhiteSpace($DiagnosticPath) -and
        -not (Test-Path -LiteralPath $DiagnosticPath -PathType Leaf)) {
        $diagnosticCaptureError = 'successful verification did not retain its marker diagnostic file'
    }
    if ($Result.ExitCode -ne 0 -or $actualStatus -cne 'Matched' -or
        -not [string]::IsNullOrWhiteSpace($diagnosticCaptureError)) {
        $details = @("exit $($Result.ExitCode)", "status=$actualStatus", "expected='$Marker'")
        if (-not [string]::IsNullOrWhiteSpace($Operation)) { $details += "operation=$Operation" }
        if ($Profile -gt 0) { $details += "profile=$Profile" }
        if ($phaseStatus.incompletePhases.Count -gt 0) {
            $details += "incompletePhases=$($phaseStatus.incompletePhases -join ';')"
        }
        if ($phaseStatus.invalidPhaseMarkerCount -gt 0) { $details += "invalid phase marker count=$($phaseStatus.invalidPhaseMarkerCount)" }
        if (-not [string]::IsNullOrWhiteSpace($diagnosticCaptureError)) {
            $captureText = if (Get-Command Protect-FinviaDiagnosticText -ErrorAction SilentlyContinue) {
                Protect-FinviaDiagnosticText -Text $diagnosticCaptureError -SecretsToRedact $SecretsToRedact
            } else { '[capture error omitted: diagnostic sanitizer unavailable]' }
            $details += "diagnostic marker retention failed: $captureText"
        }
        if (-not [string]::IsNullOrWhiteSpace($sanitizedStderr)) { $details += "stderr=$sanitizedStderr" }
        throw "Populated migration verification failed at $prefix ($($details -join ', '))."
    }
}

function Assert-FinviaM1UpgradedEvidence {
    param($Before, $After, [ValidateRange(1, 6)][int]$Profile)

    $expected = @(Get-FinviaM1MigrationIds)
    foreach ($record in @(@{ evidence = $Before; version = $Profile }, @{ evidence = $After; version = 6 })) {
        $version = $record.version
        $migrations = $record.evidence.migrations
        if ($migrations -isnot [array] -or ($migrations -join ',') -cne ($expected[0..($version - 1)] -join ',')) {
            throw 'Upgraded evidence has an unexpected migration history.'
        }
        $digests = $record.evidence.tableDigests
        $expectedTables = @(Get-ExpectedM1Tables $version | Sort-Object -CaseSensitive)
        if ($digests -isnot [array] -or
            ((@($digests | ForEach-Object { $_.tableName } | Sort-Object -CaseSensitive)) -join ',') -cne ($expectedTables -join ',') -or
            @($digests | Where-Object { $_.sha256 -cnotmatch '\A[0-9a-f]{64}\z' -or
                ($_.rowCount -isnot [long] -and $_.rowCount -isnot [int]) -or $_.rowCount -lt 0 }).Count -ne 0 -or
            ($digests | Where-Object { $_.tableName -ceq '__EFMigrationsHistory' }).rowCount -ne $version) {
            throw 'Upgraded evidence has an unexpected table digest inventory.'
        }
    }

    foreach ($table in $Before.tableDigests) {
        $name = $table.tableName
        $actual = $After.tableDigests | Where-Object { $_.tableName -ceq $name }
        if ($Profile -lt 6 -and $name -ceq '__EFMigrationsHistory') { continue }
        # Fixture row comparisons separately check the changed columns and the retired refresh tokens.
        $digestMayChange = ($Profile -lt 6 -and $name -ceq 'sec_session') -or
            ($Profile -lt 5 -and $name -ceq 'plt_command_idempotency')
        if ($actual.rowCount -ne $table.rowCount -or (-not $digestMayChange -and $actual.sha256 -cne $table.sha256)) {
            throw "Upgraded evidence changed data in '$name'."
        }
    }

    $oldSecurity = $Before.securityMetadata
    $newSecurity = $After.securityMetadata
    $checkpoint = 'plt_audit_checkpoint'
    $addedCheckpoint = $Profile -eq 1
    foreach ($section in @('schemaOwnership', 'tables', 'columnAcls', 'functions', 'defaultPrivileges', 'policies',
            'triggers', 'databaseSecurity', 'roleSecurity', 'effectiveTablePrivileges')) {
        $observed = $newSecurity.$section
        if ($addedCheckpoint -and $section -cin @('tables', 'policies', 'triggers', 'effectiveTablePrivileges')) {
            $observed = @($observed | Where-Object { $_.tableName -cne $checkpoint })
        }
        Assert-FinviaM1SameMetadata $oldSecurity.$section $observed $section
    }
    $relations = $newSecurity.objectInventory.relations
    if ($addedCheckpoint) { $relations = @($relations | Where-Object { $_.name -cne $checkpoint }) }
    Assert-FinviaM1SameMetadata $oldSecurity.objectInventory.relations $relations 'relations'
    Assert-FinviaM1SameMetadata $oldSecurity.objectInventory.procedures $newSecurity.objectInventory.procedures 'procedures'

    # Compare effective grants for all new columns with their existing table contract.
    $added = @{}
    if ($Profile -lt 4) { $added['sec_session/family_id'] = 'sec_session/session_id' }
    if ($Profile -lt 5) { $added['plt_command_idempotency/request_hash'] = 'plt_command_idempotency/command_id' }
    if ($addedCheckpoint) {
        $checkpointDigest = $After.tableDigests | Where-Object { $_.tableName -ceq $checkpoint }
        $table = @($newSecurity.tables | Where-Object { $_.tableName -ceq $checkpoint })
        $eventTable = @($oldSecurity.tables | Where-Object { $_.tableName -ceq 'plt_audit_event' })
        $relation = @($newSecurity.objectInventory.relations | Where-Object { $_.name -ceq $checkpoint })
        if ($checkpointDigest.rowCount -ne 0 -or
            $checkpointDigest.sha256 -cne 'e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855' -or
            $table.Count -ne 1 -or $table[0].owner -cne 'finvia_owner' -or
            $table[0].rowSecurityEnabled -cne $true -or $table[0].forceRowSecurity -cne $true -or
            $relation.Count -ne 1 -or $relation[0].relkind -cne 'r' -or $relation[0].owner -cne 'finvia_owner' -or
            $eventTable.Count -ne 1 -or $table[0].aclState -cne $eventTable[0].aclState) {
            throw 'Unexpected checkpoint security or data after the profile 1 upgrade.'
        }
        Assert-FinviaM1SameMetadata $eventTable[0].aclTuples $table[0].aclTuples 'checkpoint ACL'
        # The independently checked current catalog binds the policy and trigger definitions.
        foreach ($role in @('finvia_owner', 'finvia_app')) {
            $actual = @($newSecurity.effectiveTablePrivileges | Where-Object { $_.tableName -ceq $checkpoint -and $_.role -ceq $role })
            $baseline = @($oldSecurity.effectiveTablePrivileges | Where-Object { $_.tableName -ceq 'plt_audit_event' -and $_.role -ceq $role })
            if ($actual.Count -ne 1 -or $baseline.Count -ne 1) { throw 'Unexpected checkpoint grant inventory.' }
            foreach ($privilege in @('SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER', 'MAINTAIN')) {
                if ($actual[0].$privilege -cne $baseline[0].$privilege) { throw 'Unexpected checkpoint effective grant.' }
            }
        }
        foreach ($column in @('company_id', 'checkpoint_id', 'checkpoint_seq', 'chain_hash', 'entry_count', 'created_at', 'created_by')) {
            $added["$checkpoint/$column"] = 'plt_audit_event/event_id'
        }
    }

    $oldColumns = @($oldSecurity.effectiveColumnPrivileges)
    $newColumns = @($newSecurity.effectiveColumnPrivileges)
    $preserved = @($newColumns | Where-Object { -not $added.ContainsKey("$($_.tableName)/$($_.columnName)") })
    if ($newColumns.Count -ne ($oldColumns.Count + 2 * $added.Count)) {
        throw 'Unexpected effective grant inventory after the upgrade.'
    }
    Assert-FinviaM1SameMetadata $oldColumns $preserved 'effective column privileges'
    foreach ($key in $added.Keys) {
        foreach ($role in @('finvia_owner', 'finvia_app')) {
            $baseline = @($oldColumns | Where-Object { "$($_.tableName)/$($_.columnName)" -ceq $added[$key] -and $_.role -ceq $role })
            $actual = @($newColumns | Where-Object { "$($_.tableName)/$($_.columnName)" -ceq $key -and $_.role -ceq $role })
            if ($baseline.Count -ne 1 -or $actual.Count -ne 1) { throw "Unexpected effective grant inventory for '$key'." }
            foreach ($privilege in @('SELECT', 'INSERT', 'UPDATE', 'REFERENCES')) {
                if ($baseline[0].$privilege -cne $actual[0].$privilege) { throw "Unexpected effective grant for '$key'." }
            }
        }
    }
}

function Assert-FinviaM1SameMetadata {
    param($Before, $After, [string]$Section)

    if ($null -eq $Before -or $null -eq $After -or
        (ConvertTo-Json -InputObject $Before -Compress -Depth 20) -cne
        (ConvertTo-Json -InputObject $After -Compress -Depth 20)) {
        throw "Upgraded evidence changed security metadata '$Section'."
    }
}

function Assert-FinviaM1StrictAudit {
    param($Result, [string]$Target, [string]$CompanyId, [ValidateRange(0, 1)][int]$ExpectedCheckpoints = 1)

    $lines = $Result.StandardOutput -split '\r?\n'
    $identity = @($lines | Where-Object { $_ -clike 'CONNECTION:*' })
    $strict = @($lines | Where-Object { $_ -clike 'STRICT:*' })
    if ($Result.ExitCode -ne 0 -or $identity.Count -ne 1 -or
        $identity[0] -cne "CONNECTION: Database=$Target, User=finvia_app, ReadOnly=on" -or
        $strict.Count -ne 1 -or $strict[0] -cne 'STRICT: IsValid=True, Entries=2, FirstBrokenSeq=none') {
        throw "Restored company '$CompanyId' failed strict audit verification or read-only identity."
    }

    [pscustomobject]@{ companyId = $CompanyId; entries = 2; checkpoints = $ExpectedCheckpoints; strict = $strict[0]; connection = $identity[0] }
}

function Read-FinviaM1BackupMarker {
    param([string[]]$OutputLines)

    $markers = @($OutputLines | Where-Object { $_ -clike 'POSTGRES_CONSISTENT_BACKUP_CREATED:*' })
    if ($markers.Count -ne 1) { throw 'Expected exactly one shared-snapshot publication marker.' }
    $pattern = '\APOSTGRES_CONSISTENT_BACKUP_CREATED: db=finvia_m1_acceptance_source snapshotId=(?<snapshot>[0-9A-Fa-f]+-[0-9A-Fa-f]+-[0-9]+)' +
        ' publishedDir=.+? backupPath=.+? backupSha256=(?<archive>[0-9a-f]{64}) evidencePath=.+? evidenceSha256=(?<source>[0-9a-f]{64})' +
        ' manifestPath=.+? manifestSha256=(?<manifest>[0-9a-f]{64}) aggregateSha256=(?<aggregate>[0-9a-f]{64})\z'
    $match = [regex]::Match($markers[0], $pattern)
    if (-not $match.Success) { throw 'Malformed shared-snapshot publication marker.' }
    [pscustomobject]@{
        snapshotId = $match.Groups['snapshot'].Value
        archiveSha256 = $match.Groups['archive'].Value
        sourceEvidenceSha256 = $match.Groups['source'].Value
        manifestFileSha256 = $match.Groups['manifest'].Value
        aggregateSha256 = $match.Groups['aggregate'].Value
    }
}

function Read-FinviaM1ProfileReceipt {
    param([string]$EvidenceDirectory, [ValidateRange(1, 6)][int]$Profile)

    $source = 'finvia_m1_acceptance_source'
    $target = 'finvia_ag01_verify_m1_acceptance'
    $summaryPath = Join-Path $EvidenceDirectory 'recovery-summary.json'
    $summary = [IO.File]::ReadAllText($summaryPath) | ConvertFrom-Json
    $rollbackCases = if ($Profile -eq 5) { 6 } else { 0 }
    if ($summary.requirement -cne 'NFR-DAT-05' -or $summary.profile -ne $Profile -or $summary.currentProfile -ne 6 -or
        $summary.serverPort -ne 55433 -or $summary.sourceDatabase -cne $source -or $summary.targetDatabase -cne $target -or
        $summary.systemIdentifier -cnotmatch '\A[1-9][0-9]{0,19}\z' -or
        $summary.trustAnchorSha256 -cnotmatch '\A[0-9a-f]{64}\z' -or
        $summary.directUpgradeVerified -isnot [bool] -or $summary.directUpgradeVerified -ne ($Profile -lt 6) -or
        $summary.rollbackCases -ne $rollbackCases -or
        $summary.wrongManifestRejectedBeforeTargetCreation -isnot [bool] -or -not $summary.wrongManifestRejectedBeforeTargetCreation -or
        $summary.totalCompanies -ne 2 -or $summary.validChains -ne 2 -or $summary.invalidChains -ne 0 -or
        $summary.executionErrors -ne 0 -or $summary.skippedCompanies -ne 0 -or $summary.audits -isnot [array]) {
        throw "Incomplete M1 recovery receipt for profile $Profile."
    }
    Assert-FinviaPostgresM1Endpoint '127.0.0.1' 55433 $summary.systemIdentifier 'Source' $source
    $checkpointCount = if ($Profile -eq 1) { 0 } else { 1 }
    $companies = @($summary.audits | ForEach-Object { $_.companyId })
    $inventory = @($summary.audits | ForEach-Object { "$($_.companyId)|$($_.checkpoints)" })
    Assert-FinviaM1RecoveredCompanies -SeedIds $companies -RestoredRows $inventory -ExpectedCheckpoints $checkpointCount
    foreach ($audit in $summary.audits) {
        if ($audit.entries -ne 2 -or $audit.strict -cne 'STRICT: IsValid=True, Entries=2, FirstBrokenSeq=none' -or
            $audit.connection -cne "CONNECTION: Database=$target, User=finvia_app, ReadOnly=on") {
            throw "Incomplete strict audit receipt for profile $Profile."
        }
    }

    $archive = $summary.backup.archiveSha256
    $aggregate = $summary.backup.aggregateSha256
    $snapshot = $summary.backup.snapshotId
    $expectedMarker = "POSTGRES_RESTORE_VERIFIED: db=$target sourceOrigin=BackupSnapshot restoredOrigin=PostRestoreVerification artifactSha256=$archive aggregateSha256=$aggregate"
    if ($archive -cnotmatch '\A[0-9A-Fa-f]{64}\z' -or $aggregate -cnotmatch '\A[0-9A-Fa-f]{64}\z' -or
        $snapshot -cnotmatch '\A[0-9A-Fa-f]+-[0-9A-Fa-f]+-[0-9]+\z' -or $summary.guardedRestore -cne $expectedMarker) {
        throw "Missing trusted checksum binding for profile $Profile."
    }
    $hashes = [ordered]@{
        'backup.manifest.json' = $summary.backup.manifestFileSha256
        'source.evidence.json' = $summary.backup.sourceEvidenceSha256
        'restored.evidence.json' = $summary.restoredEvidenceSha256
        'admitted.evidence.json' = $summary.admittedEvidenceSha256
        'upgraded.evidence.json' = $summary.upgradedEvidenceSha256
    }
    foreach ($name in $hashes.Keys) {
        $path = Join-Path $EvidenceDirectory $name
        if ($hashes[$name] -cnotmatch '\A[0-9a-f]{64}\z' -or -not (Test-Path -LiteralPath $path -PathType Leaf) -or
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ine $hashes[$name]) {
            throw "Missing or mismatched recovery evidence '$name' for profile $Profile."
        }
    }
    $migrations = @(Get-FinviaM1MigrationIds)
    $manifest = [IO.File]::ReadAllText((Join-Path $EvidenceDirectory 'backup.manifest.json')) | ConvertFrom-Json
    $manifestArchive = if ($null -ne $manifest.PSObject.Properties['artifactSha256']) { [string]$manifest.artifactSha256 } else { '' }
    $manifestAggregate = if ($null -ne $manifest.PSObject.Properties['logicalDataChecksum']) { [string]$manifest.logicalDataChecksum } else { '' }
    $sha256Pattern = '\A[0-9A-Fa-f]{64}\z'
    if ($manifestArchive -cnotmatch $sha256Pattern -or [string]$archive -cnotmatch $sha256Pattern -or
        $manifestAggregate -cnotmatch $sha256Pattern -or [string]$aggregate -cnotmatch $sha256Pattern -or
        $manifestArchive.ToUpperInvariant() -cne ([string]$archive).ToUpperInvariant() -or
        $manifestAggregate.ToUpperInvariant() -cne ([string]$aggregate).ToUpperInvariant() -or
        $manifest.migrations -isnot [array] -or ($manifest.migrations -join ',') -cne ($migrations[0..($Profile - 1)] -join ',')) {
        throw "Inconsistent recovery manifest for profile $Profile."
    }
    $profiles = [ordered]@{ source = $Profile; restored = $Profile; admitted = $Profile; upgraded = 6 }
    foreach ($stage in $profiles.Keys) {
        $version = $profiles[$stage]
        $evidence = [IO.File]::ReadAllText((Join-Path $EvidenceDirectory "$stage.evidence.json")) | ConvertFrom-Json
        $isSource = $stage -ceq 'source'
        $db = if ($isSource) { $source } else { $target }
        $origin = if ($isSource) { 'BackupSnapshot' } else { 'PostRestoreVerification' }
        $catalog = if ($stage -ceq 'upgraded') { $summary.currentCatalogSha256 } else { $summary.sourceCatalogSha256 }
        Assert-FinviaM1CatalogEvidence $evidence $catalog $stage
        if ($evidence.evidenceOrigin -cne $origin -or $evidence.connection.currentDatabase -cne $db -or
            $evidence.connection.systemIdentifier -cne $summary.systemIdentifier -or $evidence.connection.serverPort -ne 55433 -or
            $evidence.migrations -isnot [array] -or ($evidence.migrations -join ',') -cne ($migrations[0..($version - 1)] -join ',') -or
            ($isSource -and $evidence.connection.importedSnapshotId -cne $snapshot) -or
            $evidence.aggregateSha256 -cnotmatch '\A[0-9A-Fa-f]{64}\z' -or
            (($stage -cne 'upgraded' -or $Profile -eq 6) -and $evidence.aggregateSha256 -ine $aggregate)) {
            throw "Inconsistent $stage evidence for profile $Profile."
        }
    }

    [pscustomobject][ordered]@{
        profile = $Profile
        systemIdentifier = $summary.systemIdentifier
        summarySha256 = (Get-FileHash -LiteralPath $summaryPath -Algorithm SHA256).Hash.ToLowerInvariant()
    }
}

function Assert-FinviaM1ProfileBatch {
    param([object[]]$Receipts)

    if ($Receipts.Count -ne 6 -or ($Receipts.profile -join ',') -cne '1,2,3,4,5,6' -or
        @($Receipts.systemIdentifier | Sort-Object -Unique).Count -ne 6 -or
        @($Receipts.summarySha256 | Sort-Object -Unique).Count -ne 6 -or
        @($Receipts | Where-Object { $_.systemIdentifier -cnotmatch '\A[1-9][0-9]{0,19}\z' -or
                $_.summarySha256 -cnotmatch '\A[0-9a-f]{64}\z' }).Count -ne 0) {
        throw 'The migration batch requires six distinct independently verified profile receipts.'
    }
}

function Assert-FinviaM1PostmasterPid {
    param([string[]]$Lines, [string]$DataDirectory, [int]$ExpectedProcessId, [ValidateSet('55433', '55434')][int]$ExpectedPort = 55433)

    if ($Lines.Count -lt 4 -or $Lines[0] -cnotmatch '\A[1-9][0-9]{0,8}\z' -or
        [IO.Path]::GetFullPath($Lines[1]) -ine $DataDirectory -or
        $Lines[2] -cnotmatch '\A[1-9][0-9]*\z' -or $Lines[3] -cne [string]$ExpectedPort -or
        [int]$Lines[0] -ne $ExpectedProcessId) {
        throw 'The postmaster PID file does not identify this isolated M1 run.'
    }
}

function Assert-FinviaM1KernelResults {
    param([xml]$Trx)

    $root = "/*[local-name()='TestRun']"
    $counts = $Trx.SelectSingleNode("$root/*[local-name()='ResultSummary']/*[local-name()='Counters']")
    $results = @($Trx.SelectNodes("$root/*[local-name()='Results']/*[local-name()='UnitTestResult']"))
    $tests = @(
        'PostgreSql_denied_mutation_records_one_audit_event_and_no_business_effects',
        'PostgreSql_application_filter_and_write_guard_isolate_two_existing_companies',
        'PostgreSql_runtime_sql_cannot_read_update_or_insert_across_existing_companies',
        'PostgreSql_resolves_active_parameters_by_transaction_date_without_fallback',
        'PostgreSql_audit_insert_failure_rolls_back_the_entire_mutating_command'
    )
    $expected = @($tests | ForEach-Object { "Finvia.IntegrationTests.M1KernelVerificationTests.$_" })
    $passed = @($results | Where-Object { $_.GetAttribute('outcome') -ceq 'Passed' } |
        ForEach-Object { $_.GetAttribute('testName') })
    if ($null -eq $counts -or $counts.GetAttribute('total') -cne '5' -or $counts.GetAttribute('executed') -cne '5' -or
        $counts.GetAttribute('passed') -cne '5' -or $counts.GetAttribute('failed') -cne '0' -or
        $counts.GetAttribute('error') -cne '0' -or $counts.GetAttribute('notExecuted') -cne '0' -or
        $results.Count -ne 5 -or $passed.Count -ne 5 -or @(Compare-Object $expected $passed -CaseSensitive).Count -ne 0) {
        throw 'The isolated kernel batch must report exactly the five expected PostgreSQL passes with zero failures or skips.'
    }
}

function Complete-FinviaM1KernelAdmissionSql {
    param([string]$AdmissionSql, [string]$CatalogQuery, [string]$ExpectedSchema, [string]$ActualSchema)

    try {
        $bytes = [Convert]::FromBase64String($ExpectedSchema)
        $inventory = [Text.UTF8Encoding]::new($false, $true).GetString($bytes) | ConvertFrom-Json -ErrorAction Stop
    }
    catch { throw 'Missing or invalid M1 kernel reference schema inventory.' }
    if ($null -eq $inventory -or [Convert]::ToBase64String($bytes) -cne $ExpectedSchema) {
        throw 'Missing or invalid M1 kernel reference schema inventory.'
    }
    foreach ($category in @('columns', 'constraints', 'indexes')) {
        $property = $inventory.PSObject.Properties[$category]
        if ($null -eq $property -or $property.Value -isnot [array] -or $property.Value.Count -lt 1) {
            throw 'Incomplete M1 kernel reference schema inventory.'
        }
    }
    if (-not [string]::Equals($ExpectedSchema, $ActualSchema, [StringComparison]::Ordinal)) {
        throw 'M1 kernel schema differs from the migration-derived reference.'
    }

    $guard = '/* M1_KERNEL_SCHEMA_MISMATCH */ TRUE'
    $position = $AdmissionSql.IndexOf($guard, [StringComparison]::Ordinal)
    if ([string]::IsNullOrWhiteSpace($CatalogQuery) -or $position -lt 0 -or
        $position -ne $AdmissionSql.LastIndexOf($guard, [StringComparison]::Ordinal)) {
        throw 'Expected exactly one M1 kernel schema guard and its catalog query.'
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
    # Use the reference bytes again in the transaction that grants CONNECT.
    $comparison = "pg_catalog.encode(pg_catalog.sha256(pg_catalog.convert_to((" +
        [Environment]::NewLine + $CatalogQuery + [Environment]::NewLine +
        ")::text, 'UTF8')), 'hex') IS DISTINCT FROM '$hash'"
    return $AdmissionSql.Replace($guard, $comparison)
}

function Get-FinviaM1KernelAdmissionDiagnostic {
    param([string]$StandardError)

    # Relay only a fixed admission code. PostgreSQL details, SQL text and client output stay private.
    $checks = @('database_name', 'database_owner', 'public_schema_owner', 'namespace_inventory', 'role_attributes',
        'role_membership', 'database_acl', 'runtime_database_connect', 'runtime_database_create',
        'runtime_database_temporary', 'runtime_control_system_execute', 'runtime_public_schema_usage',
        'runtime_public_schema_create', 'runtime_public_schema_grant_option', 'public_schema_acl')
    $pattern = '(?m)^(?:psql:[^\r\n]*:[ \t]*)?ERROR:[ \t]+M1 kernel admission precondition failed \[(?<check>[a-z_]+)\][ \t]*\r?$'
    $match = [regex]::Match($StandardError, $pattern)
    if ($match.Success -and $match.Groups['check'].Value -cin $checks) {
        return "M1 kernel admission precondition failed [$($match.Groups['check'].Value)]."
    }
    return 'See the PostgreSQL server log in the disposable run directory.'
}
