# Development checkpoint

Updated 6 December 2026 (IST). Hosted `ci.yml` Run #5 succeeded on `main` at
`1373a8d16bb7ee6af710352d9f0d161995b28bf8`; all four jobs passed. The owner-run six-profile
populated PostgreSQL recovery remains separate local evidence. The owner's formal M1 closure
approval takes effect only after AD-33 and the final acceptance documentation are independently
reviewed and committed; those conditions remain pending. See the [final owner-approved acceptance checkpoint](#final-m1-owner-approved-acceptance-record-6-december-2026),
[3 December owner evidence](#owner-executed-m1-acceptance-evidence-on-3-december-2026),
[isolated clean recovery](#owner-executed-isolated-m1-recovery-evidence), and
[remaining acceptance checklist](#remaining-m1-acceptance-checklist).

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
| 1 December checkpoint | M1 role-separation preparation | Provisioning pending at that checkpoint |
| `6d3c7831a4c9b8813750e99cc7d26aa7f39d182b` | Complete fail-closed PostgreSQL restore evidence validation | Owner verified conformance and live restore on 3 December |

At the 4 December checkpoint, no remote was configured and nothing had been pushed. Current read-only
verification confirms `origin/main` and live `origin/main` at `1373a8d16bb7ee6af710352d9f0d161995b28bf8`.

## M1 functionality

Command bus with one transaction per command and in-transaction idempotency; outbox; per-company audit
hash chain with append-only checkpoints; Argon2id identity with revocable, device-bound sessions and
rotating refresh tokens; permissions, roles and declarative field masking; company isolation at filter,
key, trigger and RLS level; effective-dated statutory parameters with the activation gate; exact
`Money4`/`Qty4`/`Rate6`/`FxRate8` over scaled integers; fiscal periods with locking; two providers over
one model.

## Verification on 1 December 2026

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

## PostgreSQL before role provisioning on 1 December 2026

| Fact | Value |
|:--|:--|
| Installed | PostgreSQL 17.6 (`C:\Program Files\PostgreSQL\17`) and 18.6 (`...\18`) |
| Running | **18.6**, service `postgresql-x64-18`, listening `0.0.0.0:5432` (PID 4732) |
| 17.6 | installed, service `postgresql-x64-17` **stopped** |
| Requirement | PostgreSQL 15+ — **met** (18.6) |
| Authentication | `pg_hba.conf` requires **scram-sha-256** on every local and host line, so a password is required; no password is stored in the repository and none was guessed or reset |
| Current role | `finvia_test` — non-superuser, owns schema `public` in database `finvia_test` |

### Role-separation preparation

`08-ARCHITECTURE-DECISIONS-ADDENDUM` §2.3 requires separate schema owner and application runtime roles.
Provisioning awaited owner approval at this checkpoint. The commands below record the original
preparation. The later conformance sections record execution under the separated roles.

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

## Open items at the pre-provisioning checkpoint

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
- **Reconciliation and integrity**: Entry-count reconciliation succeeded (**47/47** entries accounted for). The verifier exited `1` after **8 companies in the historical snapshot** failed integrity verification.
  - **2 companies** (`01M8R0K9225XQA82Q6K04A1K84`, `01M8R2NA4JGYYADS30XYRX5E2B`, 1 entry each, `first_broken=2`) match the truncation pattern in `A_checkpoint_detects_truncation_of_the_chain_on_postgresql`. Direct fixture attribution is unproven.
  - **5 companies** (`01M8R0KB347QAKJNQQT91G12PJ`, `01M8R1MBJSZWTSJHXFA2EGSMDJ`, `01M8R2NBFSZ1EP3FMQZRZN6GMN`, `01M8R3WW5G7R0Q9T7BSQR3W5D5`, `01M8R4G1K659YYPK81MFS0R6ZK`, 2 entries each, `first_broken=99`) match the forged-entry pattern in `A_forged_audit_entry_breaks_the_chain_on_postgresql`. Direct fixture attribution is unproven.
  - **1 company** (`01M8R1M740A1P7BHSJ5SWMFNZS`, 0 entries, `first_broken=0`): administrator read-only SQL confirmed `Audit entries: 0`, `HeadSeq: 1`, `HeadHash: 06b1c6b9add6aafb350bd2ad6b2d72166a0c0a416fd193de32e7d99574090c45`, `Checkpoints: 0`; the verifier correctly rejects this orphaned chain head (historical origin unconfirmed).
- `finvia_restore_check` is preserved unchanged as historical test evidence, not a clean production database.

### Live disposable rollback & reapplication (`7b538c6` / `4ecb15a`)
- **Target**: `finvia_disposable_m1` (isolated empty DB owned by `finvia_owner`).
- **Live migration test**: **PASSED** (`artifacts/postgres-disposable/20261201T174332Z/DisposableRollback.trx`: `outcome="Completed"`, `total=1`, `executed=1`, `passed=1`, `failed=0`, `notExecuted=0`, `StdOut` recorded `LIVE_DISPOSABLE_ROLLBACK_EVIDENCE: db=finvia_disposable_m1, initial=5, rollback_to_0_app_tables=0, rollback_to_0_migrations=0, rollback_to_0_fn=0, rollback_to_0_triggers=0, reapplied=5`). Independent admin read-only SQL confirmed 16 public tables and all 5 expected migration IDs.
- **Wrapper failure (fixed in `4ecb15a`)**: The PowerShell wrapper [test-disposable-rollback.ps1](scripts/test-disposable-rollback.ps1) failed after the test completed when calling `.TrimEnd()` on a `$null` `Get-Content -Raw` result for the 0-byte redirected stderr file (leaving no `console.log`). Fixed to guard empty stdout/stderr files, use namespace-aware TRX XPath parsing, report line numbers/stack traces on failure, and support `-ValidateOnlyEvidenceDir` for non-destructive post-hoc validation.

### 2 December conformance, historical recovery and shared-snapshot implementation (`SNAP-01`..`SNAP-06`)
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
  - Mocked end-to-end orchestration and failure paths (snapshot export failure, insufficient privileges, `pg_dump` failure, wrong migration profile, and deterministic post-publication deadline expiry with exact 3-artifact, dump byte/SHA-256, evidence JSON/SHA-256, and canonical v2 manifest verification) are covered in [BackupRestoreVerificationTests.cs](tests/Finvia.IntegrationTests/BackupRestoreVerificationTests.cs); native Win32 job cleanup paths (`AssignProcessToJobObject` failure + unassigned `TerminateProcess` `AggregateException` preservation, `ResumeThread` failure, `StartInternal` `finally`, `TerminateAndVerify`, and `Dispose`) share `TerminateJobAndVerify` with bounded fallback `TerminateProcess` + job-wide `QueryInformationJobObject` verification when `TerminateJobObject` fails, observable cleanup errors, preserved `AggregateException` on dual failure, and pre-emergency-cleanup PID termination verification.
  - **2 December non-credential Release verification (`2026-12-02T14:47:46.528Z` to `2026-12-02T14:53:12.559Z`, tested against committed source/test revision `e85d1f49d516fc88d0c1778c3a3689e350f420ce`, tree `4227bdd5068e675d4f933cf1028ba5d7083baf58`, tracked worktree clean before/after)**: PowerShell syntax (`scripts/*.ps1`) + native `FinviaBackupNative.cs` compilation, `dotnet format --no-restore --verify-no-changes`, Release solution build (`0` warnings, `0` errors), focused `BackupRestoreVerificationTests` (`17/17` passed), and full non-credential Release suite (`222` total, `189` passed, `33` PostgreSQL-gated skipped, `0` failed; `Finvia.UnitTests` `49/49`, `Finvia.ArchitectureTests` `30/30`, `Finvia.AcceptanceTests` `14/14`, `Finvia.IntegrationTests` `96` passed / `33` skipped / `129` total) retained in `artifacts/non-credential/20261202T144746Z-537a6015/` with `verification-metadata.json`. Execution modes reconciled against `scripts/run-conformance.ps1`: credential-free `189 passed / 33 skipped`, single-role `209 passed / 13 skipped`, separated-role `222 passed / 0 skipped`.
  - The automated SQLite consistent-point round trip covered `VACUUM INTO` with uncheckpointed WAL and excluded uncommitted writes.
- **Backup corruption incident & recovery**:
  - *Incident*: During Cline's backup assignment, the original PostgreSQL backup artifact was altered and reduced to 437 bytes (`pg_restore` rejects it as an invalid archive). The exact modifying process has not been established. Cline's backup implementation is unaccepted and not merged.
  - *Verified recovery*: Owner verified `finvia_restore_check` read-only (`112` companies, `47` audit events, `5` audit checkpoints, `99` users, `20` sessions) and generated a `97,631`-byte recovery backup stored read-only outside the workspace (`SHA-256`: `AB17E60C42E236667D4603B861DAF6F0F31F8C6323BFB33314BA1A96BF5CA7BE`; `pg_restore --list`: `116` archive entries, `16` tables, `14` RLS policies, `4` audit protection triggers).
- **AG-01 / AD-10 / BR-01..BR-11 implementation (`FIX-01`..`FIX-06`)**:
  - [Get-FinviaPostgresBackupEvidence.ps1](scripts/Get-FinviaPostgresBackupEvidence.ps1): Read-only (`REPEATABLE READ READ ONLY`, pinned `TimeZone='UTC'`, `client_encoding='UTF8'`, `127.0.0.1:5432`) evidence collector that verifies `rolsuper` or `rolbypassrls`, sets `SET LOCAL row_security = off` (fail-closed if neither privilege or `row_security != 'off'`), captures `databaseOwner` (`pg_database.datdba`), exact migration IDs, all 16 table row counts & canonical SHA-256 logical digests, aggregate SHA-256, and complete in-database security metadata, written create-only without exposing raw rows.
  - [New-FinviaBackupManifest.ps1](scripts/New-FinviaBackupManifest.ps1) & [Test-FinviaBackupManifest.ps1](scripts/Test-FinviaBackupManifest.ps1): Unambiguous length-prefixed canonical `manifestSha256`, `EvidenceOrigin` (`BackupSnapshot` vs `PreservedSourcePostHoc`), atomic `FileMode.CreateNew` write, reparse-point rejection, bypass switches removed, and genuine `pg_restore --list` / `sqlite3.exe -readonly` `PRAGMA integrity_check` + `PRAGMA foreign_key_check` validation.
  - [Test-FinviaPostgresRestore.ps1](scripts/Test-FinviaPostgresRestore.ps1): Uses `-f` preflight SQL file with `-v` variable binding (`FIX-01`), requires `127.0.0.1:5432`, `^finvia_ag01_verify(_[a-z0-9_]+)?$` + exact authorization token, independently trusted `-ExpectedArtifactSha256`, `-ExpectedSourceDatabase`, and `-ExpectedSourceEvidenceSha256` (parsing the exact verified evidence bytes), enforces exact agreement of `databaseIdentity`, `evidenceOrigin`, supported migration profiles (3-migration historical or 5-migration current M1), and `databaseOwner` (`createdb -T template0 -O <expected_owner>` accounting for `pg_database_owner` semantics), revalidates the staged archive SHA-256 in a unique restricted staging directory immediately before `pg_restore`, retains failed disposable databases without automatic `DROP`, and compares full 16-table digests + security metadata.
  - *Metadata scope note*: Custom `pg_dump` preserves in-database schema, table, column, function, default-privilege, RLS/FORCE RLS, policy, trigger, and ACL metadata; `pg_database_owner` resolves to the disposable database's `datdba` set via `createdb -O`; cluster-wide metadata (`pg_roles`, role memberships, `ALTER DATABASE` GUCs, `pg_hba.conf`) is NOT preserved by `pg_dump`.
  - [BackupRestoreVerificationTests.cs](tests/Finvia.IntegrationTests/BackupRestoreVerificationTests.cs): Genuine SQLite WAL (`wal_autocheckpoint=0`, read-snapshot `PRAGMA wal_checkpoint(PASSIVE)` uncheckpointed-frame proof, uncommitted exclusion), full 16-table canonical logical digest, damaged-page & fake-header rejection even with matching checksums, full 16-table & security-metadata mismatch tests, fail-closed RLS privilege tests, and end-to-end mocked `.cmd` orchestration tests rejecting `-c :'target_db'` variable substitution.
- **Supported restore profiles** are the preserved 3-migration post-hoc profile and the current
  5-migration M1 profile. The guarded restore creates a separate target with connections disabled,
  checks its database ACL through the connection-enable boundary and restores in one transaction.
  The success marker follows verification and runtime activation. Failed targets are retained for
  owner inspection. [Runbook, Stage 3](docs/phase4-development/POSTGRES-SHARED-SNAPSHOT-BACKUP-RUNBOOK.md)
- **Accidental `finvia_test` reset incident**:
  - *User-reported facts*: `finvia_test` was accidentally reset prior to the later separated-role restoration/conformance runs, while the pre-reset snapshot was preserved in `finvia_restore_check` (`artifacts/backup/finvia_test-20261201T073657Z.dump`).
  - *Verified database state*: `finvia_restore_check` (3 migrations, 112 companies, 47 audit entries) was verified read-only (`75` strict-valid, `29` historical-compatible, `8` invalid, `47/47` reconciled; orphan company `01M8R1M740A1P7BHSJ5SWMFNZS` has `0` entries, `HeadSeq=1`, `Checkpoints=0` with **unresolved historical provenance**), and post-reset `finvia_test` passed all `201/201` separated-role conformance checks.
  - *Unavailable contemporaneous evidence*: No contemporaneous shell transcript or pre-reset diagnostic log of the reset command itself is preserved in the repository.
- **Copilot `4ecb15a` review remediation**:
  - `PostgresRuntimeTests.A_forged_audit_entry_breaks_the_chain_on_postgresql` now inserts the forged `AuditEvent` and runs broken-chain verification inside a rollback-only transaction, then independently verifies the persisted chain remains valid after rollback (`IsValid = true`, `Entries = 1`, `FirstBrokenSeq = null`).
  - `scripts/run-conformance.ps1` now creates unique `<UTC>-<8-char-GUID>` evidence directories, refuses directory reuse, reconciles TRX `<Counters>` against `<UnitTestResult>` rows (rejecting missing, incomplete, duplicate, or contradictory evidence), and enforces exact per-mode expected test counts (`242` in Phase A `-FullSuite` plus `2` in Phase B, `244` unique).
- **M2.0 preparation status**: Draft contracts refined in `scratch/m2-preparation/` (schema, API/permissions, UI, traceability matrix, acceptance criteria, and 3+1 parallel execution plan). **M2 implementation remains blocked and is not authorized.**

## Owner-executed M1 acceptance evidence on 3 December 2026

Verified implementation revision `6d3c7831a4c9b8813750e99cc7d26aa7f39d182b`.

- **Phase A full conformance** passed **242/242**, with zero failures and zero skips. Evidence
  `artifacts/postgres/20261203T132556Z-676c16d5`.
- **Phase B administrator-backed read-only evidence tests** passed **2/2**, with zero failures and
  zero skips. Evidence `artifacts/postgres/20261203T133459Z-ba35152f`. Combined total **244/244**.
- **Isolated PostgreSQL ACL lifecycle** passed on cluster `7715034975659633288` with target
  `finvia_ag01_verify_acl_test_5ef4a2030e34`, reported by `POSTGRES_RESTORE_DATABASE_ACL_TESTS_PASSED`.
  This harness exercised the ACL lifecycle in the disposable cluster. The shared-snapshot backup
  and restore below are separate owner-executed operations against the M1 source and guarded target.

The fresh backup of `finvia_test` used exported snapshot `00000027-00000002-1` for both the dump
and `BackupSnapshot` evidence. The owner reported this published bundle.

`C:\Users\mukes\Finvia-Secure-Backups\finvia_test-20261203T141259Z-70e23ff3d29b49d794000c88e1a2f36b`

- **Archive SHA-256** `8b295e3c3bf0b82e291130c5ae649548165240db77ee6d5e3faf3d52ccf23042`
- **Source evidence SHA-256** `efc2630fa67bce70422f8cc8d1f111e1b11d075ba7bedf86a8efc873fe223c20`
- **Manifest file SHA-256** `13a727fac3645aea9ace23087e95938182f3dc004668992c39d930c5977f0370`
- **Aggregate logical SHA-256** `672e4bd1654b5695c9f23e7477f6c1378ebde140462516b952c82840e24bf144`

The guarded restore into `finvia_ag01_verify_m1_final_20261203` passed with
`POSTGRES_RESTORE_VERIFIED`. The subsequent read-only run on that target passed with
`POSTGRES_EXISTING_RESTORE_VERIFIED`. Both reported the exact trusted archive and aggregate
SHA-256 values above, with source origin `BackupSnapshot` and restored origin
`PostRestoreVerification`. The owner retained the final read-only evidence at
`C:\Users\mukes\Finvia-Secure-Backups\finvia_ag01_verify_m1_final_20261203.final-readonly.evidence.json`.
The bundle and its trusted hashes document this guarded restore. The December 2 example in the
runbook refers to the earlier capture.
[Runbook, Stages 3 and 3b](docs/phase4-development/POSTGRES-SHARED-SNAPSHOT-BACKUP-RUNBOOK.md)

### Restored audit-chain continuity

The owner ran strict read-only audit verification on `finvia_ag01_verify_m1_final_20261203`.
It reported `TotalCompanies=630`, `ValidChains=627`, `InvalidChains=3`, `ExecutionErrors=0`,
and `SkippedCompanies=0`. The December 3 restore checks had already matched the source and
restored digests for `plt_audit_event`, `plt_audit_chain`, and `plt_audit_checkpoint`.
Those checks established audit data fidelity at restore verification time.
[Backup evidence collector](scripts/Get-FinviaPostgresBackupEvidence.ps1)

Each invalid company ID has an embedded UTC timestamp within a separate passing December 1 run
of `A_forged_audit_entry_breaks_the_chain_on_postgresql`:

- `01M8S1Q89XHK8905YA821KSRMS` at `14:56:41.277Z`, 24 ms after test start.
  [TRX](artifacts/postgres/20261201T145542Z/Finvia.IntegrationTests/Finvia.IntegrationTests.trx)
- `01M8S20QX7FGBR4A2PGXJGHK2P` at `15:01:52.167Z`, 31 ms after test start.
  [TRX](artifacts/postgres/20261201T150054Z/Finvia.IntegrationTests/Finvia.IntegrationTests.trx)
- `01M8SC3G6EZRKNEQ9E2FAWNSTS` at `17:58:08.334Z`, 37 ms after test start.
  [TRX](artifacts/postgres/20261201T175702Z/Finvia.IntegrationTests/Finvia.IntegrationTests.trx)

The pre-`138b6c0` test committed a forged event at sequence `99` on its test company. The
current test rolls back the forgery and verifies that the persisted chain is intact.
[Test implementation](tests/Finvia.IntegrationTests/PostgresRuntimeTests.cs)

The owner completed the targeted read-only diagnostic on `finvia_test` and
`finvia_ag01_verify_m1_final_20261203`. For each of the three companies, the results were
identical on both databases. `AUDIT_ROWS_MATCH=True`. Each company had two audit entries, the
exact historical forged-entry signature at sequence `99`, and a chain head at sequence `1`.
Both `STRICT` and `HISTORICAL_COMPAT` reported `IsValid=False` and `FirstBrokenSeq=99`.
`LegacySubMicrosecondMatches=0`.
[Targeted diagnostic](scripts/Diagnose-M1InvalidAuditChains.ps1)

The identical rows and failures show that the restore preserved the source failures. The exact
forged-entry signature, TRX timing, and pre-fix test implementation strongly support attribution
to historical intentional test contamination. The TRX records omit fixture IDs, so attribution
relies on the combined evidence.

**Recommended owner disposition.** Preserve all three companies, audit records, and original
hashes in place as historical negative-test evidence. Retain the original strict sweep result
of **627/630** and apply the unmodified strict verifier to every company in the clean fixture.

### December 2 evidence incompatibility

The independently trusted December 2 evidence hash matched. That capture was a genuine
`BackupSnapshot` with the older `finvia-postgres-evidence-v1` shape. It contains raw object ACL
text and lacks `aclState` and `aclTuples` on the schema, table and function records. It also
lacks `databaseSecurity`, `roleSecurity`, `objectInventory`, `effectiveTablePrivileges` and
`effectiveColumnPrivileges`. The strict validator stopped on the absent schema `aclTuples`
before calling any PostgreSQL utility or creating a database. The older-format allowance is for
`PreservedSourcePostHoc` evidence. [Restore source preflight](scripts/Test-FinviaPostgresRestore.ps1)

Nonempty ACL text can support canonical grant comparison through native parsing. It cannot attest
to the omitted backup-time role, inventory or effective-privilege evidence. The original exporter
transaction had closed, so collecting those fields later would describe a different snapshot.
The owner took a fresh shared-snapshot bundle with the current collector under strict validation.
Preserve the original evidence and its trusted hashes. [Shared-snapshot exporter](scripts/New-FinviaPostgresConsistentBackup.ps1)

### Minimum clean PostgreSQL recovery verification

1. Obtain owner approval for the isolated harness. It initializes a new Windows PostgreSQL 18
   cluster on `127.0.0.1:55433` and pins the system identifier from the new control file. Provision a
   fresh source with the current five-migration M1 profile and separated owner and runtime roles.
   Seed two synthetic companies through the application, each with a nonempty audit chain and
   a checkpoint. Record the expected company IDs and per-company audit entry and checkpoint counts.
2. Keep fixture writers quiescent and observe the runbook's administrative freeze. Take one
   Stage 1 shared-snapshot backup and complete Stage 2 using the independently retained archive,
   source-evidence, and manifest SHA-256 values. Run the separately authorized Stage 3 restore
   once, preserving the source owner and using a previously nonexistent, approved
   `finvia_ag01_verify_<unique>` target with its exact approval token. Save the create-only
   `PostRestoreVerification` evidence outside the source bundle with
   `-PostRestoreEvidenceOutputPath`. Retain `POSTGRES_RESTORE_VERIFIED` and confirm aggregate
   checksum equality.
   [Runbook, Stages 1–3](docs/phase4-development/POSTGRES-SHARED-SNAPSHOT-BACKUP-RUNBOOK.md)
3. Read the restored company IDs and per-company checkpoint counts in one read-only transaction
   and match the seed inventory.
   Run `--verify-audit --company <id>` once per restored company as `finvia_app`, using secure
   prompts and sanitized children. Verify the target, role, and read-only mode. Require strict
   success for each company with the expected nonzero entry count, `FirstBrokenSeq=none`, zero
   invalid chains, zero execution errors, and zero skips. Retain the strict output alongside the
   restore evidence.
   [Audit verifier](src/Finvia.Api/Startup/AuditVerificationCommand.cs)
4. Submit the isolated fixture evidence for owner acceptance. Reuse the retained Stage 3
   comparison, **244/244** conformance results, and isolated ACL lifecycle result. Reserve
   Stage 3b for a separately requested released-ACL capture or later revalidation.
   [02 §10.5](docs/phase3-architecture/02-SYSTEM-ARCHITECTURE.md#105-restore)
   [06 §8.3](docs/phase3-architecture/06-SECURITY-SYNC-INTEGRATIONS.md#83-restore)

The isolated harness binds each client connection to the new cluster's per-run TLS identity.
The application also checks the cluster identity on each opened connection, and cleanup uses
the original Windows job. The manual CI job pins all three upstream action releases.
[Isolated M1 operator procedure](docs/phase4-development/POSTGRES-SHARED-SNAPSHOT-BACKUP-RUNBOOK.md#isolated-m1-clean-recovery-acceptance)

### Owner-executed isolated M1 recovery evidence

On 4 December 2026 (IST), the owner reported a successful 12.6-second build and a passing
live run for the current five-migration PostgreSQL profile under `NFR-DAT-05`. The harness
captured the result at `2026-12-03T20:05:43.8164845Z` on PostgreSQL 18.6, system identifier
`7715171355667152608`, at `127.0.0.1:55433`.

`POSTGRES_M1_RECOVERY_PASSED: ValidChains=2/2 InvalidChains=0 ExecutionErrors=0 SkippedCompanies=0`

The shared snapshot `0000000F-00000002-1` bound the archive to `BackupSnapshot` evidence for
`finvia_m1_acceptance_source`. The harness rejected the wrong manifest hash before target creation
and verified `finvia_ag01_verify_m1_acceptance` with `PostRestoreVerification` provenance. Offline
inspection confirmed the canonical manifest, matching system identity, five migrations, all 16
table digests, aggregate checksum, and captured security invariants. The restore evidence
records the target with runtime access withheld. Both strict audit results record a subsequent
read-only `finvia_app` connection, two entries, one checkpoint and `FirstBrokenSeq=none`.
[Restore invariants](scripts/Test-FinviaPostgresRestore.ps1)

The four retained files were copied create-only into `artifacts/postgres/20261203T200543Z-m1-recovery-828dfca969db4042b8c729c7e16e739a`.
All copied SHA-256 values matched the originals.

```text
backup.manifest.json    7a487e6b1434a3c421f0a7bb8b098403012edb2ad900a1904d112863e46b97fd
recovery-summary.json   33450fadaa2404bd0985a9d29ee8a291317f034a3ba747da84ec3eb596e152dc
restored.evidence.json  ae6643e468d69e97d13667ba7b340b6832169b0f21ccdfcaccb4ab4e7df620cb
source.evidence.json    ffe6139f255b85ac3fd948c0637ea5b9b03d2595381c90c938cef35d29e05e12
```

The archive SHA-256 attested by the manifest and guarded restore is
`a5b7aef1af5c91d6d061bae0b856d73fa0aa58e6cf4e7ced217bb7e7958c023a`. The independently
recomputed aggregate logical SHA-256 is
`4c2834e98163492c3b7a94c6260fe8ba0377bc7b75aca9fa36f7b7a24383e444`.
[Preserved recovery summary](artifacts/postgres/20261203T200543Z-m1-recovery-828dfca969db4042b8c729c7e16e739a/recovery-summary.json)
[01 §6.2 NFR-DAT-05](docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md)

This establishes local clean recovery and strict audit continuity for the isolated fixture.
The pinned GitHub Actions workflow still needs a run on its configured disposable Windows
runner. Per-supported-profile CI assurance and formal M1 acceptance remain open.
[Manual recovery workflow](.github/workflows/postgres-m1-recovery.yml)

## M1 npm licence and notice verification

On 4 December 2026 (IST), the full web and mobile AD-20 gates passed locally. Web scanned
**70 entries** (7 direct, 63 transitive, 67 development-only by npm) and verified **5 bundled
package notices**, including Vite and Rolldown runtime code. Mobile scanned **475 entries**
(5 direct, 470 transitive, 448 unique package
versions), including 3 `devOptional` entries, and verified **23 bundled package notices** across
the Android and iOS JavaScript outputs.

The owner authorised these exact packages for host-side build tooling or build-time data. All
six passed the locked identity and installed licence hash checks and were absent from both bundles.

- `argparse@2.0.1` — `Python-2.0`.
- `caniuse-lite@1.0.30001829` — `CC-BY-4.0`.
- `graceful-fs@4.2.12`, `minimatch@10.2.6`, `sax@1.6.1` — `BlueOak-1.0.0`.
- `jsc-safe-url@0.2.4` — `0BSD`.

The earlier AD-20 review recorded **51/51** focused Node tests and a bounded Windows export in
**12.4 seconds**. The prior focused NuGet licence result was **4/4**.

The follow-up review corrections passed **67/67** focused Node tests (34 licence and 33 export)
with zero failures or skips.
Both lock graphs satisfied the declared ranges, the six exceptions passed their identity and
licence checks, and the web build and mobile typecheck passed. A fresh Windows export of Android
and iOS exited **0** in **7.93 seconds**. Independent verification checked the export receipt and
all five published files by SHA-256, the Expo filename hashes and debug IDs, and executable-token
coverage in both maps. Notice regeneration reproduced both repository files byte for byte.
Copilot independently returned **GO** for committing AD-20 with zero blocking defects and
confirmed the **67/67** regression result.

Hosted CI execution is pending. The approved `build/licence-allowlist.json` is tracked and
available to the licence jobs in a clean checkout. Actual AAB/APK and IPA inspection
with attribution evidence remains a mandatory native release gate. [Exception policy](scripts/npm-licence-exceptions.json)
[Policy and regeneration](THIRD-PARTY-NOTICES.md)

## Owner-executed isolated M1 kernel verification

The focused kernel batch finished on 4 December 2026 at 22:49:14 IST on PostgreSQL 18.6 at
`127.0.0.1:55434`. The owner ran the kernel working changes based on
`db8937849ec82d87041b1040ec712c818398b6fb`. The retained TRX verifies **5/5 expected tests
passed**, with zero failures, errors or skips. The five tests cover audited authorization
denial, the EF company filter and write guard, restricted-runtime direct SQL isolation,
effective-dated parameter resolution, and full command rollback after a real audit insert
constraint failure. The rollback check includes the prior audit history, chain head,
checkpoint, outbox and idempotency state. [Test results](artifacts/postgres/20261204T171914Z-m1-kernel-9bc0a7ea9ddf46c38caa185f979dfb6a/kernel.trx)
[Kernel tests](tests/Finvia.IntegrationTests/M1KernelVerificationTests.cs)

Copilot's first NO-GO identified insufficient proof of cluster identity and freshness. The
launcher now binds the control-file identifier to a per-run TLS authority, checks it in
administrative sessions, and seals the run and database identity before granting runtime
`CONNECT`. The follow-up NO-GO identified incomplete schema checks. An independent five-migration
reference supplies the full catalog comparison, which is checked again inside admission.
The first live attempt then failed admission because PostgreSQL gave `PUBLIC` execute access to
`pg_control_system()`. Kernel provisioning now revokes that grant as `postgres` in the
disposable target and retains the effective-privilege check. The launcher reports allowlisted
failure codes. The subsequent owner run passed. [Launcher](tests/Test-FinviaPostgresM1Recovery.ps1)
[Admission](tests/FinviaPostgresM1KernelAdmission.sql)

The owner completion marker records system identifier `7715499541062493056` and run
`9bc0a7ea9ddf46c38caa185f979dfb6a`. The public CA name matches the system identifier,
the retained log confirms the endpoint, and the single-batch claim falls within the TRX
interval. The marker and passing guarded tests corroborate admission. A standalone receipt
or raw provisioning row was unavailable. The TRX and public CA were copied create-only and
rehash-verified under `artifacts/postgres/20261204T171914Z-m1-kernel-9bc0a7ea9ddf46c38caa185f979dfb6a`. The summary records the source and limits of the evidence.
[Verification summary](artifacts/postgres/20261204T171914Z-m1-kernel-9bc0a7ea9ddf46c38caa185f979dfb6a/kernel-summary.json)

```text
kernel.trx           cc0bb9c08e1406a32b86d58ea964f5abdad26722cd231aa723f14136651010a7
cluster-ca.pem       b9dab9af53add8551665934c262f987af89187e0d4a509c90b7a40ff8b6906ae
kernel-summary.json  fe378de3385bf51afd412acd89d2b2f3ab90b0a6b6e07a0e039f238a19ecac19
```

The earlier in-memory SQLite run passed the focused raw-read, trigger and audit-rollback
cases. Under AD-16, SQLite isolation combines application scoping, composite keys and
cross-company parent triggers. Raw SQL can read rows across companies and make structurally
valid writes within the local file. Direct reads require a company predicate, and the
trigger cases verify rejection of mismatched parent references even with foreign keys
disabled. PostgreSQL adds row-level security for the restricted runtime role.
[08 §2.1–2.5 AD-16](docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md#25-sqlite-where-there-is-no-rls)

## Consolidated M1 closure candidate on 5 December 2026

The baseline was `310a6db42b531517e52e694c90f9495d9cafc9da`, with a clean tracked tree and
index. Five SQLite prior versions passed populated forward migration and verified
snapshot restore followed by upgrade. Two failure cases proved rollback and retry.
PostgreSQL SQL generation verified the corrected owner backfill under FORCE RLS with
connections prohibited. The isolated owner procedure prepares four direct PostgreSQL
upgrades, four rollback cases and one guarded 3→5 recovery. The existing 5-profile proof
and conformance evidence retain their original revisions and scope.

The focused Release run passed 112/112 instrumented tests with zero failures or skips,
including all 13 populated migration and restore cases. Three further backup regressions
passed, including both PostgreSQL mocks after a Windows run with the required ACL access.
The credential-free PowerShell checks passed 15/15. The Kernel line floor passed at
211/258 (81.78%) after two focused precision
regressions. Platform 92.79%, Security 91.35%, shared Persistence 75.12%, and
PingCommandHandler 100% met their local floors. CI enforcement and both PostgreSQL
profile selections were prepared. Copilot's limited GO for separately authorized isolated
verification covered this earlier candidate. Formal M1 acceptance received a NO-GO.

### Consolidated review remediation

The original PostgreSQL session-family migration is back at its baseline SQL. Profile 6 adds
a data-only forward repair for databases that previously recorded it and retained empty family
IDs. One owner transaction locks the table, checks and restores FORCE RLS, preserves known
family links and prior revocation times, and retires unrevoked tokens for affected company/user
pairs. An ambiguous replacement ID aborts the transaction. The restored fixture verifies refusal
of retired tokens and continued replay revocation on a preserved family.

The six-profile procedure checks exact migration histories and catalogs, five populated direct
upgrades, six rollback and retry cases, and six guarded restore paths. Each retains its
same-run hashes, role and schema evidence, and two strict audit results. Local live verification
of the remediation requires independent review and new owner authorization. Hosted execution
remains pending. [Profile support and owner procedure](docs/phase4-development/M1-ACCEPTANCE.md#owner-procedure)

Offline, the Release fixture and test projects built. The remediation passed 112/112 instrumented
cases and three focused backup and restore cases, with zero final failures or skips. Two Windows
ACL mocks passed after rerunning with access to their required temporary directory ACLs.
All five line floors passed, including Kernel 211/258 (81.78%). Windows PowerShell 5.1 passed
48 closure checks, the kernel checks including 9 schema drift cases and 15 diagnostic paths,
and the recovery identity checks. The 244/244 conformance, original 627/630 strict sweep,
five-migration clean recovery and 5/5 kernel receipts retain their recorded scopes.
[Remediation local checks](artifacts/m1-closure/20261205-remediation-8f48aed426f54e3c89f6bc4e3022f643)

### Owner-executed final local regression (6 December 2026 IST)

On the reviewed M1 closure candidate (baseline `310a6db42b531517e52e694c90f9495d9cafc9da`, unchanged implementation and locked dependencies), the owner completed the final local offline regression in two verified stages:

- **Stage 1 (`C:\Users\mukes\AppData\Local\Temp\finvia-m1-final-65b62b587c03406cb7904814491a4d41`)**: Release solution build, all three offline PowerShell suites, 145/145 selected .NET tests (`Arch=30`, `BackupRegressions=3`, `Integration=54`, `Unit=51`, `Api=7`; 0 failures, 0 skips), `FINVIA_M1_COVERAGE_PASSED` across all five thresholds (`Kernel` 81.78%, `Platform` 92.79%, `Security` 91.35%, `Persistence` 75.12%, `PingCommandHandler` 100.00%), 67/67 JavaScript tests, web typecheck/build/licensing, and mobile typecheck/dependency audit.
- **Stage 2 (`C:\Users\mukes\AppData\Local\Temp\finvia-m1-mobile-2f9a031a3134420282e4455f14a7516d`)**: resumed Expo export (`@expo/cli` `58.1.22`, exit code 0, Android and iOS bundles), `export-complete` receipt SHA-256 `f0f797642e994871b9b29c949a6fabff04f50a37b775ec78f8937ab42d155a28`, `npm-licences.mjs verify mobile` (475 locked entries, 6 host-only exceptions, 23 bundled package notices), and `FINVIA_M1_MOBILE_NOTICE_VERIFICATION_PASSED`.

Combined with the retained six-profile PostgreSQL recovery evidence (`C:\Users\mukes\fvtest\e3431eda107a`), local technical acceptance is complete; historical audit anomaly dispositions remain preserved under `AD-29`, and hosted CI acceptance, formal M1 closure, and M13 production readiness remain distinct and open. [M1 acceptance record](docs/phase4-development/M1-ACCEPTANCE.md#closure-checklist-and-decisions)

## Remaining M1 acceptance checklist

The earlier checklist below records implementation and verification requirements; its open
hosted-recovery, traceability and owner-approval statuses are superseded by the final owner-approved
record below.

The successful round trip establishes the current PostgreSQL checksum and guarded-restore result
for the checkpoint. The frozen baseline governs requirements, the addendum governs gate
definitions and the roadmap governs milestone sequencing. Formal M1 closure remains conditional on
independent review and commitment; full `AG-01` remains open. [01 §4.6, §6.1–6.2, §8.4](docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md)
[08 §0.1, §5.2](docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md)
[07 §0.4, §2 M1, §12–13](docs/phase3-architecture/07-DEVELOPMENT-ROADMAP.md)

### Implementation required

- Encrypted production backup acceptance requires the company-DEK envelope, key-identifier
  metadata and signed manifest verification. The checkpoint workflow streams a custom-format dump
  and produces a checksum manifest, which establishes integrity for the trusted local test bundle.
  The architecture calls for an encrypted artefact and a manifest carrying the key identifier,
  with signature verification before admission. Disk encryption or restrictive ACLs alone cannot
  establish that product contract. [02 §10.1, §10.4–10.5](docs/phase3-architecture/02-SYSTEM-ARCHITECTURE.md)
  [06 §8.1–8.3](docs/phase3-architecture/06-SECURITY-SYNC-INTEGRATIONS.md)
  [03 §19.2](docs/phase3-architecture/03-DATABASE-DESIGN.md)

### Verification required

- Hosted clean-checkout web/mobile licence and notice checks passed in `ci.yml` Run #5. The mobile
  audit reported three moderate npm vulnerabilities; their identities and impact remain unverified
  and require assessment before release. Verify attribution against actual AAB/APK and IPA release
  artifacts before any native release. [08 §6.1–6.4, AD-20](docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md#64-enforcement)
- The owner approved the [formal traceability and naming transition](docs/phase4-development/M1-ACCEPTANCE.md#requirements-traceability)
  and M1/M13 backup boundary on 6 December. Hosted coverage passed all five floors in Run #5; complete the owner procedure. The retained
  dual-provider kernel checks include forced audit-write rollback. [07 §0.4, §2 M1, §4, §7.3, §12](docs/phase3-architecture/07-DEVELOPMENT-ROADMAP.md)
  [08 §2.4–2.5, §5.2 AG-04](docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md)
  [Focused kernel evidence](#owner-executed-isolated-m1-kernel-verification)
  [01 §5.1 REQ-PLT-013, §6.1 NFR-INT-03/05](docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md)
- The owner-run six-profile PostgreSQL result is retained at
  `C:\Users\mukes\fvtest\e3431eda107a` (profiles 1–6, five upgrades, six rollback scenarios,
  12/12 valid chains). Under owner-approved AD-33, this local evidence plus hosted PostgreSQL
  role conformance is replacement assurance for M1 closure only. The specialized hosted `current`
  and `populated-prior` workflow has no GitHub runs and remains mandatory before production
  release. Never register the owner's main PC; paid runner services require separate approval.
  Physical restore interruption and production snapshot rollback remain open where required.
  [Manual recovery workflow](.github/workflows/postgres-m1-recovery.yml)
  [01 §5.13 REQ-DMG-001/002, §6.2 NFR-DAT-03/04/05](docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md)
  [03 §19.1–19.3](docs/phase3-architecture/03-DATABASE-DESIGN.md)
  [06 §8.3, §8.5, §8.7 AC-SEC-13/16/17](docs/phase3-architecture/06-SECURITY-SYNC-INTEGRATIONS.md)
- For protected production backups, verify refusal without the required credential, signature
  rejection and successful restore under the selected key recovery policy.
  [01 §6.3 NFR-SEC-01](docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md)
  [02 §10.1–10.2](docs/phase3-architecture/02-SYSTEM-ARCHITECTURE.md)
  [06 §8.2–8.3](docs/phase3-architecture/06-SECURITY-SYNC-INTEGRATIONS.md)

### Owner decisions and remaining approval gates

- The owner approved preservation of the December 3 negative-test fixtures, both historical audit
  groups and the orphaned audit head without deletion, repair, rewriting or integrity exceptions.
  No further investigation is required for M1 closure; future customer-data recovery and
  reconciliation remain under AD-29.
  [Restored audit-chain continuity](#restored-audit-chain-continuity)
- Preserve the `finvia_restore_check` report and its 47/47 reconciliation with eight rejected
  chains as historical evidence, retaining the failed-integrity classification and unresolved
  attribution/orphaned head. The owner has determined that no further investigation is required
  for M1 closure; future customer-data recovery and reconciliation remain under AD-29.
  [Existing historical reconciliation](#historical-audit-reconciliation-ca9f63d)
  [01 §6.1 NFR-INT-02](docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md)
  [06 §5.3–5.7, §8.6](docs/phase3-architecture/06-SECURITY-SYNC-INTEGRATIONS.md)
- DG-05/D-07 approval remains mandatory before the first company encryption. Preserve the approved
  Finvia Vault, optional encrypted backup and customer-controlled recovery architecture.
  [08 §5.2, §14.3](docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md)
  [02 §10.1–10.2, §13.3](docs/phase3-architecture/02-SYSTEM-ARCHITECTURE.md)
- The owner approved [AD-33](docs/adr/AD-33.md), the hosted recovery disposition, and the documented M1/M13 backup
  boundary. AD-33 is the explicit, narrow amendment to the AD-32 M1 acceptance requirement;
  all other security and production release gates remain in force.
- The owner's approval of formal M1 closure takes effect only after AD-33 and the final acceptance
  documentation are independently reviewed and committed. Until then, closure has not taken effect.
  [Project handover §7](PROJECT-HANDOVER.md)
  [08 §14.4–14.5](docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md)
  [07 §0.4, §1.1, §12–13](docs/phase3-architecture/07-DEVELOPMENT-ROADMAP.md)
- M2 planning and contract finalization are approved only after formal M1 closure. M2 implementation
  is not authorized.

### Explicitly deferred by authoritative architecture

- The roadmap places the real voucher posting engine and database balance enforcement in **M3**.
  Run the financial fault-injection and concurrency matrix when those paths exist, including
  unbalanced-posting rejection, zero partial writes and forced audit-write failure on both
  providers. Any earlier financial path must enforce the same invariants from its first use.
  Keep full `AG-01` open until those results and the backup proof are present. Its canonical
  definition is in the addendum, which supersedes the older roadmap gate labels. [01 §6.1 NFR-INT-01/03/05, §8.4 AG-01](docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md)
  [08 §5.2, §14.1 row 19](docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md)
  [07 §2 M1 and M3, §12](docs/phase3-architecture/07-DEVELOPMENT-ROADMAP.md)
  [04 §14.1](docs/phase3-architecture/04-CORE-ENGINE-DESIGN.md)
  [Testing Strategy §5.3, DI-ACC-001/002/005](docs/phase3-architecture/TESTING-STRATEGY.md#53-double-entry-accounting-invariants)
- **M13** schedules production encryption and key management, signed audit export, and operational
  durability such as WAL recovery and the measured RPO. Production backup acceptance also retains
  the 100k-voucher concurrent-posting fixture and balanced restored trial balances. The roadmap
  sequence supplies the later delivery scope. Core recoverability and its per-version CI assurance
  remain required in 4.1. AD-33 permits only its stated M1 closure evidence substitution; it does
  not waive the protected-backup contract or the specialized hosted recovery required before
  production release. Any further exception requires an owner-approved decision.
  [07 §2 M13, §12](docs/phase3-architecture/07-DEVELOPMENT-ROADMAP.md)
  [01 §4.6, §5.13 REQ-DMG-001, §6.2 NFR-DAT-05](docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md)
  [02 §10.4–10.7](docs/phase3-architecture/02-SYSTEM-ARCHITECTURE.md)
  [06 §5.7 AC-SEC-11, §8.4, §8.7 AC-SEC-14–15](docs/phase3-architecture/06-SECURITY-SYNC-INTEGRATIONS.md)

## Resume

Run #5 supplies the hosted Windows, PostgreSQL role-conformance, coverage, licence and notice
evidence. The owner has approved AD-33's M1-only replacement assurance and the documented
traceability/naming and M1/M13 boundary. Final M1 closure remains conditional on independent
review and commitment of the final acceptance documentation. M2 planning and contract finalization
may follow formal closure; implementation remains unauthorized. The runbook governs any later
authorized backup or verification.
[PostgreSQL shared-snapshot runbook](docs/phase4-development/POSTGRES-SHARED-SNAPSHOT-BACKUP-RUNBOOK.md)

## Final M1 owner-approved acceptance record (6 December 2026)

### Revision and evidence boundary

Read-only review confirms `HEAD`, `origin/main`, and live `origin/main` are
`1373a8d16bb7ee6af710352d9f0d161995b28bf8`. The earlier acceptance review began with a clean
tracked worktree and index. Its two documentation edits remain unstaged and are preserved here;
pre-existing untracked scratch/M2 files were not changed. The owner supplied GitHub Actions run
[47616401529](https://github.com/bothra716/finvia/actions/runs/47616401529) (`ci.yml`, Run #5) for
this commit on `main`; run metadata confirms all four jobs succeeded. Relevant Windows,
PostgreSQL, web and mobile job logs were independently inspected. A 202,976-byte
`dotnet-test-results` artifact is listed by GitHub but was not downloaded or parsed here; evidence
detail beyond job logs is not claimed as independently checked.

### Hosted results

| Lane | Passed | Failed | Skipped | Notes |
|:--|--:|--:|--:|:--|
| Windows .NET offline regression | 249 | 0 | 41 | Four projects; 41 live PostgreSQL integration cases intentionally skip in the offline job. |
| PostgreSQL single-role | 29 | 0 | 43 | Skip totals remain separate from passes. |
| PostgreSQL separated-role | 42 | 0 | 30 | Skip totals remain separate from passes. |
| .NET licence verification | 4 | 0 | 0 | Windows job's licence architecture tests. |
| Web licence regression | 34 | 0 | 0 | 70 locked dependencies and 5 bundled package notices verified. |
| Mobile export regression | 33 | 0 | 0 | 475 locked dependencies, 6 host-only exceptions and 23 bundled package notices; Android/iOS JavaScript exports passed. |

There were 391 cumulative successful test executions and zero failures across the reported lanes;
this is a sum of executions, not a count of distinct tests. The 41
Windows offline skips are exactly: `M1KernelVerificationTests` (5),
`PostgresApiIntegrationTests` (3), `PostgresBackupSecurityInvariantsTests` (3),
`PostgresConformanceTests` (1), `PostgresRoleSeparationTests` (10), and
`PostgresRuntimeTests` (19). They are database-backed PostgreSQL cases withheld from the offline
job, not successful tests. The separate PostgreSQL CI lanes exercise their selected single-role
and separated-role scopes; the specialized populated-recovery workflow remains separate.

Hosted M1 coverage passed all five floors: Kernel 81.78% / 80%, Platform 93.14% / 80%, Security
91.35% / 80%, Persistence 83.10% / 70%, and `PingCommandHandler` 100% / 90%. The logs contain
`FINVIA_M1_COVERAGE_PASSED`, `FINVIA_OFFLINE_TESTS_AND_EVIDENCE_PASSED`, and
`M1_CLOSURE_OFFLINE_PASSED: Checks=91`. Mobile npm audit reported three moderate vulnerabilities;
advisory identities and impact were not verified and must be assessed before release.

### CI remediation history

| Commit | Remediation scope |
|:--|:--|
| `cb526d984771b77bb38874a42f41b4eac38db335` | Corrected fixture naming and PostgreSQL role-conformance setup. |
| `cb345bc7086c5c8c8170ceaea4e0dc1d16ff30d6` | Sanitized inherited database/credential environment for offline verification and added regressions. |
| `518d30d4b3b6a6295792ef0e532d066d55e479b3` | Provisioned pinned SQLite CLI; hardened offline test orchestration, PowerShell compatibility, bounded test timeout, per-project TRX/coverage and evidence handling. |
| `1373a8d16bb7ee6af710352d9f0d161995b28bf8` | Made the Windows filesystem-ownership fixture deterministic without weakening the production SID guard. |

### Local recovery and hosted recovery disposition

The owner-run populated PostgreSQL recovery remains local evidence at
`C:\Users\mukes\fvtest\e3431eda107a`: six profiles, five direct upgrades, six rollback scenarios,
and 12/12 valid audit chains. The six profile directories and `profile-summary.json` were inspected
locally; its SHA-256 matches the acceptance record. This is owner-run local evidence, not a run
performed during this documentation task. No live database was contacted for this checkpoint.

The separate `postgres-m1-recovery.yml` GitHub workflow has no runs. The owner-approved AD-33
disposition accepts retained isolated local six-profile recovery together with hosted PostgreSQL
single-role/separated-role conformance as replacement assurance for M1 closure only. This does not
claim hosted specialized execution or erase the local/hosted evidence distinction. Both specialized
profiles remain mandatory before production release, on a dedicated isolated Windows runner; the
owner's main PC is prohibited and any paid runner requires separate approval.

### Owner-approved dispositions (6 December 2026)

1. **AD-33 recovery deferral:** Approve deferral of hosted `current` and `populated-prior` recovery
   for M1 closure, using local six-profile recovery plus hosted PostgreSQL conformance as
   replacement assurance. Specialized hosted recovery remains a production-release gate.
2. **Historical audit anomalies:** Preserve both anomaly groups, orphaned head, December 3
   negative-test fixtures and all evidence unchanged. No further investigation is required for M1;
   preserve future customer-data recovery under AD-29.
3. **Traceability and backup scope:** Approve the documented traceability/naming transition and
   M1/M13 backup boundary. Keep production security and durability requirements.
4. **Mobile vulnerabilities:** Keep all three moderate npm vulnerabilities as pre-release
   assessment obligations; identities and remediation remain outstanding.
5. **Key custody:** DG-05/D-07 approval remains mandatory before first company encryption.
   Preserve Finvia Vault, optional encrypted backup and customer-controlled recovery.
6. **Formal M1 closure:** Owner approval is granted effective after AD-33 and final acceptance
   documentation are independently reviewed and committed. Formal closure has not yet taken effect.
7. **M2 authorization:** M2 planning and contract finalization are approved only after formal M1
   closure. M2 implementation is not authorized.

### Acceptance disposition

- **Passed:** Hosted `ci.yml` Run #5, 91 offline closure checks, all five hosted coverage floors,
  web/mobile regression checks and licence/notice gates, and both PostgreSQL role-conformance jobs.
- **Passed with documented limitations:** Local six-profile recovery (not hosted); the 41
  PostgreSQL-dependent offline skips; historical anomalies preserved without repair; specialized
  hosted recovery deferred for M1 under AD-33; and later M3/M13/M14 and statutory/release gates
  remain assigned to their existing milestones.
- **Owner-approved, closure conditional:** Formal closure takes effect after independent review
  and commitment of AD-33 and the final acceptance documentation.
- **Outstanding pre-release/pre-activation obligations:** Assess and disposition the three mobile
  vulnerabilities before release; obtain DG-05/D-07 approval before first company encryption;
  execute both specialized hosted recovery profiles before production release; complete the
  applicable M3/M13/M14 and statutory/native-release gates.
- **M2 boundary:** Planning and contract finalization may proceed only after formal M1 closure.
  Implementation is not authorized.

See the [authoritative M1 acceptance reconciliation](docs/phase4-development/M1-ACCEPTANCE.md#final-m1-criteria-reconciliation-for-hosted-run-5).
