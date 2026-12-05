# Finvia PostgreSQL Shared-Snapshot Backup & Guarded Restore Runbook (Current M1)

> **Status**: Authoritative current M1 owner runbook (`Windows PowerShell 5.1`).  
> **Supersedes**: All legacy manual `pg_dump` / `createdb` / `pg_restore` / `dropdb` operator instructions (including legacy recipes targeting `finvia_restore_check` and any unversioned operator notes).  
> The following databases are protected from mutation by this workflow. `finvia_test`, `finvia_restore_check`, `finvia_disposable_m1`, `finvia_ag01_verify_20261202`, `finvia_ag01_verify_m1_snapshot`, `postgres`, `template0`, and `template1`. See Stage 3b for the separately authorised read-only path.

## Preconditions & Scope Limitations

- **Runtime**: Windows PowerShell 5.1 (`powershell.exe`).
- **PostgreSQL 18 Tools**:
  - `C:\Program Files\PostgreSQL\18\bin\psql.exe`
  - `C:\Program Files\PostgreSQL\18\bin\pg_dump.exe`
  - `C:\Program Files\PostgreSQL\18\bin\pg_restore.exe`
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

Record the exact paths and three SHA-256 values from the owner-observed `POSTGRES_CONSISTENT_BACKUP_CREATED:`
success output in an authenticated operator record outside the published backup directory. Use that record to
identify the files and supply the expected hashes for Stages 2 and 3. A fresh hash of a candidate file or a
checksum in its manifest cannot establish trust in that file.

```powershell
$publishedDir = '<exact publishedDir from POSTGRES_CONSISTENT_BACKUP_CREATED>'
$dumpPath     = '<exact backupPath from POSTGRES_CONSISTENT_BACKUP_CREATED>'
$evPath       = '<exact evidencePath from POSTGRES_CONSISTENT_BACKUP_CREATED>'
$manPath      = '<exact manifestPath from POSTGRES_CONSISTENT_BACKUP_CREATED>'
$trustedArtifactSha = '<backupSha256 from the independently retained record>'
$trustedEvidenceSha = '<evidenceSha256 from the independently retained record>'
$trustedManifestSha = '<manifestSha256 from the independently retained record>'
```

---

## Stage 2 — Independent Archive, Evidence, Manifest, Migration, and Snapshot Verification

```powershell
$ErrorActionPreference = 'Stop'
$artifactSha = (Get-FileHash -LiteralPath $dumpPath -Algorithm SHA256).Hash.ToLowerInvariant()
$evidenceSha = (Get-FileHash -LiteralPath $evPath   -Algorithm SHA256).Hash.ToLowerInvariant()
$manifestSha = (Get-FileHash -LiteralPath $manPath  -Algorithm SHA256).Hash.ToLowerInvariant()

if ($artifactSha -cne $trustedArtifactSha) { throw "Archive hash drift: $artifactSha" }
if ($evidenceSha -cne $trustedEvidenceSha) { throw "Source evidence hash drift: $evidenceSha" }
if ($manifestSha -cne $trustedManifestSha) { throw "Manifest hash drift: $manifestSha" }

.\scripts\Test-FinviaBackupManifest.ps1 `
  -BackupPath $dumpPath `
  -ManifestPath $manPath `
  -PgRestorePath 'C:\Program Files\PostgreSQL\18\bin\pg_restore.exe'
if ($LASTEXITCODE -ne 0) { throw 'Stage 2 manifest and archive verification failed.' }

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

## Stage 3 — Separately Authorized Guarded Disposable Restore (`finvia_ag01_verify_m1_acl`)

- Use a new, previously nonexistent target with its own exact restore approval token.
- **Operator requirement.** Reserve the target and keep database-owner sessions quiescent. Concurrent
  administrative changes to the target, its owner or runtime roles, or their role memberships are
  prohibited from preflight through final verification and runtime release, where applicable.
- Place the create-only evidence output outside the source artefact directories.
- A failure after creation leaves the disposable target for owner inspection. Use a fresh authorised name for a retry.

