# Finvia Phase 3 — Independent Feature Registry & Research Audit

**Document Reference**: `FINVIA-PHASE3-FEATURE-REGISTRY-v1.0`
**Date**: 29 November 2026
**Status**: **AUDIT DELIVERABLE — Read-only reconciliation of frozen Phase 1–2 research**
**Auditor Role**: Independent technical auditor (no authorial participation in W1–W9)
**Audit Type**: Documentary reconciliation. No TallyPrime operation, no desktop automation, no application code.
**Approved Technology Stack**: Unchanged and out of audit scope (see §11).

---

## 1. Audit Scope, Method, and Constraints

### 1.1 Sources read in full

| # | Source | Role in audit |
|:--|:--|:--|
| S1 | `PROJECT-HANDOVER.md` | Frozen closure blueprint; asserts 138 features |
| S2 | `docs/phase1-research/02-tallyprime-7.1-feature-inventory.md` | Phase 1 parity target (module-level inventory) |
| S3 | `docs/phase2-research/PHASE2-CONSOLIDATED-RESEARCH-REPORT.md` | Asserted 138-feature classification table with W1–W9 ranges |
| S4 | `docs/phase2-research/RESEARCH-PROTOCOL.md` | Canonical classification definitions (the audit yardstick) |
| S5 | `docs/phase1-research/01-observation-methods-and-capabilities.md` | Observation capability constraints |
| S6 | `docs/phase1-research/03-educational-edition-limitations.md` | EDU restriction basis for `Restricted` claims |
| S7–S15 | W1–W9 workstream artifacts (matrices, completion reports, findings, pending-validation registers, logs, screenshot inventories) | Per-feature evidence base |

### 1.2 Method

1. Every workstream register was enumerated row-by-row and assigned a unique identifier (`FRV-*`).
2. Every row was re-classified against the **RESEARCH-PROTOCOL (S4) canonical definitions**, not against the workstream's own legend.
3. Every `Functionally Verified` claim was tested against three questions: (a) does a named artifact exist, (b) does that artifact demonstrate *execution and persistence*, (c) does any other frozen artifact contradict it.
4. Evidence artifacts referenced by frozen documents were checked for existence on disk.
5. Counts were reconciled arithmetically from four independent bases (claimed totals, table ranges, table row classifications, register rows).

### 1.3 Constraints honoured

- No frozen research document was modified. This is a new file only.
- No TallyPrime launch, no desktop automation, no OCR run, no PowerShell automation execution.
- No application code, no schema, no stack decision was written or changed.
- Absence of an artifact is reported as **absence of record**, never as proof that the underlying Tally behaviour does not exist.

### 1.4 Limit of the audit

This audit can only establish whether a *claim* is supported by the *recorded evidence*. It cannot re-establish ground truth about TallyPrime 7.1, because re-verification would require operating Tally — explicitly out of scope. Where the record conflicts with itself, the row is marked `CF` and queued for re-verification (§10).

---

## 2. Executive Summary — Audit Findings

