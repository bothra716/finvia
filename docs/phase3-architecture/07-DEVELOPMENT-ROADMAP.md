# Finvia — Phase 3.7: Phase 4 Development Roadmap

**Document ID**: `FINVIA-PHASE3.4-ROADMAP-v1.0`
**Date**: 29 November 2026
**Status**: **DRAFT for owner approval.** Planning artifact — no application code, no repository initialisation performed.
**Inputs**: `01-REQUIREMENTS-BASELINE.md` v1.1 and §14 owner-approved amendments, `02-SYSTEM-ARCHITECTURE.md` (`AD-01`…`AD-14`), `08-ARCHITECTURE-DECISIONS-ADDENDUM.md` AD-28…AD-32, `03-DATABASE-DESIGN.md`, `04-CORE-ENGINE-DESIGN.md`, `05-STATUTORY-BANKING-PAYROLL.md`, `06-SECURITY-SYNC-INTEGRATIONS.md`, `TESTING-STRATEGY.md`.

---

## 0. Basis, Constraints and Assumptions

### 0.1 What Phase 4 must deliver

210 functional requirements across 16 groups, 27 non-functional requirements and 20 canonical gates: `DG-01`…`DG-07`, `IG-01`…`IG-07` and `AG-01`…`AG-06` (per `AD-19`). Design gates are closed by documents 02, 04, 05 and 06 except where noted in §11.

| Group | Count | Group | Count |
|:--|--:|:--|--:|
| `REQ-ACC` | 21 | `REQ-RPT` | 25 |
| `REQ-INV` | 16 | `REQ-DOC` | 4 |
| `REQ-MFG` | 6 | `REQ-IOX` | 9 |
| `REQ-ORD` | 5 | `REQ-UIK` | 7 |
| `REQ-DMG` | 5 | `REQ-API` | 3 |
| `REQ-PLT` | 16 | `REQ-MOB` | 2 |
| `REQ-TAX` | 37 | `REQ-SEC` | 5 |
| `REQ-BNK` | 20 | `REQ-PAY` | 29 |
| | | **Total** | **210** |

### 0.2 Constraints that shape the plan

| Constraint | Consequence |
|:--|:--|
| Stack is fixed (`C#/.NET 10`, ASP.NET Core, WPF + WebView2, React + TypeScript, React Native/Expo, SQLite + PostgreSQL) | No stack evaluation milestone; M0 assumes it |
| Modular monolith, one transaction per command (`AD-01`, `AD-05`) | The command bus must exist before any module ships a feature |
| Statutory values are parameters (`SR-1`…`SR-6`, doc 05) | The parameter store is infrastructure, delivered in M1, not per module |
| Single writer per company by durable checkout and epoch fencing (`AD-07`, doc 06 §6.2) | Sync is a milestone of its own, not a feature of the API; the checkout must support extended offline windows, so no design may depend on a heartbeat lease |
| Legal verification pending (`L-01`…`L-10`) | Statutory modules can be *built* but not *released* until `IG-05` |
| Database design owned separately | This roadmap consumes `03-DATABASE-DESIGN.md` as a contract, never edits it |
| Owner-approved protection boundary (`AD-28/31`) | M1 finalizes interfaces, key versions and offline recovery; M13 implements production Vault and backup encryption/signing after explicit security acceptance |

### 0.3 Planning assumptions (recorded, not approved)

| # | Assumption | If wrong |
|:--|:--|:--|
| `A-1` | Two implementation agents (Antigravity, Cline) working in parallel plus owner review | Timeline stretches roughly linearly with fewer hands |
| `A-2` | Estimates are in **agent-days** at 1× concurrency, deliberately coarse (±50%) | Any single number is a planning tool, not a commitment |
| `A-3` | Both SQLite and PostgreSQL are supported from M1, not "SQLite now, Postgres later" | Deferring Postgres doubles integration risk in M12 |
| `A-4` | Fixtures for verification come from the frozen research corpus; no new Tally operation | Statutory/golden tests rely on documented values only |
| `A-5` | Legal review (`IG-05`) runs in parallel with M6–M9 and gates release, not development | A late legal review delays R2, not R1 |

### 0.4 Definition of done (applies to every milestone)

A milestone is complete only when **all** hold:

1. Every requirement mapped to it has a passing automated test that names the `REQ` id.
2. `dotnet build` and `dotnet test` clean; no warnings-as-errors suppressed without an ADR.
3. Architecture tests pass (no forbidden module reference, `AD-01`/`AD-02`).
4. Money paths use `decimal(19,4)` and no `double` exists in a financial type (`AD-14`).
5. Every new command writes an audit entry and is idempotent (`AD-05`, `AD-06`).
6. Documentation in the repository is updated in the same change; no "docs later".
7. A demo path exists that the owner can run without developer assistance.

---

## 1. Delivery Model

### 1.1 Milestone discipline

Each milestone is a **vertically complete slice**: schema, domain, command, API, one UI surface, tests, audit. Horizontal slices ("all the schema first", "all the UI first") are explicitly rejected — they produce nothing demonstrable and hide integration defects until the end.

| Property | Rule |
|:--|:--|
| Entry criterion | Predecessor milestone's exit criteria met; contract documents frozen for the slice |
| Exit criterion | Measurable and binary (§12), verified by a named test or demo |
| Size | 8–20 agent-days; anything larger is split |
| Rollback | Every milestone leaves a runnable, releasable build — no "broken until M9" |
| Ownership | One primary agent per milestone; the other reviews and writes cross-cutting tests |

