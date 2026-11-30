# Finvia — Phase 3.2: Statutory, Banking and Payroll Engine Design

**Document ID**: `FINVIA-PHASE3.2-STATUTORY-v1.0`
**Date**: 29 November 2026
**Status**: **DRAFT for owner and legal review.** Phase 3 (architecture and design) artifact — no application code.
**Inputs**: `01-REQUIREMENTS-BASELINE.md` v1.1 (`REQ-TAX-*`, `REQ-BNK-*`, `REQ-PAY-*`), `02-SYSTEM-ARCHITECTURE.md`, `04-CORE-ENGINE-DESIGN.md`.
**Companion gate**: `IG-05` / `VAL-17` — statutory legal review. This document designs the *machinery*; it does not certify the *law*.

---

## 0. Evidence Discipline and Parameter Governance

### 0.1 The failure mode this document must not repeat

The research corpus records statutory rates — EPF contributions, ESI percentages, professional-tax slabs, TDS thresholds — that were **never used in a computation**. `GAP-W6-02` records that no statutory amount was ever calculated; `GAP-W4-03` records that TDS rate and threshold logic was never tested. A design document that restates those numbers as accepted values would convert an unverified claim into an implementation constant. That is precisely what `NFR-LEG-01` exists to prevent.

### 0.2 Six rules governing every statutory number

| Rule | Statement |
|:--|:--|
| **SR-1** | No statutory rate, threshold, slab or section reference appears as a code constant. All are **effective-dated parameters** held as data. |
| **SR-2** | A parameter may exist as a **draft** without a citation, but it cannot be **activated** for a production company until it carries a primary-source citation (Act, Rule, Notification, Scheme, portal schema) and an effective-date range. |
| **SR-3** | Resolution is by **transaction date**, never by "the current setting". A backdated voucher resolves the parameters in force on its date. |
| **SR-4** | A parameter change **never recalculates a posted transaction**. Corrections are new vouchers; historic returns keep the parameters they used. |
| **SR-5** | Every determination **records the parameter version** it used, so any figure can be reproduced years later. |
| **SR-6** | A value recorded only in the research corpus is an **unverified parameter**: usable in a test fixture, never activatable in production until cited. |

### 0.3 Parameter record

| Field | Purpose |
|:--|:--|
| `code` | Stable identifier, e.g. `GST.RATE.STANDARD`, `TDS.194C.RATE.INDIVIDUAL` |
| `value` / `unit` | Number and its unit (percent, amount, slab-set) |
| `effective_from` / `effective_to` | Date range; resolution selects the covering range |
| `jurisdiction` | `IN`, a state code, or a state-specific scope |
| `source` | Citation string plus a reference to the cited document |
| `status` | `draft` \| `cited` \| `retired` |
| `verified_by` / `verified_on` | Who accepted the citation, and when |

**Numeric examples in this document.** Every figure in a worked example is an **illustrative parameter** chosen to demonstrate arithmetic. None is an assertion of law by this document. §6 records the provenance of each: `research-recorded` (present in the corpus, never computed) or `assumed` (invented solely for the example). §7 lists what must be professionally confirmed before activation.

### 0.4 What the research actually established

| Engine | Verified behaviour | Everything else |
|:--|:--|:--|
| **GST** | Intrastate CGST+SGST on ₹1 300 → ₹117 + ₹117 → ₹1 534; automatic computation without manual tax entry; IGST on a distinct person; export under LUT at zero rate; SEZ with IGST; date-effective registration history; multi-registration | Regular-scheme return table mappings (`UC-13`: evidence predates the vouchers); composition returns; IMS portal sync; ITC utilisation order; deemed supply |
| **TDS/TCS** | Form 26Q and 27EQ structures observed; deductee categorisation 32/40 observed | Rate and threshold logic (`GAP-W4-03`); certificates; Form 27Q; e-filing |
| **Banking** | Bank ledger master; cheque book range; cheque register hierarchy; payment advice; BRS arithmetic in one captured state | BRS **persistence** (contradicted, `UC-01`); cheque printing (`UC-04`); deposit slips (`UC-03`); post-dated cheques (`UC-05`); opening BRS (`UC-02`); auto-matching (never executed) |
| **Payroll** | Employee master persistence only (`FRV-W6-06`) | Salary-structure assignment (`GAP-W6-01`); auto-fill values; every statutory computation (`GAP-W6-02`) |

The engines below are designed from first principles and primary sources, **not** by reproducing observed Tally arithmetic — except where the table above records genuine verification, in which case that arithmetic is preserved exactly.

---

## 1. Common Statutory Infrastructure

### 1.1 Determination pipeline

Every statutory engine follows one shape, so audit and reproducibility are uniform.

```
input: transaction (document date, party, items, amounts)
  1. resolve jurisdiction   (company registration state, party state, supply type)
  2. resolve parameters     (effective-dated, by document date — SR-3)
  3. classify               (section / schedule / slab / nature of supply)
  4. compute                (formula, per line, rounded once — doc 04 §2.2)
  5. record determination   (parameters used, version, rule trace)
  6. emit posting lines     (ledger, amount, side)
```

