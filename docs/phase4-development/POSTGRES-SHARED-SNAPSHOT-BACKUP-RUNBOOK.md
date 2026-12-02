# Finvia PostgreSQL Shared-Snapshot Backup & Guarded Restore Runbook (Current M1)

> **Status**: Authoritative current M1 owner runbook (`Windows PowerShell 5.1`).  
> **Supersedes**: All legacy manual `pg_dump` / `createdb` / `pg_restore` / `dropdb` operator instructions (including legacy recipes targeting `finvia_restore_check` and any unversioned operator notes).  
> **Protected databases (never target for restore or drop)**: `finvia_test`, `finvia_restore_check`, `finvia_disposable_m1`, `finvia_ag01_verify_20261202`.

## Preconditions & Scope Limitations

- **Runtime**: Windows PowerShell 5.1 (`powershell.exe`).
- **PostgreSQL 18 Tools**:
  - `C:\Program Files\PostgreSQL\18\bin\psql.exe`
  - `C:\Program Files\PostgreSQL\18\bin\pg_dump.exe`
  - `C:\Program Files\PostgreSQL\18\bin\pg_restore.exe`
  - `C:\Program Files\PostgreSQL\18\bin\createdb.exe`
- **Endpoint & Roles**: Host `127.0.0.1`, port `5432`, expected server address `127.0.0.1`, administrator `postgres` (with `rolsuper`), expected runtime role `finvia_app`.
- **Passwords**: Entered interactively via `Read-Host -AsSecureString`; never hardcoded or logged.
- **Limitation notes**:
  - Windows user-SID ACLs on staging directories isolate other Windows accounts, not another process running under the same Windows identity.
  - Same-volume `Directory.Move` provides atomic directory publication semantics, not power-loss durability.
  - Ordinary `pg_dump -Fc` preserves in-database metadata; cluster-wide `pg_roles` and `pg_hba.conf` are cluster-scoped.

---

## Stage 1 — Owner-Authorized Read-Only Shared-Snapshot Backup (`finvia_test`)

Creates an exclusive restricted staging directory, exports a `REPEATABLE READ READ ONLY` snapshot, streams binary `pg_dump --snapshot=<id>` and `Get-FinviaPostgresBackupEvidence.ps1 -SnapshotId <id>` against the identical snapshot, verifies the v2 manifest, and publishes the complete directory atomically under `C:\Users\mukes\Finvia-Secure-Backups\`. Incomplete `.finvia-stage-*` directories are preserved on failure and never published.

```powershell
$backupRoot = 'C:\Users\mukes\Finvia-Secure-Backups'

$createOut = .\scripts\New-FinviaPostgresConsistentBackup.ps1 `
  -Database finvia_test `
  -OutputDirectory $backupRoot `
  -PgHost 127.0.0.1 `
  -PgPort 5432 `
  -PgUser postgres `
  -PsqlPath 'C:\Program Files\PostgreSQL\18\bin\psql.exe' `
  -PgDumpPath 'C:\Program Files\PostgreSQL\18\bin\pg_dump.exe' `
  -PgRestorePath 'C:\Program Files\PostgreSQL\18\bin\pg_restore.exe'

$createOut | ForEach-Object { Write-Output $_ }
```

Record the **exact** values from the `POSTGRES_CONSISTENT_BACKUP_CREATED:` output line into explicit variables (do **not** select newest files from disk):

```powershell
$publishedDir = '<exact publishedDir from POSTGRES_CONSISTENT_BACKUP_CREATED>'
$dumpPath     = '<exact backupPath from POSTGRES_CONSISTENT_BACKUP_CREATED>'
$evPath       = '<exact evidencePath from POSTGRES_CONSISTENT_BACKUP_CREATED>'
$manPath      = '<exact manifestPath from POSTGRES_CONSISTENT_BACKUP_CREATED>'
```

---

## Stage 2 — Independent Archive, Evidence, Manifest, Migration, and Snapshot Verification

```powershell
$artifactSha = (Get-FileHash -LiteralPath $dumpPath -Algorithm SHA256).Hash.ToLowerInvariant()
$evidenceSha = (Get-FileHash -LiteralPath $evPath   -Algorithm SHA256).Hash.ToLowerInvariant()
$manifestSha = (Get-FileHash -LiteralPath $manPath  -Algorithm SHA256).Hash.ToLowerInvariant()