### 1.2 Milestone catalogue (summary)

| ID | Milestone | Depends on | Est. (agent-days) | Release |
|:--|:--|:--|--:|:--|
| **M0** | Repository and engineering foundation | — | 6 | — |
| **M1** | Platform kernel: command bus, audit, identity, isolation, parameters | M0 | 18 | — |
| **M2** | Masters and configuration | M1 | 16 | R1 |
| **M3** | Accounting core and financial statements | M2 | 20 | R1 |
| **M4** | Inventory core and valuation | M3 | 16 | R1 |
| **M5** | Order-to-invoice cycle | M4 | 14 | R1 |
| **M6** | GST engine, returns, e-invoice, e-way | M5 | 20 | R1 |
| **M7** | Banking: import, matching, reconciliation, payments | M6 | 16 | R2 |
| **M8** | TDS and TCS | M7 | 12 | R2 |
| **M9** | Payroll | M8 | 18 | R2 |
| **M10** | Manufacturing | M9 | 10 | R3 |
| **M11** | Reporting, printing and analytics | M3 (incremental) | 18 | R1–R3 |
| **M12** | Integration surfaces and mobile | M6 | 16 | R2–R3 |
| **M13** | Security hardening, sync, backup, performance, packaging | M1 (incremental) | 20 | all |
| **M14** | Full-parity completion and audit | all | 12 | R3 |

Total ≈ 236 agent-days at 1× concurrency. With two agents working non-overlapping surfaces (§6) the critical path is roughly 150–170 days. **These are planning estimates, not commitments.**

---

## 2. Milestones

### M0 — Repository and Engineering Foundation (6 days)

| Deliverable | Detail |
|:--|:--|
| Solution skeleton | `Finvia.sln`, projects per module (`AD-02`), `Directory.Build.props`, `global.json` pinning the .NET 10 SDK |
| Conventions | `.editorconfig`, nullable enabled, treat-warnings-as-errors, deterministic builds, file-scoped namespaces |
| Architecture tests | A test project that fails on a forbidden project reference — the guard rail lands before the code it guards |
| CI skeleton | Restore → build → test → architecture tests on every push; artifact retention |
| Documentation home | `docs/`, ADR folder seeded with `AD-01`…`AD-14` as accepted records |
| Secrets policy | `.gitignore` for `*.db`, `*.key`, `.env*`; a pre-commit scan for secret-shaped strings |
| Issue template | Every task names its `REQ` ids; a task without one is not started |

**Exit:** clone → `dotnet test` passes on an empty-but-real solution; CI green; a deliberately forbidden reference fails the build (proving the guard works).

### M1 — Platform Kernel (18 days)

The single most leveraged milestone: nothing else is safe to build first.

| Component | Scope |
|:--|:--|
| Command bus | `command_id`, idempotency table, one transaction per command (`AD-05`), validation → handler → events |
| Outbox | Events written in-transaction, dispatched after commit, consumers idempotent (`AD-06`) |
| Audit | Append-only table, hash chain, checkpoints (doc 06 §5) |
| Identity | Local accounts (Argon2id), sessions, tokens, device binding (doc 06 §1) |
| Authorisation | `resource.action` permissions, roles, field masking, single policy evaluator (doc 06 §2) |
| Company isolation | `company_id` stamping, global query filter, composite FKs (doc 06 §3) |
| Parameter store | Effective-dated parameters with `draft`/`cited` status and activation refusal (`SR-1`…`SR-6`) |
| Precision | `Money`, `Quantity`, `Rate` value types; `decimal(19,4)`/`(9,6)` mapping (`AD-14`) |
| Period model | Fiscal year, period open/close with the exclusive lock (doc 06 §7.4) |
| Dual provider | SQLite and PostgreSQL from day one (`A-3`), migrations applied by the same pipeline |
| Protection architecture | Finalize customer-controlled key lifecycle, versioning, interfaces and offline recovery in M1; do not activate production Vault/backup protection before M13 security acceptance (`AD-28/31`) |

**Exit:** a synthetic `PingCommand` proves: idempotent replay, audit entry with valid chain, permission denial, cross-company rejection **at the database constraint as well as the query filter**, parameter resolution by date, and identical behaviour on both providers.

M1 also freezes the company-protection and backup-protection interfaces, key-version format, rotation behavior and customer-controlled offline recovery policy (`AD-28/31`). This is architecture work, not permission to activate production Vault encryption or signed/encrypted backups before M13 security acceptance.

### M2 — Masters and Configuration (16 days)

| Scope | Requirements |
|:--|:--|
| Company, fiscal year, branches, cost centres | `REQ-PLT-*` (company/fiscal subset) |
| Ledger groups and ledgers | `REQ-ACC-001`…`004` |
| Parties (customer/supplier) with effective-dated registration | `REQ-ACC-005`, `REQ-TAX-003` |
| Items, units, item groups, HSN/SAC | `REQ-INV-001`…`004` |
| Bank master, cheque books | `REQ-BNK-001`…`003` |
| Employees (master only) | `REQ-PAY-001`…`003` |
| Opening balances | `REQ-ACC-006` |
| Master import/export | `REQ-IOX-001` |

**Exit:** all masters creatable by command and by import; a party's registration history resolves correctly for a backdated voucher; opening balances post and the trial balance balances to 0.0000.

### M3 — Accounting Core (20 days)

