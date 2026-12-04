#requires -Version 5.1

function Assert-FinviaM1RecoveredCompanies {
    param([string[]]$SeedIds, [string[]]$RestoredRows)

    if ($SeedIds.Count -ne 2 -or $SeedIds[0] -ceq $SeedIds[1] -or
        @($SeedIds | Where-Object { $_ -cnotmatch '\A[0-7][0-9A-HJKMNP-TV-Z]{25}\z' }).Count -ne 0) {
        throw 'The fixture must produce exactly two distinct canonical company IDs.'
    }
    $expected = @($SeedIds | ForEach-Object { "$_|1" } | Sort-Object -CaseSensitive)
    $actual = @($RestoredRows | Sort-Object -CaseSensitive)
    if ($actual.Count -ne 2 -or ($actual -join ',') -cne ($expected -join ',')) {
        throw 'Restored company and checkpoint inventory does not match the two seeded companies.'
    }
}

function Assert-FinviaM1StrictAudit {
    param($Result, [string]$Target, [string]$CompanyId)

    $lines = $Result.StandardOutput -split '\r?\n'
    $identity = @($lines | Where-Object { $_ -clike 'CONNECTION:*' })
    $strict = @($lines | Where-Object { $_ -clike 'STRICT:*' })
    if ($Result.ExitCode -ne 0 -or $identity.Count -ne 1 -or
        $identity[0] -cne "CONNECTION: Database=$Target, User=finvia_app, ReadOnly=on" -or
        $strict.Count -ne 1 -or $strict[0] -cne 'STRICT: IsValid=True, Entries=2, FirstBrokenSeq=none') {
        throw "Restored company '$CompanyId' failed strict audit verification or read-only identity."
    }

    [pscustomobject]@{ companyId = $CompanyId; entries = 2; checkpoints = 1; strict = $strict[0]; connection = $identity[0] }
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
        throw 'M1 kernel schema differs from the five-migration reference.'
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