```powershell
$ErrorActionPreference = 'Stop'
$targetDatabase = 'finvia_ag01_verify_m1_acl'
$restoredEvidenceDir = 'C:\Users\mukes\Finvia-Secure-Backups\restore-verifications'
if (-not (Test-Path -LiteralPath $restoredEvidenceDir)) {
    New-Item -ItemType Directory -Path $restoredEvidenceDir -Force | Out-Null
}
$restoredEvidencePath = Join-Path $restoredEvidenceDir "${targetDatabase}.restored-$([Guid]::NewGuid().ToString('N')).evidence.json"

$restoreOut = .\scripts\Test-FinviaPostgresRestore.ps1 `
  -BackupPath $dumpPath `
  -ManifestPath $manPath `
  -SourceEvidencePath $evPath `
  -ExpectedSourceDatabase finvia_test `
  -ExpectedSourceEvidenceSha256 $trustedEvidenceSha `
  -ExpectedArtifactSha256 $trustedArtifactSha `
  -ExpectedManifestSha256 $trustedManifestSha `
  -TargetDatabase $targetDatabase `
  -ConfirmDisposableRestore "I_APPROVE_DISPOSABLE_RESTORE_ON_$targetDatabase" `
  -PostgresHost 127.0.0.1 `
  -PostgresPort 5432 `
  -AdminUser postgres `
  -ExpectedServerAddr 127.0.0.1 `
  -ExpectedRuntimeRole finvia_app `
  -PostRestoreEvidenceOutputPath $restoredEvidencePath `
  -PsqlPath 'C:\Program Files\PostgreSQL\18\bin\psql.exe' `
  -PgRestorePath 'C:\Program Files\PostgreSQL\18\bin\pg_restore.exe'