| Scope | Requirements |
|:--|:--|
| Voucher types (payment, receipt, journal, contra, credit/debit note) | `REQ-ACC-007`…`012` |
| Posting engine, balanced-entry enforcement, posting map | `REQ-ACC-013`, doc 04 §3.4 |
| Period close, reversal-only corrections | `REQ-ACC-014`…`016` |
| Trial balance, day book, ledger, cash/bank book | `REQ-RPT-001`…`004` |
| Balance sheet, P&L, cash flow | `REQ-RPT-005`…`007` |
| Multi-currency | `REQ-ACC-017` |

**Exit:** the end-to-end example from `04-CORE-ENGINE-DESIGN.md` reproduces exactly (both sides 100 531.0000); a deleted voucher is impossible — only reversal; statements tie to the trial balance to 0.0000 for three fixture companies.

### M4 — Inventory (16 days)

| Scope | Requirements |
|:--|:--|
| Godowns, stock groups, batches, expiry | `REQ-INV-005`…`008` |
| Stock movements and the movement ledger | `REQ-INV-009` |
| Valuation: FIFO, weighted average, standard cost | `REQ-INV-010`…`012` |
| Stock summary, movement analysis, ageing | `REQ-RPT-008`…`010` |

**Exit:** valuation for a scripted 40-movement fixture matches an independently computed expected cost to 4 decimals under all three methods, with each figure rebuilt from the source receipts (no stored rate); the doc 04 §9.6 method-change example reproduces 750.0000 against 770.0000; negative stock is refused or permitted per parameter and reported.

### M5 — Order-to-Invoice (14 days)

| Scope | Requirements |
|:--|:--|
| Sales and purchase orders, status transitions | `REQ-ORD-001`…`005` |
| Delivery/ receipt notes, invoicing from order | `REQ-INV-013`…`015` |
| Sales/purchase registers, outstanding receivables/payables | `REQ-RPT-011`…`013` |
| Credit notes and returns | `REQ-ACC-018` |

**Exit:** order → delivery → invoice produces correct stock and ledger effects with no double posting; partial fulfilment leaves the correct open quantity; the register ties to the ledger.

### M6 — GST (20 days)

| Scope | Requirements |
|:--|:--|
| Registrations, regime history, place of supply | `REQ-TAX-001`…`005` |
| Rate resolution from effective-dated parameters | `REQ-TAX-006`, `SR-2` |
| Computation, CGST/SGST/IGST split, RCM | `REQ-TAX-007`…`009`, doc 05 §2 |
| ITC ledger, eligibility, utilisation order | `REQ-TAX-016`…`018` |
| Returns GSTR-1/3B from the determination set | `REQ-TAX-010`…`013` |
| E-invoice and e-way bill adapters | `REQ-TAX-014`, `REQ-TAX-020` |
| IMS/2B matching | `REQ-TAX-021` |

**Exit:** the verified ₹1 300 → 1 534.0000 case passes; a draft parameter blocks activation; a return regenerates identically; every return mapping ships deactivated pending `IG-02` verification.

### M7 — Banking (16 days)

| Scope | Requirements |
|:--|:--|
| Bank master, cheque lifecycle, post-dated cheques | `REQ-BNK-001`…`005`, doc 05 §4.1 |
| Statement import (CSV, XLSX, XML, CamT.053, MT940, OFX) | `REQ-BNK-006`…`009` |
| Reconciliation aggregate, matches, adjustments | `REQ-BNK-010`…`013`, doc 05 §4.2 |
| Auto-matching with tiered scoring | `REQ-BNK-014`, doc 05 §4.5 |
| Payment batches, approval, advice, files | `REQ-BNK-015`…`018` |
| Deposit slips, bank book | `REQ-BNK-019`…`020` |

**Exit:** the BRS example reconciles (100 000 + 5 000 − 8 000 = 97 000.0000, unpresented cheques added and uncredited deposits deducted); reconciliation survives restart; a truncated statement is refused; a replay of the same file is a no-op.

### M8 — TDS and TCS (12 days)

| Scope | Requirements |
|:--|:--|
| Nature/section taxonomy as effective-dated data | `REQ-TAX-022`…`024`, doc 05 §3.1 |
| Threshold modes, cumulative tracking | `REQ-TAX-025`, doc 05 §3.2 |
| Computation, certificates, PAN modifiers | `REQ-TAX-026`…`028` |
| 26Q / 27Q / 27EQ generation from determinations | `REQ-TAX-029`…`031` |
| Historical transitions (206C(1H), Act 2025) | `REQ-TAX-019`, `L-01`, `L-02` |

**Exit:** both threshold modes reproduce their documented outcomes; a 206C(1H)-era transaction and a later one resolve differently **while 206C(1), 206C(1F) and 194Q obligations survive the omission unchanged** (`AC-TDS-09`); an uncited section is refused; returns regenerate identically.

### M9 — Payroll (18 days)

| Scope | Requirements |
|:--|:--|
| Pay heads, calculation methods, structures with effective dating | `REQ-PAY-004`…`009` |
| Attendance and paid days | `REQ-PAY-010`…`012` |
| Auto-fill run, calculation order, circularity rejection | `REQ-PAY-013`…`016`, doc 05 §5.3 |
| PF, ESI, PT as capped/slabbed parameters | `REQ-PAY-017`…`020` |
| Salary income tax | `REQ-PAY-021`…`022` |
| Run lifecycle, arrears, loans | `REQ-PAY-023`…`026` |
| Payslips and payroll reports | `REQ-PAY-027`…`029`, `REQ-DOC-002` |

