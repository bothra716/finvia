# Development checkpoint

Updated 1 December 2026. Read this first: it states what is done, what the build proves, what is
unexecuted, and exactly how to resume.

## Commits

| Commit | Scope | State |
|:--|:--|:--|
| `9b77763` | M0 — repository and engineering foundation | Complete |
| `e73034b` | M1 — platform kernel | Complete |
| `2afdc39` | M1 — provider model conformance, CI drift gate, notices | Complete |
| `538de9b` | M1 — sessions, audit checkpoints, field masking | Complete |
| `566727b` | M1 — checkpoint and resume steps | Complete |
| `1b66ec3` | M1 finalisation — licence gate, financial range checks, skipped-not-passed, `03` amendments, PostgreSQL provisioning | Complete |
| `cf6b3c1` | M1 — PostgreSQL runtime conformance verified; `SET LOCAL` parameterisation, replay ordering and denial-audit commit fixed | Complete |
| _this commit_ | M1 — role separation: privileged tests on the owner connection, nine separation tests, dual-role CI, prepared revert | Complete, provisioning **not executed** |

No remote is configured; nothing has been pushed.

## M1 functionality

Command bus with one transaction per command and in-transaction idempotency; outbox; per-company audit
hash chain with append-only checkpoints; Argon2id identity with revocable, device-bound sessions and
rotating refresh tokens; permissions, roles and declarative field masking; company isolation at filter,
key, trigger and RLS level; effective-dated statutory parameters with the activation gate; exact
`Money4`/`Qty4`/`Rate6`/`FxRate8` over scaled integers; fiscal periods with locking; two providers over
one model.

## Verification — actual results

Run on 1 December 2026 with `dotnet test Finvia.slnx -c Release --no-build` (`FINVIA_POSTGRES` unset, so
the PostgreSQL tests report as skipped rather than passing):

| Check | Result |
|:--|:--|
| `dotnet format --verify-no-changes` | clean |
| `dotnet restore --locked-mode` (CI=true) | succeeded |
| `dotnet build -c Release` | succeeded, **0 warnings, 0 errors** |
| `dotnet test -c Release` | **122 passed, 0 failed, 29 skipped** |
| · Finvia.UnitTests | 41 passed |
| · Finvia.ArchitectureTests | 30 passed (includes the licence gate) |
| · Finvia.IntegrationTests | 42 passed, **29 skipped** (20 PostgreSQL, 9 role separation) |
| · Finvia.AcceptanceTests | 9 passed |
| Migration drift, SQLite and PostgreSQL | no pending changes |
| SQLite `database update` on a scratch file | `InitialCreate`, `AddAuditCheckpoint`, `AddStatutoryParameterRangeChecks` applied |
| `dotnet list package --vulnerable --include-transitive` | no vulnerable package in any project |
| `scripts/check-secrets.sh --all` | clean |

### PostgreSQL against a real server

`scripts/run-conformance.ps1` runs the same tests with `FINVIA_POSTGRES` set, in a separate evidence
directory per run (`artifacts/postgres/<UTC run stamp>/`) so a later run cannot overwrite an earlier
result.

It runs in two credential-isolated phases that are normally two invocations. **Phase A** (default, or
`-SeparatedRoles`) never receives `FINVIA_POSTGRES_ADMIN`, never prompts for an administrator password,
excludes the two administrator-backed evidence tests by filter, and runs the native ACL parsing test with the
runtime credentials (`finvia_app` on `finvia_test` at 127.0.0.1:5432, verified from the session itself).
**Phase B** (`-AdminEvidencePhase` plus `-ConfirmAdminEvidencePhase I_APPROVE_ADMIN_EVIDENCE_PHASE_ON_finvia_test`)
runs only those two tests in a separate, narrowly filtered test host, verifies the administrator identity
first, and removes the owner and runtime connection strings for its whole lifetime.

Current inventory: Phase A `242` (`49` unit, `30` architecture, `14` acceptance, `149` integration), Phase B
`2`, `244` unique. Phase A skips depend on the posture, not on the tests: with no PostgreSQL credentials at all
it skips `34` (`13` tests that need the separated posture - `10` role-separation plus `3` API - and `21` that
need a live runtime/owner connection), an executed single-role Phase A skips those `13` only, and a
separated-role Phase A skips `0`. The two administrator-backed
tests are excluded from every Phase A filter, so they are never counted as Phase A skips; Phase B skips nothing.
TRX counts
are normalised from the actual result rows because the xUnit adapter reports a skip by reducing
`Counters.executed` and leaving `Counters.notExecuted` at `0`; raw counters are retained verbatim next to each
unmodified TRX in `trx-evidence.json`. `TestDefinitions` are mandatory and every result row must resolve to a
unique definition id and `Execution` mapping.

