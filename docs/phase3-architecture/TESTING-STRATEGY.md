# Finvia Phase 3 — Automated Testing Strategy

**Document ID**: `FINVIA-PHASE3-TESTING-STRATEGY-v1.0`
**Date**: 29 November 2026
**Status**: **DRAFT — for owner review; no build dependency may be placed on this document until approved.**
**Owner role**: Automated Testing Architect, Finvia Phase 3
**Compliance**: No existing document modified. No TallyPrime operated. No desktop automation started. No application code written. `STOP` sentinel (`docs/phase2-research/STOP`) remains active.

---

## 1. Purpose and Scope

This strategy defines the automated testing approach for Finvia Phase 3, the AI-native ERP platform built on the approved stack (C# / .NET 10, ASP.NET Core, WPF + WebView2, React + TypeScript, React Native / Expo, SQLite offline, PostgreSQL multi-user, modular monolith).

It covers every test level required by the Requirements Baseline (`01-REQUIREMENTS-BASELINE.md`):

- Unit tests using **xUnit**
- Property-based financial calculation tests (**FsCheck**)
- Double-entry accounting invariants (**NFR-INT-01**)
- Inventory valuation and manufacturing calculations (**REQ-INV**, **REQ-MFG**)
- GST, TDS, TCS and payroll calculation fixtures (**REQ-TAX**, **REQ-PAY**)
- SQLite and PostgreSQL integration tests (**NFR-DAT-01**)
- API tests (ASP.NET Core)
- React browser tests using **Playwright**
- WPF desktop tests using **FlaUI**
- Mobile tests using **Maestro**
- Offline synchronization and conflict tests (**REQ-PLT**, **REQ-DMG**)
- Backup, restore, crash recovery and data integrity (**REQ-DMG**, **NFR-DAT-03**)
- Security and company isolation (**REQ-PLT-001**, **REQ-SEC-003**, **NFR-SEC**)
- Performance and regression testing (**NFR-PRF**)
- Mapping test cases to **REQ**, **VAL**, **G**, **NFR** identifiers
- CI/CD test execution
- Test-driven development (TDD) workflow

Two classes of test are kept strictly separate throughout this document:

1. **Independent Finvia acceptance tests** — executable in CI without any TallyPrime installation, Tally data, or desktop automation. These are the acceptance criteria for Finvia's own behaviour.
2. **Pending Tally reference verification** — tasks (VAL-01…VAL-10) that require operating TallyPrime against the preserved test company (`C:\Tally\100002`, GUID `100002`). These are *reference-validation* tasks, not Finvia acceptance tests, and are blocked until Tally access is authorised (see §7).

---

## 2. Source Documents and Identifier Conventions

| Source | Document | Role in this strategy |
|---|---|---|
| H | `PROJECT-HANDOVER.md` (frozen) | Stack, phase sequence, architectural discoveries, test-company identity |
| P3-BASELINE | `docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md` (draft) | REQ / CR / NFR / OA / VAL / G identifiers and acceptance criteria |
| FR | `docs/phase3-architecture/FEATURE-REGISTRY.md` | FRV capability identifiers (traceability anchor, preserved verbatim) |
| RR | `docs/phase3-architecture/REGISTRY-REVIEW.md` | Review findings R1–R6 that shape test emphasis (e.g. valuation VP-not-VE, BRS persistence) |

**Identifier scheme (from P3-BASELINE §0.2):**

| Prefix | Meaning | Count | Test relevance |
|---|---|---|---|
| `REQ-<MOD>-nnn` | Functional requirement, owned by one module | 210 | Each maps to one or more automated tests |
| `CR-nn` | Constraint requirement from research-environment limitation | 3 | Expressed as negative/constraint tests |
| `NFR-<grp>-nn` | Non-functional requirement | 27 | Performance, security, integrity, data, compliance targets |
| `OA-nn` | Project-owner attestation | 1 | OA-01 payroll enablement state (tested as fixture setup, not as verified behaviour) |
| `VAL-nn` | Outstanding validation requirement | 18 | Gates that close or remain pending; Tally-dependent vs independent |
| `G-n` | Deprecated legacy gate alias | — | Use canonical `DG`/`IG`/`AG` identifiers and the alias mapping in `AD-19` |
| `FRV-*` | Registry capability identifier | 219 | Preserved verbatim; never renumbered; used only as secondary traceability |

**Module codes:** `PLT` platform, `SEC` security, `ACC` accounting, `INV` inventory, `MFG` manufacturing, `ORD` orders, `TAX` tax (GST/TDS/TCS), `BNK` banking, `PAY` payroll, `RPT` reporting, `IOX` import/export, `DMG` data management (backup/restore), `DOC` documents, `UIK` UI/keyboard, `API`/`MOB` API/mobile.

**Evidence-state vocabulary (P3-BASELINE §0.3):** `VE` verified-equivalent, `VP` verified at one point, `VI` indirect, `OB` observed, `DC` documentation-derived, `RS` restricted, `CF` conflict, `DG` contradicted. Test design must *carry* the evidence state into the test: a `VP`, `DC`, `OB`, `RS`, `CF`, `DG`, `BL` or `RSR` requirement is never treated as verified in a test name, assertion message, or status report (P3-BASELINE §13.2).
---

## 3. Strategy Principles

1. **Test pyramid, aligned to the canonical baseline and `AD-19`: 210 functional requirements, 3 constraint requirements, 27 NFRs and 20 canonical gates.** Test-level scope is traced by requirement; obsolete layer subtotals and deprecated `G-n` aliases do not change acceptance scope.
2. **No Tally dependency in CI.** The CI pipeline runs entirely on the Finvia stack (SQLite, Testcontainers PostgreSQL, Playwright, FlaUI, Maestro). Tally-dependent VAL tasks run only in a separate, manually triggered validation lane.
3. **Money is exact decimal.** Every financial assertion uses `decimal` (or `decimal128`-equivalent). Binary floating point is prohibited in calculations and assertions (**NFR-DAT** assumption A-07).
4. **Double-entry is enforced at the database boundary.** The invariant `Σ Debits ≡ Σ Credits` is asserted at commit, under fault injection and concurrent load (**NFR-INT-01**, **REQ-ACC-003**).
## 1.3 Test Counts and Distribution (baseline v1.1)

| Category | Count | Description |
|---|---|---|
| **Functional Requirements (FRs)** | **210** | Across all test levels: Unit, Integration, API, Browser, Desktop, Mobile |
| **Constraint Requirements (CRs)** | **3** | Research-environment constraints retained as negative/constraint tests |
| **Non-Functional Requirements (NFRs)** | **27** | Performance, security, reliability, data integrity, precision |
| **Canonical Gate Identifiers** | **20** | `DG-01`…`DG-07`, `IG-01`…`IG-07`, `AG-01`…`AG-06`; see `AD-19` |

### Financial Precision Tests
- **decimal(19,4) round-trip validation**: Assert that values stored as decimal(19,4) round-trip exactly through SQLite ↔ PostgreSQL, with no precision loss.
- **Midpoint rounding invariants**: Assert the specified rounding mode at the defined calculation boundary; posted amounts and ledger invariants use exact equality at canonical precision (`AD-18`).
- **Analytics tolerance**: Any tolerance applies only to explicitly defined, non-posted analytics; it is never used to pass a posted financial result.

### Overflow Tests
- **Boundary value analysis for `numeric(19,4)` range**: Test minimum (-99999999999999.9999) and maximum (99999999999999.9999) representable values; assert no arithmetic overflow in C# decimal operations.
- **Maximum value assertions**: Verify that decimal.MaxValue checks are applied before any financial computation that could exceed the `numeric(19,4)` envelope.

### Cross-Provider Consistency

- One conformance suite runs on SQLite and PostgreSQL with identical domain assertions for financial calculations, tax determinations and inventory valuations. Domain code has no provider-specific branches.
- Fixtures use independently derived expected values, not Tally output. Provider differences are asserted only at the persistence boundary.

### Company Isolation, Offline Fencing, Idempotency and Crash Recovery

- **Company isolation:** zero cross-company reads or writes across unit, integration, API, browser, desktop and mobile tests. Resolve scope centrally and verify the application guard plus provider-specific database enforcement (`REQ-PLT-001`, `NFR-DAT-01`, `AD-16`).
- **Offline fencing:** test the durable company-level checkout and epoch fencing (`AD-17`); reject stale writers, surface conflicting edits and never auto-merge financial changes.
- **Idempotency:** submit the same `command_id` twice; verify replay returns the original result without re-execution or duplicate financial effects.
- **Crash recovery:** inject connection closure, mid-transaction failure and process termination. After restart, verify no partial vouchers, orphan rows or state beyond the last committed transaction.


5. **Immutable audit trail is tested by tamper attempt.** Every create/alter/cancel produces exactly one field-level JSON delta; UPDATE/DELETE on the audit store must fail (**NFR-INT-02**, **REQ-PLT-013**).
6. **One transaction per command.** No distributed transactions or sagas for posting (**NFR-DAT-02**).
7. **Company isolation by scoped rows, one database.** Cross-company reads/writes must be rejected at the API layer (**REQ-PLT-001**, **NFR-DAT-01**, assumption A-05).
8. **TDD: Red → Green → Refactor.** No feature code without a failing test first (§10).
9. **Parity claim standard:** functional parity is claimed only where evidence state is `VE` (P3-BASELINE decision D-04). Tests for `VP`/`DC`/`OB` requirements assert Finvia's own specification, not Tally behavioural parity.
10. **Critical outcomes are not traded for a green build.** Property-based tests and fault injection cover defined financial and security scenarios; mutation testing checks assertion sensitivity; business-process acceptance tests exercise complete synthetic-company workflows. No test may be weakened, skipped or removed to achieve a pass (`AD-30`).

---

## 4. Recommended Toolchain (Economical, Open Source)

All tools are open source and compatible with the approved stack. No licensing cost is required for the core pipeline.
## 5. Test Levels and Types

### 5.1 Unit tests — xUnit

**Location:** `tests/Unit/` (one project per module: `Finvia.Tests.Unit.ACC`, `Finvia.Tests.Unit.INV`, etc.)

**Conventions:**
- One test class per domain service/aggregate.
- Traits: `Module=ACC`, `Layer=Unit`, `Req=REQ-ACC-003`, `State=VE`.
- Arrange (seeded fixture) → Act → Assert (decimal exact).
- No database, no HTTP, no UI. Pure C#.

**Coverage:** all domain services for ACC, INV, MFG, ORD, TAX, PAY, PLT, SEC that do not touch persistence or UI.

**Example mapping:**
| Unit test ID | Covers | Evidence state |
|---|---|---|
| `UT-ACC-001` | Chart of accounts group hierarchy roll-up | `REQ-ACC-001` (`VE`) |
| `UT-ACC-003` | Double-entry balance invariant rejects unbalanced voucher | `REQ-ACC-003` (`VE`), `NFR-INT-01` |
| `UT-INV-001` | Stock group/category orthogonal roll-up | `REQ-INV-001` (`VE`) |
| `UT-TAX-010` | CGST+SGST intrastate vs IGST interstate resolution | `REQ-TAX-010`…`015` computation tier (`VE`) |
| `UT-PAY-021` | EPF 12% employee / 3.67%+8.33% employer | `REQ-PAY-021`…`025` (`BL` — fixture asserts spec, parity withheld) |

---

### 5.2 Property-based financial calculation tests — FsCheck

**Purpose:** Financial calculations must hold for arbitrary valid inputs, not just worked examples. FsCheck generates random amounts, quantities, dates, tax rates, and batch sequences and asserts invariants.

**Properties to assert (examples):**

| Property | Input domain | Invariant | Covers |
|---|---|---|---|
| `Prop-DoubleEntry-Balance` | Random voucher line sets | `Σ signed debit ≡ Σ signed credit` at commit boundary | `REQ-ACC-003`, `NFR-INT-01` |
| `Prop-GST-TaxableSplit` | Random rate-exclusive and rate-inclusive amounts | Taxable value + tax = invoice total; CGST/SGST/IGST split correct by place of supply | `REQ-TAX-001`…`009` |
| `Prop-Valuation-ValueConservation` | Random in/out movements with batches | Qty conserved; value = Σ(layer qty × layer rate) per method | `REQ-INV-009` (`VP`, **VAL-15**), `NFR-INV` |
| `Prop-MFG-Balance` | Random BOM consumption/output/scrap | Consumed = produced + scrap + closing | `REQ-MFG-001`…`005` |
| `Prop-PAY-StatutoryFloors` | Random gross slabs | EPF/ESI/PT/TDS never negative; EPF ≤ 12% of gross within wage ceiling | `REQ-PAY-021`…`025` (`BL`) |
| `Prop-TDS-Threshold` | Random payment amounts/parties | TDS deducted only when threshold crossed; Section 194Q vs 206C(1H) omission for FY 2025-26+ | `REQ-TAX-016`…`021` |
| `Prop-Decimal-Rounding` | Random currency amounts | Rounding half-up at presentation never drifts the ledger; `Σ` of rounded line taxes = rounded tax total within stated tolerance | `NFR-DAT` assumption A-07 |

**Counter-example handling:** each FsCheck failure must produce a minimised seed that is added as a permanent regression fixture under `tests/Fixtures/property-regression/`.

**Tooling:** FsCheck.xUnit, FsCheck.Fluent. No Tally involvement.

---

### 5.3 Double-entry accounting invariants

These tests are the most critical in the suite and run on every commit.

| Test ID | Description | Covers |
|---|---|---|
| `DI-ACC-001` | Posting command with `Σ Debits ≠ Σ Credits` is rejected with a stated reason; no partial write | `REQ-ACC-003`, `NFR-INT-01` |
| `DI-ACC-002` | Forced mid-commit failure (kill at each stage) leaves zero orphan voucher lines / half-posted stock movements | `REQ-ACC-003`, `NFR-INT-03` |
| `DI-ACC-003` | Deemed-positive sign convention resolves to the same posted effect under both entry modes | `REQ-ACC-003` (signed amount + `IsDeemedPositive`) |
### 5.5 GST, TDS, TCS and payroll calculation fixtures

Fixtures are YAML/JSON files under `tests/Fixtures/statutory/` containing inputs, effective dates, and hand-computed expected outputs. Each regime is effective-dated and cited to primary sources (GST law, Income-tax Act 1961 / 2025 dual mapping).

**GST (`REQ-TAX-001`…`021`):**
| Fixture | Scenario | Asserts |
|---|---|---|
| `FIX-GST-INTRA-01` | Intrastate sale, rate-exclusive | CGST + SGST = total tax; IGST = 0 |
| `FIX-GST-INTER-01` | Interstate sale | IGST = total tax; CGST/SGST = 0 |
| `FIX-GST-RCM-01` | Reverse charge on specified supply | Recipient self-invoices and accounts tax |
| `FIX-GST-IMS-01` | ITC eligibility by IMS state | `Accepted` → ITC; `Rejected` → no ITC; `Pending` → blocked |
| `FIX-GST-COMP-01` | Composition dealer (prior to Regular transition) | Composition rate; no ITC (historical GAP-W4-01 context) |

**TDS (`REQ-TAX-016`…`021`):**
| Fixture | Scenario | Asserts |
|---|---|---|
| `FIX-TDS-192-01` | Salary TDS u/s 192 with slab | Correct TDS on salary |
| `FIX-TDS-194C-01` | Contractor payment below/above threshold | Threshold gating |
| `FIX-TDS-194J-01` | Professional fees | TDS rate |
| `FIX-TDS-194Q-01` | Purchase of goods > threshold | Section 194Q applies |
| `FIX-TDS-206C1H-OMITTED` | FY 2025-26+ purchase | 206C(1H) TCS **not** applied (omitted; reliance on 194Q) |

**TCS (`REQ-TAX-022`…`025` scope for returns):**
| Fixture | Scenario | Asserts |
|---|---|---|
| `FIX-TCS-206C1-01` | TCS u/s 206C(1) | Rate and threshold |
| `FIX-TCS-206C1F-01` | TCS u/s 206C(1F) | Motor sale |

**Payroll (`REQ-PAY-001`…`029`, chain gated by G3):**
| Fixture | Scenario | Asserts |
|---|---|---|
| `FIX-PAY-EPF-01` | Employee + employer EPF (12% / 3.67%+8.33%) within wage ceiling | Amounts match hand computation |
| `FIX-PAY-ESI-01` | ESI (0.75% / 3.25%) | Amounts match hand computation |
| `FIX-PAY-PT-01` | Professional tax state slab (e.g. Gujarat) | Slab applied |
| `FIX-PAY-TDS-192-01` | Salary TDS u/s 192 on auto-fill | Integrated payroll TDS |
| `FIX-PAY-AUTOFILL-01` | `Payroll Auto Fill` full run | Reproducible from inputs; every statutory amount matches fixture |
| `FIX-PAY-24Q-01` | Form 24Q quarterly return structure | Return-level shape (G2 mapping-dependent; return claims only) |
### 5.6 Integration tests — SQLite and PostgreSQL

**Stance (NFR-DAT-01):** identical domain semantics on SQLite (single-user/offline) and PostgreSQL (multi-user), including decimal arithmetic, transaction isolation, concurrency. One conformance suite runs on **both** providers; no provider-specific branch in domain code.

**Test harness:**
- `WebApplicationFactory` + EF Core with in-memory SQLite for fast tests.
- `Testcontainers` PostgreSQL container per test class/session for the multi-user suite.
- `Respawn` to reset state between tests.

| Test ID | Description | Provider | Covers |
|---|---|---|---|
| `INT-DAT-001` | Full posting cycle commits atomically; TB/BS/P&L agree | SQLite + PostgreSQL | `REQ-ACC-003`, `NFR-DAT-01`, `NFR-INT-01` |
| `INT-DAT-002` | Concurrent postings from two sessions serialise; no lost updates | PostgreSQL (serialisable isolation) | `NFR-DAT-02`, `NFR-INT-01` |
| `INT-DAT-003` | Decimal arithmetic identical on both providers for the same voucher set | SQLite + PostgreSQL | `NFR-DAT-01`, assumption A-07 |
| `INT-DAT-004` | Migration runs on a seeded pre-migration fixture without data loss | SQLite + PostgreSQL | `NFR-DAT-04` |
| `INT-DAT-005` | Referential integrity: referenced master cannot be deleted, only deactivated | SQLite + PostgreSQL | `NFR-INT-04`, `REQ-ACC-004` |

---

### 5.7 API tests (ASP.NET Core)

**Harness:** `WebApplicationFactory` in-process TestServer; JSON over HTTP; company-scoped bearer/token policy; idempotency keys on writes.

| Test ID | Description | Covers |
|---|---|---|
| `API-ACC-001` | POST voucher → 201 with balanced lines; unbalanced → 400 with reason | `REQ-ACC-003`, `REQ-IOX-001` |
| `API-SEC-001` | Call without valid policy token → 401/403 on every endpoint | `NFR-SEC-02`, `REQ-PLT-001` |
### 5.8 React browser tests — Playwright

**Target:** React + TypeScript web frontend (and the WebView2-hosted React within the WPF shell where shareable). Runs in CI headless Chromium/WebKit/Firefox.

| Test ID | Description | Covers |
|---|---|---|
| `WEB-UIK-001` | Full command registry reachable by keyboard only (`Ctrl+A`, `Ctrl+Q`, `Esc`, `Alt+G`, `F1`–`F12`) | `REQ-UIK-001`…`007`, `NFR-UI-01` |
| `WEB-UIK-002` | Shortcut parity identical across desktop/web/mobile for shared commands | `REQ-UIK-007` |
| `WEB-ACC-001` | Voucher entry flow: create sales voucher, post, appear in Day Book | `REQ-ACC-005`, `REQ-RPT` |
| `WEB-RPT-001` | Drill-down: parent = Σ children at every level (Balance Sheet, P&L, Stock Summary) | `REQ-RPT-001` (`BL`, **VAL-16**, **G4**) |
| `WEB-TAX-001` | GST return preview (GSTR-1/3B) renders with correct figures from seeded company | `REQ-TAX-010`…`015` return tier (G2-dependent) |
| `WEB-PLT-001` | Company selector isolates data; switching companies shows only that company's data | `REQ-PLT-001` |
| `WEB-SEC-001` | Session locks after configured inactivity on all clients | `NFR-SEC-02` |

**Keyboard-first:** every flow must be completable without a mouse; assertions check focus management and keyboard state.

---

### 5.9 WPF desktop tests — FlaUI

**Target:** WPF + WebView2 Windows desktop shell. FlaUI drives native WPF elements plus WebView2 content via UI Automation.

| Test ID | Description | Covers |
### 5.10 Mobile tests — Maestro

**Target:** React Native / Expo mobile app (outstandings and approvals, W8). Maestro YAML flows run on emulators/simulators; no paid device cloud.

| Test ID | Description | Covers |
|---|---|---|
| `MOB-001` | Login with company-scoped credentials; see only that company's outstandings | `REQ-PLT-001`, `API`/`MOB` module-done |
| `MOB-002` | Approve/reject a voucher from mobile; figure agrees with desktop report | `REQ-IOX-009` consistency, `API`/`MOB` |
| `MOB-003` | Offline queue: action taken offline syncs on reconnect without duplication | `REQ-PLT` offline sync, idempotency |
| `MOB-004` | Session inactivity lock on mobile | `NFR-SEC-02` |

---

### 5.11 Offline synchronisation and conflict tests

**Scenario:** SQLite offline client (single-user) → PostgreSQL server (multi-user) sync on reconnect.

| Test ID | Description | Covers |
|---|---|---|
### 5.12 Backup, restore, crash recovery and data integrity

**Stance (REQ-DMG-001…004, NFR-DAT-03):** backup/restore is a backlog capability (`FRV-U-04`…`U-07`, `RSR` — no research exists), so tests assert Finvia's own specification, not Tally parity.

| Test ID | Description | Covers |
|---|---|---|
| `DMG-001` | Full backup produces artifact + manifest; restore round-trips to an identical checksum | `REQ-DMG-001`, `REQ-DMG-002`, `NFR-DAT-03` |
| `DMG-002` | Corrupted backup artifact (flipped bytes) is refused without data loss | `REQ-DMG-002`, `NFR-DAT-03` |
| `DMG-003` | Partial restore (single company) restores only that company's scoped rows; referential integrity intact | `REQ-DMG-003` split company |
| `DMG-004` | Repair refuses to silently rewrite history (audit trail breach) | `REQ-DMG-004`, `NFR-INT-02` |
| `CRASH-001` | Process kill mid-commit → on restart, no orphan voucher/half-posted stock; ledger either fully committed or fully rolled back | `NFR-INT-03`, `REQ-ACC-003` |
| `CRASH-002` | Power-loss simulation at each crash point; audit trail intact and append-only | `NFR-INT-02`, `NFR-INT-03` |
| `CRASH-003` | BRS reconciliation state survives save/exit/restart (modelled as separate aggregate, never writes GL) | `REQ-BNK-010` (`BL`, **VAL-03**, **G6**) |

---

### 5.13 Security and company isolation

| Test ID | Description | Covers |
|---|---|---|
| `SEC-001` | Every command is decorated with the same policy object; no command reachable without a policy check (assert by reflection over command registry) | `NFR-SEC-02`, `REQ-PLT-001` |
| `SEC-002` | Row-level tenancy: queries automatically scope by `CompanyId`; cross-company access rejected at API and DB layers | `REQ-PLT-001`, assumption A-05 |
### 5.14 Performance and regression testing

**Micro-performance (BenchmarkDotNet):**
- Valuation engine throughput per method (`REQ-INV-009`, **VAL-15**)
- Double-entry invariant check cost at commit (`NFR-INT-01`)
- GST/TDS/TCS/payroll computation per voucher/run (`REQ-TAX`, `REQ-PAY`)

**Load/soak (k6):**
- API: concurrent posting sessions; target < N ms per voucher, zero unbalanced commits under load (`NFR-PRF`, `NFR-INT-01`)
- Read reports: drill-down hierarchy query performance (`REQ-RPT-001`, **VAL-16**)

**Targets:** `NFR-PRF` targets are proposals, not parity figures; ratified by **VAL-18** (no Tally needed).

**Regression:**
- Every merged PR reruns the full xUnit + integration + API suite.
## 6. Traceability — Mapping Test Cases to REQ / VAL / G / NFR

### 6.1 Requirement → test mapping (selected)

| REQ | Requirement (summary) | State | Test IDs | Phase |
|---|---|---|---|---|
| `REQ-ACC-001` | Chart of accounts, group hierarchy | `VE` | `UT-ACC-001`, `WEB-ACC-001` | 3.2 |
| `REQ-ACC-003` | Double-entry balanced, atomic commit | `VE` | `UT-ACC-003`, `DI-ACC-001`…`005`, `INT-DAT-001` | 3.1 |
| `REQ-INV-001`…`008` | Stock groups, units, godowns, batches | `VE` | `UT-INV-*`, `IV-INV-*` | 3.2 |
| `REQ-INV-009` | Valuation engine (14 methods) | `VP` | `IV-INV-001`…`014` (**VAL-15**, **G4**) | 3.2 |
| `REQ-MFG-001`…`005` | Manufacturing, BOM, job work | — | `IV-MFG-*` | 3.2 |
| `REQ-TAX-001`…`009` | GST computation (CGST/SGST/IGST/RCM) | `VE` | `UT-TAX-*`, `FIX-GST-*` | 3.3 |
| `REQ-TAX-010`…`015` | Return generators (GSTR-1/3B, 26Q, 27EQ) | `VE` computation; return-level G2 | `WEB-TAX-001`, `API-IOX-*` (**VAL-02**, **G2**) | 3.3 |
| `REQ-TAX-016`…`021` | TDS sections 192/194C/194J/194Q; threshold | `DC`/`RS` | `FIX-TDS-*` | 3.3 |
| `REQ-TAX-022`…`025` | TCS 206C(1)/206C(1F); 206C(1H) omitted FY 2025-26+ | `DC`/`RS` | `FIX-TCS-*` | 3.3 |
| `REQ-TAX-019` | 206C(1H) omission + 1961→2025 Act dual mapping | `DC` | `FIX-TDS-206C1H-OMITTED` (**VAL-17**, **G5**) | 3.3 |
| `REQ-PAY-001`/`002` | Payroll enablement + statutory gate | `CF` | Setup fixture only; **VAL-10**, **G3** | 3.5 |
| `REQ-PAY-009`/`012` | Salary structure; auto-fill | `DC`/`OB*` | `FIX-PAY-AUTOFILL-01` (**VAL-09**, **G3**) | 3.5 |
| `REQ-PAY-021`…`025` | Statutory computation + returns | `BL` | `FIX-PAY-EPF/ESI/PT/TDS-*` (**VAL-09**, **G3**) | 3.5 |
| `REQ-BNK-003`/`008`/`010`/`011`/`014` | BRS persistence, cheques, deposit slips | `BL`/`OB` | `CRASH-003`, `INT-DAT-*` (**VAL-03**…`06`, **G6**) | 3.4 |
| `REQ-IOX-009` | Export fidelity (JSON/Excel/PDF digests) | — | `API-IOX-002`, digest tests (**VAL-08**, **G1**) | 3.7 |
| `REQ-PLT-001` | Company isolation by scoped rows | — | `SEC-*`, `API-SEC-*`, `DI-AUDIT-*` | 3.1 |
| `REQ-PLT-013` | Immutable audit trail (non-disableable) | — | `DI-AUDIT-*`, `SEC-006` | 3.1 |
| `REQ-RPT-001` | Drill contract: parent = Σ children | `BL` | `WEB-RPT-001` (**VAL-16**, **G4**) | 3.6 |
| `REQ-DMG-001`…`004` | Backup/restore/split/repair | `RSR` (backlog) | `DMG-*` | 3.x backlog |
| `REQ-UIK-001`…`007` | Keyboard navigation / shortcut parity | `VE`/`VP`/`OB` | `WEB-UIK-*`, `WPF-UIK-*` | 3.6 |
| `REQ-SEC-003` | Vault password encryption | — | `WPF-SEC-001`, `SEC-003` (**VAL-07**) | 3.1 |
### 6.2 Validation (VAL) mapping — which tests close which VAL

| VAL | Question to close | Needs Tally? | Blocks | Finvia tests that prepare for it | Tally reference task |
|---|---|---|---|---|---|
| `VAL-01` | Re-run six W4 regression checkpoints with numerical assertions | **Yes** | W4 evidence confidence | Property + API regression harness ready | Operate Tally; compare to W4 screenshots |
| `VAL-02` | Regenerate GSTR-1/3B after Regular vouchers; re-capture mappings | **Yes** | `REQ-TAX-010`…`015` return-level; G2 | GST computation tests (`VE` tier) | Operate Tally; capture mappings |
| `VAL-03` | BRS state persists save → exit → restart | **Yes** | `REQ-BNK-010`; G6 | `CRASH-003` (by construction) | Operate Tally |
| `VAL-04` | Pre-books unpresented cheque in opening BRS | **Yes** | `REQ-BNK-011` | BRS aggregate model | Operate Tally |
| `VAL-05` | Cheque deposit slip + cash deposit slip | **Yes** | `REQ-BNK-014`/`015` | — | Operate Tally |
| `VAL-06` | Post-dated cheque; no ledger impact | **Yes** | `REQ-BNK-008` | — | Operate Tally |
| `VAL-07` | Vault password encryption + loss of access | **Yes** | `REQ-SEC-003`; `NFR-SEC-01` | `SEC-003`, `WPF-SEC-001` | Operate Tally |
| `VAL-08` | Export JSON/Excel/PDF; record digests | **Yes** | `REQ-IOX-009`; G1 | `API-IOX-002` digest tests | Operate Tally |
| `VAL-09` | Salary structure; auto-fill; PF/ESI/PT | **Yes** | `REQ-PAY-009`/`012`/`021`–`025`; G3 | Payroll fixture tests (`BL`) | Operate Tally on licensed date |
| `VAL-10` | Payroll enablement persists across restart | **Yes** (CF, OA-01) | `REQ-PAY-001`/`002`; G3 | Enablement fixture setup | Operate Tally; restart-and-verify |
| `VAL-11` | Ratify W6 merge / corrected register | No | Traceability hygiene | Traceability CI script | Documentary only |
| `VAL-12` | Research 40 Part B capabilities | Partly | 40 `RSR` requirements | Backlog test skeletons | Documentary / partly Tally |
| `VAL-13` | Republish coverage table; retire 138/148 | No | Reporting accuracy | — | Documentary |
| `VAL-14` | Repoint H to W3 report; add CHECKPOINT.md | No | Record integrity | — | Documentary |
| `VAL-15` | Independent expected values per valuation method | **No** | `REQ-INV-009`; G4 | `IV-INV-001`…`014` | Not needed (first-principles) |
| `VAL-16` | Drill contract spec; prove on fixture | **No** | `REQ-RPT-001`; G4 | `WEB-RPT-001` | Not needed (first-principles) |
| `VAL-17` | Legal review of 206C(1H) omission + 1961→2025 mapping | **No** | `REQ-TAX-019`; G5 | `FIX-TDS-206C1H-OMITTED` | Not needed (legal review) |
| `VAL-18` | Ratify performance targets | **No** | Release acceptance | BenchmarkDotNet + k6 baselines | Not needed |

**Rule:** `VAL-01`…`VAL-10` and `VAL-07` require Tally access and are **pending reference verification**, not Finvia acceptance. `VAL-11`…`VAL-18` close without Tally and are Finvia-owned.

### 6.3 Build gate mapping

| Gate | Exit condition | Test evidence required | Phase blocked until exit |
|---|---|---|---|
| `G1` Export fidelity | Export artifact round-trips, or format specified + validated | `API-IOX-002`, digest tests | `REQ-IOX-009` |
| `G2` Return mappings | `VAL-02` closed, or GSTN-schema mappings asserted per table | GST computation tests; return-level claims withheld | `REQ-TAX-010`…`015` return-level |
| `G3` Payroll statutory | `VAL-09` + `VAL-10`; computed run reconciles to hand fixtures | Payroll fixture tests (`BL`) | `REQ-PAY-009`, `012`, `021`–`025` |
## 7. Classification: Independent Finvia Acceptance vs Pending Tally Reference Verification

This distinction is central to the strategy. TallyPrime is preserved at `C:\tallynew\tally.exe` with test company `100002`, but all automation is disabled (`STOP` sentinel active) and no Tally access is authorised before Phase 3.2 (P3-BASELINE assumption A-04).

### 7.1 Independent Finvia acceptance tests (run in CI, no Tally)

All of the following are Finvia's own acceptance criteria and execute without TallyPrime, Tally data, or desktop automation:

- **xUnit unit tests** — all modules
- **FsCheck property-based tests** — financial invariants
- **Double-entry invariant tests** — `DI-*` (fault injection, concurrency)
- **Inventory & manufacturing tests** — `IV-*` (independently derived fixtures)
- **GST/TDS/TCS/payroll fixture tests** — `FIX-*` (hand-computed, primary-source cited)
- **SQLite + PostgreSQL integration tests** — `INT-*` (NFR-DAT-01 dual provider)
- **API tests** — `API-*` (TestServer)
- **Playwright browser tests** — `WEB-*` (headless)
- **FlaUI desktop tests** — `WPF-*` (Windows agent; not headless CI, but no Tally)
- **Maestro mobile tests** — `MOB-*` (emulators/simulators)
- **Offline sync & conflict tests** — `SYNC-*`
- **Backup/restore/crash-recovery tests** — `DMG-*`, `CRASH-*`
- **Security & company-isolation tests** — `SEC-*`
- **Performance & regression tests** — BenchmarkDotNet, k6

These tests assert Finvia's specification. Where evidence state is `VE`, they may support a parity claim; where `VP`/`DC`/`OB`/`RS`/`CF`/`DG`/`BL`/`RSR`, they assert Finvia's own behaviour with the parity claim **explicitly withheld** (decision D-04).

### 7.2 Pending Tally reference verification (blocked until Tally access authorised)

The following are **not** Finvia acceptance tests. They are reference-validation tasks that require operating TallyPrime against the preserved test company `100002`. Until authorised, they remain pending and are reported separately from Finvia acceptance results:

| VAL | Tally reference task | Dependent REQs / gate | Status |
|---|---|---|---|
| `VAL-01` | Re-run six W4 regression checkpoints with numerical assertions (vs screenshots) | W4 evidence confidence | **Pending — needs Tally** |
| `VAL-02` | Regenerate GSTR-1/3B after Regular vouchers; re-capture mappings | `REQ-TAX-010`…`015` return-level; G2 | **Pending — needs Tally** |
| `VAL-03` | BRS persistence: save → exit → restart | `REQ-BNK-010`; G6 | **Pending — needs Tally** |
| `VAL-04` | Pre-books unpresented cheque in opening BRS | `REQ-BNK-011` | **Pending — needs Tally** |
## 8. Module "Done" Criteria and Test Evidence

Per P3-BASELINE §8.5, a module is done only when its criterion is demonstrated by tests:

| Module | Criterion | Test evidence |
|---|---|---|
| `PLT` | Company isolation, period lock, immutable audit event per mutation, F11 state survives restart | `SEC-*`, `API-SEC-*`, `DI-AUDIT-*`, FlaUI restart test |
| `SEC` | Access control on every command; vault encryption passes no-password-open | `SEC-*`, `WPF-SEC-001` |
| `ACC` | Double-entry invariant under fault injection; TB/BS/P&L agree for seeded company | `DI-*`, `INT-DAT-001` |
| `INV` | Quantity and value conserved; each valuation method matches independent expected value | `IV-INV-*` (**VAL-15**, **G4**) |
| `MFG` | Consumed = produced + scrap + closing | `IV-MFG-*` |
| `ORD` | Ordered = delivered + outstanding + closed | `IV-ORD-*` |
| `TAX` | Every rate/threshold effective-dated and cited; computed tax matches hand calculation per regime | `FIX-TDS/TCS/GST-*` (**VAL-17**, **G5** for `REQ-TAX-019**) |
| `BNK` | Reconciliation state survives restart; BRS arithmetic asserted; no BRS code path writes ledger balance | `CRASH-003`, `SYNC-*` (**VAL-03**…`06`, **G6**) |
| `PAY` | Payroll run reproducible; every statutory amount matches hand-computed fixture | `FIX-PAY-*` (**VAL-09**/`10`, **G3**) |
| `RPT` | Parent = Σ children at every drill level | `WEB-RPT-001` (**VAL-16**, **G4**) |
| `IOX` | Import idempotent and atomic; export byte-stable | `API-IOX-*`, digest tests (**VAL-08**, **G1**) |
| `DMG` | Backup/restore round-trips to identical checksum; corrupt artifact refused | `DMG-*` |
| `DOC` | Every template feature independently switchable; renders correctly | API + Playwright render tests |
| `UIK` | Shortcut parity + keyboard-only reachability for full command registry | `WEB-UIK-*`, `WPF-UIK-*` |
| `API`/`MOB` | Every write company-scoped, authorised, idempotent; mobile figures agree with desktop | `API-*`, `MOB-*` |

## 9. CI/CD Test Execution

### 9.1 Pipeline stages (isolated hosted CI)

```
1. Lint & build            dotnet build -c Release
2. Unit + property         dotnet test tests/Unit --filter "Layer=Unit"
3. Integration (SQLite)    dotnet test tests/Integration --filter "Provider=SQLite"
4. Integration (PostgreSQL) Testcontainers PostgreSQL → dotnet test --filter "Provider=PostgreSQL"
5. API                     dotnet test tests/API
6. Performance (micro)     BenchmarkDotNet CI runs; fail on regression > threshold
7. Load (k6)               k6 run against TestServer/API (staging-like)
8. Coverage                coverlet + reportgenerator; apply roadmap §7.3 per-area floors and the reviewed M1 scope in `M1-ACCEPTANCE.md`
9. Results                 trx upload; summary comment
```

**UI lane (separate, manually triggered or Windows agent):**
```
10. Playwright (headless Chromium/WebKit/Firefox)  npx playwright test
11. FlaUI (WPF, Windows agent)                      dotnet test tests/WPF
12. Maestro (mobile emulators/simulators)            maestro test
```

**Tally reference lane (manual, only when Tally access authorised):**
```
13. VAL-01…VAL-10 reference verification            reported separately
```

Hosted CI runs in isolated environments. The owner's main PC is never a self-hosted runner; specialized Windows PostgreSQL recovery requires a dedicated isolated environment. Local verification and hosted workflow evidence are separate evidence classes. No paid service is used without explicit owner approval (`AD-32`).

Each critical financial calculation engine requires at least 95% line coverage separately, every documented worked example and verification of every defined critical financial and security scenario. This does not change the reviewed M1 coverage denominators or thresholds. Property-based testing, fault injection, mutation testing, business-process acceptance testing and requirement traceability are required; no test is weakened or skipped to meet a threshold (`AD-30`).

Performance workloads progress at 10,000, 100,000 and 1,000,000 vouchers. Before enforcing performance acceptance, record owner-approved reference hardware, representative workloads and measurable budgets, including concurrency and measurement conditions. Existing `NFR-PRF` values remain proposals until ratified.

### 9.2 Parallelism and isolation
- Integration tests use distinct databases/schemas per test class; Testcontainers gives a disposable PostgreSQL per run.
- Playwright tests run in parallel shards across browsers.
- FlaUI tests are single-threaded per Windows agent (UI Automation constraint).
- Maestro flows run per emulator instance.

### 9.3 Failure handling
- Any failure in stages 1–9 blocks merge; stage 10–12 failures block release candidate promotion.
- Flaky tests: quarantined after 2 non-consecutive failures; removed or fixed within 5 days; no `Retry` on financial-invariant tests.
## 10. Test-Driven Development (TDD) Workflow

Every feature follows Red → Green → Refactor:

1. **Red:** Write a failing xUnit/FsCheck test (or Playwright/FlaUI/Maestro flow for UI) mapped to a `REQ` identifier. The test compiles but fails because the feature does not exist.
2. **Green:** Write the minimum domain/API/UI code to make the test pass. Use `decimal` for money; enforce `Σ Debits ≡ Σ Credits` at commit; write one audit-trail event per mutation.
3. **Refactor:** Improve design without changing behaviour; re-run the full module suite + property tests + integration conformance on both SQLite and PostgreSQL.
4. **Commit:** Only when the test passes, the trait `Req=<REQ-ID>` is attached, and the evidence state of the requirement is recorded in the test file header (never upgraded silently — P3-BASELINE §10.4 X4 / risk R-09).

**Test-first ordering by phase:**
- Phase 3.1: `REQ-ACC-003`, `NFR-INT-01`…`03`, `REQ-PLT-001`, `REQ-PLT-013`, `NFR-SEC-01`…`03` tests first.
- Phase 3.2: `REQ-INV`, `REQ-MFG`, `REQ-ORD`, remaining `REQ-ACC` tests first.
- Phase 3.3: `REQ-TAX` computation tests first; return-level (`REQ-TAX-010`…`015`) only after G2.
- Phase 3.5: Payroll chain `REQ-PAY-001` → `009` → `012` → `021`–`025` strictly gated by G3 (no design downstream of a `BL` node before its `VAL` closes).

## 11. Test Data and Fixtures

- **Seeded company:** a standard Finvia test company (28 standard groups, five ledgers, opening stock, transactions) committed under `tests/Fixtures/companies/`. Used by ACC/INV/RPT tests.
## 12. Risks and Mitigations

| Risk | Impact | Mitigation |
|---|---|---|
| Payroll statutory amounts never observed (GAP-W6-02) | High | `BL` tests assert hand-computed fixtures; G3 blocks design until `VAL-09`/`VAL-10`; primary sources only |
| Valuation engine inherits unexamined Tally semantics | High | `VP` not `VE`; `VAL-15` independent fixtures; divergence documented as decisions |
| BRS persistence unverified / contradicted | Medium | Modelled as separate aggregate by construction; `CRASH-003`; G6; `VAL-03`…`06` pending |
| Drill-down not verified (W7 `VF~` overstated) | High | `REQ-RPT-001` `BL`; `VAL-16` fixture proof; G4 |
| Tally access not restored before Phase 3.2 | High | Decision D-01 option (b): close Tally-dependent gates by first-principles specification with parity claim withheld |
| Evidence state silently upgraded downstream | High | Every test carries `Req=` + `State=` traits; CI traceability check rejects upgrades |
| Stack drift (microservices, per-tenant DB) | High | `NFR-DAT-02` one transaction per command; one database, scoped rows; CI enforces |

## 13. Compliance Statement (this document)

- Documents modified: **none**. `PROJECT-HANDOVER.md`, `FEATURE-REGISTRY.md`, `REGISTRY-REVIEW.md`, `01-REQUIREMENTS-BASELINE.md`, and all Phase 1/2 artifacts remain unchanged.
- TallyPrime launched: **no**. Desktop automation started: **no** (`STOP` sentinel untouched). Application code written: **no**. Database designed/implemented: **no**.
## Appendix A — Test Naming and Trait Conventions

**File naming:** `<Layer>-<Module>-<NNN>.cs` (e.g. `UT-ACC-003.cs`, `INT-DAT-001.cs`, `WEB-UIK-001.cs`).

**xUnit traits (applied to every test):**
- `Layer` = Unit | Property | Integration | API | UI
- `Module` = ACC | INV | MFG | ORD | TAX | BNK | PAY | RPT | IOX | DMG | PLT | SEC | DOC | UIK | API | MOB
- `Req` = REQ-... identifier(s)
- `State` = VE | VP | VI | OB | DC | RS | CF | DG | BL | RSR
- `Gate` = G1…G6 (when applicable)
- `Val` = VAL-01…VAL-18 (when applicable)

**Trait assertion (CI):** every `M`-priority REQ must be referenced by at least one test trait; every test must carry a valid `Req` trait referencing a real REQ identifier; no test may claim `State=VE` unless the source requirement is `VE`.

**Provider dual-run:** integration conformance suite executes identically under `Provider=SQLite` and `Provider=PostgreSQL` (NFR-DAT-01).

---

*End of `FINVIA-PHASE3-TESTING-STRATEGY-v1.0`. This document is a draft pending owner approval; it supersedes no frozen artifact and modifies no existing document.*
- Technology stack: unchanged (P3-BASELINE §11).
- No package installations performed as part of this document.

---
- **Statutory fixtures:** `tests/Fixtures/statutory/` — GST, TDS, TCS, payroll inputs + hand-computed expected values, effective-dated, cited to primary sources.
- **Property-regression seeds:** minimised FsCheck counter-examples retained permanently under `tests/Fixtures/property-regression/`.
- **API digests:** request/response digests under `tests/Fixtures/api/` for byte-stable export regression (`REQ-IOX-009`).
- **No Tally data** is imported into the test suite; the preserved backup `docs/phase2-research/backups/100002_post_W5_closure.zip` is reference material only and is never restored by automated tests.

---
- Performance regression: BenchmarkDotNet comparison against `main` baseline; >5% regression on calculation engines fails the pipeline.

### 9.4 Artifacts
- `test-results/*.trx` (xUnit)
- `coverage/*.html` (ReportGenerator)
- `playwright-report/` and screenshots on failure
- `maestro/` output
- `benchmarks/` (BenchmarkDotNet)
- Fixture digests under `tests/Fixtures/api/` for export-fidelity regression

---
| `VAL-05` | Cheque deposit slip + cash deposit slip | `REQ-BNK-014`/`015` | **Pending — needs Tally** |
| `VAL-06` | Post-dated cheque; confirm no ledger impact | `REQ-BNK-008` | **Pending — needs Tally** |
| `VAL-07` | Vault password on disposable company; encryption + loss of access | `REQ-SEC-003`; `NFR-SEC-01` | **Pending — needs Tally** |
| `VAL-08` | Export JSON/Excel/PDF to disk; record digests | `REQ-IOX-009`; G1 | **Pending — needs Tally** |
| `VAL-09` | Salary structure; auto-fill; PF/ESI/PT on licensed date | `REQ-PAY-009`/`012`/`021`–`025`; G3 | **Pending — needs Tally** |
| `VAL-10` | Payroll enablement persists across restart (CF; OA-01) | `REQ-PAY-001`/`002`; G3 | **Pending — needs Tally** |

**Reporting rule:** CI results show "Finvia acceptance: PASS/FAIL" and "Tally reference verification: BLOCKED (pending Tally access)" as separate lines. A Tally reference result is never merged into Finvia acceptance status.

---
| `G4` Valuation & drill | `VAL-15` + `VAL-16` closed | `IV-INV-*`, `WEB-RPT-001` | `REQ-INV-009`, `REQ-RPT-001` |
| `G5` Statutory legal | `VAL-17` closed with primary citations | `FIX-TDS-206C1H-OMITTED` | `REQ-TAX-019` |
| `G6` BRS persistence & instruments | `VAL-03`…`VAL-06` closed, or first-principles semantics authorised | `CRASH-003`, BRS aggregate tests | `REQ-BNK-003`/`008`/`010`/`011`/`014` |

---

*(Full matrix: one row per REQ in `tests/traceability/REQ-TRACEABILITY.md`, auto-checked by a CI script that asserts every `M`-priority REQ has at least one linked test.)*

---
- UI regression: Playwright + FlaUI smoke paths on release candidates.
- Property-based regression seeds retained permanently (`tests/Fixtures/property-regression/`).
- Baselines compared against previous release; any drift in calculation output fails the build unless accompanied by an approved decision record.

---
| `SEC-003` | Master-password encryption: encrypted company file has zero readable domain content; open without password fails | `REQ-SEC-003`, `NFR-SEC-01` (**BL**, **VAL-07**) |
| `SEC-004` | Secret scan: zero secret-pattern hits in logs, exports, error messages, client assets | `NFR-SEC-03` |
| `SEC-005` | Session inactivity lock honoured on desktop, web, API, mobile | `NFR-SEC-02` |
| `SEC-006` | Audit trail cannot be disabled; attempted bypass rejected | `REQ-PLT-013`, `NFR-INT-02`, decision D-05 |

---
| `SYNC-001` | Offline voucher posted in SQLite queues; on reconnect uploads atomically to PostgreSQL | `REQ-PLT`, `NFR-DAT-01` |
| `SYNC-002` | Same voucher edited offline and on server → conflict detected; last-writer-wins or merge per policy; no data loss | `REQ-PLT`, `REQ-DMG-005` sync |
| `SYNC-003` | Sync interruption mid-batch resumes cleanly; no partial state | `NFR-INT-03` |
| `SYNC-004` | Client clock skew handled; effective-dated tax rates apply by transaction date, not sync date | `REQ-TAX` effective-dating |

**Determinism:** conflict tests run with seeded timestamps and deterministic conflict resolution, no Tally involvement.

---
|---|---|---|
| `WPF-UIK-001` | Tally shortcuts (`Ctrl+A`, `Ctrl+Q`, `Esc`, `Alt+G`, `F1`–`F12`) fire the same commands as web | `REQ-UIK-001`…`007` |
| `WPF-ACC-001` | End-to-end voucher entry via keyboard: Sales → post → Day Book | `REQ-ACC-005` |
| `WPF-SEC-001` | Vault password entry; no-password-open test (encrypted company refuses open without password) | `REQ-SEC-003`, `NFR-SEC-01` (**BL**, **VAL-07**) |
| `WPF-PLT-001` | F11/F12 company-feature settings persist across restart | `REQ-PLT-001`, OA-01 context |

> **Constraint:** FlaUI tests require a Windows desktop session and are **not** part of the headless CI gate; they run on a dedicated Windows agent or manually triggered validation lane. No desktop automation is started now (STOP sentinel respected).

---
| `API-SEC-002` | Company A cannot read/write Company B rows (row-level tenancy) | `REQ-PLT-001`, assumption A-05 |
| `API-SEC-003` | No secret/token/password in response bodies, headers, or error messages | `NFR-SEC-03` |
| `API-IOX-001` | Import is idempotent (same envelope twice → one effect) and atomic | `REQ-IOX-001`…`004` |
| `API-IOX-002` | XML-over-HTTP envelope on port 9000 (Tally-compatible import) round-trips | `REQ-IOX-005`…`008` |
| `API-MOB-001` | Mobile outstandings/approvals figures agree with desktop report for the same company | `API`/`MOB` module-done criterion |

**Traffic recording:** request/response digests stored under `tests/Fixtures/api/` for byte-stable regression comparison (export fidelity, **REQ-IOX-009**, gate G1).

---

**Rules:**
- Payroll statutory tests (`REQ-PAY-009`, `012`, `021`–`025`) are `BL` and assert Finvia's specification against hand-computed fixtures; parity with Tally is **withheld** until `VAL-09`/`VAL-10` close (gate G3). OA-01 records payroll was enabled manually; persistence is not asserted as verified.
- TAX return-level claims (`REQ-TAX-010`…`015`) depend on **VAL-02** / gate G2; computation tier proceeds as `VE`.
- `REQ-TAX-019` (206C(1H) omission / 1961→2025 Act mapping) depends on **VAL-17** / gate G5 (independent legal review).

---
| `DI-ACC-004` | TB/BS/P&L agree for a seeded company after a full voucher cycle | `REQ-ACC-001`…`009`, module-done criterion `ACC` |
| `DI-ACC-005` | Concurrent conflicting postings on the same ledger serialise; no lost updates under load | `NFR-INT-01`, `NFR-DAT-02` |
| `DI-AUDIT-001` | Attempted `UPDATE`/`DELETE` on `audit_trail_events` fails (append-only); every mutation writes exactly one field-level delta before visibility | `NFR-INT-02`, `REQ-PLT-013` |
| `DI-AUDIT-002` | Tamper attempt (direct SQL edit of audit row) is detected on next checksum validation | `NFR-INT-02` |

**Fault-injection harness:** a small in-process harness closes the DbConnection, throws mid-transaction, and kills the process at each pipeline stage; assertions run on restart.

---

### 5.4 Inventory valuation and manufacturing calculations

**Stance (P3-BASELINE §7.1, RR R1):** `REQ-INV-009` is `VP`, not `VE`. The 14 method artifacts exist but no independent arithmetic re-derivation exists. Finvia's engine is specified from accounting definitions and proved against *independently derived* fixtures (**VAL-15**, gate **G4**). Tests never claim Tally parity.

| Test ID | Description | Covers |
|---|---|---|
| `IV-INV-001`…`014` | One test per valuation method (Average Cost, FIFO, LIFO, Standard Cost, etc.) against hand-computed expected values; covers backdated transactions, alterations, negative stock, expiry-before-manufacture refusal | `REQ-INV-004`…`015`, `REQ-INV-009` (`VP`, **VAL-15**, **G4**) |
| `IV-INV-015` | Quantity and value conserved over a full movement fixture (receipts, issues, transfers, stock journal) | Module-done criterion `INV` |
| `IV-MFG-001`…`005` | Manufacturing/job-work: BOM explosion, consumption, output, scrap; `Consumed = Produced + Scrap + Closing` | `REQ-MFG-001`…`005`, module-done criterion `MFG` |
| `IV-ORD-001`…`004` | Order lifecycle: `Ordered = Delivered + Outstanding + Closed`, including pre-closure | `REQ-ORD-001`…`005` |

Fixtures live under `tests/Fixtures/inventory/` with independently computed CSV expected values (not copied from Tally screenshots).

---

| Test layer | Tool | License | Why / stack fit |
|---|---|---|---|
| Unit & integration | **xUnit** (.NET) | MIT | .NET native; trait-based test categorisation; CI-friendly |
| Property-based | **FsCheck** | BSD | .NET property-based testing; shrinking counter-examples for financial calculations |
| Assertions | **FluentAssertions** | Apache 2.0 | Readable financial-domain assertions |
| Test data generation | **Bogus** | MIT | Realistic master/voucher/employee fixtures |
| In-memory/offline DB | **SQLite** (`Microsoft.Data.Sqlite`) | MIT/LGPL | Approved offline database; in-memory mode for fast unit/integration |
| Multi-user DB in CI | **Testcontainers** + PostgreSQL | Apache 2.0 / PostgreSQL | Spins a real PostgreSQL per test run; proves `NFR-DAT-01` dual-provider parity |
| DB state reset | **Respawn** | MIT | Fast transaction/schema reset between integration tests |
| API tests | **ASP.NET Core TestServer** / `WebApplicationFactory` | MIT | In-process HTTP; no real host; company-scoped authorisation |
| API contract | **System.Text.Json** + custom snapshot digests | MIT | Byte-stable export assertions |
| React browser | **Playwright** | MIT | Chromium/WebKit/Firefox; React + TypeScript SPA; keyboard navigation |
| WPF desktop | **FlaUI** | MIT | Windows UI automation for WPF + WebView2 shell; shortcut-driven flows |
| Mobile | **Maestro** | Apache 2.0 | React Native / Expo; YAML-driven mobile flows; no paid device cloud required |
| Performance (micro) | **BenchmarkDotNet** | MIT | .NET micro-benchmarks for calculation engines |
| Performance (load) | **k6** | AGPLv3 | Open-source load/soak testing for ASP.NET Core API |
| Coverage | **coverlet** + **reportgenerator** | MIT | Line/branch coverage; CI upload |
| Results | **trx** + **GitHub Actions** | MIT / Free tier | `dotnet test --logger trx`; summary in CI |
| CI/CD | **GitHub Actions** | Free tier | `dotnet test`, Testcontainers, Playwright/FlaUI/Maestro, matrix builds |

> **Economy note:** The entire stack runs on self-hosted or GitHub Actions free-tier runners plus Docker (Testcontainers). Maestro, FlaUI and Playwright require no commercial device lab or cloud vendor lock-in. All tools (xUnit MIT, FsCheck BSD 3-Clause, Playwright Apache 2.0, FlaUI MIT, Maestro Apache 2.0, k6 AGPLv3 for SaaS/cloud usage, coverlet MIT, trx MIT) are verified for commercial/financial use.

---