**Exit:** a posted run reproduces from stored inputs and parameter versions; PF cap and ESI ceiling produce the documented amounts; net + deductions = gross exactly for every employee in a 50-employee fixture.

### M10 — Manufacturing (10 days)

| Scope | Requirements |
|:--|:--|
| BOM, multi-level explosion | `REQ-MFG-001`…`003` |
| Production/consumption vouchers, WIP | `REQ-MFG-004`…`005` |
| Cost of production, variance | `REQ-MFG-006` |

**Exit:** a two-level BOM produces correct component consumption and finished-goods cost; a shortage blocks or backorders per parameter.

### M11 — Reporting, Printing and Analytics (18 days, incremental from M3)

| Scope | Requirements |
|:--|:--|
| Report engine over read models, never the posting path | `AD-13`, `REQ-RPT-014`…`018` |
| Register/report configuration, drill-down to voucher | `REQ-RPT-019`…`021` |
| Printing: invoice, voucher, cheque, payslip layouts | `REQ-DOC-001`…`004` |
| Export to PDF/XLSX/CSV with classification rules | `REQ-RPT-022`…`025`, `REQ-IOX-002` |
| Analytics/dashboards over projections | `REQ-RPT-025` |

**Exit:** every report reconciles to the trial balance or the movement ledger to 0.0000; a report on a 1 M-voucher company completes within the `NFR-PRF-*` budget; a `confidential` field is masked in export unless permitted.

### M12 — Integration Surfaces and Mobile (16 days)

| Scope | Requirements |
|:--|:--|
| REST/JSON API with OpenAPI, ETags, problem details | `REQ-API-001`…`003` |
| XML-over-HTTP listener with schema and idempotency | `REQ-IOX-003`…`005` |
| Read-only ODBC views | `REQ-IOX-006` |
| Import/export staging pipeline | `REQ-IOX-007`…`009` |
| Webhooks from the outbox | `REQ-API-003` |
| Mobile shell: read, approve, notifications | `REQ-MOB-001`…`002` |

**Exit:** the same rule rejects on all four surfaces; replay files nothing twice; an ODBC key cannot write; mobile approves a payment batch and the approval appears in the desktop audit trail.

### M13 — Security Hardening, Sync, Durability, Packaging (20 days, incremental from M1)

| Scope | Requirements |
|:--|:--|
| Production Vault encryption and key management | `REQ-SEC-003/004`, `NFR-SEC-01`, `AD-09`, `AD-28/31`; implement the M1-approved customer-controlled, versioned key lifecycle and require explicit security acceptance |
| Encrypted backups and signed manifests | `REQ-DMG-001/002`, `NFR-DAT-03/05`, `AD-10`, `AD-28`; checksum/integrity and recoverability requirements remain in force before M13 |
| Audit verification, checkpoints, signed export | `REQ-PLT-013`, `NFR-INT-02/05`; historical anomalies remain preserved (`AD-29`) |
| Durable checkout, epoch fencing, extended-disconnection policy, conflict **refusal** (never auto-merge) | `REQ-PLT-*` sync subset, `AD-07`, doc 06 §6 |
| Backup, restore validation, migration harness, crash recovery | `REQ-DMG-001`…`005`, doc 06 §8; includes customer-facing repair/recovery/reconciliation and before-and-after exception reports without rewriting historical anomalies (`AD-29`) |
| Performance pass against `NFR-PRF-*` | `NFR-PRF-*`; progressive 10,000/100,000/1,000,000-voucher workloads after reference hardware, representative workloads and measurable budgets are approved (`AD-30`) |
| Packaging: signed installer, container images, Expo build | `REQ-PLT-*` deployment subset |
| Threat-model tests (§12 of doc 06) | `NFR-SEC-*` |

**Exit:** a superseded device is fenced at replay; a site offline 30 days posts throughout its window and reconciles with no lost or duplicated work; a conflicting financial edit is refused and preserved, never auto-merged or silently overwritten; restore of a corrupted installation loses ≤ 15 min; a killed process leaves a usable series; the installer runs on a clean machine with no developer tooling; encrypted Vault/backup recovery and signature verification pass the approved security acceptance suite before production use.

### M14 — Full Parity and Audit (12 days)

| Scope | Detail |
|:--|:--|
| Requirement closure | Every one of the 210 REQs has a passing test or a recorded, owner-approved deferral |
| Gate closure | All applicable canonical `IG` and `AG` gates in `AD-19` evidenced |
| Parity sweep | Remaining `DC`/`RS` items from the feature registry either implemented or explicitly out of scope |
| Data migration rehearsal | Realistic opening data, 1 M vouchers, measured timings |
| Documentation | Operator guide, admin guide, integration guide, statutory parameter runbook |

**Exit:** the traceability matrix in §4 shows zero unexplained gaps; an independent accountant completes a scripted end-to-end scenario without assistance.

---

## 3. Dependency Order and Critical Path

```
M0 -> M1 -> M2 -> M3 -> M4 -> M5 -> M6 -> M7 -> M8 -> M9 -> M10
                |          |         |
                |          +-> M11 (incremental, parallel from M3)
                |          +-> M12 (parallel after M6)
                +-> M13 (incremental from M1, hardens everything)
                                        \-> M14
```