.\scripts\Test-FinviaBackupManifest.ps1 `
  -BackupPath $dumpPath `
  -ManifestPath $manPath `
  -PgRestorePath 'C:\Program Files\PostgreSQL\18\bin\pg_restore.exe'

$srcEv  = Get-Content -LiteralPath $evPath  -Raw | ConvertFrom-Json
$srcMan = Get-Content -LiteralPath $manPath -Raw | ConvertFrom-Json

if ($srcEv.evidenceOrigin -cne 'BackupSnapshot' -or $srcMan.evidenceOrigin -cne 'BackupSnapshot') {
    throw 'Expected BackupSnapshot provenance in both source evidence and manifest.'
}
if ([string]::IsNullOrWhiteSpace($srcEv.connection.importedSnapshotId) -or
    $srcEv.connection.importedSnapshotId -cne $srcMan.snapshotId) {
    throw 'Snapshot identity mismatch between source evidence and manifest.'
}

$expectedMigrations = @(
    '20261130122056_InitialCreate',
    '20261130130343_AddAuditCheckpoint',
    '20261130134050_AddStatutoryParameterRangeChecks',
    '20261201131502_AddSessionFamilyId',
    '20261201134444_AddCommandIdempotencyRequestHash'
) | Sort-Object

$actualMigrations = @($srcEv.migrations | Sort-Object)
if (($actualMigrations -join ',') -cne ($expectedMigrations -join ',')) {
    throw ("Unexpected migration profile: " + ($actualMigrations -join ','))
}

$expectedTables = @(
    '__EFMigrationsHistory', 'plt_audit_chain', 'plt_audit_checkpoint', 'plt_audit_event',
    'plt_command_idempotency', 'plt_company', 'plt_company_period', 'plt_outbox',
    'plt_sequence', 'plt_statutory_domain_record', 'plt_statutory_parameter',
    'sec_role', 'sec_role_permission', 'sec_session', 'sec_user', 'sec_user_role'
)
$actualTables = @($srcEv.tableDigests | ForEach-Object { $_.tableName } | Sort-Object)
if (($actualTables -join ',') -cne ($expectedTables -join ',')) {
    throw ("Unexpected 16-table digest inventory: " + ($actualTables -join ','))
}

Write-Output ("STAGE2_VERIFIED: snapshotId={0} artifactSha256={1} evidenceSha256={2} manifestSha256={3} aggregateSha256={4}" -f `
  $srcEv.connection.importedSnapshotId, $artifactSha, $evidenceSha, $manifestSha, $srcEv.aggregateSha256.ToLowerInvariant())
```

---

## Stage 3 — Separately Authorized Guarded Disposable Restore (`finvia_ag01_verify_m1_snapshot`)

- Restored evidence output **must** be placed outside `$publishedDir` (enforced by `Test-FinviaPostgresRestore.ps1`).
- No automatic `DROP DATABASE` is performed; `finvia_ag01_verify_m1_snapshot` is retained for owner inspection.

```powershell
$restoredEvidenceDir = 'C:\Users\mukes\Finvia-Secure-Backups\restore-verifications'
if (-not (Test-Path -LiteralPath $restoredEvidenceDir)) {
    New-Item -ItemType Directory -Path $restoredEvidenceDir -Force | Out-Null
}
$restoredEvidencePath = Join-Path $restoredEvidenceDir 'finvia_ag01_verify_m1_snapshot.restored.evidence.json'