Child processes never inherit credentials. `scripts/FinviaChildProcess.ps1` matches sensitive names by
case-insensitive prefix — `FINVIA_POSTGRES*`, `PG*`, `ConnectionStrings__*` — because Windows environment
variable names are case-insensitive, so `finvia_postgres_admin`, `pgpassword` and `connectionstrings__default`
name the same variables as their uppercase spellings. The same predicate drives capture, removal before the
build starts, each child's explicit environment (none for build/preflight, the runtime and owner string for
Phase A, only `FINVIA_POSTGRES_ADMIN` for Phase B) and restoration. `Restore-FinviaSensitiveEnvironment` first
clears whatever sensitive variable is present, then restores the captured snapshot, so a value introduced after
capture is removed and unrelated variables are untouched.
`scripts/test-disposable-rollback.ps1` uses the same helper, never assigns `PGPASSWORD` in its own process (its
psql children receive it in their explicit environments), and validates its disposable connection string and
authorization token in `New-DisposableChildEnvironment`.

Authoritative evidence requires a clean tracked tree and index, captures `HEAD` and the `HEAD` tree before
execution, and verifies both plus tracked cleanliness again before publishing success; those checks are
recorded in `run-evidence.json`. Git metadata is revision linkage, not a cryptographic attestation of the
executing process.

| Measure | Result |
|:--|:--|
| Total | 21 |
| Passed | **21** |
| Failed | 0 |
| Skipped | 0 |

Evidence: `artifacts/postgres/run-20261201T062902Z/Finvia.IntegrationTests.trx` (`warning="0"`) and its
`console.log`. PostgreSQL 18.6, single-role posture.

The 21 are the 19 runtime tests in `PostgresRuntimeTests`, the provider-model conformance test and the
ping pipeline. Together they prove, against the server rather than in memory: every migration applied and
none pending; `ENABLE` **and** `FORCE` row-level security on all fourteen tenant tables with exactly one
policy each; scoped reads, unset-scope reads returning nothing, and cross-company reads returning
nothing; writes refused by policy; the composite company-scoped foreign key; pooled connections not
leaking scope; `Money4`/`Rate6` parity with SQLite; both range constraints; a failed command leaving no
partial audit, outbox or idempotency row; replay returning the stored result with one audit entry;
concurrent duplicate claims rejected; the audit table refusing `UPDATE` and `DELETE`; a forged entry and
a truncated chain both detected (tamper tests run in a transaction that is rolled back, so the triggers
are never actually dropped); session rotation and device binding; period locking; the statutory
activation gate.

### Why these tests were skipped before, and what that hid

The provider had never been exercised. Turning it on exposed three product defects, all fixed in
`cf6b3c1`: `SET LOCAL app.company_id = $1` is not valid PostgreSQL and made every command fail; the
idempotency lookup ran before the transaction that carries the company scope, so RLS hid the stored
record and a retry re-applied the command instead of replaying it; and a denial audit was written outside
any transaction, so on PostgreSQL it was lost.

## PostgreSQL on this machine

| Fact | Value |
|:--|:--|
| Installed | PostgreSQL 17.6 (`C:\Program Files\PostgreSQL\17`) and 18.6 (`...\18`) |
| Running | **18.6**, service `postgresql-x64-18`, listening `0.0.0.0:5432` (PID 4732) |
| 17.6 | installed, service `postgresql-x64-17` **stopped** |
| Requirement | PostgreSQL 15+ — **met** (18.6) |
| Authentication | `pg_hba.conf` requires **scram-sha-256** on every local and host line, so a password is required; no password is stored in the repository and none was guessed or reset |
| Current role | `finvia_test` — non-superuser, owns schema `public` in database `finvia_test` |

### Role separation — tests written, provisioning **not executed**

`08-ARCHITECTURE-DECISIONS-ADDENDUM` §2.3 requires the schema owner and the application runtime role to
be different. `scripts/provision-postgres-roles.sql` implements that and has **not been run**: it is
awaiting owner approval. Nothing in the current green result depends on it.

When it is approved, in this order:

```powershell
# 1. Create the roles, move ownership, apply grants. Takes no password argument.
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" -h 127.0.0.1 -p 5432 -U postgres -d finvia_test `
  -v ON_ERROR_STOP=1 -f scripts/provision-postgres-roles.sql