| Path | Why it cannot be reordered |
|:--|:--|
| M1 before everything | Without the command bus, audit and isolation, every module would be rewritten later |
| M2 before M3 | Vouchers reference ledgers and parties |
| M3 before M4 | Stock movements post to the ledger |
| M5 before M6 | Tax is computed on invoice lines |
| M6 before M8 | TDS/TCS reporting reuses the determination-set pattern and return plumbing |
| M13 continuously | Security and sync are properties of the kernel; retrofitting them is a rewrite |

**Parallelism that is safe.** M11 (reporting) and M12 (surfaces) attach to stable kernels and can run alongside M7–M10. M10 (manufacturing) is independent of M7–M9 and can be pulled forward if a release needs it.

**Critical path:** M0 → M1 → M2 → M3 → M4 → M5 → M6 → M7 → M8 → M9 → M14 ≈ 158 agent-days. Everything else is off the critical path.

---

## 4. Requirement-to-Milestone Traceability

| Requirement group | Count | Milestones | Notes |
|:--|--:|:--|:--|
| `REQ-ACC-001`…`006` | 6 | M2 | masters, opening balances |
| `REQ-ACC-007`…`021` | 15 | M3, M5, M7 | vouchers, posting, corrections, currency, notes |
| `REQ-INV-001`…`016` | 16 | M2 (masters), M4 (core), M5 (documents) | |
| `REQ-ORD-001`…`005` | 5 | M5 | |
| `REQ-MFG-001`…`006` | 6 | M10 | |
| `REQ-TAX-001`…`021` | 21 | M6 | GST core, returns, e-invoice, IMS |
| `REQ-TAX-022`…`037` | 16 | M8, M6 | TDS/TCS and remaining tax backlog |
| `REQ-BNK-001`…`020` | 20 | M7 | |
| `REQ-PAY-001`…`029` | 29 | M2 (master), M9 (rest) | |
| `REQ-RPT-001`…`013` | 13 | M3, M4, M5 | statements and registers |
| `REQ-RPT-014`…`025` | 12 | M11 | engine, configuration, exports |
| `REQ-DOC-001`…`004` | 4 | M11 | printing layouts |
| `REQ-IOX-001`…`009` | 9 | M2, M12 | master import lands in M2 |
| `REQ-API-001`…`003` | 3 | M12 | |
| `REQ-MOB-001`…`002` | 2 | M12 | |
| `REQ-UIK-001`…`007` | 7 | M2–M12 | delivered with each surface, not separately |
| `REQ-SEC-001`…`005` | 5 | M1, M13 | |
| `REQ-PLT-001`…`016` | 16 | M1, M13 | platform, sync, deployment |
| `REQ-DMG-001`…`005` | 5 | M13 | migration and recovery |
| `NFR-*` (27) | 27 | M1, M11, M13 | performance, integrity, security |

**Rule.** A requirement may appear in more than one milestone (built incrementally) but must have exactly one **closing** milestone, recorded in the traceability matrix maintained from M0. `REQ-UIK-*` closes with the last surface that uses it, which is M12.

---

## 5. Repository and Project Initialization (specification only — not executed)

### 5.1 Layout

```
src/
  Finvia.Domain/                 # shared kernel: Money, Quantity, identifiers, Result
  Finvia.Kernel/                 # command bus, outbox, audit, authz, parameters (M1)
  Finvia.Modules.Accounting/
  Finvia.Modules.Inventory/
  Finvia.Modules.Tax/            # GST, TDS/TCS
  Finvia.Modules.Banking/
  Finvia.Modules.Payroll/
  Finvia.Modules.Manufacturing/
  Finvia.Modules.Reporting/
  Finvia.Modules.Identity/       # users, roles, permissions
  Finvia.Infrastructure/         # EF Core, providers, migrations, storage
  Finvia.Api/                    # ASP.NET Core host
  Finvia.Desktop/                # WPF + WebView2 shell
  Finvia.Web/                    # React + TypeScript
  Finvia.Mobile/                 # React Native / Expo
tests/
  Finvia.Domain.Tests/  Finvia.Kernel.Tests/  Finvia.Modules.*.Tests/
  Finvia.Integration.Tests/      # SQLite + PostgreSQL
  Finvia.Architecture.Tests/     # forbidden references
  Finvia.Acceptance.Tests/       # REQ-id named end-to-end
  Finvia.Performance.Tests/
docs/  (this folder, plus adr/)
```

### 5.2 Conventions to fix in M0

| Item | Decision |
|:--|:--|
| Branching | `main` protected; `feat/<REQ-group>-<slug>`; squash merge; CI required |
| Commit format | `type(scope): summary` with `Refs: REQ-XXX-nnn` |
| Versioning | SemVer per release; schema version independent and monotonic |
| Nullable | Enabled, warnings as errors |
| Formatting | `.editorconfig`, enforced in CI |
| ADRs | One file per decision, immutable once accepted; superseded by a new ADR |
| Secrets | Never in the repository; a scan fails the build |
| Test naming | `Requirement_Behaviour_Expectation` with the `REQ` id in the name |

### 5.3 Initial commit contents

Solution and empty projects, `Directory.Build.props`, `.editorconfig`, `.gitignore`, CI pipeline file, architecture-test project with one failing-by-design rule, ADR index, `README.md` with the run/test commands, and this roadmap. No product code.

---

## 6. Development Assignments

### 6.1 Split principle

Two agents writing the same file produce merge conflicts that cost more than the parallelism gains. The split is therefore **by layer with a written contract**, not by feature:

