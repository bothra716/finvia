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

Stage 3b verifies an already-restored disposable database strictly read-only: no `createdb`, no `pg_restore`,
no `DROP DATABASE`, no DDL, no DML. It re-verifies the immutable archive against the trusted hashes,
re-collects current read-only evidence from the target, and then compares full data digests and the complete
separated-role security contract.

Invariants enforced by `Test-FinviaPostgresRestore.ps1 -VerifyExistingOnly`:

- `-RemappedOwner` is refused: existing-database verification requires the original owner and ACL evidence.
- `-ExpectedManifestSha256` is mandatory, and the manifest bytes hashed are the same bytes parsed.
- `-ExpectedSourceEvidenceSha256` and `-ExpectedArtifactSha256` are mandatory and independently trusted.
- The target must match `^finvia_ag01_verify(_[a-z0-9_]+)?$`, must not be one of the protected databases,
  and requires the exact `-ConfirmExistingVerify` token for that database name.
- The endpoint must be `127.0.0.1:5432` and the connected server address and port are asserted after connecting.
- The evidence output file is written create-only and must sit outside the source backup directory.

### Immutable artefacts and trusted hashes

| Artefact | SHA-256 |
| --- | --- |
| Archive (`*.dump`) | `bc8044276a990fbce811c652b472b58c29ecc0ec5856a66c5a749544c11e892c` |
| Source evidence (`*.evidence.json`) | `7be758e55bf30c936f98e691dfe4a8bc9350260526226fbdc67400f9adf30656` |
| Manifest (`*.manifest.json`) | `2648e9eaeac135e580af09c6fc1806fc8c58a1798f3516c5dae2319bed67ddf5` |

### Owner-executable verification-only command

Target `finvia_ag01_verify_m1_snapshot`, expected runtime role `finvia_app`, administrator `postgres`,
loopback endpoint, explicit PostgreSQL 18 executable paths, and a unique create-only evidence output outside
the source backup directory:

```powershell
$publishedDir = 'C:\Users\mukes\Finvia-Secure-Backups\finvia_test-20261202T140252Z-d29446abfa7e4a18ba8d906dcc57a7f7'
$stamp        = (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ')

# Create-only: the script refuses to overwrite an existing evidence file, so every run needs a new name.
$verifyEvidenceDir = 'C:\Users\mukes\Finvia-Secure-Backups\restore-verifications'
if (-not (Test-Path -LiteralPath $verifyEvidenceDir)) {
    New-Item -ItemType Directory -Path $verifyEvidenceDir -Force | Out-Null
}
$verifyEvidencePath = Join-Path $verifyEvidenceDir "finvia_ag01_verify_m1_snapshot.verified-$stamp-$([Guid]::NewGuid().ToString('N').Substring(0,8)).json"

$artifactBase = Split-Path -Leaf $publishedDir
$dumpPath     = Join-Path $publishedDir "$artifactBase.dump"
$evPath       = Join-Path $publishedDir "$artifactBase.evidence.json"
$manPath      = Join-Path $publishedDir "$artifactBase.manifest.json"

# Recompute the three hashes first and stop unless they match the trusted values above.
$artifactSha = (Get-FileHash -LiteralPath $dumpPath -Algorithm SHA256).Hash.ToLowerInvariant()
$evidenceSha = (Get-FileHash -LiteralPath $evPath -Algorithm SHA256).Hash.ToLowerInvariant()
$manifestSha = (Get-FileHash -LiteralPath $manPath -Algorithm SHA256).Hash.ToLowerInvariant()

if ($artifactSha -cne 'bc8044276a990fbce811c652b472b58c29ecc0ec5856a66c5a749544c11e892c') { throw "Archive hash drift: $artifactSha" }
if ($evidenceSha -cne '7be758e55bf30c936f98e691dfe4a8bc9350260526226fbdc67400f9adf30656') { throw "Source evidence hash drift: $evidenceSha" }
if ($manifestSha -cne '2648e9eaeac135e580af09c6fc1806fc8c58a1798f3516c5dae2319bed67ddf5') { throw "Manifest hash drift: $manifestSha" }

.\scripts\Test-FinviaPostgresRestore.ps1 `
    -BackupPath $dumpPath `
    -ManifestPath $manPath `
    -SourceEvidencePath $evPath `
    -ExpectedSourceDatabase 'finvia_test' `
    -ExpectedSourceEvidenceSha256 $evidenceSha `
    -ExpectedArtifactSha256 $artifactSha `
    -ExpectedManifestSha256 $manifestSha `
    -TargetDatabase 'finvia_ag01_verify_m1_snapshot' `
    -VerifyExistingOnly `
    -ConfirmExistingVerify 'I_APPROVE_EXISTING_VERIFY_ON_finvia_ag01_verify_m1_snapshot' `
    -PostgresHost '127.0.0.1' `
    -PostgresPort 5432 `
    -AdminUser 'postgres' `
    -ExpectedServerAddr '127.0.0.1' `
    -ExpectedRuntimeRole 'finvia_app' `
    -PostRestoreEvidenceOutputPath $verifyEvidencePath `
    -AdminPassword (Read-Host -Prompt 'Password for PostgreSQL administrator postgres' -AsSecureString) `
    -PsqlPath 'C:\Program Files\PostgreSQL\18\bin\psql.exe' `
    -PgRestorePath 'C:\Program Files\PostgreSQL\18\bin\pg_restore.exe'