Step 5 is mandatory. A determination without a recorded parameter version is rejected, because it cannot be reproduced.

### 1.2 Boundaries

| Concern | Owner |
|:--|:--|
| Taxable value, discounts, amount rounding | `ACC` (doc 04 §2, §3) |
| Which tax applies, at what rate, against what threshold | `TAX` (this document) |
| Posting the resulting ledger lines | `ACC` |
| Which parameter version was used | `TAX`, recorded and reproducible |

`TAX` never writes a ledger balance; it returns determinations through `ITaxPolicy` (doc 02 §2.2).

### 1.3 Transaction boundaries

All statutory computation runs **inside** the posting transaction. No engine calls a portal, reads a remote service, or writes outside that transaction. External interactions — portal submission, e-invoice registration, e-way bill generation — are **outbox/worker** activities that never block posting and never alter a posted amount.

### 1.4 Rounding

| Rule | Application |
|:--|:--|
| R1 — round once at line | Tax per line, per component |
| R3 — per component, never on the total | CGST and SGST computed separately, then summed |
| R4 — residual to rounding line | Return-level totals that must equal a prescribed figure |
| Statutory rounding to whole rupees or nearest ten | A **parameter-driven rule** (`STAT.ROUNDING.TDS`), applied after computation and recorded |

A statutory rounding rule is itself a parameter: it changes by section and by year, and hard-coding "round to nearest ten" inside a tax engine is a defect.

---

## 2. GST Engine

### 2.1 Registration model

| Concept | Design |
|:--|:--|
| Registration | `(GSTIN, state, effective_from, effective_to, regime)`; regime ∈ {regular, composition, unregistered} |
| Multi-registration | A company may hold several; the applicable one resolves from place of supply, not from a global setting |
| Regime history | **Effective-dated records**, so a voucher dated inside the composition interval resolves composition treatment after the company moved to regular (`FRV-W4-06`, the strongest statutory finding in the corpus) |
| Party registration | Effective-dated on the party master; a party changing state creates a new record, never an overwrite |

```
resolve_registration(company, voucher_date, place_of_supply):
    candidates = registrations where effective_from <= voucher_date < effective_to
                               and state = place_of_supply.state
    exactly one  -> use it
    none         -> refuse   (GST_NOT_REGISTERED_IN_STATE)
    several      -> prefer the one whose regime applies to the supply type,
                    otherwise refuse
```

**Refusal, not inference.** Guessing a registration is how a return ends up filed in the wrong state.

### 2.2 Supply classification

```
if supply is export under LUT/bond            -> zero rated, table 6A, no IGST
else if supply to SEZ with payment            -> IGST, table 6B
else if supplier_state == place_of_supply.state -> CGST + SGST
else                                          -> IGST
```

Layered independently on top:

| Flag | Effect |
|:--|:--|
| Reverse charge | Recipient bears the liability; supplier posts no output tax |
| Deemed export | Per the notified scheme; flagged explicitly, never inferred from the party name |
| Exempt / nil-rated | No tax; still reported in its own table |
| Composition supplier | No tax on the invoice; liability computed at return level |

Sequence matters: the regime check precedes rate lookup, because a composition supplier's invoice carries no tax regardless of the item's rate.

### 2.3 Rate resolution

Resolution order, first match wins:

1. Item-level override whose effective range covers the voucher date
2. HSN/SAC rate for that date
3. Company default rate for the supply class (**`draft` until cited** — SR-2)

A rate found from a `draft` parameter is refused in a production company, and the refusal names the missing citation. This is the mechanism that stops an invented rate entering a filed return.

### 2.4 Computation

```
per line:
    taxable    = line value after discount          (doc 04 §3.3)
    for each component c in taxes_for(rate):
        tax(c) = round4(taxable × rate(c) ÷ 100)    (R1)
    line_total = taxable + Σ tax(c)

per document:
    doc_tax(c) = Σ line tax(c)                      (never re-rounded)
    doc_total  = Σ line_total  (+ rounding line if a prescribed total differs — R4)
```

### 2.5 Worked example — the one verified GST arithmetic

The research executed exactly this: ₹1 300.0000 at 18%, supplier and recipient in the same state.

| Component | Rate | Tax |
|:--|--:|--:|
| CGST | 9% | 117.0000 |
| SGST | 9% | 117.0000 |
| **Total tax** | 18% | **234.0000** |
| **Invoice total** | | **1 534.0000** |

Inter-state equivalent: IGST 234.0000, same total. The engine's only difference is the component split.

### 2.6 Worked example — mixed rates and sub-paisa lines

| Line | Taxable | Rate | Tax |
|:--|--:|--:|--:|
| 1 | 1 234.5600 | 18% | 222.2208 |
| 2 | 99.9900 | 5% | 4.9995 |
| 3 | 0.0100 | 28% | 0.0028 |
| **Document** | **1 334.5600** | — | **227.2231** |