# 2. Set both passwords interactively; \password never echoes and never reaches a shell history.
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" -h 127.0.0.1 -p 5432 -U postgres -d finvia_test
#   finvia_test=# \password finvia_owner
#   finvia_test=# \password finvia_app
```

The script is one transaction, refuses if either role already exists, refuses if any object outside the
approved list would change hands, and raises rather than prints when a guarantee does not hold. It moves
ownership for an enumerated list of 16 tables and one trigger function, grants per table (no `DELETE`,
no `TRUNCATE`, `SELECT`/`INSERT` only on the append-only tables, nothing on `__EFMigrationsHistory`),
creates no default privileges, and removes `CONNECT` and `TEMPORARY` from `PUBLIC` as well as `CONNECT`
from `finvia_test`.

**After it runs, `finvia_test` can no longer connect**, so the suite must be run with `-SeparatedRoles`
from then on: `finvia_owner` applies migrations through `FINVIA_POSTGRES_OWNER` and `finvia_app` runs
everything else.

### What the separation is meant to prove, and where it is asserted

The two tests that need table ownership — the checkpoint-truncation tamper and the trigger repair in the
append-only test — now run on the migration-owner connection (`CreateMigrationOwnerSession`). They model
a privileged attacker, so running them as the runtime role would prove nothing about the guard and
everything about the grant. The migration-state assertion moved there too: the runtime role holds no
grant on `__EFMigrationsHistory`, so it cannot read the applied set.

`PostgresRoleSeparationTests` adds nine tests, skipped unless `FINVIA_POSTGRES_OWNER` is set:

| Test | Proves |
|:--|:--|
| `The_runtime_role_owns_nothing_in_schema_public` | no table, function or schema in `public` is owned by the runtime role |
| `The_runtime_role_cannot_create_alter_or_drop_tables` | `CREATE`, `ALTER`, `DROP`, `TRUNCATE` all refused with 42501 |
| `The_runtime_role_cannot_disable_row_level_security` | `DISABLE` and `NO FORCE ROW LEVEL SECURITY` refused |
| `The_runtime_role_cannot_change_a_row_policy` | `CREATE`, `DROP` and `ALTER POLICY` refused; the policy name is read from the catalogue, so renaming one cannot cause a silent pass |
| `The_runtime_role_cannot_assume_the_migration_owner` | no membership row, and `SET ROLE` refused |
| `The_runtime_role_cannot_write_migration_history` | `INSERT` and `DELETE` on `__EFMigrationsHistory` refused |
| `The_runtime_role_cannot_delete_or_update_audit_records` | refused with **42501**, not `AUDIT_APPEND_ONLY`: the grant is the first barrier, the trigger the second |
| `The_runtime_role_holds_exactly_the_approved_grants` | the grant matrix is exactly `SELECT/INSERT/UPDATE` on 13 tables and `SELECT/INSERT` on the two append-only tables, and every table in `public` carries a grant — a future migration that forgets one fails here by table name |
| `Application_operations_succeed_with_the_granted_privileges` | a command, a session start/refresh/revoke and scoped reads all succeed with those grants alone |

CI runs both postures: the single role first (which creates the schema), then the provisioning script,
then the same suite as `finvia_app` with `FINVIA_POSTGRES_OWNER`. A script that stops asserting, or a
grant that stops being sufficient, fails the build rather than a customer's first command.

### Review of the script against the schema

Checked against `src/Finvia.Persistence.Postgres/Migrations` rather than against memory: 15 application
tables plus `__EFMigrationsHistory`, one trigger function `plt_audit_event_append_only`, and no
`SECURITY DEFINER` function. The script's approved list matches exactly. No mapped column uses an
identity sequence, so schema `public` holds no sequences and the runtime needs no sequence grant;
Section 1 refuses the run if a sequence appears. Every table is `FORCE ROW LEVEL SECURITY` with one
policy, so the owner is not exempt either — which is why the tamper tests run on the owner connection
and behave the same as before.

### Before provisioning: the restore point

The script changes ownership and privileges, not rows, but a privileged change deserves a way back.

```powershell
New-Item -ItemType Directory -Path artifacts\backup -Force | Out-Null
$stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ')
& "C:\Program Files\PostgreSQL\18\bin\pg_dump.exe" -h 127.0.0.1 -p 5432 -U postgres `
  -Fc --no-owner --no-acl -d finvia_test -f "artifacts\backup\finvia_test-$stamp.dump"
```

`-Fc` is restorable selectively; `--no-owner --no-acl` keeps the dump free of the roles it is about to
change, so it restores into any database without dragging `finvia_owner` along. `artifacts/` is already
git-ignored.

> **OBSOLETE AND PROHIBITED (legacy `finvia_restore_check` manual restore/dropdb recipe removed):**
> Do **not** run manual `createdb` / `pg_restore` / `dropdb` commands against `finvia_restore_check`.
> `finvia_restore_check` is **protected historical recovery evidence**.
> Only the guarded `finvia_ag01_verify_*` disposable restore procedure via [Test-FinviaPostgresRestore.ps1](scripts/Test-FinviaPostgresRestore.ps1) is authorized for future historical acceptance.
> Current M1 `BackupSnapshot` acceptance requires a shared PostgreSQL snapshot or a verified quiescent database (not yet implemented).

