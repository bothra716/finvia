# Finvia — Phase 3.1: Requirements Baseline and Module Boundaries

**Document ID**: `FINVIA-PHASE3.1-REQ-BASELINE-v1.1`
**Date**: 29 November 2026
**Revision**: v1.1 — revises v1.0 of this document. Revision summary in §0.6.
**Status**: **PROVISIONAL BASELINE — for owner review inside Phase 3 (architecture and design).** Not a frozen document. The 219-entry requirement universe is provisional (§3.0) and may be revised as design exposes gaps; 219 is a starting point for architecture, not a settled scope.
**Supersedes**: nothing outside this document's own history. Supplements `FINVIA-PHASE3-FEATURE-REGISTRY-v1.0`.
**Amends**: no existing document. All Phase 1 and Phase 2 artifacts remain frozen and authoritative for what was *claimed*.

**Constraints honoured in producing this document**

- No frozen research document was modified, moved or deleted.
- TallyPrime was not launched; no desktop automation was started; the `STOP` sentinel remains active.
- No application code was written; no database was designed, created or implemented.
- The approved technology stack (S1 §1.2) was treated as fixed input. No requirement in this document implies a change to it (§11).
- No product capability was removed, merged away or deferred out of scope without explicit approval; all 40 missing capabilities are carried as requirements (§9), and the removal rule is stated in §10.4.
- **Phase boundary**: this document belongs to Phase 3 — architecture and design. It contains no code, schema, migration or implementation instruction, and its contents are not an instruction to build. Application development is Phase 4 (§4.6).

---

## 0. Reading Conventions

### 0.1 Source shorthand

| Token | Document |
|:--|:--|
| **H** | `PROJECT-HANDOVER.md` (frozen) |
| **P1** | `docs/phase1-research/02-tallyprime-7.1-feature-inventory.md` (frozen) |
| **P3** | `docs/phase1-research/03-educational-edition-limitations.md` (frozen) |
| **RP** | `docs/phase2-research/RESEARCH-PROTOCOL.md` (frozen) — canonical classification definitions |
| **FR** | `docs/phase3-architecture/FEATURE-REGISTRY.md` v1.0 — the 219-entry audited registry |
| **RR** | `docs/phase3-architecture/REGISTRY-REVIEW.md` — independent review, findings R1–R6 |

### 0.2 Identifier scheme

| Prefix | Meaning | Range in this document |
|:--|:--|:--|
| `REQ-<MOD>-nnn` | Functional requirement, owned by one module | 210 requirements |
| `CR-nn` | Constraint requirement derived from a recorded research-environment limitation | 3 |
| `NFR-<grp>-nn` | Non-functional requirement | 26 |
| `OA-nn` | Project-owner attestation — a new non-frozen input, recorded separately from research evidence | 1 |
| `VAL-nn` | Outstanding validation requirement | 18 |
| `G-n` | Build gate — a phase cannot start or a claim cannot ship until a VAL closes | 6 |
| `OV-nn` | Overlap — two registry rows describing one capability | 2 |
| `FRV-*` | Registry capability identifier (preserved verbatim, never renumbered) | 219 |

### 0.3 Evidence-state vocabulary

Every functional requirement carries the state of the *evidence behind it*, not its importance. The vocabulary is the registry's (§4.2 FR), restated as Phase 3 build guidance.