Line 3 yields 0.0028 and that value posts. Suppressing sub-paisa lines would make the document total disagree with the sum of its return tables by exactly the suppressed amount. The engine keeps four decimals; presentation rounds.

### 2.7 Input tax credit

| Concern | Design |
|:--|:--|
| Eligibility | Per document and line, from the document's tax nature (RCM, blocked categories, exempt supply) |
| State | `pending` / `available` / `utilised` / `reversed`, driven by documents and IMS actions |
| Matching | 2B/2A compare the supplier's reported document against the purchase record on `(GSTIN, invoice no, date, taxable, tax)` with a tolerance parameter |
| IMS | Action state per document changes eligibility; a rejection reverses credit in the period of rejection |
| Utilisation | Set-off order is a **parameter sequence**, not a constant (Rule 88A governs; citation required — §7 L-03) |

```
credit_available(head)  = Σ eligible input tax − Σ reversed credit
net_payable(head)       = output_tax(head) − credit_utilised(head)
```

A credit can never be utilised twice: utilisation writes a record per document-head pair, and the sum for a document cannot exceed its available amount.

### 2.8 Reverse charge

| Line | Supplier | Recipient |
|:--|:--|:--|
| Purchase flagged RCM | no output tax | input credit + liability created |
| Liability | — | posts to the RCM liability ledger |

The engine records the **determination**, not only the amount, so the return reports self-assessed liability separately from regular liability.

**Assumption flagged.** The research proves a flag is honoured (`FRV-W4-08`) while recording that the category tested was *not* notified for RCM (`GAP-W4-01`). The engine therefore treats RCM as a flag applied by the user or by a cited rule, never as automatic category inference.

### 2.9 Exports, SEZ and composition

| Case | Rate | Return | Evidence |
|:--|:--|:--|:--|
| Export under LUT/bond | 0% | Table 6A | verified |
| Export with IGST paid | IGST | Table 6A with tax | not exercised |
| SEZ supply with IGST | IGST | Table 6B | verified |
| Composition | no tax on invoice | CMP-08 / GSTR-4 | registration verified; **returns never researched** |

Composition is the largest gap in this engine: the regime is proven, the return is not designed against any evidence (`REQ-TAX-025`, `RSR`).

### 2.10 Returns

| Return | Basis | Status |
|:--|:--|:--|
| GSTR-1 | outward supplies by table | designed from schema; mappings unverified (`IG-02`) |
| GSTR-3B | summary liability and ITC | designed from schema; same caveat |
| GSTR-4 / CMP-08 | composition | no research |
| GSTR-9 / annual | aggregation | no research |
| GSTR-2A / 2B | matching | on-screen behaviour observed only |

**A return is generated from the posted determination set**, never recomputed from vouchers at generation time. Two consequences: a return regenerates identically years later (SR-5), and a rate-parameter change cannot alter a filed return.