| Owner | Surface | Never touches |
|:--|:--|:--|
| **Cline** | Persistence: schema, EF Core mappings, migrations, provider parity (SQLite/PostgreSQL), indexes, query performance, backup/restore mechanics, data import/export plumbing | Domain rules, command handlers, UI |
| **Antigravity** | Domain and application: aggregates, invariants, command handlers, engines (accounting, GST, TDS, payroll, banking), API contracts, UI surfaces (WPF, React, mobile), acceptance tests | Migrations, schema files, `03-DATABASE-DESIGN.md` |

`03-DATABASE-DESIGN.md` is the contract between them: Antigravity codes against it, Cline implements it, and a change to it is a formal amendment reviewed by both — not an edit made in passing.

### 6.2 Handoff protocol

1. A milestone starts with a **contract freeze**: the schema slice, the command DTOs and the acceptance criteria are agreed in one document.
2. Cline delivers the schema and migration first; Antigravity builds against fixtures that Cline's migrations create.
3. Antigravity delivers the command; Cline writes the integration test that proves it on both providers.
4. A milestone is closed jointly — neither agent can close its own.

### 6.3 Interface ownership map

| Artifact | Owner | Review |
|:--|:--|:--|
| `03-DATABASE-DESIGN.md` | Cline | Antigravity + owner |
| Migration files | Cline | Antigravity |
| Command/handler contracts | Antigravity | Cline |
| Engine specifications (docs 04, 05) | Antigravity | Owner + legal |
| Security controls (doc 06) | Cline (infrastructure) / Antigravity (enforcement) | Both |
| Acceptance tests | Antigravity | Cline |
| Performance tests | Cline | Antigravity |

### 6.4 What neither agent may do without owner approval

Change the technology stack; remove a requirement; activate a statutory parameter; relax a gate; modify a frozen research document; publish or deploy to production; operate Tally.

---

## 7. Testing and Acceptance Gates

Detailed levels and tooling live in `TESTING-STRATEGY.md`; this section fixes how they attach to milestones.

### 7.1 Test layers and their gate

| Layer | Tool | Gate |
|:--|:--|:--|
| Unit | xUnit | every PR |
| Property-based financial invariants | FsCheck | every PR |
| Double-entry invariants (balanced, no orphan, reversible) | xUnit + fixtures | every PR |
| Statutory fixtures (GST, TDS, payroll) | xUnit with draft parameters | every PR, marked `[Trait("Statutory","Draft")]` until cited |
| Integration on SQLite **and** PostgreSQL | Testcontainers | every PR |
| API contract | WebApplicationFactory + OpenAPI diff | every PR |
| Desktop UI | FlaUI | nightly |
| Web UI | Playwright | nightly |
| Mobile | Maestro | nightly |
| Sync/conflict | dedicated harness | every PR touching sync |
| Backup/restore/crash | process-kill harness | nightly |
| Security/isolation | abuse-case suite (§12 of doc 06) | every PR touching auth/isolation |
| Performance | BenchmarkDotNet + seed data | per release |

### 7.2 Gate mapping

| Gate | Closed by | Evidence |
|:--|:--|:--|
| `IG-01` export fidelity | M12 exit | Specified format validated against its consumer |
| `IG-02` return-table mappings | M6 exit + legal review | Generated returns match the verified mapping set |
| `IG-03` payroll statutory computation | M9 exit + legal review | `VAL-09` and `VAL-10` close with cited rule set and verified fixtures |
| `IG-04` BRS persistence and instrument output | M7 exit | Restart, replay and instrument-output fixtures close `VAL-03`…`VAL-06` |
| `IG-05` statutory legal basis | §11 `L-01`…`L-10` | Signed per-domain review record |
| `IG-06` integration contract conformance | M12 exit | One contract rule enforced on API, XML, SQL and import surfaces |
| `IG-07` offline sync durability | M13 exit | Checkout/fencing, extended-offline, replay, rebuild and recovery-workbook tests |
| `AG-01` data safety | M14 | Financial balance, atomic audit under fault injection, and identical backup/restore checksums |
| `AG-02` statutory correctness | M14 | Every released statutory result cites a source and matches an independent expected value |
| `AG-03` parity claim | M14 | Claims limited to verified requirements or documented decisions |
| `AG-04` company isolation | M13 | Two-company end-to-end and direct-SQL checks on both providers |
| `AG-05` performance | M13 | Staged workloads after reference hardware, representative workload and measurable budgets are approved |
| `AG-06` requirement closure | M14 | All 210 requirements traced to a passing test or owner-approved deferral |

### 7.3 Coverage policy

| Area | Minimum |
|:--|:--|
| Domain engines (tax, posting, valuation, payroll) | 95% line, 100% of documented worked examples |
| Command handlers | 90% |
| Infrastructure | 70% |
| UI | critical paths only, via Playwright/FlaUI |

Coverage is a floor, not a target: a statutory engine at 95% coverage with no cited parameter test is not tested, it is exercised.

The 95% floor applies separately to each critical financial calculation engine; it does not replace complete documented worked examples or verification of every defined critical financial and security scenario. Reviewed M1 coverage denominators and floors remain as recorded in `M1-ACCEPTANCE.md`; they are not raised or narrowed by `AD-30`. No test may be skipped, weakened or removed to meet a threshold.

### 7.4 Statutory test policy

