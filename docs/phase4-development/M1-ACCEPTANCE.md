# M1 acceptance evidence and owner procedure

Baseline/HEAD `1373a8d16bb7ee6af710352d9f0d161995b28bf8`, checked 6 December 2026 IST. `main`, local `origin/main`, and live `origin/main` matched at this commit. At initial acceptance-record preparation, the tracked worktree and index were clean; those earlier documentation edits remain unstaged, and pre-existing unrelated untracked files were left untouched. The owner's formal M1 closure approval takes effect only after AD-33 and the final acceptance documentation are independently reviewed and committed. Those conditions are not yet complete; this record does not claim that formal closure has taken effect.

## Authority and evidence

[01 §4.6, §5, §6, §8.4](../phase3-architecture/01-REQUIREMENTS-BASELINE.md) fixes requirements and places core backup and restore in increment 4.1. [08 §0.1, §5.2](../phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md) resolves architecture conflicts and supplies the canonical gate IDs. [07 §0.4, §2, §7.3, §12–13](../phase3-architecture/07-DEVELOPMENT-ROADMAP.md) defines milestone scope and exit. [Testing Strategy §5.6, §5.12, §9.1 and Appendix A](../phase3-architecture/TESTING-STRATEGY.md) defines test shapes, the domain line-coverage floor and traceability conventions. The owner approved this M1 traceability/naming transition and the documented M1/M13 backup boundary on 6 December 2026; later requirement changes still require owner approval. [Feature Registry §5.8, §6.1](../phase3-architecture/FEATURE-REGISTRY.md) records FRV-W9-05 and FRV-U-04/05 evidence provenance. The backup and restore tests apply Finvia's specification for those research-backlog entries.