If a restore is ever needed into `finvia_test` itself, restore as an administrator (using
`--role=finvia_test` if restoring into a freshly recreated database so `finvia_test` owns the restored
objects) and then re-run `scripts/provision-postgres-roles.sql`, because `--no-acl` means the dump
carries no runtime grants. The script refuses while the two roles exist, so run
`scripts/revert-postgres-roles.sql` first if those roles are present.

### If a new role cannot authenticate

In order, stopping at the first that explains the failure:

1. **Was the password ever set?** The script creates both roles without one, so until `\password` runs they
   cannot log in. `SELECT rolname, rolcanlogin FROM pg_roles WHERE rolname LIKE 'finvia%';` — `rolcanlogin`
   is true but authentication fails means the password is missing or wrong, not that the role is broken.
2. **Re-set it**, as the administrator, in psql: `\password finvia_app` (twice, without echo).
3. **Check `CONNECT`**: `SELECT has_database_privilege('finvia_app', 'finvia_test', 'CONNECT');` must be
   true. A `FATAL: permission denied for database` is this and nothing else.
4. **Check the connection string actually used**: a stale `FINVIA_POSTGRES` still pointing at
   `finvia_test`, or a password containing `;` that was pasted unquoted.
5. **Check `pg_hba.conf`** still requires `scram-sha-256` for the host line; a role with no password cannot
   satisfy it.

If the separation itself must be undone — not the password — `scripts/revert-postgres-roles.sql` moves
ownership back to `finvia_test`, restores its `CONNECT` and its schema rights, revokes everything the two
roles held, drops them, and asserts the result. It is one transaction with the same guards as the forward
script. It has not been executed either.

## Not executed, and why

1. **Role separation.** Script and revert complete, deliberately unrun: provisioning changes privileges on
   a shared local server and needs the owner's approval first.
2. **The separated-role run itself.** Nine tests and the dual-role path through the harness and runner are
   written and compile; none has executed against real roles, because the roles do not exist until
   provisioning runs. Treat the first `-SeparatedRoles` run as the real proof, not as a formality.

## M1 Remediation, Separated-Role Conformance, and Historical Audit Reconciliation

### Separated-role PostgreSQL conformance (`7091cbb`)
- **Evidence**: `artifacts/postgres/20261201T150054Z/`
- **Result**: **182 passed, 0 failed, 0 skipped** (`Finvia.UnitTests` 49, `Finvia.ArchitectureTests` 30, `Finvia.AcceptanceTests` 14, `Finvia.IntegrationTests` 89).
- All nine security review findings from `59baa5b` were remediated, formatted (`998570a`), and verified under separated roles (`finvia_owner` migrates, `finvia_app` serves runtime API and tests).

### Historical audit reconciliation (`ca9f63d`)
- **Target**: `finvia_restore_check` (preserved 3-migration snapshot restored from `artifacts/backup/finvia_test-20261201T073657Z.dump`), verified read-only via [verify-historical-audit.ps1](scripts/verify-historical-audit.ps1).
- **Evidence**: `artifacts/audit-verification/20261201T154938Z/` (`counts.txt`, `summary.log`, `details.log`).
- **Observed counts**: `TotalCompanies=112`, `StrictValid=75`, `HistoricalCompatible=29`, `Invalid=8`, `ExecutionErrors=0`, `TotalVerifiedValidEntries=35`, `TotalInvalidEntries=12`, `TotalObservedEntries=47`, `ExpectedAuditEntries=47`, `EntryCountReconciled=True`.
- **Reconciliation vs integrity**: Entry-count reconciliation succeeded (**47/47** entries accounted for), while **8 historical test-evidence companies** failed integrity verification (and the verifier rightly exited `1` fail-closed):
  - **2 companies** (`01M8R0K9225XQA82Q6K04A1K84`, `01M8R2NA4JGYYADS30XYRX5E2B`, 1 entry each, `first_broken=2`): confirmed deliberate chain truncation test (`A_checkpoint_detects_truncation_of_the_chain_on_postgresql`).
  - **5 companies** (`01M8R0KB347QAKJNQQT91G12PJ`, `01M8R1MBJSZWTSJHXFA2EGSMDJ`, `01M8R2NBFSZ1EP3FMQZRZN6GMN`, `01M8R3WW5G7R0Q9T7BSQR3W5D5`, `01M8R4G1K659YYPK81MFS0R6ZK`, 2 entries each, `first_broken=99`): confirmed deliberate forged-entry test (`A_forged_audit_entry_breaks_the_chain_on_postgresql`).
  - **1 company** (`01M8R1M740A1P7BHSJ5SWMFNZS`, 0 entries, `first_broken=0`): administrator read-only SQL confirmed `Audit entries: 0`, `HeadSeq: 1`, `HeadHash: 06b1c6b9add6aafb350bd2ad6b2d72166a0c0a416fd193de32e7d99574090c45`, `Checkpoints: 0`; the verifier correctly rejects this orphaned chain head (historical origin unconfirmed).