| ID | Severity | Finding |
|:--|:--|:--|
| **F-01** | Critical | The 138 and 148 figures are both arithmetically reproducible but neither is the actual register total. The reconciliation ladder is **138 → 148 → 175 → 179** (§3). |
| **F-02** | Critical | The 138 figure has **no derivation anywhere in the corpus**. Phase 1 (S2) is a module-level narrative inventory — modules, F11 toggles, voucher types, report families, integrations — and contains **no feature-level enumeration**. The claim "138 = 100% of the Phase 1 inventory" (S1 §3.1, S3 §3) is therefore unfalsifiable as written and not supported by any enumeration table. |
| **F-03** | High | The consolidated classification table (S3 §3) disagrees with the workstream registers it summarises in **6 of 9 workstreams**: W1 −6, W2 −7, W3 −7, W4 −3, W6 −4 (vs parity matrix) or +8 (vs completion report), W5 counts match in total (18) but classification split is wrong (claimed 6/8/4 vs recorded 10/3/3/2). Only W7, W8, W9 row counts match. |
| **F-04** | Critical | **W6 has two feature registers that reuse the same IDs for different features.** `W6-feature-parity-matrix.md` defines `W6-PAY-01..24`; `W6-completion-report.md` §4 defines `W6-PAY-01..20` with different names and different statuses. Example: `W6-PAY-03` is "Pay Head creation (Earnings)" *Verified* in one file and "Payroll Masters Menu Structure" *Observed* in the other. 44 rows collapse to **28 distinct capabilities**. |
| **F-05** | High | **Four incompatible definitions of "Verified"** are in use (F-05 detail in §8.2). W1's legend defines `Verified` as "directly observed live in screenshots/UIA" — which is the protocol's **`Observed`** tier. Applying S4 strictly, 17 of W1's 18 "Verified" rows are Observed-tier, not Functionally Verified. |
| **F-06** | High | **8 rows recorded `Functionally Verified` are not supported by their own cited evidence** (§7, UC-01…UC-08). W5 supplies 5 of them. |
| **F-07** | High | **W5-BNK-10 is contradicted by its own document.** The row claims persisted manual BRS value-date reconciliation. The same report's 29-Nov live session records the reconciliation **reverted** after restart (5 unreconciled items, deposits ₹12,000 not ₹2,000) and attributes it to an EDU persistence limitation. A claim of persistence cannot rest on evidence of non-persistence. |
| **F-08** | High | **The GST return-mapping evidence predates the vouchers it is supposed to contain.** GSTR-1/GSTR-3B evidence is dated 28-Nov-2026 10:05. The Regular-scheme vouchers (Sales #15/#16, Purchase #11) were created 29-Nov-2026 03:26–10:40. The verified return contents therefore rest only on Composition-period vouchers (Sales #5, Purchase #6), which **GAP-W4-07 explicitly marks as "requiring revalidation"**. |
| **F-09** | Medium | **"6/6 regression PASS" is a navigation smoke test, not a numerical assertion.** The preserved log shows each scenario opening a report, capturing a screenshot, and exiting — e.g. REG-01 sends `k` (Day Book), screenshots, then `ESC`. No figure is asserted. The per-scenario line also records `Worker exited with code:` **blank** while the JSON summary reports `ExitCode: 0`. |
| **F-10** | Medium | **4 register rows are not product features** and inflate the count: an automation screen-classifier defect (W5-BNK-18), a test-suite execution record (W4 row 23), a duplicate accounting control that restates W2-FIN-001 (W4 row 22), and a licence-constraint row (W2-EDU-001). |
| **F-11** | Medium | **Two of nine registers have no feature IDs.** W3 identifies rows only by ordinal (1–24); W4 only by ordinal (1–23). Stable identifier coverage is 7/9 workstreams. Two W1 rows (`W1-F11-005`, `W1-F12-002`) carry **dual statuses**, violating S4's "exactly one of" rule. |
| **F-12** | Medium | **Frozen-artifact integrity defects.** `PROJECT-HANDOVER.md` §2 links `W3/W3-summary.md` — **file does not exist**. `RESEARCH-PROTOCOL.md` mandates `CHECKPOINT.md` — **absent**. W7, W8 and W9 have **no parity matrix and no screenshots directory**, yet the consolidated table classifies 10 of their features as verified (8 of them by cross-reference to other workstreams). |
| **F-13** | Low | **Document-level defects.** W4 report contains two sections titled "Audit Point 9" and a nested "Audit Point 12". W5 report contains two sections numbered "## 8". The W6 parity matrix is headed "Frozen: Pending completion" while the consolidated report declares W6 FROZEN. W5 declares itself "formally frozen" while its own approval checklist item 2 (live BankingMenu test) reads "⏳ Pending" and GAP-W5-05 remains open. |
| **F-14** | Low | **Percentage arithmetic.** 6/138 = 4.35%, printed as 4.4%. All published percentages are base-dependent: if the base moves from 138 to 179 or 219, every percentage in S1 §3.1 and S3 §3 becomes invalid. |

### 2.1 Bottom line for Phase 3

The research corpus is **substantially more valuable than its own summary claims**, and also **less verified than its own summary claims** — in different places:

- The consolidated table **understates** verified work (it claims 58 verified; its own rows sum to 70; the workstream registers claim 107).
- The workstream registers **overstate** verification in 8 specific places and use a "Verified" label that in W1's case means "looked at a screen".
- **40 Phase-1 capabilities have no register entry at all** (§6), including interest calculation, the entire data-management family (backup/restore/split/repair), cash and funds flow, TDL extensibility, and the invoice print-template engine.

**Audited position: 63 of 179 registered capabilities are Functionally Verified, 9 more are verified only by indirect cross-workstream evidence (72 total = 40.2%). 43 are Observed-tier, 41 Documented, 9 Restricted, 8 unsupported, 2 unresolved, 4 non-features. 40 further capabilities are unregistered.**

---

## 3. Reconciliation of 138 versus 148

### 3.1 The two figures, located precisely

| Where | Text | Reading |
|:--|:--|:--|
| S3 §3, ASCII box | `Total Architectural Features: 138` | Claimed master total |
| S3 §3.1 box (S1 §3.1 repeats) | 58 + 24 + 50 + 6 | Sums to **138** |
| S3 §3, table **range column** | `W1-01 to W1-15` … `W9-01 to W9-10` | Sums to **148** |
| S3 §3, table **classification column** | 70 + 24 + 51 + 3 | Sums to **148** |
| S3 §3, table **Total row** | `138` and `Verified (58), Observed (24), Documented (50), Restricted (6)` | **Contradicts the rows above it** |

### 3.2 Why 148 appears: the ranges

```
W1  15   W2  18   W3  17   W4  20   W5  18
W6  20   W7  20   W8  10   W9  10
                    ----------------
                    Total = 148
```

15 + 18 = 33; +17 = 50; +20 = 70; +18 = 88; +20 = 108; +20 = 128; +10 = 138; +10 = **148**.

The ninth range (W9) is what pushes the arithmetic past 138. The "138" in the Total row is **not** the sum of the column above it; it is the retained headline figure written into the box and never recomputed after the W7/W8/W9 ranges were added.

### 3.3 Why 138 appears: the subtotals

```
Verified    12+14+11+15+6+2+8+1+1 = 70   (claimed 58)
Observed     3+4+6+2+8+1+0+0+0    = 24   (claimed 24)  ✓ only correct subtotal
Documented   0+0+0+3+4+16+12+9+7  = 51   (claimed 50)
Restricted   0+0+0+0+0+1+0+0+2    =  3   (claimed 6)
                                   ---
                                   148   (claimed 138)
```

Note the internal impossibility: the table's rows contain **only 3 Restricted features**, but the total row and the box both assert **6**. The 6/4.4% figure is therefore unsourced by the table that contains it.

The error direction is diagnosable: **verified was under-claimed by 12, documented by 1, and restricted over-claimed by 3**. Net +10 — precisely the 148 − 138 gap. The subtotal block was written from an earlier, smaller draft and never reconciled to the range column that replaced it.

### 3.4 Root cause

Three distinct causes, in order of materiality:

1. **The consolidated table was composed by hand from per-workstream impressions, not derived from the registers.** Per-workstream deltas prove this: W1 range 15 vs register 21; W2 18 vs 25; W3 17 vs 24; W4 20 vs 23; W6 20 vs 24 (parity matrix) — while W5, W7, W8, W9 match exactly. A derived table would not match 4 of 9 and mismatch 5 of 9.
2. **No register-to-summary control step existed.** S4 mandates "compact checkpoint … numerical totals" in `CHECKPOINT.md`; that file does not exist (F-12), so no numerical total was ever reconciled against a source.
3. **The 138 figure predates the W7–W9 registers** and was never recomputed. It survives in two places (S1 §3.1, S3 §3) because both were frozen copy-forward.

### 3.5 The full ladder — 138 → 148 → 175 → 179

| Basis | Figure | Derivation | Verdict |
|:--|:--:|:--|:--|
| Asserted master total | **138** | 58+24+50+6 | **Unsupported.** No enumeration exists behind it. |
| Consolidated range column | **148** | 15+18+17+20+18+20+20+10+10 | Arithmetically correct for its own inputs; inputs are wrong per-workstream. |
| Consolidated classification column | **148** | 70+24+51+3 | Agrees with the range column — both rows are internally consistent and both contradict the Total row. |
| Register rows as written | **195** | 21+25+24+23+18+(24+20 W6)+20+10+10 | Counts W6 twice (collision, F-04). |
| Register rows, W6 counted once | **175** | 21+25+24+23+18+24+20+10+10 | The defensible "rows on disk" figure. |
| Register rows, W6 de-duplicated | **179** | 21+25+24+23+18+28+20+10+10 | **This registry, Part A.** Two W6 capabilities exist only in the completion report; three pairs merged. |
| Unregistered Phase-1 capabilities | **+40** | §6 | Capabilities in S2 with no register row anywhere. |
| **Total audit universe** | **219** | 179 + 40 | Full parity surface for Phase 3 planning. |

### 3.6 Verdict on the discrepancy

- **148 is the correct sum of the table as printed.** It is not an error of the ranges; it is the true total of the nine ranges.
- **138 is wrong in the table context** and must be read as an un-recomputed legacy headline.
- **Both are wrong as counts of features**, because both were produced top-down. The register-level answer is **179 registered capabilities** (175 rows if W6's parity matrix is taken as sole authority), plus **40 unregistered capabilities** — a 219-item parity surface.
- Reconciliation therefore does not yield a single number that repairs 138 or 148. It yields a **replacement basis**: 179 audited + 40 missing = 219, from which any future percentage must be computed.

---

## 4. Registry Conventions

### 4.1 Identifier scheme

| Prefix | Meaning |
|:--|:--|
| `FRV-W1-01` … `FRV-W9-10` | Registered capability, assigned by this audit, W1–W9 provenance |
| `FRV-U-01` … `FRV-U-40` | Unregistered Phase-1 capability identified by this audit (§6) |
| `FRV-REV-nn` | Re-verification action required before build (§10) |
| `UC-nn` | Unsupported or overstated claim (§7) |

Legacy `Wx-YYY-nn` identifiers are preserved verbatim in the **Source** column where they exist (W1, W2, W5, W6, W7, W8, W9). W3 and W4 have no legacy IDs (F-11) and are referenced by ordinal.

### 4.2 Audited status codes

| Code | Meaning | Protocol basis (S4) |
|:--|:--|:--|
| `VF` | **Verified** — claim supported: named artifact + end-to-end execution + persistence demonstrated | `Functionally Verified` |
| `VF~` | **Verified (indirect)** — no workstream-local execution; supported only by another workstream's executed evidence | `Functionally Verified`, weaker basis |
| `OB*` | **Recorded Verified, audited Observed** — evidence is screen/menu/form capture without demonstrated persistence | `Observed` |
| `OB` | Observed (as recorded) | `Observed` |
| `DC` | Documented from official specifications | `Documented` |
| `RS` | Restricted (EDU / offline / licence) | `Restricted` |
| `DG` | **Downgraded** — evidence contradicts the claim or does not support it at all | none — claim invalid |
| `CF` | **Conflicting sources** — two frozen artifacts disagree; not resolvable without re-verification | `Pending` |
| `NA` | Not a product capability (process, control duplicate, automation defect) | out of scope |
| `MI` | Missing — capability with no register entry | none |

### 4.3 Rules applied

1. **R1 — Protocol over legend.** When a workstream's own legend conflicts with S4, S4 prevails. (Drives F-05 and all `OB*` rows.)
2. **R2 — No upgrade without execution.** A row keeps `VF` only if the frozen document describes an executed, persisted outcome. A screenshot of a *screen* is `OB*`.
3. **R3 — Self-contradiction is disqualifying.** If any frozen artifact contradicts a claim, the row cannot stand as `VF`; it becomes `DG` (contradicted) or `CF` (unresolved).
4. **R4 — Indirect evidence is labelled, not rejected.** Cross-workstream evidence is legitimate but marked `VF~` so Phase 3 knows it was never re-tested in its own context.
5. **R5 — Duplicates are merged once and recorded.** W6's two registers are merged into one canonical set; both legacy IDs are retained in the Source column.
6. **R6 — Absence of artifact is a record defect, not a behaviour finding.** Missing screenshots demote a claim; they never assert that Tally cannot do the thing.

### 4.4 Evidence resolution

Each row's **Evidence** cell holds the artifact stem named in the frozen document. Stems resolve as follows:

| Workstream | Path template |
|:--|:--|
| W1–W6 | `docs/phase2-research/W<n>/screenshots/<stem>*` (frozen filenames carry timestamps) |
| W7–W9 | No screenshots directory exists; evidence is the completion report section cited |
| Logs | `docs/phase2-research/W<n>/logs/<stem>.log` |
| Scenarios | `docs/phase2-research/W<n>/scenarios/<stem>.json` |

### 4.5 Evidence base actually present on disk (verified during this audit)

| WS | Register file | Rows | Screenshots on disk | Logs | Other |
|:--|:--|--:|--:|--:|:--|
| W1 | `W1-feature-parity-matrix.md` | 21 | 31 | 27 | findings doc |
| W2 | `W2-feature-parity-matrix.md` | 25 | 135 | yes | completion report, findings, backup procedure |
| W3 | `W3-feature-parity-matrix.md` (no IDs) | 24 | 292 | yes | completion report, findings |
| W4 | `W4-feature-parity-matrix.md` (no IDs) | 23 | 778 | yes | completion, pending-validation, statutory reference, scenarios, regression log |
| W5 | `W5-feature-parity-matrix.md` | 18 | 67 | yes | completion, pending-validation |
| W6 | `W6-feature-parity-matrix.md` **+** `W6-completion-report.md` §4 | 24 + 20 | 36 | — | two registers, colliding IDs |
| W7 | `W7-completion-report.md` §5 | 20 | **0 — no directory** | — | no matrix file, no research plan |
| W8 | `W8-completion-report.md` §5 | 10 | **0 — no directory** | — | no matrix file, no research plan |
| W9 | `W9-completion-report.md` §5 | 10 | **0 — no directory** | — | no matrix file, no research plan |

---

## 5. Part A — Workstream Feature Registry (179 capabilities)

### 5.0 W1 — Company, Security, F11 & F12 Baseline (21)

*Register: `W1-feature-parity-matrix.md`. Findings: `W1-company-security-f11-f12-findings.md`. 31 screenshots.*
*Audit note: W1's legend defines `Verified` as "directly observed live … screenshots/UIA/REA evidence". Under S4 that is the `Observed` tier, so 17 rows are recorded `V` and audited `OB*` (F-05). No W1 row demonstrates a persisted data outcome.*

| ID | Capability | Source | Rec. | Aud. | Evidence | Note |
|:--|:--|:--|:--:|:--:|:--|:--|
| FRV-W1-01 | Top navigation bar (K/Y/Z/G/O/E/M/P/F1) and Alt+F search | W1-GW-001 | V | OB* | `W1_inspect_baseline_20261126_174239_085` | Alt+F seen as label; search not exercised |
| FRV-W1-02 | Left company pane (period, date, company, last entry) | W1-GW-002 | V | OB* | `W1_inspect_baseline_20261126_174239_085` | — |
| FRV-W1-03 | Right Gateway menu and F2/F3 buttons | W1-GW-003 | V | OB* | `W1_inspect_baseline_20261126_174239_085` | `F12` confirmed absent on Gateway |
| FRV-W1-04 | Company dropdown (Create/Alter/Change/Select/Shut) | W1-CMP-001 | V | OB* | `W1_diag_M3_WinForms_SendKeys_20261126_175539_343` | Menu-level only; no create/shut executed |
| FRV-W1-05 | Company alteration core field set | W1-CMP-002 | V | OB* | `W1_03_company_alteration_20261126_180202_694` | Read only; no alteration saved |
| FRV-W1-06 | Form navigation: Esc clears, Ctrl+Q quits, Ctrl+A accepts | W1-CMP-003 | V | OB* | `W1_FAIL_verify_company_20261126_180203_747` | Keystrokes exercised; no data persisted |
| FRV-W1-07 | Security And User Access screen | W1-SEC-001 | V | OB* | `W1_04_company_security_20261126_181211_027` | Toggle set to Yes then discarded |
| FRV-W1-08 | Security dependent field set | W1-SEC-002 | V | OB* | `W1_09_security_dependent_fields_20261126_182714_743` | No user created; no password policy applied |
| FRV-W1-09 | TallyVault dialog and loss warning | W1-SEC-003 | V | OB* | `W1_05_company_tallyvault_20261126_181215_908` | Dialog only; no password set (see UC-08) |
| FRV-W1-10 | F11 progressive disclosure (more/all features) | W1-F11-001 | V | OB* | `W1_06_f11_company_features_default_20261126_181219_815` | — |
| FRV-W1-11 | F11 Accounting toggles | W1-F11-002 | V | OB* | `W1_06_f11_company_features_default_20261126_181219_815` | Values read, not changed |
| FRV-W1-12 | F11 Inventory toggles and batch→expiry dependency | W1-F11-003 | V | OB* | `W1_06_f11_company_features_default_20261126_181219_815` | Dependency behaviour observed |
| FRV-W1-13 | F11 Taxation toggles (GST/TDS/TCS/VAT/Excise/ST) | W1-F11-004 | V | OB* | `W1_06_f11_company_features_default_20261126_181219_815` | — |
| FRV-W1-14 | F11 Online Access (browser reports, Tally.NET) | W1-F11-005 | **V/R** | RS | `W1_06_f11_company_features_default_20261126_181219_815` | Dual status; live service EDU-restricted |
| FRV-W1-15 | F11 Payroll toggle and statutory dependency | W1-F11-006 | V | OB* | `W1_06_f11_company_features_default_20261126_181219_815` | **Conflict:** W1 records `No`; W6 report claims enabled (FRV-W6-01) |
| FRV-W1-16 | F11 Others (payment request QR, multiple addresses, mark modified) | W1-F11-007 | V | OB* | `W1_06_f11_company_features_default_20261126_181219_815` | — |
| FRV-W1-17 | Gateway F12 absence (negative finding) | W1-F12-001 | V | OB* | `W1_FAIL_Verify_F12_Configure_screen_opened_20261126_181902_035` | Verified *absence* of a feature |
| FRV-W1-18 | F1 Help menu and Help > Settings menu tree | W1-F12-002 | **V/D** | OB | `W1_10_f1_help_menu_20261126_182720_759`, `W1_11_…182722_239` | Dual status; 7 sub-screens documented not tested |
| FRV-W1-19 | Company alteration F12 (5 toggles incl. edit log applicability) | W1-F12-003 | V | OB* | `W1_08_f12_company_alteration_configure_20261126_182346_651` | Edit Log seen as `No` only |
| FRV-W1-20 | Context-specific F12 across masters/vouchers/reports | W1-F12-004 | **RASGN** | NA | Scope split per W2–W7 | Stub row, not a capability; realised in FRV-W2-04/07, W4, etc. |
| FRV-W1-21 | Live Connect/Remote/Browser/Cloud/Licence services | W1-ONL-001 | R | RS | EDU + TSS constraint (S6) | — |

**W1 subtotal:** 17 `OB*` · 1 `OB` · 2 `RS` · 1 `NA` = 21.

---

### 5.1 W2 — Accounting Masters & Voucher Engine (25)

*Register: `W2-feature-parity-matrix.md`. 135 screenshots. Supporting: `W2-completion-report.md`, `W2-findings.md`.*
*This is the strongest register in the corpus: 18 rows describe executed postings reconciled to Balance Sheet, P&L and Trial Balance with stated figures.*

| ID | Capability | Source | Rec. | Aud. | Evidence | Note |
|:--|:--|:--|:--:|:--:|:--|:--|
| FRV-W2-01 | 28 default Groups + ledger set | W2-COA-001 | V | VF | `W2_01`, `W2_02`, `W2_R1` | — |
| FRV-W2-02 | Group creation field set (alias, Under, sub-ledger, Nett Dr/Cr, used-for-calc, purchase allocation) | W2-GRP-001 | O | OB | `W2_17` | Form inspected; no group created |
| FRV-W2-03 | Ledger creation (5 dummy ledgers) | W2-LDG-001 | V | VF | `W2_04`, `W2_R1` | Persisted in BS/TB |
| FRV-W2-04 | Ledger F12 (27 toggles: bill-wise, mailing, bank, GST reg/details) | W2-LDG-002 | O | OB | `W2_05` | — |
| FRV-W2-05 | Payment voucher (F5) incl. Agst Ref, Optional, Post-Dated | W2-VCH-001 | V | VF | `W2_06`, `W2_A2`, `W2_B3` | — |
| FRV-W2-06 | Change Mode (Ctrl+H) Double/Single Entry | W2-VCH-002 | O | OB | `W2_07` | Dialog observed; modes used later in practice |
| FRV-W2-07 | Voucher F12 (15 toggles: Cr/Dr, negative cash, bill selection, cheque, GST) | W2-VCH-003 | O | OB | `W2_08` | — |
| FRV-W2-08 | Contra (F4) with Bank Allocations sub-screen | W2-VCH-004 | V | VF | `W2_09`, `W2_R4_daybook`, `W2_R4_balance_sheet` | False-commit root cause documented + fixed |
| FRV-W2-09 | Receipt (F6) | W2-VCH-005 | V | VF | `W2_10`, `W2_R2` | — |
| FRV-W2-10 | Journal (F7) double entry | W2-VCH-006 | V | VF | `W2_11`, `W2_R4_profit_loss` | — |
| FRV-W2-11 | Sales (F8) / Purchase (F9) item invoices | W2-VCH-007 | O | VF~ | W2 record `O`; executed in W3-#7 (`W3_14`, `W3_21`) and W4 (Purchase #11, Sales #15) | Cross-workstream execution |
| FRV-W2-12 | Debit Note (Alt+F5) / Credit Note (Alt+F6) | W2-VCH-008 | O | OB | `W2_14`, `W2_15`; W4-18 observed | Never posted |
| FRV-W2-13 | Other Vouchers (F10) / Reversing Journal with Scenario | W2-VCH-009 | V | VF | `W2_16`, `W2_B4`, `W2_ADV4` | Scenario variance ₹2,500 vs ₹2,000 |
| FRV-W2-14 | Memorandum voucher + conversion to Receipt | W2-MEM-001 | V | VF | `W2_FTC2_memorandum_register`, `W2_FTC2_memo_converted_receipt_daybook` | — |
| FRV-W2-15 | Voucher type numbering + duplicate prevention | W2-VTM-001 | V | VF | `W2_18`, `W2_B5`, `W2_FTC2_duplicate_vch_no_error` | Duplicate blocked |
| FRV-W2-16 | Bill-wise settlement and outstandings (Agst Ref/Advance/On Account) | W2-BIL-001 | V | VF | `W2_A1`, `W2_A2`, `W2_FTC2_bills_receivable_before/after` | — |
| FRV-W2-17 | Optional voucher (Ctrl+L) exclusion from statements | W2-OPT-001 | V | VF | `W2_R4_daybook`, `W2_R4_balance_sheet` | Excluded from BS/P&L/TB |
| FRV-W2-18 | Post-dated voucher (Ctrl+T) register | W2-PDT-001 | V | VF | `W2_B3`, `W2_B3b` | — |
| FRV-W2-19 | Voucher lifecycle: alter with recalculation, cancel, delete | W2-LIF-001 | V | VF | `W2_A4`, `W2_A5b`, `W2_A6`, `W2_FTC2_before_alter_500/after_alter_750` | BS recalculated as stated |
| FRV-W2-20 | Negative cash warning indicator | W2-VAL-001 | V | VF | `W2_B1` | — |
| FRV-W2-21 | Financial statements: BS/P&L/TB balanced | W2-FIN-001 | V | VF | `W2_R4_*`, `W2_FTC2_final_balance_sheet`, `_profit_loss`, `_trial_balance` | ₹10,000 Dr = Cr |
| FRV-W2-22 | Cost Centres and Cost Categories + summary reports | W2-CST-001 | V | VF | `W2_B7`, `W2_FTC2_cost_category_summary` | ₹1,000 Dr across 700/300 |
| FRV-W2-23 | Budgets and variance | W2-BGT-001 | V | VF | `W2_B6`, `W2_B8`, `W2_ADV2` | — |
| FRV-W2-24 | Multi-currency and unadjusted forex difference | W2-CUR-001 | V | VF | `W2_B6`, `W2_B9`, `W2_ADV3` | ₹20 forex difference surfaced |
| FRV-W2-25 | EDU date restriction and Alt+P block | W2-EDU-001 | R | RS | `W2_B2`, `W2_FAIL_set_date` | Constraint entry, not a capability (F-10) |

**W2 subtotal:** 18 `VF` · 1 `VF~` · 5 `OB` · 1 `RS` = 25.

---

### 5.2 W3 — Inventory, Batches, Godowns, Orders & BOM (24)

*Register: `W3-feature-parity-matrix.md` — **no feature IDs, ordinals only** (F-11). 292 screenshots. Supporting: `W3-completion-report.md`, `W3-findings.md`.*
*Cited `PROJECT-HANDOVER` link `W3/W3-summary.md` does not exist (F-12); the correct artifact is `W3-completion-report.md`.*
*Audit note: 23 of 24 rows describe executed inventory movements reconciled to Stock Summary, P&L, BS and TB. This is the only register whose valuation claims are backed by 14 independent method comparisons (`W3_38_01`–`W3_38_14`).*

| ID | Capability | Source | Rec. | Aud. | Evidence | Note |
|:--|:--|:--|:--:|:--:|:--|:--|
| FRV-W3-01 | Stock Groups and Categories (hierarchical + orthogonal) | W3-#1 | V | VF | `W3_31d` | — |
| FRV-W3-02 | Simple and compound units | W3-#2 | V | VF | `Kg`,`Pcs`,`Box`,`Doz`,`Doz of 12 Pcs` | — |
| FRV-W3-03 | Alternate units on stock items | W3-#3 | V | VF | `W3_26`, `W3_27g` | 1 Box = 24 Pcs |
| FRV-W3-04 | Godowns incl. third-party locations | W3-#4 | V | VF | `W3_24`, `W3_29c` | Our-stock vs third-party isolation |
| FRV-W3-05 | Batch-wise, manufacturing and expiry dates | W3-#5 | V | VF | `W3_12`, `W3_30e`, `W3_39c` | Expiry < Mfg cursor-lock proven |
| FRV-W3-06 | Opening stock (qty, rate, value) | W3-#6 | V | VF | `W3_31e` | ₹15,500 opening |
| FRV-W3-07 | Purchase and sales item invoices | W3-#7 | V | VF | `W3_14`, `W3_21`, `W3_26` | — |
| FRV-W3-08 | Purchase and sales orders + order outstandings | W3-#8 | V | VF | `W3_30f`, `W3_30g` | PO-001 50 Kg, SO-001 48 Pcs |
| FRV-W3-09 | Receipt Note and Delivery Note | W3-#9 | V | VF | `W3_12`, `W3_20b` | Bills-to-come / bills-to-make |
| FRV-W3-10 | Rejections Out and Rejections In | W3-#10 | V | VF | `W3_13`, `W3_30f`, `W3_30g` | — |
| FRV-W3-11 | Stock Journal godown transfer | W3-#11 | V | VF | `W3_24` | Batch and cost preserved |
| FRV-W3-12 | Physical stock verification | W3-#12 | V | VF | `W3_22` | −1 Box shrinkage reconciled |
| FRV-W3-13 | Multiple BOMs | W3-#13 | V | VF | `W3_19f`, `W3_25` | 24 Pcs and 120 Pcs BOMs |
| FRV-W3-14 | Manufacturing journal + scrap + additional cost | W3-#14 | V | VF | `W3_25` | ₹120 labour capitalised → ₹14.13/Pcs |
| FRV-W3-15 | Job work out with component tracking | W3-#15 | V | VF | `W3_33b`, `W3_33o`, `W3_34e`, `W3_34g`, `W3_34h`, `W3_35i` | BOM auto-fill, scrap, completion |
| FRV-W3-16 | Job work in and customer stock isolation | W3-#16 | V | VF | `W3_36d`–`W3_36k` | Customer stock excluded from owned summary |
| FRV-W3-17 | Stock valuation methods (14 methods) | W3-#17 | V | VF | `W3_38_01`–`W3_38_14` | All 14 reconciled to manual math |
| FRV-W3-18 | Reorder levels and reorder status | W3-#18 | V | VF | `W3_15` | 200 Kg level → 50 Kg shortfall |
| FRV-W3-19 | Negative stock warning | W3-#19 | V | VF | `W3_16` | Native prompt |
| FRV-W3-20 | Price lists, price levels and invoice discount column | W3-#20 | V | VF | `W3_26a`, `W3_26` | 5% → ₹570.00 |
| FRV-W3-21 | Inventory report suite (stock/godown/batch/movement/ageing/outstandings) | W3-#21 | V | VF | `W3_29c`, `W3_30a`–`W3_30g`, `W3_31d` | — |
| FRV-W3-22 | Accounting integration (P&L, BS, TB) from inventory | W3-#22 | V | VF | `W3_40b`, `W3_40c`, `W3_40d` | ₹35,168.51 BS; ₹37,040 TB |
| FRV-W3-23 | Inventory voucher alter/cancel/delete with recalculation | W3-#23 | V | VF | `W3_39a`, `W3_39b`, `W3_31a`–`W3_31c` | Qty 10→15, rate 150→160 |
| FRV-W3-24 | Multi-date EDU period (>2 days per month) | W3-#24 | R | RS | S6 date restriction | Constraint entry |

**W3 subtotal:** 23 `VF` · 1 `RS` = 24.

---

### 5.3 W4 — GST, IMS, TDS & TCS (23)

*Register: `W4-feature-parity-matrix.md` — **no feature IDs, ordinals only** (F-11). 778 screenshots. Supporting: `W4-completion-report.md`, `W4-pending-validation.md`, `W4-statutory-reference.md`, `logs/W4_regression_suite_results.log`, `scenarios/`.*
*Audit note: the strongest single-workstream evidence base, but its return-level claims were captured **before** the Regular-scheme vouchers existed (F-08, UC-13). Rows 22 and 23 are not product features (F-10).*

| ID | Capability | Source | Rec. | Aud. | Evidence | Note |
|:--|:--|:--|:--:|:--:|:--|:--|
| FRV-W4-01 | Stock-item HSN and rate configuration (4 items) | W4-#1 | V | VF | `W4_W4_03m_all_4_items_gst_verified_20261127_180615_155` | 39012000 / 39231090 / 3915 @18% |
| FRV-W4-02 | GST tax ledgers under Duties & Taxes | W4-#2 | V | VF | `W4_W4_04a_cgst_ledger_filled_20261127_180711_476`, `W4_W4_04b_igst_ledger_filled_20261127_180721_552` | Central/State/Integrated duty types |
| FRV-W4-03 | Multi-registration management | W4-#3 | V | VF | `W4_W4_44_gst_other_reports_list_20261127_223846_662` | GJ `24AABCF1002A1ZU`, MH `27AABCF1002A1ZO` |
| FRV-W4-04 | Intrastate B2B inward: automatic CGST+SGST | W4-#4 | V | VF | `W4_CGST_autocalced_20261129_103834_869`, `W4_SGST_autocalced_20261129_103841_143`, `W4_W4_daybook_july_verified_20261129_104033_922` | Purchase #11, ₹1,300 → ₹117+₹117 → ₹1,534 |
| FRV-W4-05 | Intrastate B2B outward: automatic CGST+SGST | W4-#5 | V | VF | `W4_SGST_autocalced_20261129_032553_746`, `W4_W4_robust_1534_tax_detailed_20261129_032609_804` | Sales #15, same arithmetic |
| FRV-W4-06 | Date-effective GST registration history (Composition→Regular) | W4-#6 | V | VF | `W4-pending-validation.md` GAP-W4-07 | Tax regime resolves by voucher date |
| FRV-W4-07 | Automatic GST calculation without manual tax entry | W4-#7 | V | VF | `W4_W4_robust_1534_invoice_saved_20261129_032617_335` | Verified on both Sales and Purchase |
| FRV-W4-08 | Reverse Charge Mechanism (configurable flag + Alt+J) | W4-#8 | V | VF | `W4_W4_22_daybook_purchases_after_delete_20261127_215140_680`, `W4_W4_22_stat_adjustment_dialog_20261127_215205_910` | **Caveat:** proves Tally honours the flag, not that plastic-scrap RCM is statutorily due — GAP-W4-01 says it is not notified |
| FRV-W4-09 | Distinct-person inter-state supply → automatic IGST | W4-#9 | V | VF | `W4_W4_fresh_interstate_sales_tax_detailed_20261129_040626_575`, `W4_W4_fresh_interstate_sales_saved_20261129_040634_072` | Sales #16, IGST ₹234 |
| FRV-W4-10 | Job-work movement vouchers (Material Out / In) | W4-#10 | V | VF | `W4_W4_45_material_out_voucher_screen_20261127_223959_472`, `W4_W4_43_jobwork_reports_menu_20261127_223714_864` | Vouchers #1–#3 and #1; SAC 9988 labour |
| FRV-W4-11 | Job-work 1-yr / 3-yr ageing and deemed supply | W4-#11 | D | DC | `W4_W4_43_jobwork_reports_menu_20261127_223714_864` | Menu only; deemed-supply computation never executed |
| FRV-W4-12 | Export under LUT (zero-rated) → GSTR-1 Table 6A | W4-#12 | V | VF | `W4_W4_51_daybook_export_verified_20261127_225008_725`, `W4_W4_53_gstr1_summary_export_sez_20261127_225458_377` | Sales #9 ₹10,000, IGST ₹0 |
| FRV-W4-13 | SEZ supply with IGST → GSTR-1 Table 6B | W4-#13 | V | VF | `W4_W4_52_daybook_sez_verified_20261127_225234_505`, `W4_W4_53_gstr1_detailed_export_sez_20261127_225501_135` | Sales #10 ₹11,800 |
| FRV-W4-14 | Advance receipts, goods vs services distinction | W4-#14 | V | **DG** | `W4_W4_55_daybook_advance_receipt_20261127_225805_498`, `W4_W4_64_final_gstr1_20261128_100539_247` | **UC-06:** a *goods* advance was reported in Table 11A; GAP-W4-02 records the goods/services distinction as an open gap, i.e. the claimed distinction was not verified |
| FRV-W4-15 | TDS u/s 194C deduction and Form 26Q return | W4-#15 | V | OB* | `W4_W4_62_form_26q_screen_20261128_100401_076` | Return structure and categorization (32/40) observed; **rate/threshold logic untested** per GAP-W4-03 |
| FRV-W4-16 | TCS u/s 206C collection and Form 27EQ return | W4-#16 | V | OB* | `W4_W4_63_form_27eq_screen_20261128_100439_573` | Return structure observed; collection amount logic untested per GAP-W4-03 |
| FRV-W4-17 | GSTR-2B reconciliation and IMS action states | W4-#17 | O | OB | `W4_W4_65_gstr2b_reconciliation_screen_20261128_100942_387` | Part A / Part B buckets, 4 matched, 0 uncertain; portal sync restricted |
| FRV-W4-18 | Credit Note / Debit Note with original-invoice linkage | W4-#18 | O | OB | `W4_W4_65_credit_note_screen_20261128_100948_722`, `W4_W4_65_debit_note_screen_20261128_100951_991` | Row text also asserts Table 9B mapping under an `Observed` status — internally inconsistent |
| FRV-W4-19 | e-Way Bill offline workflow and JSON payload | W4-#19 | O | OB | `W4_W4_65_eway_bill_report_screen_20261128_100945_371` | No payload file produced |
| FRV-W4-20 | Live e-Way Bill / e-Invoice portal submission | W4-#20 | R | RS | S6 + GSP/IRP credentials | — |
| FRV-W4-21 | ITC utilisation sequence (Rule 88A) | W4-#21 | D | DC | Rule 88A; `W4_W4_64_final_balance_sheet_20261128_100533_244` | `Documented` applied to a *statutory rule*, not a Tally capability — mis-categorised |
| FRV-W4-22 | Double-entry GL reconciliation as a control | W4-#22 | V | NA | `W4_W4_64_final_trial_balance_20261128_100535_187`, `…_balance_sheet_…100533_244` | Not a separate capability — duplicate of FRV-W2-21 (F-10) |
| FRV-W4-23 | Automated regression suite execution | W4-#23 | V | NA | `logs/W4_regression_suite_results.log` | Test process, not a Tally capability (F-09, F-10) |

**W4 subtotal:** 12 `VF` · 2 `OB*` · 3 `OB` · 2 `DC` · 1 `RS` · 1 `DG` · 2 `NA` = 23.

---

### 5.4 W5 — Banking & Bank Reconciliation (18)

*Register: `W5-feature-parity-matrix.md`. 67 screenshots. Supporting: `W5-completion-report.md`, `W5-pending-validation.md`.*
*Audit note: W5 is the only workstream whose matrix uses S4's five-state vocabulary correctly — and the only one whose own live session **disproves** several of its own rows (F-06, F-07).*

| ID | Capability | Source | Rec. | Aud. | Evidence | Note |
|:--|:--|:--|:--:|:--:|:--|:--|
| FRV-W5-01 | Bank ledger master (A/c, IFSC, branch) | W5-BNK-01 | V | VF | `W5_W5_02_bank_details_filled` | Persisted on `Finvia Bank` |
| FRV-W5-02 | Cheque book configuration (range CHQ-BOOK-01, 100001–100050) | W5-BNK-02 | V | VF | `W5_W5_03_cheque_book_screen` | 50 leaves |
| FRV-W5-03 | Cheque printing configuration | W5-BNK-03 | V | **DG** | `W5_W5_08_cheque_register_overview` | **UC-04:** evidence is a register overview showing `Printed?: No`; printing is disabled in EDU per W2-EDU-001. Cannot be `Functionally Verified` |
| FRV-W5-04 | Cheque payment vouchers | W5-BNK-04 | V | VF | `W5_W5_07d_daybook_verified` | Payments #3/#4 ₹5,000 each |
| FRV-W5-05 | Cheque Register hierarchy (summary/range/instrument-wise) | W5-BNK-05 | V | VF | `W5_W5_08b_cheque_register_leafs` | Rendered from persisted cheques |
| FRV-W5-06 | Cheque status alteration (Alt+S) | W5-BNK-06 | O | OB | `W5_W5_08b_cheque_register_banks_list` | Observed only; no leaf status changed |
| FRV-W5-07 | Payment advice per vendor | W5-BNK-07 | V | VF | `W5_W5_09_payment_advice_screen` | ₹10,000 across 2 vouchers |
| FRV-W5-08 | Post-dated cheque management | W5-BNK-08 | V | **DG** | `W5_W5_09_post_dated_register_detailed` | **UC-05:** a *summary screen* was captured; no post-dated cheque was created in W5 |
| FRV-W5-09 | BRS summary with reconciliation arithmetic | W5-BNK-09 | V | VF | `W5_W5_10_brs_summary_reconciled`, `W5_W5_live_finvia_bank_brs_20261129` | ₹1,000 books; ₹11,000 withdrawals; ₹12,000 deposits — arithmetic reconciles |
| FRV-W5-10 | Manual BRS value-date reconciliation, persisted | W5-BNK-10 | V | **DG** | `W5_W5_12_bank_dates_updated` **vs** `W5_W5_live_finvia_bank_brs_20261129` | **UC-01 / F-07:** the 29-Nov session shows the reconciliation reverted (5 unreconciled). Persistence is disproved by the same document |
| FRV-W5-11 | Opening BRS (Alt+H) for pre-books items | W5-BNK-11 | V | **DG** | `W5_W5_13_opening_brs_form` | **UC-02:** sub-form screenshot only; no opening item entered, no effect on expected balance demonstrated |
| FRV-W5-12 | Bank statement import formats (CSV/Excel/XML/CamT.053/MT940/OFX) | W5-BNK-12 | O | OB | `W5_W5_13_imported_bank_data_screen` | Format list read from screen; no file parsed |
| FRV-W5-13 | Automatic matching tiers and unmatched-voucher creation | W5-BNK-13 | D | DC | GAP-W5-02 (tiers 1–3) | Never executed |
| FRV-W5-14 | Cheque deposit slip generation | W5-BNK-14 | V | **DG** | `W5_W5_13_cheque_deposit_slip_screen` | **UC-03:** bank-selection menu only; no slip generated |
| FRV-W5-15 | Cash deposit slip with denomination table | W5-BNK-15 | O | OB | `W5_W5_13_deposit_slip_types` | Layout only |
| FRV-W5-16 | Electronic payments (e-Payments / host-to-host) | W5-BNK-16 | R | RS | Menu shows `Not Applicable`; TSS required | — |
| FRV-W5-17 | EDU banking restrictions (dates, live feeds) | W5-BNK-17 | D | DC | S6 | Constraint entry, not a capability |
| FRV-W5-18 | BankingMenu screen classifier (automation) | W5-BNK-18 | R | NA | `W5_FAIL_unknown_screen_return_*` | **Not a Tally feature** — an automation-engine defect (F-10); GAP-W5-05 still open, and its claimed fix was never live-tested |

**W5 subtotal:** 6 `VF` · 5 `DG` · 3 `OB` · 2 `DC` · 1 `RS` · 1 `NA` = 18.

---

### 5.5 W6 — Payroll & Statutory (28 canonical)

*Two registers with colliding IDs (F-04):*
* **A** = `W6-feature-parity-matrix.md`, `W6-PAY-01..24` (header reads "Frozen: Pending completion").
* **B** = `W6-completion-report.md` §4, `W6-PAY-01..20`.

*Merge rule (R5): rows describing the same capability are merged and both legacy IDs recorded; capabilities unique to one register are added. 44 rows → 28 capabilities. 36 screenshots, all from register A.*

| ID | Capability | Source | Rec. | Aud. | Evidence | Note |
|:--|:--|:--|:--:|:--:|:--|:--|
| FRV-W6-01 | Enable Payroll in F11 | A01 / B01 | V / V | **CF** | A: `W6_01_f11_features_before` | **Conflict:** W1 findings record `Maintain Payroll = No` (FRV-W1-15); B01 claims "enabled and saved". Current company state unresolvable from documents |
| FRV-W6-02 | Enable Payroll Statutory in F11 | B02 only | V | **CF** | none cited | No screenshot; W1 shows the toggle greyed out behind its parent |
| FRV-W6-03 | Payroll menu structure (Gateway → Payroll) | A02 / B03 | V / O | OB* | `W6_01_payroll_menu_structure` | Menu captured; the two registers disagree on status |
| FRV-W6-04 | Pay head creation — earnings (Basic/HRA/Conveyance) | A03 / B04 | V / D | OB* | `W6_02_basic_pay_form`, `W6_02_hra_form`, `W6_02_conveyance_form` | Forms filled; no pay-head list showing persistence |
| FRV-W6-05 | Pay head creation — statutory deductions (PF/ESI/PT) | A04 / B05 | V / D | OB* | `W6_02_employee_pf_form`, `W6_02_employee_esi_form`, `W6_02_professional_tax_form` | Same — persistence not shown |
| FRV-W6-06 | Employee master creation | A05 / B07 | V / D | VF | `W6_03_rahul_basic_details`, `W6_03_priya_basic_details`, `W6_03_employee_list_after` | 2 employees persisted (EMP-001/002) |
| FRV-W6-07 | Employee groups (primary cost centre) | A06 / B06 | V / D | OB* | `W6_03_employee_list_after` | Default group used; nothing created |
| FRV-W6-08 | Attendance / production types | A07 / B08 | O / D | OB | `W6_04_attendance_types_list` | Default types inspected only |
| FRV-W6-09 | Salary details / structure setup | B09 only | D | DC | none | GAP-W6-01: assignment is the precondition for auto-fill and was never configured |
| FRV-W6-10 | Attendance voucher entry (Ctrl+F5) | B10 only | D | DC | none | Cited in prose; not in register A |
| FRV-W6-11 | Payroll voucher creation | A08 / B11 | V / D | OB* | `W6_05_payroll_voucher_form`, `W6_05_payroll_voucher_filled` | Filled; no posted amount, no paysheet reconciliation |
| FRV-W6-12 | Payroll Auto Fill (Alt+A) | A09 / B11 | V / D | OB* | `W6_05_payroll_autofill_dialog` | Dialog captured; computed values unverified (GAP-W6-02) |
| FRV-W6-13 | Pay Sheet report | A10 / B18 | O / D | OB | `W6_06_pay_sheet` | — |
| FRV-W6-14 | Pay Slip report | A11 / B17 | O / D | OB | `W6_06_payslip_screen` | — |
| FRV-W6-15 | Employee pay statement | A12 only | O | OB | `W6_06_employee_pay_statement` | — |
| FRV-W6-16 | Statutory reports menu (PF/ESI/PT/24Q) | A13 only | O | OB | `W6_06_statutory_reports_menu` | — |
| FRV-W6-17 | Overtime / bonus vouchers | A14 only | D | DC | none | — |
| FRV-W6-18 | Arrear processing | A15 only | D | DC | none | — |
| FRV-W6-19 | Loan / salary advance deduction | A16 / B16 | D / D | DC | none | GAP-W6-04 |
| FRV-W6-20 | Bank payment summary / salary advice | A17 / B19 | O / D | OB | none | Register A cites no screenshot for this row |
| FRV-W6-21 | EPF computation (12% employee; 3.67%/8.33% employer) | A18 / B12 | D / D | DC | EPF Scheme 1952 | **GAP-W6-02: statutory amounts never computed** |
| FRV-W6-22 | ESI computation (0.75% employee; 3.25% employer) | A18 / B13 | D / D | DC | ESI Act | Same gap |
| FRV-W6-23 | Professional tax state slabs | A19 / B14 | D / D | DC | Gujarat slab cited | No slab configured or computed |
| FRV-W6-24 | Salary TDS u/s 192 | A22 / B15 | D / D | DC | Income-tax Act | Not tested |
| FRV-W6-25 | Form 24Q quarterly return | A20 / B15 | D / D | DC | Return structure | e-filing restricted |
| FRV-W6-26 | PF/ESI e-returns and ECR text file | A21 / B20 | R / R | RS | Licence restriction | — |
| FRV-W6-27 | Employee categories | A23 only | D | DC | none | — |
| FRV-W6-28 | Multiple payroll cost categories | A24 only | D | DC | none | Requires F11 `More than ONE Payroll/Cost Category` |

**W6 subtotal:** 1 `VF` · 6 `OB*` · 6 `OB` · 12 `DC` · 1 `RS` · 2 `CF` = 28.

---

### 5.6 W7 — Reporting, Drill-Down & Keyboard Navigation (20)

*Register: embedded in `W7-completion-report.md` §5. **No parity matrix file and no screenshots directory exist** (F-12). Every `Functionally Verified` claim here is a cross-reference to another workstream's evidence, hence threaded as `VF~` unless the capability was demonstrably exercised (Day Book, shortcut engine).*

| ID | Capability | Source | Rec. | Aud. | Evidence | Note |
|:--|:--|:--|:--:|:--:|:--|:--|
| FRV-W7-01 | Gateway primary navigation tree | W7-REP-01 | V | VF~ | "verified across W1–W5" | No W7-local evidence |
| FRV-W7-02 | Balance Sheet drill-down hierarchy | W7-REP-02 | V | VF~ | REG-06 `W4_64_final_reconciliation` | Cited artifact shows a BS, not multi-level drilling |
| FRV-W7-03 | P&L structure and drill-down | W7-REP-03 | V | VF~ | W3, REG-06 | Same limitation |
| FRV-W7-04 | Stock Summary item and batch exploration | W7-REP-04 | V | VF~ | cites "W2 inventory inspection" | **Citation error** — inventory was W3, not W2 |
| FRV-W7-05 | Ratio Analysis (16+ ratios) | W7-REP-05 | D | DC | TallyHelp | Never opened |
| FRV-W7-06 | Day Book multi-filter and detailed view (Alt+F5) | W7-REP-06 | V | VF | REG-01 `W4_48_inspect_daybook`, W2 day-book verification | Genuinely exercised |
| FRV-W7-07 | Cash / Bank Book summary and registers | W7-REP-07 | V | VF~ | "W5 bank reconciliation suite" | No cash-book capture in W7 |
| FRV-W7-08 | Ledger monthly summary and running balance | W7-REP-08 | V | VF~ | W3 / W4 GL reconciliation | — |
| FRV-W7-09 | Outstandings and ageing analysis | W7-REP-09 | D | DC | Bill-wise engine | Bill *outstandings* verified in FRV-W2-16; ageing slabs never tested |
| FRV-W7-10 | Cost Centre and Category summary reports | W7-REP-10 | V | VF~ | `W2_FTC2_cost_category_summary` | Concrete, but W2-local |
| FRV-W7-11 | Movement Analysis (party/item) | W7-REP-11 | D | DC | TallyHelp | — |
| FRV-W7-12 | Stock Query single-window view | W7-REP-12 | D | DC | TallyHelp | — |
| FRV-W7-13 | Comparative multi-column reporting (Alt+C) | W7-REP-13 | D | DC | GAP-W7-01 | — |
| FRV-W7-14 | Columnar sales/purchase registers (F8) | W7-REP-14 | D | DC | TallyHelp | — |
| FRV-W7-15 | Change View (Ctrl+H) and Basis of Values (Ctrl+B) | W7-REP-15 | D | DC | TallyHelp | — |
| FRV-W7-16 | Range Filter (Alt+F12) and Value Filter (Ctrl+F12) | W7-REP-16 | D | DC | TallyHelp | No filter executed |
| FRV-W7-17 | Go To (Alt+G) and Switch To (Ctrl+G) | W7-REP-17 | V | VF | `W4_08b_open_gstr1_goto` | Alt+G proven; Ctrl+G never exercised — claim is half-supported |
| FRV-W7-18 | Global shortcut engine (Ctrl+A / Ctrl+Q / Esc) | W7-REP-18 | V | VF | W1-CMP-003, automation baseline | — |
| FRV-W7-19 | Inline master creation (Alt+C) / alteration (Ctrl+Enter) | W7-REP-19 | V | VF~ | "W2, W3, W4 voucher entries" | Alteration proven in W2; Alt+C on-the-fly creation not specifically evidenced |
| FRV-W7-20 | Exception reports (Ctrl+J: negative stock, overdue bills) | W7-REP-20 | D | DC | TallyHelp | Negative-stock *warning* verified in FRV-W3-19; exception report not opened |

**W7 subtotal:** 3 `VF` · 8 `VF~` · 9 `DC` = 20.

---

### 5.7 W8 — XML-over-HTTP, ODBC & Import/Export (10)

*Register: embedded in `W8-completion-report.md` §5. **No matrix file, no screenshots.** Contract/schema content is documentation-derived and internally coherent. No socket, DSN, import file or export file exists anywhere in the corpus (GAP-W8-01, GAP-W8-02).*

| ID | Capability | Source | Rec. | Aud. | Evidence | Note |
|:--|:--|:--|:--:|:--:|:--|:--|
| FRV-W8-01 | XML-over-HTTP server on port 9000 | W8-INT-01 | D | DC | Tally developer reference | Socket never opened |
| FRV-W8-02 | Master export XML envelope schema | W8-INT-02 | D | DC | Spec | Sample envelope written, never sent |
| FRV-W8-03 | Master import XML schema (ledger/item/group) | W8-INT-03 | D | DC | Spec | — |
| FRV-W8-04 | Voucher import XML schema (accounting + invoice) | W8-INT-04 | D | DC | Spec | Includes `ISDEEMEDPOSITIVE` sign convention — architecturally important |
| FRV-W8-05 | XML response and error parsing contract | W8-INT-05 | D | DC | `<CREATED>/<ALTERED>/<LINEERROR>` | — |
| FRV-W8-06 | 64-bit ODBC server architecture and setup | W8-INT-06 | D | DC | TallyODBC spec | GAP-W8-02: DSN requires admin install |
| FRV-W8-07 | Relational SQL query interface over TDL collections | W8-INT-07 | D | DC | Spec + 2 sample queries | No query executed |
| FRV-W8-08 | Batch master import via XML file (Alt+O) | W8-INT-08 | D | DC | Spec | Not executed |
| FRV-W8-09 | Batch transaction import via XML file (Alt+O) | W8-INT-09 | D | DC | Spec | Not executed |
| FRV-W8-10 | Multi-format report export (Alt+E: Excel/PDF/JSON) | W8-INT-10 | V | **DG** | "Verified in W4 (GSTR JSON export)" | **UC-07:** no export artifact exists; the W4 citation is a GSTR-1 *on-screen report*, and W4 itself rated offline e-Way export as `Observed` |

**W8 subtotal:** 9 `DC` · 1 `DG` = 10.

---

### 5.8 W9 — EDU Restrictions & Remaining Gaps (10)

*Register: embedded in `W9-completion-report.md` §5. **No matrix file, no screenshots.** Mostly statutory specification rather than tested behaviour; two entries are constraint statements, not capabilities.*

| ID | Capability | Source | Rec. | Aud. | Evidence | Note |
|:--|:--|:--|:--:|:--:|:--|:--|
| FRV-W9-01 | Arbitrary transaction-date support | W9-GAP-01 | R/Spec | RS | S6 date restriction; ISO-8601 design | Constraint + design statement |
| FRV-W9-02 | Section 206C(1H) omission and Income-tax Act 2025 dual mapping | W9-GAP-02 | D | DC | Statutory omission 1-Apr-2025; new Act 1-Apr-2026 | No rate/threshold table in corpus |
| FRV-W9-03 | Section 206C(1F) motor-vehicle TCS (1% over ₹10 lakh) | W9-GAP-03 | D | DC | Statute | Not tested |
| FRV-W9-04 | GSTN IMS books-vs-portal synchronisation | W9-GAP-04 | D | DC | GSTN IMS schema | Related on-screen evidence is `Observed` only (FRV-W4-17) |
| FRV-W9-05 | Immutable MCA audit trail / edit log | W9-GAP-05 | D | DC | GSR 235(E) | Tally's own Edit Log never exercised; only a `No` default was observed (FRV-W1-19) |
| FRV-W9-06 | Connected Banking direct e-payment API | W9-GAP-06 | R/Spec | RS | Tally Connected Banking spec | — |
| FRV-W9-07 | WhatsApp Business document dispatch | W9-GAP-07 | D | DC | Meta Cloud API | — |
| FRV-W9-08 | Schedule III Division I financial statements | W9-GAP-08 | D | DC | ICAI taxonomy | GAP-W7-02: Excel template tool untested |
| FRV-W9-09 | Tally.NET multi-branch data synchronisation | W9-GAP-09 | D | DC | Tally.NET protocol | — |
| FRV-W9-10 | TallyVault zero-knowledge encryption, hashing verified | W9-GAP-10 | V | **DG** | "verified in W1" | **UC-08:** W1 only opened the TallyVault dialog (FRV-W1-09). No password was set, no encryption applied, no hashing inspected |

**W9 subtotal:** 7 `DC` · 2 `RS` · 1 `DG` = 10.

---

### 5.9 Part A coverage summary

| WS | Capabilities | VF | VF~ | OB* | OB | DC | RS | DG | NA | CF |
|:--|--:|--:|--:|--:|--:|--:|--:|--:|--:|--:|
| W1 Company/Security/F11/F12 | 21 | 0 | 0 | 17 | 1 | 0 | 2 | 0 | 1 | 0 |
| W2 Accounting masters & vouchers | 25 | 18 | 1 | 0 | 5 | 0 | 1 | 0 | 0 | 0 |
| W3 Inventory/Orders/BOM | 24 | 23 | 0 | 0 | 0 | 0 | 1 | 0 | 0 | 0 |
| W4 GST/IMS/TDS/TCS | 23 | 12 | 0 | 2 | 3 | 2 | 1 | 1 | 2 | 0 |
| W5 Banking & BRS | 18 | 6 | 0 | 0 | 3 | 2 | 1 | 5 | 1 | 0 |
| W6 Payroll & statutory | 28 | 1 | 0 | 6 | 6 | 12 | 1 | 0 | 0 | 2 |
| W7 Reporting & keyboard | 20 | 3 | 8 | 0 | 0 | 9 | 0 | 0 | 0 | 0 |
| W8 XML/ODBC/Import-Export | 10 | 0 | 0 | 0 | 0 | 9 | 0 | 1 | 0 | 0 |
| W9 EDU gaps & remaining | 10 | 0 | 0 | 0 | 0 | 7 | 2 | 1 | 0 | 0 |
| **Total** | **179** | **63** | **9** | **25** | **18** | **41** | **9** | **8** | **4** | **2** |

**Audited distribution (179):** Verified 63 (35.2%) · Verified-indirect 9 (5.0%) · Observed-tier recorded as verified 25 (14.0%) · Observed 18 (10.1%) · Documented 41 (22.9%) · Restricted 9 (5.0%) · Unsupported 8 (4.5%) · Non-feature 4 (2.2%) · Conflicting 2 (1.1%). *(Rounded; sums to 100% ±0.1.)*

**Verified-equivalent (VF + VF~) = 72 / 179 = 40.2%.** Observed-tier total (OB* + OB) = 43 / 179 = 24.0%. Against the full 219-item surface the verified rate is 72 / 219 = **32.9%**.

---

## 6. Part B — Unregistered Capabilities (40 missing features)

These capabilities appear in the Phase 1 parity target (S2) but have **no row in any of the nine workstream registers**. Each is a Phase 3 requirement with zero research evidence. `Status = MI` throughout.

### 6.1 Accounting, company and data management (8)

| ID | Capability | Phase 1 ref | Nearest partial coverage | Impact if built from assumption |
|:--|:--|:--|:--|:--|
| FRV-U-01 | Multi-company concurrent operation (create/select/switch/shut across companies) | S2 §1 Company | Menu items only (FRV-W1-04) | Company-scoped data model and session model |
| FRV-U-02 | Interest calculation — simple and compound (ledger/debit-note interest) | S2 §1 Accounting; §4 Statements | F11 toggle only (FRV-W1-11) | Interest accrual engine, postings, interest reports |
| FRV-U-03 | Tally Edit Log / Audit Trail as a live function | S2 §1 Company; §4 Exceptions | Toggle observed `No` (FRV-W1-19); spec in FRV-W9-05 | MCA audit trail design (the build requirement is documented, the Tally behaviour is not) |
| FRV-U-04 | Backup (company data) | S2 §1 Data Management | `W2-backup-recovery-procedure.md` describes *audit* backups, not the Tally feature | Backup/restore UX, retention, encryption |
| FRV-U-05 | Restore | S2 §1 Data Management | as above | Restore validation, partial-restore semantics |
| FRV-U-06 | Split company data | S2 §1 Data Management | none | Period partitioning, referential integrity across splits |
| FRV-U-07 | Repair / Rewrite data | S2 §1 Data Management | none | Data-integrity tooling and index rebuild |
| FRV-U-08 | TDL customisation and TCP add-ons | S2 §5 Extensibility | none | Extension/plugin model is a direct parity surface for a modern ERP |

### 6.2 Inventory and order processing (2)

| ID | Capability | Phase 1 ref | Nearest partial coverage | Impact |
|:--|:--|:--|:--|:--|
| FRV-U-09 | Pre-closure of orders | S2 §1 Order Processing | Order closure only via Material In (FRV-W3-15) | Order-lifecycle state machine |
| FRV-U-10 | Order outstandings as a distinct report family (PO/SO) | S2 §4 Inventory Books | Covered inside FRV-W3-08 and the W3 report suite | Low — represented, verify report parity |

### 6.3 GST and IMS (11)

| ID | Capability | Phase 1 ref | Nearest partial coverage | Impact |
|:--|:--|:--|:--|:--|
| FRV-U-11 | Online HSN/SAC validation | S2 §1 GST | Offline HSN config only (FRV-W4-01) | Validation-service contract; EDU-restricted |
| FRV-U-12 | Fetch party details by GSTIN/UIN | S2 §1 GST; §5 Portal | none | Master auto-population UX |
| FRV-U-13 | GSTR-2A reconciliation | S2 §1 GST; §4 Statutory | 2B only (FRV-W4-17) | Distinct reconciliation surface |
| FRV-U-14 | GSTR-4 / CMP-08 composition returns | S2 §1 GST | Composition *period* proven (FRV-W4-06), returns not | **High** — composition interval is a proven test fact, yet no composition return exists |
| FRV-U-15 | IMS Books View report (distinct report) | S2 §1 GST; §4 Statutory | IMS action states inside FRV-W4-17 and FRV-W9-04 | ITC eligibility state machine |
| FRV-U-16 | 30-day GST portal session management | S2 §1 GST; §5 Portal | none | Session/token lifecycle |
| FRV-U-17 | Global and per-return GST effective-date updates | S2 §1 GST | Registration effective dates only (FRV-W4-06) | Rate-master versioning |
| FRV-U-18 | Tobacco MRP tax-inclusive support | S2 §1 GST | none | Tax-inclusive valuation path; absent from the entire corpus |
| FRV-U-19 | e-Way Bill bulk generation and voucher-exclusion flag | S2 §1 GST | Single offline flow observed (FRV-W4-19) | Bulk payload batching |
| FRV-U-20 | GSTR Annual Computation | S2 §4 Statutory | none | Annual return aggregation |
| FRV-U-21 | HSN/SAC Summary report | S2 §4 Statutory | HSN config only | HSN-wise aggregation |

### 6.4 TDS and TCS (5)

| ID | Capability | Phase 1 ref | Nearest partial coverage | Impact |
|:--|:--|:--|:--|:--|
| FRV-U-22 | Lower / zero deduction certificates (Form 15G/15H, 197) | S2 §1 TDS/TCS | none | Certificate register and rate override — a real compliance exposure |
| FRV-U-23 | Form 27Q (non-resident TDS) | S2 §1; §4 Statutory | 26Q and 27EQ only | Non-resident payment handling |
| FRV-U-24 | Deductee / collectee type classification | S2 §1 TDS/TCS | GAP-W4-03 records it as untested | Rate selection logic; gate for FRV-W4-15 and FRV-W4-16 |
| FRV-U-25 | TDS Outstandings report | S2 §4 Statutory | none | Payable tracking |
| FRV-U-26 | e-TDS / e-TCS module and FVU integration | S2 §1 TDS/TCS | W9 §2.2 FVU spec statement | Filing pipeline |

### 6.5 Payroll (1)

| ID | Capability | Phase 1 ref | Nearest partial coverage | Impact |
|:--|:--|:--|:--|:--|
| FRV-U-27 | NPS / PRAN handling | S2 §1 Payroll | PRAN listed as an employee field only (W6 §2.2) | Statutory deduction family entirely unmodelled |

### 6.6 Banking (2)

| ID | Capability | Phase 1 ref | Nearest partial coverage | Impact |
|:--|:--|:--|:--|:--|
| FRV-U-28 | Potential Matches Summary | S2 §1 Banking | Matching tiers documented (FRV-W5-13) | Reviewer UX for reconciliation |
| FRV-U-29 | Multi-voucher creation with bill-wise details | S2 §1 Banking | Bill-wise verified in accounting (FRV-W2-16), not in banking batch entry | Batch payment posting |

### 6.7 Reports (8)

| ID | Capability | Phase 1 ref | Nearest partial coverage | Impact |
|:--|:--|:--|:--|:--|
| FRV-U-30 | Statistics report | S2 §4 Account Books | none | — |
| FRV-U-31 | Cash Flow (operating/investing/financing) | S2 §4 Cash & Funds Flow | none | **High** — a primary financial statement with no register entry |
| FRV-U-32 | Funds Flow (working-capital changes) | S2 §4 Cash & Funds Flow | none | **High** — same |
| FRV-U-33 | Group Summary and Group Vouchers reports | S2 §4 Account Books | Ledger-level only (FRV-W7-08) | Group aggregation semantics |
| FRV-U-34 | Stock Transfers register | S2 §4 Inventory Books | Stock Journal postings (FRV-W3-11) | Transfer audit trail |
| FRV-U-35 | Physical Stock Register | S2 §4 Inventory Books | Physical stock posting (FRV-W3-12) | Verification audit trail |
| FRV-U-36 | Negative Ledgers exception report | S2 §4 Exceptions | Negative *cash* and negative *stock* only | Ledger-sign exception logic |
| FRV-U-37 | Data Analysis / Voucher Verification reports | S2 §4 Exceptions | none | Data-integrity reporting |

### 6.8 Documents, printing and interfaces (3)

| ID | Capability | Phase 1 ref | Nearest partial coverage | Impact |
|:--|:--|:--|:--|:--|
| FRV-U-38 | Invoice print-template engine (multi-logo, watermark, header/footer, T&C, RGB/font themes, per-voucher default) | S2 §2 Printing | Printing blocked in EDU (FRV-W2-25); no template row anywhere | **High** — the largest single unregistered surface |
| FRV-U-39 | Auto wrap text, default export path and format | S2 §2 Printing/Export | none | Report-output configuration |
| FRV-U-40 | OAuth2 e-mail dispatch (Alt+M) | S2 §2; §5 Integrations | `M: Share` seen in the nav bar only (FRV-W1-01) | Notification/transport contract |

### 6.9 What Part B implies

1. **The claim "100% of Phase 1 inventory" (S1 §3.1, S3 §3 Total row) is false** in the only sense it can be tested: 40 capabilities named in the Phase 1 inventory have no register row. They are not peripheral — interest calculation, cash flow, funds flow, the data-management family and the print-template engine are first-release expectations in a Tally parity product.
2. **Phase 1 is not a feature enumeration.** It names *modules and capability clusters* (13 modules, ~30 F11 toggles, ~30 voucher types, ~60 report names, 5 integration families, ~40 shortcuts). A count of 138 was never derivable from it, which is why 138 cannot be reproduced by any downstream table.
3. **Part B is a requirements backlog, not a research failure.** Each entry needs a research pass before Phase 3 scoping — not necessarily before coding starts.

---

## 7. Unsupported or Overstated Verification Claims

The following claims cannot stand as written. Each is either contradicted by a frozen artifact or unsupported by the artifact it cites.

| ID | Claim as written | Where | Why it fails | Correct status |
|:--|:--|:--|:--|:--|
| **UC-01** | Manual BRS value-date reconciliation `Functionally Verified`, value date `2-Apr-26` persisted | W5-BNK-10 | The same report's 29-Nov live session shows reconciliation reverted and 5 items unreconciled; the report itself calls it an EDU persistence limitation | `DG` — non-persistence demonstrated |
| **UC-02** | Opening BRS `Functionally Verified` | W5-BNK-11 | Evidence is one screenshot of a sub-form; no opening item entered, no effect on expected balance shown | `OB` |
| **UC-03** | Cheque deposit slip `Functionally Verified` | W5-BNK-14 | Evidence is a bank-selection menu; no slip generated | `OB` |
| **UC-04** | Cheque printing `Functionally Verified` | W5-BNK-03 | Cited screenshot shows `Printed?: No`; printing is disabled in EDU (W2-EDU-001) | `RS` |
| **UC-05** | Post-dated cheque management `Functionally Verified` | W5-BNK-08 | Evidence is a monthly summary screen; no post-dated cheque created in W5 | `OB` |
| **UC-06** | Advance receipts goods-vs-services distinction `Functionally Verified` | W4-#14 | A *goods* advance was reported in Table 11A, while GAP-W4-02 records the distinction as an open statutory gap | `DG` |
| **UC-07** | Multi-format report export `Functionally Verified` via "W4 GSTR JSON export" | W8-INT-10 | No export file exists in the corpus; the citation is an on-screen GSTR-1 report; W4 itself rated the comparable offline export `Observed` | `DG` |
| **UC-08** | TallyVault encryption with "master password and company directory hashing verified" | W9-GAP-10 | W1 only opened the dialog; no password set, no encryption applied, no hash inspected | `DG` |
| **UC-09** | Verified (58), Observed (24), Documented (50), Restricted (6) | S3 §3 box, S1 §3.1 | Its own table rows sum to 70 / 24 / 51 / 3. The registers claim 107 verified | Unsupported subtotal block (F-03) |
| **UC-10** | W6 contributes 2 verified and 16 documented | S3 §3 table | Register A records 8 / 6 / 9 / 1; register B records 2 / 1 / 16 / 1. The consolidated row adopts B and discards A without stating so | Unresolved register conflict (F-04) |
| **UC-11** | W1 features listed as `Verified` (12 verified, 3 observed per consolidated) | S3 §3, W1 matrix | W1's own legend defines Verified as screenshot/UIA observation; the matrix contains 0 Observed rows | Definition drift (F-05) |
| **UC-12** | 8 W7 capabilities `Functionally Verified` | W7 §5 | W7 has no screenshots and no matrix; all eight are cross-references to other workstreams | `VF~` |
| **UC-13** | GSTR-1 and GSTR-3B table mappings verified (Tables 4, 6A, 6B, 11A, 3.1(a)(b)(d), 3.2, 4(A)(5)) | W4 matrix, W4 CR | Return evidence is dated 28-Nov 10:05; Regular-scheme vouchers were created 29-Nov 03:26–10:40. The mappings therefore rest on Composition-period vouchers (Sales #5, Purchase #6) that GAP-W4-07 marks "requiring revalidation" | Partially supported — proven for Composition-interval data only |
| **UC-14** | "6/6 regression PASS … exit code 0" treated as verification of statutory correctness | W4 CR §2, W5 CR §5 | The log shows navigation + screenshot + exit per scenario with no numerical assertion; the per-scenario exit code is recorded blank; the report cites 28-Nov while the log is 29-Nov | Smoke test, not assertion (F-09) |
| **UC-15** | "100% Backed by Evidence or Specs" | S3 §3 Total row | 40 Phase-1 capabilities have no row; 8 rows are contradicted; 2 unresolved | False as stated |
| **UC-16** | "All Research Deliverables … frozen" with W3-summary linked | S1 §2, §5 | `W3/W3-summary.md` does not exist; `CHECKPOINT.md` mandated by the protocol is absent | Artifact-integrity defect (F-12) |

---

## 8. Evidence Integrity Findings

### 8.1 Artifact presence audit

| Artifact | Referenced by | Present |
|:--|:--|:--:|
| `docs/phase1-research/02-tallyprime-7.1-feature-inventory.md` | S1, S3 | yes |
| `docs/phase2-research/PHASE2-CONSOLIDATED-RESEARCH-REPORT.md` | S1 | yes |
| `docs/phase2-research/W3/W3-summary.md` | **S1 §2** | **NO** |
| `docs/phase2-research/W4/logs/W4_regression_suite_results.log` | S1, S3, W4, W5 | yes (186 lines) |
| `docs/phase2-research/backups/100002_post_W5_closure.zip` | S1 §5 | yes (215,556 bytes) |
| `docs/phase2-research/backups/100002_post_W4_closure.zip` | W4 CR | yes (216,036 bytes) |
| `docs/phase2-research/STOP` | S1 §5 | yes |
| `docs/phase2-research/CHECKPOINT.md` | **RESEARCH-PROTOCOL** | **NO** |
| `tools/tally-automation/TallyAutomation.psm1` | W2, W4, W5 | yes |
| `tools/tally-automation/Start-DesktopWatcher.ps1` | W2, W3, W5 | yes |
| `docs/phase2-research/Run-W5Job.ps1` | W5 §9.1 | yes |
| `docs/phase2-research/Run-WatcherRegression.ps1` | W4, W5 | yes |
| W7 / W8 / W9 parity matrices | S1 §2 (implied) | **NO** |
| W7 / W8 / W9 screenshots | S3 (implicitly, as evidence) | **NO — no directories** |

Screenshot inventory verified on disk: W1 31, W2 135, W3 292, W4 778, W5 67, W6 36, W7 0, W8 0, W9 0.

### 8.2 Definition drift — the four "Verified" definitions in use

| Source | Its definition | Protocol tier it actually describes |
|:--|:--|:--|
| **W1 matrix** legend | "Directly observed live … screenshots / UIA / REA evidence" | **Observed** |
| **W2 matrix** legend | "Executed end-to-end … verified in Day Book / Reports / Financial Statements" | Functionally Verified (compliant) |
| **W5 matrix** legend | Five states matching S4 verbatim | Functionally Verified (compliant) |
| **W6 matrix A** legend | "Tested end-to-end with live evidence (screenshot + log)" | Functionally Verified (compliant) |
| **W6 matrix B, W7, W8, W9** | "Functionally Verified" with no local evidence, or evidence owned by another workstream | Observed at best; indirect |

Consequence: the word "Verified" is not comparable across the corpus. A reader who totals the column labelled *Verified* across all nine registers (107) is adding 17 W1 screen observations and 8 W7 cross-references to genuinely executed evidence. This audit's 63 is the comparable figure.

### 8.3 Structural defects

1. **ID collision (W6)** — the most serious artefact defect: `W6-PAY-01..20` means different things in two frozen files, so any Phase 3 traceability reference to a W6 ID is ambiguous.
2. **Missing IDs (W3, W4)** — 47 rows have no identifier; this audit assigns `FRV-W3-*` and `FRV-W4-*`.
3. **Dual-status rows (W1)** — `W1-F11-005` (Verified/Restricted) and `W1-F12-002` (Verified/Documented) breach S4's single-class rule.
4. **Non-feature rows** — 4 rows are classified as features (W4-#22, W4-#23, W5-BNK-18, W2-EDU-001); three of them inflate the "verified" count.
5. **Duplicated section numbering** — W4 has two "Audit Point 9" and a nested "Audit Point 12"; W5 has two "## 8".
6. **Timestamp mismatch** — W4 CR cites regression timestamp `20261128_1012`; the log header reads `20261129_104112`.
7. **Freeze contradictions** — W6 matrix A header says "Frozen: Pending completion"; W5 is frozen with checklist item 2 "Pending"; W5 §9 claims the GAP-W5-05 fix is "Fixed" while the same register lists GAP-W5-05 as open and never live-tested.
8. **Process-state conflict** — W1 records `Maintain Payroll = No`; W6 register B states it was enabled and saved. The current company state cannot be established from documents alone.

---

## 9. Coverage Summary and Rebased Percentages

### 9.1 Any future percentage must use this base

| Basis | Count | Note |
|:--|--:|:--|
| Claimed (S1, S3) | 138 | unsupported |
| Table ranges (S3) | 148 | internally consistent, composed top-down |
| Registered capabilities (this audit) | 179 | **recommended primary base** |
| Unregistered Phase-1 capabilities | 40 | requirements backlog |
| **Total parity universe** | **219** | recommended planning base |

### 9.2 Rebased coverage

| Measure | On 138 (as published) | On 179 (registered) | On 219 (full surface) |
|:--|--:|--:|--:|
| Verified + Verified-indirect | 58 (42.0%) | 72 (40.2%) | 72 (32.9%) |
| Observed-tier | 24 (17.4%) | 43 (24.0%) | 43 (19.6%) |
| Documented | 50 (36.2%) | 41 (22.9%) | 41 (18.7%) |
| Restricted | 6 (4.4%) | 9 (5.0%) | 9 (4.1%) |
| Unsupported claims | 0 | 8 (4.5%) | 8 (3.7%) |
| Non-feature rows | 0 | 4 (2.2%) | 4 (1.8%) |
| Unresolved conflict | 0 | 2 (1.1%) | 2 (0.9%) |
| No research at all | 0 | 0 | 40 (18.3%) |

**Interpretation for Phase 3 planning.** Roughly **a third** of the parity surface has no empirical backing and **two fifths** is verified at some level. The vertical distribution matters more than the total: W2 and W3 (accounting core and inventory) are genuinely solid — 41 of 49 rows verified end-to-end with numerical reconciliation. W6 (payroll) and W8 (interop) are almost entirely documentary — 1 of 28 and 0 of 10. W7 (reporting) has no local evidence at all.

### 9.3 Domain readiness for Phase 3 build

| Domain | Readiness | Basis |
|:--|:--|:--|
| Double-entry engine, vouchers, masters | **High** | 18 of 25 verified with BS/P&L/TB reconciliation (W2) |
| Inventory, valuation, orders, manufacturing | **High** | 23 of 24 verified, including 14-method valuation proof (W3) |
| GST computation (CGST/SGST/IGST, RCM, exports, SEZ) | **Medium-High** | 12 of 23 verified; return-level mappings predate Regular-scheme data (UC-13) |
| Banking and BRS | **Medium** | 5 of 10 "verified" rows unsupported; auto-reconciliation entirely documentary |
| Payroll and statutory | **Low-Medium** | 1 of 28 verified; rates documented only; GAP-W6-02 open |
| Reporting and keyboard | **Low** | No local evidence; 3 direct and 8 indirect verifications |
| Interop (XML, ODBC, import/export) | **Low** | 9 of 10 documentary; no socket, DSN or payload artifact |
| Data management and printing | **None** | 40 unregistered capabilities (§6) |

---

## 10. Re-verification Backlog (before Phase 3 build)

Ordered by decision impact. **All Tally-dependent items are explicitly deferred and unauthorised under this audit.** Each is scoped so a single supervised session closes it.

| ID | Action | Closes | Requires |
|:--|:--|:--|:--|
| FRV-REV-01 | Re-run the 6 regression checkpoints with **numerical assertions** (assert TB total, GSTR-1 Table 4 sum, 26Q included count) instead of screenshot capture | UC-14 | Tally + harness |
| FRV-REV-02 | Regenerate GSTR-1 and GSTR-3B **after** the 1-Jul-2026 Regular-scheme vouchers and re-capture table mappings | UC-13, F-08 | Tally |
| FRV-REV-03 | Manual BRS: reconcile, save-and-exit, restart Tally, confirm persistence | UC-01 | Tally |
| FRV-REV-04 | Opening BRS: enter one pre-books unpresented cheque and reconcile it | UC-02 | Tally |
| FRV-REV-05 | Generate one cheque deposit slip and one cash deposit slip to PDF | UC-03, UC-04 | Tally + export path |
| FRV-REV-06 | Post-dated cheque: create, view in Post-dated Summary, confirm no ledger impact | UC-05 | Tally |
| FRV-REV-07 | TallyVault: set a password on a disposable company, confirm encryption and loss of access | UC-08 | Tally (disposable copy) |
| FRV-REV-08 | Export one GSTR JSON, one Excel and one PDF to disk; record file digests | UC-07 | Tally + Alt+E |
| FRV-REV-09 | Payroll: configure salary structure, run Auto Fill on a licensed date, assert PF/ESI/PT amounts | FRV-W6-21/22, GAP-W6-02 | Tally |
| FRV-REV-10 | Resolve the payroll F11 state conflict and record the persisted value | FRV-W6-01, CF | Tally |
| FRV-REV-11 | Draw a single line through the two W6 registers: ratify the 28-capability merge in §5.5 or supply a corrected single register | F-04 | document only |
| FRV-REV-12 | Research the 40 Part-B capabilities; at minimum interest calculation, cash flow, funds flow, backup/restore/split, print templates | §6 | documentation + Tally |
| FRV-REV-13 | Republish the consolidated coverage table from this registry; retire 138 and 148 | F-01, F-03 | document only |
| FRV-REV-14 | Repoint S1 to `W3-completion-report.md` (or restore `W3-summary.md`); add `CHECKPOINT.md` with reconciled totals | F-12 | document only |

---

## 11. Phase 3 Consumption Notes

1. **Stack unchanged.** The approved stack in S1 §1.2 (C#/.NET 10, ASP.NET Core, WPF + WebView2, React + TypeScript, React Native/Expo, SQLite, PostgreSQL, modular monolith) was treated as a fixed input. This audit proposes no change to it, and none of its findings bear on stack selection.
2. **Use this registry as the Phase 3 traceability root.** Phase 3 requirement IDs should reference `FRV-*`; legacy `Wx-*` IDs stay in the Source column for audit-trail mapping.
3. **Do not build from `DC` rows as if they were verified.** 41 capabilities rest on documentation only. Sequencing should lead with `VF` domains (W2/W3) and place `DC`-heavy domains (W6/W7/W8) behind explicit specification review.
4. **Treat Part B as scope, not backlog trivia.** 40 capabilities — including two primary financial statements and every data-management function — currently have no requirement statement anywhere in the corpus.
5. **The three architecture discoveries in S1 §4 remain sound** and are supported by `VF` evidence: the `IsDeemedPositive` sign convention (FRV-W2-19, FRV-W8-04), BRS value-date independence from the general ledger (FRV-W5-09 arithmetic), and date-effective GST registration history (FRV-W4-06 — the single strongest statutory finding in the corpus).
6. **One statutory finding needs independent legal review before it is coded:** the 206C(1H) omission and Income-tax Act 2025 transition (FRV-W9-02) is documented from secondary reasoning, with no rate table, gazette citation or effective-date matrix in the corpus.

---

## 12. Appendix — Frozen Source Map

| Frozen document | Register used | Rows | Legacy IDs | Audit treatment |
|:--|:--|--:|:--|:--|
| `W1/W1-feature-parity-matrix.md` | primary | 21 | `W1-GW/CMP/SEC/F11/F12/ONL-nnn` | definition drift (F-05) |
| `W2/W2-feature-parity-matrix.md` | primary | 25 | `W2-COA/GRP/LDG/VCH/MEM/VTM/BIL/OPT/PDT/LIF/VAL/FIN/CST/BGT/CUR/EDU-nnn` | clean |
| `W3/W3-feature-parity-matrix.md` | primary | 24 | none (ordinals) | IDs assigned here |
| `W4/W4-feature-parity-matrix.md` | primary | 23 | none (ordinals) | IDs assigned here; 2 rows excluded as non-features |
| `W5/W5-feature-parity-matrix.md` | primary | 18 | `W5-BNK-nn` | 5 rows downgraded |
| `W6/W6-feature-parity-matrix.md` | primary | 24 | `W6-PAY-01..24` | merged with next row |
| `W6/W6-completion-report.md` §4 | secondary | 20 | `W6-PAY-01..20` (**colliding**) | merged to 28 canonical |
| `W7/W7-completion-report.md` §5 | sole | 20 | `W7-REP-nn` | cross-referenced rows reduced to indirect |
| `W8/W8-completion-report.md` §5 | sole | 10 | `W8-INT-nn` | 1 downgraded |
| `W9/W9-completion-report.md` §5 | sole | 10 | `W9-GAP-nn` | 1 downgraded |
| `PHASE2-CONSOLIDATED-RESEARCH-REPORT.md` §3 | summary | 9 ranges | `Wx-01 to Wx-nn` | superseded — see §3 |
| `PROJECT-HANDOVER.md` §3 | summary | — | — | superseded — see §3 |

### 12.1 Audit trail

- Documents read in full: 20 (S1–S6, W1 matrix and findings, W2 matrix and completion, W3 matrix and completion, W4 matrix, completion and pending-validation, W5 matrix, completion and pending-validation, W6 matrix and completion, W7, W8, W9 reports, RESEARCH-PROTOCOL).
- Filesystem checks: screenshot counts per workstream, presence of 12 referenced artifacts, directory inventory for W4/W5/W7/W8/W9, backup file sizes.
- Log inspected: `W4_regression_suite_results.log` — 186 lines, header `20261129_104112`, 6 PASS entries, JSON summary block with `ExitCode: 0`.
- Frozen documents modified: **none**.
- Tally processes started: **none**. Desktop automation run: **none**. Application code written: **none**.

### 12.2 Change-control statement

This document is a new Phase 3 artifact. It supersedes no frozen document and amends none. Where it contradicts a frozen document, the frozen document remains authoritative for what was *claimed*; this registry is authoritative for what is *supported*.
