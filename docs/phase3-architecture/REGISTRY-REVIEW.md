# Finvia Phase 3 — Independent Feature Registry Review

**Document under review**: `docs/phase3-architecture/FEATURE-REGISTRY.md` (`FINVIA-PHASE3-FEATURE-REGISTRY-v1.0`, 29 Nov 2026)
**Review date**: 29 November 2026
**Role**: Independent requirements reviewer (no authorial participation in W1–W9; no participation in the registry audit)
**Constraints honoured**: No TallyPrime launch; no desktop automation; no OCR; no image-content re-verification; no application code; no change to the approved technology stack; no modification of any frozen document, including the registry under review.
**Status**: Review deliverable only. This file is new; nothing existing was altered.

---

## 1. Method and evidence base

The review re-read `FEATURE-REGISTRY.md` in full (all 9 workstream registers, §3–§12) and cross-checked its claims against the frozen research corpus on disk:

| Check performed | Result |
|---|---|
| Disk inventory of `W3_38_01`–`W3_38_14` valuation-method artifacts | All 14 PNGs present (27 Nov 2026), plus `W3_38a_val_methods_list` |
| Disk inventory of W5 BRS artifacts | `W5_W5_10_brs_summary_reconciled_20261128_105152_627` present; `W5_W5_live_finvia_bank_brs_20261129` present twice (10:49 and 11:22 sessions) |
| Read both W6 registers in full | `W6-feature-parity-matrix.md` (register A, header "Frozen: Pending completion", W6-PAY-01..24) and `W6-completion-report.md` §4 (register B, "FROZEN", W6-PAY-01..20) |
| W1 findings for payroll toggle | `Maintain Payroll: No`; `Enable Payroll Statutory: No` (greyed out, disabled until `Maintain Payroll = Yes`) |
| Missing-artifact checks | `W3/W3-summary.md`: absent; `CHECKPOINT.md`: absent; W7/W8/W9 screenshot directories: empty |

Image contents were not OCR'd or re-read; ratings below rest on the frozen documents' own claims plus on-disk artifact existence, consistent with the registry's stated audit limits.

---

## 2. Summary of review findings