Every statutory test declares its parameter provenance. A test using an `assumed` parameter asserts **arithmetic and rounding**, never a legal outcome, and its name says so. When a parameter is cited, the test is promoted and the `Draft` trait removed — that promotion is the visible signal that a legal review landed.

Before production release, statutory calculations also require documented professional verification against applicable primary authority. Automated tests and cited fixtures are necessary but do not replace that sign-off (`AD-30`, `IG-05`).

---

## 8. CI/CD, Packaging and Deployment

### 8.1 Pipeline

```
commit -> restore -> build (warnaserror) -> unit+property -> architecture tests
       -> integration (SQLite, PostgreSQL in parallel)
       -> contract tests -> security abuse cases
       -> package (desktop, api container, web bundle, mobile build)
       -> sign -> publish artifacts -> deploy to staging -> smoke
       -> manual approval -> production
```

| Stage | Fails the build when |
|:--|:--|
| Build | Any warning, any forbidden reference |
| Tests | Any failure, coverage below §7.3 |
| Migrations | A forward migration without a tested rollback path |
| Security | Secret-shaped string, vulnerable dependency above threshold, missing SBOM |
| Smoke | Any staging check fails |

### 8.5 Repository and runner controls (`AD-32`)

- The GitHub repository is private and owner-controlled, with two-factor authentication required. Scan the complete Git history before the first upload.
- Keep credentials, actual accounting data, backups, proprietary binaries and raw research captures out of Git and hosted artifacts.
- Hosted CI runs in isolated environments. Never register the owner's main PC as a self-hosted runner. Specialized Windows PostgreSQL recovery runs only in a dedicated isolated environment.
- No paid service is used without explicit owner approval.
- Label local verification and hosted CI as distinct evidence. Local passes do not establish hosted verification.

### 8.2 Artifacts

| Target | Artifact | Signing |
|:--|:--|:--|
| Desktop (Windows) | MSIX + portable installer | Authenticode |
| API / web | OCI image + static bundle | Image digest signing |
| Mobile | Expo EAS build (store + internal) | Store/enterprise |
| Database | Migration bundle + `schema_version` manifest | Checksum in release notes |

### 8.3 Environments

| Environment | Purpose | Data |
|:--|:--|:--|
| Local | Developer | Synthetic fixtures |
| CI | Automated | Generated, never copied |
| Staging | Owner acceptance | Anonymised or synthetic, never production |
| Production | Customers | Real |

Production deployment requires owner approval; nothing in this roadmap authorises a deployment.

### 8.4 Release mechanics

Semantic version per artifact, schema version monotonic and independent, release notes generated from the commit log with `REQ` references, and a documented rollback: previous artifact plus, where a migration ran, the pre-migration snapshot.

---

## 9. MVP and Release Sequence

### 9.1 MVP (R1) — a usable accounting and GST product

| In scope | Out of scope |
|:--|:--|
| M0–M6 plus the M3/M11 core reports | Payroll, TDS/TCS, manufacturing, mobile, sync between sites |
| Masters, vouchers, inventory, invoicing, GST computation and 3B/1 generation | Manufacturing, e-invoice *submission* (generation only) |
| Desktop and web surfaces, audit trail, permissions, backup/restore | ODBC/XML/API surfaces |

**Measurable completion criteria for R1:**

1. A three-company fixture set produces balance sheets that tie to the trial balance to 0.0000.
2. The verified GST case (1 300 @ 18% → 1 534.0000) passes in the acceptance suite.
3. An accountant can create a company, masters, 50 vouchers, and print a GST summary without developer help, in under 30 minutes, following only the operator guide.
4. Backup → restore round-trip passes with identical checksums.
5. No `L-` item in scope is activated; all statutory parameters are `cited` or the feature is disabled.

### 9.2 R2 — statutory depth and banking

M7–M9, plus M12's API and import/export. Completes banking, TDS/TCS and payroll. Requires `IG-05` for the statutory modules; banking and payroll can launch independently of GST legal items.

**Criteria:** the BRS example reconciles to 97 000.0000; a posted payroll run reproduces from stored inputs; a TDS return regenerates identically; portal submission is idempotent under replay.

### 9.3 R3 — parity

M10, M12's XML/ODBC/mobile, M13's sync and hardening, M14's parity sweep. This is where "TallyPrime parity" is claimed — and only with the `AG-03` matrix showing zero unexplained gaps.

### 9.4 What is deliberately not promised

A calendar date. The plan is milestone-based because a date on 210 requirements with pending legal review would be fiction. Release when the criteria in §9.1–9.3 are met, not before.

---

## 10. Risk Register