- `finvia_restore_check` is preserved unchanged as historical test evidence, not a clean production database.

### Live disposable rollback & reapplication (`7b538c6` / `4ecb15a`)
- **Target**: `finvia_disposable_m1` (isolated empty DB owned by `finvia_owner`).
- **Live migration test**: **PASSED** (`artifacts/postgres-disposable/20261201T174332Z/DisposableRollback.trx`: `outcome="Completed"`, `total=1`, `executed=1`, `passed=1`, `failed=0`, `notExecuted=0`, `StdOut` recorded `LIVE_DISPOSABLE_ROLLBACK_EVIDENCE: db=finvia_disposable_m1, initial=5, rollback_to_0_app_tables=0, rollback_to_0_migrations=0, rollback_to_0_fn=0, rollback_to_0_triggers=0, reapplied=5`). Independent admin read-only SQL confirmed 16 public tables and all 5 expected migration IDs.
- **Wrapper failure (fixed in `4ecb15a`)**: The PowerShell wrapper [test-disposable-rollback.ps1](scripts/test-disposable-rollback.ps1) failed after the test completed when calling `.TrimEnd()` on a `$null` `Get-Content -Raw` result for the 0-byte redirected stderr file (leaving no `console.log`). Fixed to guard empty stdout/stderr files, use namespace-aware TRX XPath parsing, report line numbers/stack traces on failure, and support `-ValidateOnlyEvidenceDir` for non-destructive post-hoc validation.

### Latest owner-executed conformance (`7731e74`), Historical Recovery Acceptance & Current M1 Shared-Snapshot Backup (`SNAP-01`..`SNAP-06`)
- **Conformance evidence (`7731e74`)**: `artifacts/postgres/20261202T060502Z-1aa7e900/` — **220 passed, 0 failed, 0 skipped**.
- **Historical recovery acceptance (`PASSED` — `PreservedSourcePostHoc`)**:
  - Owner-executed guarded restore of the `97,631`-byte `finvia_restore_check` recovery archive into disposable database `finvia_ag01_verify_20261202` **PASSED**:
    `POSTGRES_RESTORE_VERIFIED: db=finvia_ag01_verify_20261202 artifactSha256=ab17e60c42e236667d4603b861daf6f0f31f8c6323bfb33314ba1a96bf5ca7be aggregateSha256=958ca0a92d6382e17a18843a53961df8b641e26e9f297daf9969ef895aa5922f`
  - `finvia_ag01_verify_20261202` is now added to protected databases alongside `finvia_test`, `finvia_restore_check`, and `finvia_disposable_m1`.
  - *Scope*: This proves historical 3-migration recovery archive integrity and schema/data fidelity (`EvidenceOrigin = PreservedSourcePostHoc`), NOT original backup-time evidence, and does **not** close AG-01 or M1.