| # | Focus area | Registry position | Review verdict |
|---|---|---|---|
| R1 | FRV-W3-17: 14 valuation methods numerically verified | `VF`, evidence `W3_38_01`–`W3_38_14`, "All 14 reconciled to manual math" | **Confirmed as recorded** — all 14 artifacts exist on disk; no contradicting artifact found. Math itself not re-asserted by this review (image content). |
| R2 | FRV-W5-09: BRS arithmetic | `VF`; "₹1,000 books; ₹11,000 withdrawals; ₹12,000 deposits — arithmetic reconciles" | **Partially supported / unresolved** — arithmetic captured as reconciled on 28 Nov, but the same live-session artifact cited (29 Nov) is described elsewhere in the registry (UC-01/F-07) as reverted with 5 unreconciled items. Durability not established. |
| R3 | FRV-W6-01/02: payroll F11 enablement | `CF` (conflict): W1 records `Maintain Payroll = No`; register B claims "enabled and saved" | **CF stands** — documents do not establish chronology. A chronological reading (payroll enabled after the W1 baseline) is plausible but not evidenced; reclassification is not justified by the record. |
| R4 | W7: drill-down verification | 3 `VF` + 8 `VF~` + 9 `DC`; subtotal claims 11 "verified-equivalent" | **Overstated** — W7 has zero local screenshots, no matrix, no research plan; 8 of the 11 verified-tier rows are cross-workstream references, not W7 drill-down execution. |
| R5 | Duplicates and non-feature entries | 3 `NA` rows (W4-#22, W4-#23, W5-BNK-18); W2-EDU-001 as `RS`; W6 registers A+B merged 44→28 | **Partially managed** — true duplicates flagged as `NA`; W6 ID collision (`W6-PAY-01..20` means different things in A vs B) unresolved; one constraint row (`W2-EDU-001`) carried as a capability-tier row. |
| R6 | Missing requirements & dependencies | §6 Part B: 40 unregistered capabilities (FRV-U-01..U-40); open gaps GAP-W6-01/GAP-W6-02 | **Real** — payroll dependency chain is broken at its first link (F11 enablement `CF` → salary structure never assigned `DC` → statutory computation unvalidated `GAP-W6-02`). 40 capabilities have zero research evidence. |

---

## 3. Finding R1 — FRV-W3-17: all 14 valuation methods

**Registry position.** FRV-W3-17 "Stock valuation methods (14 methods)", source W3-#17, recommended `V`, audited `VF`, evidence `W3_38_01`–`W3_38_14`, note "All 14 reconciled to manual math". W3 subtotal: 23 `VF` + 1 `RS` = 24. The registry's audit note (§5.2) calls W3 "the only register whose valuation claims are backed by 14 independent method comparisons".

**Evidence check.** All 14 named artifacts exist on disk under `docs/phase2-research/W3/screenshots/`:
`W3_W3_38_01_at_zero_cost` … `W3_W3_38_14_std_price` (27 Nov 2026), plus the methods list `W3_W3_38a_val_methods_list`. No artifact in the corpus contradicts FRV-W3-17.

**Verdict.** Confirmed as recorded: the registry's claim that all 14 valuation methods were evidenced is supported by on-disk artifacts, and no frozen document contradicts it. Caveat: this review did not OCR or re-compute the screenshots, so "reconciled to manual math" remains a frozen-document claim supported by artifact existence, not an independently re-verified numerical result. No change to the registry rating is required on this item.

---

## 4. Finding R2 — FRV-W5-09: unresolved BRS arithmetic

**Registry position.** FRV-W5-09 "BRS summary with reconciliation arithmetic", source W5-BNK-09, recommended `V`, audited `VF`, evidence `W5_W5_10_brs_summary_reconciled` and `W5_W5_live_finvia_bank_brs_20261129`; note "₹1,000 books; ₹11,000 withdrawals; ₹12,000 deposits — arithmetic reconciles". W5 subtotal counts 6 `VF`, which includes W5-09.

**Evidence check.** `W5_W5_10_brs_summary_reconciled_20261128_105152_627` exists (28 Nov captured state). `W5_W5_live_finvia_bank_brs_20261129` exists twice (29 Nov, 10:49 and 11:22 — two live sessions).

**Tension in the record.** Registry §7 (UC-01 / F-07) describes the same 29-Nov live-session artifact line as showing "reconciliation reverted and 5 items unreconciled", and rates the persistence claim (FRV-W5-10) `DG` on that basis. FRV-W5-09 cites that same live artifact while claiming the arithmetic reconciles and rating itself `VF`. The registry does not state which session state is authoritative, so:

- The 28-Nov captured state supports "arithmetic reconciles" (point-in-time).
- The 29-Nov live session, per the registry's own UC-01, shows the reconciliation unreconciled/reverted.

**Verdict.** The BRS arithmetic is verified for one captured state only; its durability across the live session is unresolved. FRV-W5-09's `VF` is therefore partially supported at best. This review does not re-rate the row (no Tally operation permitted), but flags that Phase 3 should not treat BRS arithmetic as a verified invariant. Re-verification action FRV-REV-03 (reconcile, save-and-exit, restart Tally, confirm persistence) directly addresses this.

---

## 5. Finding R3 — FRV-W6-01/02: chronological change or contradictory state?

**Registry position.** FRV-W6-01 "Enable Payroll in F11" (A01 / B01, rec `V / V`, audited `CF`): register A cites `W6_01_f11_features_before`; register B claims "enabled and saved"; W1 findings record `Maintain Payroll = No`. FRV-W6-02 "Enable Payroll Statutory in F11" (B02 only, rec `V`, audited `CF`): no screenshot cited; W1 shows the statutory toggle greyed out behind its parent. §8.3 item 8 records the same process-state conflict.

**Register A vs B discrepancy (material to R3).** Register A's W6-PAY-01 is "Enable Payroll in F11"; register A has no "Enable Payroll Statutory" row (its W6-PAY-02 is "Payroll menu structure"). Register B's W6-PAY-01 is "Enable Payroll" and W6-PAY-02 is "Enable Payroll Statutory", both "Functionally Verified". So `W6-PAY-01..20` collides across registers — the same ID denotes different capabilities from row 2 onward (§8.3 item 1, F-04). The registry's merge rule R5 produced 28 canonical capabilities but did not remove the ID ambiguity.

**Chronological reading.** W1's observation (`Maintain Payroll = No`, statutory greyed out) and register B's claim (both toggles enabled and saved) are not timestamped against each other. If payroll was enabled after the W1 baseline, the two states are a chronological configuration change, not a contradiction. The record does not establish order either way, so:

- Reclassifying FRV-W6-01/02 from `CF` to "chronological change" is **not justified by the evidence**.
- Keeping them `CF` is correct, but the review notes the conflict is specifically about *persistence/order of enablement*, not about whether Tally can support payroll.

**Dependency chain impact.** Payroll enablement (W6-01/02, `CF`) is the first link in the payroll dependency chain: F11 enablement → salary structure assignment (FRV-W6-09 `DC`, GAP-W6-01: assignment never configured) → Auto Fill → PF/ESI/PT computation (GAP-W6-02: statutory amounts never computed). With the first link unresolved and the second never executed, payroll statutory computation rests entirely on documentation (EPF 12%/3.67%/8.33%, ESI 0.75%/3.25%, PT slabs cited from statute in register B §2.1). FRV-REV-09 and FRV-REV-10 are the applicable re-verification actions; both require Tally and are explicitly deferred under audit constraints.

---

## 6. Finding R4 — W7: report observation vs actual drill-down verification

**Registry position.** W7 register: 20 capabilities; 3 `VF` + 8 `VF~` + 9 `DC`; subtotal claims 11 verified-equivalent rows. W7-REP-01..20 are the source; W7 is marked as sole-source register with no matrix file and no screenshots directory (§5.6, §12.1).

**Evidence check.** Genuinely executed W7-local verification: FRV-W7-06 Day Book (exercised, `VF`), FRV-W7-17 Go To Alt+G (Alt+G proven; Ctrl+G never exercised — half-supported, `VF`), FRV-W7-18 shortcut engine (VF via W1 automation baseline). Everything else:

| Row | Claimed tier | What the evidence actually shows | Issue |
|---|---|---|---|
| FRV-W7-01 Gateway navigation | `VF~` | "verified across W1–W5"; no W7-local evidence | Borrowed observation |
| FRV-W7-02 BS drill-down hierarchy | `VF~` | Cites REG-06 `W4_64_final_reconciliation` — a static BS screenshot | Not multi-level drilling |
| FRV-W7-03 P&L drill-down | `VF~` | Same limitation; W3/W4 evidence | Not W7 drill-down |
| FRV-W7-04 Stock Summary drill-down | `VF~` | Cites "W2 inventory inspection" | **Citation error** — inventory was W3 |
| FRV-W7-07 Cash/Bank Book | `VF~` | Cites "W5 bank reconciliation suite"; no cash-book capture in W7 | Borrowed, wrong domain |
| FRV-W7-08 Ledger monthly summary | `VF~` | Cites W3/W4 GL reconciliation | Not W7-local |
| FRV-W7-17 Go To / Switch To | `VF` | Alt+G proven (`W4_08b_open_gstr1_goto`); Ctrl+G never exercised | Half-supported |
| FRV-W7-19 Inline master creation | `VF~` | Alteration proven in W2; Alt+C on-the-fly creation not specifically evidenced | Half-supported |
| W7-05, W7-11…W7-16, W7-20 | `DC` | TallyHelp only; never opened in W7 | Documentation, not verification |

**Verdict.** W7's "Functionally Verified" count is dominated by report observation in other workstreams, not W7 drill-down execution. Drill-down claims for Balance Sheet and P&L rest on static statement screenshots (FRV-W7-02/03), not on demonstrated multi-level navigation. One citation (W7-04) misattributes the source workstream (W2 vs W3). W7's verified-equivalent subtotal of 11 overstates W7-local verification; the honest W7-local figure is 3 `VF` (one of them half-supported). Phase 3 should treat W7 reporting capabilities as unverified until W7-local execution evidence exists.




---

## 7. Finding R5 — Duplicate capabilities and non-feature entries

### 7.1 Non-feature rows carried as features
Three rows are explicitly classified `NA` (not a Tally capability) in the registry:
- FRV-W4-22 "Double-entry GL reconciliation as a control" — duplicate of FRV-W2-21 (F-10).
- FRV-W4-23 "Automated regression suite execution" — test process, not a Tally capability (F-09/F-10).
- FRV-W5-18 "BankingMenu screen classifier (automation)" — automation-engine defect; GAP-W5-05 still open and its claimed fix never live-tested (F-10).

Registry §8.3 item 4 states four rows were classified as features in the source corpus (W4-#22, W4-#23, W5-BNK-18, W2-EDU-001) and that three of them inflated the "verified" count there. In this registry W2-EDU-001 (EDU date restriction/Alt+P block) is carried as `RS` rather than `NA`: a constraint entry, not a capability. That is internally consistent here (§4.2 `RS` = Restricted), but the §8.3 framing (counting it among non-feature rows) differs slightly from the Part A table (counting it under `RS`). Minor; worth aligning if the registry is revised.

### 7.2 Duplicates
- **W6 registers A and B**: 44 rows merged to 28 capabilities under R5, both legacy IDs retained in Source. The merge is recorded, but the underlying ID collision (`W6-PAY-01..20` denotes different capabilities in A vs B from row 2 onward) remains unresolved (F-04; §8.3 item 1). Any Phase 3 traceability reference to a legacy W6 ID is ambiguous.
- **Exact duplicate**: FRV-W4-22 duplicates FRV-W2-21 (flagged `NA`, F-10).
- **Near-duplicates / overlap**: FRV-W2-16 (bill-wise settlement/outstandings) vs FRV-W7-09 (outstandings and ageing — note says bill outstandings verified in FRV-W2-16; ageing slabs untested). FRV-W1-01/02/03 (Gateway navigation) vs FRV-W7-01 (same capability, cross-workstream). These are overlaps, not duplicates requiring de-duplication, but they explain double-counting risks if capability totals are summed across registers without de-duplication.


---

## 8. Finding R6 — Missing requirements and architectural dependencies

### 8.1 Missing requirements (Part B, §6)
40 Phase-1 capabilities have no row in any workstream register (FRV-U-01..FRV-U-40), `Status = MI`, zero research evidence. Categories observed in §6:
- Company/data management (8): multi-company operation, interest calculation, live Edit Log/audit trail, backup, restore, split company, repair/rewrite, TDL customisation.
- Inventory/orders (2): pre-closure of orders, order outstandings report family.
- GST/IMS (11): online HSN/SAC validation, party fetch by GSTIN/UIN, GSTR-2A reconciliation, GSTR-4/CMP-08 composition returns, IMS Books View report, GST portal session management, global/per-return effective-date updates, tobacco MRP tax-inclusive, e-Way Bill bulk generation, GSTR annual computation, HSN/SAC Summary.
- TDS/TCS and payroll-related items (remainder of the 40; §6.4 onward).

Each MI capability is a Phase 3 requirement with no evidence base; building from assumption carries the "Impact if built from assumption" notes recorded in §6 (e.g., interest accrual engine, backup/restore UX, order-lifecycle state machine).

### 8.2 Architectural dependencies exposed by the review
1. **Payroll enablement chain (broken at link 1)**: FRV-W6-01/02 `CF` → FRV-W6-09 salary structure assignment `DC` / GAP-W6-01 never configured → FRV-W6-12 Auto Fill computed values unverified (GAP-W6-02) → FRV-W6-21/22 PF/ESI computation documented only, never computed with actual amounts. Phase 3 cannot build payroll on this evidence base without closing FRV-REV-09/FRV-REV-10.
2. **BRS value-date independence from GL** (FRV-W5-09): cited in S1 §4 as one of three sound architecture discoveries, but persistence unresolved (UC-01/F-07, see R2). Not safe to treat as invariant until FRV-REV-03.
3. **`IsDeemedPositive` sign convention** (FRV-W2-19, FRV-W8-04): sound and `VF`-backed; architecturally important for voucher import XML (W8-04). Safe dependency.
4. **Date-effective GST registration history** (FRV-W4-06): sound, strongest statutory finding. Related missing requirement: FRV-U-17 global/per-return GST effective-date updates (not researched).
5. **Interop contract without payload**: W8 XML/ODBC schemas documented (`DC`), `ISDEEDEDPOSITIVE` sign convention included, but no socket opened, no DSN installed, no import/export file produced (GAP-W8-01/GAP-W8-02; FRV-W8-10 downgraded `DG`, UC-07).
6. **Statutory rate tables missing**: FRV-W9-02 (206C(1H) omission / Income-tax Act 2025 dual mapping) documented from secondary reasoning with no rate table, gazette citation, or effective-date matrix — flagged in registry §11 item 6 as needing independent legal review before coding.


---

## 9. Register-level observations (context for the review)

- **138 / 148 are not feature counts.** §3 ladder: asserted master total 138 (unsupported, no enumeration); consolidated range column 148 (arithmetically correct for wrong inputs); register rows 195 (W6 double-counted); W6 counted once 175; de-duplicated 179 (registry Part A). Plus 40 unregistered = 219 total parity universe. §3.6: replacement basis is 179 + 40 = 219; neither 138 nor 148 is repairable as a feature count.
- **Definition drift.** Four definitions of "Verified" are in use (§8.2); W1's `Verified` = screenshot observation (Observed tier under S4); W7's eight `VF` rows are cross-workstream references. The registry's audited verified-equivalent total is 72/179 (40.2%), not the 107 a naive column-total would yield.
- **Missing artifacts**: `W3/W3-summary.md` (cited by S1 §2) and `CHECKPOINT.md` (mandated by RESEARCH-PROTOCOL) are absent on disk (F-12/UC-16). W3 and W4 have no legacy IDs (47 ordinal-only rows). W7/W8/W9 have no matrices and no screenshots.
- **Freeze/process contradictions**: W6 matrix A header "Frozen: Pending completion" vs register B "FROZEN"; W5 checklist item 2 "Pending"; W5 §9 claims GAP-W5-05 "Fixed" while its register lists it open and never live-tested (UC-16 area, §8.3 item 7).
- **Overstated claims log**: §7 UC-01..UC-16 (including UC-15 "100% Backed by Evidence or Specs", false as stated) remain open against the registry.

---

## 10. Review verdict table

| Focus | Registry claim | Evidence result | Action for Phase 3 |
|---|---|---|---|
| FRV-W3-17 | 14 valuation methods numerically verified (`VF`) | All 14 artifacts on disk; no contradiction | Accept as recorded; do not re-assert the math without OCR/image review |
| FRV-W5-09 | BRS arithmetic reconciles (`VF`) | Reconciled on 28-Nov capture; 29-Nov live session shows reversion (UC-01/F-07) | Treat as point-in-time only; run FRV-REV-03 before relying on BRS persistence |
| FRV-W6-01/02 | Payroll F11 enablement (`CF`) | W1: No / greyed out; register B: enabled+saved; order not established | Keep `CF`; chronological reading not evidenced; FRV-REV-10 |
| W7 | 11 verified-equivalent reporting capabilities | 3 genuine W7-local `VF`; 8 borrowed `VF~`; 9 `DC` from TallyHelp | Rebase W7 planning on 3 `VF`; drill-down not verified |
| Duplicates | W6 A+B merged 44→28; 3 `NA` rows flagged | ID collision `W6-PAY-01..20` unresolved; W4-22 exact duplicate of W2-21 | Retire ambiguous legacy W6 IDs in Phase 3 traceability; use FRV IDs |
| Missing | 40 unregistered capabilities (FRV-U-01..U-40) | Zero research evidence; documented impacts in §6 | Treat as new requirements backlog, not as verified scope |
| Dependencies | Payroll chain; BRS; sign convention; date-effective GST | Chain broken at F11 enablement (`CF`) and salary structure (never assigned) | Sequence build: unblock payroll enablement → salary structure → statutory computation last |

---

## 11. Conclusion

The registry is internally diligent and its re-classification against the S4 protocol is largely sound, but six areas require Phase 3 attention before any build dependency is placed on the research record:

1. **FRV-W3-17 is confirmed** — all 14 valuation-method artifacts exist; accept the rating with the image-content caveat.
2. **FRV-W5-09 BRS arithmetic is not durable** — verified in one captured state, contradicted-in-persistence by the same live-session artifact the registry cites elsewhere as reverted (UC-01/F-07).
3. **FRV-W6-01/02 must stay `CF`** — no evidence supports a chronological-change re-reading; payroll enablement order is unknown.
4. **W7 drill-down verification does not exist as claimed** — 8 of 11 verified-tier rows are cross-workstream observations; rebase W7 scope accordingly.
5. **Duplicates/non-features are partly managed** — `NA` rows correctly excluded here, but the W6 legacy-ID collision survives the merge and must not be used for Phase 3 traceability.
6. **40 missing capabilities and a broken payroll dependency chain** — FRV-U-01..U-40 have zero evidence; payroll statutory computation is documented-only with two preconditions unmet (`CF` enablement, unassigned salary structure).

All re-verification actions (FRV-REV-01..FRV-REV-14 in the registry §10) remain the correct remediation path; none require changes to this review, to the registry, to frozen documents, to the technology stack, or to Tally operation. This review modifies no existing document.