if ($LASTEXITCODE -ne 0) { throw 'Stage 3b verification failed.' }

$rstEv = Get-Content -LiteralPath $verifyEvidencePath -Raw | ConvertFrom-Json
if ($rstEv.evidenceOrigin -cne 'PostRestoreVerification') {
    throw "Expected PostRestoreVerification provenance, got '$($rstEv.evidenceOrigin)'."
}
Write-Output ("STAGE3B_VERIFIED: db=finvia_ag01_verify_m1_snapshot aggregateSha256={0} evidence={1}" -f `
    $rstEv.aggregateSha256.ToLowerInvariant(), $verifyEvidencePath)
```

A successful run prints exactly one `POSTGRES_EXISTING_RESTORE_VERIFIED:` line and leaves the target database
untouched for owner inspection.

### A genuine security difference must fail verification — never be repaired

Stage 3b is evidence, not remediation. If any of the following differ from the source evidence, the run fails
and nothing is changed:

- the database owner, schema owner, table/column/function owners, or any runtime ownership;
- the database, schema, table, column, function or default-privilege ACL and the effective privilege matrix;
- role attributes (`LOGIN`, `NOINHERIT`, `NOREPLICATION`, no elevated attribute) and direct or transitive
  role memberships;
- grant options, explicit column ACLs, or unexpected relations in schema `public`;
- RLS/FORCE RLS flags, policy definitions, or audit trigger definitions and enabled states;
- the 16-table logical digest inventory, any per-table digest, or the aggregate checksum;
- the migration profile.

**Do not** `GRANT`, `REVOKE`, `ALTER TABLE … OWNER TO`, `ALTER ROLE`, run `repair-postgres-grants.sql`, or
re-run `pg_restore` to make a failing verification pass. A database-level difference between the archive and
the restored target is a genuine finding: preserve the evidence file, record the failure in
`DEVELOPMENT-CHECKPOINT.md`, and escalate to the owner.

### Scope that is not claimed

The object inventory enumerates `relkind` `r`, `p`, `v`, `m`, `f` and `S` in schema `public`. It does not
enumerate indexes, TOAST relations, composite types, domains, extensions, event triggers, tablespaces,
`pg_hba.conf` or cluster GUCs, so verification makes **no claim** about those classes. Cluster-wide metadata
(`pg_roles` definitions, memberships, `pg_hba.conf`) is not carried by `pg_dump` and is provisioned at the
cluster level.

## Conformance execution: two credential-isolated phases

`scripts/run-conformance.ps1` runs the suite in two phases that never share credentials. Run them as two
separate invocations.

### Phase A — owner/runtime conformance (no administrator credentials)

```powershell
.\scripts\run-conformance.ps1 -FullSuite -SeparatedRoles
```

- Prompts for `finvia_owner` and `finvia_app` only. It never requests, sets or sees an administrator password.
- Excludes exactly the two administrator-backed tests by filter, so they are not discovered:
  `Postgres_collector_returns_complete_separated_security_metadata` and
  `Postgres_restore_separated_role_invariants_hold_for_live_collected_evidence`.
- Runs `Postgres_restore_native_acl_parse_handles_quoted_identifiers_on_live_postgresql` with runtime
  credentials (`finvia_app` on `finvia_test` at 127.0.0.1:5432). The test asserts the connected database, the
  connected user, the server address and port actually reached, `transaction_read_only = on`, and that the
  role holds neither `SUPERUSER` nor `BYPASSRLS`.
- Gives its test hosts an explicit environment containing only `FINVIA_POSTGRES`, `FINVIA_POSTGRES_OWNER`
  (separated posture) and `FINVIA_PSQL_PATH` (the validated `-PsqlPath`, so no test rediscovers another
  installation). Nothing is written into the runner's own environment and nothing is inherited.

### Phase B — administrator-backed evidence, strictly read-only

```powershell
.\scripts\run-conformance.ps1 -AdminEvidencePhase -ConfirmAdminEvidencePhase I_APPROVE_ADMIN_EVIDENCE_PHASE_ON_finvia_test
```

- Requires the authorization token above, otherwise it refuses before prompting.
- Prompts for the `postgres` password, then proves it authenticates `postgres` (superuser) on `finvia_test`
  at 127.0.0.1:5432 before anything runs.
- Runs one separate, narrowly filtered test-host process containing only the two administrator-backed tests.
- Gives that test host an explicit environment containing only `FINVIA_POSTGRES_ADMIN` and
  `FINVIA_PSQL_PATH`; the owner and runtime connection strings are not in it.
- Defensively removes `FINVIA_POSTGRES`, `FINVIA_POSTGRES_OWNER`, `FINVIA_POSTGRES_DISPOSABLE` and
  `FINVIA_POSTGRES_DISPOSABLE_AUTHORIZED` from the process environment for the whole phase as well.

### Expected inventory and terminal outcomes

| Phase | Unit | Architecture | Acceptance | Integration | Total | Skipped |
|:--|--:|--:|--:|--:|--:|--:|
| A, separated (`-FullSuite -SeparatedRoles`) | 49 | 30 | 14 | 149 | 242 | 0 |
| A, single role (`-FullSuite`) | 49 | 30 | 14 | 149 | 242 | 13 |
| A, no PostgreSQL credentials at all | 49 | 30 | 14 | 149 | 242 | 34 |
| A, focused (`~Postgres`), no credentials | — | — | — | 60 | 60 | 34 |
| B | — | — | — | 2 | 2 | 0 |
| Unique across A and B | 49 | 30 | 14 | 151 | 244 | — |

The Phase A skip count is a property of the posture, not of the tests. With no PostgreSQL credentials at all,
Phase A skips `34`: the `13` tests that need the separated posture (`10` in `PostgresRoleSeparationTests` plus
the `3` `PostgresApiIntegrationTests` that run under the runtime role), which need an owner boundary that does
not exist in one role, plus the `21` tests that need the live runtime/owner connection. An executed single-role
Phase A, which supplies the runtime credential but not the owner, skips those `13`; a separated-role Phase A
supplies both strings and skips none. The two administrator-backed tests are excluded by filter in every Phase A invocation, so they are
never counted as Phase A skips and their omission is not a skip. Phase B skips nothing by construction: its two
tests require exactly the credentials the phase supplies, so a skip there fails the run. Zero failures and zero
unexplained skips are required in both phases.

### TRX counters and normalisation

The VSTest xUnit adapter records a skipped test as a `<UnitTestResult outcome="NotExecuted">` row and
subtracts it from `Counters.executed` instead of incrementing `Counters.notExecuted`. A run with 36 skips
therefore reads `total=141 executed=105 passed=105 failed=0 notExecuted=0` while 36 rows are `NotExecuted`.
That is the producer's shape, not a defect in the file, and it is why the summary counters must not be read as
the skip count.

Every raw TRX is kept unmodified. Beside it the runner writes `trx-evidence.json` with the TRX SHA-256, the
counters verbatim, the counts derived from the actual result rows, and the skipped test names. Validation
rejects genuine inconsistencies: a duplicate `executionId` or `testId`, a `testId` absent from
`TestDefinitions`, an unknown or disallowed outcome, `Counters.total` differing from the result-row count,
`Counters.passed` or `Counters.failed` differing from the matching rows, row outcomes not summing to
`Counters.total`, `Counters.executed` differing from passed + failed rows, or a non-zero
`Counters.notExecuted` that disagrees with the rows. `TestDefinitions` are mandatory: the runner rejects a
missing `TestDefinitions` element, an empty definition set beside non-empty results, a definition with a
missing or non-GUID id, a duplicate definition id, a result row whose `testId` is undefined, and a result row
whose `executionId` either has no `Execution` mapping or maps to a different `testId`. `run-evidence.json` at
the run root records the git revision, tree, phases run and per-assembly normalised counts.

### Credential isolation of child processes

`scripts/FinviaChildProcess.ps1` owns the child-process plumbing for both the conformance runner and the
guarded disposable rollback workflow. Nothing relies on a credential being absent from the caller's
evironment:

- Sensitive names are matched by **case-insensitive prefix**, because Windows environment-variable names are
  case-insensitive: `FINVIA_POSTGRES*`, `PG*` (every libpq variable, including `PGPASSWORD`, `PGPASSFILE`,
  `PGHOST`, `PGSSLMODE`, and any mixed-case spelling of them) and `ConnectionStrings__*`. Lowercase
  `finvia_postgres_admin`, `pgpassword` and `connectionstrings__default` are the same variables as their
  uppercase spellings and are treated identically.
- The same predicate is used to capture, to remove the variables from the runner's process environment before
  the build (the first child it starts), to build each child's environment dictionary, and to restore.
- Each child is started with an explicit environment dictionary: the caller's environment minus those names,
  plus only the additions that one operation is authorised to see. A build or preflight receives none; Phase A
  receives its runtime/owner string; Phase B receives only `FINVIA_POSTGRES_ADMIN`.
- `psql` receives `PGPASSWORD` in its own explicit environment for one query, so no other child can observe
  it. No password is ever placed on a command line. The disposable workflow uses the same path: it never
  assigns `PGPASSWORD` in its own process and gives it only to the psql children that need it.
- Restoration first clears every sensitive variable present at that moment, then puts the captured snapshot
  back. A credential introduced after capture — by a failed operation, an interrupted child or an operator —
  is removed instead of being handed back as if it were the caller's, while unrelated variables are untouched.
  Restoration runs in `finally`, after every child has exited, so a restored credential can never reach a later
  process.

`scripts/test-disposable-rollback.ps1` uses the same helper. Its test host receives only
`FINVIA_POSTGRES_DISPOSABLE` and `FINVIA_POSTGRES_DISPOSABLE_AUTHORIZED`, built and validated by
`New-DisposableChildEnvironment`, which refuses anything but `Database=finvia_disposable_m1` and the exact
authorization token. Its database identity, empty-schema, ownership, privilege and evidence checks are
unchanged.

### Revision linkage

Before executing anything, the runner requires `git status --porcelain --untracked-files=no` to be empty (a
clean tracked tree and index) and captures `HEAD` and the `HEAD` tree. It verifies the tracked tree is still
clean and that `HEAD` and the tree are unchanged before it publishes success, and records head, tree,
`trackedTreeCleanBefore`, `trackedTreeCleanAfter`, `headUnchanged` and `treeUnchanged` in `run-evidence.json`.
Untracked files are ignored, never staged, never removed. This is revision linkage: it ties evidence to the
commit that produced it, and is not a cryptographic attestation of the process that executed the tests.

### Cleanup guarantees

Every credential and connection variable the caller exported is restored in `finally`, after any sensitive
variable introduced during the run has been cleared, and every disposable setting is removed from child
environments entirely, so neither phase can reach the destructive disposable rollback branch; the separately
guarded `scripts/test-disposable-rollback.ps1` workflow is unaffected.
Passwords are read with `Read-Host -AsSecureString`, never placed on a command line, never printed, and freed
with `ZeroFreeBSTR`.

Remaining limitation: a connection string still travels through the process environment of the test host the
runner starts, so a process running as the same account could read it while a phase is in progress. Phase B
removes the owner and runtime strings for its lifetime, and every variable is restored or cleared in
`finally`, but same-account exposure during a phase cannot be removed without an external secret store.