- **Current M1 consistent-point backup & shared-snapshot evidence (`BackupSnapshot`)**:
  - [FinviaBackupNative.cs](scripts/FinviaBackupNative.cs): Win32 `CreateDirectoryW` (`ERROR_ALREADY_EXISTS` fail-closed), `AssertNoReparsePoint`, `NewRestrictedDirectoryExclusive`, `AssertRestrictedDirectoryAcl`, `WriteCreateOnlyUtf8File` (`FileMode.CreateNew`), and `JobContainedProcess` (`CreateProcessW` with `CREATE_SUSPENDED` -> `AssignProcessToJobObject` with `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` -> `ResumeThread`, concurrent stdout/stderr draining, and verified `TerminateJobObject` termination).
  - [New-FinviaPostgresConsistentBackup.ps1](scripts/New-FinviaPostgresConsistentBackup.ps1): Uses a single monotonic `Stopwatch` overall deadline across exporter startup, `pg_dump`, evidence collection, exporter commit, manifest generation, manifest verification, and publication. Streams binary `pg_dump --snapshot=<id>` stdout directly into a `FileMode.CreateNew` `FileStream` inside an exclusive full-GUID restricted staging directory (`.finvia-stage-<guid>`), runs [Get-FinviaPostgresBackupEvidence.ps1](scripts/Get-FinviaPostgresBackupEvidence.ps1) with `-EvidenceOrigin BackupSnapshot -SnapshotId <id>`, generates + verifies the v2 manifest inside staging, and publishes the complete verified directory via same-volume `Directory.Move` (atomic directory publication semantics, not power-loss durability). Incomplete `.finvia-stage-<guid>` directories are preserved on failure for owner inspection.
  - [Get-FinviaPostgresBackupEvidence.ps1](scripts/Get-FinviaPostgresBackupEvidence.ps1), [New-FinviaBackupManifest.ps1](scripts/New-FinviaBackupManifest.ps1), [Test-FinviaBackupManifest.ps1](scripts/Test-FinviaBackupManifest.ps1), and [Test-FinviaPostgresRestore.ps1](scripts/Test-FinviaPostgresRestore.ps1): Distinct provenance values (`BackupSnapshot` requiring valid imported `-SnapshotId` bound into both evidence and manifest, `PreservedSourcePostHoc` compatible with historical artifacts, and `PostRestoreVerification` for restored databases, rejected as source evidence). Temporary SQL files are created exclusively inside restricted invocation-owned directories and verified for current-user file ownership before cleanup. Restored evidence output must reside outside the source backup directory.
  - **Authoritative Owner Runbook**: [POSTGRES-SHARED-SNAPSHOT-BACKUP-RUNBOOK.md](docs/phase4-development/POSTGRES-SHARED-SNAPSHOT-BACKUP-RUNBOOK.md) (supersedes all legacy manual backup/restore instructions).
  - Mocked end-to-end orchestration and failure paths (snapshot export failure, insufficient privileges, `pg_dump` failure, wrong migration profile, and deterministic post-publication deadline expiry with exact 3-artifact, dump byte/SHA-256, evidence JSON/SHA-256, and canonical v2 manifest verification) are covered in [BackupRestoreVerificationTests.cs](tests/Finvia.IntegrationTests/BackupRestoreVerificationTests.cs); native Win32 job cleanup paths (`AssignProcessToJobObject` failure + unassigned `TerminateProcess` `AggregateException` preservation, `ResumeThread` failure, `StartInternal` `finally`, `TerminateAndVerify`, and `Dispose`) share `TerminateJobAndVerify` with bounded fallback `TerminateProcess` + job-wide `QueryInformationJobObject` verification when `TerminateJobObject` fails, observable cleanup errors, preserved `AggregateException` on dual failure, and pre-emergency-cleanup PID termination verification; **live PostgreSQL `BackupSnapshot` creation and restore into a new `finvia_ag01_verify_*` database remain pending owner execution**.
  - **Latest non-credential Release verification (`2026-12-02T14:47:46.528Z` to `2026-12-02T14:53:12.559Z`, tested against committed source/test revision `e85d1f49d516fc88d0c1778c3a3689e350f420ce`, tree `4227bdd5068e675d4f933cf1028ba5d7083baf58`, tracked worktree clean before/after; this checkpoint update is a subsequent documentation-only commit)**: PowerShell syntax (`scripts/*.ps1`) + native `FinviaBackupNative.cs` compilation, `dotnet format --no-restore --verify-no-changes`, Release solution build (`0` warnings, `0` errors), focused `BackupRestoreVerificationTests` (`17/17` passed), and full non-credential Release suite (`222` total, `189` passed, `33` PostgreSQL-gated skipped, `0` failed; `Finvia.UnitTests` `49/49`, `Finvia.ArchitectureTests` `30/30`, `Finvia.AcceptanceTests` `14/14`, `Finvia.IntegrationTests` `96` passed / `33` skipped / `129` total) retained in `artifacts/non-credential/20261202T144746Z-537a6015/` with `verification-metadata.json`. Execution modes reconciled against `scripts/run-conformance.ps1`: credential-free `189 passed / 33 skipped`, single-role `209 passed / 13 skipped`, separated-role `222 passed / 0 skipped`. Live credentialed PostgreSQL conformance and `-VerifyExistingOnly` on `finvia_ag01_verify_m1_snapshot` remain owner-executed.
- **Outstanding AG-01 / NFR-DAT-03 / NFR-DAT-05 Acceptance Checklist (M1 NOT yet closed)**:
  1. [x] SQLite consistent-point (`VACUUM INTO` + uncheckpointed WAL + uncommitted exclusion) round-trip (`BackupRestoreVerificationTests`, automated).
  2. [x] Historical recovery archive restore verification (`finvia_ag01_verify_20261202`, `PreservedSourcePostHoc`, owner-executed).
  3. [ ] **Current M1 live consistent-point backup & shared-snapshot evidence** (`New-FinviaPostgresConsistentBackup.ps1` against `finvia_test`, `BackupSnapshot`, owner-executed).
  4. [ ] **Current M1 live guarded disposable restore** (`Test-FinviaPostgresRestore.ps1` into a new `finvia_ag01_verify_*` database, owner-executed).
  5. [ ] **Backup encryption at rest & key-identifier metadata/envelope enforcement** (operational hardening beyond M1 local verification).
  6. [ ] **M3 financial posting fault injection (`Σ debits ≡ Σ credits`)** (deferred to M3 when posted voucher debit/credit tables are introduced; `NFR-INT-05` single-tx command/audit rollback is verified in M1).
  7. [ ] **Formal architecture owner sign-off** for AG-01 / M1 closure.