| ID | Risk | L | I | Mitigation | Owner |
|:--|:--|:--|:--|:--|:--|
| `R-01` | Statutory interpretation wrong (rates, thresholds, sections) | H | H | Parameter governance `SR-1`…`SR-6`; `L-01`…`L-10`; nothing activatable uncited | Owner + legal |
| `R-02` | Legal review arrives after build, forcing rework | M | H | Build the machinery, not the values (§11); draft/cited separation | Owner |
| `R-03` | Unverified Tally behaviour assumed correct (the `UC-*` family) | H | M | Research protocol states; contradicted claims documented in doc 05 §0.1 | Both agents |
| `R-04` | Two agents collide on shared files | M | M | Layer split and contract freeze (§6) | Both |
| `R-05` | SQLite/PostgreSQL divergence | M | H | Both providers in CI from M1 (`A-3`) | Cline |
| `R-06` | Money precision defects (`double` leaks) | L | H | `AD-14`, value types, architecture test banning `double` in money paths | Antigravity |
| `R-07` | Offline sync corruption, duplicate posting or a financial overwrite after reconnection | M | H | Durable checkout, epoch fencing, idempotency, refusal instead of merge (doc 06 §6) | Cline |
| `R-08` | Report performance collapses at 1 M vouchers | M | M | Read models, projections, benchmark per release | Cline |
| `R-09` | Scope creep from parity ambition | H | M | Registry-driven scope; deferrals require owner sign-off | Owner |
| `R-10` | Audit trail incomplete when first disputed | M | H | Audit in M1, tested per command | Antigravity |
| `R-11` | Portal/API changes break integrations | M | M | Adapter isolation, contract tests, feature flags | Antigravity |
| `R-12` | Single-agent availability (bus factor) | M | H | Contract documents, ADRs, no undocumented knowledge | Owner |
| `R-13` | Test suite becomes slow and gets skipped | M | M | Tiered suites; nightly heavy tests; PR budget | Both |
| `R-14` | Migration without rollback breaks an upgrade | L | H | Expand/contract, pre-migration snapshot, tested rollback | Cline |
| `R-15` | Mobile scope creep into a second product | M | M | Approve-only default; posting is a later decision (`S-05`) | Owner |

**Escalation.** A risk materialising into a blocker is recorded in the milestone log with its `R-` id; unrelated work continues (the reason §3 identifies off-critical-path work).

---

## 11. Unresolved Architectural Decisions

| ID | Decision | Default if undecided | Deadline |
|:--|:--|:--|:--|
| `L-01`…`L-10` | Statutory law items (doc 05 §7) | Features disabled, parameters `draft` | Before R2 statutory release |
| `O-01`…`O-12` | Open design items (docs 04, 05 §9) | Values recorded in those documents | Before the owning milestone closes |
| `S-01`…`S-06` | Security items (doc 06 §15) | Defaults recorded there | Before M13 closes |
| `U-01` | Per-company physical database for regulated tenants | Shared DB with `company_id` (`AD-04`) | First such customer |
| `U-02` | Whether mobile may post vouchers | Approve-only | R3 |
| `U-03` | ODBC write capability | Never (read-only, `AD-11`) | Revisit only on written demand |
| `U-04` | Which GSP/ASP channel for the portal | Adapter-selected, not architectural | Before M6 submission work |
| `U-05` | Pricing/licensing model | Out of scope for Phase 4 | Before R1 commercial release |
| `U-06` | Localisation beyond India | Out of scope | Phase 5 |

Each unresolved item has a default so it cannot block progress; a default that is silently violated becomes a defect, not a decision.

---

## 12. Implementation Sequence with Measurable Criteria

| # | Milestone | Stop/go signal (binary) |
|:--|:--|:--|
| 1 | M0 | CI green; forbidden reference fails the build |
| 2 | M1 | `PingCommand` proves idempotency, audit chain, denial, isolation, dated parameters on **both** providers |
| 3 | M2 | Masters created by command and import; backdated registration resolves; opening trial balance 0.0000 |
| 4 | M3 | Doc 04 end-to-end example reproduces both sides at 100 531.0000; no delete path exists |
| 5 | M4 | 40-movement valuation correct under FIFO/WAvg/Standard to 4 decimals |
| 6 | M5 | Order → delivery → invoice posts once; partial fulfilment quantities correct |
| 7 | M6 | ₹1 300 case passes; draft parameter blocks activation; return regenerates identically |
| 8 | **R1 release gate** | §9.1 criteria 1–5 all true |
| 9 | M7 | BRS reconciles to 97 000.0000 and survives restart |
| 10 | M8 | Both threshold modes reproduce; 206C(1H) era split correct; uncited section refused |
| 11 | M9 | 50-employee run reproduces; PF cap and ESI ceiling correct; net + deductions = gross |
| 12 | **R2 release gate** | §9.2 criteria plus `IG-05` signed for statutory scope |
| 13 | M10 | Two-level BOM consumption and finished cost correct |
| 14 | M12 | Same rule enforced on four surfaces; ODBC cannot write; replay is a no-op |
| 15 | M13 | Superseded device fenced at replay; 30-day offline window reconciles; conflict refused not merged; restore ≤ 15 min RPO; installer runs clean |
| 16 | M14 | 210 REQs traced with zero unexplained gaps; independent accountant completes the scripted scenario |
| 17 | **R3 release gate** | §9.3 criteria; all applicable `AG-01`…`AG-06` evidence reviewed |

### 12.1 Weekly cadence

Milestone log updated with completed criteria and any `R-` escalations; a demo of the milestone's slice; the traceability matrix regenerated; no status meeting without an artifact.

---

## 13. Governance

| Mechanism | Rule |
|:--|:--|
| Change control | A requirement change is an amendment to `01-REQUIREMENTS-BASELINE.md` with owner approval, never an undocumented deviation |
| Gate relaxation | Requires an ADR stating what is deferred, why, and what replaces the assurance |
| Frozen documents | `docs/phase1-research/*`, `docs/phase2-research/*`, `PROJECT-HANDOVER.md` are read-only |
| Traceability | Every commit references `REQ` ids; a commit without one is rejected at review |
| Definition of done | §0.4 — enforced, not aspirational |

---

*End of `FINVIA-PHASE3.4-ROADMAP-v1.0`. Estimates are planning tools. No milestone may claim completion without its §12 signal.*