Return table mapping is **data** — one mapping record per table — so a correction is a versioned data change with its own audit, not a code release. Given `UC-13` (the research's mappings were captured before the vouchers they describe existed), every mapping ships **deactivated** until verified against a return generated from Regular-scheme data.

### 2.11 E-invoicing and e-way bills

| Concern | Design |
|:--|:--|
| Payload | Built from the posted voucher; never edited independently |
| Submission | Outbox worker; the voucher posts whether or not the portal is reachable |
| Response | IRN/QR/acknowledgement stored against the voucher; failure is a retryable job, not a posting failure |
| Bulk | Batch jobs with per-item results; partial success recorded per voucher |
| Exclusion | Per voucher; excluded vouchers produce no payload and record the exclusion |

Portal interaction sits outside the posting transaction and cannot change a posted amount: a network failure must never roll back a sale.

### 2.12 Acceptance criteria — GST

| ID | Criterion |
|:--|:--|
| `AC-GST-01` | ₹1 300.0000 at 18% intrastate produces CGST 117.0000 + SGST 117.0000, total 1 534.0000 |
| `AC-GST-02` | The same value interstate produces IGST 234.0000 and the same total |
| `AC-GST-03` | A voucher dated inside a composition interval resolves composition treatment after a move to regular |
| `AC-GST-04` | A rate resolved from a `draft` parameter is refused in production, naming the missing citation |
| `AC-GST-05` | A rate change alters no posted voucher's tax |
| `AC-GST-06` | A credit cannot be utilised beyond its available amount, across all periods |
| `AC-GST-07` | Regenerating a return produces identical output for the same determination set |
| `AC-GST-08` | A portal outage leaves the voucher posted and the submission queued, with no amount change |
| `AC-GST-09` | A sub-paisa tax line posts; document total equals the sum of lines exactly |

---

## 3. TDS and TCS Engine

### 3.1 Determination pipeline

```
party + nature of payment + amount + date
  1. classify nature          -> payment/collection category (parameterised taxonomy)
  2. resolve section          -> section effective on the transaction date (SR-3)
  3. resolve thresholds       -> single-transaction and cumulative, per deductee, per section
  4. resolve rate             -> by deductee type, with PAN-availability modifier
  5. apply certificate        -> lower/nil deduction certificate, if valid for this date
  6. compute                  -> base × rate, rounded per the statutory rounding parameter (SR-1)
  7. record determination     -> section, rate, threshold state, certificate ref, parameter version
```

Every step resolves a **parameter**, including the taxonomy itself. The engine contains no list of sections; a section is a data record with an effective range, a rate reference, a threshold reference and a return field mapping.

### 3.2 Threshold mechanics

The single most dangerous assumption in a TDS engine is *what happens when a threshold is crossed*. Two modes exist in practice and they are not interchangeable:

| Mode | Behaviour |
|:--|:--|
| `per_payment` | Deduct on any payment that itself exceeds the single-transaction threshold |
| `cumulative_exceeding` | Track the fiscal-year cumulative per deductee; once the annual threshold is crossed, deduct on the amount **exceeding** it (or on the whole, per the section's rule) |

The mode is a **per-section parameter** (`TDS.THRESHOLD.MODE`), not a global setting, because sections genuinely differ. The engine keeps a per-`(deductee, section, fiscal year)` running total of *amounts subject to deduction*, separate from the amounts actually deducted, so that a threshold crossing can be evaluated at any time and re-evaluated after a credit note.

```
cumulative_ytd(deductee, section) = Σ base amounts in the fiscal year
threshold_state = below | crossed_at(txn) | above
```

A credit note reduces the cumulative; if it drops the deductee back below the threshold, the engine does **not** automatically refund a deduction already made — it records the state and leaves the correction to a return adjustment, which is the auditable path.

### 3.3 Worked example — the two threshold modes

Illustrative parameters only: rate 2%, single-payment threshold 30 000, annual threshold 100 000.

| Payment | Mode `per_payment` | Mode `cumulative_exceeding` |
|:--|--:|--:|
| 60 000 on 10 May | exceeds 30 000 → deduct 1 200.0000 | cumulative 60 000, below 100 000 → deduct 0 |
| 60 000 on 10 June | exceeds 30 000 → deduct 1 200.0000 | cumulative 120 000 → threshold crossed → deduct on 20 000 → 400.0000 |
| **Total deducted** | **2 400.0000** | **400.0000** |

The same facts produce a six-fold difference. An engine that picks one mode silently is wrong for every section that uses the other; hence the parameter.

### 3.4 Statutory transitions — historical and current

This is the area where the corpus asserts a legal position that has **not been professionally verified**.

| Transition | What the corpus records | Design treatment |
|:--|:--|:--|
| Section 206C(1H) omission from 1 April 2025 | Recorded as omitted for the sub-section only: TCS on sale of goods above the threshold is no longer collected from that date | Modelled as an **effective-dated section record with `effective_to = 2025-03-31`**. A transaction dated before resolves it; one dated on/after does not. **The omission is scoped to that sub-section alone** — TCS under the remaining provisions (`206C(1)`, `206C(1F)`, `206C(1G)` and any other notified category) continues unchanged, and TDS u/s 194Q is a separate buyer obligation that neither replaces nor extinguishes it. **Flagged L-01** — the omission, its date and its exact scope require a primary citation |
| Income-tax Act 2025 from 1 April 2026 | Recorded as taking effect with a dual-mapping requirement | Modelled as a **section taxonomy version** selected by transaction date; both taxonomies coexist, and a report maps by date. **Flagged L-02** — section correspondence between the Acts requires professional mapping |

**An omission is not a repeal.** Disabling one TCS sub-section must change exactly the determinations that resolved that sub-section: a nature whose section is `206C(1)`, `206C(1F)` or `206C(1G)` still collects on 1 May 2025, and a buyer's 194Q obligation is computed by the TDS engine whether or not a seller's 206C(1H) obligation exists. The engine therefore resolves by **nature → section**, never by "TCS is off because 206C(1H) is off"; a test that switches the whole TCS module off when this parameter is set is a defect, and `AC-TDS-09` names it.

```
resolve_section(nature, txn_date):
    taxonomy = act_in_force(txn_date)          // 1961 Act | 2025 Act, by date
    return taxonomy.section_for(nature)        // must exist and be cited
```

**No automatic mapping between Acts is performed.** A nature that has no cited mapping in the 2025 taxonomy is refused rather than guessed — a wrong section on a return is a penalty, while a refusal is a support ticket.

### 3.5 Certificates and modifiers

| Modifier | Effect | Validation |
|:--|:--|:--|
| Lower/nil deduction certificate | Overrides the rate for its scope and validity | Certificate reference stored; expiry enforced per transaction date |
| No PAN | Higher-rate modifier applied | Modifier is a parameter, not a hard-coded multiplier |
| Deductee type | Selects the rate record | Classification must be explicit; defaults are `draft` until cited |
| Threshold already crossed | Switches the deduction base per §3.2 | Recomputed per transaction, never cached |

### 3.6 Returns and challans

| Artifact | Generation rule |
|:--|:--|
| Form 26Q / 27Q / 27EQ | From the **determination set** for the quarter, not from vouchers at generation time |
| Challan | Links determinations to a payment instrument; an unmatched determination is reported as outstanding |
| Interest / late fee | Computed from parameters (`TDS.INTEREST.*`), all `draft` until cited |
| Correction | A new determination version with a reason; the original remains for audit |

The 26Q and 27EQ *structures* were observed in the research; everything inside them beyond structure was not. The engines therefore produce these forms from the same cited-parameter machinery as everything else, and `IG-05` gates their release.

### 3.7 Acceptance criteria — TDS/TCS

| ID | Criterion |
|:--|:--|
| `AC-TDS-01` | Deduction uses the section effective on the transaction date, not the currently selected one |
| `AC-TDS-02` | Threshold mode is per section and produces the two documented outcomes on the same facts |
| `AC-TDS-03` | A credit note reduces the cumulative and never silently reverses a deduction |
| `AC-TDS-04` | A valid certificate suppresses deduction only within its scope and validity |
| `AC-TDS-05` | A 206C(1H)-era transaction resolves differently from one dated after the recorded omission date |
| `AC-TDS-06` | A nature with no cited mapping in the in-force taxonomy is refused, not guessed |
| `AC-TDS-07` | A return regenerates identically from the same determination set |
| `AC-TDS-08` | No statutory rate or threshold is activatable without a citation (SR-2) |
| `AC-TDS-09` | Omitting 206C(1H) leaves every other TCS provision in force: a 206C(1)- and a 206C(1F)-nature still collect after the omission date, and 194Q still deducts |

---

## 4. Banking Engine

### 4.1 Instruments

| Object | States |
|:--|:--|
| Cheque | `issued` → `presented` → `cleared` / `returned` / `stopped` / `cancelled` |
| Post-dated cheque | `scheduled` → `issued` on its date; no ledger effect while scheduled |
| Deposit slip | `drafted` → `deposited` → `realised` |
| Payment advice | `drafted` → `approved` → `sent` |

A cheque's state is a property of the instrument, not of the voucher. The voucher posts the ledger effect when issued; the state machine tracks what the bank did afterwards. That separation is what allows a `returned` cheque to reverse without re-posting the original voucher.

### 4.2 Reconciliation model — first class, not an attribute

The research's own live session showed reconciliation state **not persisting** (`UC-01`), so Finvia does not model reconciliation as a flag on a voucher. It is an aggregate:

| Entity | Meaning |
|:--|:--|
| Statement | An imported bank statement for an account and period, with a source fingerprint |
| Statement line | One bank transaction: date, value date, amount, reference, running balance |
| Match | A link between a statement line and one or more book entries, with the matched amount and the operator |
| Adjustment | A book entry created *from* a statement line (bank charges, interest) so that a statement can reconcile fully |

The reconciliation equation:

```
balance_per_bank = balance_per_books
                 + unpresented withdrawals      (cheques issued, not yet cleared)
                 − uncredited deposits          (deposits recorded, not yet credited)
                 ± unmatched adjustments
```

Because matches are their own records, **persistence is structural**: a match is a row with an audit stamp, and there is no code path that could "forget" reconciliation on restart. This deliberately does not reproduce the observed behaviour; it makes the property true by construction.

### 4.3 Worked example — reconciliation

| Item | Amount |
|:--|--:|
| Balance per books | 100 000.0000 |
| Add: cheques issued, not presented (2 × 2 500) — the books already reduced, the bank has not paid | +5 000.0000 |
| Less: deposits recorded, not yet credited — the books already increased, the bank has not received | −8 000.0000 |
| **Balance per bank statement** | **97 000.0000** |

The signs follow the direction of each timing difference: an unpresented cheque makes the bank statement **higher** than the books, an uncredited deposit makes it **lower**. After the statement imports, the two cheques are still unpresented and the 8 000 deposit is still uncredited, so the book side carries three open items and both sides agree at 97 000.0000. A reconciliation with open items is *correct*, not incomplete — they are timing differences, and none of them alters the general-ledger balance.

### 4.4 Statement import

| Concern | Design |
|:--|:--|
| Formats | CSV, XLSX, XML, CamT.053, MT940, OFX via a **declarative mapping** (column → field, date syntax, sign convention, decimal separator) |
| Idempotency | Fingerprint of `(account, statement period, opening balance, closing balance, line count, hash)`; a re-import of the same file is a no-op |
| Deduplication | Per line: `(value date, amount, bank reference)` plus the running balance when available |
| Balance validation | Imported opening + Σ lines must equal imported closing; otherwise the import is refused and nothing is stored |
| Staging | Lines stage, then commit as one batch — the same staged model as document import (doc 02 §7.6) |

A statement that does not internally balance is never accepted: a silently truncated file is how a reconciliation acquires a permanent unexplained difference.

### 4.5 Automatic matching

```
for each unmatched statement line:
    candidates = book entries in the account within ±window
    score(candidate) = w_amount·1[amount equal]
                     + w_reference·1[instrument/reference equal]
                     + w_date·f(days apart)
                     + w_party·1[party token found in narration]
    if best_score >= auto_threshold and unique -> auto-match
    else                                        -> surface in Potential Matches (§4.6)
```

| Rule | Parameter |
|:--|:--|
| Exact match: amount + bank reference | always auto (no threshold) |
| Amount + date within N days + party token | auto if score ≥ threshold |
| Amount only, unique candidate | auto if score ≥ threshold **and** configured to allow |
| Amount only, multiple candidates | never auto |
| One statement line ↔ several voucher lines summing to it | allowed only when explicitly configured per bank |
| Amount tolerance | a parameter, default **zero** — a tolerance silently reconciles real differences |

Weights, window, threshold and tolerance are all parameters. The default tolerance of zero is deliberate: auto-matching is a labour-saving feature, and a feature that hides differences costs more than it saves.

### 4.6 Potential Matches Summary

The reviewer surface (`REQ-BNK-019`): suggestions ranked by score, with the reason for the suggestion shown, bulk accept/reject, and a permanent record of who accepted what. A rejected suggestion is remembered so it is not re-proposed for the same pair.

### 4.7 Payments out

| Step | Design |
|:--|:--|
| Batch build | Select vouchers → batch with a stated total |
| Approval | Second-person approval parameterised by amount |
| Instrument | Cheque printing (data only; layout is `DOC`), payment file (bank-specific format), or manual |
| Acknowledgement | File submission result stored against the batch |
| Reconciliation | The batch's debit appears on the statement and matches the batch total, not each voucher individually |

The batch is the unit of reconciliation for outward payments, which is how a bank statement line for "RTGS 12 340.00" matches five supplier payments.

### 4.8 Acceptance criteria — banking

| ID | Criterion |
|:--|:--|
| `AC-BNK-01` | Reconciliation state survives save, exit and restart; the GL balance is unchanged by any match |
| `AC-BNK-02` | `balance_per_bank` equals `balance_per_books ± open items` after every match, to 4 decimals |
| `AC-BNK-03` | Re-importing an unchanged statement creates no duplicate lines |
| `AC-BNK-04` | A statement whose opening + Σ lines ≠ closing is refused, storing nothing |
| `AC-BNK-05` | Auto-match never crosses the threshold on an ambiguous candidate (multiple equal scores) |
| `AC-BNK-06` | A returned cheque reverses its effect without re-posting the original voucher |
| `AC-BNK-07` | A payment batch reconciles as one statement line and its constituent vouchers remain individually visible |
| `AC-BNK-08` | A post-dated cheque has no ledger effect before its date and posts on it |

---

## 5. Payroll Engine

### 5.1 Masters

| Master | Content |
|:--|:--|
| Employee | Identity, joining date, bank details, statutory identifiers, group |
| Group | Reporting/cost grouping; may act as a cost centre |
| Pay head | Name, kind (earning / deduction / employer contribution), calculation method, statutory link |
| Calculation method | `fixed`, `percentage_of(base)`, `formula`, `attendance_based`, `slab`, `production_based` |
| Salary structure | Ordered set of pay heads with per-employee values or formulae; **effective-dated assignment** |

The research established exactly one of these to persist: the employee master (`FRV-W6-06`). Salary-structure assignment was never configured (`GAP-W6-01`), so this section is design, not replication.

### 5.2 Calculation order

The order is part of the contract, because PF, ESI, PT and income tax each depend on a different base:

```
1. paid days / working days      from attendance
2. earnings                      per structure order (may reference earlier heads)
3. gross                         sum of earnings
4. employee statutory deductions PF, ESI, PT, income tax (each on its own base)
5. other deductions              loans, advances, voluntary
6. net pay                       gross - employee deductions
7. employer contributions        PF employer, ESI employer (cost, not net pay)
8. cost to company               gross + employer contributions
```

Circularity is refused at structure validation: a head may reference only a head earlier in the order. A structure where HRA depends on PF and PF on HRA cannot be evaluated and must not be constructible.

### 5.3 Auto-fill algorithm

```
for each employee in scope:
    ctx = { paid_days, working_days, attendance, production, structure }
    for head in structure.order:            // evaluation order, 5.2
        amount[head] = compute(head.method, ctx, structure.values[head])
    gross = sum(amount[earning])
    for statutory in [PF, ESI, PT, TAX]:    // each with its own base parameter
        amount[statutory] = compute(statutory, gross, amount, ctx)
    net = gross - sum(deductions) - sum(employee statutory)
    record run line with every input and parameter version
```

A run line stores its **inputs** — days, bases, parameter versions — not only its outputs. That is what makes a run reproducible after a rate change (SR-4, SR-5).

### 5.4 Provident fund

```
pf_base          = min(sum of heads in the PF wage definition, PF.wage_ceiling)
employee         = round2(pf_base x PF.employee_rate)
employer_pension = round2(pf_base x PF.employer_pension_rate)
employer_pf      = round2(pf_base x PF.employer_pf_rate)
```

The **wage definition** — which heads constitute PF wages — is itself a parameter set, because including HRA or conveyance changes the contribution. `GAP-W6-02` records that no contribution was ever computed in the research; every rate below is research-recorded and unverified.

**Worked example** (illustrative parameters: employee 12%, employer pension 8.33%, employer PF 3.67%, ceiling 15 000).

| Component | Base | Rate | Amount |
|:--|--:|--:|--:|
| Basic + DA | 20 000.0000 | — | — |
| PF wage (capped) | **15 000.0000** | — | — |
| Employee PF | 15 000 | 12% | 1 800.00 |
| Employer pension | 15 000 | 8.33% | 1 249.50 |
| Employer PF | 15 000 | 3.67% | 550.50 |

Uncapped, the employee contribution would be 2 400.00 — a 600.00 difference per employee per month. That is why the ceiling and the wage definition are cited parameters, not constants.

### 5.5 Employee state insurance

```
if gross <= ESI.wage_ceiling:
    employee = round2(gross x ESI.employee_rate)
    employer = round2(gross x ESI.employer_rate)
else:
    both = 0                 // eligibility is all-or-nothing for the period
```

Illustrative: gross 18 000, ceiling 21 000, employee 0.75% = 135.00; employer 3.25% = 585.00. At gross 29 600 the contribution is **zero** because the ceiling is exceeded — an engine computing a percentage unconditionally would deduct 222.00 that is not due.

### 5.6 Professional tax

```
pt = slab_lookup(state, period_basis, gross_or_wage)     // slab set is a parameter
```

Slabs are state-specific and held as a **slab-set parameter**, never as a formula. A state may cap the annual total, so the monthly amount is not simply annual / 12; the engine evaluates month by month and reconciles the cap in the final period.

### 5.7 Income tax on salary

```
annual_gross      = projected annual taxable earnings
annual_taxable    = annual_gross - exemptions - standard_deduction - eligible_deductions
slab_tax          = sum over slabs (income in slab x rate)
rebate            = parameter rule applied to slab_tax
tax_before_cess   = slab_tax - rebate
cess              = round2(tax_before_cess x cess_rate)
annual_tax        = round_to_statutory_rule(tax_before_cess + cess)
monthly_deduction = annual_tax / remaining_months       // recovery rule is a parameter
```

**Worked example** (assumed slab set, purely illustrative): annual gross 355 200.0000, standard deduction 50 000.0000, slabs 0–300 000 nil and 300 001–600 000 at 5%, cess 4%.

| Step | Value |
|:--|--:|
| Taxable income | 355 200 − 50 000 = **305 200.0000** |
| Tax in slab | 5% x 5 200 = **260.0000** |
| Cess | 4% x 260 = **10.4000** |
| Annual tax | **270.4000** |
| Monthly (12 months) | **22.5333** |

These slabs are **not a statement of law**. They exist to prove the arithmetic and the rounding path; §6 records them as assumed.

### 5.8 Run lifecycle

| State | Effect |
|:--|:--|
| Draft | Computed, editable, no postings |
| Validated | Every employee has an assignment, attendance and a resolved parameter set |
| Posted | Immutable; salary cost and liabilities posted per the posting map of doc 04 |
| Paid | Payment advice or batch reconciled against the bank |
| Reversed | A new run with negative amounts; the original remains |

Arrears are a **new run for a prior period**, never an edit of the posted one. Loans and advances carry a running balance and refuse over-deduction beyond the outstanding amount.

### 5.9 Acceptance criteria — payroll

| ID | Criterion |
|:--|:--|
| `AC-PAY-01` | A posted run is reproducible from its stored inputs and parameter versions |
| `AC-PAY-02` | PF uses the capped wage base and the configured wage definition |
| `AC-PAY-03` | ESI is zero above the ceiling and exact below it |
| `AC-PAY-04` | PT follows the state slab set and honours any annual cap |
| `AC-PAY-05` | A structure with a circular reference is refused at validation |
| `AC-PAY-06` | Changing a statutory rate alters no posted run |
| `AC-PAY-07` | Net plus employee deductions equals gross, exactly, for every employee |
| `AC-PAY-08` | A loan cannot be over-deducted beyond its outstanding balance |
| `AC-PAY-09` | No amount is computed from an uncited parameter in a production company (SR-2) |

---

## 6. Parameter Register — Provenance of Every Number Used

| Parameter | Value used | Provenance | Activation |
|:--|:--|:--|:--|
| GST standard rate | 18% (9 + 9) | **verified arithmetic** | rate value still needs citation |
| GST reduced / high rate | 5% / 28% | assumed for example | draft |
| Export / SEZ treatment | 0% / IGST | verified behaviour | cited (behaviour) |
| ITC set-off order | sequence | documented only (Rule 88A) | draft — L-03 |
| TDS rate (example) | 2% | assumed | draft |
| TDS single / annual threshold | 30 000 / 100 000 | assumed | draft |
| TDS threshold mode | per section | design decision | draft — L-06 |
| 206C(1H) omission date and scope | 1 Apr 2025, that sub-section only | research-recorded | draft — L-01 |
| Income-tax Act 2025 date | 1 Apr 2026 | research-recorded | draft — L-02 |
| PF employee rate | 12% | research-recorded, never computed | draft — L-07 |
| PF employer split | 8.33 / 3.67 | research-recorded, never computed | draft — L-07 |
| PF wage ceiling | 15 000 | assumed | draft |
| PF wage definition | basic + DA | assumed | draft — L-07 |
| ESI rates | 0.75 / 3.25 | research-recorded, never computed | draft — L-07 |
| ESI wage ceiling | 21 000 | assumed | draft |
| PT slabs | state slab set | research-recorded (one state cited) | draft — L-07 |
| Income-tax slabs | 0 / 5% example set | **assumed** | draft — L-08 |
| Standard deduction / cess | 50 000 / 4% | assumed | draft — L-08 |
| Statutory rounding rules | per section | assumed | draft — L-09 |
| BRS matching window / threshold / tolerance | 3 days / 0.8 / 0 | design decision | active (not statutory) |

**Reading the table.** Only two rows are verified behaviour: the GST intrastate arithmetic and the export/SEZ treatment. Every payroll rate is research-recorded but was never computed — a claim, not a result. Everything marked assumed was invented by this document to demonstrate arithmetic and must never reach a customer.

---

## 7. Legal Verification Register (`IG-05`, `VAL-17`)

Each item needs independent professional confirmation before implementation ships. None is a question this document may answer.

| ID | Question requiring professional verification | Affects |
|:--|:--|:--|
| **L-01** | Was 206C(1H) omitted, from which date, what is the exact scope of the omission, and which other TCS provisions remain in force for FY 2025-26 and 2026-27? | `REQ-TAX-019`, `AC-TDS-05`, `AC-TDS-09` |
| **L-02** | What is the section-by-section correspondence between the 1961 Act and the Income-tax Act 2025, and from which date does each apply? | `REQ-TAX-019`, `NFR-CMP-02` |
| **L-03** | What is the prescribed ITC utilisation order and any per-head restriction? | `REQ-TAX-018`, `AC-GST-06` |
| **L-04** | What is the correct return and rate basis for composition taxpayers? | `REQ-TAX-025` |
| **L-05** | Which categories attract reverse charge, and is a user-applied flag sufficient? | `REQ-TAX-008`, §2.8 |
| **L-06** | For each TDS section, is the threshold per payment or cumulative, and on which amount is deduction made on crossing? | §3.2, `AC-TDS-02` |
| **L-07** | What is the statutory wage definition, ceiling and rate set for PF, ESI and professional tax, by state and year? | §5.4–5.6 |
| **L-08** | Which income-tax regime, slabs, deductions, rebate and cess apply to salary for the relevant year? | §5.7 |
| **L-09** | What rounding is prescribed per statute — whole rupee, nearest ten, per deductee? | §1.4 |
| **L-10** | Which turnover thresholds trigger e-invoicing and e-way bill obligations, and how do they change during the year? | §2.11 |

**Release rule.** A parameter whose `L-` item is unresolved may exist in `draft`, may be used in a test fixture, and may **not** be activated in a production company. The product must fail loudly at activation, not compute silently.

---

## 8. Traceability

| Requirement group | Section |
|:--|:--|
| `REQ-TAX-001`…`009` rates, registrations, regime, RCM | §2.1–2.4, §2.8 |
| `REQ-TAX-010`…`015` exports, SEZ, advances, TDS/TCS returns | §2.9, §3.6 |
| `REQ-TAX-016`…`021` e-way, portal, ITC order, Act transition, IMS | §2.7, §2.11, §3.4 |
| `REQ-TAX-022`…`037` backlog (`RSR`) | §6 parameter model; not yet designed |
| `REQ-BNK-001`…`020` | §4 |
| `REQ-PAY-001`…`029` | §5 |
| `NFR-LEG-01`, `IG-05` | §0, §6, §7 |
| `NFR-CMP-01/02` effective dating, dual mapping | §0.2, §2.3, §3.4 |
| `DG-04` payroll rule set and run model | §5.2, §5.3, §5.8 |

**Gates.** `DG-04` is closed for the *model* — rule set sourced externally, run reproducible — and remains open for the specific rule values until `VAL-09` and `L-07`. `IG-05` stays open until §7 is signed off. `DG-03` is untouched here.

---

## 9. Open Items

| # | Item | Default until decided |
|:--|:--|:--|
| `O-07` | TDS threshold mode per section (L-06) | `cumulative_exceeding` — conservative: deducts less, and is corrected by a return adjustment rather than an over-deduction |
| `O-08` | Monthly income-tax recovery method | annual ÷ remaining months, recomputed monthly |
| `O-09` | PT monthly vs annual cap | per state slab set; cap reconciled in the final period |
| `O-10` | Statement import staging depth | full statement staged, then committed as one batch |
| `O-11` | Auto-match defaults | 0.8 threshold, zero amount tolerance, per-bank override |
| `O-12` | Which heads constitute PF wages | basic + DA, configurable per company |

---

*End of `FINVIA-PHASE3.2-STATUTORY-v1.0`. Machinery designed; law not certified. No statutory value here may be activated without a citation and, for §7 items, professional confirmation.*