- **Backup corruption incident & recovery**:
  - *Incident*: During Cline's backup assignment, the original PostgreSQL backup artifact was altered and reduced to 437 bytes (`pg_restore` rejects it as an invalid archive). The exact modifying process has not been established. Cline's backup implementation is unaccepted and not merged.
  - *Verified recovery*: Owner verified `finvia_restore_check` read-only (`112` companies, `47` audit events, `5` audit checkpoints, `99` users, `20` sessions) and generated a `97,631`-byte recovery backup stored read-only outside the workspace (`SHA-256`: `AB17E60C42E236667D4603B861DAF6F0F31F8C6323BFB33314BA1A96BF5CA7BE`; `pg_restore --list`: `116` archive entries, `16` tables, `14` RLS policies, `4` audit protection triggers).
- **AG-01 / AD-10 / BR-01..BR-11 implementation (`FIX-01`..`FIX-06`)**:
  - [Get-FinviaPostgresBackupEvidence.ps1](scripts/Get-FinviaPostgresBackupEvidence.ps1): Read-only (`REPEATABLE READ READ ONLY`, pinned `TimeZone='UTC'`, `client_encoding='UTF8'`, `127.0.0.1:5432`) evidence collector that verifies `rolsuper` or `rolbypassrls`, sets `SET LOCAL row_security = off` (fail-closed if neither privilege or `row_security != 'off'`), captures `databaseOwner` (`pg_database.datdba`), exact migration IDs, all 16 table row counts & canonical SHA-256 logical digests, aggregate SHA-256, and complete in-database security metadata, written create-only without exposing raw rows.
  - [New-FinviaBackupManifest.ps1](scripts/New-FinviaBackupManifest.ps1) & [Test-FinviaBackupManifest.ps1](scripts/Test-FinviaBackupManifest.ps1): Unambiguous length-prefixed canonical `manifestSha256`, `EvidenceOrigin` (`BackupSnapshot` vs `PreservedSourcePostHoc`), atomic `FileMode.CreateNew` write, reparse-point rejection, bypass switches removed, and genuine `pg_restore --list` / `sqlite3.exe -readonly` `PRAGMA integrity_check` + `PRAGMA foreign_key_check` validation.
  - [Test-FinviaPostgresRestore.ps1](scripts/Test-FinviaPostgresRestore.ps1): Uses `-f` preflight SQL file with `-v` variable binding (`FIX-01`), requires `127.0.0.1:5432`, `^finvia_ag01_verify(_[a-z0-9_]+)?$` + exact authorization token, independently trusted `-ExpectedArtifactSha256`, `-ExpectedSourceDatabase`, and `-ExpectedSourceEvidenceSha256` (parsing the exact verified evidence bytes), enforces exact agreement of `databaseIdentity`, `evidenceOrigin`, supported migration profiles (3-migration historical or 5-migration current M1), and `databaseOwner` (`createdb -T template0 -O <expected_owner>` accounting for `pg_database_owner` semantics), revalidates the staged archive SHA-256 in a unique restricted staging directory immediately before `pg_restore`, retains failed disposable databases without automatic `DROP`, and compares full 16-table digests + security metadata.
  - *Metadata scope note*: Custom `pg_dump` preserves in-database schema, table, column, function, default-privilege, RLS/FORCE RLS, policy, trigger, and ACL metadata; `pg_database_owner` resolves to the disposable database's `datdba` set via `createdb -O`; cluster-wide metadata (`pg_roles`, role memberships, `ALTER DATABASE` GUCs, `pg_hba.conf`) is NOT preserved by `pg_dump`.
  - [BackupRestoreVerificationTests.cs](tests/Finvia.IntegrationTests/BackupRestoreVerificationTests.cs): Genuine SQLite WAL (`wal_autocheckpoint=0`, read-snapshot `PRAGMA wal_checkpoint(PASSIVE)` uncheckpointed-frame proof, uncommitted exclusion), full 16-table canonical logical digest, damaged-page & fake-header rejection even with matching checksums, full 16-table & security-metadata mismatch tests, fail-closed RLS privilege tests, and end-to-end mocked `.cmd` orchestration tests rejecting `-c :'target_db'` variable substitution.