| State | Meaning | Build guidance |
|:--|:--|:--|
| `VE` | Verified-equivalent — executed, reconciled, persisted in the research record | Safe to build against; spec may cite the research as prior art |
| `VP` | Verified at one point in time; persistence or durability unresolved | Build to our own persistence design; do not claim behavioural parity |
| `VI` | Verified only indirectly (another workstream's execution) | Safe for shape, not for edge behaviour |
| `OB` | Observed on screen; no executed outcome | Build from domain knowledge; treat screens as layout reference only |
| `DC` | Documentation-derived only | Build from specification; expect divergence in detail |
| `RS` | Restricted in the research environment (EDU/licence) — capability in scope, behaviour untested | Must be researched or specified before build |
| `CF` | Two frozen artifacts conflict | Blocked until resolved (VAL) |
| `DG` | Recorded as verified but contradicted or unsupported | Treat as `DC` at best; requires VAL |
| `BL` | Behaviour unestablished — no evidence exists for the *parity* behaviour (not: undesirable to design) | Design proceeds from first principles; parity-specific detail and the parity claim wait on a source of truth (§8.4) |
| `RSR` | Research required — no research exists at all (Part B backlog) | Design in packages 3.2–3.7; specification required before implementation (§9) |

**`BL` is not a design stop.** A requirement whose Tally behaviour was never established can still be architected: the design states its own semantics, and the *parity claim* is withheld until a source of truth exists. What a `BL` state forbids is asserting behavioural equivalence — not choosing a design. This distinction is enforced by the gate families in §8.4.

### 0.4 Priority

**Pri** = MoSCoW necessity for TallyPrime 7.1 parity. **Ph** = the **Phase 3 design package** that must produce the design for the requirement (§4.6). Implementation follows later, in the corresponding Phase 4 increment. `Ph` is a design reference, never a build instruction.

- `M` must · `S` should · `C` could
- Design packages: `3.1` platform/persistence · `3.2` accounting/inventory · `3.3` statutory · `3.4` banking · `3.5` payroll · `3.6` reporting/interaction · `3.7` interop/clients · `3.8` backlog specification
- The legacy value `P4` in the Ph column is retained so v1.0 cross-references do not break; it now reads as **design package 3.8 / build increment 4.8**.

### 0.5 Single-home rule

Every capability has exactly **one** owning module — the module that owns the *data and the computation*. Presentation modules (RPT, UIK, DOC) do not own domain data; they read it. Where a capability genuinely spans modules, the owning module is the one whose invariant would break if the capability were removed, and the dependency is recorded explicitly in §4.4.

### 0.6 v1.1 revision summary

| # | Correction | Where it landed |
|:--|:--|:--|
| 1 | Phase 3 is architecture and design; Phase 4 is application development | Header, §0.4, §4.6, §13 |
| 2 | Database-per-company vs shared database is an **open** architectural decision | §12.1 (A-05 withdrawn → D-06), §12.3, §11, NFR-DAT-01 |
| 3 | Backup, restore and data integrity are designed from the beginning | §4.6 (package 3.1, build 4.1), NFR-DAT-05, §5.13 |
| 4 | Design, implementation and acceptance gates separated; unverified Tally behaviour does not block design | §0.3, §8.4 (DG/IG/AG), §13.2 |
| 5 | Controlled inventory valuation-method changes with effective dates, recalculation and audit history | `REQ-INV-016` (new), `REQ-INV-009` reworded, DG-03 |
| 6 | Unit-aware manufacturing material and cost reconciliation | `REQ-MFG-006` (new), `REQ-MFG-002` acceptance criterion |
| 7 | Mandatory audit records persist atomically with the financial transaction | NFR-INT-05 (new), NFR-INT-02, `REQ-PLT-013` |
| 8 | Authentication required for network access; encryption and key recovery left to architectural review | `REQ-SEC-005` (new), `REQ-SEC-003` restated, NFR-SEC-01, D-07 |
| 9 | The 219 entries are a provisional requirements baseline | Header, §3.0, A-01, §10.4 |
| 10 | The module-count claim is reconciled (16 named modules, not 17) | §4.2 |
| 11 | All counts and cross-references rechecked | §1.4, §3.2, §4.2, §10.1, §10.2, §13 |

Additions in v1.1 are **additive**: no requirement from v1.0 was renumbered, merged away or deleted. Three requirements and two non-functional requirements are new; one state changed (`REQ-SEC-003`); one assumption became an open decision.

---

## 1. Purpose, Scope and Method

### 1.1 Purpose

This document converts the audited 219-entry feature registry into an executable requirements baseline: a complete accounting of every registry entry, a module map with boundaries and dependencies, functional and non-functional requirements with acceptance criteria, an explicit treatment of the four capability domains the evidence does not support, and a validation register that gates the build.

It is the traceability root for Phase 3. Phase 3 design documents, schemas, APIs and test plans should cite `REQ-*` identifiers; every `REQ-*` resolves back to one or more `FRV-*` identifiers and therefore to frozen research.

### 1.2 What this document is not

- Not a data model, schema, API contract or UI design.
- Not a re-verification. **Nothing in this document re-tests TallyPrime.**
- Not a change to scope: no capability is added beyond P1/H, none is removed.
- Not a technology decision. The stack is fixed (§11).

### 1.3 Method

1. **Anchor** — take the registry's 219 entries as the complete parity universe (FR §3, §5, §6). The 138 and 148 figures are retired as feature counts (FR §3 ladder).
2. **Classify** — assign each entry one of four classes: product capability, constraint record, duplicate, research control (§3.1).
3. **Home** — apply the single-home rule to place every product capability in exactly one module (§3.2, §4).
4. **Synthesise** — combine rows describing one indivisible capability into a single requirement; state each requirement as a `shall` with acceptance criteria (§5).
5. **Separate** — pull quality attributes out of the functional tables into non-functional requirements (§6).
6. **Quarantine** — isolate the four domains the evidence does not support (inventory valuation mathematics, BRS persistence, payroll calculation, report drill-down) and mark them `BL`/`VP` rather than letting them inherit a `VE` status from a neighbouring row (§7).
7. **Gate** — map every open validation to the requirement and phase it blocks (§8).

### 1.4 Authoritative numbers carried forward

| Figure | Value | Source |
|:--|--:|:--|
| Registry entries | 219 | FR §3.6 |
| — Part A, registered (W1–W9) | 179 | FR §5 |
| — Part B, unregistered (FRV-U-01…40) | 40 | FR §6 |
| Verified-equivalent in the research record | 63 `VF` + 9 `VF~` = 72 / 179 (40.2%) | FR §5.9 |
| Unsupported claims | 8 (`UC-01`…`UC-08`) | FR §7 |
| Unresolved conflicts | 2 (`CF`) | FR §5.5 |
| Product-capability rows (this document) | 212 | §3.1 |
| Constraint rows / duplicates / research controls | 3 / 2 / 2 | §3.1 |
| Functional requirements defined | 210 (+3 CR) | §5 |
| Non-functional requirements defined | 26 | §6 |
| Functional requirements backed by executed evidence (`VE`) | 56 of 210 (27%) | §10.2 |

---

## 2. Reconciliation Anchor and How the Review Changed This Baseline

### 2.1 The count ladder is settled

`138 → 148 → 195 → 175 → 179 → 219` is the only defensible progression (FR §3). This baseline uses **219** as the parity universe and **179** as the registered-evidence base, and never uses 138 or 148 again. It does not re-derive them; it cites FR §3.

### 2.2 Disposition of the six review findings (RR §10)

| Review finding | Baseline effect |
|:--|:--|
| **R1** — FRV-W3-17 valuation methods confirmed by artifact presence, math not re-asserted | ⚠ **Overridden per owner instruction.** Inventory valuation mathematics is treated as **not fully verified** (§7.1), state `VP`, not `VE`. This is stricter than the registry and the review; the owner's instruction takes precedence. |
| **R2** — FRV-W5-09 BRS arithmetic point-in-time only, persistence unresolved | Accepted. BRS requirements split into arithmetic (`VP`) and persistence (`BL`); §7.2. |
| **R3** — FRV-W6-01/02 stay `CF`; chronology not evidenced | Accepted for the frozen record. Superseded operationally by owner attestation **OA-01** (§7.3), which records that enablement was performed manually and leaves persistence unvalidated. |
| **R4** — W7 drill-down overstated; only 3 W7-local `VF` | ⚠ **Overridden per owner instruction.** Report drill-down is treated as **not fully verified** (§7.4) and demoted to `BL` for the drill model, while the six W7 rows with genuine local or borrowed execution keep their states. |
| **R5** — duplicates partly managed; W6 legacy ID collision survives | Accepted. Phase 3 traceability uses `FRV-*` and `REQ-*` only; **legacy `W6-PAY-nn` identifiers are prohibited as traceability keys** (§10.2). |
| **R6** — 40 missing capabilities; payroll chain broken at first link | Accepted. All 40 become requirements (§9); the payroll chain becomes an explicit sequence with an implementation gate (§4.4, §8.4 `IG-03`). |

Where this baseline is *stricter* than both FR and RR (R1, R4), the reason is recorded rather than the disagreement hidden: an artifact's existence is not a numerical assertion, and a cross-workstream screenshot is not a drill-down.

---

## 3. Accounting for All 219 Registry Entries

### 3.0 Status of the universe — provisional

The 219-entry registry is treated here as a **provisional requirements baseline**. Three consequences follow, and they are not rhetorical:

1. **219 is a starting point for architecture, not a settled scope.** It is complete with respect to the Phase 1 inventory as audited, but the inventory itself enumerates modules and capability clusters rather than features. Design work will expose capabilities that 219 does not name, and the baseline must absorb them.
2. **Additions do not invalidate the traceability.** A new capability enters under change rule X5 (§10.4) with a declared source; existing `REQ-*` and `FRV-*` identifiers never move.
3. **Percentages in §10 are provisional too.** A 27% verified share over a growing denominator falls as capabilities are added; it is a statement about the *research record*, not a projection of build effort.

### 3.1 Four-way classification

| Class | Count | Treatment in this baseline |
|:--|--:|:--|
| **Product capability** — something Finvia must do | **212** | Becomes one or more `REQ-*`; every row is primary source of exactly one requirement, or absorbed into a requirement that covers an indivisible capability |
| **Constraint record** — a research-environment limitation, not a product feature | **3** | Converted to `CR-01`…`CR-03` (constraints that Finvia must *not* inherit) and retained as design assertions |
| **Duplicate** — the capability is defined by another row | **2** | Retained with a pointer to the absorbing requirement; never counted as separate scope |
| **Research control** — a test/automation artifact miscoded as a feature | **2** | No requirement. Retained as validation evidence and as a caution in VAL-01 and VAL-03 |
| **Total** | **219** | — |

Of the 212 product-capability rows, **2 describe capabilities already represented** by another row (`OV-01`, `OV-02`), giving **210 distinct capability requirements**. These are carried by **202 functional requirements** (eight rows are merged into five requirements where the capability is indivisible, e.g. the gateway shell), plus **8 derived requirements** that do not come from a registry row: API ×3 and MOB ×2 (H §6.7, P1 §5), and the three v1.1 owner corrections `REQ-SEC-005`, `REQ-MFG-006`, `REQ-INV-016` — **210 functional requirements in total**, plus the 3 constraint requirements.

### 3.2 Homing — every row assigned to exactly one module

| Module | Part A rows | Part B rows | Total rows | Functional reqs |
|:--|--:|--:|--:|--:|
| M01 `PLT` Platform, Company Context & Configuration | 14 | 3 | 17 | 16 |
| M02 `SEC` Security, Access & Encryption | 4 | 0 | 4 | 5 |
| M03 `ACC` Accounting Masters & Voucher Engine | 28 | 1 | 29 | 21 |
| M04 `INV` Inventory, Batches, Godowns & Valuation | 16 | 0 | 16 | 16 |
| M05 `MFG` Manufacturing, Job Work & BOM | 5 | 0 | 5 | 6 |
| M06 `ORD` Order Processing | 3 | 2 | 5 | 5 |
| M07 `TAX` Statutory Tax Engine | 22 | 16 | 38 | 37 |
| M08 `BNK` Banking & Reconciliation | 18 | 2 | 20 | 20 |
| M09 `PAY` Payroll & HR | 28 | 1 | 29 | 29 |
| M10 `RPT` Reporting & Drill-Down | 18 | 8 | 26 | 25 |
| M11 `IOX` Interoperability | 10 | 0 | 10 | 9 |
| M12 `DMG` Data Management & Diagnostics | 1 | 4 | 5 | 5 |
| M13 `DOC` Documents, Printing & Dispatch | 1 | 3 | 4 | 4 |
| X01 `UIK` Desktop Shell & Keyboard | 9 | 0 | 9 | 7 |
| X02 `API` API Surface | 0 | 0 | 0 | 3 † |
| X03 `MOB` Mobile Client | 0 | 0 | 0 | 2 † |
| — Unassigned research controls (no requirement) | 2 | 0 | 2 | 0 |
| **Total** | **179** | **40** | **219** | **210** |

† Derived from H §6.7 (mobile outstandings/approvals) and P1 §5 (open APIs). They consume no registry row and are additive, not substitutive.

**Completeness check**: Part A column sums to 179 (FR §5.9); Part B column sums to 40 (FR §6); 179 + 40 = 219. No entry is unaccounted, and none appears in two modules.

### 3.3 Exception register — the seven rows that are not product capabilities

Each is retained with its `FRV` identifier so that a Phase 3 reader tracing a legacy reference always lands somewhere.

| FRV | Registry source | Class | Why it is not a product capability | Treatment |
|:--|:--|:--|:--|:--|
| `FRV-W1-20` | W1-F12-004 | Duplicate / placeholder | Registry row is a stub: "context-specific F12 across masters/vouchers/reports — scope split per W2–W7". It names a distribution, not a capability; the capability is realised inside each module's own configuration requirement | Absorbed into `REQ-PLT-011` and the per-module config sub-requirement |
| `FRV-W4-22` | W4-#22 | Duplicate | "Double-entry GL reconciliation as a control" is `FRV-W2-21` restated from the W4 evidence base (FR F-10) | Absorbed into `REQ-ACC-019`; contributes no separate scope |
| `FRV-W4-23` | W4-#23 | Research control | "Automated regression suite execution" is a property of the test harness, not of TallyPrime | No requirement. Cited as the evidence behind `VAL-01` and as the reason `UC-14` downgrades the regression result to a smoke test |
| `FRV-W5-18` | W5-BNK-18 | Research control | "BankingMenu screen classifier" describes an automation-engine defect (GAP-W5-05), not a Tally feature | No requirement. Retained as a caution: the claimed fix was never live-tested, so W5 evidence must not be treated as reproducible |
| `FRV-W2-25` | W2-EDU-001 | Constraint | Records the EDU restriction that blocked date changes and `Alt+P` printing. It is a property of the *research licence*, and Finvia must not inherit it | → `CR-01` |
| `FRV-W3-24` | W3-#24 | Constraint | Records the EDU limit of two dates per month, which capped multi-date inventory testing | → `CR-01` |
| `FRV-W5-17` | W5-BNK-17 | Constraint | Records EDU banking restrictions (no live feeds, no e-payment) that left banking partly untestable | → `CR-02` |

**Nothing is deleted.** The seven rows remain addressable by their `FRV` identifiers; four of them generate or influence requirements, and the two research controls are the documentary basis for two validation items.

### 3.4 Overlap register

| ID | Rows | Reality | Resolution |
|:--|:--|:--|:--|
| `OV-01` | `FRV-W7-01` ≡ `FRV-W1-01` + `FRV-W1-02` + `FRV-W1-03` | The Gateway navigation *tree* (W7's view) is the same shell captured as three regions in W1 | One requirement `REQ-UIK-001`; the four rows appear as sources |
| `OV-02` | `FRV-W7-10` ≡ `FRV-W2-22` (report half) | Cost Centre / Category summary is one report; W2 verified the data and W7 cited it as a reporting capability | Computation owned by `REQ-ACC-015`; rendering by `REQ-RPT-008`. Both remain requirements; the capability is not double-built |

`FRV-W7-09` (outstandings/ageing) is **not** an overlap: `FRV-W2-16` verifies the bill-wise *engine*, W7-09 specifies the *ageing report*. Distinct scope, explicit dependency (`RPT` ← `ACC`).

The registry's W6 dual-register collision (FR F-04) is not an overlap of two `FRV` rows — it was already merged into 28 canonical rows. The surviving risk is *identifier ambiguity in the legacy namespace*, addressed in §10.2.

### 3.5 Constraint requirements

These are not restatements of EDU limitations. They are the product assertions that follow from them: Finvia must not reproduce the constraints that made the research incomplete.

| ID | Requirement | Derived from | Why it matters |
|:--|:--|:--|:--|
| `CR-01` | **Finvia shall not impose a date-entry window.** Any voucher date within an open financial period shall be accepted, subject only to explicit period locking and audit-trail recording. No daily or monthly entry quota shall exist. | `FRV-W2-25`, `FRV-W3-24`, `FRV-W9-01` | The EDU two-dates-per-month limit is why backdated postings, multi-period reports and April-voucher revalidation were never fully exercised. Inheriting the limit would silently reproduce an untested product. |
| `CR-02` | **Finvia shall not gate banking on edition.** Statement import, matching, deposits/withdrawals classification and payment-file generation shall be available in every licensed edition; only third-party connectivity (bank API credentials) may be configuration-dependent. | `FRV-W5-17` | EDU blocked live feeds and e-payment, so all of `M08`'s automatic matching is documentary. |
| `CR-03` | **Finvia shall not gate statutory transmission on edition.** Portal submission, e-invoice/e-Way IRP calls, e-return upload and payment-file transport shall be runtime-licensed capabilities, not edition-suppressed features. | `FRV-W4-20`, `FRV-W5-16`, `FRV-W6-26`, `FRV-W1-14`, `FRV-W1-21`, `FRV-W9-06` | Six registry rows are `RS` for licence reasons alone. EDUs of a parity product must not reproduce that suppression. |

### 3.6 What the accounting proves

1. **219 / 219 accounted for.** Every registry entry is either a requirement source, an absorbed duplicate/overlap, a constraint requirement, or a named research control.
2. **212 product capabilities are in scope.** None was dropped, merged away for convenience, or declared out of scope.
3. **40 capabilities have no research behind them** and are carried as `RSR` requirements with a research precondition (§9). They are in the baseline; they are not in the build until researched or specified.
4. **140 of 212 product rows (66%) rest on evidence weaker than executed verification** — observed, documentary, restricted, conflicting or invalid. A further 9 rest on another workstream's execution (`VF~`). Only 63 (30%) are verified in their own right. This is the baseline's central risk; the module map (§4) and the gates (§8) exist to stop it being discovered during coding.

---

## 4. Module Boundaries, Responsibilities and Dependencies

### 4.1 Boundary principles

| # | Principle | Consequence if violated |
|:--|:--|:--|
| **B1** | **One owner per datum.** Each table/aggregate is written by exactly one module. | Two writers to `ledger_balance` destroy the double-entry invariant |
| **B2** | **Acyclic dependency graph.** Dependencies point from volatile to stable. | A cycle makes the modular monolith unextractable and forces distributed transactions |
| **B3** | **No cross-module database writes.** Cross-module effects happen through published commands/events or an SPI. | Reporting and posting logic become inseparable within a release |
| **B4** | **Reporting never mutates.** RPT and the export surfaces are read-only projections. | A report that recalculates becomes a second source of truth |
| **B5** | **Statutory rules are policy, not structure.** TAX decides *amounts*; ACC decides *persistence*. | GST rates hard-coded in voucher tables make the 2025→2026 Act transition unserviceable |
| **B6** | **Presentation is not a domain.** UIK/API/MOB host behaviour; they do not own it. | Keyboard parity drifts between desktop, web and mobile |
| **B7** | **Configuration is data, not code branches.** F11/F12 state is a company-scoped record. | Every feature becomes an edition fork |

### 4.2 Module catalogue

**Sixteen modules**: thirteen domain (M01–M13), one interaction shell (X01) and two edge surfaces (X02, X03) — 13 + 1 + 2 = 16. v1.0 said "seventeen"; the table below has always listed sixteen, so the count is corrected rather than a module added or removed. All sixteen run in one deployable — this is the modular monolith of H §1.2, not sixteen services.

| ID | Module | Responsibility — what it alone decides | Owns (data) | Core invariant | Rows | FRs |
|:--|:--|:--|:--|:--|--:|--:|
| **M01** | `PLT` Platform, Company Context & Configuration | Company lifecycle, financial-year and period state, F11/F12 configuration state, feature gating, audit trail, extension model, live/remote access services | `company`, `company_period`, `feature_config`, `screen_config`, `audit_event` | Every state change is attributable, timestamped and recorded before it is visible | 17 | 16 |
| **M02** | `SEC` Security, Access & Encryption | Identity, users, roles, password policy, authentication of every network surface, company/master-password (vault) encryption, key custody | `user`, `role`, `permission`, `vault_key_ref` | No network surface reaches company data unauthenticated; encryption and key-recovery policy is set by architectural review (D-07) | 4 | 5 |
| **M03** | `ACC` Accounting Masters & Voucher Engine | Chart of accounts, ledgers, all accounting vouchers, double-entry posting, bill-wise settlement, cost centres, budgets, multi-currency, voucher lifecycle | `group`, `ledger`, `voucher`, `voucher_line`, `bill_allocation`, `cost_centre`, `budget`, `currency_rate` | Σ debits ≡ Σ credits at the atomic commit boundary, per company and per period | 29 | 21 |
| **M04** | `INV` Inventory, Batches, Godowns & Valuation | Stock masters, units, godowns, batches, stock movements, valuation, price lists, reorder, physical stock | `stock_group`, `stock_item`, `unit`, `godown`, `batch`, `stock_ledger`, `valuation_layer`, `price_list` | Quantity and value are conserved across every movement; a valuation method changes only through the controlled, effective-dated procedure | 16 | 16 |
| **M05** | `MFG` Manufacturing, Job Work & BOM | Bills of material, manufacturing journal, scrap, additional cost capitalisation, job work out/in, component tracking | `bom`, `bom_component`, `manufacturing_order`, `job_work_order` | Consumed components + scrap = produced quantity + by-product, by BOM revision, **in each item's own unit** as well as in value | 5 | 6 |
| **M06** | `ORD` Order Processing | Sales/purchase orders, delivery/receipt notes, rejections, order closure and pre-closure, order outstandings | `order`, `order_line`, `note`, `rejection`, `order_status` | Order quantity is conserved: ordered = delivered + outstanding + closed | 5 | 5 |
| **M07** | `TAX` Statutory Tax Engine | GST/TDS/TCS computation, HSN/SAC, registrations and regime history, tax ledgers, returns and their data sets, e-invoice/e-Way payloads, IMS state | `tax_registration`, `tax_rate`, `hsn_code`, `tax_determination`, `return_period`, `ims_action` | Tax is a pure function of (voucher date, place of supply, registration state, item classification) that never mutates on its own | 38 | 37 |
| **M08** | `BNK` Banking & Reconciliation | Bank masters, cheque books and instruments, cheque printing data, deposit slips, payment advice, BRS state, statement import, matching | `bank_account`, `cheque_book`, `cheque`, `brs_statement`, `brs_matched_item`, `import_batch` | Reconciliation never alters a general-ledger balance; it only classifies timing differences | 20 | 20 |
| **M09** | `PAY` Payroll & HR | Employees, groups, pay heads, salary structures, attendance, payroll processing, statutory computation, payslips | `employee`, `employee_group`, `pay_head`, `salary_structure`, `attendance`, `payroll_run`, `payslip` | A payroll run is reproducible from its inputs; no retroactive mutation of a posted run | 29 | 29 |
| **M10** | `RPT` Reporting & Drill-Down | Report definitions, drill hierarchy, filters, comparative views, exceptions, statutory report rendering, projection read models | `report_definition`, `drill_path`, `saved_view` (projections only) | Reports read a consistent snapshot; drill-down never recomputes a posting | 26 | 25 |
| **M11** | `IOX` Interoperability | XML-over-HTTP listener, ODBC/SQL surface, import/export formats, batch ingestion | Adapters and mappings only | Import is idempotent per envelope ID; a failed import leaves no partial posting | 10 | 9 |
| **M12** | `DMG` Data Management & Diagnostics | Backup, restore, split, repair/rebuild, multi-branch synchronisation, data-integrity verification | `backup_manifest`, `integrity_report`, `sync_cursor` | A restore is verified before it is declared successful; a split preserves referential integrity | 5 | 5 |
| **M13** | `DOC` Documents, Printing & Dispatch | Print-template engine, layout/theming, export defaults, email and WhatsApp dispatch | `print_template`, `document_job`, `dispatch_log` | Rendering never mutates the document it renders | 4 | 4 |
| **X01** | `UIK` Desktop Shell & Keyboard | WPF+WebView2 host, gateway shell, shortcut engine, Go To/Switch To, inline master creation, help tree, keyboard model parity | Session/UI state only | Every command is reachable by keyboard; no capability is mouse-only | 9 | 7 |
| **X02** | `API` API Surface | ASP.NET Core endpoints, authN/authZ, tenancy scoping, paging/filtering contract, webhooks | Tokens/keys metadata | Every API call is company-scoped and authorised by the same policy as the desktop | 0 | 3 |
| **X03** | `MOB` Mobile Client | React Native/Expo client for outstandings and approvals | Device-local cache only | Mobile performs no computation; it reads projections and issues commands | 0 | 2 |

### 4.3 Layered dependency graph

```
                     X01 UIK          X02 API         X03 MOB
                        |                |               |
                        |                |               v (calls)
                        |                +---------------+
                        v                v
   L3   M10 RPT  <---- read-only ----- all domain modules
          ^
          |
   L2   M05 MFG    M06 ORD    M07 TAX    M08 BNK    M09 PAY
          |          |          |          |          |
          +----------+----------+----------+----------+
                        |
                        v
   L1   M03 ACC  <----------  M04 INV
          |                       |
          +-----------+-----------+
                      v
   L0   M01 PLT   +   M02 SEC
                      |
   L4   M11 IOX    M12 DMG    M13 DOC   (edges onto domain modules, never back)
```

**Rule**: an edge points *downward* in this graph. `TAX` may call `ACC`'s posting SPI; `ACC` may not call `TAX` (it resolves tax through an SPI it owns — §4.4). `RPT` may read any domain module; no domain module may reference `RPT`.

### 4.4 Dependencies and inversion points

| Module | Depends on | Consumed by | Contract |
|:--|:--|:--|:--|
| `PLT` | — | all | Company/period context and configuration are ambient; no module caches them across a company switch |
| `SEC` | `PLT` | all | Authorisation check on every command; encryption at the persistence boundary |
| `ACC` | `PLT`, `SEC` | `INV`, `TAX`, `BNK`, `PAY`, `RPT`, `IOX`, `DOC` | `IPostingService` (voucher in → postings out), `IBalanceQuery` (read-only balances) |
| `INV` | `PLT`, `ACC` | `MFG`, `ORD`, `TAX`, `RPT`, `IOX`, `DOC` | `IStockMovementService`, `IValuationQuery` |
| `MFG` | `ACC`, `INV` | `RPT` | Consumes `IStockMovementService`; produces stock journals |
| `ORD` | `ACC`, `INV` | `RPT` | Produces notes and orders that become vouchers; never posts directly |
| `TAX` | `ACC` (reads), `PLT` (config), `INV` (class/valuation) | `ACC` (via SPI), `PAY` (192), `RPT`, `IOX`, `DOC` | Implements `ITaxPolicy` (owned by ACC); exposes `ITaxDetermination` |
| `BNK` | `ACC`, `PLT` | `RPT`, `DOC`, `IOX` | Consumes `IPostingService` for bank vouchers; owns BRS state independently |
| `PAY` | `ACC`, `PLT`, `TAX` | `RPT`, `DOC`, `BNK` (payment files) | Implements `IPayrollPolicy`; posts via `IPostingService` |
| `RPT` | all domain modules (read) | `IOX` (export), `X01`/`X02` | Query/read-model only; no command path |
| `IOX` | `ACC`, `INV`, `RPT`, `PLT` | external tools | Adapters implementing `IImportAdapter` / `IExportAdapter` |
| `DMG` | all (data), `PLT` | operators | Operates on storage, not on domain logic |
| `DOC` | `ACC`, `INV`, `BNK`, `PAY`, `TAX` | `X01`, `IOX` | Consumes `IDocumentSource` DTOs; never queries domain tables directly |
| `UIK` | all | — | Hosts views; sends commands through the same façade as `API` |
| `API` | all | `MOB`, partners | Same façade as `UIK`; identical authorisation path |
| `MOB` | `API` | — | HTTP only |

**Three inversion points** break the cycles that would otherwise exist:

| SPI | Owner | Implemented by | Why inversion is mandatory |
|:--|:--|:--|:--|
| `ITaxPolicy` | `ACC` | `TAX` | Voucher posting must ask "what tax applies?" without ACC depending on the statutory module. Keeps `ACC` buildable and testable before `TAX` exists (Phases 3.2 vs 3.3) |
| `IInventoryValuation` | `ACC` | `INV` | Accounting needs the value of a stock movement; inventory owns the valuation method. Without the SPI, valuation logic leaks into postings |
| `IDocumentSource` | `DOC` | `ACC`/`INV`/`BNK`/`PAY` | Printing must not read tables it does not own, and adding a document type must not modify `DOC` |

**Payroll chain (RR R6) as an explicit gated sequence.** `REQ-PAY-001` (enablement, `CF`/`BL`) → `REQ-PAY-009` (salary structure assignment, `DC`, GAP-W6-01) → `REQ-PAY-012` (auto-fill, computation unverified) → `REQ-PAY-021`…`025` (statutory computation and returns, `BL`). The chain orders **implementation**, not design: package 3.5 may design all of it, while `IG-03` and `DG-04` hold the computation until the rule set and `VAL-09`/`VAL-10` close.

### 4.5 Cross-module interaction styles

| Style | Used for | Constraint |
|:--|:--|:--|
| **Synchronous command** (in-process interface) | Posting a voucher, applying a tax determination, creating a stock movement | Must participate in one database transaction |
| **Domain event** (in-process, after commit) | Audit-trail append, report cache invalidation, dispatch queue | At-least-once; consumers idempotent |
| **Read model** (query) | Reporting, drill-down, API listing, mobile | No writes; may be a materialised projection |
| **File/adapter** | Import, export, ODBC, print output, backup | Validated before commit; idempotent per batch ID |

State that spans modules (a voucher that posts stock *and* tax *and* ledgers) is committed **once**, in `ACC`, with `INV` and `TAX` contributing computed values through their SPIs before commit. There is no distributed transaction anywhere in the product.

### 4.6 Phase 3 design packages and Phase 4 build increments

**Phase 3 is architecture and design. Phase 4 is application development.** Every `Ph` value in §5 names a **design package**: the work needed to produce a decision, a contract and an acceptance test for that requirement. No design package writes application code, and no design package requires a running Tally instance.

| Design pkg | Modules | Design deliverable | Phase 4 increment |
|:--|:--|:--|:--|
| **3.1** Platform & persistence architecture | `PLT`, `SEC`, `DMG` (design), `ACC` (invariant) | Company-context and period model, configuration model, audit-store design, **persistence topology decision (D-06)**, **backup/restore/integrity design**, encryption and key-recovery policy (D-07), posting-transaction contract | **4.1** Core engine, audit store, backup/restore |
| **3.2** Accounting & inventory design | `ACC`, `INV`, `MFG`, `ORD` | Posting and voucher contracts, the three SPIs, chart of accounts, valuation engine specification including method-change policy (DG-03), unit-aware BOM and cost model | **4.2** Accounting and inventory |
| **3.3** Statutory design | `TAX` | Rate/threshold data model, effective-dating, return data sets, section mapping | **4.3** GST, TDS, TCS |
| **3.4** Banking design | `BNK` | Reconciliation aggregate model, statement-import contract, instrument output | **4.4** Banking and BRS |
| **3.5** Payroll design | `PAY` | Payroll-run model, rule set sourced from primary legislation, statutory computation specification | **4.5** Payroll |
| **3.6** Reporting & interaction design | `RPT`, `X01` | Drill contract (DG-02), report definition model, command registry and shortcut map | **4.6** Reports and desktop shell |
| **3.7** Interop, documents & clients design | `IOX`, `DOC`, `X02`, `X03` | XML/ODBC contracts, export format specification, template model, API and mobile contracts | **4.7** Interop, API, documents, mobile |
| **3.8** Backlog specification | `RSR` items (§9) | One specification per backlog requirement | **4.8** Post-parity increments |

**Backup, restore and data integrity are designed in 3.1 and built in 4.1 — not last.** They are properties of the schema and the transaction boundary. Designing them after the schema stabilises would leave every earlier increment unrestorable and make restore a retrofit rather than a guarantee. Split, repair and sync stay later because they genuinely depend on a settled schema; backup does not.

**Unverified Tally behaviour blocks no design package above.** It constrains the *parity claim* and, in some cases, an acceptance criterion — which is why §8.4 splits gates into design, implementation and acceptance families. A package may complete and be approved with an open behaviour question, provided that question is recorded as an implementation or acceptance gate with an owner.

### 4.7 What each module must not do

| Module | Explicit non-responsibilities |
|:--|:--|
| `ACC` | Compute tax rates, hold stock quantities, render reports, print documents |
| `INV` | Own ledger balances, decide tax treatment, close accounting periods |
| `TAX` | Post vouchers, store balances, own the return *file transport* (that is `IOX`) |
| `BNK` | Alter GL balances from reconciliation, generate payroll |
| `PAY` | Post attendance to inventory, own employee bank masters |
| `RPT` | Persist a computed balance, mutate any domain row, own a second valuation |
| `IOX` | Bypass `ACC`'s posting validation, write directly to domain tables |
| `DOC` | Query domain tables directly, own template-side business rules |
| `UIK`/`API`/`MOB` | Contain business rules, cache company state across a switch |

---

## 5. Functional Requirements

Each requirement states what Finvia shall do, the registry rows it derives from, its evidence state (§0.3), and an acceptance criterion that a test can assert. Requirements marked `RSR` have no research behind them (Part B); requirements marked `BL` may not be designed until the named validation closes.

### 5.1 M01 `PLT` — Platform, Company Context & Configuration (16 requirements, 17 rows)

| REQ | Requirement | FRV | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-PLT-001` | The system shall create, alter, select and shut companies, with each company's data isolated from every other company. | `FRV-W1-04` | M | 3.1 | OB | Create two companies, post in one; a query scoped to the other returns zero rows; shut is refused while unposted activity exists |
| `REQ-PLT-002` | The system shall maintain a financial year and books-beginning-from date per company, and shall expose the active period and period-lock state to every module. | `FRV-W1-05` | M | 3.1 | OB | Changing the period changes the default date of a new voucher; posting into a locked period is refused and audited |
| `REQ-PLT-003` | The system shall allow more than one company to be open concurrently in one session, with an unambiguous active-company indicator. | `FRV-U-01` | S | P4 | RSR | Two companies open; posting in each writes to its own company scope with no cross-contamination |
| `REQ-PLT-004` | The system shall provide company-feature configuration with progressive disclosure (more/all) and parent→child gating, persisted per company. | `FRV-W1-10` | M | 3.1 | OB | Toggling an inventory parent enables its batches child; disabling the parent greys the child and clears its value; both survive a restart |
| `REQ-PLT-005` | The system shall expose accounting feature toggles (maintain accounts, bill-wise entry, cost centres, interest). | `FRV-W1-11` | M | 3.1 | OB | Each toggle persists per company and suppresses the corresponding capability when off |
| `REQ-PLT-006` | The system shall expose inventory feature toggles with enforced batch→expiry dependency. | `FRV-W1-12` | M | 3.1 | OB | Expiry date cannot be enabled while batch maintenance is off |
| `REQ-PLT-007` | The system shall expose taxation feature toggles (GST, TDS, TCS, legacy taxes) independently. | `FRV-W1-13` | M | 3.1 | OB | Enabling GST does not enable TDS; each suppresses its own voucher fields and ledgers |
| `REQ-PLT-008` | The system shall expose online-access features (browser access to reports, remote services) as runtime-configurable capabilities. | `FRV-W1-14` | S | 3.7 | RS | Browser report access works under a licence that permits it; refusal is explicit, not silent |
| `REQ-PLT-009` | The system shall expose a payroll feature toggle whose statutory child is disabled until the parent is enabled. | `FRV-W1-15` | M | 3.5 | CF | Parent off ⇒ statutory child disabled and visibly so; parent on ⇒ child selectable. **Record state**: enablement performed manually by the owner (OA-01); persistence not validated (VAL-10) |
| `REQ-PLT-010` | The system shall expose miscellaneous company features (payment-request QR, multiple addresses, mark-modified tracking). | `FRV-W1-16` | C | 3.7 | OB | Each is a company-scoped setting with an observable effect |
| `REQ-PLT-011` | Configuration shall be context-sensitive: there shall be no global configuration screen at the gateway; each screen exposes its own configuration, and the distribution of configuration across screens shall be documented. | `FRV-W1-17`, `FRV-W1-20` | M | 3.6 | OB | From the gateway, no configure action exists; from a voucher, a ledger and a report, a configure surface opens with screen-specific options |
| `REQ-PLT-012` | Company alteration shall expose its configuration set, including audit-trail/edit-log applicability per company. | `FRV-W1-19` | M | 3.1 | OB | Editing the company exposes the five options; the audit-trail flag is visible and its effect on `REQ-PLT-013` is observable |
| `REQ-PLT-013` | The system shall record an immutable, field-level delta of every creation, alteration and cancellation, **committed in the same transaction as the change it describes**, which cannot be disabled and cannot be rewritten by any user including an administrator. | `FRV-W9-05` | M | 3.1 | DC | Altering a ledger writes a JSON delta naming each changed field, old and new value, actor and timestamp in the same commit as the alteration; a forced audit-write failure rolls the alteration back; a direct UPDATE attempt is rejected (`NFR-INT-05`) |
| `REQ-PLT-014` | The system shall support live, remote, browser and multi-site access services as separately licensed runtime capabilities. | `FRV-W1-21` | S | 3.7 | RS | Services can be enabled per company without a rebuild; unlicensed use is refused with a stated reason |
| `REQ-PLT-015` | The system shall provide a documented extension model equivalent to TDL/TCP add-ons: user-defined objects, custom fields and external process hooks, without forking the core. | `FRV-U-08` | S | P4 | RSR | A custom field added by extension appears in voucher entry and reports and survives upgrade |
| `REQ-PLT-016` | The system shall let an authorised user browse, filter and export the audit trail as a first-class function. | `FRV-U-03` | S | P4 | RSR | Filtering by company, date, user and object type returns the recorded events; export is byte-identical on re-export |

*Notes.* `REQ-PLT-009` is where the owner attestation (OA-01) lands: the action is performed; the persistence claim is not established. `REQ-PLT-013` is the single most important non-negotiable in the platform layer (MCA requirement, H §4.6) and the only `PLT` requirement with a statutory basis.

### 5.2 M02 `SEC` — Security, Access & Encryption (5 requirements, 4 rows)

| REQ | Requirement | FRV | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-SEC-001` | The system shall provide a security-control surface that, once enabled, requires credentials for company access. | `FRV-W1-07` | M | 3.1 | OB | Enabling security forces authentication on the next access; disabling it restores open access and is audited |
| `REQ-SEC-002` | The system shall manage users, roles and a password policy, with dependent fields available only when security is enabled. | `FRV-W1-08` | M | 3.1 | OB | A user is created with a role; the policy enforces minimum length/expiry; a role without a permission is refused the corresponding command |
| `REQ-SEC-003` | The system shall provide company-level data protection in which, without the master credential, company data is unreadable, and the vendor holds no recovery path. The **encryption algorithm, key derivation, rotation and recovery policy are set by architectural review (D-07)**, not by this requirement. | `FRV-W9-10` | M | 3.1 | DC | Whatever policy D-07 selects, the acceptance is behavioural: with the master credential removed, no tool can read the company data, and the documented recovery route behaves as the policy states |
| `REQ-SEC-004` | The system shall present the vault action with an explicit, unskippable data-loss warning before the password is set. | `FRV-W1-09` | M | 3.1 | OB | The warning is shown once, cannot be dismissed by a keystroke that also commits, and the operation is audited |
| `REQ-SEC-005` | Every network-facing surface — HTTP API, XML-over-HTTP listener, SQL/ODBC endpoint, remote and browser access — shall require authenticated, authorised access scoped to a company. Anonymous or unauthenticated access to company data shall be impossible, and no surface shall expose a bypass. | — (derived, v1.1) | M | 3.1 | DC | Each network surface refuses an unauthenticated request, logs the attempt, and has no configuration option that disables authentication |

*Notes.* Four registry rows support this module and one (`FRV-W9-10`) was downgraded to `DG` because the research only opened a dialog (`UC-08`), so `SEC` is the least-evidenced module relative to its risk. v1.1 separates two questions that v1.0 conflated: **authentication of access** is a requirement that can be designed now (`REQ-SEC-005`, `REQ-SEC-001/002`), while **encryption, key custody and recovery policy** are architectural decisions assigned to D-07 — they are design work, not a research gap, and they no longer block the module. See `VAL-07`.

### 5.3 X01 `UIK` — Desktop Shell & Keyboard (7 requirements, 9 rows)

| REQ | Requirement | FRV | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-UIK-001` | The system shall provide a gateway shell with a top menu bar (company, data, exchange, go-to, import, export, mail, print, help), a company context pane (period, date, active company, last entry) and the primary report menu with keyboard-accessible function buttons. | `FRV-W1-01`, `FRV-W1-02`, `FRV-W1-03`, `FRV-W7-01` | M | 3.6 | OB | All nine menu regions reachable by keyboard; context pane reflects the active company; no mouse-only control exists |
| `REQ-UIK-002` | The system shall implement the form interaction model: accept-and-continue, back/clear, and quit, consistently across every screen. | `FRV-W1-06` | M | 3.6 | OB | On every form, accept commits and returns, back discards the current edit and returns one level, quit prompts when unsaved data exists |
| `REQ-UIK-003` | The system shall implement a global shortcut engine with Tally-compatible bindings for accept, quit, back, help, date, period, company switch, features, configure, go-to and report filters. | `FRV-W7-18` | M | 3.6 | VE | A shortcut-parity test asserts every binding in P1 §6 resolves to exactly one command in every context where it is valid |
| `REQ-UIK-004` | The system shall provide Go To and Switch To navigation to any report, master or voucher. | `FRV-W7-17` | M | 3.6 | VP | Go To opens the named object from an unrelated screen; Switch To preserves the current screen's context. **Only Go To was exercised in research; Switch To was never tested** |
| `REQ-UIK-005` | The system shall allow creating a master inline from a voucher (on-the-fly) and altering a selected master without leaving the transaction. | `FRV-W7-19` | M | 3.6 | VP | From voucher entry, creating a ledger returns to the same voucher line with the new master selected. **Alteration was proven; inline creation was not specifically evidenced** |
| `REQ-UIK-006` | The system shall provide context-sensitive help and a settings tree reachable from every screen. | `FRV-W1-18` | S | 3.6 | OB | Help opens with content for the current screen; settings lists the screen's configuration options |
| `REQ-UIK-007` | The keyboard model shall be identical across desktop, web and mobile clients for every command that exists on more than one client. | — (derived; NFR-UI-01) | M | 3.6 | — | A shared shortcut map is generated from one definition and asserted per client |

*Notes.* `REQ-UIK-003` is the only `VE` keyboard requirement and the strongest UI evidence in the corpus. `REQ-UIK-004`/`005` are deliberately `VP`: research proved half of each.

### 5.4 M03 `ACC` — Accounting Masters & Voucher Engine (21 requirements, 29 rows)

| REQ | Requirement | FRV | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-ACC-001` | The system shall provide a chart of accounts with a standard group hierarchy and user-defined groups, each group declaring its nature (assets/liabilities/income/expense), and shall support hierarchical and orthogonal grouping. | `FRV-W2-01`, `FRV-W2-02` | M | 3.2 | VE | 28 standard groups seeded; a custom group inherits its parent's nature; a ledger under a custom group rolls up to the standard statement |
| `REQ-ACC-002` | The system shall maintain ledgers with accounting nature, opening balance, and contextual attributes (bill-wise, cost centre, bank, tax registration, mailing). | `FRV-W2-03`, `FRV-W2-04` | M | 3.2 | VE | Five ledgers created and reflected in TB/BS; each attribute changes the fields offered at voucher entry |
| `REQ-ACC-003` | The system shall post every transaction as balanced double-entry lines, resolving debit/credit to a signed amount plus a deemed-positive flag, and shall commit atomically: Σ debits ≡ Σ credits at the transaction boundary. | `FRV-W2-05`, `FRV-W2-08` | M | 3.1 | VE | An unbalanced voucher is rejected with a stated reason; no partial posting survives a forced failure mid-commit |
| `REQ-ACC-004` | The system shall support receipt and journal vouchers with contra/bank allocation sub-screens. | `FRV-W2-09`, `FRV-W2-10` | M | 3.2 | VE | Receipt posts to the selected bank; journal posts with two or more lines and appears in P&L as expected |
| `REQ-ACC-005` | The system shall support sales and purchase vouchers in both accounting-invoice and item-invoice modes. | `FRV-W2-11` | M | 3.2 | VI | Both modes post the same ledger effect; item mode additionally moves stock (via `INV`) |
| `REQ-ACC-006` | The system shall support debit and credit notes linked to an original invoice, preserving the linkage for statutory reporting. | `FRV-W2-12`, `FRV-W4-18` | M | 3.3 | OB | A note references its original; the reference survives alteration and appears in the return data set |
| `REQ-ACC-007` | The system shall support reversing journals bound to a scenario, with a defined reversal date and variance behaviour. | `FRV-W2-13` | S | 3.2 | VE | A scenario reversal posts on the configured date; the observed ₹2,500-vs-₹2,000 variance behaviour is documented as intended |
| `REQ-ACC-008` | The system shall support memorandum vouchers that do not affect any financial statement, and their conversion to a real voucher. | `FRV-W2-14` | M | 3.2 | VE | A memo appears in its register and in no statement; conversion produces a receipt and leaves the memo register |
| `REQ-ACC-009` | The system shall support optional vouchers that are excluded from statements until confirmed. | `FRV-W2-17` | M | 3.2 | VE | An optional voucher is absent from BS/P&L/TB and present in the day book |
| `REQ-ACC-010` | The system shall support post-dated vouchers held in a dedicated register with no ledger effect before their date. | `FRV-W2-18` | M | 3.2 | VE | A post-dated voucher appears in the register, not in the ledger, before its date |
| `REQ-ACC-011` | The system shall assign voucher numbers per type and shall prevent duplicates. | `FRV-W2-15` | M | 3.2 | VE | A duplicate number is refused with the conflicting voucher identified |
| `REQ-ACC-012` | The system shall support altering a posted voucher with automatic recalculation, plus cancel and delete, each audited and each preserving referential integrity. | `FRV-W2-19` | M | 3.2 | VE | Altering an amount recalculates BS/P&L; cancel retains the voucher with a cancelled marker; delete is refused if referenced |
| `REQ-ACC-013` | The system shall provide voucher entry configuration: Dr/Cr vs To/By, negative-balance warnings, bill-selection defaults, cheque fields, tax fields, and entry modes (single/double). | `FRV-W2-06`, `FRV-W2-07` | M | 3.2 | OB | Each option changes the entry surface without changing the posted result |
| `REQ-ACC-014` | The system shall support bill-wise settlement (against reference, advance, on-account) with bill-wise outstandings per party. | `FRV-W2-16` | M | 3.2 | VE | Bill receivable decreases by the settled amount; an advance shows as unadjusted; ageing reads the same allocation |
| `REQ-ACC-015` | The system shall support cost centres and cost categories with allocation at entry and summary reporting by category and centre. | `FRV-W2-22` | M | 3.2 | VE | ₹1,000 allocated 700/300 reconciles to the category summary and to the ledger balance |
| `REQ-ACC-016` | The system shall support budgets per group/ledger with variance reporting. | `FRV-W2-23` | S | 3.2 | VE | A budget of X against actual Y reports the variance with correct sign |
| `REQ-ACC-017` | The system shall support multi-currency ledgers, rate maintenance, and realised/unrealised forex differences. | `FRV-W2-24` | S | 3.2 | VE | A foreign-currency posting and its settlement surface the forex difference as a distinct line |
| `REQ-ACC-018` | The system shall warn on a negative cash or bank balance at entry without blocking the posting by default. | `FRV-W2-20` | S | 3.2 | VE | The warning appears once per voucher; the posting succeeds and is audited |
| `REQ-ACC-019` | The system shall produce trial balance, balance sheet and profit & loss as projections of the same posting set, and they shall always agree. | `FRV-W2-21`, `FRV-W4-22` | M | 3.2 | VE | TB Dr total = Cr total; BS balances; P&L net profit ties to the retained-earnings movement |
| `REQ-ACC-020` | The system shall compute simple and compound interest on ledger balances and on overdue bills, with accrual postings and interest reports. | `FRV-U-02` | S | P4 | RSR | Interest for a stated principal, rate and period matches a hand computation to the paisa |
| `REQ-ACC-021` | The system shall accept voucher dates anywhere inside an open period, with no entry-window restriction, and shall support backdated entry under period lock. | `FRV-W9-01` | M | 3.2 | RS | A voucher dated six months back posts into its own period and appears in that period's statements; a locked period refuses it |

*Notes.* This is the strongest module: 18 of 21 requirements are `VE`. `REQ-ACC-019` absorbs the duplicate `FRV-W4-22`. `REQ-ACC-003` is the invariant every other module depends on and must exist before any other domain module is built.

### 5.5 M04 `INV` — Inventory, Batches, Godowns & Valuation (16 requirements, 16 rows)

| REQ | Requirement | FRV | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-INV-001` | The system shall maintain stock groups and stock categories, hierarchical and orthogonal, independently combinable. | `FRV-W3-01` | M | 3.2 | VE | An item belongs to one group and one category; both axes roll up independently in reports |
| `REQ-INV-002` | The system shall support simple units and compound units, plus alternate units per item with a stated conversion factor. | `FRV-W3-02`, `FRV-W3-03` | M | 3.2 | VE | 1 Box = 24 Pcs; entering either unit posts the same base quantity |
| `REQ-INV-003` | The system shall maintain godowns/locations, including third-party locations where stock is held but not owned. | `FRV-W3-04` | M | 3.2 | VE | Third-party stock is excluded from owned stock value but visible in its location report |
| `REQ-INV-004` | The system shall track batches with manufacturing and expiry dates, refusing an expiry earlier than manufacturing. | `FRV-W3-05` | M | 3.2 | VE | Expiry < manufacturing is refused at entry with the cursor left on the invalid field |
| `REQ-INV-005` | The system shall record opening stock by quantity, rate and value, and reconcile it into the opening balance sheet. | `FRV-W3-06` | M | 3.2 | VE | Opening stock value appears in the BS and in the stock summary with no residual difference |
| `REQ-INV-006` | The system shall post purchase and sales item invoices that move stock and ledger value in one transaction. | `FRV-W3-07` | M | 3.2 | VE | A 10-unit purchase at 150 raises stock by 10 and the creditor by 1,500, atomically |
| `REQ-INV-007` | The system shall transfer stock between godowns by stock journal while preserving batch identity and cost. | `FRV-W3-11` | M | 3.2 | VE | A transfer leaves total quantity and total value unchanged; batch and rate travel with the movement |
| `REQ-INV-008` | The system shall record physical stock counts and post the difference as shrinkage or excess. | `FRV-W3-12` | M | 3.2 | VE | A −1 unit count posts a shrinkage expense equal to the valuation of that unit |
| `REQ-INV-009` | The system shall value stock under all standard methods (FIFO, LIFO, average, standard cost, and the remaining methods supported by the parity target), selectable per item; a method may change only through the controlled procedure in `REQ-INV-016`. | `FRV-W3-17` | M | 3.2 | **VP** | For each method, a fixed fixture produces a value matching an independently derived expected value. **The research asserts reconciliation across 14 methods but the arithmetic was not re-derived (RR R1); see §7.1 and VAL-15** |
| `REQ-INV-010` | The system shall maintain reorder levels per item/godown and report reorder status. | `FRV-W3-18` | S | 3.2 | VE | A 50-unit balance against a 200-unit level reports a 150-unit shortfall |
| `REQ-INV-011` | The system shall warn when a transaction would drive stock negative, and shall allow the posting per configuration. | `FRV-W3-19` | M | 3.2 | VE | The warning names the item and the shortfall; the posting is recorded either way per the setting |
| `REQ-INV-012` | The system shall support price lists and price levels, and shall apply a discount column on invoices. | `FRV-W3-20` | S | 3.2 | VE | A 5% discount on 600 yields 570.00 and the invoice total agrees |
| `REQ-INV-013` | The system shall integrate inventory with accounting so that every stock movement produces its valuation posting to P&L, BS and TB. | `FRV-W3-22` | M | 3.2 | VE | Closing stock in the BS equals the stock summary's closing value to the paisa |
| `REQ-INV-014` | The system shall support altering, cancelling and deleting inventory vouchers with full recalculation of quantity, value and ledger effect. | `FRV-W3-23` | M | 3.2 | VE | Quantity 10→15 and rate 150→160 recalculate stock value and the counterpart ledger in one commit |
| `REQ-INV-015` | Inventory entry shall not be constrained to a fixed number of dates per period. | `FRV-W3-24` | M | 3.2 | RS | Ten distinct dates post in one month without refusal (see `CR-01`) |
| `REQ-INV-016` | The system shall allow a **controlled change of an item's valuation method**: an effective date, a stated reason and an approver; recalculation of the affected closing quantity/value and valuation postings from that date forward; and a permanent audit record of the change and of what the recalculation altered. | — (derived, v1.1) | M | 3.2 | DC | Changing the method effective date D recalculates closing stock and its valuation posting from D forward, leaves every transaction before D untouched, and writes one audit event naming the previous method, the new method, the approver and the value delta |

*Notes.* 14 of 16 rows are `VE` as recorded. `REQ-INV-009` is deliberately demoted below the registry: artifact existence (RR R1) establishes that 14 comparisons were captured, not that the mathematics is correct. The valuation engine must be specified from method definitions and proved by independent fixtures, not by reproducing Tally. v1.1 also removes an unstated assumption in v1.0 — that a valuation method is permanently immutable per item. It is immutable *by default*, and changeable only through `REQ-INV-016`'s effective-dated, audited procedure, which is the design that a real ledger requires and which no Tally research contradicts.

### 5.6 M05 `MFG` — Manufacturing, Job Work & BOM (6 requirements, 5 rows)

| REQ | Requirement | FRV | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-MFG-001` | The system shall support multiple bills of material per finished item, with component quantities, wastage and alternate BOM selection at entry. | `FRV-W3-13` | M | 3.2 | VE | Two BOMs (24-unit and 120-unit) on one item are independently selectable at manufacturing entry |
| `REQ-MFG-002` | The system shall post a manufacturing journal consuming components and producing finished goods, with scrap and additional cost capitalised into the finished item's rate. | `FRV-W3-14` | M | 3.2 | VE | ₹120 of labour across the produced quantity raises the finished rate by the stated per-unit amount and total value is conserved, with consumption and output reconciled in each item's own unit of measure |
| `REQ-MFG-003` | The system shall support job work out: material issued to a job worker, component tracking, scrap and receipt of the finished item. | `FRV-W3-15` | M | 3.2 | VE | Issued quantity = finished + scrap + closing with the job worker, per BOM revision |
| `REQ-MFG-004` | The system shall support job work in: customer-owned material held and processed without entering owned stock value. | `FRV-W3-16` | M | 3.2 | VE | Customer stock appears in its own register and never in owned closing stock or BS |
| `REQ-MFG-005` | The system shall issue statutory job-work movement vouchers (material out/in) carrying the service classification for tax purposes. | `FRV-W4-10` | M | 3.3 | VE | Movement vouchers post with SAC 9988 and appear in the job-work register and the return data set |
| `REQ-MFG-006` | Manufacturing material and cost reconciliation shall be **unit-aware**: component consumption, output, scrap and by-product shall reconcile in each item's own unit — including alternate and compound units — and cost shall reconcile to the value consumed and produced independently of the unit chosen for display. | — (derived, v1.1) | M | 3.2 | DC | A BOM consuming 2 Box (= 48 Pcs) to produce 24 Pcs reconciles in both units and in value; a conversion defect is detected and reported rather than absorbed silently into the finished cost |

### 5.7 M06 `ORD` — Order Processing (5 requirements, 5 rows)

| REQ | Requirement | FRV | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-ORD-001` | The system shall maintain sales and purchase orders with order outstandings per party and item, and shall close orders as they are fulfilled. | `FRV-W3-08` | M | 3.2 | VE | PO of 50 against 48 received reports 2 outstanding; full receipt closes the order |
| `REQ-ORD-002` | The system shall support receipt notes and delivery notes with tracking numbers, producing bills-to-come and bills-to-make. | `FRV-W3-09` | M | 3.2 | VE | A delivery note creates a bills-to-make entry that clears on invoicing |
| `REQ-ORD-003` | The system shall support rejections out and rejections in, adjusting order and stock position symmetrically. | `FRV-W3-10` | M | 3.2 | VE | A rejection out followed by a rejection in returns stock and outstanding to their pre-rejection values |
| `REQ-ORD-004` | The system shall support pre-closure of orders, closing an order short of fulfilment with a stated reason and no residual outstanding. | `FRV-U-09` | S | P4 | RSR | A pre-closed order shows zero outstanding and its shortfall is reported separately from cancelled quantity |
| `REQ-ORD-005` | The system shall report purchase and sales order outstandings as a distinct report family. | `FRV-U-10` | S | 3.6 | RSR | Per-order and per-item outstanding reports agree with the order-level position |

### 5.8 M07 `TAX` — Statutory Tax Engine (37 requirements, 38 rows)

The largest module, and the one with the widest evidence spread: 12 rows `VE`, the rest documented or worse. `RSR` marks the 16 Part B capabilities that constitute the module's real backlog.

| REQ | Requirement | FRV | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-TAX-001` | The system shall maintain tax ledgers by duty type (central, state, integrated, cess) with their nature fixed by the tax regime in force. | `FRV-W4-02` | M | 3.3 | VE | A CGST ledger cannot be used for an inter-state supply; an IGST ledger cannot be split across state heads |
| `REQ-TAX-002` | The system shall maintain HSN/SAC classification and a GST rate per stock item, with effective-dated rates. | `FRV-W4-01` | M | 3.3 | VE | Two items under one HSN inherit the rate; a rate change is effective-dated and does not rewrite posted vouchers |
| `REQ-TAX-003` | The system shall support multiple GST registrations under one company, each with its own state, GSTIN and effective dates. | `FRV-W4-03` | M | 3.3 | VE | Two registrations (GJ, MH) coexist; the applicable one resolves from the place of supply |
| `REQ-TAX-004` | The system shall split intrastate supply into CGST + SGST automatically, for both inward and outward vouchers. | `FRV-W4-04`, `FRV-W4-05` | M | 3.3 | VE | ₹1,300 at 18% produces ₹117 + ₹117, total ₹1,534, on purchase and on sales |
| `REQ-TAX-005` | The system shall compute tax from the rate master without any manual tax amount entry, resolving the taxable value from the item/invoice basis. | `FRV-W4-07` | M | 3.3 | VE | Leaving the tax field at "as per masters" produces the correct amount; overwriting it is possible but flagged |
| `REQ-TAX-006` | The system shall apply IGST to a supply to a distinct person in another state, resolved from the party's registration state. | `FRV-W4-09` | M | 3.3 | VE | The same item sold to an in-state and an out-of-state party produces CGST+SGST and IGST respectively with equal total tax |
| `REQ-TAX-007` | The system shall maintain date-effective registration and regime history (e.g. Composition→Regular) and resolve the applicable regime from the voucher date, not the current setting. | `FRV-W4-06` | M | 3.3 | VE | A voucher dated inside the Composition interval reports composition treatment even after the company moved to Regular |
| `REQ-TAX-008` | The system shall support reverse charge as a per-line flag that diverts the tax liability to the recipient. | `FRV-W4-08` | M | 3.3 | VE | A flagged purchase creates the tax liability on the recipient and appears in the self-assessed liability report. **Caveat**: the research proves the flag is honoured, not that any given category attracts RCM (GAP-W4-01) |
| `REQ-TAX-009` | The system shall compute job-work ageing (1-year/3-year) and the deemed-supply consequence. | `FRV-W4-11` | S | 3.3 | DC | A movement older than the threshold is flagged as deemed supply with a computed value |
| `REQ-TAX-010` | The system shall treat exports under LUT as zero-rated and report them in GSTR-1 Table 6A. | `FRV-W4-12` | M | 3.3 | VE | A ₹10,000 export posts IGST ₹0 and appears in 6A of the generated return data set |
| `REQ-TAX-011` | The system shall treat SEZ supplies with IGST and report them in GSTR-1 Table 6B. | `FRV-W4-13` | M | 3.3 | VE | An ₹11,800 SEZ supply appears in 6B with its IGST |
| `REQ-TAX-012` | The system shall distinguish advance receipts for goods from those for services and report them in the correct GSTR-1 table. | `FRV-W4-14` | M | 3.3 | **BL** | A goods advance and a services advance land in their own tables and survive the invoice that adjusts them. **Blocked**: the research claims the distinction but only a goods advance was observed, and GAP-W4-02 records the distinction as open (`UC-06`) |
| `REQ-TAX-013` | The system shall compute TDS u/s 194C with threshold and rate logic and generate Form 26Q data. | `FRV-W4-15` | M | 3.3 | OB | ₹30,000 to a contractor across two payments crosses the threshold exactly once; 26Q reports 32/40 categorisation correctly |
| `REQ-TAX-014` | The system shall compute TCS u/s 206C with threshold logic and generate Form 27EQ data. | `FRV-W4-16` | M | 3.3 | OB | Collection amount and threshold behave per the section; 27EQ structure matches the return |
| `REQ-TAX-015` | The system shall reconcile GSTR-2B against purchase records and maintain IMS action state (accepted/rejected/pending) per document. | `FRV-W4-17` | M | 3.3 | OB | A matched document moves Part A→Part B; changing its IMS state changes ITC eligibility |
| `REQ-TAX-016` | The system shall generate an e-Way Bill payload offline and record the transport details required for submission. | `FRV-W4-19` | M | 3.3 | OB | A generated payload validates against the schema and is byte-stable on regeneration |
| `REQ-TAX-017` | The system shall submit e-Way Bills and e-Invoices to the portal/IRP, storing the IRN/QR and acknowledgement. | `FRV-W4-20` | M | 3.7 | RS | A sandbox submission returns an IRN that is persisted and re-printable on the invoice |
| `REQ-TAX-018` | The system shall apply the ITC utilisation sequence prescribed by Rule 88A across the credit heads. | `FRV-W4-21` | S | 3.3 | DC | Utilisation against a mixed credit pool follows the prescribed order and never over-utilises a head |
| `REQ-TAX-019` | The system shall omit TCS u/s 206C(1H) from 1-Apr-2025 onward and dual-map legacy (1961 Act) sections for historical books against Income-tax Act 2025 taxonomy for FY 2026-27 onward. | `FRV-W9-02` | M | 3.3 | DC | A FY 2025-26 transaction attracts no 206C(1H); a FY 2026-27 transaction reports under the 2025 Act section set. **Design gate**: no rate table, gazette citation or effective-date matrix exists in the corpus — legal review `VAL-17` must precede coding |
| `REQ-TAX-020` | The system shall compute TCS u/s 206C(1F) at 1% above ₹10 lakh on motor vehicles. | `FRV-W9-03` | S | 3.3 | DC | The threshold crosses once per buyer per year; the 1% applies only to the excess |
| `REQ-TAX-021` | The system shall synchronise IMS books state with the portal so that accepted/rejected/pending states survive a session. | `FRV-W9-04` | S | 3.7 | DC | A state set on the portal is reflected locally after a refresh, and a local change is transmitted |
| `REQ-TAX-022` | The system shall validate HSN/SAC codes online against the notified master. | `FRV-U-11` | S | P4 | RSR | An invalid code is rejected at entry with the reason from the validation service |
| `REQ-TAX-023` | The system shall fetch party details from a GSTIN/UIN and populate the master. | `FRV-U-12` | S | P4 | RSR | Entering a GSTIN populates legal name, trade name, address and registration state |
| `REQ-TAX-024` | The system shall reconcile GSTR-2A in addition to 2B. | `FRV-U-13` | S | P4 | RSR | 2A reconciliation reports the same matched/unmatched taxonomy as 2B |
| `REQ-TAX-025` | The system shall generate GSTR-4 and CMP-08 for composition taxpayers. | `FRV-U-14` | M | P4 | RSR | A composition quarter produces CMP-08 with the correct turnover and tax. **Highest-value gap**: composition treatment is a proven research fact (`REQ-TAX-007`) but no composition return exists |
| `REQ-TAX-026` | The system shall provide an IMS Books View report listing documents and their action states. | `FRV-U-15` | S | 3.6 | RSR | The report lists every supplier document with its state and its ITC effect |
| `REQ-TAX-027` | The system shall manage the statutory portal session, including the 30-day validity and re-authentication. | `FRV-U-16` | S | 3.7 | RSR | An expired session forces re-authentication and no submission is attempted silently |
| `REQ-TAX-028` | The system shall support global and per-return GST effective-date updates. | `FRV-U-17` | S | 3.3 | RSR | A rate change applies from its date globally, and a per-return override does not affect other returns |
| `REQ-TAX-029` | The system shall support tax-inclusive valuation for tobacco products at MRP. | `FRV-U-18` | C | P4 | RSR | An MRP-based item computes tax by the reverse method and never below the notified floor |
| `REQ-TAX-030` | The system shall generate e-Way Bills in bulk and honour a per-voucher exclusion flag. | `FRV-U-19` | S | 3.7 | RSR | A batch of N vouchers produces N payloads; an excluded voucher produces none and is recorded as excluded |
| `REQ-TAX-031` | The system shall compute the GSTR Annual return from the period data sets. | `FRV-U-20` | S | P4 | RSR | Annual turnover equals the sum of monthly returns and reconciles to the P&L |
| `REQ-TAX-032` | The system shall produce an HSN/SAC summary report. | `FRV-U-21` | S | 3.6 | RSR | HSN-wise quantity, value and tax reconcile to the sales register |
| `REQ-TAX-033` | The system shall record lower/zero deduction certificates (15G/15H, 197) and apply their override to deduction. | `FRV-U-22` | S | P4 | RSR | A valid certificate suppresses deduction for its scope only, with the certificate referenced on the transaction |
| `REQ-TAX-034` | The system shall generate Form 27Q for non-resident payments. | `FRV-U-23` | S | P4 | RSR | Non-resident payments appear in 27Q with the correct section and rate |
| `REQ-TAX-035` | The system shall classify deductee/collectee types and use the classification to select rate and threshold. | `FRV-U-24` | M | 3.3 | RSR | Changing a party's type changes the applicable section, rate and threshold. **Gate**: GAP-W4-03 records this as untested, and `REQ-TAX-013`/`014` depend on it |
| `REQ-TAX-036` | The system shall report TDS outstandings by section, deductee and period. | `FRV-U-25` | S | 3.6 | RSR | Outstanding liability equals deducted minus deposited, per section |
| `REQ-TAX-037` | The system shall produce e-TDS/e-TCS return files in the FVU-accepted format. | `FRV-U-26` | S | P4 | RSR | A generated file passes the validation utility with zero errors |

*Notes.* `REQ-TAX-005` and `REQ-TAX-007` are the two strongest statutory findings in the corpus and are the reason the module can be designed at all. `REQ-TAX-012` is `BL`, not because the capability is hard but because the record claims it without evidence. Two return-level requirements (`REQ-TAX-010`…`015`) rest on data captured before the Regular-scheme vouchers existed (`UC-13`) — see `IG-02` and §8.4.

### 5.9 M08 `BNK` — Banking & Reconciliation (20 requirements, 20 rows)

| REQ | Requirement | FRV | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-BNK-001` | The system shall maintain bank accounts as ledgers carrying account number, IFSC and branch, usable only as bank ledgers. | `FRV-W5-01` | M | 3.4 | VE | A ledger with bank details can be selected in a contra/receipt; one without cannot |
| `REQ-BNK-002` | The system shall maintain cheque books with a number range and track leaf usage. | `FRV-W5-02` | M | 3.4 | VE | A 100-leaf book issues sequential numbers and refuses a reused leaf |
| `REQ-BNK-003` | The system shall print cheques on pre-printed stationery with configurable dimensions and alignment per bank. | `FRV-W5-03` | M | 3.4 | **BL** | A printed cheque aligns within tolerance on a calibration sheet for each configured bank. **Blocked**: printing was disabled in the research environment and the cited evidence shows `Printed?: No` (`UC-04`) |
| `REQ-BNK-004` | The system shall post cheque payment vouchers that consume a cheque leaf and appear in the cheque register. | `FRV-W5-04` | M | 3.4 | VE | Two ₹5,000 payments consume two leaves and appear in the day book |
| `REQ-BNK-005` | The system shall present the cheque register in summary, range and instrument-wise hierarchy. | `FRV-W5-05` | M | 3.4 | VE | Drilling from summary to a leaf reaches the voucher that created it |
| `REQ-BNK-006` | The system shall allow altering a cheque's status (issued, cleared, cancelled, stopped) with an audited trail. | `FRV-W5-06` | M | 3.4 | OB | A status change is recorded with actor and time and is reflected in the register |
| `REQ-BNK-007` | The system shall generate a per-vendor payment advice covering the vouchers being paid. | `FRV-W5-07` | S | 3.4 | VE | An advice for ₹10,000 lists both constituent vouchers |
| `REQ-BNK-008` | The system shall manage post-dated cheques: creation, register, and no ledger effect before the date. | `FRV-W5-08` | S | 3.4 | **BL** | A post-dated cheque appears in the post-dated register, not in the bank ledger, before its date, and posts on its date. **Blocked**: only a summary screen was captured; no post-dated cheque was created (`UC-05`) |
| `REQ-BNK-009` | The system shall produce a BRS summary whose arithmetic satisfies: balance per bank = balance per books + unpresented withdrawals − uncredited deposits. | `FRV-W5-09` | M | 3.4 | **VP** | For a fixture with ₹1,000 books, ₹11,000 withdrawals and ₹12,000 deposits, the statement reconciles to the bank balance. **Verified at one captured point only (RR R2)** |
| `REQ-BNK-010` | The system shall persist reconciliation state — per-transaction value dates and matched/unmatched status — across save, exit and restart, without affecting general-ledger balances. | `FRV-W5-10` | M | 3.4 | **BL** | Reconcile five items, save, exit, restart: all five remain reconciled and the GL balance is unchanged. **Blocked**: the research's own 29-Nov session shows the state reverted with five items unreconciled (`UC-01`); see §7.2 and VAL-03 |
| `REQ-BNK-011` | The system shall support an opening BRS for items that existed before the books began, and shall carry them into expected-balance arithmetic. | `FRV-W5-11` | S | 3.4 | **BL** | A pre-books unpresented cheque entered in opening BRS changes the expected bank balance by its amount. **Blocked**: no opening item was entered (`UC-02`) |
| `REQ-BNK-012` | The system shall import bank statements in CSV, Excel, XML, CamT.053, MT940 and OFX with a configurable column mapping. | `FRV-W5-12` | M | 3.4 | OB | Each format imports a fixture; an unmappable column aborts with a stated reason and imports nothing |
| `REQ-BNK-013` | The system shall auto-match imported statement lines against book entries in progressive tiers and offer unmatched-voucher creation. | `FRV-W5-13` | M | 3.4 | DC | Tier 1–3 matching resolves the designed cases; the remainder are surfaceable as unmatched with a one-click voucher |
| `REQ-BNK-014` | The system shall generate a cheque deposit slip for a set of cheques, in printable form. | `FRV-W5-14` | S | 3.4 | **BL** | A slip listing three cheques totals correctly and prints. **Blocked**: only a bank-selection menu was captured (`UC-03`) |
| `REQ-BNK-015` | The system shall generate a cash deposit slip with a denomination breakdown that sums to the deposit. | `FRV-W5-15` | S | 3.4 | OB | Denominations 500×2 + 100×5 = 1,500 prints and matches the voucher |
| `REQ-BNK-016` | The system shall generate electronic payment files for host-to-host/bank upload. | `FRV-W5-16` | S | 3.7 | RS | A payment batch produces a bank-accepted file format for the configured bank |
| `REQ-BNK-017` | The system shall integrate with connected-banking APIs for balance enquiry and payment initiation. | `FRV-W9-06` | S | P4 | RS | A sandbox payment returns a status that is persisted against the voucher |
| `REQ-BNK-018` | Banking capability shall not be edition-gated; only external connectivity may be configuration-dependent. | `FRV-W5-17` | M | 3.4 | DC | Every banking requirement above is reachable in the lowest licensed edition (see `CR-02`) |
| `REQ-BNK-019` | The system shall present a Potential Matches Summary for reviewer-driven acceptance of suggested matches. | `FRV-U-28` | S | P4 | RSR | The summary lists suggestions with confidence and accepts/rejects in bulk |
| `REQ-BNK-020` | The system shall create multiple payment vouchers in one operation with bill-wise details per voucher. | `FRV-U-29` | S | P4 | RSR | A batch of five payments allocates to five different bills in one commit |

*Notes.* Banking is the module with the worst evidence-to-claim ratio in the corpus: five of fifteen recorded-verified rows are contradicted or unsupported (`UC-01`…`UC-05`), and four requirements are `BL`. Every `BL` here is a *printing or persistence* capability that cannot be inferred from a menu screenshot.

### 5.10 M09 `PAY` — Payroll & HR (29 requirements, 29 rows)

One requirement is `VE` (employee master). Everything else is observed, documented or unestablished. The chain is gated at **implementation** (§4.4, `IG-03`), not at design: all 29 requirements may be designed in package 3.5, and only the computed figures wait on a source of truth.

| REQ | Requirement | FRV | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-PAY-001` | The system shall enable payroll per company through a company-feature setting whose state persists across restart. | `FRV-W6-01` | M | 3.5 | **CF** | Payroll menus appear when enabled and disappear when disabled, and the state survives a restart. **Record state**: enablement was performed **manually by the project owner** (OA-01); persistence is not validated (VAL-10) |
| `REQ-PAY-002` | The system shall gate statutory payroll behind a child setting that is unavailable while payroll is disabled. | `FRV-W6-02` | M | 3.5 | **CF** | The statutory toggle is disabled and visibly so when payroll is off; enabling payroll makes it selectable |
| `REQ-PAY-003` | The system shall provide a payroll menu structure covering masters, transactions, reports and statutory functions. | `FRV-W6-03` | M | 3.5 | OB | Every payroll function is reachable from the payroll root in at most two levels |
| `REQ-PAY-004` | The system shall maintain earning pay heads (basic, HRA, conveyance, others) with calculation type and basis. | `FRV-W6-04` | M | 3.5 | OB | A pay head created persists in the pay-head list and is offered in salary structures |
| `REQ-PAY-005` | The system shall maintain statutory deduction pay heads (PF, ESI, professional tax) with their statutory linkage. | `FRV-W6-05` | M | 3.5 | OB | A statutory head cannot be edited in ways that break its statutory calculation |
| `REQ-PAY-006` | The system shall maintain employee masters with identity, bank, statutory identifiers and pay-related attributes. | `FRV-W6-06` | M | 3.5 | VE | Two employees persist and appear in the employee list with their identifiers |
| `REQ-PAY-007` | The system shall group employees into groups that can act as a primary cost centre. | `FRV-W6-07` | S | 3.5 | OB | Posting a payroll voucher allocates cost to the employee's group |
| `REQ-PAY-008` | The system shall maintain attendance and production types. | `FRV-W6-08` | M | 3.5 | OB | An attendance type is selectable on an attendance voucher and drives paid days |
| `REQ-PAY-009` | The system shall assign a salary structure (pay-head set with rates/formulae) to an employee and compute a gross from it. | `FRV-W6-09` | M | 3.5 | **BL** | An assigned structure produces a gross equal to the sum of its earning heads for a stated attendance. **Blocked**: GAP-W6-01 records that assignment was never configured, so no computed gross exists anywhere in the record |
| `REQ-PAY-010` | The system shall record attendance through vouchers affecting paid days. | `FRV-W6-10` | M | 3.5 | DC | An attendance voucher changes paid days for the period in the payroll run |
| `REQ-PAY-011` | The system shall create payroll vouchers that post salary cost to ledgers by pay head. | `FRV-W6-11` | M | 3.5 | OB | A payroll voucher posts one line per pay head and balances against the salary-payable control |
| `REQ-PAY-012` | The system shall auto-fill a payroll run from masters, structures and attendance for a selected period. | `FRV-W6-12` | M | 3.5 | **BL** | Auto-fill produces per-employee amounts that reconcile to the pay sheet. **Blocked**: the dialog was captured; no computed value was ever observed (GAP-W6-02) |
| `REQ-PAY-013` | The system shall produce a pay sheet for a period. | `FRV-W6-13` | M | 3.5 | OB | The pay sheet totals equal the payroll voucher total |
| `REQ-PAY-014` | The system shall produce a payslip per employee per period. | `FRV-W6-14` | M | 3.5 | OB | A payslip reproduces every pay head amount from the run and prints |
| `REQ-PAY-015` | The system shall produce an employee pay statement across periods. | `FRV-W6-15` | S | 3.5 | OB | The statement reconciles to the sum of the period payslips |
| `REQ-PAY-016` | The system shall provide a statutory reports menu covering PF, ESI, PT and Form 24Q. | `FRV-W6-16` | M | 3.5 | OB | Each statutory report is reachable and produces output consistent with the run |
| `REQ-PAY-017` | The system shall support overtime and bonus vouchers. | `FRV-W6-17` | S | 3.5 | DC | Overtime hours × rate appears as a distinct earning in the run |
| `REQ-PAY-018` | The system shall process arrears for prior periods without rewriting a posted run. | `FRV-W6-18` | S | 3.5 | DC | An arrear posts in the current period and references the origin period; the origin run is unchanged |
| `REQ-PAY-019` | The system shall deduct loan and salary-advance instalments with a running balance. | `FRV-W6-19` | S | 3.5 | DC | A ₹10,000 advance at ₹2,000/month clears in five runs and never over-deducts |
| `REQ-PAY-020` | The system shall produce a bank payment summary / salary advice for a payroll run. | `FRV-W6-20` | S | 3.5 | OB | The advice total equals net pay and lists each employee's bank account |
| `REQ-PAY-021` | The system shall compute EPF: 12% employee, 3.67% + 8.33% employer split, on the statutory wage base with the statutory ceiling. | `FRV-W6-21` | M | 3.5 | **BL** | For a stated wage, employee and employer contributions match a hand computation to the rupee, including the ceiling. **Blocked**: amounts were never computed (GAP-W6-02) |
| `REQ-PAY-022` | The system shall compute ESI: 0.75% employee, 3.25% employer, on the statutory wage ceiling with eligibility cut-off. | `FRV-W6-22` | M | 3.5 | **BL** | An eligible wage produces the correct split; a wage above the ceiling produces no contribution |
| `REQ-PAY-023` | The system shall compute professional tax by state slab, with the February adjustment where the state requires it. | `FRV-W6-23` | M | 3.5 | **BL** | A Gujarat employee's annual PT equals the statutory maximum across the year's slabs |
| `REQ-PAY-024` | The system shall compute salary TDS u/s 192 with the applicable regime, exemptions and proofs. | `FRV-W6-24` | M | 3.5 | **BL** | Annual tax for a stated CTC and declared investments matches a hand computation |
| `REQ-PAY-025` | The system shall generate Form 24Q quarterly return data from the payroll runs. | `FRV-W6-25` | M | 3.5 | **BL** | 24Q totals per employee equal the year's deducted TDS and reconcile to the ledger |
| `REQ-PAY-026` | The system shall generate PF/ESI e-returns and the ECR text file. | `FRV-W6-26` | S | P4 | RS | The ECR file validates against the EPFO format for a test establishment |
| `REQ-PAY-027` | The system shall maintain employee categories for reporting segmentation. | `FRV-W6-27` | C | 3.5 | DC | A category filters the pay sheet without affecting computation |
| `REQ-PAY-028` | The system shall support more than one payroll cost category, gated by company configuration. | `FRV-W6-28` | C | 3.5 | DC | Two cost categories produce separate payroll cost reports from one run |
| `REQ-PAY-029` | The system shall handle NPS/PRAN: employee and employer contributions, PRAN storage and the NPS report. | `FRV-U-27` | S | P4 | RSR | A PRAN is stored per employee and contributions appear in the NPS statement |

*Notes.* Six consecutive `BL` requirements (`009`, `012`, `021`–`025`) are the honest representation of the record: the payroll chain is broken at structure assignment and nothing downstream has ever produced an amount. The EPF/ESI/PT rates in `021`–`023` are statutory facts from the Acts, not research findings — they must be sourced from the statutes, not from the research documents.

### 5.11 M10 `RPT` — Reporting & Drill-Down (25 requirements, 26 rows)

| REQ | Requirement | FRV | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-RPT-001` | The system shall provide a drill-down model in which every balance sheet and P&L figure can be opened through successive levels to the voucher that produced it, with the path defined per statement structure. | `FRV-W7-02`, `FRV-W7-03` | M | 3.6 | **BL** | From a BS group total, drilling reaches ledger → voucher; the sum of drilled leaves equals the parent at every level. **Blocked**: research cites static statement screenshots, not multi-level navigation (RR R4); see §7.4 and VAL-16 |
| `REQ-RPT-002` | The system shall provide a stock summary drillable by group, item and batch. | `FRV-W7-04` | M | 3.6 | VI | Group → item → batch reaches a movement, and quantities reconcile upward |
| `REQ-RPT-003` | The system shall produce ratio analysis with the standard ratio set. | `FRV-W7-05` | C | 3.6 | DC | Every ratio's inputs are shown and recomputable by hand from the statements |
| `REQ-RPT-004` | The system shall provide a day book with multi-criteria filtering and both detailed and condensed views. | `FRV-W7-06` | M | 3.6 | VE | Filtering by voucher type, date and party returns the correct subset; condensed/detailed toggle preserves the total |
| `REQ-RPT-005` | The system shall provide cash book and bank book reports with running balances. | `FRV-W7-07` | M | 3.6 | VI | Closing balance equals the ledger balance for the same period |
| `REQ-RPT-006` | The system shall provide a ledger monthly summary with opening, movement and closing balance. | `FRV-W7-08` | M | 3.6 | VI | Monthly closings chain to the period closing and to the TB |
| `REQ-RPT-007` | The system shall provide outstandings reports with ageing buckets per party and per bill. | `FRV-W7-09` | M | 3.6 | DC | Buckets partition the outstanding amount with no overlap and no remainder |
| `REQ-RPT-008` | The system shall render cost centre and cost category summary reports from the cost postings owned by `ACC`. | `FRV-W7-10` | S | 3.6 | VI | Category summary equals the sum of its centres and the sum of their ledgers |
| `REQ-RPT-009` | The system shall provide movement analysis by party and by item. | `FRV-W7-11` | S | 3.6 | DC | Opening + inward − outward = closing for every analysed line |
| `REQ-RPT-010` | The system shall provide a single-window stock query showing position, value and movements for one item. | `FRV-W7-12` | S | 3.6 | DC | The query's position agrees with the stock summary to the unit |
| `REQ-RPT-011` | The system shall support comparative multi-column reporting across periods. | `FRV-W7-13` | S | 3.6 | DC | A three-period comparison shows the same lines aligned with correct period deltas |
| `REQ-RPT-012` | The system shall provide columnar sales and purchase registers. | `FRV-W7-14` | S | 3.6 | DC | Column totals agree with the corresponding voucher totals |
| `REQ-RPT-013` | The system shall support changing the report view and its basis of values (e.g. gross vs net, inclusive vs exclusive). | `FRV-W7-15` | S | 3.6 | DC | Switching basis changes displayed values consistently without changing the underlying data |
| `REQ-RPT-014` | The system shall support range filtering and value filtering on any report. | `FRV-W7-16` | M | 3.6 | DC | A range filter excludes out-of-range rows and the total updates accordingly |
| `REQ-RPT-015` | The system shall provide exception reports: negative stock, negative ledgers, overdue receivables/payables, and cancelled/post-dated/optional voucher registers. | `FRV-W7-20` | S | 3.6 | DC | Each exception lists exactly the records meeting its predicate, verified against a seeded fixture |
| `REQ-RPT-016` | The system shall provide the inventory report suite: stock summary, godown summary, batch vouchers/summary, movement, ageing, reorder status and order outstandings. | `FRV-W3-21` | M | 3.6 | VE | Every report in the suite agrees with the stock ledger for the same period |
| `REQ-RPT-017` | The system shall produce Schedule III Division I financial statements in an exportable format. | `FRV-W9-08` | S | 3.7 | DC | The generated statement maps every TB line to a Schedule III head with no unmapped residual |
| `REQ-RPT-018` | The system shall provide a statistics report summarising masters, vouchers and volumes. | `FRV-U-30` | C | P4 | RSR | Counts reconcile to the underlying tables for a seeded fixture |
| `REQ-RPT-019` | The system shall produce a cash flow statement classified into operating, investing and financing activities. | `FRV-U-31` | M | P4 | RSR | Net change in cash equals the cash-book movement, and every line is classified |
| `REQ-RPT-020` | The system shall produce a funds flow statement showing working-capital changes. | `FRV-U-32` | M | P4 | RSR | Sources equal applications and the statement ties to the balance-sheet movement |
| `REQ-RPT-021` | The system shall provide group summary and group vouchers reports. | `FRV-U-33` | S | 3.6 | RSR | A group summary equals the sum of its ledgers; group vouchers lists their postings |
| `REQ-RPT-022` | The system shall provide a stock transfers register. | `FRV-U-34` | S | 3.6 | RSR | Every stock-journal transfer appears once, with source and destination godown |
| `REQ-RPT-023` | The system shall provide a physical stock register showing counts, differences and their postings. | `FRV-U-35` | S | 3.6 | RSR | Each physical-stock voucher appears with its variance and valuation |
| `REQ-RPT-024` | The system shall report negative ledger balances as an exception. | `FRV-U-36` | S | 3.6 | RSR | Only ledgers with a balance contrary to their nature are listed |
| `REQ-RPT-025` | The system shall provide data analysis and voucher verification reports for integrity checking. | `FRV-U-37` | S | P4 | RSR | A seeded defect (unbalanced voucher, orphan allocation) is detected and named |

*Notes.* `REQ-RPT-001` is the module's foundation and is `BL`: no multi-level drill was ever demonstrated. Building RPT without deciding the drill contract first would produce reports that cannot satisfy it later. `VAL-16` is a design decision, not a Tally experiment — it can close without Tally.

### 5.12 M11 `IOX` — Interoperability (9 requirements, 10 rows)

| REQ | Requirement | FRV | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-IOX-001` | The system shall expose an XML-over-HTTP listener accepting envelope/header/body requests for master export and master/voucher import. | `FRV-W8-01` | S | 3.7 | DC | A well-formed envelope returns a well-formed response; a malformed one returns a structured error and no partial write |
| `REQ-IOX-002` | The system shall produce a master export envelope with the full master attribute set. | `FRV-W8-02` | S | 3.7 | DC | Exported masters re-import into an empty company with zero loss of attributes |
| `REQ-IOX-003` | The system shall accept master import envelopes for groups, ledgers and stock items. | `FRV-W8-03` | S | 3.7 | DC | A batch of N masters imports atomically; a failure names the offending line and imports none |
| `REQ-IOX-004` | The system shall accept voucher import envelopes for accounting and item invoices, honouring the deemed-positive sign convention. | `FRV-W8-04` | S | 3.7 | DC | An imported voucher produces the same postings as the equivalent UI entry, including the debit/credit sign |
| `REQ-IOX-005` | The system shall return a response contract distinguishing created, altered and per-line errors. | `FRV-W8-05` | S | 3.7 | DC | Created, altered and line-error responses are distinguishable and machine-parseable |
| `REQ-IOX-006` | The system shall expose a read-only SQL surface (ODBC/JDBC-compatible) over documented relational views. | `FRV-W8-06`, `FRV-W8-07` | S | 3.7 | DC | A BI tool connects read-only and a documented query returns the same totals as the equivalent report |
| `REQ-IOX-007` | The system shall import masters from a file (batch operation). | `FRV-W8-08` | S | 3.7 | DC | A file of 100 masters imports in one operation with a per-row result summary |
| `REQ-IOX-008` | The system shall import transactions from a file (batch operation). | `FRV-W8-09` | S | 3.7 | DC | A voucher file imports atomically with duplicate-number rejection |
| `REQ-IOX-009` | The system shall export any report to Excel, PDF, JSON, HTML and CSV with byte-stable output for an unchanged data set. | `FRV-W8-10` | M | 3.7 | **DG** | Two sequential exports of the same data are identical; each format opens in its target consumer. **Contradicted**: no export artifact exists in the corpus (`UC-07`); VAL-08 |

*Notes.* All nine are `DC` or worse. The XML/ODBC contracts are documented from the vendor specification and are internally coherent, but **no socket was ever opened, no DSN installed, and no payload sent** (GAP-W8-01/02). Building these is specification work with compatibility testing, not reproduction of observed behaviour.

### 5.13 M12 `DMG` — Data Management & Diagnostics (5 requirements, 5 rows)

| REQ | Requirement | FRV | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-DMG-001` | The system shall back up a company to a single restorable artifact with an integrity manifest, taken at a transactionally consistent point. | `FRV-U-04` | M | 3.1 | RSR | A backup of a 100k-voucher company taken under concurrent posting restores to an identical checksum on a clean instance |
| `REQ-DMG-002` | The system shall restore a backup, validating integrity before replacing data, and refusing a corrupt or foreign artifact. | `FRV-U-05` | M | 3.1 | RSR | A truncated artifact is refused with a stated reason and the existing data is untouched |
| `REQ-DMG-003` | The system shall split company data by period, producing two companies whose combined postings equal the original. | `FRV-U-06` | S | P4 | RSR | Post-split balances chain to the pre-split closing; no orphan references |
| `REQ-DMG-004` | The system shall repair/rebuild data structures and report what was repaired. | `FRV-U-07` | S | P4 | RSR | A deliberately corrupted index is rebuilt and the integrity report lists the affected objects |
| `REQ-DMG-005` | The system shall synchronise company data across branches with conflict detection and resolution. | `FRV-W9-09` | C | P4 | DC | Two branches converge to identical data after a sync cycle; a conflicting edit is surfaced, not silently overwritten |

*Notes.* Four of five requirements are Part B: this module has essentially no research behind it. **v1.1 moves backup and restore from last to first**: they are designed in package 3.1 and built in 4.1 (§4.6), because a recoverability guarantee that arrives after the schema stabilises is a retrofit. Split, repair and sync remain late — they genuinely depend on a settled schema, and none of them is a precondition for the others.

### 5.14 M13 `DOC` — Documents, Printing & Dispatch (4 requirements, 4 rows)

| REQ | Requirement | FRV | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-DOC-001` | The system shall provide a print-template engine supporting multiple logos and addresses, watermarks, headers/footers, terms and conditions, colour/font themes, and a default template per voucher type. | `FRV-U-38` | M | 3.7 | RSR | Each template feature is independently switchable and renders correctly for a voucher; a per-type default applies on first print |
| `REQ-DOC-002` | The system shall support auto-wrap of long text, a configurable default export path and a default export format. | `FRV-U-39` | S | 3.7 | RSR | An over-long description wraps without truncation; export honours the configured path and format |
| `REQ-DOC-003` | The system shall dispatch documents by e-mail using OAuth2 against the user's mail provider. | `FRV-U-40` | S | 3.7 | RSR | A document is sent from the user's own mailbox with an OAuth2 token and no password stored |
| `REQ-DOC-004` | The system shall dispatch documents over WhatsApp Business messaging. | `FRV-W9-07` | C | P4 | DC | A document dispatch returns a message ID that is recorded against the voucher |

*Notes.* The print-template engine (`REQ-DOC-001`) is the single largest unregistered surface in the parity target — a large capability with no register row at all — and it could not be researched because printing was blocked in the EDU (`FRV-W2-25`).

### 5.15 X02 `API` — API Surface (3 derived requirements)

| REQ | Requirement | Source | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-API-001` | The system shall expose a documented HTTP API for masters, vouchers and reports, using the same command façade as the desktop client. | H §6.7, P1 §5 | M | 3.7 | — | Every API write produces the same audit event and same postings as the equivalent UI action |
| `REQ-API-002` | The API shall authenticate, authorise per role, and scope every request to a company; no request may address a company the caller is not entitled to. | H §4.6, `REQ-SEC-001` | M | 3.7 | — | A token for company A addressing company B is refused and logged |
| `REQ-API-003` | The API shall be idempotent for retried writes using a client-supplied request key. | `REQ-ACC-011`, `REQ-IOX-004` | S | 3.7 | — | Replaying a create with the same key produces one record, not two |

### 5.16 X03 `MOB` — Mobile Client (2 derived requirements)

| REQ | Requirement | Source | Pri | Ph | State | Acceptance criterion |
|:--|:--|:--|:--:|:--:|:--:|:--|
| `REQ-MOB-001` | The mobile client shall present receivables/payables outstandings with ageing and party drill-down. | H §6.7 | S | 3.7 | — | Mobile figures agree with `REQ-RPT-007` on the same data at the same instant |
| `REQ-MOB-002` | The mobile client shall support approval actions on documents routed to the user, with an audited decision. | H §6.7 | S | 3.7 | — | An approval on mobile produces the same audit event as one on desktop |

---

## 6. Non-Functional Requirements

Quality attributes are separated from function deliberately: none of these is a feature a user opens, and all of them constrain how the functional requirements may be built.

### 6.1 Integrity — `NFR-INT`

| ID | Requirement | Metric / assertion | Verification | State |
|:--|:--|:--|:--|:--:|
| `NFR-INT-01` | Every committed transaction shall satisfy Σ debits ≡ Σ credits within a single database transaction; the invariant shall be enforced in the database, not only in application code. | Zero unbalanced commits under fault injection and concurrent load | Rejection test + forced mid-commit failure | VE (basis) |
| `NFR-INT-02` | The audit trail shall be append-only: no update, no delete, no administrative bypass. Every create/alter/cancel writes a field-level delta before the change becomes visible. | 100% of mutations produce exactly one event; 0 successful UPDATE/DELETE on the audit store | Constraint test + attempted tamper test | DC |
| `NFR-INT-03` | A failed command shall leave no partial state: no orphan voucher line, no half-posted stock movement, no ledger updated without its counterpart. | 0 orphans after a suite of injected failures at each stage | Crash-point matrix | VE (basis) |
| `NFR-INT-04` | Alter/cancel/delete shall preserve referential integrity: a record referenced by a posted transaction cannot be deleted, only deactivated. | 0 dangling foreign keys; deletion of a referenced master is refused with the referencing record named | Constraint test | VE (basis) |
| `NFR-INT-05` | **Mandatory audit records shall be written in the same database transaction as the financial transaction they describe.** If the audit write fails, the financial transaction fails and nothing is committed. There shall be no path — batch, import, migration, repair or administrative — that commits a financial change without its audit record. | 0 financial commits without a matching audit event, under fault injection at every stage; a forced audit-write failure rolls back the posting | Fault-injection matrix on both providers | DC |

### 6.2 Data & persistence — `NFR-DAT`

| ID | Requirement | Metric / assertion | Verification | State |
|:--|:--|:--|:--|:--:|
| `NFR-DAT-01` | The same domain model shall run on SQLite (single-user/offline) and PostgreSQL (multi-user) with identical semantics, including decimal arithmetic, transaction isolation and concurrency behaviour. | One conformance suite passes on both providers; no provider-specific branch in domain code | Dual-provider test run in CI | — |
| `NFR-DAT-02` | Each command shall execute in exactly one transactional scope spanning every module it touches; no distributed transaction, no compensating saga for posting. | One transaction per posting command, asserted by instrumentation | Instrumentation test | — |
| `NFR-DAT-03` | Backup artifacts shall carry a manifest whose checksum is verified on restore, and a restore shall never partially replace data. | A corrupted artifact is refused; a valid one restores to an identical checksum | Round-trip and corruption test | — |
| `NFR-DAT-04` | The schema shall be versioned and migratable forward without data loss, with the migration path tested against a populated pre-migration database. | Every migration runs on a seeded prior-version fixture | Migration test per release | — |
| `NFR-DAT-05` | **Recoverability is a design property, not a later feature.** Every schema version shall be backed up at a transactionally consistent point, restored with integrity verified, and every migration shall be reversible or accompanied by a restore path. No release may ship a data shape that the shipped backup/restore cannot round-trip. | For every supported schema version: backup → restore → checksum equality; every migration has a tested restore path | Round-trip test per version, run in CI from increment 4.1 onward | — |

### 6.3 Security — `NFR-SEC`

| ID | Requirement | Metric / assertion | Verification | State |
|:--|:--|:--|:--|:--:|
| `NFR-SEC-01` | Company data shall be protected at rest under a policy set by architectural review (D-07): cipher, key derivation, rotation, custody and recovery are decided there, and the data shall be unreadable without the master credential under whatever policy is selected. | No readable domain content in the data files without the master credential | Inspection + no-credential-open test | DC — policy pending D-07 |
| `NFR-SEC-02` | Authentication and authorisation shall be enforced identically on desktop, web, API and mobile; every command checks the same policy object, and sessions shall lock after configured inactivity. | No command reachable without a policy check; lockout honoured on every client | Policy-coverage test (assert every command is decorated/registered) | OB |
| `NFR-SEC-03` | No secret, token, key or password shall appear in logs, exports, error messages or client assets. | Zero secret-pattern hits in a full log/export capture | Static scan + runtime log capture | — |

### 6.4 Statutory compliance — `NFR-CMP`

| ID | Requirement | Metric / assertion | Verification | State |
|:--|:--|:--|:--|:--:|
| `NFR-CMP-01` | Statutory rates, thresholds and section references shall be effective-dated data, never code constants, and historic postings shall never be recalculated by a rate change. | Changing a rate changes no posted voucher | Effective-date fixture | VE (basis: FRV-W4-06) |
| `NFR-CMP-02` | The tax schema shall support dual mapping: legacy 1961-Act sections for historical books and 2025-Act taxonomy for FY 2026-27 onward, resolved by transaction date. | A FY 2025-26 and a FY 2026-27 transaction report under their own Acts from one schema | Dual-period fixture | DC |

### 6.5 Performance — `NFR-PRF`

These are **targets, not measurements**. Nothing in the research record measures any TallyPrime performance figure, so no target below is a parity claim; each is to be ratified by the owner (VAL-18).

| ID | Requirement | Target | Verification | State |
|:--|:--|:--|:--|:--:|
| `NFR-PRF-01` | Voucher posting shall sustain interactive entry plus batch import. | ≥ 20 vouchers/s single-threaded, ≥ 200/s batched, on the reference machine | Load test | — |
| `NFR-PRF-02` | A primary report over a 100,000-voucher company shall render within one second at the 95th percentile. | p95 ≤ 1,000 ms | Benchmark | — |
| `NFR-PRF-03` | One drill-down level shall resolve within 300 ms at the 95th percentile. | p95 ≤ 300 ms | Benchmark | — |
| `NFR-PRF-04` | Concurrent multi-user operation shall remain correct and responsive on PostgreSQL. | 25 concurrent users, 0 lost updates, p95 under NFR-PRF-02 | Concurrency test | — |

### 6.6 User experience — `NFR-UX`

| ID | Requirement | Metric / assertion | Verification | State |
|:--|:--|:--|:--|:--:|
| `NFR-UX-01` | Every capability shall be reachable by keyboard alone; no function shall require a pointing device. | 100% of commands have a keyboard path; 0 mouse-only controls | Command-coverage audit against the command registry | VE (basis: FRV-W1-06) |
| `NFR-UX-02` | Keyboard bindings shall match the parity target's documented set (P1 §6), with a single source of truth shared by all clients. | Every binding in P1 §6 resolves to exactly one command per context | Shortcut-parity test | VE (basis: FRV-W7-18) |
| `NFR-UX-03` | Web and mobile surfaces shall meet WCAG 2.1 AA for contrast, focus visibility and labelling. | Automated audit reports 0 A/AA violations | Accessibility scan | — |

### 6.7 Interoperability — `NFR-IOP`

| ID | Requirement | Metric / assertion | Verification | State |
|:--|:--|:--|:--|:--:|
| `NFR-IOP-01` | The XML listener shall accept the documented envelope structure and reject malformed input without partial writes; the port shall be configurable (default 9000). | Conformance suite over the documented envelope | Conformance test | DC |
| `NFR-IOP-02` | The SQL surface shall be strictly read-only and shall expose only documented views; no write path shall exist through it. | A write attempt is refused at the connection level | Negative test | DC |

### 6.8 Operability — `NFR-OPS`

| ID | Requirement | Metric / assertion | Verification | State |
|:--|:--|:--|:--|:--:|
| `NFR-OPS-01` | The system shall be diagnosable in the field: structured logs with correlation IDs, a data-integrity report, and the ability to export a diagnostic bundle that contains no business secrets. | An incident is reconstructable from the bundle alone | Drill | — |

### 6.9 Legal — `NFR-LEG`

| ID | Requirement | Metric / assertion | Verification | State |
|:--|:--|:--|:--|:--:|
| `NFR-LEG-01` | No statutory rule shall be implemented from secondary reasoning. Each statutory rule (sections, rates, thresholds, effective dates, return schema) shall be traceable to a primary source — the Act, the Rule, the notification or the portal schema — or it shall not ship. | 100% of statutory constants cite a primary source with an effective date | Source-citation audit | **BL** for `REQ-TAX-019` (VAL-17) |

---

## 7. Capabilities Treated as Not Fully Verified

Four domains carry a status that a naive reading of the research would overstate. This section is the authoritative treatment; where it conflicts with a `VF` rating in FR or with an "accepted" verdict in RR, **this section governs Phase 3 design**.

**A `BL` state here does not stop design.** Each subsection states a design stance that can be adopted without any further Tally evidence; the open behaviour question is recorded as an implementation or acceptance gate (`IG`, `AG` in §8.4), never as a prohibition on architecture.

### 7.0 Owner attestation OA-01 — payroll enablement

> **OA-01 (recorded 29 Nov 2026).** The project owner states that payroll enablement (`Maintain Payroll`, and its statutory child) was performed **manually, by the owner, in TallyPrime** — not by the automation harness, which remains disabled (the `STOP` sentinel is still active). The *persistence* of that enabled state has **not** been validated: no restart-and-verify step was performed, and no artifact records the post-restart value.
>
> **Status of this input.** OA-01 is a project-owner attestation, not frozen research evidence. It resolves the *action* — the toggle was set by a human — but it does not resolve the conflict recorded as `CF` in `FRV-W6-01`/`FRV-W6-02` (W1 recorded `No`; W6 register B claimed "enabled and saved" with no screenshot), and it does not establish that the value survived. The frozen record keeps its `CF`; this baseline records the operational state as **enabled by owner, persistence pending (VAL-10)**.
>
> **Consequence for Phase 3.** Payroll is *reachable* in the reference company, which is what makes a payroll research pass possible at all. It is not *verified*.

### 7.1 Inventory valuation mathematics

**Claim in the record.** `FRV-W3-17` — all 14 valuation methods functionally verified, "all 14 reconciled to manual math" (`VF`). RR R1 confirmed the 14 artifacts exist and accepted the rating with an image-content caveat.

**What is actually supported.** Fourteen named artifacts exist on disk for 27 Nov 2026, plus the method-list capture. The method names and the selection behaviour were exercised.

**What is not.** No independent re-derivation of any method's arithmetic exists — in the research or in the review. The screenshots were never OCR'd or recomputed. Method semantics that matter for an engine — FIFO layer consumption under backdated and altered transactions, LIFO under negative stock, standard-cost variance handling, average-cost recalculation timing — are not described anywhere in the corpus.

**Phase 3 stance.** `VP`, not `VE`. The valuation engine is specified from the accounting definition of each method and proved by independently derived fixtures, not by matching Tally. Where Finvia's method behaviour must differ from Tally's (e.g. layer recalculation on backdating), the divergence is **documented as a decision**, not silently inherited.

**Gate**: `DG-03` (design freeze). **Validation**: VAL-15 (can close without Tally).

### 7.2 BRS persistence and value-date independence

**Claim in the record.** `FRV-W5-10` — manual BRS value-date reconciliation, persisted (`VF`). H §4.3 elevates "value dates stored per transaction without altering GL balances" to one of three sound architectural discoveries.

**What is actually supported.** The reconciliation arithmetic in one captured state (`FRV-W5-09`, 28 Nov): ₹1,000 books, ₹11,000 withdrawals, ₹12,000 deposits reconciled. RR R2 confirms that much.

**What is not.** Persistence. The research's own 29-Nov live session shows the reconciliation reverted with five items unreconciled (`UC-01`). The "session independence" claim in H §4.3 is therefore **not an observed invariant** — it is a design intention that the record simultaneously contradicts. Three further BRS capabilities (`FRV-W5-11` opening BRS, `FRV-W5-03` cheque printing, `FRV-W5-14` deposit slips, `FRV-W5-08` post-dated cheques) rest on menu or form captures.

**Phase 3 stance.** `VP` for arithmetic, `BL` for persistence. Rather than reproduce an ambiguous behaviour, Finvia models reconciliation as a **first-class persisted aggregate** (statement, matched items, per-transaction value dates) that is structurally separate from the general ledger. The "GL is unaffected" property then holds *by construction* — there is no code path from reconciliation to a posting — instead of being a behaviour to be observed.

**Gate**: `IG-04` (implementation). **Validation**: VAL-03, VAL-04, VAL-05, VAL-06.

### 7.3 Payroll calculation and enablement

**Claim in the record.** Payroll `Functionally Verified` in register B (`W6-completion-report.md` §4), with EPF/ESI/PT rates documented and Form 24Q generated.

**What is actually supported.** Two employee masters persisted (`FRV-W6-06`, the module's only `VE`). Menus and forms exist. Enablement is now attested as performed manually (OA-01).

**What is not.** That any amount was ever computed. Salary-structure assignment — the precondition for auto-fill — was never configured (GAP-W6-01); auto-fill's dialog was captured but no computed value was observed (GAP-W6-02); EPF/ESI/PT/TDS were never computed; Form 24Q's structure was observed, not generated. Enablement persistence is unvalidated. Six consecutive requirements are `BL` (§5.10).

**Phase 3 stance.** `BL` for the computation chain. Statutory rates are taken from the EPF Scheme, the ESI Act and the state PT schedules, not from the research documents, and each computation is unit-tested against a hand-computed fixture before any UI is attached. A payroll run is modelled as an **immutable, reproducible record** (inputs + rule version → outputs), so a later rate change cannot silently alter a posted run.

**Gate**: `DG-04` (design) and `IG-03` (implementation). **Validation**: VAL-09, VAL-10.

### 7.4 Report drill-down

**Claim in the record.** Balance sheet and P&L drill-down `Functionally Verified` (`FRV-W7-02`, `FRV-W7-03`), eight reporting capabilities verified indirectly.

**What is actually supported.** Day Book with filters (`FRV-W7-06`, genuinely exercised), the shortcut engine (`FRV-W7-18`), stock-summary and ledger structures as observed in other workstreams. RR R4 found only three W7-local verifications, one of them half-supported.

**What is not.** Any demonstrated multi-level navigation. The cited artifact for BS drill-down is a static statement screenshot. No drill path, no leaf-to-parent reconciliation, no depth beyond one level was ever shown.

**Phase 3 stance.** `BL` for the drill model. The drill contract is a **design decision**: each report declares a hierarchy and a leaf query; every level must satisfy "parent = Σ children" as an asserted property; the path is metadata, not hard-coded navigation. This can be decided and tested without Tally.

**Gate**: `DG-02` (design freeze). **Validation**: VAL-16 (closes without Tally).

### 7.5 Consolidated stance

| Domain | Registry claim | Baseline state | What Phase 3 may assume | What it may not assume |
|:--|:--|:--:|:--|:--|
| Inventory valuation | 14/14 verified (`VF`) | **`VP`** | The method set exists and is selectable | That any method's arithmetic is correct or that Tally's layer semantics are known |
| BRS persistence | Persisted (`VF`) | **`VP` / `BL`** | Arithmetic reconciles in one static state | That reconciliation survives a session, or that value-date independence was ever observed |
| Payroll calculation | Verified (register B) | **`BL`** (enablement `CF` + OA-01) | Masters and menus exist; payroll is enabled manually | That any statutory amount was computed exactly once |
| Report drill-down | Verified (`VF`/`VF~`) | **`BL`** for the drill model | Day Book filters and shortcut behaviour | That multi-level drilling exists in the parity target as observed |

---

## 8. Acceptance Criteria and Outstanding Validation

### 8.1 Definition of done for this baseline

| # | Criterion | Met |
|:--|:--|:--:|
| 1 | All 219 registry entries classified and homed | ✔ (§3) |
| 2 | Zero product capabilities removed; 40 backlog capabilities carried | ✔ (§9) |
| 3 | Every functional requirement states an acceptance criterion | ✔ (§5) |
| 4 | Functional and non-functional requirements separated | ✔ (§5, §6) |
| 5 | The four unsupported domains quarantined with an explicit stance | ✔ (§7) |
| 6 | Payroll enablement recorded as manually performed, persistence pending | ✔ (OA-01, `REQ-PAY-001`) |
| 7 | Technology stack unchanged, with no requirement implying a change | ✔ (§11) |
| 8 | Every open validation mapped to the requirement and phase it blocks | ✔ (§8.3, §8.4) |
| 9 | No frozen document, Tally instance, automation or code touched | ✔ (header) |

### 8.2 Module exit criteria

| Module | A module is "done" when |
|:--|:--|
| `PLT` | Company isolation, period lock and an immutable audit event are demonstrated for every mutation, and F11 state survives restart |
| `SEC` | Access control is enforced on every command and vault encryption passes the no-password-open test |
| `ACC` | The double-entry invariant holds under fault injection, and TB/BS/P&L agree for a seeded company |
| `INV` | Quantity and value are conserved over a full movement fixture, and each valuation method matches an independent expected value |
| `MFG` | Consumed = produced + scrap + closing for every job-work and manufacturing scenario |
| `ORD` | Ordered = delivered + outstanding + closed for every order, including pre-closure |
| `TAX` | Every rate/threshold is effective-dated and cited; each computed tax matches a hand calculation per regime |
| `BNK` | Reconciliation state survives restart; the BRS arithmetic is asserted; no BRS code path writes a ledger balance |
| `PAY` | A payroll run is reproducible from its inputs, and every statutory amount matches a hand-computed fixture |
| `RPT` | Parent = Σ children at every drill level, for every report that declares a hierarchy |
| `IOX` | Import is idempotent and atomic; export is byte-stable and opens in its consumer |
| `DMG` | Backup/restore round-trips to an identical checksum; a corrupt artifact is refused without data loss |
| `DOC` | Every template feature is independently switchable and renders correctly |
| `UIK` | Shortcut parity and keyboard-only reachability pass for the full command registry |
| `API`/`MOB` | Every write is company-scoped, authorised and idempotent; mobile figures agree with the desktop report |

### 8.3 Validation register

`VAL-01`…`VAL-14` correspond to `FRV-REV-01`…`FRV-REV-14` (FR §10). `VAL-15`…`VAL-18` are added by this baseline; three of them close without Tally.

| VAL | Question to close | Closes | Needs Tally? | Blocks |
|:--|:--|:--|:--:|:--|
| `VAL-01` | Re-run the six regression checkpoints with numerical assertions rather than screenshots | `UC-14` | Yes | Confidence in W4 evidence as a whole |
| `VAL-02` | Regenerate GSTR-1/3B after the Regular-scheme vouchers and re-capture table mappings | `UC-13`, F-08 | Yes | `REQ-TAX-010`…`015` return-level claims; `IG-02` |
| `VAL-03` | Reconcile matches, save, exit, restart: does BRS state persist? | `UC-01` | Yes | `REQ-BNK-010`; `IG-04` |
| `VAL-04` | Enter one pre-books unpresented cheque in opening BRS and reconcile it | `UC-02` | Yes | `REQ-BNK-011` |
| `VAL-05` | Generate one cheque deposit slip and one cash deposit slip | `UC-03`, `UC-04` | Yes | `REQ-BNK-014`, `REQ-BNK-015` |
| `VAL-06` | Create a post-dated cheque, view it in the register, confirm no ledger impact | `UC-05` | Yes | `REQ-BNK-008` |
| `VAL-07` | Set a vault password on a disposable company; confirm encryption and loss of access | `UC-08` | Yes | `REQ-SEC-003`; `NFR-SEC-01` |
| `VAL-08` | Export one JSON, one Excel and one PDF to disk; record digests | `UC-07` | Yes | `REQ-IOX-009`; `IG-01` |
| `VAL-09` | Configure a salary structure, run auto-fill on a licensed date, assert PF/ESI/PT amounts | GAP-W6-02 | Yes | `REQ-PAY-009`, `012`, `021`–`025`; `IG-03` |
| `VAL-10` | Confirm payroll enablement persists across a restart and record the persisted value | `CF` (W6-01/02), OA-01 | Yes | `REQ-PAY-001`, `002`; `IG-03` |
| `VAL-11` | Ratify the 28-capability W6 merge or supply a corrected single register | F-04 | No | Traceability hygiene only (already mitigated by FRV IDs) |
| `VAL-12` | Research the 40 Part B capabilities — at minimum interest, cash flow, funds flow, backup/restore/split, print templates | §9 | Partly | The 40 `RSR` requirements |
| `VAL-13` | Republish the coverage table from the baseline; retire 138 and 148 | F-01, F-03 | No | Reporting accuracy |
| `VAL-14` | Repoint H to `W3-completion-report.md`; add the missing `CHECKPOINT.md` | F-12 | No | Record integrity |
| `VAL-15` | Derive independent expected values for every valuation method and prove the engine against them | RR R1, §7.1 | **No** | `REQ-INV-009`; `DG-03` |
| `VAL-16` | Decide and specify the drill contract (hierarchy metadata, leaf query, parent = Σ children) and prove it on a seeded fixture | RR R4, §7.4 | **No** | `REQ-RPT-001`; `DG-02` |
| `VAL-17` | Independent legal review of the 206C(1H) omission and the 1961→2025 Act mapping, with primary citations and an effective-date matrix | §7.3, `NFR-LEG-01` | **No** | `REQ-TAX-019`; `IG-05` |
| `VAL-18` | Ratify the performance targets in `NFR-PRF` (they are proposals, not parity figures) | §6.5 | No | Release acceptance criteria |

### 8.4 Gates — design, implementation and acceptance

v1.0 used one gate family, which conflated three different questions and had the side effect of treating an open Tally behaviour as a prohibition on architecture. Three families replace it.

**Design gates (`DG`) close by architectural decision and never require Tally.** A design gate holds a *design decision* open; it does not stop design work from proceeding around it.

| Gate | Design question | Closes by | Blocks (design freeze) |
|:--|:--|:--|:--|
| `DG-01` | Persistence topology — one database with company-scoped rows, or a database per company | **D-06** decision recorded with its consequences for isolation, backup, restore and scale | Schema freeze in package 3.1 |
| `DG-02` | The drill contract — hierarchy metadata, leaf query, parent = Σ children | `VAL-16` closed on a seeded fixture | `REQ-RPT-001` design; package 3.6 |
| `DG-03` | Valuation-method semantics and the method-change procedure | `VAL-15` expected values plus the `REQ-INV-016` procedure | `REQ-INV-009`, `REQ-INV-016` design; package 3.2 |
| `DG-04` | Payroll rule-set source and the reproducible run model | Rule set cited to primary legislation; run model specified | `REQ-PAY-012`, `021`–`025` design; package 3.5 |
| `DG-05` | Encryption, key derivation, rotation, custody and recovery policy | **D-07** decision recorded | `REQ-SEC-003`; `NFR-SEC-01` |
| `DG-06` | Audit persistence, retention and immutability mechanism | `NFR-INT-02`/`05` mechanism specified, including the atomicity boundary | `REQ-PLT-013`; package 3.1 |
| `DG-07` | Backup, restore and integrity mechanism | Consistent-point backup, manifest and restore validation specified | `REQ-DMG-001`/`002`; package 3.1 |

**Implementation gates (`IG`) close before the corresponding code is written.**

| Gate | Question | Closes by | Blocks (implementation) |
|:--|:--|:--|:--|
| `IG-01` | Export fidelity | `VAL-08` closed, **or** the format specified and validated against its consumer independently | `REQ-IOX-009` |
| `IG-02` | Return table mappings | `VAL-02` closed, **or** generators built from the GSTN schema with per-table assertions | `REQ-TAX-010`…`015` return-level detail — the computation itself is `VE` and proceeds |
| `IG-03` | Payroll statutory computation | `VAL-09`, `VAL-10` closed | `REQ-PAY-009`, `012`, `021`–`025` |
| `IG-04` | BRS persistence and instrument output | `VAL-03`…`VAL-06` closed, **or** the owner authorises first-principles semantics (D-01) | `REQ-BNK-003`, `008`, `010`, `011`, `014` |
| `IG-05` | Statutory legal basis | `VAL-17` closed with primary citations | `REQ-TAX-019` |

**Acceptance gates (`AG`) close before a requirement is accepted, and they govern claims.**

| Gate | Acceptance question | Passes when |
|:--|:--|:--|
| `AG-01` | Is the data actually safe? | Σ debits ≡ Σ credits under fault injection; every financial commit carried its audit record or failed as a unit (`NFR-INT-05`); backup → restore round-trips to an identical checksum |
| `AG-02` | Is the statutory figure actually right? | Every rate, threshold and section cites a primary source with an effective date, and every computed amount matches a hand-computed fixture |
| `AG-03` | May we claim parity here? | A parity claim is made only where a source of truth exists — `VE`, or a recorded decision with documented divergence (D-04). A `BL`, `DC`, `OB`, `RS`, `CF`, `DG` or `RSR` requirement carries **no** parity claim, whatever was built |

**Two rules replace the single rule in v1.0.**

1. **No unverified behaviour blocks architecture.** If a design gate cannot close on evidence, it closes on a recorded decision (D-01…D-07). The consequence is a withheld parity claim (`AG-03`), not a stalled design.
2. **Gates are not bypassed by lowering a state.** A requirement becomes `VE` only when its acceptance criterion passes against a stated source of truth; a waived gate upgrades nothing.

---

## 9. Requirements Backlog — The 40 Missing Capabilities

Every Part B capability is a requirement. None is marked optional, deferred out of scope, or dropped. Each is `RSR`: no research exists, so each needs a research or specification pass before design. Priority reflects business consequence, not research convenience.

| REQ | Capability | FRV | Module | Pri | Research needed before build | Risk if built from assumption |
|:--|:--|:--|:--|:--:|:--|:--|
| `REQ-PLT-003` | Multi-company concurrent operation | `FRV-U-01` | `PLT` | S | How selection, switching and concurrent posting behave | Company-scoped model and session model rebuilt late |
| `REQ-ACC-020` | Interest calculation — simple and compound | `FRV-U-02` | `ACC` | S | Basis (days/years, compounding), accrual posting, report | Interest accrual engine and postings redesigned after go-live |
| `REQ-PLT-016` | Edit Log / audit trail as a live user function | `FRV-U-03` | `PLT` | S | What is logged, retention, query surface | Audit query model conflicts with the immutable store |
| `REQ-DMG-001` | Backup | `FRV-U-04` | `DMG` | M | Granularity, encryption, retention, cloud target | Backup format incompatible with a growing schema |
| `REQ-DMG-002` | Restore | `FRV-U-05` | `DMG` | M | Partial restore, validation, conflict on existing data | Restore semantics invented twice |
| `REQ-DMG-003` | Split company data | `FRV-U-06` | `DMG` | S | Split boundary, opening balances, cross-split references | Referential integrity broken across split |
| `REQ-DMG-004` | Repair / rewrite data | `FRV-U-07` | `DMG` | S | What is repairable, what must be refused | A "repair" that silently rewrites history breaches the audit trail |
| `REQ-PLT-015` | TDL customisation and add-ons | `FRV-U-08` | `PLT` | S | Extension surface, sandboxing, upgrade compatibility | No extension model means every customisation forks the core |
| `REQ-ORD-004` | Pre-closure of orders | `FRV-U-09` | `ORD` | S | State semantics, residual reporting | Order state machine needs rework |
| `REQ-ORD-005` | Order outstandings as a report family | `FRV-U-10` | `ORD` | S | Report set and grouping | Low — partially represented already |
| `REQ-TAX-022` | Online HSN/SAC validation | `FRV-U-11` | `TAX` | S | Service contract, offline fallback | Validation bolted on without an offline path |
| `REQ-TAX-023` | Fetch party details by GSTIN/UIN | `FRV-U-12` | `TAX` | S | Service contract, field mapping | Master auto-population semantics invented |
| `REQ-TAX-024` | GSTR-2A reconciliation | `FRV-U-13` | `TAX` | S | 2A vs 2B differences, matching rules | A second reconciliation model inconsistent with 2B |
| `REQ-TAX-025` | GSTR-4 / CMP-08 composition returns | `FRV-U-14` | `TAX` | M | Composition return schema and rate basis | **High** — composition treatment is a proven fact with no return path |
| `REQ-TAX-026` | IMS Books View report | `FRV-U-15` | `TAX` | S | Report content and state model | ITC state machine redesigned post-build |
| `REQ-TAX-027` | 30-day portal session management | `FRV-U-16` | `TAX` | S | Session lifecycle, re-auth, token custody | Session handled ad hoc inside each call site |
| `REQ-TAX-028` | Global/per-return GST effective-date updates | `FRV-U-17` | `TAX` | S | Scope of override, precedence | Rate-master versioning insufficient for per-return overrides |
| `REQ-TAX-029` | Tobacco MRP tax-inclusive support | `FRV-U-18` | `TAX` | C | Reverse computation, floor price | Tax-inclusive valuation path absent from the model |
| `REQ-TAX-030` | e-Way Bill bulk generation and exclusion flag | `FRV-U-19` | `TAX` | S | Batch semantics, partial failure | Bulk path and single path diverge |
| `REQ-TAX-031` | GSTR Annual Computation | `FRV-U-20` | `TAX` | S | Aggregation and reconciliation to monthly | Annual figures disagree with the sum of months |
| `REQ-TAX-032` | HSN/SAC Summary report | `FRV-U-21` | `TAX` | S | Aggregation rules | Report recomputes tax independently of the engine |
| `REQ-TAX-033` | Lower/zero deduction certificates (15G/15H, 197) | `FRV-U-22` | `TAX` | S | Certificate scope and validity | Override modelled as a flag instead of a certificate |
| `REQ-TAX-034` | Form 27Q | `FRV-U-23` | `TAX` | S | Non-resident payment handling | Return generator hard-coded to 26Q |
| `REQ-TAX-035` | Deductee/collectee type classification | `FRV-U-24` | `TAX` | M | Type taxonomy, rate/threshold selection | **High** — two other requirements depend on this taxonomy |
| `REQ-TAX-036` | TDS Outstandings report | `FRV-U-25` | `TAX` | S | Deducted vs deposited model | Liability tracking missing |
| `REQ-TAX-037` | e-TDS/e-TCS module and FVU integration | `FRV-U-26` | `TAX` | S | File format, validation pipeline | Filing path rebuilt late |
| `REQ-PAY-029` | NPS / PRAN handling | `FRV-U-27` | `PAY` | S | Contribution rules, PRAN storage | A statutory deduction family unmodelled |
| `REQ-BNK-019` | Potential Matches Summary | `FRV-U-28` | `BNK` | S | Suggestion and acceptance UX | Matching engine and reviewer UX diverge |
| `REQ-BNK-020` | Multi-voucher creation with bill-wise details | `FRV-U-29` | `BNK` | S | Batch posting semantics | Batch path bypasses bill-wise allocation |
| `REQ-RPT-018` | Statistics report | `FRV-U-30` | `RPT` | C | Content definition | Low |
| `REQ-RPT-019` | Cash Flow statement | `FRV-U-31` | `RPT` | M | Classification rules, reconciliation to cash book | **High** — a primary financial statement with no model |
| `REQ-RPT-020` | Funds Flow statement | `FRV-U-32` | `RPT` | M | Working-capital classification | **High** — same |
| `REQ-RPT-021` | Group Summary and Group Vouchers | `FRV-U-33` | `RPT` | S | Group aggregation semantics | Group roll-up inconsistent with the chart of accounts |
| `REQ-RPT-022` | Stock Transfers register | `FRV-U-34` | `RPT` | S | Register content | Transfer audit trail missing |
| `REQ-RPT-023` | Physical Stock Register | `FRV-U-35` | `RPT` | S | Register content and variance | Verification trail missing |
| `REQ-RPT-024` | Negative Ledgers exception | `FRV-U-36` | `RPT` | S | Nature-vs-sign rule | Exception logic computed per ledger without the nature rule |
| `REQ-RPT-025` | Data Analysis / Voucher Verification | `FRV-U-37` | `RPT` | S | Checks and reporting | Integrity tooling built ad hoc |
| `REQ-DOC-001` | Invoice print-template engine | `FRV-U-38` | `DOC` | M | Template model, per-type default, theming | **High** — the largest single unregistered surface; retro-fitting templates means rewriting every printed document |
| `REQ-DOC-002` | Auto wrap, default export path and format | `FRV-U-39` | `DOC` | S | Configuration surface | Output configuration scattered per report |
| `REQ-DOC-003` | OAuth2 e-mail dispatch | `FRV-U-40` | `DOC` | S | Provider registration, token lifecycle | E-mail bolted on with stored credentials |

**Backlog profile.** 6 requirements are `M` (§business consequence): backup, restore, composition returns, deductee classification, cash flow, funds flow — plus the print-template engine (7 in total). Two of those seven (cash flow, funds flow) are primary financial statements; one (print templates) is the largest capability in the product with no research at all.

**Sequencing.** `VAL-12` is not a single research pass: each `RSR` requirement needs its own scoping. The order follows dependency, not importance — the `PLT` and `DMG` items are **designed in package 3.1, not deferred** (backup and restore sit inside design gate `DG-07`); the `TAX` taxonomy item (`REQ-TAX-035`) must precede the TDS requirements that depend on it; the `DOC` template model must precede any printed output beyond a placeholder.

---

## 10. Traceability

### 10.1 Coverage

| Module | Registry rows | Functional reqs | `VE` | Everything else |
|:--|--:|--:|--:|--:|
| `PLT` | 17 | 16 | 0 | 16 |
| `SEC` | 4 | 5 | 0 | 5 |
| `ACC` | 29 | 21 | 16 | 5 |
| `INV` | 16 | 16 | 13 | 3 |
| `MFG` | 5 | 6 | 5 | 1 |
| `ORD` | 5 | 5 | 3 | 2 |
| `TAX` | 38 | 37 | 10 | 27 |
| `BNK` | 20 | 20 | 5 | 15 |
| `PAY` | 29 | 29 | 1 | 28 |
| `RPT` | 26 | 25 | 2 | 23 |
| `IOX` | 10 | 9 | 0 | 9 |
| `DMG` | 5 | 5 | 0 | 5 |
| `DOC` | 4 | 4 | 0 | 4 |
| `UIK` | 9 | 7 | 1 | 6 |
| `API` | 0 | 3 | 0 | 3 |
| `MOB` | 0 | 2 | 0 | 2 |
| Research controls | 2 | 0 | — | — |
| **Total** | **219** | **210** | **56** | **154** |

Row total 219 matches the registry exactly. Requirement total 210 = 202 registry-derived + 8 derived (API ×3, MOB ×2 from H §6.7/P1 §5; `REQ-SEC-005`, `REQ-MFG-006`, `REQ-INV-016` from the v1.1 corrections).

### 10.2 Distribution of evidence state across the 210 requirements

| State | Count | Share | Interpretation |
|:--|--:|--:|:--|
| `VE` | 56 | 27% | Executed and reconciled in the research record |
| `VP` | 4 | 2% | Point-in-time only; persistence unresolved |
| `VI` | 5 | 2% | Proven in another workstream |
| `OB` | 35 | 17% | Screen observation only |
| `DC` | 38 | 18% | Specification only |
| `RS` | 8 | 4% | Untested because licence-restricted |
| `CF` | 3 | 1% | Conflicting record |
| `BL` | 14 | 7% | **Parity behaviour unestablished — design permitted, claim withheld** |
| `DG` | 1 | 0.5% | Claim contradicted |
| `RSR` | 40 | 19% | No research at all |
| derived | 6 | 3% | New surface from the handover, not from Tally observation |
| **Total** | **210** | **100%** | |

**Read this table before planning.** Only `ACC`, `INV` and `MFG` are substantially `VE`. `PAY`, `RPT`, `IOX` and `DMG` are almost entirely unbacked. The build order in H §6 happens to start with the best-evidenced modules, which is fortunate, not planned.

### 10.3 Legacy identifier prohibition

Phase 3 artifacts — designs, schemas, tests, tickets, commits — shall reference `REQ-*` and, where useful, `FRV-*`. They shall **not** reference legacy `Wx-*-nn` identifiers as traceability keys, because the `W6-PAY-nn` namespace denotes different capabilities in two frozen files (FR F-04). The legacy identifier is retained inside this baseline's own source data for audit mapping only, exactly as FR §4.1 preserves it.

This does not discard history: an `FRV-W6-nn` reference resolves to one canonical capability plus both legacy sources, which is strictly more information than either legacy ID alone.

### 10.4 Change control — the no-removal rule

| Rule | Statement |
|:--|:--|
| **X1** | No product capability may be removed from this baseline, deferred beyond `P4`, or marked "won't do" without explicit written approval from the project owner, recorded in §13.3 with the `REQ` identifier, the reason and the date. |
| **X2** | Reclassifying a row (e.g. `DC`→`BL`) is not removing it; the requirement and its identifier survive with a changed state. |
| **X3** | A requirement may be **split** (one `REQ` into several) freely, with the original retained as a parent reference. It may not be **merged away** if the merge would make a capability untestable in isolation. |
| **X4** | Lowering an evidence state requires new evidence, never convenience. Raising a state requires a passed acceptance criterion against a stated source of truth. |
| **X5** | Adding a requirement is allowed; it must declare its source (a registry row, the handover, or an explicit new-scope approval). |

---

## 11. Technology Stack Preservation

H §1.2 fixes the stack. Nothing in 219 registry entries, six review findings or 210 requirements implies a change to it. The table below records what each element is *for*, so that a later design document can be checked against it.

| Stack element | Serves these requirements | Pressure that might tempt a change | Why no change is needed |
|:--|:--|:--|:--|
| **C# / .NET 10** | All domain modules; `NFR-INT-01` decimal and transaction semantics | A Python/Node data toolkit might look faster for analytics | The invariant and the statutory engine belong in one typed domain; analytics read a documented SQL surface (`REQ-IOX-006`) |
| **ASP.NET Core** | `REQ-API-001`…`003`, `REQ-IOX-001` | None | Native fit for the XML listener and the API surface |
| **WPF + WebView2** | `REQ-UIK-001`…`007`, keyboard parity | A pure-web desktop might look simpler | Keyboard-model parity and native shell integration are requirements (§5.3); WebView2 already hosts the React surface |
| **React + TypeScript** | All frontends, `NFR-UX-03` | None | — |
| **React Native / Expo** | `REQ-MOB-001`…`002` | None | Read-only projections and approvals only |
| **SQLite** | `NFR-DAT-01`, single-user/offline mode | Offline-first could tempt a sync engine | Offline is a deployment mode, not a new store; `REQ-DMG-005` covers sync |
| **PostgreSQL** | `NFR-DAT-01`, `NFR-PRF-04`, multi-user mode | Tenancy could tempt a database-per-company split | Both topologies run on this stack — **which one is used is an open design decision (D-06), not a stack decision**; company isolation is required by `REQ-PLT-001` either way |
| **Modular monolith** | §4 entirely; `NFR-DAT-02` | 16 modules could tempt microservices | One transaction per command (`NFR-DAT-02`) is impossible across services without distributed transactions — which §4.5 forbids |
| **XML / ODBC / documented APIs** | `REQ-IOX-001`…`009` | A REST-only integration story would be simpler | XML-over-HTTP and a read-only SQL surface are parity requirements; they sit alongside the native API, not instead of it |

**Statement of preservation.** No requirement in this baseline requires a new runtime, a new primary database, a service-oriented deployment, or a change of UI technology. Where a requirement looks like it might (extensibility `REQ-PLT-015`, portability `NFR-DAT-01`), the pressure is absorbed by the modular-monolith structure and by an SPI, not by a stack change.

---

## 12. Assumptions, Risks and Open Decisions

### 12.1 Assumptions

| ID | Assumption | If false |
|:--|:--|:--|
| `A-01` | The 219-entry registry is the complete parity universe (219 = all of P1 at capability level). | New capabilities would enter without traceability; §10.4 X5 governs additions |
| `A-02` | Payroll is currently enabled in the reference company by manual owner action (OA-01). | A payroll research pass would need enablement first |
| `A-03` | Statutory rates may be sourced from primary legislation independently of the research corpus. | `REQ-TAX-019`…`024` and `REQ-PAY-021`…`025` could not be specified at all |
| `A-04` | No further Tally access will be authorised before Phase 3 starts. | Implementation gates `IG-01`, `IG-02`, `IG-03`, `IG-04` would close faster; design is unaffected |
| `A-05` | **Withdrawn in v1.1.** Persistence topology is not assumed: shared-database-with-scoped-rows and database-per-company are both live options and are decided under **D-06**. Only company isolation itself is an assumption, and it holds under either topology. | — (no design may depend on one topology until D-06 closes) |
| `A-06` | A financial period, once locked, is immutable except by an audited reopen. | `CR-01` and `REQ-ACC-021` would conflict |
| `A-07` | Decimal money arithmetic is exact (decimal type), never binary floating point. | The double-entry invariant and all reconciliations are unsafe |
| `A-08` | The desktop client is the reference implementation of the keyboard model; web and mobile follow it. | `REQ-UIK-007` would need a different source of truth |

### 12.2 Principal risks

| ID | Risk | Likelihood | Impact | Mitigation |
|:--|:--|:--:|:--:|:--|
| `R-01` | Payroll is built on documented rates and diverges from statutory practice | High | High | `DG-04` sets the rule-set source to primary legislation before design freezes; `IG-03` holds the computation until `VAL-09`/`VAL-10`; statutory fixtures from primary sources |
| `R-02` | Valuation engine inherits unexamined Tally semantics via the 14-method claim | Medium | High | `VAL-15`: independent expected values; `REQ-INV-009` is `VP`, not `VE` |
| `R-03` | BRS persistence implemented by mimicking an unverified behaviour | High | Medium | `REQ-BNK-010` is `BL`; reconciliation modelled as a separate aggregate |
| `R-04` | Drill-down retro-fitted after reports ship | High | High | `REQ-RPT-001` is the RPT foundation and `BL`; `VAL-16` closes without Tally |
| `R-05` | Return generators built against mappings that predate the vouchers they describe | Medium | High | `IG-02`; `VAL-02` |
| `R-06` | 40 backlog capabilities discovered late in the build | High | High | §9 is the requirement of record; 7 are `M` and must be scoped before schema freeze |
| `R-07` | Audit trail implemented as an application concern that can be bypassed | Medium | High | `NFR-INT-02`: enforced at the database, tested by tamper attempt |
| `R-08` | Stack drift under delivery pressure (splitting the monolith, adding a second primary datastore) | Low | High | §11; `NFR-DAT-02` makes the constraint explicit. Note that `D-06` may legitimately choose a database-per-company topology — that is a deployment choice on the approved stack, not stack drift |
| `R-09` | Evidence states silently upgraded in downstream documents | Medium | High | §10.4 X4; every requirement carries its state into design |
| `R-10` | A capability is dropped quietly during Phase 3 design scoping | Medium | High | §10.4 X1; owner approval recorded in §13.3 |

### 12.3 Open decisions requiring the owner

| ID | Decision | Options | Recommendation |
|:--|:--|:--|:--|
| `D-01` | If Tally access is not restored, how do the Tally-dependent implementation gates (`IG-01`, `IG-02`, `IG-03`, `IG-04`) close? | (a) Defer the affected requirements to `P4`; (b) close them by first-principles specification with the parity claim explicitly withheld; (c) authorise a supervised Tally session | **(b)**, with (a) for `REQ-BNK-008`/`014` and `REQ-PAY-025` — those need observed behaviour, not just a specification |
| `D-02` | Is the print-template engine (`REQ-DOC-001`) in the first release? | (a) Yes, scoped now; (b) a single fixed template initially, engine later | **(a) scoped now** — retro-fitting a template model rewrites every document |
| `D-03` | Do cash flow and funds flow (`REQ-RPT-019`/`020`) ship in the first release? | (a) Yes; (b) defer to `P4` | **(a)** — they are primary financial statements in the parity target |
| `D-04` | What is the parity claim standard? | (a) Functional parity only where `VE`; (b) parity where `VE`+`VI`+`OB` with documented divergence | **(a)** — the only defensible claim |
| `D-05` | Is `REQ-PLT-013` (immutable audit trail) mandatory from the first release? | (a) Yes, always on; (b) configurable | **(a)** — H §4.6 records it as non-disableable; a configurable audit trail is not an audit trail |
| **`D-06`** | **Persistence topology** — one database with company-scoped rows, or a database per company? | (a) Shared database, row-scoped; (b) database per company; (c) hybrid (shared by default, per-company for large or sensitive tenants) | **Decision required in package 3.1 (`DG-01`), not a default.** Criteria to weigh: isolation strength, backup/restore granularity per company, cross-company reporting, migration cost, operational count at 10/100/1 000 companies. Both satisfy `NFR-DAT-01`; the choice is architectural |
| **`D-07`** | **Encryption, key derivation, rotation, custody and recovery policy** for company data and the vault | (a) Password-derived key, no vendor recovery; (b) customer-managed key with escrow; (c) operator-held HSM/KMS key; plus the rotation and recovery rules for each | **Decision required in package 3.1 (`DG-05`).** The requirement (`REQ-SEC-003`) is behavioural — data unreadable without the credential — and is deliberately silent on algorithm and recovery |

**D-07 status amendment:** The options above are retained as the historical v1.1 decision record. The owner resolved D-07 on 6 December 2026: customer-controlled encryption and recovery credentials, offline operation, no universal master password and no mandatory vendor key escrow. M1 must finalize the versioned architecture and interfaces; see `08` AD-28 and AD-31. This decision does not constitute formal M1 acceptance.

---

## 13. Phase 3.2 Handoff, Change Log and Authorisation

### 13.1 What Phase 3.2 should read first

1. §4.2 (module catalogue) and §4.4 (dependencies and the three SPIs) — the structure that must exist before any table.
2. §5.4 `ACC` and §5.5 `INV` — the two `VE`-backed modules that Phase 3.2 builds.
3. §7.1 before touching valuation; `DG-03` before freezing the valuation design.
4. §10.2 — so that no design document claims more certainty than the evidence holds.

### 13.2 What Phase 3 must not do, and what it may do

**May do.** Any design package may design any requirement in §5, including the `BL` ones. An unestablished Tally behaviour is not a bar to architecture; it is a bar to a parity claim.

**Must not do.**
- Write application code, schema, migrations or prototypes of the production system — that is Phase 4 (§4.6).
- Treat any `DC`, `OB`, `RS`, `CF`, `DG`, `BL` or `RSR` requirement as **verified**, or claim parity for it (`AG-03`), in a design document, commit message or status report.
- Close a design gate on assumption: `DG-01`…`DG-07` close on a recorded decision (D-01…D-07) or a completed validation, not on silence.
- Reference a legacy `Wx-*-nn` identifier as a traceability key.
- Remove, merge away or defer a capability without approval recorded in §13.3.
- Change the stack.

### 13.3 Change log

| Date | Change | Authorisation |
|:--|:--|:--|
| 29 Nov 2026 | Baseline created (`v1.0`); 219 entries classified and homed; 207 functional + 3 constraint + 24 non-functional requirements defined; 40 backlog capabilities carried; 18 validations and 6 gates registered | Pending owner approval |
| 29 Nov 2026 | **`v1.1`** — eleven owner corrections applied (§0.6): phase boundary fixed (Phase 3 design / Phase 4 build); persistence topology and encryption policy opened as D-06/D-07; backup/restore/integrity moved into package 3.1; gates split into `DG`/`IG`/`AG`; valuation-method change procedure added; unit-aware manufacturing reconciliation added; audit atomicity made an NFR; network authentication added; 219 declared provisional; module count corrected to 16; all counts rechecked (210 FR, 26 NFR). Additive: nothing renumbered or removed | Pending owner approval |
| 6 Dec 2026 | Owner-approved amendments D1–D5 recorded in §14 and `08` AD-28…AD-32: security delivery boundary, historical evidence preservation, quality gates, customer-controlled offline security and hosted-CI controls. No requirement ID is added, removed or renumbered. | Owner approved these amendments; formal M1 acceptance remains pending |

### 13.4 Authorisation

| Role | Name | Date | Signature / approval |
|:--|:--|:--|:--|
| Project owner | — | — | Pending |
| Phase 3 architect | — | — | — |

### 13.5 Compliance statement for this deliverable

- Documents modified: **none**. `FEATURE-REGISTRY.md`, `REGISTRY-REVIEW.md`, the handover, the Phase 1 artifacts and every Phase 2 workstream document are unchanged.
- TallyPrime launched: **no**. Automation started: **no** (`STOP` sentinel untouched). Application code written: **no**. Database designed or implemented: **no**.
- Technology stack: **unchanged** (§11).
- Product capabilities removed: **none**; the 7 non-capability rows are reclassified and retained (§3.3), and the 40 missing capabilities are requirements (§9).

## 14. Owner-Approved M1 Requirement Amendments (6 December 2026)

This register formally amends only the clauses listed below. The v1.1 requirement identifiers and all unlisted acceptance criteria remain unchanged. The amendment changes delivery sequencing or constrains interpretation; it does not waive baseline data protection, audit integrity, recoverability, test coverage or traceability.

| Decision | Affected requirement or gate | Approved amendment and preserved obligation |
|:--|:--|:--|
| D1 / AD-28 | `REQ-SEC-003`, `NFR-SEC-01`, `DG-05`, `AD-09` | Finalize encryption architecture, protection interfaces, key versioning, rotation and customer-controlled recovery policy in M1. Production Vault encryption is implemented and explicitly security-accepted in M13 before protected production use. Customer-controlled credentials replace any universal-master interpretation; the no-vendor-recovery requirement remains. |
| D1 / AD-28 | `REQ-SEC-004` | The unskippable data-loss warning applies when enabling the optional Finvia Vault protection; it is not a company-login or permissions prompt. |
| D1 / AD-28 | `REQ-DMG-001/002`, `NFR-DAT-03/05`, `AD-10`, `DG-07` | M1 backup consistency, integrity manifests/checksums, restore validation and round-trip recoverability remain required. Production backup encryption and cryptographically signed manifests are M13 deliverables. A checksum is not a signature. |
| D2 / AD-29 | `REQ-DMG-004` | Repair/rebuild must never repair, delete, rewrite or suppress historical audit anomalies or their evidence. M13 provides customer-facing repair, recovery, reconciliation and before-and-after exception reporting while preserving the original history. |
| D2 / AD-29 | `REQ-PLT-013`, `NFR-INT-02/05`, `NFR-DAT-03/05` | No weakening or amendment: append-only audit integrity, evidence preservation, backup integrity and recoverability remain mandatory. Use verified clean fixtures for current technical acceptance and label historical contamination separately from unresolved defects. |
| D3 / AD-30 | `NFR-PRF-*`, `IG-05`, `AG-01` and the critical financial/security scenario register | Keep the reviewed M1 coverage floors and denominator. Each critical financial calculation engine requires at least 95% line coverage, every defined critical scenario must be verified, and statutory calculations require professional verification before production release. Adopt property-based testing, fault injection, mutation testing and business-process acceptance testing. |
| D3 / AD-30 | `NFR-PRF-*`, `VAL-18`, `AG-03` | Add staged workloads at 10,000, 100,000 and 1,000,000 vouchers. Define and approve reference hardware, representative workloads and measurable budgets before enforcing performance acceptance. Existing proposed targets are not silently ratified. |
| D5 / AD-32 | `NFR-SEC-03`, `NFR-OPS-01` and hosted verification evidence | Require private owner-controlled GitHub hosting, two-factor authentication, complete-history scanning before initial upload, isolated hosted CI, a dedicated isolated Windows PostgreSQL environment, and separate local/hosted evidence labels. The owner's main PC is not a self-hosted runner; paid services require explicit approval. |

These amendments are authoritative together with `08` §§15–19. No original requirement is deleted or renumbered. Formal M1 acceptance, hosted CI verification and M13 production security acceptance remain separate gates.

---

*End of `FINVIA-PHASE3.1-REQ-BASELINE-v1.0`. This document is a draft pending owner approval; it supersedes no frozen artifact.*

