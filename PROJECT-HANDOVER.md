# Finvia: Project Handover & Phase 3 Transition Blueprint

**Document Reference**: `PROJECT-HANDOVER`  
**Date**: 29 November 2026  
**Status**: **FROZEN — Approved for Phase 2 Closure** (amended §7–§8: Phase 4 M0 and M1 implementation status, 30 November 2026)  
**Target Entity**: Finvia Test Company 2 (`C:\Tally\100002`, GUID `100002`)  
**Scope**: Complete architectural, statutory, and functional blueprint for building **Finvia** — the AI-native, multi-platform ERP platform achieving functional parity with TallyPrime 7.1.

---

## 1. Project Objectives & Target Technology Stack

### 1.1 Project Objective
Build **Finvia**, an independent, modern, high-performance, and AI-native business management and ERP system providing complete accounting, inventory, statutory compliance, payroll, and reporting parity with TallyPrime 7.1, while delivering superior cloud collaboration, open APIs, and automated multi-modal document intelligence.

### 1.2 Approved Technology Stack
- **Backend Core**: C# / .NET 10
- **API**: ASP.NET Core
- **Desktop**: WPF + WebView2
- **Frontend**: React + TypeScript
- **Web**: React
- **Mobile**: React Native / Expo
- **Offline Database**: SQLite
- **Multi-User Database**: PostgreSQL
- **Architecture**: Modular monolith
- **Integration**: XML, ODBC and documented APIs (GSTN GSP, NIC e-Invoice/e-Way Bill, Bank Open APIs)

---

## 2. Completed Research & Document Locations

All research artifacts, test evidence, schemas, and completion reports are structured in `docs/`:

