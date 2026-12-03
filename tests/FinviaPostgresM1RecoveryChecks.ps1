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
    param([string[]]$Lines, [string]$DataDirectory, [int]$ExpectedProcessId)

    if ($Lines.Count -lt 4 -or $Lines[0] -cnotmatch '\A[1-9][0-9]{0,8}\z' -or
        [IO.Path]::GetFullPath($Lines[1]) -ine $DataDirectory -or
        $Lines[2] -cnotmatch '\A[1-9][0-9]*\z' -or $Lines[3] -cne '55433' -or
        [int]$Lines[0] -ne $ExpectedProcessId) {
        throw 'The postmaster PID file does not identify this isolated M1 run.'
    }
}