$restoreOut | Write-Output
if (-not ($restoreOut | Where-Object { $_ -clike 'POSTGRES_RESTORE_VERIFIED:*' })) {
    throw 'Stage 3 restore did not report verified success.'
}
$rstEv = Get-Content -LiteralPath $restoredEvidencePath -Raw | ConvertFrom-Json
if ($rstEv.evidenceOrigin -cne 'PostRestoreVerification') {
    throw "Expected PostRestoreVerification provenance, got '$($rstEv.evidenceOrigin)'."
}
if ($rstEv.aggregateSha256.ToLowerInvariant() -cne $srcEv.aggregateSha256.ToLowerInvariant()) {
    throw 'Aggregate SHA-256 mismatch between source and restored evidence.'
}
Write-Output ("STAGE3_RESTORE_VERIFIED: db={0} aggregateSha256={1}" -f $targetDatabase, $rstEv.aggregateSha256.ToLowerInvariant())
```

### Enforced database ACL lifecycle

The script creates the target from `template0` and invokes `pg_restore --single-transaction` without
`--create`. Database creation, database ACLs and database properties from the archive are outside that
restore path.

1. The script creates the new database with the expected owner and `ALLOW_CONNECTIONS false`. It records
   the database OID and checks that OID and owner at every subsequent ACL phase.
2. While connections are disabled, the script revokes all database privileges from `PUBLIC` and requires
   an explicit ACL granting the owner exactly `CONNECT`, `CREATE` and `TEMPORARY`. The staged ACL has no
   runtime grant, other grantees or explicit grant options.
3. The connection-enable transaction locks the database catalogue, checks the full staged ACL and
   effective database privileges, then enables connections. An ACL failure aborts enablement.
   The owner and administrator can now connect. The runtime role still cannot connect.
4. After restore, the script checks the staged ACL read-only and collects and verifies the data,
   migrations and security evidence with runtime access withheld. An ACL difference fails verification.
5. For `BackupSnapshot`, a final transaction checks the staged ACL again, grants runtime `CONNECT` and
   checks the exact final ACL before committing. The final ACL adds only that grant to the staged
   contract. The Stage 3 success marker follows this commit. With `PreservedSourcePostHoc`, the
   target remains owner-only and the workflow verifies the supported historical evidence.

The catalogue lock covers changes to `pg_database` during the transition transaction. Role and
role-membership changes can occur independently of that lock.

Stage 3 evidence records the read-only snapshot collected before runtime activation. Use Stage 3b to
capture the final ACL from a separate read-only run. A failed run can leave a create-only evidence file
and an incomplete target. Preserve both for inspection and rely on the success marker for completed verification.

Restore requires a superuser administrator on the maintenance database. The script uses `CREATE DATABASE`
directly and accepts `-CreateDbPath` for compatibility with older operator commands.

## Evidence Schema Compatibility & Canonical ACLs

- [Get-FinviaPostgresBackupEvidence.ps1](../../scripts/Get-FinviaPostgresBackupEvidence.ps1) emits `format = "finvia-postgres-evidence-v1"` with backward-compatible additive fields (`aclState`, `aclTuples` with `granteeKind: "public" | "role"`, `databaseSecurity`, and `roleSecurity`), using PostgreSQL-native `acldefault` and `aclexplode` while preserving all data digest algorithms unchanged.
- [Test-FinviaPostgresRestore.ps1](../../scripts/Test-FinviaPostgresRestore.ps1) accepts equivalent `'default'` (`relacl IS NULL`) vs. `'explicit'` ACLs only when ownership and canonical `aclTuples` match, rejects `'explicit_empty'` (`'{}'::aclitem[]`) vs. `'default'`, parses non-empty legacy ACL strings via PostgreSQL `aclitem[]`/`aclexplode` (failing closed on ambiguous legacy empty `acl == ""`), and validates current `databaseSecurity`/`roleSecurity` invariants without claiming backup-time equivalence for uncaptured cluster metadata.

### Security evidence validation matrix

The verifier checks the trusted source evidence before opening a database connection and validates both
evidence documents before comparing them. Required fields reject missing values, JSON `null` and type
coercions. The matrix lists representative synthetic regression cases for each group in the
`Postgres_restore_invariants_fail_closed_when_security_evidence_is_incomplete` test and the existing
verification tests. [Synthetic regressions](../../tests/Finvia.IntegrationTests/PostgresBackupSecurityInvariantsTests.cs)

| Field | Required JSON type and values | Empty-value policy | Regression coverage |
| --- | --- | --- | --- |
| Evidence document, `connection`, `securityMetadata`, `securityMetadata.schemaOwnership` | Objects | Required members below | Valid documents, null connection, array metadata |
| `format`, `evidenceOrigin` | Strings `finvia-postgres-evidence-v1` and the exact origin for the source or restored document | No empty strings | Valid pair, noncanonical source origin, wrong restored origin |
| `capturedAtUtc` | ISO 8601 UTC string | No empty string | Valid timestamp and malformed timestamp |
| `connection.currentDatabase`, `databaseOwner`, `currentUser`, `sessionUser`, `serverVersion` | Strings | No empty strings | Valid session, array database name, missing session user, owner mismatch |
| `connection.rolsuper`, `rolbypassrls` | Booleans. At least one must be true when both are recorded | No nulls or coercion | String Boolean and neither flag set |
| `connection.serverAddr`, `serverPort` | String `127.0.0.1` and integer `5432` | No empty values | Wrong address, wrong port, string port |
| `connection.rowSecurity`, `timeZone`, `clientEncoding`, `transactionReadOnly`, `transactionIsolation` | Strings `off`, `UTC`, `UTF8`, `on`, `repeatable read` | No empty strings | Valid settings, RLS on, read-only off |
| `connection.importedSnapshotId` | String. Snapshot identifier of the form hex-hex-decimal for `BackupSnapshot`, matching the manifest | Empty string for other origins | Malformed and null IDs, valid imported and empty IDs, manifest ID mismatch |
| `migrations` | Array of exact, distinct strings in a supported M1 migration profile | No empty array or elements | Supported profiles, collapsed list, extra case variant, object instead of array, null element |
| `tableDigests` and `aggregateSha256` | Array with every approved table exactly once, and a 64-hex string respectively | No empty values | Missing, duplicate and unexpected table digests, null aggregate, checksum mismatch |
| `tableDigests[].tableName`, `rowCount`, `sha256` | Name string, nonnegative 64-bit integer, 64 lowercase hex characters | Zero rows allowed | Zero, negative, null, string and fractional counts, malformed hash |
| `securityMetadata.tables`, `functions`, `policies`, `triggers` | Arrays of records | Nonempty for supported M1 evidence | Valid inventory, empty tables, null table record, policy and trigger mismatches |
| `securityMetadata.columnAcls`, `defaultPrivileges` | Arrays of records | `[]` allowed | Empty arrays accepted, missing, null and non-array evidence rejected, malformed source refused before tools run |
| `schemaOwnership.schemaName`, `owner` | String `public` and owner string | No empty strings | Wrong schema and numeric owner |
| `tables[].tableName`, `owner`, `rowSecurityEnabled`, `forceRowSecurity` | Names as strings and RLS flags as Booleans | No empty names | String and null RLS flags, owner mismatch |
| `columnAcls[].tableName`, `columnName` | Strings | No empty names | Valid explicit-empty ACL record, null column name, differing column ACL inventory |
| `functions[].functionName`, `identityArgs`, `owner`, `securityDefiner`, `definition` | Name, signature, owner and definition strings, and a Boolean flag | Empty signature allowed | Zero-argument function, numeric flag, empty definition |
| `defaultPrivileges[].roleName`, `schemaName`, `objType` | Strings. Schema is `public` or global. Kind is `r`, `S`, `f`, `T`, `n` or `L` | Empty schema means global | Valid global ACL record, invalid kind, default privilege drift |
| `policies[].tableName`, `policyName`, `permissive`, `roles`, `cmd`, `qual`, `withCheck` | Names and expressions as strings. Mode is `PERMISSIVE` or `RESTRICTIVE`. Roles are an array of name strings. Command is `ALL`, `SELECT`, `INSERT`, `UPDATE` or `DELETE` | Empty expressions and `[]` roles allowed by the collector format | Boolean mode, scalar and null-element roles, null and empty expressions |
| `triggers[].tableName`, `triggerName`, `enabledState`, `definition` | Strings. State is `O`, `D`, `R` or `A` | No empty names or definition | Unknown state and missing definition |
| Object `acl` and `aclState` | Strings on schema, table, column, function and default privilege records. Database records emit `aclState`. State is `default`, `explicit` or `explicit_empty`, with no `default` for column ACLs | Empty raw ACL text accompanies an empty tuple array | Null raw ACL and state, explicit-empty, default and legacy cases |
| Object and database `aclTuples`, `aclTuples[].grantor`, `granteeKind`, `grantee`, `privilegeType`, `isGrantable` | Array of distinct tuple records. Names and privilege are strings. Kind is `role` or `public`, with `PUBLIC` as the latter grantee. Privilege must match the object kind. Grant option is Boolean | Empty tuple array only where consistent with state and object kind | Object instead of array, array grantor, wrong privilege kind, non-Boolean grant option |
| `databaseSecurity` and `databaseSecurity.owner` | Object and owner string matching `connection.databaseOwner`, with ACL state and tuples above | No empty owner | Missing section, conflicting owner, null ACL state, exact ACL regression |
| `roleSecurity` and `roleSecurity.roles[].rolname`, `rolsuper`, `rolinherit`, `rolcreaterole`, `rolcreatedb`, `rolcanlogin`, `rolreplication`, `rolbypassrls` | Object containing a `roles` array. Each record has a name string and seven Booleans | No empty name. Both approved roles required for separated verification | Valid roles, duplicate role and null role flag |
| `roleSecurity.roleMemberships[].role`, `member`, `grantor`, `adminOption`, `inheritOption`, `setOption` | `roleMemberships` array of records with three name strings and three Booleans | `[]` allowed | Empty and unrelated singleton arrays accepted, missing, null, scalar, malformed and prohibited memberships rejected |
| `roleSecurity.databaseConnectRoles[].rolname`, `hasConnect`, `hasCreate`, `hasTemp` | `databaseConnectRoles` array of records with a name string and three Booleans | No empty name. Both approved roles required for separated verification | Missing collection, numeric flag, staged and final privileges |
| `objectInventory`, `relations[].name`, `relkind`, `owner`, `procedures[].name`, `identityArgs`, `prokind`, `owner` | Object with `relations` and `procedures` arrays of string fields. Relation kinds are `r`, `p`, `v`, `m`, `f`, `S`. Procedure kinds are `f`, `p`, `a`, `w` | Nonempty inventories for M1. Empty signature allowed | Missing or empty relations, unknown kind, null and empty signature |
| `effectiveTablePrivileges[].tableName`, `role`, `SELECT`, `INSERT`, `UPDATE`, `DELETE`, `TRUNCATE`, `REFERENCES`, `TRIGGER`, `MAINTAIN` | `effectiveTablePrivileges` array of records with two name strings and eight Booleans | Both roles on every approved table for separated verification. `[]` allowed without that role contract | Missing collection, null privilege, exact role matrix |
| `effectiveColumnPrivileges[].tableName`, `columnName`, `role`, `SELECT`, `INSERT`, `UPDATE`, `REFERENCES` | `effectiveColumnPrivileges` array of records with three name strings and four Booleans | Both roles per recorded column, every approved table and matching column identities across separated evidence. `[]` allowed without that role contract | String privilege, owner-only rows, differing column inventories |

Historical `PreservedSourcePostHoc` source evidence may omit `capturedAtUtc`, session fields other than
`currentDatabase` and `databaseOwner`, and the five additive sections `databaseSecurity`, `roleSecurity`,
`objectInventory`, `effectiveTablePrivileges` and `effectiveColumnPrivileges`. Supplied fields still
follow the matrix. Legacy object ACLs may supply canonical tuples without a state, non-empty ACL text
for native parsing, or `explicit_empty` state without tuples. Current `BackupSnapshot` and
`PostRestoreVerification` evidence require the full collector shape.

### Accepted M1 limitations

- Independent column catalogue coverage is deferred. The verifier compares the two collected inventories,
  so an identical omission in both documents can escape detection.
- The current M1 acceptance restore supports only the original-owner mode. Assigning ownership to the
  administrator through `-RemappedOwner` can conflict with the elevated-role invariants.
- Historical raw ACL parsing may reject quoted identifiers containing delimiters. If PostgreSQL cannot
  parse the evidence, verification fails closed.

## Stage 3b — Guarded Verification-Only Mode (Existing Restored Database)

Stage 3b uses read-only transactions for identity, database ACL and evidence queries. Local archive
inspection uses `pg_restore --list`. The only persistent output is the create-only evidence file.
The script checks the currently applicable ACL and target preconditions before connecting to collect
data and security evidence. A detected difference fails verification.

The Stage 3 prohibition on concurrent administrative changes also applies throughout a separate
Stage 3b verification, including when it is used to capture the final ACL.

The eight mutation protections at the start of this runbook remain in force. The existing
`finvia_ag01_verify_20261202` and `finvia_ag01_verify_m1_snapshot` databases qualify by name for
read-only verification when the owner separately approves that exact target and the trusted artefacts.

Invariants enforced by `Test-FinviaPostgresRestore.ps1 -VerifyExistingOnly`:

- `-RemappedOwner` is refused: existing-database verification requires the original owner and ACL evidence.
- `-ExpectedManifestSha256` is mandatory, and the manifest bytes hashed are the same bytes parsed.
- `-ExpectedSourceEvidenceSha256` and `-ExpectedArtifactSha256` are mandatory and independently trusted.
- The target must already exist, match `^finvia_ag01_verify(_[a-z0-9_]+)?$`, and be at most 63 characters.
  Supply `-ConfirmExistingVerify` with exactly `I_APPROVE_EXISTING_VERIFY_ON_<database>` for that name.
- The endpoint must be `127.0.0.1:5432` and the connected server address and port are asserted after connecting.
- The evidence output file is written create-only and must sit outside the source backup directory.

### Immutable artefacts and trusted hashes

Confirm these SHA-256 values against the owner’s independently retained record for this backup.

| Artefact | SHA-256 |
| --- | --- |
| Archive (`*.dump`) | `bc8044276a990fbce811c652b472b58c29ecc0ec5856a66c5a749544c11e892c` |
| Source evidence (`*.evidence.json`) | `7be758e55bf30c936f98e691dfe4a8bc9350260526226fbdc67400f9adf30656` |
| Manifest (`*.manifest.json`) | `2648e9eaeac135e580af09c6fc1806fc8c58a1798f3516c5dae2319bed67ddf5` |

### Owner-executable verification-only command

Target `finvia_ag01_verify_m1_acl`, expected runtime role `finvia_app`, administrator `postgres`,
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
$verifyEvidencePath = Join-Path $verifyEvidenceDir "finvia_ag01_verify_m1_acl.verified-$stamp-$([Guid]::NewGuid().ToString('N').Substring(0,8)).json"

$artifactBase = Split-Path -Leaf $publishedDir
$dumpPath     = Join-Path $publishedDir "$artifactBase.dump"
$evPath       = Join-Path $publishedDir "$artifactBase.evidence.json"
$manPath      = Join-Path $publishedDir "$artifactBase.manifest.json"

$ErrorActionPreference = 'Stop'
$trustedArtifactSha = 'bc8044276a990fbce811c652b472b58c29ecc0ec5856a66c5a749544c11e892c'
$trustedEvidenceSha = '7be758e55bf30c936f98e691dfe4a8bc9350260526226fbdc67400f9adf30656'
$trustedManifestSha = '2648e9eaeac135e580af09c6fc1806fc8c58a1798f3516c5dae2319bed67ddf5'

# Recompute the three hashes first and stop unless they match the trusted values above.
$artifactSha = (Get-FileHash -LiteralPath $dumpPath -Algorithm SHA256).Hash.ToLowerInvariant()
$evidenceSha = (Get-FileHash -LiteralPath $evPath -Algorithm SHA256).Hash.ToLowerInvariant()
$manifestSha = (Get-FileHash -LiteralPath $manPath -Algorithm SHA256).Hash.ToLowerInvariant()

if ($artifactSha -cne $trustedArtifactSha) { throw "Archive hash drift: $artifactSha" }
if ($evidenceSha -cne $trustedEvidenceSha) { throw "Source evidence hash drift: $evidenceSha" }
if ($manifestSha -cne $trustedManifestSha) { throw "Manifest hash drift: $manifestSha" }

.\scripts\Test-FinviaPostgresRestore.ps1 `
    -BackupPath $dumpPath `
    -ManifestPath $manPath `
    -SourceEvidencePath $evPath `
    -ExpectedSourceDatabase 'finvia_test' `
    -ExpectedSourceEvidenceSha256 $trustedEvidenceSha `
    -ExpectedArtifactSha256 $trustedArtifactSha `
    -ExpectedManifestSha256 $trustedManifestSha `
    -TargetDatabase 'finvia_ag01_verify_m1_acl' `
    -VerifyExistingOnly `
    -ConfirmExistingVerify 'I_APPROVE_EXISTING_VERIFY_ON_finvia_ag01_verify_m1_acl' `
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
Write-Output ("STAGE3B_VERIFIED: db=finvia_ag01_verify_m1_acl aggregateSha256={0} evidence={1}" -f `
    $rstEv.aggregateSha256.ToLowerInvariant(), $verifyEvidencePath)
```

A successful run prints exactly one `POSTGRES_EXISTING_RESTORE_VERIFIED:` line and leaves the target database
untouched for owner inspection.

### A genuine security difference must fail verification — never be repaired

Stage 3b compares the supported source evidence and checks the current security contract. Verification fails
on differences in any of the following checks.

- the database owner, schema owner, table/column/function owners, or any runtime ownership;
- the database ACL against the applicable contract, plus schema, table, column, function and
  default-privilege ACL comparisons and the effective privilege matrix;
- role attributes (`LOGIN`, `NOINHERIT`, `NOREPLICATION`, no elevated attribute) and direct or transitive
  role memberships;
- grant options, explicit column ACLs, or unexpected relations in schema `public`;
- RLS/FORCE RLS flags, policy definitions, or audit trigger definitions and enabled states;
- the 16-table logical digest inventory, any per-table digest, or the aggregate checksum;
- the migration profile.

**Do not** `GRANT`, `REVOKE`, `ALTER TABLE … OWNER TO`, `ALTER ROLE`, run `repair-postgres-grants.sql`, or
re-run `pg_restore` to make a failing verification pass. Preserve any evidence and the target,
record the failure in the current operator record and escalate to the owner.

### Scope that is not claimed

The object inventory enumerates `relkind` `r`, `p`, `v`, `m`, `f` and `S` in schema `public`. It does not
enumerate indexes, TOAST relations, composite types, domains, extensions, event triggers, tablespaces,
`pg_hba.conf` or cluster GUCs, so verification makes **no claim** about those classes. Cluster-wide metadata
(`pg_roles` definitions, memberships, `pg_hba.conf`) is not carried by `pg_dump` and is provisioned at the
cluster level.

The guard requires a non-template target with the default connection limit (`-1`). It rejects database
security labels and database-specific session settings, including `ALTER DATABASE … SET` and
`ALTER ROLE … IN DATABASE … SET`. It checks these preconditions during ACL transitions and before
verification connects to the target.

Database comments, encoding, collation, locale provider and tablespace are outside the equivalence
check. A new target uses `template0` defaults for encoding, locale and tablespace. The operator must
confirm the destination defaults are suitable and that the supported restore does not depend on
source database settings, labels or other database properties. The recorded evidence is limited to the
in-database comparisons and the current target security contract described above.

## Separately authorised PostgreSQL ACL regression tests

Run the live ACL harness in a dedicated disposable PostgreSQL 18 environment on `127.0.0.1:55432`.
The harness rejects other ports before invoking `psql`.
Use a fresh cluster containing only `postgres`, `template0` and `template1`. Keep SCRAM-SHA-256
authentication for the administrator (`postgres`) and the three generated test roles. The harness
uses the PostgreSQL 18 client and requires SCRAM for each connection. Use Windows PowerShell 5.1
with .NET Framework 4.7.2 or newer, and use English server messages for the connection rejection
assertions (`lc_messages = 'C'`). Obtain the system identifier from the separately authorised
cluster’s provisioning record or its `pg_controldata` output.

```powershell
$testClusterId = Read-Host 'System identifier of the separately authorised disposable cluster'
.\tests\Test-FinviaPostgresRestoreDatabaseAcl.ps1 `
  -PostgresPort 55432 `
  -ExpectedSystemIdentifier $testClusterId `
  -ConfirmIsolatedPostgresAclTests "I_APPROVE_POSTGRES_ACL_TESTS_ON_$testClusterId"
```

Enter the administrator password at the harness’s secure prompt, or pass a `SecureString` with
`-AdminPassword` from PowerShell. Each `psql` process receives only its selected role’s password in
its own environment. The generated role passwords are independent, and role creation sends their
SCRAM verifiers in SQL input.

The harness checks identity and database inventory before creating the test roles and target.
On success or script failure after role provisioning has been attempted, it checks the cluster
identity again and disables only roles marked by that run, clearing their passwords. It retains
the test database and roles for inspection. Abrupt interruption or loss of the administrator
connection can prevent cleanup. The temporary SCRAM passwords expire one hour after creation.
The fresh-cluster check blocks a retry while a retained test database is present. Prepare a fresh
cluster or arrange separately authorised cleanup before retrying.

The focused authentication regression uses a mocked transport with synthetic credentials.

```powershell
.\tests\Test-FinviaPostgresRestoreDatabaseAclAuthentication.ps1
```

### Authentication correction checkpoint

The correction is based on `62cb03982a09b023a9c6e513c1e1cc7e1167ae2f`. The owner ran the corrected
live harness on the isolated PostgreSQL 18 cluster with SCRAM-SHA-256 and reported the exact marker below.

```text
POSTGRES_RESTORE_DATABASE_ACL_TESTS_PASSED: target=finvia_ag01_verify_acl_test_5ef4a2030e34 cluster=7715034975659633288
```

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

## Isolated M1 clean recovery acceptance

The current run covers PostgreSQL profile 6 for `NFR-DAT-05`. It starts a new
PostgreSQL 18 cluster bound to `127.0.0.1:55433`, derives the expected system identifier from its
own control file, and uses separate generated SCRAM credentials for the administrator, migration
owner, and application role. The fixture seeds two companies through the application, with two
command-bus audit entries and a checkpoint per company. This route uses dedicated source and
restore names and refuses the protected cluster identifiers. The ordinary workflow above is pinned
to its separately authorized endpoint.

After initializing the cluster, the harness generates a private TLS authority named for that
system identifier. Only the new data directory gets the server key. The authority signing key
is held briefly in memory, and the harness holds the CA file open against replacement throughout
the run. PostgreSQL accepts SCRAM login over TLS from loopback only. Each native connection,
including `pg_dump` and `pg_restore`, independently verifies the loopback name against that CA.
GSS encryption is disabled to require the TLS handshake. Administrative SQL checks the actual
system identifier in the session that runs the operation.

Migrations, fixture seeding, and audit verification use the existing application paths with a
connection-open guard. Every new application session verifies TLS, the expected database and role,
and the startup-only cluster name derived from the verified control-file identifier. Pooling and
multiplexing are disabled. The runtime role retains its existing privileges. The boundary assumes
a trusted Windows runner account, trusted PostgreSQL binaries, and the private run directory.

After explicit owner approval, use a disposable Windows host or VM with **non-elevated**
Windows PowerShell 5.1,
the pinned .NET SDK, a trusted PostgreSQL 18 binary directory, and port `55433` free. Run from the
reviewed checkout. Use a fresh directory under an existing, local parent without reparse points.

```powershell
$project = 'tests/Fixtures/Finvia.PostgresM1RecoveryFixture/Finvia.PostgresM1RecoveryFixture.csproj'
dotnet restore $project --locked-mode
if ($LASTEXITCODE -ne 0) { throw 'Locked fixture restore failed.' }
dotnet build $project -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Fixture build failed.' }

$runDirectory = Join-Path ([IO.Path]::GetTempPath()) ("finvia-m1-recovery-" + [Guid]::NewGuid().ToString('N'))
$options = @{
    ConfirmIsolatedM1Recovery = 'I_APPROVE_M1_RECOVERY_ON_NEW_55433_CLUSTER'
    PostgresBinDirectory = 'C:\Program Files\PostgreSQL\18\bin'
    RunDirectory = $runDirectory
}
.\tests\Test-FinviaPostgresM1Recovery.ps1 @options
```

The harness gets the trusted manifest, archive and source-evidence hashes from the shared-snapshot
publisher. An incorrect manifest hash must leave the target absent. The guarded restore checks the
migration prefix, table digests, security metadata and independently derived catalog before releasing
runtime CONNECT. The harness compares the admitted and upgraded evidence, then verifies both audit
chains in strict read-only mode. Current-profile success starts with
`POSTGRES_M1_RECOVERY_PASSED: Profile=6 Current=6 ValidChains=2/2 InvalidChains=0 ExecutionErrors=0 SkippedCompanies=0`.
The six JSON files under `<runDirectory>\evidence` contain the manifest, source, staged restored,
admitted and upgraded evidence, and the recovery summary. The summary records the file hashes,
system identifier and CA hash. At exit the
harness rechecks the control file and terminates only the retained Windows job for its own
postmaster and descendants. This is forced shutdown of a disposable cluster. Keep its private
run directory for inspection and use the retained archive and evidence for acceptance.

CI exposes **M1 PostgreSQL clean recovery** as an owner-approved manual dispatch. Configure the
`m1-postgres-recovery` environment with the required owner approval and supply an ephemeral Windows
x64 runner labeled `finvia-pg18-disposable`. The runner needs PostgreSQL 18 binaries at the path
above or at its configured `FINVIA_M1_PG18_BIN` Actions variable. Dispatch with the exact token
above. The `current` selection checks and uploads the six JSON files. The `populated-prior` selection
checks six complete sets and the batch summary with their distinct cluster identifiers and hashes.
Retain the conformance, ACL lifecycle and original guarded-restore evidence at their recorded revisions.

The workflow pins the upstream commits for checkout v4.2.2, setup-dotnet v4.3.1, and
upload-artifact v4.6.2. Offline checks enforce the exact pins.
[Checkout commit](https://github.com/actions/checkout/commit/11bd71901bbe5b1630ceea73d27597364c9af683)
[Setup-dotnet commit](https://github.com/actions/setup-dotnet/commit/67a3573c9a986a3f9c594539f4ab511d57bb3ce9)
[Upload-artifact commit](https://github.com/actions/upload-artifact/commit/ea165f8d65b6e75b540449e92b4886f43607fa02)

### Owner-executed local result

On 4 December 2026 (IST), the owner completed the isolated run for the current five-migration
PostgreSQL profile with `POSTGRES_M1_RECOVERY_PASSED`. Both synthetic companies passed strict
read-only audit verification with zero invalid chains, errors, or skips. Offline inspection
confirmed snapshot and manifest binding, all 16 table digests, the aggregate checksum, and
captured restore security. The four create-only evidence copies matched their originals by
SHA-256. The GitHub Actions run on the configured disposable Windows runner is pending.
[Preserved recovery summary](../../artifacts/postgres/20261203T200543Z-m1-recovery-828dfca969db4042b8c729c7e16e739a/recovery-summary.json)
[Checkpoint and evidence hashes](../../DEVELOPMENT-CHECKPOINT.md#owner-executed-isolated-m1-recovery-evidence)

### Populated recovery and upgrade verification

After independent review and separate authorization, use the
[consolidated M1 owner procedure](M1-ACCEPTANCE.md#owner-procedure) with
`-VerifyPopulatedMigrations`. It runs profiles 1–6 serially in fresh clusters using the same
guarded endpoint. It checks five populated direct upgrades, six rollback and retry cases, six
shared-snapshot restores, and 12 strict audit chains. Profile 1 predates the checkpoint table.
Its restore verifies 15 tables and its upgrade verifies the new empty append-only table.
Profiles 2–6 verify 16 tables. A failure keeps the run directory. Local verification of this
revision and hosted execution remain pending.

Catalog-bound backup and restore require the exact ordered profile and an independent
`ExpectedSchemaCatalogSha256`. The harness derives the reference from clean approved migrations
before seeding, with a separate catalog hash for the destination profile. The collector hashes
the schema and data in one read-only transaction. The catalog covers M1 namespaces, relations,
column definitions, constraints, indexes, policy roles and expressions, functions, triggers and
migration history. The ACL and role evidence checks apply separately. This contract requires
PostgreSQL 18 and the pinned migrations. It compares canonical catalog definitions and EF history
product versions.

Use `ExpectedMigrationProfile` 6 and the independently trusted catalog hash for the ordinary
guarded endpoint after the repair. The worked examples above document the five-migration run.
The legacy five-migration backup contract and existing 3/5 restore paths retain their scope.
Catalog-bound profiles 1–5 require the isolated endpoint, system identifier and locked TLS
anchor. A catalog-bound receipt requires explicit profile verification.

Administrator and role-membership quiescence is required throughout guarded restore and final
verification. The test enforces endpoint, TLS, ownership, digest and privilege checks. It
assumes a trusted runner and exclusive control of its private directory and binaries. Catalog
locking alone cannot prevent all concurrent administrative changes. Protected production backup
scope, encryption, manifest signatures, escrow and physical interruption are tracked in
the [M1 closure checklist](M1-ACCEPTANCE.md#closure-checklist-and-decisions).