| Canonical Workstream | Focus Domain | Key Documentation & Deliverables |
|:---|:---|:---|
| **Phase 1 Baseline** | Observation methods & inventory | [01-observation-methods-and-capabilities.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase1-research/01-observation-methods-and-capabilities.md)<br>[02-tallyprime-7.1-feature-inventory.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase1-research/02-tallyprime-7.1-feature-inventory.md)<br>[03-educational-edition-limitations.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase1-research/03-educational-edition-limitations.md)<br>[04-research-and-testing-plan.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase1-research/04-research-and-testing-plan.md) |
| **W1** | Company, Security & F11/F12 Baseline | [W1-company-security-f11-f12-findings.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/W1-company-security-f11-f12-findings.md)<br>[W1-feature-parity-matrix.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/W1-feature-parity-matrix.md) |
| **W2** | Accounting Masters & Voucher Engine | [W2-feature-parity-matrix.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W2/W2-feature-parity-matrix.md) |
| **W3** | Inventory, Batches, Godowns, Orders & BOM | [W3-summary.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W3/W3-summary.md) |
| **W4** | GST, IMS, TDS & TCS | [W4-completion-report.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W4/W4-completion-report.md)<br>[W4-pending-validation.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W4/W4-pending-validation.md)<br>[W4_regression_suite_results.log](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W4/logs/W4_regression_suite_results.log) |
| **W5** | Banking & Bank Reconciliation | [W5-completion-report.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W5/W5-completion-report.md)<br>[W5-feature-parity-matrix.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W5/W5-feature-parity-matrix.md) |
| **W6** | Payroll & Statutory | [W6-completion-report.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W6/W6-completion-report.md) |
| **W7** | Reporting, Drill-Down & Keyboard Navigation | [W7-completion-report.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W7/W7-completion-report.md) |
| **W8** | XML-over-HTTP, ODBC & Import/Export | [W8-completion-report.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W8/W8-completion-report.md) |
| **W9** | EDU-Restricted & Remaining Gaps | [W9-completion-report.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W9/W9-completion-report.md) |
| **Consolidated Blueprint** | Master Blueprint (W1–W9) | [PHASE2-CONSOLIDATED-RESEARCH-REPORT.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/PHASE2-CONSOLIDATED-RESEARCH-REPORT.md) |
| **Practical Verification (W5–W9)** | Controlled XML Import & Verification (2026-11-30) | [VERIFICATION-REPORT.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/evidence_xml_verification_20261130/VERIFICATION-REPORT.md)<br>[FEATURE-REGISTRY-SUPPLEMENT.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/evidence_xml_verification_20261130/FEATURE-REGISTRY-SUPPLEMENT.md)<br>[RESEARCH-CHECKPOINT-FINAL.md](file:///C:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/RESEARCH-CHECKPOINT-FINAL.md) |

---

## 3. Feature Coverage & Pending Validation

### 3.1 138-Feature Master Coverage Summary
- **Total Features Documented**: 138 (100% of Phase 1 inventory).
- **Functionally Verified (Live Tested)**: 58 (42.0%) — Double-entry accounting, GST calculations, BRS, Master creation, voucher posting.
- **Observed (UI Captured)**: 24 (17.4%) — Menus, sub-forms, dialog states, registers.
- **Documented (Official Specifications)**: 50 (36.2%) — Statutory acts, payroll calculation formulas, XML schemas, ODBC layouts.
- **Restricted (EDU Edition / Cloud APIs)**: 6 (4.4%) — Live GSTN/e-Way portal upload, live bank API payments, arbitrary date saving in EDU edition.

### 3.2 Preserved Pending Validation Gaps
- **GAP-W4-01**: Verification of historical April GST vouchers under Composition registration before Regular transition.
- **GAP-W4-02**: Cross-workstream full automated regression across all historical vouchers.
- **GAP-W5-01**: Live bank statement auto-reconciliation engine with real MT940/CSV feeds.
- **GAP-W6-01**: Live multi-employee payroll processing run on licensed date with dynamic salary slips.
- **GAP-W8-01 / W9-01**: Live external XML/ODBC socket connectivity on host port 9000.

---

## 4. Key Architectural Discoveries & Requirements

1. **Double-Entry Invariant & Deemed Positive**:
   - In Tally's ledger model, debits and credits are represented as signed amounts combined with `IsDeemedPositive` flags. Finvia's balance engine enforces $\sum \text{Debits} \equiv \sum \text{Credits}$ at the atomic transaction commit boundary.
2. **Taxable Value Base & GST Pop-up Discipline**:
   - Invoices require clean separation between rate exclusive of tax and rate inclusive of tax. GST Rate and Related Details must resolve to "As per Masters/Company" to maintain automatic CGST/SGST/IGST computation.
3. **Banking BRS State & Session Independence**:
   - Bank Reconciliation value dates in Tally are stored per transaction without altering General Ledger balances. The reconciliation formula must maintain:
     $$\text{Balance as per Bank} = \text{Balance as per Books} + \text{Unpresented Cheques (Withdrawals)} - \text{Uncredited Cheques (Deposits)}$$
4. **Statutory Transition (Finance Act 2025 & Income-tax Act, 2025)**:
   - **Section 206C(1H)** was **omitted effective 1-April-2025**. Finvia disables 206C(1H) TCS for FY 2025-26 and FY 2026-27 onward, relying exclusively on Section 194Q TDS on purchase of goods.
   - **Income-tax Act, 2025** takes effect on **1-April-2026**. Finvia's tax schema provides dual-mapping (legacy 1961 Act sections for historical books; new 2025 Act taxonomy for FY 2026-27 onward).
5. **Invoice Management System (IMS)**:
   - Recipient ITC eligibility depends on IMS action state (`Accepted`, `Rejected`, `Pending`).
6. **Immutable MCA Audit Trail**:
   - Mandatory field-level JSON delta logging for every creation, alteration, and cancellation. Cannot be disabled.

---

## 5. Current Project State

- **TallyPrime Environment**: Preserved in `C:\tallynew\tally.exe`.
- **Test Company Backups**:
  - Baseline: `docs/phase2-research/backups/100002_post_W5_closure.zip` (verified 100% integrity).
  - Pre-Payroll Import: `docs/phase2-research/backups/FTC2_100002_pre_payroll_import_20261130.zip` (24 files SHA-256 verified).
- **Final Research Checkpoint**: Formalized in `docs/phase2-research/RESEARCH-CHECKPOINT-FINAL.md`.
- **Persisted State & Boundaries**:
  - July Payroll Voucher No. 2 persists with `Cash` payout of ₹56,451.62.
  - Finvia Bank reflects ₹1,000 timing discrepancy between opening ledger balance and statement view.
  - `<ALTERID>` classified as internal local counter, not guaranteed authoritative CDC watermark.
- **Automation Status**: All automation background watchers, runners, and queue pollers are **permanently disabled**. Sentinel file `docs/phase2-research/STOP` is active (`True`).
- **All Research Deliverables**: Formally complete, validated with practical XML imports, and frozen.

---

## 6. Recommended Phase 3 Development Sequence

When development is authorized by the user, the recommended implementation phases are:

1. **Phase 3.1: Core Domain Engine & Persistence**:
   - Establish ASP.NET Core / .NET 10 modular monolith solution structure with C# domain entities.
   - Configure Entity Framework Core with dual database support: SQLite for local/offline mode, PostgreSQL for multi-user deployment.
   - Implement append-only `audit_trail_events` table for MCA compliance.
   - Implement Double-Entry verification engine with strict transactional balance invariant.
2. **Phase 3.2: Accounting & Inventory Vouchers (W2/W3)**:
   - Voucher processing pipelines for Sales, Purchase, Payment, Receipt, Contra, Journal, Debit Note, Credit Note, and Stock Journal.
   - Bill-by-bill receivables/payables tracking with FIFO/Specific bill allocation.
   - Inventory valuation engine (Average Cost, FIFO, Standard Cost).
3. **Phase 3.3: Statutory Tax Engine (W4/W7/W9)**:
   - Automated GST engine (IGST for interstate, CGST+SGST for intrastate, Reverse Charge RCM).
   - TDS engine (Sections 192, 194C, 194J, 194Q) with threshold tracking.
   - TCS engine (Sections 206C(1), 206C(1F); with 206C(1H) omitted for FY 2025-26+; Income-tax Act, 2025 dual mapping).
   - GSTR-1, GSTR-3B, Form 26Q, Form 27EQ JSON/summary generators.
4. **Phase 3.4: Banking & Cash Management (W5)**:
   - Cheque book management and digital cheque registers.
   - Bank Reconciliation Statement (BRS) engine with manual and statement-import matching rules.
   - Payment advice and e-payment export generators.
5. **Phase 3.5: Payroll & HR Module (W6)**:
   - Employee masters, attendance/production types, and pay head calculation hierarchy.
   - Automated monthly salary processing (`Payroll Auto Fill`) calculating EPF (12%), ESI (0.75%), PT, and TDS.
   - Form 24Q quarterly return generator and payslip rendering engine.
6. **Phase 3.6: Dynamic Reporting & Keyboard UI (W7)**:
   - WPF + WebView2 Windows desktop shell hosting React + TypeScript frontend.
   - 100% keyboard-navigable desktop/web interface matching Tally shortcuts (`Ctrl+A`, `Ctrl+Q`, `Esc`, `Alt+G`, `F1`–`F12`).
   - Dynamic hierarchical Balance Sheet, Profit & Loss, Stock Summary, and Day Book with instant drill-down.
7. **Phase 3.7: Interoperability, Open APIs & Mobile (W8)**:
   - XML-over-HTTP listener on port 9000 accepting Tally-compatible import envelopes.
   - Read-only ODBC/SQL adapter for Excel and Power BI reporting.
   - React Native / Expo mobile app for outstandings and approvals.

---

## 7. Phase 4 Implementation Status

**Architecture approval**: Phase 3 approved on 30 November 2026 after independent review (`08-ARCHITECTURE-DECISIONS-ADDENDUM` is authoritative where documents disagree).

### 7.1 M0 — Repository and engineering foundation: COMPLETE

| Deliverable | State |
|:--|:--|
| Version control | Git initialised on `main`. **No remote configured and nothing pushed.** |
| Ignore and style policy | `.gitignore` excludes secrets, company databases, `backups/`, research backups and scratch automation; `.editorconfig` sets C#/TypeScript/Markdown formatting, naming rules and analyzer severities |
| Solution | `Finvia.slnx` (SDK 10 native format); SDK pinned to `10.0.400` with `latestPatch` roll-forward in `global.json` |
| Projects | 24: Kernel, Contracts, Persistence, 13 domain modules, Api host, WPF desktop shell (18 source), four test projects and two deliberate-violation fixtures (6 test-side) |
| Dependencies | Central management (`Directory.Packages.props`), exact versions, `packages.lock.json` per project, locked restore in CI; `NuGetAudit` fails the build on high or critical advisories |
| API host | ASP.NET Core minimal host composing all 13 modules in the architecture order; `/health`, `/health/live`, `/health/ready` |
| Clients | WPF shell window; React 19 + TypeScript + Vite application; Expo React Native application |
| CI | `.github/workflows/ci.yml`: secret scan → locked restore → Release build → format verification → vulnerability report → tests; separate web and mobile typecheck jobs |
| Architecture guards | 19 tests: module boundaries (proved by a fixture that deliberately violates them), 13-module registry, API composition completeness, central/exact pinning, lock files, SDK pin, no binary floating point, requirement counts (210 / 3 / 27) and gate-register coverage |
| Secrets | `scripts/check-secrets.sh` with a `.githooks/pre-commit` hook and a CI step |
| Documentation | `README.md`, `docs/adr/` with one record per accepted decision (`AD-01`…`AD-27`), issue template requiring `REQ` ids |

### 7.2 Verification run (local, 30 November 2026)

| Check | Result |
|:--|:--|
| `dotnet restore Finvia.slnx --locked-mode` (with `CI=true`) | exit 0 |
| `dotnet build Finvia.slnx -c Release` | exit 0, zero warnings (warnings are errors) |
| `dotnet format Finvia.slnx --verify-no-changes` | exit 0 |
| `dotnet test Finvia.slnx -c Release` | 41 passed, 0 failed (14 unit, 4 integration, 19 architecture, 4 acceptance) |
| `web`: `npm run build` (tsc + vite) | success |
| `mobile`: `npm ci` then `tsc --noEmit` | success |

### 7.3 What M0 deliberately does not contain

No accounting logic, no physical schema or migrations, no command bus, no valuation and no synchronisation. Those belong to M1 and later, and the schema depends on the `03` amendments listed in `08` §14.2.

### 7.4 Items recorded at the M0 handoff on 30 November 2026

1. **CI has not run on a hosted runner.** No remote is configured and pushing is not authorised; every pipeline step was executed locally instead.
2. **Licence allowlist tooling is not wired.** The dependency gate currently enforces exact pinning, lock files and vulnerability advisories. A licence scanner over the SBOM is required by `08` §6.4 and is scheduled with M1.
3. **`03-DATABASE-DESIGN.md` amendments pending.** The clauses superseded by `08` §14.1 — ULID keys, scaled-integer money, company-level checkout, import batch ownership, forced RLS, change log — must be applied by the database workstream before any schema is written.
4. **Owner items unchanged**: `DG-02` fixture, `DG-05` escrow policy, `L-01`…`L-10` statutory review. None blocks M0.

### 7.5 Boundaries preserved

Tally was not opened or operated; no REA observation was executed; no research evidence or company data was accessed or modified; the `STOP` sentinel remains intact; no automation was restarted; no deployment or Tally command was issued.

---

## 8. Phase 4 M1 Implementation Status

### 8.1 M1 platform kernel status

The owner verified live PostgreSQL backup and restore on 3 December 2026 and isolated clean
recovery on 4 December 2026 (IST). Formal M1 acceptance remains open.

| Component | State |
|:--|:--|
| Command bus | One transaction per command (`AD-05`); idempotency record in-transaction with 72-hour retention; authorisation before data access; denials audited |
| Outbox | Events written in the command transaction, dispatched after commit, at-least-once, consumers idempotent by event id (`AD-06`) |
| Audit | Append-only per-company hash chain with verification and periodic checkpoints that expose a deleted tail; `UPDATE`/`DELETE` refused by database trigger on both providers |
| Identity | Argon2id with per-user PHC parameters, progressive lockout, signed short-lived access tokens, revocable sessions with rotating refresh tokens and device binding |
| Authorisation | `resource.action` vocabulary, company roles, grants and assignments, one evaluator, deny by default, declarative field masking |
| Company isolation | `company_id` NOT NULL, composite keys and foreign keys, global query filter that refuses an unset scope, SQLite company triggers, PostgreSQL RLS with `FORCE` |
| Parameter store | Effective-dated statutory parameters, `draft`/`cited`/`active`/`superseded`, activation gate with the six stable refusal codes of `08` §7.4, resolution by transaction date with no fallback |
| Precision | `Money4`, `Qty4`, `Rate6`, `FxRate8` over scaled integers; `INTEGER` on SQLite, `numeric` on PostgreSQL; canonical four- or six-decimal text |
| Period model | Fiscal periods, non-overlapping ranges, lock and `books_locked_until` refusal before posting |
| Dual provider | Separate SQLite and PostgreSQL migration assemblies over one model, applied by the same pipeline, with a CI drift check |

### 8.2 Verification

**Owner execution on 3 December 2026** against revision `6d3c7831a4c9b8813750e99cc7d26aa7f39d182b`.

- Phase A passed **242/242** in `artifacts/postgres/20261203T132556Z-676c16d5`. Phase B passed
  **2/2** in `artifacts/postgres/20261203T133459Z-ba35152f`. Combined **244/244**, with zero
  failures and zero skips. Phase B was the administrator-backed read-only evidence phase.
- The isolated ACL lifecycle harness passed on cluster `7715034975659633288` and disposable
  target `finvia_ag01_verify_acl_test_5ef4a2030e34`.
- The owner took a fresh `BackupSnapshot` backup of `finvia_test` using snapshot
  `00000027-00000002-1`. The actual guarded restore to `finvia_ag01_verify_m1_final_20261203`
  reported `POSTGRES_RESTORE_VERIFIED`. A separate read-only verification of that target reported
  `POSTGRES_EXISTING_RESTORE_VERIFIED`. Both reported `PostRestoreVerification` as restored
  origin, with the exact trusted archive and aggregate SHA-256 values.
  [Bundle path, trusted hashes and final read-only evidence](DEVELOPMENT-CHECKPOINT.md#owner-executed-m1-acceptance-evidence-on-3-december-2026)
- The original strict audit sweep on `finvia_ag01_verify_m1_final_20261203` found **627/630**
  valid chains, **3 invalid**, zero execution errors, and zero skips. The owner's targeted
  diagnostic confirmed `AUDIT_ROWS_MATCH=True` for all three across `finvia_test` and the
  restored target. Each had two entries, the historical forged-entry signature at sequence
  `99`, and a head at sequence `1`. Both `STRICT` and `HISTORICAL_COMPAT` reported
  `IsValid=False` and `FirstBrokenSeq=99`, with `LegacySubMicrosecondMatches=0`.
  The restore preserved the source failures. The exact signature, TRX timing, and old test
  implementation strongly support historical intentional test contamination. TRX records
  omit fixture IDs. [Company IDs and attribution evidence](DEVELOPMENT-CHECKPOINT.md#restored-audit-chain-continuity)

The December 2 `BackupSnapshot` passed its trusted file hash check and failed the current
schema preflight because it lacked canonical ACL fields and the newer security sections.
The fresh backup bound the dump and complete source evidence to one exported snapshot.
The strict validator and original evidence were retained.
[December 2 compatibility finding](DEVELOPMENT-CHECKPOINT.md#december-2-evidence-incompatibility)

**30 November 2026 implementation baseline**

| Check | Result |
|:--|:--|
| `dotnet build -c Release` | succeeded, zero warnings |
| `dotnet test` | 114 passed, 0 failed (41 unit, 38 integration, 26 architecture, 9 acceptance) |
| Locked restore, vulnerability report, secret scan | clean |
| PostgreSQL | Migrations generated and reviewed. Runtime conformance was skipped at that checkpoint. |

**Owner execution on 4 December 2026 (IST).** The current five-migration PostgreSQL profile passed
the isolated `NFR-DAT-05` recovery harness with **2/2** strict read-only audit passes, zero invalid
chains, zero errors, and zero skips. The evidence confirms matching checksums and security
invariants and wrong-manifest rejection before target creation. All four retained copies matched
their source SHA-256. GitHub Actions execution remains pending.
[Preserved summary](artifacts/postgres/20261203T200543Z-m1-recovery-828dfca969db4042b8c729c7e16e739a/recovery-summary.json)
[Checkpoint and evidence hashes](DEVELOPMENT-CHECKPOINT.md#owner-executed-isolated-m1-recovery-evidence)

**npm licence enforcement on 4 December 2026 (IST).** Local verification passed for 70 web and
475 mobile lock entries, including six owner-authorised mobile host-only exceptions. Notices
matched five web packages and 23 mobile JavaScript packages. The latest focused Node run passed
67/67 with zero skips. Both lock graphs passed npm range checks, and notice regeneration was
byte-identical. The web build and mobile typecheck passed. A fresh Windows export exited zero in
7.93 seconds. Independent verification matched the trusted receipt against all five files and
validated the Expo hashes, debug IDs and executable-token coverage. Copilot independently returned
**GO** to commit with zero blocking defects and confirmed **67/67** regressions passing.
The approved `build/licence-allowlist.json` is tracked. Hosted CI execution remains pending.
Inspection and attribution of the actual AAB/APK and IPA remain mandatory before native release.
[Findings and counts](DEVELOPMENT-CHECKPOINT.md#m1-npm-licence-and-notice-verification)
[Policy and regeneration](THIRD-PARTY-NOTICES.md)

**Owner-executed kernel verification on 4 December 2026 (IST).** PostgreSQL 18.6 passed all five
focused tests with zero failures or skips on the disposable cluster `7715499541062493056`,
run `9bc0a7ea9ddf46c38caa185f979dfb6a`. The tests cover audited denial, application and
restricted-runtime SQL isolation, effective-date resolution, and real audit-write rollback.
The first Copilot NO-GO prompted the system identity and freshness guards. The follow-up
NO-GO prompted the independent migration-derived catalog comparison at admission. An earlier
live run refused the inherited `PUBLIC` execute grant on `pg_control_system()`. Kernel
provisioning now revokes that grant and keeps the effective-privilege guard. The owner rerun
passed. [Retained verification summary](artifacts/postgres/20261204T171914Z-m1-kernel-9bc0a7ea9ddf46c38caa185f979dfb6a/kernel-summary.json)
[Checkpoint and evidence hashes](DEVELOPMENT-CHECKPOINT.md#owner-executed-isolated-m1-kernel-verification)

SQLite's approved boundary uses application scoping and structural foreign keys and triggers.
Clients with direct file access can read across companies and make structurally valid writes.
The prior in-memory tests covered the raw-read behaviour, cross-company parent trigger
rejection with foreign keys disabled, and rollback after audit insert failure.
[08 §2.5 AD-16](docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md#25-sqlite-where-there-is-no-rls)

**Consolidated closure candidate, 5 December 2026 (IST).** The focused Release batch passed
112/112 instrumented tests with zero failures or skips, including populated upgrades for
all five SQLite prior prefixes, verified snapshots followed by upgrade, and migration
rollback and retry. Three additional backup regressions and 15 offline checks passed.
The local Kernel floor passed at 81.78%, and the other four scoped coverage floors passed.
Copilot authorized only separately approved isolated verification of that candidate and withheld
formal M1 acceptance. The follow-up remediation restores the original PostgreSQL migration SQL,
adds the forward session-family repair, and verifies exact catalog-bound restore and upgrade
paths for all six retained profiles. Its local Release checks passed 112 coverage-scope cases
(51 unit, 54 integration, 7 API) plus three separately retained backup/restore regression cases,
and 48 closure checks, plus the kernel schema and recovery identity checks. All five scoped line
floors passed. Independent review, owner-authorized live verification and hosted execution are
pending for the remediation. The 244/244 conformance, 2/2 five-migration recovery and 5/5 kernel
results retain their original scopes. [Remediation evidence](artifacts/m1-closure/20261205-remediation-8f48aed426f54e3c89f6bc4e3022f643)
[M1 traceability matrix, evidence and owner procedure](docs/phase4-development/M1-ACCEPTANCE.md)

### 8.3 M1 exit criteria

The owner results establish live PostgreSQL checksum and security equivalence and conformance
for the tested revision. Formal M1 closure requires the remaining evidence and decisions below.

- **Verification required** for all six PostgreSQL profiles and the Windows CI gates.
  The candidate implements all six profile paths and two hosted dispatch selections. The production
  backup contract also requires the
  company-DEK envelope, key identifier and signed manifest. Resolve the scope of that contract
  against the 4.1 backup obligations and M13 hardening schedule. [01 §4.6, §6.2 NFR-DAT-05](docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md)
  [08 §6.4](docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md)
  [02 §10.1, §10.4–10.5](docs/phase3-architecture/02-SYSTEM-ARCHITECTURE.md)
  [06 §8.1–8.3](docs/phase3-architecture/06-SECURITY-SYNC-INTEGRATIONS.md)
- **Review and verification required** for the M1 traceability and naming transition, hosted
  coverage and the owner-runnable demo. The live populated PostgreSQL verification and
  hosted npm licence and notice gates remain separate obligations.
  [07 §0.4, §2 M1, §12](docs/phase3-architecture/07-DEVELOPMENT-ROADMAP.md)
  [01 §6.1–6.2](docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md)
  [06 §5.4, §8.3, §8.7](docs/phase3-architecture/06-SECURITY-SYNC-INTEGRATIONS.md)
- **Owner approval required** for the clean fixture scope and the recommended disposition of
  the three December 3 companies. Preserve the companies, audit records, and original hashes
  in place as historical negative-test evidence and apply the strict verifier to every company
  in the acceptance fixture. The separate disposition for the eight invalid chains in
  `finvia_restore_check` remains open. Seven match historical corruption patterns with direct
  attribution unproven. One is an unexplained orphaned head.
  `DG-05` policy approval before first company encryption and the formal M1 owner acceptance
  record remain open.
  Phase 3 architecture approval is recorded in §7.
  [Historical reconciliation](DEVELOPMENT-CHECKPOINT.md#historical-audit-reconciliation-ca9f63d)
  [08 §5.2, §14.3–14.5](docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md)
  [07 §13](docs/phase3-architecture/07-DEVELOPMENT-ROADMAP.md)
- **Explicitly deferred by authoritative architecture** in the milestone sequence are the
  M3 posted-voucher engine and its financial fault-injection proof, and M13 production
  durability and security hardening. Full `AG-01` remains open. Its balance and atomic-audit
  assertions still apply to every financial path. [07 §2 M3 and M13](docs/phase3-architecture/07-DEVELOPMENT-ROADMAP.md)
  [01 §6.1, §8.4](docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md)
  [08 §5.2](docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md)

### 8.4 Minimum work before formal M1 closure

On **6 December 2026 (IST)**, the owner completed the two-stage final local offline regression on baseline `310a6db42b531517e52e694c90f9495d9cafc9da`: Stage 1 (`finvia-m1-final-65b62b587c03406cb7904814491a4d41`, 145/145 .NET tests, 5/5 coverage floors, 67/67 JS tests, web build/licensing, mobile typecheck/audit) and Stage 2 (`finvia-m1-mobile-2f9a031a3134420282e4455f14a7516d`, receipt SHA-256 `f0f797642e994871b9b29c949a6fabff04f50a37b775ec78f8937ab42d155a28`, 475 locked mobile entries, 6 host-only exceptions, 23 bundled notices, `FINVIA_M1_MOBILE_NOTICE_VERIFICATION_PASSED`), alongside the retained six-profile PostgreSQL recovery (`C:\Users\mukes\fvtest\e3431eda107a`). Local technical acceptance is complete while preserving historical audit dispositions (`AD-29`) and keeping hosted CI acceptance, formal M1 closure, and M13 production readiness distinct.

Use the successful isolated local recovery, **244/244** conformance, ACL lifecycle, original
round-trip, and focused kernel evidence. After independent review, authorize the consolidated
populated PostgreSQL procedure and retain hosted coverage, licence and both recovery profiles.
[Owner-executed isolated M1 recovery evidence](DEVELOPMENT-CHECKPOINT.md#owner-executed-isolated-m1-recovery-evidence)
[Owner-executed kernel evidence](DEVELOPMENT-CHECKPOINT.md#owner-executed-isolated-m1-kernel-verification)

**PostgreSQL recovery profiles.** The pinned manual CI workflow selects `current` for profile 6
or `populated-prior` for six serial runs in distinct disposable PostgreSQL 18 clusters. Each
run binds connections to its own TLS identity and retains checksum, catalog, privilege and
strict audit evidence. Expect five populated upgrades, six rollback and retry cases, and
12/12 strict audit chains from the consolidated run.
[Isolated M1 operator procedure](docs/phase4-development/POSTGRES-SHARED-SNAPSHOT-BACKUP-RUNBOOK.md#isolated-m1-clean-recovery-acceptance)
[01 §6.2 NFR-DAT-05](docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md)

Close the remaining M1-specific gaps, then record both audit dispositions, the encryption-policy
decision or its first-encryption trigger, and the owner's formal acceptance of the documented
scope. Any gate relaxation follows the ADR process.
The posted-amount database range checks and later schema updates follow their owning milestones.
M2 entry requires the M1 exit and separate owner authorisation.
[Detailed checklist and evidence](DEVELOPMENT-CHECKPOINT.md#remaining-m1-acceptance-checklist)
[07 §1.1, §13](docs/phase3-architecture/07-DEVELOPMENT-ROADMAP.md)
[03 §22.1–22.2](docs/phase3-architecture/03-DATABASE-DESIGN.md)