| Evidence | Retained location and provenance |
|:--|:--|
| **PGA / PGB** | [Phase A 242/242](../../artifacts/postgres/20261203T132556Z-676c16d5) and [Phase B 2/2](../../artifacts/postgres/20261203T133459Z-ba35152f) at `6d3c783`. Phase B is administrator-backed read-only evidence. |
| **PGK** | [Kernel TRX](../../artifacts/postgres/20261204T171914Z-m1-kernel-9bc0a7ea9ddf46c38caa185f979dfb6a/kernel.trx). 5/5 on PostgreSQL 18.6 using the reviewed kernel changes based on `db89378`, carried by `310a6db`. |
| **PGR** | [Clean isolated recovery](../../artifacts/postgres/20261203T200543Z-m1-recovery-828dfca969db4042b8c729c7e16e739a/recovery-summary.json), 2/2 strict audit chains and shared-snapshot hash equivalence for the five-migration profile. [Shared source backup, restore and read-only receipts](../../DEVELOPMENT-CHECKPOINT.md#owner-executed-m1-acceptance-evidence-on-3-december-2026) also record the accepted ACL lifecycle. |
| **SQL / MOCK** | [2 December credential-free Release verification](../../artifacts/non-credential/20261202T144746Z-537a6015), including 17/17 focused backup cases. [SQLite kernel and audit rollback](../../DEVELOPMENT-CHECKPOINT.md#owner-executed-isolated-m1-kernel-verification) records the later focused results. |
| **LOCAL** | [Original closure candidate TRX and Cobertura](../../artifacts/m1-closure/20261205-c0a9fd7336b9/coverage). [Remediation TRX and Cobertura](../../artifacts/m1-closure/20261205-remediation-8f48aed426f54e3c89f6bc4e3022f643/coverage). Both used synthetic SQLite databases and PostgreSQL SQL generation with connections prohibited. |
| **AD20** | [Licence verification](../../DEVELOPMENT-CHECKPOINT.md#m1-npm-licence-and-notice-verification), 67/67 Node and 4/4 .NET licence checks, bounded exports and deterministic notices. The [shared allowlist](../../build/licence-allowlist.json) is tracked. |
| **PGM1-6** | Owner-run, locally inspected six-profile PostgreSQL recovery: [retained run](C:/Users/mukes/fvtest/e3431eda107a). The six profile directories and `profile-summary.json` were inspected; its SHA-256 is `48b97719242147551b330247c157e18701b94480d307d06c5fbc14899cdcf302`, and all six per-profile summary hashes match the batch receipt. Profiles 1–6 reached schema 6, five direct upgrades, six profile-5 rollback scenarios and 12/12 valid chains. |
| **HOSTED CI #5** | Owner-supplied run reference and results: [Run 47616401529](https://github.com/bothra716/finvia/actions/runs/47616401529), commit `1373a8d16bb7ee6af710352d9f0d161995b28bf8`; all four jobs succeeded. Run metadata and Windows/PostgreSQL/web/mobile job logs were independently inspected; the test-results artifact is listed (202,976 bytes, artifact ID `15973179302`, retention through 6 March 2027), but its ZIP contents were not downloaded or parsed. |

The 6 December run used six distinct isolated cluster identities and retained per-profile evidence under `profile-<n>/evidence/`. All profiles report two valid chains, zero invalid chains, zero execution errors and zero skipped companies. Profile 6 is the current schema and is not reported as a direct upgrade. This is local owner-run evidence, not hosted CI evidence or consolidated formal M1 acceptance.

## Migration and recovery profiles

Each ordinal is a prefix of the corresponding real EF migration history.

| Version | SQLite migration | PostgreSQL migration |
|:--|:--|:--|
| 1 | `20261130122051_InitialCreate` | `20261130122056_InitialCreate` |
| 2 | `20261130130338_AddAuditCheckpoint` | `20261130130343_AddAuditCheckpoint` |
| 3 | `20261130134044_AddStatutoryParameterRangeChecks` | `20261130134050_AddStatutoryParameterRangeChecks` |
| 4 | `20261201131445_AddSessionFamilyId` | `20261201131502_AddSessionFamilyId` |
| 5 | `20261201133000_AddStatutoryParameterAmountRangeCheck` | `20261201134444_AddCommandIdempotencyRequestHash` |
| 6 | `20261201134435_AddCommandIdempotencyRequestHash` (current) | `20261205100000_RepairLegacySessionFamilies` (current) |

| Profile | Populated direct upgrade | Same-version verified restore | Restore then upgrade |
|:--|:--|:--|:--|
| SQLite 1–5 | 5 local passes to 6 | 5 local passes using `VACUUM INTO`, integrity and foreign-key verification, verified manifest, file SHA-256 and full logical digest | 5 local passes to 6 with schema comparison against a clean migration reference |
| SQLite 6 | Current | SQL existing WAL snapshot, uncheckpointed committed frames included and uncommitted writes excluded | Current |
| PostgreSQL 1 | **Passed 1→6** | 15 digests, chains without checkpoints, catalog-bound backup/restore | Upgrade passed with the profile-1 checkpoint/grant rules |
| PostgreSQL 2 | **Passed 2→6** | 16 digests, includes checkpoint policy, triggers and grants | Upgrade passed; checkpoints preserved |
| PostgreSQL 3 | **Passed 3→6** | Includes approved statutory range constraints | Upgrade passed; historical backfill repaired only by the forward migration |
| PostgreSQL 4 | **Passed 4→6** | Includes historical family column and refresh-digest index | Upgrade passed; existing rows repaired and request hash added |
| PostgreSQL 5 | **Passed 5→6** | Includes idempotency request hash | Upgrade and all six rollback/retry scenarios passed |
| PostgreSQL 6 | **Passed current-schema restore verification** | Includes the forward repair history row | Current profile verified; no direct upgrade claimed |

The owner-run batch verifies all six PostgreSQL profiles in fresh isolated clusters. The fixture stages two synthetic companies with each prior schema's historical column shapes. It compares seeded rows across upgrades, including portable numeric values, tenant scope, users and permissions, sessions, periods, sequences, parameters, outbox, idempotency and audit data. PostgreSQL profile 1 predates checkpoints. Its two strict chains use exact microsecond timestamps. The SQLite profile 1 fixture preserves a stored sub-microsecond mismatch and checks exactly one match under historical compatibility. A pre-hash idempotency row keeps its empty hash and the command bus refuses replay.

The original `AddSessionFamilyId` migration is kept byte-for-byte at baseline. EF skips its `Up` where recorded, so a correction inside that migration could leave earlier installations affected. Forced RLS can hide rows from its unscoped owner backfill. The fixture exercises that actual migration on populated tables and checks the blank values before applying profile 6. The forward migration assigns the original session ULID to each blank family after rejecting malformed IDs and same-company collisions. It retires unrevoked tokens for the affected company/user because their lineage is unavailable. Known family links and prior revocation times are preserved. The fixture verifies retired-token refusal, an unaffected family's renewal and replay revocation, and tenant isolation.

The repair requires the session table owner and enabled FORCE RLS. An exclusive table lock protects one transactional statement that relaxes FORCE for the owner and restores it before commit. Failure rolls back both data and RLS changes. No runtime privilege changes are required. Downgrading the data-only repair leaves retired tokens retired. The profile 5 batch checks duplicate refresh digests and interruption in the original migration, plus collision and interruption before the corrective history entry. Each proves rollback and retry.

The launcher runs each profile in its own fresh cluster on the isolated endpoint. It records clean migration-derived catalog hashes before inserting fixture data and requires the matching prefix, schema, digests and security evidence before runtime CONNECT is released. After upgrade it verifies the current catalog, original grants and unchanged digests outside the approved migration changes. Every restored company has a strict read-only result. The catalog-bound rules require a trusted catalog SHA-256 independent of the archive. Prior-profile catalog-bound runs require the dedicated isolated cluster. The ordinary endpoint retains legacy five-migration backups and the existing historical 3/5 restore paths. Ordinary profile 6 requires the explicit catalog-bound contract. [Recovery runbook](POSTGRES-SHARED-SNAPSHOT-BACKUP-RUNBOOK.md#isolated-m1-clean-recovery-acceptance)

SQLite compares table definitions, indexes and triggers and checks foreign keys. SQLite isolation relies on the approved application scope and structural checks, with controlled file access. Raw readers must supply a company predicate. PostgreSQL adds database RLS under a restricted runtime role.

## Requirements traceability

**PASS** records a demonstrated M1 assertion. **PARTIAL** records a narrower pass or open evidence. **MISSING** records required evidence or behavior without a passing path. **BLOCKED** requires an owner decision or authorized execution. **NOT-YET-APPLICABLE** marks a later milestone or release assertion with its source.

Test identities below are `<class>.<method>`, unless a script or fixture operation is specified. Prefixes `Finvia.IntegrationTests`, `Finvia.UnitTests`, `Finvia.AcceptanceTests` and `Finvia.ArchitectureTests` apply as named by the test project. The evidence key includes tested revision and provider scope.

| ID and authoritative section | M1 implementation | Exact tests or evidence markers | Evidence, status and remaining action |
|:--|:--|:--|:--|
| REQ-PLT-001, 01 §5.1, AD-16 08 §2, AG-04 08 §5.2 | `CompanyContext.cs`, `CompanyScope.cs`, `FinviaDbContext.cs`, provider initial migrations | `IsolationTests.A_query_returns_only_the_scoped_company`, `M1KernelVerificationTests.PostgreSql_application_filter_and_write_guard_isolate_two_existing_companies`, `M1KernelVerificationTests.PostgreSql_runtime_sql_cannot_read_update_or_insert_across_existing_companies`, `M1KernelVerificationTests.Sqlite_triggers_refuse_cross_company_parent_on_insert_and_update_without_foreign_keys`, `M1KernelVerificationTests.Sqlite_raw_reads_require_an_explicit_company_predicate` | **PASS** for M1 isolation, PGK/SQL. Company lifecycle and full AG-04 acceptance retain their remaining scope. |
| REQ-PLT-002, 01 §5.1, 07 §2 M1 | `PeriodService` in `CompanyContext.cs` | `CommandPipelineTests.Posting_into_a_locked_period_is_refused`, `PostgresRuntimeTests.A_locked_fiscal_period_refuses_a_posting_on_postgresql` | **PASS** kernel period gate, LOCAL/PGA. Voucher period semantics stay with the posting engine. |
| REQ-PLT-013, NFR-INT-02/03/05, 01 §5.1 and §6.1, 06 §5 | `CommandBus.cs`, `AuditTrail.cs`, append-only triggers, checkpoint migrations | `M1KernelVerificationTests.Sqlite_audit_insert_failure_rolls_back_the_entire_mutating_command`, `M1KernelVerificationTests.PostgreSql_audit_insert_failure_rolls_back_the_entire_mutating_command`, `CommandPipelineTests.The_audit_table_refuses_update_and_delete`, `PostgresRoleSeparationTests.The_runtime_role_cannot_delete_or_update_audit_records`, `SessionAndCheckpointTests.A_checkpoint_detects_entries_removed_from_the_end_of_the_chain` | **PASS** for kernel commands and restricted runtime safeguards, PGK/PGA/LOCAL. Full ledger delta and financial fault matrix remain M3. |
| NFR-DAT-02, AD-05, 01 §6.2, 02 architecture decisions, 07 §2 M1 | `CommandBus.cs` and idempotency table | `CommandPipelineTests.Ping_is_applied_once_and_its_replay_returns_the_stored_result`, `CommandPipelineTests.Concurrent_conflicting_replay_allows_at_most_one_execution_and_refuses_conflict`, `PostgresRuntimeTests.A_replayed_command_returns_the_stored_result_and_writes_one_audit_entry`, `PostgresRuntimeTests.Two_concurrent_transactions_cannot_both_claim_one_command_id` | **PASS** kernel transaction and replay slice, LOCAL/PGA. Cross-module financial instrumentation remains applicable when posting exists. |
| AD-06, 02 architecture decisions, 07 §2 M1 | `Outbox.cs`, `CommandBus.cs` | `CommandPipelineTests.The_outbox_event_is_dispatched_after_commit_and_marked_processed` and the two kernel audit-write rollback tests above | **PASS** kernel outbox ordering and atomic rollback, LOCAL/PGK. Downstream consumers remain in their milestones. |
| REQ-SEC-001/002/005, NFR-SEC-02, 01 §5.2 and §6.3, 06 §1–2 | `UserAccountService.cs`, `SessionService.cs`, `AccessTokenService.cs`, `CommandBus.cs`, API authentication | `CommandApiTests.A_command_without_a_token_is_refused`, `CommandApiTests.A_wrong_password_is_refused_without_saying_which_field_was_wrong`, `CommandApiTests.Replaying_a_refresh_token_over_http_revokes_the_token_family`, `M1KernelVerificationTests.PostgreSql_denied_mutation_records_one_audit_event_and_no_business_effects`, `FieldMaskerTests.A_reader_without_the_permission_sees_only_the_tail` | **PASS** M1 auth/access slice, LOCAL/PGK. Full security-control surface, inactivity across clients and the remaining network surfaces belong to their delivery milestones. |
| NFR-SEC-03, 01 §6.3, 02 §10.3 | `check-secrets.sh`, separated role and sanitized child-process handling | `ConformanceRunnerTests.The_runner_clears_inherited_credentials_and_disposable_configuration_before_any_test_host_starts`, `ConformanceRunnerTests.The_runner_confines_administrator_credentials_to_the_authorized_phase_environment` | **PASS** for the credential-isolation guards evidenced by PGA/PGB and existing local checks. Production secret custody remains required for release. |
| NFR-CMP-01/02, NFR-LEG-01, 01 §6.4 and §6.9, 08 §7 | `StatutoryParameterStore.cs` with draft, cited and activation controls | `StatutoryParameterTests.Activation_walks_the_gate_in_order`, `StatutoryParameterTests.Resolution_is_by_transaction_date_and_never_falls_back`, `M1KernelVerificationTests.PostgreSql_resolves_active_parameters_by_transaction_date_without_fallback` | **PASS** M1 effective-date and gate plumbing, LOCAL/PGK. Actual enacted values and paired Act computations remain in the statutory scope. |
| AD-15/18, NFR-DAT-01, 08 §1 and §4, 01 §6.2 | `Finvia.Kernel/Primitives`, provider mapping and bounds | `PrecisionPersistenceTests.A_money_amount_round_trips_exactly`, `PostgresRuntimeTests.Money_and_rate_round_trip_exactly_on_both_providers`, `ProviderModelConformanceTests.Every_scaled_value_is_an_integer_on_sqlite_and_numeric_on_postgresql`, `PrecisionTests.AD_15_quantity_adjustment_preserves_one_minor_unit_at_the_portable_limit`, `PrecisionTests.AD_18_rate_thresholds_round_and_group_exactly_on_both_sides_of_zero` | **PASS** core local parity and precision, LOCAL/PGA. Hosted provider evidence is a separate gate. |
| NFR-DAT-04, 01 §6.2, 03 §19, 06 §8.5 | Two EF migration assemblies, `RepairLegacySessionFamilies.cs`, `MigrationExtensions.cs`, `M1MigrationFixture.cs` | SQLite populated upgrade/rollback tests, PostgreSQL SQL-generation test with `NoConnections`, six-profile run markers and per-profile receipts | **PASS** populated SQLite paths, offline PostgreSQL SQL generation and owner-run PostgreSQL profiles 1–5 direct-upgraded to 6; profile 6 current-schema restore verified. Hosted `ci.yml` and role-conformance jobs passed at run #5. Under AD-33, their combination with the retained local six-profile evidence is accepted for M1 closure; the specialized hosted workflow remains mandatory before production release. |
| REQ-DMG-001, NFR-DAT-03/05, DG-07, 01 §4.6/§5.13/§6.2, 08 AD-28/33, 02 §10.4 | `New-FinviaPostgresConsistentBackup.ps1`, profile catalog, SQLite online snapshot, manifest scripts | Backup/restore verification tests, six catalog-bound PostgreSQL receipts and `POSTGRES_M1_POPULATED_MIGRATIONS_PASSED` | **PASS** M1 consistency, integrity, catalog-bound restore/upgrade and audit evidence in the retained local six-profile run, combined with hosted conformance under the owner-approved AD-33 closure disposition. Specialized hosted recovery remains a pre-production-release obligation; production encrypted backups and signed manifests remain M13 obligations. |
| REQ-DMG-002, NFR-DAT-03, 01 §5.13/§6.2, 06 §8.3/§8.7 AC-SEC-13/17 | `Test-FinviaBackupManifest.ps1`, `Test-FinviaPostgresRestore.ps1` and restricted staging | Refusal/destination-protection tests, six-profile guarded restore receipts | **PASS** isolated local current and populated-prior restore verification, with AD-33 replacement assurance accepted for M1 closure. The specialized hosted profiles remain required before production release; production abrupt-process interruption and handover remain M13 obligations. |
| NFR-DAT-05, AC-SEC-16, 01 §6.2, 06 §8.1/§8.7, 08 AD-33 | Pre-upgrade snapshot, staging and migration verification fixture | SQLite restore-before-upgrade tests, `POSTGRES_M1_POPULATED_MIGRATIONS_PASSED`, profile receipt hashes | **PASS** isolated supported-profile restore/upgrade and rollback evidence; AD-33 supplies the M1-only hosted evidence substitution. Specialized hosted recovery before production release and production automatic rollback/RPO/RTO evidence remain required. |
| AG-01, 01 §8.4, 08 §5.2/§20 AD-33 | Kernel write/audit transactions and guarded snapshot/restore | PGK forced audit failure, PGR strict audit and hash evidence, LOCAL migration and recovery, hosted run #5 | **PARTIAL** M1 closure evidence is accepted under AD-33 without claiming the specialized hosted workflow ran. Full balance and atomic-audit fault matrix begins with M3 posting and remains required for full AG-01. |
| DG-06, 08 §5.2, 06 §5 | Audit event, chain head and append-only checkpoint model | `SessionAndCheckpointTests.A_checkpoint_cannot_be_rewritten`, `PostgresRuntimeTests.A_checkpoint_detects_truncation_of_the_chain_on_postgresql` | **PASS** M1 design and tested persistence boundary, LOCAL/PGA. Signed production export and retention operations remain release obligations. |
| NFR-OPS-01, 01 §6.8 | Guarded recovery diagnostics and create-only evidence | `BackupRestoreVerificationTests.Test_FinviaPostgresRestore_end_to_end_mocked_orchestration`, `Test-FinviaM1ClosureOffline.ps1` | **PARTIAL** records tool failure stages and rejects incomplete evidence, MOCK and LOCAL. Full incident reconstruction from a production diagnostic bundle requires the release drill. |
| AD-01/02, 07 §0.4, 02 module boundaries | Solution references, module composition and architectural guards | `ModuleBoundaryTests.No_module_references_another_module`, `M1FoundationTests.A_module_references_only_the_shared_foundation`, `PrecisionGuardTests.No_product_source_declares_a_binary_floating_point_value` | **PASS** historical SQL/architecture verification, retain clean checks at the accepted revision. |
| AD-20, 08 §6.1–6.4 | `licence-allowlist.json`, `npm-licences.mjs`, `export-mobile-notice-bundles.mjs`, CI notices | `LicenseAllowlistTests.Every_resolved_package_has_an_allowed_licence`, hosted .NET/web/mobile licence and notice checks | **PASS with documented limitations** clean-checkout hosted checks passed: .NET 4, web 34 and mobile 33 tests; 70 web and 475 mobile lock entries were verified. Three moderate mobile npm vulnerabilities remain unidentified and require assessment before release; native release-artifact attribution remains required. |
| M1 floors, 07 §7.3 and Testing Strategy §9.1, AD-30 | `tests/m1-coverage.runsettings`, `Test-FinviaM1Coverage.ps1`, Windows CI | `Test-FinviaM1ClosureOffline.ps1` and instrumented Unit, Integration and Command API cases | **PASS** local scope and all five hosted floors passed at run #5; `FINVIA_M1_COVERAGE_PASSED` was emitted. The 95% critical-engine floor applies as those engines arrive. |
| M1 naming and acceptance, 07 §0.4/§12–13, Testing Strategy Appendix A, 08 §5.2 AG-06 | This matrix and owner checklist | Exact identity-to-evidence links above | **OWNER-APPROVED** traceability and naming transition; retain historical TRX links as documented. Full AG-06 covers all 210 requirements at M14. |
| REQ-SEC-003/004, NFR-SEC-01, DG-05, AD-09/10, AD-28/31/33, 01 §14, 02 §10.1–10.5, 06 §4/§8 | Customer-controlled optional Vault, key lifecycle and backup protection | Owner-approved M1 architecture and interface boundary; M13 production verification is not claimed | **PASS** owner decisions close the policy/scope choice. **NOT-YET-APPLICABLE** production Vault encryption, encrypted backup, signed manifests and explicit production security acceptance remain M13 gates. DG-05/D-07 approval is still required before the first company is encrypted. |
| NFR-INT-01/04, full NFR-INT-05, 01 §6.1, 07 §2 M3 | Balanced immutable voucher posting and reversal | Testing Strategy §5.3 DI-ACC-001/002/005 and posted-ledger fault injection | **NOT-YET-APPLICABLE** to the synthetic kernel. Required for M3 and full AG-01. |
| AC-SEC-14/15 and production recovery objectives, 06 §8.4/§8.6/§8.7, 07 §2 M13, §12 | Production posting-scale snapshot, WAL recovery, startup quarantine and signing | Measured RPO/RTO, 100k-voucher concurrent snapshot and balanced trial balance, abrupt process death | **NOT-YET-APPLICABLE** to M1 synthetic checks. Maintain baseline 4.1 recoverability. |
| REQ-DMG-003/004/005, 01 §4.6/§5.13 and 07 §2 M13 | Split, repair and sync | Later retention, reconciliation and replay acceptance | **NOT-YET-APPLICABLE**. No repair policy change in M1. |

The M1 platform slice covers company creation and context, permissions, sessions, audit, period guards and statutory parameter resolution. Full company feature toggles and editing (REQ-PLT-004–012), multiple-company UX (REQ-PLT-003), deployment and extension surfaces (REQ-PLT-014/015), audit browser/export (REQ-PLT-016) and the wider UI, import and statutory gates retain their product acceptance scope under 01 §5 and the owning milestones in 07 §2/§4. Their presence in the baseline leaves the later acceptance criteria intact.

## Coverage

Coverlet's existing collector emits Cobertura for `Finvia.Kernel`, `Finvia.Modules.Platform`, `Finvia.Modules.Security` and shared `Finvia.Persistence`. The first three are gated individually at 80%, shared persistence at 70%, and the implemented `PingCommandHandler` at 90%. The mixed Platform and Security assemblies include their infrastructure code in the 80% denominator. The script counts unique instrumented lines by assembly and source path, with a line covered when at least one same-build report records a hit. It compares integer counts against the floor before formatting the percentage. There are no handwritten file, generated-code or branch exclusions. Test assemblies, hosts, contracts, provider-specific migration assemblies and future module stubs are outside this M1 denominator. The 95% floor for the tax, valuation, posting and payroll engines in 07 §7.3 applies as those engines arrive. Confirm this scope in the owner acceptance record.

| Scope | Covered lines | Floor |
|:--|--:|--:|
| Finvia.Kernel | 211/258 (81.78%) | 80% |
| Finvia.Modules.Platform | 811/874 (92.79%) | 80% |
| Finvia.Modules.Security | 433/474 (91.35%) | 80% |
| Finvia.Persistence | 160/213 (75.12%) | 70% |
| PingCommandHandler | 4/4 (100.00%) | 90% |

The credential-free run passed **112/112** distinct cases with zero failures or skips: 54 integration (including 13 migration and restore cases), 49 existing unit, 7 command API and 2 added precision cases. The first measurement failed the Kernel floor at 194/258 (75.19%). The two added cases verify exact quantity adjustment at the portable limit and rate rounding and grouping around zero. The same assembly's combined reports pass all five floors. The release fixture compiled and the offline coverage and upgrade-evidence checks passed **15/15**. [Local TRX and Cobertura](../../artifacts/m1-closure/20261205-c0a9fd7336b9/coverage)

The remediation passed **112/112** instrumented cases with the same scope and all five floors. Three additional backup and restore regressions passed, including two Windows ACL mock cases that required a rerun outside the restricted sandbox. Windows PowerShell 5.1 passed **48** closure checks, the kernel admission and schema checks, and the recovery isolation checks. The SQL generation test prevents database connections and checks the preserved historical SQL and the forward repair. [Remediation offline evidence](../../artifacts/m1-closure/20261205-remediation-8f48aed426f54e3c89f6bc4e3022f643)

Three additional backup regressions passed. The first run passed the SQLite corrupted-page and malformed-artifact case. Its two PostgreSQL mocks stopped before the intended branches under restricted Windows execution. The separately authorized Windows run passed both, with all PostgreSQL utilities replaced by mocks. The five changed PowerShell files passed Windows PowerShell 5.1 parsing, the six changed C# files passed folder-based whitespace verification, and the Git diff check passed. The solution-based formatter could not access its build-host named pipe in the sandbox. [SQLite result and initial mock diagnostics](../../artifacts/m1-closure/20261205-c0a9fd7336b9/backup-regressions/backup-regressions.trx) [Passing Windows mock TRX](../../artifacts/m1-closure/20261205-c0a9fd7336b9/windows-mocks/windows-mocks.trx)

## Historical audit disposition

Retain the 3 December strict result of **627/630** with 3 invalid, zero errors and zero skips. Targeted comparison confirmed matching rows in source and restore for the three recorded company IDs. Each had two entries, a head at sequence 1 and a historical forged-entry signature at sequence 99. Strict and historical-compatible verification both failed at 99 with no sub-microsecond matches. The implementation signature and TRX timing support possible earlier negative-test contamination, but TRX files lack direct fixture identifiers, so provenance is not established. The identical invalid rows in both databases support preservation by the restore. Preserve IDs, records and hashes in place; do not repair, delete, rewrite or suppress them. [Details and targeted evidence](../../DEVELOPMENT-CHECKPOINT.md#restored-audit-chain-continuity)

The earlier `finvia_restore_check` result remains separate, with 75 strict-valid, 29 historical-compatible and 8 invalid, and 47/47 entries reconciled. Seven cases match historical truncation or forgery patterns. Direct fixture-to-company attribution is unproven. The orphaned head with zero entries and zero checkpoints has unresolved provenance. Under owner-approved `AD-29`, these historical groups remain preserved and are distinguished from current defects. The 6 December clean synthetic fixtures are the acceptance basis; their 12/12 valid chains do not relabel or repair either historical group. Comprehensive customer-facing repair, recovery, reconciliation and before-and-after exception reporting remain M13 obligations. [Historical reconciliation](../../DEVELOPMENT-CHECKPOINT.md#historical-audit-reconciliation-ca9f63d)

## Final M1 regression checklist and owner procedure

1. Review this document, the six approved ADRs (`AD-28` through `AD-33`), the candidate diff and retained evidence. Run from the Finvia repository root using the installed .NET SDK, Node.js (with `web/node_modules` and `mobile/node_modules` installed) and Windows PowerShell 5.1. Do not include existing backups, accounting data, credentials, private keys or unrelated worktree changes.
2. Run the mandatory credential-free local regression below. It reuses `scripts/FinviaChildProcess.ps1` to clear all `FINVIA_POSTGRES*` (including `FINVIA_POSTGRES_OWNER`), `PG*` and `ConnectionStrings__*` variables (plus `FINVIA_M1_KERNEL_POSTGRES` and `Finvia__*`) without printing credential values, builds `Finvia.slnx` in Release without restoring dependencies, executes all three offline PowerShell suites, runs `Finvia.ArchitectureTests` (including `LicenseAllowlistTests`), runs the 3 separately retained backup regression cases (`BackupRegressions`), runs the untouched 112-test M1 coverage scope (`Integration=54`, `Unit=51`, `Api=7`), verifies exact TRX counts with zero failures/skips, enforces the M1 coverage gate (`FINVIA_M1_COVERAGE_PASSED`), and runs the mandatory web/mobile JS licensing and notice checks (failing closed if Node or `node_modules` prerequisites are missing).

```powershell
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath 'Finvia.slnx') -or -not (Test-Path -LiteralPath 'src\Finvia.Persistence.Postgres\Finvia.Persistence.Postgres.csproj')) {
    throw 'Run this checklist from the Finvia repository root.'
}

. .\scripts\FinviaChildProcess.ps1
$savedSensitive = Get-FinviaSensitiveEnvironment -Target Process
$extraVarNames = @('FINVIA_M1_KERNEL_POSTGRES') + @(
    [Environment]::GetEnvironmentVariables('Process').Keys |
        ForEach-Object { [string]$_ } |
        Where-Object { $_.StartsWith('Finvia__', [System.StringComparison]::OrdinalIgnoreCase) }
)
$savedExtra = @{}
foreach ($name in $extraVarNames) {
    $val = [Environment]::GetEnvironmentVariable($name, 'Process')
    if (-not [string]::IsNullOrEmpty($val)) { $savedExtra[$name] = $val }
}

$resultsRoot = Join-Path $env:TEMP ('finvia-m1-final-' + [Guid]::NewGuid().ToString('N'))
$mobileExportRoot = Join-Path $env:TEMP ('finvia-m1-mobile-' + [Guid]::NewGuid().ToString('N'))
if ((Test-Path -LiteralPath $resultsRoot) -or (Test-Path -LiteralPath $mobileExportRoot)) {
    throw 'Generated temporary evidence directory already exists.'
}

try {
    $null = Clear-FinviaInheritedCredentialEnvironment -Target Process
    foreach ($name in $extraVarNames) {
        [Environment]::SetEnvironmentVariable($name, $null, 'Process')
    }

    # 1. Complete Release solution build (locked, no restore)
    dotnet build Finvia.slnx -c Release --no-restore -m:1 -nr:false -p:BuildInParallel=false -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw 'Solution Release build failed.' }

    # 2. All three offline PowerShell verification suites
    foreach ($check in @(
        '.\tests\Test-FinviaPostgresM1RecoveryOffline.ps1',
        '.\tests\Test-FinviaPostgresM1KernelOffline.ps1',
        '.\tests\Test-FinviaM1ClosureOffline.ps1'
    )) {
        & powershell.exe -NoProfile -NonInteractive -File $check
        if ($LASTEXITCODE -ne 0) { throw "Offline check failed: $check" }
    }

    # 3. Architecture/NuGet licensing tests, 3 backup regressions, and 112-test M1 coverage scope
    $integrationTypes = @(
        'CommandPipelineTests', 'SessionAndCheckpointTests', 'StatutoryParameterTests',
        'IsolationTests', 'PrecisionPersistenceTests', 'DatabaseRangeConstraintTests',
        'M1PopulatedMigrationTests', 'M1KernelVerificationTests.Sqlite_'
    )
    $integrationFilter = ($integrationTypes | ForEach-Object { "FullyQualifiedName~Finvia.IntegrationTests.$_" }) -join '|'
    $backupRegressionFilter = @(
        'FullyQualifiedName=Finvia.IntegrationTests.BackupRestoreVerificationTests.Backup_manifest_scripts_reject_fake_headers_damaged_pages_even_with_matching_checksums_and_overwrites',
        'FullyQualifiedName=Finvia.IntegrationTests.BackupRestoreVerificationTests.Test_FinviaPostgresRestore_end_to_end_mocked_orchestration',
        'FullyQualifiedName=Finvia.IntegrationTests.BackupRestoreVerificationTests.New_FinviaPostgresConsistentBackup_shared_snapshot_orchestration_and_failures'
    ) -join '|'
    $scopes = @(
        @{ Project = 'tests\Finvia.ArchitectureTests\Finvia.ArchitectureTests.csproj'; Filter = 'FullyQualifiedName~Finvia.ArchitectureTests'; Name = 'Arch'; Expected = 30; CollectCoverage = $false },
        @{ Project = 'tests\Finvia.IntegrationTests\Finvia.IntegrationTests.csproj'; Filter = $backupRegressionFilter; Name = 'BackupRegressions'; Expected = 3; CollectCoverage = $false },
        @{ Project = 'tests\Finvia.IntegrationTests\Finvia.IntegrationTests.csproj'; Filter = $integrationFilter; Name = 'Integration'; Expected = 54; CollectCoverage = $true },
        @{ Project = 'tests\Finvia.UnitTests\Finvia.UnitTests.csproj'; Filter = 'FullyQualifiedName~Finvia.UnitTests'; Name = 'Unit'; Expected = 51; CollectCoverage = $true },
        @{ Project = 'tests\Finvia.AcceptanceTests\Finvia.AcceptanceTests.csproj'; Filter = 'FullyQualifiedName~Finvia.AcceptanceTests.CommandApiTests'; Name = 'Api'; Expected = 7; CollectCoverage = $true }
    )

    $xmlSettings = [Xml.XmlReaderSettings]::new()
    $xmlSettings.DtdProcessing = [Xml.DtdProcessing]::Prohibit
    $xmlSettings.XmlResolver = $null

    foreach ($scope in $scopes) {
        $scopeDir = Join-Path $resultsRoot $scope.Name
        $trxPath = Join-Path $scopeDir "$($scope.Name).trx"
        $arguments = @('test', $scope.Project, '-c', 'Release', '--no-build', '--no-restore', '-m:1',
            '--filter', $scope.Filter, '--logger', "trx;LogFileName=$($scope.Name).trx", '--results-directory', $scopeDir)
        if ($scope.CollectCoverage) {
            $arguments += @('--settings', 'tests\m1-coverage.runsettings', '--collect', 'XPlat Code Coverage')
        }
        & dotnet @arguments
        if ($LASTEXITCODE -ne 0) { throw "Test run failed for $($scope.Name)." }
        if (-not (Test-Path -LiteralPath $trxPath)) { throw "Missing TRX file: $trxPath" }

        $trx = [Xml.XmlDocument]::new()
        $trx.XmlResolver = $null
        $reader = [Xml.XmlReader]::Create($trxPath, $xmlSettings)
        try { $trx.Load($reader) } finally { $reader.Dispose() }
        $ns = [Xml.XmlNamespaceManager]::new($trx.NameTable)
        $ns.AddNamespace('t', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
        $counters = $trx.SelectSingleNode('/t:TestRun/t:ResultSummary/t:Counters', $ns)
        if ($null -eq $counters) { throw "Missing TRX counters in $trxPath" }
        $total = [int]$counters.GetAttribute('total')
        $executed = [int]$counters.GetAttribute('executed')
        $passed = [int]$counters.GetAttribute('passed')
        $failed = [int]$counters.GetAttribute('failed')
        $notExecuted = [int]$counters.GetAttribute('notExecuted')
        if ($total -ne $scope.Expected -or $executed -ne $scope.Expected -or $passed -ne $scope.Expected -or $failed -ne 0 -or $notExecuted -ne 0) {
            throw "TRX count mismatch for $($scope.Name): expected=$($scope.Expected) total=$total executed=$executed passed=$passed failed=$failed notExecuted=$notExecuted"
        }
    }

    # 4. Enforced M1 line-coverage gate (fail closed)
    $coverageOutput = & .\scripts\Test-FinviaM1Coverage.ps1 -ResultsDirectory $resultsRoot
    $coverageOutput | ForEach-Object { Write-Output $_ }
    if (-not ($coverageOutput -contains 'FINVIA_M1_COVERAGE_PASSED')) {
        throw 'M1 coverage gate did not emit FINVIA_M1_COVERAGE_PASSED.'
    }

    # 5. Mandatory web and mobile licensing & notice checks (fail closed if prerequisites are missing)
    $nodeCmd = Get-Command node -ErrorAction SilentlyContinue
    if ($null -eq $nodeCmd) { throw 'Missing prerequisite: Node.js (node) is required for web/mobile licensing and notice checks.' }
    $npmCmd = Get-Command npm.cmd -ErrorAction SilentlyContinue
    if ($null -eq $npmCmd) { $npmCmd = Get-Command npm -ErrorAction SilentlyContinue }
    if ($null -eq $npmCmd) { throw 'Missing prerequisite: npm is required for web/mobile licensing and notice checks.' }
    if (-not (Test-Path -LiteralPath 'web\node_modules')) { throw 'Missing prerequisite: web\node_modules is required. Install dependencies before running final verification.' }
    if (-not (Test-Path -LiteralPath 'mobile\node_modules')) { throw 'Missing prerequisite: mobile\node_modules is required. Install dependencies before running final verification.' }

    & $nodeCmd.Source --test tests\npm-licences.test.mjs
    if ($LASTEXITCODE -ne 0) { throw 'tests/npm-licences.test.mjs failed.' }
    & $nodeCmd.Source --test tests\export-mobile-notice-bundles.test.mjs
    if ($LASTEXITCODE -ne 0) { throw 'tests/export-mobile-notice-bundles.test.mjs failed.' }

    Push-Location 'web'
    try {
        & $npmCmd.Source run typecheck
        if ($LASTEXITCODE -ne 0) { throw 'web typecheck failed.' }
        & $npmCmd.Source run build
        if ($LASTEXITCODE -ne 0) { throw 'web build failed.' }
        & $nodeCmd.Source ..\scripts\npm-licences.mjs verify web
        if ($LASTEXITCODE -ne 0) { throw 'web npm-licences verify failed.' }
    }
    finally { Pop-Location }

    Push-Location 'mobile'
    try {
        & $npmCmd.Source run typecheck
        if ($LASTEXITCODE -ne 0) { throw 'mobile typecheck failed.' }
        & $nodeCmd.Source ..\scripts\npm-licences.mjs audit mobile
        if ($LASTEXITCODE -ne 0) { throw 'mobile npm-licences audit failed.' }
        $prevErr = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            $exportOutput = & $nodeCmd.Source ..\scripts\export-mobile-notice-bundles.mjs $mobileExportRoot 2>&1
            $exportExit = $LASTEXITCODE
        }
        finally {
            $ErrorActionPreference = $prevErr
        }
        $exportLines = @(
            $exportOutput | ForEach-Object {
                if ($_ -is [System.Management.Automation.ErrorRecord]) { $_.Exception.Message } else { [string]$_ }
            }
        )
        $exportLines | ForEach-Object { Write-Output $_ }
        if ($exportExit -ne 0) { throw "mobile notice bundle export failed (exit code $exportExit)." }
        $receiptLines = @($exportLines | Where-Object { $_ -cmatch '^EXPO_EXPORT_RECEIPT_SHA256=([0-9a-f]{64})$' })
        if ($receiptLines.Count -ne 1) { throw "Expected exactly one EXPO_EXPORT_RECEIPT_SHA256 marker; found $($receiptLines.Count)." }
        if ($receiptLines[0] -cnotmatch '^EXPO_EXPORT_RECEIPT_SHA256=([0-9a-f]{64})$') { throw 'Invalid EXPO_EXPORT_RECEIPT_SHA256 marker.' }
        $receipt = $Matches[1]
        & $nodeCmd.Source ..\scripts\npm-licences.mjs verify mobile (Join-Path $mobileExportRoot 'bundle') $receipt
        if ($LASTEXITCODE -ne 0) { throw 'mobile npm-licences verify failed.' }
    }
    finally { Pop-Location }

    Write-Output "FINVIA_M1_FINAL_OFFLINE_REGRESSION_PASSED: Arch=30 BackupRegressions=3 Integration=54 Unit=51 Api=7 Total=145 Results=$resultsRoot"
}
finally {
    Restore-FinviaSensitiveEnvironment -Snapshot $savedSensitive -Target Process
    foreach ($kv in $savedExtra.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($kv.Key, $kv.Value, 'Process')
    }
}
```

3. Expect `Arch=30`, `BackupRegressions=3`, `Integration=54`, `Unit=51`, `Api=7` (145 total passes, 0 failures, 0 skips), `FINVIA_M1_COVERAGE_PASSED`, `EXPO_EXPORT_RECEIPT_SHA256=<64-hex>`, and `FINVIA_M1_FINAL_OFFLINE_REGRESSION_PASSED`. Any test-inventory change must be reconciled before sign-off.

   If a Windows PowerShell 5.1 run completes all .NET, coverage, Node test, web, and mobile typecheck/audit gates into `$resultsRoot` (`finvia-m1-final-*`) and stops only at the mobile export step (for example due to `NativeCommandError` on `@expo/cli`'s `--no-bytecode` stderr warning under `$ErrorActionPreference = 'Stop'`), do **not** repeat the passed gates or fabricate `FINVIA_M1_FINAL_OFFLINE_REGRESSION_PASSED`. Preserve `$resultsRoot`, re-verify its five TRX files and `.\scripts\Test-FinviaM1Coverage.ps1 -ResultsDirectory $resultsRoot`, and resume only the mobile export and notice verification into a fresh unique directory:

```powershell
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath 'Finvia.slnx') -or -not (Test-Path -LiteralPath 'mobile\node_modules')) {
    throw 'Run this command from the Finvia repository root with mobile\node_modules installed.'
}

. .\scripts\FinviaChildProcess.ps1
$savedSensitive = Get-FinviaSensitiveEnvironment -Target Process
$extraVarNames = @('FINVIA_M1_KERNEL_POSTGRES') + @(
    [Environment]::GetEnvironmentVariables('Process').Keys |
        ForEach-Object { [string]$_ } |
        Where-Object { $_.StartsWith('Finvia__', [System.StringComparison]::OrdinalIgnoreCase) }
)
$savedExtra = @{}
foreach ($name in $extraVarNames) {
    $val = [Environment]::GetEnvironmentVariable($name, 'Process')
    if (-not [string]::IsNullOrEmpty($val)) { $savedExtra[$name] = $val }
}

$mobileExportRoot = Join-Path $env:TEMP ('finvia-m1-mobile-' + [Guid]::NewGuid().ToString('N'))
if (Test-Path -LiteralPath $mobileExportRoot) {
    throw "Generated mobile export directory already exists: $mobileExportRoot"
}

try {
    $null = Clear-FinviaInheritedCredentialEnvironment -Target Process
    foreach ($name in $extraVarNames) {
        [Environment]::SetEnvironmentVariable($name, $null, 'Process')
    }

    $nodeCmd = Get-Command node -ErrorAction SilentlyContinue
    if ($null -eq $nodeCmd) { throw 'Missing prerequisite: Node.js (node) is required.' }

    Push-Location 'mobile'
    try {
        & $nodeCmd.Source ..\scripts\npm-licences.mjs audit mobile
        if ($LASTEXITCODE -ne 0) { throw 'mobile npm-licences audit failed.' }

        $prevErr = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            $exportOutput = & $nodeCmd.Source ..\scripts\export-mobile-notice-bundles.mjs $mobileExportRoot 2>&1
            $exportExit = $LASTEXITCODE
        }
        finally {
            $ErrorActionPreference = $prevErr
        }
        $exportLines = @(
            $exportOutput | ForEach-Object {
                if ($_ -is [System.Management.Automation.ErrorRecord]) { $_.Exception.Message } else { [string]$_ }
            }
        )
        $exportLines | ForEach-Object { Write-Output $_ }
        if ($exportExit -ne 0) { throw "mobile notice bundle export failed (exit code $exportExit)." }

        $receiptLines = @($exportLines | Where-Object { $_ -cmatch '^EXPO_EXPORT_RECEIPT_SHA256=([0-9a-f]{64})$' })
        if ($receiptLines.Count -ne 1) { throw "Expected exactly one EXPO_EXPORT_RECEIPT_SHA256 marker; found $($receiptLines.Count)." }
        if ($receiptLines[0] -cnotmatch '^EXPO_EXPORT_RECEIPT_SHA256=([0-9a-f]{64})$') { throw 'Invalid EXPO_EXPORT_RECEIPT_SHA256 marker.' }
        $receipt = $Matches[1]

        & $nodeCmd.Source ..\scripts\npm-licences.mjs verify mobile (Join-Path $mobileExportRoot 'bundle') $receipt
        if ($LASTEXITCODE -ne 0) { throw 'mobile npm-licences verify failed.' }
    }
    finally { Pop-Location }

    Write-Output "FINVIA_M1_MOBILE_NOTICE_VERIFICATION_PASSED: ExportRoot=$mobileExportRoot Receipt=$receipt"
}
finally {
    Restore-FinviaSensitiveEnvironment -Snapshot $savedSensitive -Target Process
    foreach ($kv in $savedExtra.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($kv.Key, $kv.Value, 'Process')
    }
}
```

   To combine the two execution stages into the final acceptance record (on the same reviewed revision, with no intervening code or dependency changes):
   - **Stage 1 (Retained local regression evidence)**: Record the exact `$resultsRoot` path, the verified TRX counts (`Arch=30`, `BackupRegressions=3`, `Integration=54`, `Unit=51`, `Api=7`; 145 total, 0 failures, 0 skips), `FINVIA_M1_COVERAGE_PASSED` with all five coverage percentages from `Test-FinviaM1Coverage.ps1`, and the recorded passes for `tests/npm-licences.test.mjs`, `tests/export-mobile-notice-bundles.test.mjs`, `web` typecheck/build/`npm-licences.mjs verify web`, and `mobile` typecheck/`npm-licences.mjs audit mobile`.
   - **Stage 2 (Resumed mobile export & notice verification)**: Record the fresh `$mobileExportRoot` path, the `EXPO_EXPORT_RECEIPT_SHA256=<64-hex>` receipt digest, the `export-complete` / `bundle` artifact verification from `npm-licences.mjs verify mobile`, and `FINVIA_M1_MOBILE_NOTICE_VERIFICATION_PASSED`.
   - Note explicitly in the acceptance record that the offline regression was completed in two verified stages on the same revision rather than a single `FINVIA_M1_FINAL_OFFLINE_REGRESSION_PASSED` run.

4. **Do not repeat the successful 6 December live run solely for this review.** If the owner explicitly requests a fresh final live regression, run the following separately in normal, non-elevated Windows PowerShell 5.1, with port 55433 free and the installed PostgreSQL 18 utilities. Use only a fresh directory. The guarded launcher creates and owns the disposable cluster, generates synthetic logins and pins per-run TLS; stop immediately on any guard failure. Never target or reuse an existing cluster or run directory.

```powershell
$ErrorActionPreference = 'Stop'
$runRoot = Join-Path $HOME 'fvtest'
$runDirectory = Join-Path $runRoot ('m1-final-' + [Guid]::NewGuid().ToString('N'))
if (Test-Path -LiteralPath $runDirectory) { throw 'Generated run directory already exists; choose a fresh name.' }
Write-Host "Fresh isolated run directory: $runDirectory"
& .\tests\Test-FinviaPostgresM1Recovery.ps1 `
    -ConfirmIsolatedM1Recovery 'I_APPROVE_M1_RECOVERY_ON_NEW_55433_CLUSTER' `
    -VerifyPopulatedMigrations `
    -PostgresBinDirectory 'C:\Program Files\PostgreSQL\18\bin' `
    -RunDirectory $runDirectory
if (-not $?) { throw 'The isolated six-profile M1 regression failed.' }
```

Expect six per-profile markers beginning `POSTGRES_M1_RECOVERY_PASSED: Profile=<n> Current=6 ValidChains=2/2 InvalidChains=0 ExecutionErrors=0 SkippedCompanies=0`, followed by exactly one `POSTGRES_M1_POPULATED_MIGRATIONS_PASSED: Profiles=1,2,3,4,5,6 Current=6 Upgrades=5 Rollback=6 ValidChains=12/12 evidence=...` after shutdown. Inspect `<RunDirectory>/profile-summary.json` and each `profile-<n>/evidence/` receipt, manifest, source, staged restored, admitted and upgraded JSON file. The batch binds six distinct cluster identities and summary hashes. A missing marker or receipt, wrong hash or catalog, unexpected security change, or audit shortfall stops acceptance. Preserve verification metadata with create-only copies and hashes. Keep credentials, private keys, database files and backup archives outside Git.

5. The owner-approved [AD-33](../adr/AD-33.md) disposition accepts the retained isolated six-profile local recovery together with hosted PostgreSQL single-role/separated-role conformance as replacement assurance for M1 closure; the specialized hosted `current` and `populated-prior` workflows have not run and must not be reported as hosted evidence. Those specialized hosted profiles remain mandatory before production release and must use the isolated environment required by AD-32, including a dedicated isolated Windows runner, never the owner's main PC. The hosted Windows job recorded `FINVIA_M1_COVERAGE_PASSED`; hosted web/mobile licence and notice results are recorded separately. Native release acceptance still requires actual AAB/APK and IPA inspection before distribution. [Recovery workflow](../../.github/workflows/postgres-m1-recovery.yml)

6. Record the reviewed revision, evidence hashes and disposition of each remaining item. Independent review precedes the documentation commit. The owner has authorized M2 planning and contract finalization only after formal M1 closure; a separate authorization is required before M2 implementation.

### Coverage scope reference

The mandatory checklist in step 2 runs the full coverage scope into a unique `$env:TEMP` directory (`finvia-m1-final-*`). The 112-test coverage scope comprises 54 `Finvia.IntegrationTests` cases (SQLite cases and the PostgreSQL `NoConnections` SQL-generation test), 51 `Finvia.UnitTests` cases, and 7 `Finvia.AcceptanceTests.CommandApiTests` cases (temporary SQLite database), gated by `tests\m1-coverage.runsettings` and `scripts\Test-FinviaM1Coverage.ps1` (`FINVIA_M1_COVERAGE_PASSED`).

## Closure checklist and decisions

- **PASS** named kernel exit behaviors, separated-role verification, local precision checks, current clean SQLite and PostgreSQL snapshot recovery, and local AD-20 results at their recorded revisions.
- **PASS** credential-free populated SQLite migration, rollback and restore-to-upgrade evidence. Preserve the exact legacy audit and idempotency semantics.
- **PASS (local owner-run)** two-stage final local offline regression on baseline `310a6db42b531517e52e694c90f9495d9cafc9da` (6 December 2026 IST):
  - **Stage 1** (`C:\Users\mukes\AppData\Local\Temp\finvia-m1-final-65b62b587c03406cb7904814491a4d41`): Release build, all three offline PowerShell suites, 145/145 selected .NET tests (`Arch=30`, `BackupRegressions=3`, `Integration=54`, `Unit=51`, `Api=7`; 0 failures, 0 skips), `FINVIA_M1_COVERAGE_PASSED` (`Kernel` 81.78% >= 80%, `Platform` 92.79% >= 80%, `Security` 91.35% >= 80%, `Persistence` 75.12% >= 70%, `PingCommandHandler` 100.00% >= 90%), 67/67 JavaScript tests (`npm-licences.test.mjs` and `export-mobile-notice-bundles.test.mjs`), web typecheck/build/licensing, and mobile typecheck/dependency audit.
  - **Stage 2** (`C:\Users\mukes\AppData\Local\Temp\finvia-m1-mobile-2f9a031a3134420282e4455f14a7516d`): resumed Expo export (`@expo/cli` `58.1.22`, exit code 0, Android and iOS JS bundles + source maps + `metadata.json`), receipt `export-complete` SHA-256 `f0f797642e994871b9b29c949a6fabff04f50a37b775ec78f8937ab42d155a28`, `npm-licences.mjs verify mobile` (475 locked entries, 6 host-only exceptions, 23 bundled package notices), and `FINVIA_M1_MOBILE_NOTICE_VERIFICATION_PASSED`.
- **PASS (local owner-run)** six-profile PostgreSQL upgrade and recovery in `C:\Users\mukes\fvtest\e3431eda107a`: schema 6, five direct upgrades, six profile-5 rollback scenarios and 12/12 valid chains. Do not repeat this successful live run solely for independent review.
- **PASS (hosted CI #5)** The `ci.yml` run at `1373a8d` completed all four jobs. Windows .NET offline tests, 91 offline closure checks, all coverage floors, PostgreSQL single/separated-role conformance, .NET licensing, and hosted web/mobile licence and notice regressions passed. Local and hosted evidence remain distinct.
- **OWNER-APPROVED DEFERRAL (AD-33)** The separate `postgres-m1-recovery.yml` workflow has no GitHub runs. For M1 closure only, the owner accepts the retained isolated local six-profile evidence plus successful hosted PostgreSQL role conformance as replacement assurance. This does not claim hosted specialized execution. Both hosted profiles remain mandatory before production release, on a dedicated isolated Windows runner; never register the owner's main PC. Any paid runner service requires separate approval.
- **OUTSTANDING RELEASE ASSESSMENT** Hosted mobile CI reported three moderate npm vulnerabilities. Advisory identities and impact have not been verified; assess and disposition them before release. Do not treat the passing licence/notice gates as a vulnerability assessment.
- **NOT-YET-APPLICABLE (M13)** physical production restore interruption, production pre-migration rollback, abrupt-process/RPO/RTO verification, production encryption, encrypted backups and signed manifests. M1 core backup consistency, integrity and recoverability remain required.
- **OWNER-APPROVED, CLOSURE CONDITIONAL** The owner's approval of formal M1 closure takes effect after AD-33 and the final acceptance documentation are independently reviewed and committed. Until those conditions are met, formal closure has not taken effect.
- **OWNER-APPROVED TRACEABILITY AND SCOPE** The documented traceability/naming transition and M1/M13 backup boundary are approved. Preserve historical TRX links; do not infer that M13 implementation or release gates have been waived.
- **PRESERVED / M1 DISPOSITION APPROVED** Preserve both historical audit groups, the orphaned audit head, the December 3 negative-test fixtures and all source/restore evidence without deletion, repair, rewriting or integrity exceptions. No further investigation is required for M1 closure. Customer-data recovery and reconciliation remain under `AD-29` for the applicable later milestone.
- **PASS (architecture boundary)** The D1/D4 security boundary and M1/M13 delivery split remain as approved by `AD-28/31` and baseline §14. Production encryption, signed manifests and security acceptance remain M13 gates. DG-05/D-07 approval is still mandatory before first company encryption.
- **NOT-YET-APPLICABLE** M3 financial posting fault injection, M13 production durability and security hardening, M14 full AG-01/AG-06 and release acceptance, and statutory professional verification before production release. AD-20 native release attribution remains mandatory at native release.
- **M2 AUTHORIZATION BOUNDARY** The owner approves M2 planning and contract finalization only after formal M1 closure. M2 implementation is not authorized.

## Readiness determination

**GO for final independent review; the owner's formal M1 closure approval is not yet effective.** The condition is independent review and commitment of AD-33 and the final acceptance documentation. AD-33 supplies the approved M1-only replacement assurance without claiming hosted specialized recovery; both specialized profiles remain pre-production-release obligations. Traceability/naming and the M1/M13 backup boundary are approved. The mobile vulnerability assessment, DG-05/D-07 approval before first company encryption, and all M3/M13/M14/statutory/native-release gates remain outstanding at their applicable milestones. M2 planning and contract finalization are authorized only after formal M1 closure; M2 implementation is not authorized.

## Historical proposed M1 implementation scope (superseded)

The following 43-file proposal was written for the earlier closure candidate at `310a6db`; it is retained as historical scope, not as the scope of this documentation-only update. The implementation and CI remediation commits are now present in the successful `1373a8d` history. Unrelated M2 plans, scratch diffs/logs, standalone legacy scripts, credentials, databases, backups and raw evidence remain excluded.

```text
.github/workflows/ci.yml
.github/workflows/postgres-m1-recovery.yml
DEVELOPMENT-CHECKPOINT.md
PROJECT-HANDOVER.md
docs/adr/AD-28.md
docs/adr/AD-29.md
docs/adr/AD-30.md
docs/adr/AD-31.md
docs/adr/AD-32.md
docs/adr/README.md
docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md
docs/phase3-architecture/02-SYSTEM-ARCHITECTURE.md
docs/phase3-architecture/06-SECURITY-SYNC-INTEGRATIONS.md
docs/phase3-architecture/07-DEVELOPMENT-ROADMAP.md
docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md
docs/phase3-architecture/TESTING-STRATEGY.md
docs/phase4-development/M1-ACCEPTANCE.md
docs/phase4-development/POSTGRES-SHARED-SNAPSHOT-BACKUP-RUNBOOK.md
scripts/Diagnose-M1InvalidAuditChains.ps1
scripts/FinviaChildProcess.ps1
scripts/FinviaPostgresM1Catalog.sql
scripts/FinviaPostgresM1Isolation.ps1
scripts/Get-FinviaPostgresBackupEvidence.ps1
scripts/New-FinviaPostgresConsistentBackup.ps1
scripts/Test-FinviaM1Coverage.ps1
scripts/Test-FinviaPostgresRestore.ps1
scripts/Verify-M1RestoredAuditContinuity.ps1
src/Finvia.Persistence.Postgres/Migrations/20261205100000_RepairLegacySessionFamilies.cs
tests/Finvia.IntegrationTests/BackupRestoreVerificationTests.cs
tests/Finvia.IntegrationTests/Finvia.IntegrationTests.csproj
tests/Finvia.IntegrationTests/M1PopulatedMigrationTests.cs
tests/Finvia.IntegrationTests/PostgresRuntimeTests.cs
tests/Finvia.UnitTests/PrecisionTests.cs
tests/FinviaPostgresM1KernelAdmission.sql
tests/FinviaPostgresM1KernelCatalog.sql (deleted)
tests/FinviaPostgresM1RecoveryChecks.ps1
tests/Fixtures/Finvia.PostgresM1RecoveryFixture/M1MigrationFixture.cs
tests/Fixtures/Finvia.PostgresM1RecoveryFixture/Program.cs
tests/Test-FinviaM1ClosureOffline.ps1
tests/Test-FinviaPostgresM1KernelOffline.ps1
tests/Test-FinviaPostgresM1Recovery.ps1
tests/Test-FinviaPostgresM1RecoveryOffline.ps1
tests/m1-coverage.runsettings
```

## Final M1 criteria reconciliation for hosted run 5

The run metadata and job logs were independently inspected. The listed `dotnet-test-results` ZIP was not downloaded or parsed; its availability is recorded above. The separate PostgreSQL recovery workflow was queried and returned zero runs.

### Hosted CI remediation history

| Commit | Remediation scope |
|:--|:--|
| `cb526d984771b77bb38874a42f41b4eac38db335` | Corrected fixture naming and PostgreSQL role-conformance setup. |
| `cb345bc7086c5c8c8170ceaea4e0dc1d16ff30d6` | Sanitized inherited database/credential environment for offline verification and added regressions. |
| `518d30d4b3b6a6295792ef0e532d066d55e479b3` | Provisioned pinned SQLite CLI; hardened offline test orchestration, PowerShell compatibility, bounded test timeout, per-project TRX/coverage and evidence handling. |
| `1373a8d16bb7ee6af710352d9f0d161995b28bf8` | Made the Windows filesystem-ownership fixture deterministic without weakening the production SID guard. |

| Acceptance criterion | Status | Evidence and limits |
|:--|:--|:--|
| Hosted `ci.yml` verification at the reviewed commit | Passed | Run [47616401529](https://github.com/bothra716/finvia/actions/runs/47616401529), commit `1373a8d16bb7ee6af710352d9f0d161995b28bf8`; all four jobs succeeded. |
| Windows offline .NET regression and closure checks | Passed with documented limitations | 249 passed, 0 failed, 41 expected PostgreSQL-dependent integration cases skipped; `M1_CLOSURE_OFFLINE_PASSED: Checks=91` and `FINVIA_OFFLINE_TESTS_AND_EVIDENCE_PASSED`. The 41 skips are confined to `M1KernelVerificationTests` (5), `PostgresApiIntegrationTests` (3), `PostgresBackupSecurityInvariantsTests` (3), `PostgresConformanceTests` (1), `PostgresRoleSeparationTests` (10), and `PostgresRuntimeTests` (19). These live-PostgreSQL cases were not treated as passes in the offline job. |
| Hosted PostgreSQL role conformance | Passed with documented limitations | Single-role: 29 passed, 0 failed, 43 skipped. Separated roles: 42 passed, 0 failed, 30 skipped. Skip totals remain separate from passes; the dedicated populated-recovery workflow has not run. |
| Hosted coverage floors | Passed | Kernel 81.78% / 80%; Platform 93.14% / 80%; Security 91.35% / 80%; Persistence 83.10% / 70%; `PingCommandHandler` 100% / 90%. The `FINVIA_M1_COVERAGE_PASSED` marker was present. |
| Hosted .NET, web and mobile licence/notice checks | Passed with documented limitations | .NET 4/4; web 34/34 with 70 locked dependencies and 5 bundled notices; mobile 33/33 with 475 locked dependencies, 6 host-only exceptions and 23 bundled notices. Android/iOS JavaScript exports passed. |
| Total successful hosted test executions | Passed | 391 cumulative successful executions, zero failures across the reported lanes; this is a sum of executions, not a count of distinct tests. The hosted mobile audit also reported three moderate vulnerabilities; see the outstanding assessment below. |
| Six-profile populated PostgreSQL migration recovery | Passed with documented limitations | Owner-run local evidence at `C:\Users\mukes\fvtest\e3431eda107a`: profiles 1–6, schema 6, five direct upgrades, six rollback scenarios, 12/12 valid audit chains. This is not hosted evidence. |
| Hosted PostgreSQL recovery workflow (`current` and `populated-prior`) | Owner-approved M1 deferral with documented limitations (AD-33) | No GitHub runs exist. For M1 closure only, the owner accepts retained isolated local six-profile recovery plus hosted PostgreSQL role conformance as replacement assurance. This does not claim hosted specialized execution. Both profiles remain mandatory before production release, on a dedicated isolated Windows runner; the owner's main PC is prohibited and any paid runner requires separate approval. |
| Mobile npm vulnerability assessment | Outstanding blocker before release | Three moderate vulnerabilities were reported. Advisory identities, affected paths and impact remain unverified. Assessment and documented disposition are required before release; no dependency upgrade or harmlessness claim is made. |
| Historical audit anomalies and evidence provenance | Owner-approved M1 disposition with documented limitations | Preserve both historical groups, the orphaned head, December 3 negative-test fixtures and all evidence unchanged. No further investigation is required for M1 closure; customer-data recovery and reconciliation remain under `AD-29` for the applicable later milestone. |
| Traceability/naming transition and M1/M13 backup boundary | Owner-approved | The documented transition and delivery boundary are approved; preserve historical TRX links and retain all M13 production obligations. |
| DG-05/D-07 key custody approval | Outstanding pre-activation gate | Required before first company encryption. Preserve the approved Finvia Vault, optional encrypted backup and customer-controlled recovery architecture. |
| Formal M1 closure | Owner-approved; closure conditional | Owner approval is effective only after AD-33 and final acceptance documentation are independently reviewed and committed. Until then, formal closure has not taken effect. |
| M2 planning and contract finalization | Owner-approved after formal M1 closure | Planning and contract finalization may proceed only after formal M1 closure. M2 implementation is not authorized. |
| Production Vault, encrypted backups, signed manifests, operational RPO/RTO, M3 financial-engine fault matrix, M14 full AG-01/AG-06, statutory review and native release attribution | Passed with documented limitations (future gates) | These obligations remain assigned to their accepted milestones/release gates. This M1 record does not waive them or claim implementation/verification. |

### Hosted recovery deferral authority

[`AD-33`](../adr/AD-33.md) records the owner's approval of the replacement assurance for M1 closure and narrowly amends the AD-32 acceptance requirement. It does not characterize local recovery as hosted evidence or assert that the specialized workflow ran. The dedicated isolated Windows runner and no-main-PC rule remain. Hosted `current` and `populated-prior` execution remains mandatory before production release; any paid service requires separate approval.

### Proposed documentation-only commit scope

This review proposes only these documentation files; no files were staged or committed:

```text
DEVELOPMENT-CHECKPOINT.md
docs/adr/AD-32.md
docs/adr/AD-33.md
docs/adr/README.md
docs/phase4-development/M1-ACCEPTANCE.md
docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md
```