- **Explicit AG-01 acceptance scope & remaining architecture obligations**:
  - *Historical recovery archive acceptance*: Verifies the preserved 3-migration `finvia_restore_check` snapshot (`20261130122056_InitialCreate`, `20261130130343_AddAuditCheckpoint`, `20261130134050_AddStatutoryParameterRangeChecks`; `finvia_test`-owned objects; `EvidenceOrigin = PreservedSourcePostHoc`). This is a post-hoc preserved-source comparison, NOT original backup-time evidence, and does NOT close AG-01 or M1.
  - *Current M1 schema acceptance*: Verifies the current 5-migration M1 baseline (the 3 historical migrations plus `20261201131502_AddSessionFamilyId` and `20261201134444_AddCommandIdempotencyRequestHash`; `finvia_owner`-owned objects) via live disposable restore into `finvia_ag01_verify*` (pending owner execution).
  - *Consistent-point backup creation*: Live PostgreSQL snapshot backup creation + manifest generation (`BackupSnapshot`) remains an owner-executed gate.
  - *Supported schema-version restore coverage*: Restricted to the 3-migration historical profile and 5-migration current M1 profile; other profiles are rejected fail-closed.
  - *Validation-before-promotion and no partial replacement*: Enforced by `createdb -T template0` + `pg_restore --exit-on-error --single-transaction` + post-restore verification before emitting `POSTGRES_RESTORE_VERIFIED` (failed disposable DBs are retained, never promoted or auto-dropped).
  - *Backup encryption and key identifier requirements*: Encryption-at-rest and key-identifier metadata/envelope enforcement for production backup artifacts remain open for operational hardening beyond M1 local verification.
  - *M3 financial posting fault injection and audit atomicity*: `Σ debits ≡ Σ credits` financial fault injection is deferred to M3 when posted voucher debit/credit tables are introduced (`NFR-INT-05` command/audit single-tx rollback is verified in M1).
  - *Formal architecture owner approval*: **Pending** owner-executed live PostgreSQL restore verification and formal sign-off.
- **Accidental `finvia_test` reset incident**:
  - *User-reported facts*: `finvia_test` was accidentally reset prior to the later separated-role restoration/conformance runs, while the pre-reset snapshot was preserved in `finvia_restore_check` (`artifacts/backup/finvia_test-20261201T073657Z.dump`).
  - *Verified database state*: `finvia_restore_check` (3 migrations, 112 companies, 47 audit entries) was verified read-only (`75` strict-valid, `29` historical-compatible, `8` invalid, `47/47` reconciled; orphan company `01M8R1M740A1P7BHSJ5SWMFNZS` has `0` entries, `HeadSeq=1`, `Checkpoints=0` with **unresolved historical provenance**), and post-reset `finvia_test` passed all `201/201` separated-role conformance checks.
  - *Unavailable contemporaneous evidence*: No contemporaneous shell transcript or pre-reset diagnostic log of the reset command itself is preserved in the repository.
- **Copilot `4ecb15a` review remediation**:
  - `PostgresRuntimeTests.A_forged_audit_entry_breaks_the_chain_on_postgresql` now inserts the forged `AuditEvent` and runs broken-chain verification inside a rollback-only transaction, then independently verifies the persisted chain remains valid after rollback (`IsValid = true`, `Entries = 1`, `FirstBrokenSeq = null`).
  - `scripts/run-conformance.ps1` now creates unique `<UTC>-<8-char-GUID>` evidence directories, refuses directory reuse, reconciles TRX `<Counters>` against `<UnitTestResult>` rows (rejecting missing, incomplete, duplicate, or contradictory evidence), and enforces exact per-mode expected test counts (`242` in Phase A `-FullSuite` plus `2` in Phase B, `244` unique).
- **Remaining M1 closure gates**:
  - Cline's backup/restore verification work (`m1/cline-backup` in `C:\Users\mukes\finvia-cline`).
  - Owner-executed separated-role PostgreSQL conformance rerun after this remediation commit.
  - Formal owner M1 closure sign-off.
- **M2.0 preparation status**: Draft contracts refined in `scratch/m2-preparation/` (schema, API/permissions, UI, traceability matrix, acceptance criteria, and 3+1 parallel execution plan). **M2 implementation remains blocked and is not authorized.**

## Carried forward (not started)

1. npm-side licence gate (the NuGet side is automated by `LicenseAllowlistTests`).
2. `CHECK` bounds for posted voucher amounts — no table carries an amount until M3.
3. Extending `03-DATABASE-DESIGN.md` §22 as later modules create their tables.

**M2 has not been started.** No M2 code, schema or document change exists.

## Resume

```bash
cd ~/OneDrive/Desktop/finvia
git log --oneline -3
dotnet build Finvia.slnx -c Release
dotnet test Finvia.slnx -c Release      # expect 122 passed, 0 failed, 29 skipped
bash scripts/check-secrets.sh --all
```

Then, for the PostgreSQL result, run `scripts/run-conformance.ps1` and enter the password at the prompt.
Do not begin M2 without owner approval.