.\scripts\Test-FinviaPostgresRestore.ps1 `
  -BackupPath $dumpPath `
  -ManifestPath $manPath `
  -SourceEvidencePath $evPath `
  -ExpectedSourceDatabase finvia_test `
  -ExpectedSourceEvidenceSha256 $evidenceSha `
  -ExpectedArtifactSha256 $artifactSha `
  -TargetDatabase 'finvia_ag01_verify_m1_snapshot' `
  -ConfirmDisposableRestore 'I_APPROVE_DISPOSABLE_RESTORE_ON_finvia_ag01_verify_m1_snapshot' `
  -PostgresHost 127.0.0.1 `
  -PostgresPort 5432 `
  -AdminUser postgres `
  -ExpectedServerAddr 127.0.0.1 `
  -ExpectedRuntimeRole finvia_app `
  -PostRestoreEvidenceOutputPath $restoredEvidencePath `
  -PsqlPath 'C:\Program Files\PostgreSQL\18\bin\psql.exe' `
  -PgRestorePath 'C:\Program Files\PostgreSQL\18\bin\pg_restore.exe' `
  -CreateDbPath 'C:\Program Files\PostgreSQL\18\bin\createdb.exe'

$rstEv = Get-Content -LiteralPath $restoredEvidencePath -Raw | ConvertFrom-Json
if ($rstEv.evidenceOrigin -cne 'PostRestoreVerification') {
    throw "Expected PostRestoreVerification provenance, got '$($rstEv.evidenceOrigin)'."
}
if ($rstEv.aggregateSha256.ToLowerInvariant() -cne $srcEv.aggregateSha256.ToLowerInvariant()) {
    throw 'Aggregate SHA-256 mismatch between source and restored evidence.'
}
Write-Output ("STAGE3_RESTORE_VERIFIED: db=finvia_ag01_verify_m1_snapshot aggregateSha256={0}" -f $rstEv.aggregateSha256.ToLowerInvariant())
```

## Evidence Schema Compatibility & Canonical ACLs

- [Get-FinviaPostgresBackupEvidence.ps1](../../scripts/Get-FinviaPostgresBackupEvidence.ps1) emits `format = "finvia-postgres-evidence-v1"` with backward-compatible additive fields (`aclState`, `aclTuples` with `granteeKind: "public" | "role"`, `databaseSecurity`, and `roleSecurity`), using PostgreSQL-native `acldefault` and `aclexplode` while preserving all data digest algorithms unchanged.
- [Test-FinviaPostgresRestore.ps1](../../scripts/Test-FinviaPostgresRestore.ps1) accepts equivalent `'default'` (`relacl IS NULL`) vs. `'explicit'` ACLs only when ownership and canonical `aclTuples` match, rejects `'explicit_empty'` (`'{}'::aclitem[]`) vs. `'default'`, parses non-empty legacy ACL strings via PostgreSQL `aclitem[]`/`aclexplode` (failing closed on ambiguous legacy empty `acl == ""`), and validates current `databaseSecurity`/`roleSecurity` invariants without claiming backup-time equivalence for uncaptured cluster metadata.

## Stage 3b — Guarded Verification-Only Mode (Existing Restored Database)

To verify an already-restored disposable database (such as `finvia_ag01_verify_m1_snapshot`) strictly read-only without `createdb`, `pg_restore`, or `DROP DATABASE`:

```powershell
.\scripts\Test-FinviaPostgresRestore.ps1 `
    -BackupPath 'C:\Users\mukes\Finvia-Secure-Backups\finvia_test-20261202T140252Z-d29446abfa7e4a18ba8d906dcc57a7f7\finvia_test-20261202T140252Z-d29446abfa7e4a18ba8d906dcc57a7f7.dump' `
    -ManifestPath 'C:\Users\mukes\Finvia-Secure-Backups\finvia_test-20261202T140252Z-d29446abfa7e4a18ba8d906dcc57a7f7\finvia_test-20261202T140252Z-d29446abfa7e4a18ba8d906dcc57a7f7.manifest.json' `
    -SourceEvidencePath 'C:\Users\mukes\Finvia-Secure-Backups\finvia_test-20261202T140252Z-d29446abfa7e4a18ba8d906dcc57a7f7\finvia_test-20261202T140252Z-d29446abfa7e4a18ba8d906dcc57a7f7.evidence.json' `
    -ExpectedSourceDatabase 'finvia_test' `
    -ExpectedSourceEvidenceSha256 '7be758e55bf30c936f98e691dfe4a8bc9350260526226fbdc67400f9adf30656' `
    -ExpectedArtifactSha256 'bc8044276a990fbce811c652b472b58c29ecc0ec5856a66c5a749544c11e892c' `
    -TargetDatabase 'finvia_ag01_verify_m1_snapshot' `
    -VerifyExistingOnly `
    -ConfirmExistingVerify 'I_APPROVE_EXISTING_VERIFY_ON_finvia_ag01_verify_m1_snapshot' `
    -PostRestoreEvidenceOutputPath 'C:\Users\mukes\Finvia-Secure-Backups\finvia-diag-20261202T141835Z-f21f794d2905457f8a72c4af01dacbe3\verified-existing-restore-evidence.json'
```
