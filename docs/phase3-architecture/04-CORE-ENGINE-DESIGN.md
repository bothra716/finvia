# Finvia — Phase 3.2: Core Engine Design (Accounting, Inventory, Manufacturing, Orders)

**Document ID**: `FINVIA-PHASE3.2-CORE-ENGINE-v1.0`
**Date**: 29 November 2026
**Status**: **DRAFT for owner review.** Phase 3 (architecture and design) artifact — no application code.
**Inputs**: `01-REQUIREMENTS-BASELINE.md` v1.1 (`REQ-ACC-*`, `REQ-INV-*`, `REQ-MFG-*`, `REQ-ORD-*`), `02-SYSTEM-ARCHITECTURE.md` (transaction model, precision rules, module boundaries), `FEATURE-REGISTRY.md` (evidence states).
**Independence**: this document defines **logical entities and algorithms only**. No physical table, column, index or migration is named here; the database design proceeds in parallel (`03-*`) and must satisfy the contracts below rather than the reverse.

---

## 0. Conventions

### 0.1 Terminology

| Term | Meaning |
|:--|:--|
| **Voucher** | The atomic accounting document: a header plus two or more lines, posted as one unit |
| **Line** | One side of a voucher: a ledger, an amount, and optional dimensions (bill, cost centre, currency, item) |
| **Movement** | A signed change in stock quantity and/or value for one item, batch, godown |
| **Layer** | A valuation lot created by a receipt, consumed by an issue under FIFO/LIFO |
| **Engine** | The set of algorithms that turn a command into postings and movements |
| **Base currency** | The company's reporting currency; all ledger balances are held in it |

### 0.2 Evidence stance carried from the baseline

Design is permitted for every requirement in scope; parity is not claimed where evidence is absent. The engine designs below are **derived from accounting definitions**, not copied from observed Tally behaviour, and each section states what the research did and did not establish.

| Area | Evidence | This design |
|:--|:--|:--|
| Double entry, voucher types, cost centres, bills, forex | `VE` (18 of 21 ACC requirements) | Follows the verified behaviour |
| Item invoices, stock movements, godowns, batches, BOM | `VE` (13 of 14 INV/MFG rows) | Follows the verified behaviour |
| Valuation arithmetic | `VP` — artifacts exist, math never re-derived | Specified from method definitions, proved by independent fixtures (`DG-03`, `VAL-15`) |
| Valuation method change | No evidence | New procedure (`REQ-INV-016`) |
| Unit-aware manufacturing reconciliation | No evidence | New contract (`REQ-MFG-006`) |

### 0.3 Entity identity and versioning

Every entity carries a **ULID** assigned by the domain (never by the database), a `company_id`, a `version` integer for optimistic concurrency, and an audit stamp (actor, UTC timestamp, command ID). Vouchers are **immutable once posted**: an alteration creates a new version linked to its predecessor, and the prior version is retained and marked superseded. Nothing is destructively updated in a way that loses the prior state — this is what makes `REQ-PLT-013` and `REQ-ACC-012` compatible.

---

## 1. Logical Model

Five aggregates own the engine's state. Physical realisation is defined by the parallel database design.

```
Company
  └─ Period (fiscal year, sub-periods, lock state)

Accounting aggregate
  Group (hierarchy, nature) ─ Ledger (nature, currency, flags)
  Voucher ─ VoucherLine ─ {BillAllocation, CostAllocation, CurrencyDetail}
          └ VoucherVersion (audit lineage)

Inventory aggregate
  Unit (simple | compound) ─ StockItem (units, valuation method, BOM refs)
  Godown (owned | third-party | job-worker)
  Batch (item, number, mfg date, expiry)
  Movement (item, godown, batch, qty, value, source voucher)
  Layer (item, batch, qty remaining, rate, receipt ref)

Manufacturing aggregate
  BOM (item, revision, components, wastage, additional costs)
  ManufacturingOrder (output item, qty, BOM revision, status)
  JobWorkOrder (job worker, direction, components issued, statutory age)

Order aggregate
  Order (party, type, lines, status) ─ OrderLine (item, qty, rate, fulfilled, closed)
  Note (receipt/delivery/rejection, references order lines)
```

### 1.1 Invariants by aggregate

| Aggregate | Invariant | Consequence of violation |
|:--|:--|:--|
| Voucher | Σ debit lines = Σ credit lines, exactly, in base currency | Commit refused |
| Voucher | ≥ 2 lines; every line has a non-zero amount and a postable ledger | Commit refused |
| Voucher | A voucher belongs to exactly one company and one period | Commit refused |
| Stock | Σ movements per (item, godown, batch) = the reported balance | Balance query is defined as the movement sum, never a stored field only |
| Layer | Σ remaining layer quantity = on-hand quantity for valued methods | Valuation runs a consistency check per item |
| Order | ordered = fulfilled + closed + outstanding, per line | Order close refuses if the identity fails |
| BOM | consumed components + scrap = produced quantity (by unit class) | Manufacturing commit refuses |

---

## 2. Numbers, Precision and Rounding

### 2.1 Representation (`AD-14`)

| Kind | Scale | Example |
|:--|--:|:--|
| Money | 4 | `1500.0000` |
| Quantity | 4 | `15.0000` |
| Unit rate | 6 | `150.000000` |
| Tax rate (%) | 6 | `18.000000` |
| FX rate | 8 | `83.50000000` |

No binary floating point in any financial path. All arithmetic uses exact decimal.

### 2.2 Rounding rules (normative)

**R1 — Round once, at the line.** Every monetary result is rounded to 4 decimals at the moment it is computed for a line, then summed. Values are never re-rounded when summed.

**R2 — Banker's rounding.** `MidpointRounding.ToEven` (0.00005 → 0.0000; 0.00015 → 0.0002). Chosen over away-from-zero because it does not bias totals upward across many lines — a material property when a return aggregates thousands of lines.

**R3 — Tax is computed per line, per component**, at its own rate, then summed by component. Tax is never computed on a summed taxable value.

**R4 — A rounding residual is absorbed, never dropped.** When header-level arithmetic (e.g. a document-level discount or a tax total prescribed by a form) differs from the line sum, the difference posts to an explicit **rounding line** against a designated ledger. The voucher still balances exactly.

**R5 — Currency conversion rounds once**, at the point the base-currency amount is produced, and the residual goes to the same rounding line.

**R6 — Display rounding is presentation only.** A 2-decimal display never writes back.

### 2.3 Worked example — discount allocation

Three lines of ₹33.33 each, 10% discount.

| Approach | Per line | Total |
|:--|:--|:--|
| Round per line (`3.333` → `3.3330`) | 3.3330 × 3 | 9.9990 |
| Round on total (`9.999` → `9.9990`) | — | 9.9990 |

Now at 2-decimal presentation the same data reads 3.33 × 3 = 9.99 versus 10.00. The engine keeps 4 decimals internally (both give 9.9990), and only when an external document mandates a 2-decimal total does R4 apply: the 0.0010 difference posts to the rounding line. **The internal ledger never carries a 2-decimal artefact.**

### 2.4 Worked example — tax componentisation

Taxable ₹1 234.5600, GST 18% intrastate.

| Component | Rate | Exact | Rounded (4 dp) |
|:--|--:|--:|--:|
| CGST | 9% | 111.110400 | 111.1104 |
| SGST | 9% | 111.110400 | 111.1104 |
| **Total tax** | 18% | 222.220800 | **222.2208** |

If the engine had computed total tax first and split it, the result would still be 222.2208 here — but with a cess or a mixed-rate invoice it would not, which is why R3 mandates per-component computation.

---

## 3. Double-Entry Posting

### 3.1 The invariant

For every posted voucher, in base currency:

```
Σ(amount where side = debit) − Σ(amount where side = credit) = 0
```

Held exactly in decimal, asserted at commit, and re-asserted by an integrity check over every period.

### 3.2 Signed representation

Internally every line stores a **signed amount** and a **deemed-positive flag**, mirroring the accounting convention the research verified (`FRV-W2-19`, `FRV-W8-04`) while keeping the invariant check trivial:

```
signed = side = debit  ? +amount : −amount
balance(ledger) = Σ signed
```

The deemed-positive flag is retained because it is required to import and export legacy documents faithfully (`REQ-IOX-004`); it does not affect balancing.

### 3.3 Posting algorithm

```
1. Resolve company and period from the voucher date; refuse if the period is locked.
2. Validate the voucher envelope:
     - ≥ 2 lines, every line has a postable ledger (a group cannot be posted to)
     - every line amount > 0, side present
     - exactly one currency resolution per line (see §7)
3. Compute derived amounts in a fixed order:
     a. line gross = qty × rate                       (round R1)
     b. line discount (amount or %)                   (round R1)
     c. taxable value = gross − discount              (no rounding)
     d. tax components per line, per rate             (round R1, R3)
     e. line net = taxable + tax
4. If any module SPI is involved, call it INSIDE this transaction:
     - ITaxPolicy          → tax determinations (item invoices, statutory lines)
     - IInventoryValuation → movement values (stock-affecting vouchers)
   The SPI returns value; it never commits, never opens a transaction.
5. Assemble lines: debit/credit per the voucher type's posting map (§3.4).
6. Convert any foreign-currency line to base (R5), routing residual to the rounding line.
7. Assert Σ debit − Σ credit = 0. If not, add the rounding line (R4) if the residual is
   explained by header-level rounding; otherwise REFUSE the voucher.
8. Append the audit delta (same transaction), outbox events, idempotency record.
9. Commit.
```

A refusal at step 7 is a **defect signal**, not a user error: header-level rounding is the only legitimate source of a residual.

### 3.4 Posting map — which accounts a voucher touches

| Voucher | Debits | Credits |
|:--|:--|:--|
| Payment | Party / expense / asset | Bank / cash |
| Receipt | Bank / cash | Party |
| Contra | Destination bank / cash | Source bank / cash |
| Journal | Specified ledgers | Specified ledgers |
| Sales (item) | Debtor (net); COGS (cost) | Sales (taxable); Output tax; Inventory (cost) |
| Purchase (item) | Inventory (taxable); Input tax | Creditor (net) |
| Debit note | Party | Purchase return; Input tax reversal |
| Credit note | Sales return; Output tax reversal | Party |
| Stock journal (transfer) | — no ledger effect — | — |
| Physical stock (shortage) | Stock loss (expense) | Inventory |
| Manufacturing | WIP (component value + additional cost) | Inventory (components); cash/expense (additional cost) |
| Finished goods receipt | Inventory (finished) | WIP |
| Scrap | Scrap inventory / expense reduction | WIP |

The posting map is data, not code branches: each voucher type references a named posting rule, so a new voucher type is configuration plus validation, not a new posting path.

### 3.5 Worked example — purchase with intrastate GST

10 units × ₹150.00, GST 18% (CGST 9% + SGST 9%), credit terms 30 days.

| # | Ledger | Dr | Cr |
|:--|:--|--:|--:|
| 1 | Inventory (item) | 1 500.0000 | |
| 2 | Input CGST | 135.0000 | |
| 3 | Input SGST | 135.0000 | |
| 4 | Creditor — Supplier | | 1 770.0000 |
| | **Total** | **1 770.0000** | **1 770.0000** |

Stock effect: +10 units at a value of 1 500.0000 (₹150.000000/unit). The creditor line carries a bill allocation of 1 770.0000 due in 30 days (§5).

### 3.6 Worked example — refusing an unbalanced voucher

A journal with Dr 500.0000 and Cr 499.9995 has a residual of 0.0005. The residual is **not** attributable to header rounding (no header-level figure produced it), so commit is refused with `VOUCHER_UNBALANCED residual=0.0005`. It is never silently absorbed — an absorbed 0.0005 per voucher over a year is an unexplained balance in the trial balance, and the whole design exists to make that impossible.

### 3.7 Statement projections

Trial balance, balance sheet and P&L are **projections of the same posted set**, computed by grouping on group nature and period:

```
closing(ledger)  = opening(ledger) + Σ signed(posted lines in period)
group total      = Σ closing(ledgers under group)   (recursive)
TB check         = Σ closing(all ledgers) = 0
```

`REQ-ACC-019` is satisfied structurally: there is one posting set and three groupings of it, so the statements cannot disagree.

### 3.8 Acceptance criteria — posting

| ID | Criterion |
|:--|:--|
| `AC-ACC-01` | Any voucher with Σ Dr ≠ Σ Cr is refused; no partial postings survive |
| `AC-ACC-02` | For 10 000 generated vouchers, Σ debits − Σ credits = 0 exactly, and TB total = 0 |
| `AC-ACC-03` | A journal of two lines to the same ledger with equal amounts posts and nets to zero without error |
| `AC-ACC-04` | Posting to a locked period is refused with the period named |
| `AC-ACC-05` | The audit delta and the posting commit together; a forced audit failure rolls back the posting |
| `AC-ACC-06` | Replaying a posted command (same command ID) creates no second voucher and returns the original result |

---

## 4. Voucher Lifecycle

### 4.1 States

Six states, and only one of them affects a balance.

| State | Meaning | In statements | In stock | Mutable |
|:--|:--|:--:|:--:|:--:|
| **Posted** | Accepted and effective | ✔ | ✔ | No — alter creates a version |
| **Optional** | Parked, excluded until confirmed | ✘ | ✘ | ✔ |
| **Post-dated** | Scheduled; effective on its date | ✘ until date | ✘ until date | ✔ |
| **Memorandum** | Non-financial note | ✘ | ✘ | ✔ (convert) |
| **Cancelled** | Was posted, now void | ✘ | ✘ | No |
| **Superseded** | Replaced by a later version | ✘ (successor counts) | ✘ | No |

### 4.2 Transitions

| From | Action | To | Effect | Constraints |
|:--|:--|:--|:--|:--|
| new | accept | Posted | full effect | period open, balanced, permissions |
| new | park | Optional | none | — |
| new | schedule | Post-dated | none until date | date in future |
| new | note | Memorandum | none | — |
| Optional | confirm | Posted | full effect, re-validated | re-run posting rules at confirmation date |
| Optional | discard | Cancelled | none | — |
| Post-dated | mature (date reached) | Posted | full effect | automatic on period open / manual |
| Post-dated | cancel | Cancelled | none | — |
| Memorandum | convert | Posted | new voucher; memo → Cancelled | conversion re-validates |
| Posted | alter | Superseded + new Posted | successor carries the balance | period of both must be open |
| Posted | cancel | Cancelled | reverses the effect | period open; audit retains the original |
| Posted | delete | Deleted (soft) | reverses the effect | refused if referenced by any settlement, order, or job work |

### 4.3 Alteration semantics

Alteration is **replacement, not patching** (`REQ-ACC-012`, `REQ-W2-19` verified behaviour):

1. The prior version is marked `Superseded` and excluded from every projection.
2. A new version is posted with a fresh version number and a `supersedes` link.
3. Desired: the net effect on every ledger equals what the new version posts — there is no "delta voucher" and no in-place edit.
4. Both versions remain readable; the audit trail shows the field-level delta between them.

Consequence: statement totals recompute from the *set of effective vouchers*, so an alteration cannot leave a shadow balance. This is the property the research verified on BS/P&L recalculation (`FRV-W2-19`).

### 4.4 Cancellation and deletion

Cancellation is a state change, not a reversal voucher: the original stops counting, and the audit records who cancelled it, when and why. A **reversal voucher** is a different instrument (used for correcting a closed period) and is posted as a new voucher of the opposite effect. Deleting is permitted only for vouchers with no downstream references — settlement, order fulfilment, job work, dispatch — and is soft: the record remains, flagged.

### 4.5 Worked example — alter with recalculation

| Step | Voucher | Sales | Debtor | BS total |
|:--|:--|--:|--:|--:|
| 1 | S-001 posted, ₹500 | 500.0000 | 500.0000 | 500.0000 |
| 2 | S-001 altered to ₹750 | 750.0000 | 750.0000 | 750.0000 |
| 3 | v1 remains, marked Superseded | excluded | excluded | — |

The P&L shows 750.0000, not 1 250.0000 — the failure mode this design exists to prevent.

### 4.6 Acceptance criteria — lifecycle

| ID | Criterion |
|:--|:--|
| `AC-LIF-01` | An Optional voucher appears in no statement and in no stock balance, but is visible in its register |
| `AC-LIF-02` | A Post-dated voucher has zero effect before its date and full effect on/after it, with no manual intervention required |
| `AC-LIF-03` | Altering a voucher changes every statement total to the new value — never to the sum of both |
| `AC-LIF-04` | A Memorandum voucher converts to a Posted receipt and the memo disappears from its register |
| `AC-LIF-05` | Cancelling a posted voucher removes its effect and records actor, timestamp and reason |
| `AC-LIF-06` | Deleting a voucher referenced by a settlement or an order is refused, naming the reference |

---

## 5. Bill-Wise Settlement

### 5.1 Model

A bill allocation binds an amount on a party's ledger line to a **bill reference** (an invoice or a note), with a due date derived from an explicit credit period or the bill date. Three allocation kinds:

| Kind | Meaning | Effect on outstanding |
|:--|:--|:--|
| **New** | Creates a bill (invoice, debit note) | Increases |
| **Against reference** | Settles a named bill (receipt, credit note) | Decreases that bill |
| **Advance** | Money received before any bill exists | Held as unapplied credit |
| **On account** | Reduces the party balance without naming a bill | Reduces party, not any bill |

### 5.2 Algorithms

**Invoice posting** — one New allocation per invoice line-group, amount = invoice net, due date computed by:

```
due_date = bill_date + credit_days        (if a credit period is set)
due_date = bill_date + due_date_offset    (if an explicit due date is set)
```

**Receipt posting**, in this order:

```
1. If the receipt names a bill            -> settle that bill, up to its outstanding
2. Else apply to the party's open bills FIFO: earliest due date, then earliest bill date,
   then lowest bill number  (deterministic, reproducible)
3. Any residue                            -> Advance (unapplied credit)
```

**Settlement application** — when a later invoice arrives and an advance exists:

```
applied = min(advance_balance, invoice_outstanding)
advance_balance -= applied ;  invoice_outstanding -= applied
```

**Outstanding and ageing:**

```
outstanding(bill)     = bill_amount − Σ settlements against it
outstanding(party)    = Σ new bills − Σ settlements − Σ on-account
ageing_bucket(bill)  = f(today − due_date)  → {not due, 1–30, 31–60, 61–90, 91–180, >180}
```

Buckets are **from due date**, not invoice date. A bill not yet due sits in `not due` and is never counted overdue.

### 5.3 Worked example

| Step | Document | Bill | Advance | Party balance |
|:--|:--|--:|--:|--:|
| 1 | Invoice INV-001 ₹10 000, 30-day credit | 10 000 | 0 | 10 000 Dr |
| 2 | Receipt ₹6 000 against INV-001 | 4 000 | 0 | 4 000 Dr |
| 3 | Receipt ₹5 000, no reference → 4 000 to INV-001, 1 000 advance | 0 | 1 000 | 1 000 Cr |
| 4 | Invoice INV-002 ₹3 000; advance 1 000 applied | 2 000 | 0 | 2 000 Dr |

Cash-wise the party is a net debtor of ₹2 000; bill-wise INV-002 shows 2 000 outstanding and INV-001 shows nil. That divergence is intentional and is what an ageing report must reflect.

### 5.4 Acceptance criteria — bills

| ID | Criterion |
|:--|:--|
| `AC-BIL-01` | Auto-application is deterministic: same inputs always produce the same allocation |
| `AC-BIL-02` | A receipt cannot over-settle a bill; the residue becomes an advance, never a negative bill |
| `AC-BIL-03` | Σ outstanding(bills) + advance = party balance, always |
| `AC-BIL-04` | A bill that is not yet due never appears in an overdue bucket |
| `AC-BIL-05` | Cancelling a settlement restores the bill's outstanding exactly |

---

## 6. Cost Centres and Categories

### 6.1 Model

Cost centres belong to cost categories (orthogonal grouping); a voucher line may carry one or more cost allocations. A cost allocation is either:

- **single** — the entire line amount to one centre; or
- **split** — several centres whose amounts must sum to the line amount exactly.

```
Σ allocation.amount = line.amount        (exact, no tolerance)
```

Percentages are a UI convenience: the engine stores amounts. A split entered as percentages is resolved to amounts with R4 absorbing the residual on the largest share so that the sum is exact.

### 6.2 Worked example

₹1 000.0000 split 70% / 30% → 700.0000 / 300.0000 (sum 1 000.0000).

A three-way split of ₹100.0000 at 33.33 / 33.33 / 33.34 → 33.3300 / 33.3300 / 33.3400 (sum 100.0000). The residual is assigned to the largest share by the rule, so the split is always exact and reproducible.

### 6.3 Reporting

```
centre_total(c)   = Σ allocation.amount where centre = c
category_total(k) = Σ centre_total(c) for c in k
```

A ledger break-up and a cost-category break-up over the same vouchers must agree to the paisa — that is the assertion, not an aspiration.

### 6.4 Acceptance criteria — cost centres

| ID | Criterion |
|:--|:--|
| `AC-CST-01` | A split whose allocations do not equal the line amount is refused |
| `AC-CST-02` | Percentage splits resolve to amounts that sum exactly, for any percentage combination |
| `AC-CST-03` | Cost-category totals equal the sum of their centres and the sum of their ledger lines |
| `AC-CST-04` | A cost centre attached to one line does not affect any other line's balance |

---

## 7. Multi-Currency

### 7.1 Model

A company has one base currency. A ledger may be denominated in a foreign currency; a voucher line on such a ledger carries the foreign amount and the rate used. Every posting is **stored in base currency**; the foreign amount and rate are retained as attributes for restatement and reporting.

### 7.2 Conversion (R5)

```
base_amount = round4(foreign_amount × rate)      // round once, at production
```

If a document's own total must equal a prescribed figure, the residual posts to the rounding line (R4). Multi-step conversions (currency A → base → currency B) go through base explicitly; there is no direct cross-rate that could drift from the booked value.

### 7.3 Realised and unrealised differences

```
booked_base(portion)  = portion_foreign × rate_at_posting
settled_base(portion) = portion_foreign × rate_at_settlement
realised              = settled_base − booked_base          → exchange gain/loss (P&L)

unrealised(outstanding) = outstanding_foreign × (closing_rate − rate_at_posting)
                           → unrealised exchange gain/loss, restated at period end
```

Realised differences are permanent. Unrealised differences are **reversed at the start of the next period** and recomputed at the new closing rate, so the P&L carries only one period of restatement at a time.

### 7.4 Worked example

Invoice USD 1 000 @ 83.00 → base 83 000.0000.

| Event | Foreign | Rate | Base | Gain/loss |
|:--|--:|--:|--:|--:|
| Invoice | 1 000 | 83.00 | 83 000.0000 | — |
| Receipt of 600 | 600 | 83.50 | 50 100.0000 | realised **+300.0000** (booked 49 800.0000) |
| Closing rate 83.50 on remaining 400 | 400 | 83.50 | 33 400.0000 | unrealised **+200.0000** (booked 33 200.0000) |

Total economic gain ₹500: ₹300 realised in the settlement period, ₹200 unrealised until payment. Next period the ₹200 reverses and is recomputed at the then-current rate.

### 7.5 Acceptance criteria — currency

| ID | Criterion |
|:--|:--|
| `AC-CUR-01` | Every posted line has a base-currency amount; foreign attributes never participate in balancing |
| `AC-CUR-02` | Settling a foreign invoice at a different rate produces exactly the computed realised difference |
| `AC-CUR-03` | Period-end restatement produces exactly the computed unrealised difference and reverses fully next period |
| `AC-CUR-04` | Σ base amounts still balances when a voucher mixes currencies |

---

## 8. Inventory Core

### 8.1 Units

Three unit kinds, one canonical quantity.

| Kind | Example | Representation |
|:--|:--|:--|
| Simple | Kg, Pcs, Box | factor 1 |
| Compound | `Doz of 12 Pcs` | expressed as factor × base of the component |
| Alternate | 1 Box = 24 Pcs | factor relative to the item's base unit |

```
qty_base      = round4(qty_entered × factor(entered_unit))
qty_entered   = qty_base ÷ factor(display_unit)          // presentation only
```

Rules:

- Every item declares exactly one **base unit**; every movement stores `qty_base`.
- A conversion factor must be > 0 and finite; a factor of 0 or a missing factor is a data error, never a silent identity.
- Conversion is never applied twice: a movement records `qty_base` and the `qty_entered` + unit it came from, and downstream logic reads only `qty_base`.
- Compound units are validated against their component: a `Box of 24` cannot receive 23.5 Pcs into a whole-box quantity without an explicit alternate-unit line.

### 8.2 Godowns

| Kind | Owned? | Appears in stock value |
|:--|:--:|:--:|
| Owned | yes | yes |
| Third-party (our stock, their premises) | yes | yes |
| Job-worker premises | yes (issued, not consumed) | yes, at issued value |
| Customer-owned (job work in) | **no** | no |

A transfer between godowns changes location only: total quantity and total value are unchanged, and no ledger is touched (§3.4).

### 8.3 Batches

Batch identity is `(item, batch_number)`, with manufacturing and expiry dates.

```
validity:  mfg_date ≤ expiry_date            (refused at entry otherwise)
age:       days_to_expiry = expiry_date − today
```

Expiry is a **selection and reporting** concern: it drives FIFO-by-expiry prompts and an expiry report, and it never silently blocks a movement in a godown where the operator has chosen to issue. Blocking policy is configuration, and the block is explicit when enabled.

### 8.4 Movement algebra

```
balance(item, godown, batch) = Σ qty_in − Σ qty_out
value  (item, godown, batch) = Σ value_in − Σ value_out
```

Balances are always *derived* from movements; any stored balance is a cache that must equal the derived value and is verified by an integrity check. This is why an alteration (§4.3) cannot leave stock stale: superseding a voucher changes which movements are effective, and the balance recomputes.

### 8.5 Negative stock

| Setting | Behaviour |
|:--|:--|
| `warn` (default) | Movement posts; a warning is recorded and surfaced; valuation enters negative-layer mode (§9.4) |
| `block` | Movement refused with the shortfall and the item named |
| `allow-silent` | Not offered — a configurable "no warning" is a support incident waiting to happen |

### 8.6 Acceptance criteria — inventory core

| ID | Criterion |
|:--|:--|
| `AC-INV-01` | 1 Box (= 24 Pcs) entered produces exactly 24.0000 base units, and 24 Pcs entered produces the same movement |
| `AC-INV-02` | A godown transfer changes no total quantity, no total value and posts no ledger line |
| `AC-INV-03` | An expiry date earlier than the manufacturing date is refused at entry |
| `AC-INV-04` | Derived balances equal stored caches for every item after any sequence of posts, alters and cancels |
| `AC-INV-05` | In `block` mode a movement exceeding availability is refused; in `warn` mode it posts and reports |

---

## 9. Inventory Valuation

> **Evidence stance.** `REQ-INV-009` is `VP`: the research captured 14 method comparisons but never re-derived the arithmetic (`RR R1`, baseline §7.1). Every formula below is therefore specified from the accounting definition of the method and must be proved against independently computed fixtures (`DG-03`, `VAL-15`). No formula here is justified by "Tally produced this number".

### 9.1 Method registry

| ID | Method | Valuation basis | Reference data needed |
|:--|:--|:--|:--|
| V01 | FIFO | oldest open layers | none |
| V02 | LIFO | newest open layers | none |
| V03 | Moving average | running average recalculated on every receipt | none |
| V04 | Weighted average (periodic) | period total value ÷ period total quantity | none |
| V05 | Simple average | arithmetic mean of receipt rates in the period | none |
| V06 | Standard cost | fixed standard purchase cost per unit | standard cost |
| V07 | Standard price | fixed valuation price per unit | standard price |
| V08 | Last purchase price | rate of the most recent receipt | none |
| V09 | Last sale price | rate of the most recent issue | none |
| V10 | Highest price | highest receipt rate in the period | none |
| V11 | Lowest price | lowest receipt rate in the period | none |
| V12 | Average price | (highest + lowest) ÷ 2 for the period | none |
| V13 | At zero cost | value = 0 | none |
| V14 | Company default | resolves to the company's configured method | company config |

V01–V04 conserve value by construction. **V05, V08–V12 and V13 do not** — a reference price can exceed the value actually paid, producing a negative closing value. Those methods are therefore constrained: the closing value is clamped at zero and any surplus is posted to a designated *valuation difference* account, so the ledger stays balanced and the anomaly is visible instead of silent.

### 9.2 Layer mechanics (V01, V02)

A receipt opens a layer `(quantity, rate, receipt_ref)`. An issue consumes layers in order:

```
for each layer in order(method):
    take   = min(remaining_layer_qty, qty_to_issue)
    value += take × layer.rate
    layer.remaining -= take ;  qty_to_issue -= take
issue_value = round4(value)
```

Order is ascending receipt date for FIFO, descending for LIFO; ties break on receipt sequence, so the result is deterministic.

### 9.3 Averaging mechanics (V03, V04, V05)

```
V03 (per receipt):  rate_new = (qty_on_hand × rate_old + qty_in × rate_in) ÷ (qty_on_hand + qty_in)
                    issue_value = round4(qty_out × rate_current)

V04 (per period):   rate_period = (opening_value + Σ receipts_value) ÷ (opening_qty + Σ receipts_qty)
                    issue_value = round4(qty_out × rate_period)

V05 (per period):   rate_simple = Σ(receipt_rate) ÷ count(receipts)
                    issue_value = round4(qty_out × rate_simple)
```

**Value conservation by residual.** After valuing all issues in a period, the closing value is computed as `total_value_in − total_value_out`, not as `closing_qty × rate`. This guarantees that rounding never creates or destroys value across the period, and it is the rule that makes `AC-VAL-01` provable rather than approximate.

### 9.4 Negative stock valuation

An issue beyond availability creates a **negative layer** at the last known rate for that item:

```
negative_layer = (qty = −shortfall, rate = last_known_rate)
```

When stock returns, the incoming receipt settles the negative layer first:

```
settled_value = shortfall × negative_rate
difference    = shortfall × (receipt_rate − negative_rate)   → price-difference account
```

This is the only place where a price difference is created by the inventory engine, and it is deliberate: the goods were issued before their cost was known, and the difference is real.

### 9.5 Worked example — method comparison

Source transactions, in order: R1 10 units @ 100.00 = 1 000.0000; R2 10 units @ 120.00 = 1 200.0000; R3 10 units @ 150.00 = 1 500.0000 — 30 units, ₹3 700.0000. One issue I1 of 25 units follows. Opening stock is zero and no other movement occurs in the period.

| Method | Issue value | Closing (5 units) | Conserved? |
|:--|--:|--:|:--:|
| V01 FIFO | 10×100 + 10×120 + 5×150 = **2 950.0000** | 750.0000 | ✔ |
| V02 LIFO | 10×150 + 10×120 + 5×100 = **3 200.0000** | 500.0000 | ✔ |
| V03 moving average | running rate after R1 = 100.000000; after R2 = (10×100 + 10×120) ÷ 20 = 110.000000; after R3 = (20×110 + 10×150) ÷ 30 = 123.333333 → 25 × 123.333333 = **3 083.3333** | 616.6667 (residual) | ✔ |
| V04 weighted average | (3 700.0000 ÷ 30) × 25 = **3 083.3333** | 616.6667 (residual) | ✔ |
| V05 simple average | 25 × 123.333333 = **3 083.3333** | 616.6667 (residual) | ✔ (equal quantities) |
| V06 standard cost 110 | 25 × 110 = **2 750.0000** | 550.0000 | variances of 400.0000 to P&L |
| V10 highest (150) | 25 × 150 = 3 750.0000 | −50 → clamped 0, 50.0000 to difference | ✘ by method |
| V08 last purchase (150) | as V10 | as V10 | ✘ by method |
| V13 zero cost | **0.0000** | 0.0000 | N/A — value written off on receipt |

Every row sums to 3 700.0000 once variances and difference postings are included. The methods differ in *allocation between periods*, never in total value.

Each figure above is recomputable from the three source receipts alone: the FIFO and LIFO rows are the layer consumptions printed in §9.2 (5 × 150 = 750.0000 remains under FIFO, 5 × 100 = 500.0000 under LIFO), and the moving-average rate is the running formula of §9.3 evaluated at each receipt, not a stored number.

**V05 differs from V04 only when receipt quantities differ.** Receipts 10 @ 100 and 5 @ 150: V05 rate = (100 + 150) ÷ 2 = 125; V04 rate = (1 000 + 750) ÷ 15 = 116.666667. An engine that returns the same answer for both has implemented only one of them.

### 9.6 Valuation method change (`REQ-INV-016`)

A method change is a **prospective** event with an effective date. It never rewrites history.

```
1. Require: effective_date, reason, approver, and permission inv.method.change
2. Refuse if effective_date is in a closed period
3. Rebase at the effective date:
     carried_value = current reported value            (unchanged by the change)
     new_rate      = carried_value ÷ qty_on_hand       (for averaging methods)
4. Post no ledger entry at the change date — total value is unchanged
5. Record an audit event: previous method, new method, effective date, approver, reason
6. Value every movement from effective_date onward with the new method
7. Produce a comparison report: value under old vs new method for the first period
```

Worked example: 10 units under FIFO with layers 5 @ 120 and 5 @ 130 = 1 250.0000. Change to moving average effective 1 December → new rate 125.000000. An issue of 4 units on 2 December values at **500.0000**; under FIFO it would have been 4 × 120 = 480.0000. The 20.0000 difference is not "lost" — it stays in closing stock: 6 units at 750.0000 (6 × 125.000000) against 770.0000 under FIFO (1 × 120 + 5 × 130), and the comparison report states the difference explicitly.

### 9.7 Acceptance criteria — valuation

| ID | Criterion |
|:--|:--|
| `AC-VAL-01` | For every item and period: opening + receipts − issues = closing, in both quantity and value, to 4 decimals |
| `AC-VAL-02` | Each method reproduces an independently derived expected value for a fixed fixture (not a Tally-produced value) |
| `AC-VAL-03` | FIFO and LIFO consume layers in the documented order under backdated receipts |
| `AC-VAL-04` | Reference-price methods never produce a negative closing value; the surplus is posted and visible |
| `AC-VAL-05` | A negative-stock issue is settled on the next receipt and the difference is posted once |
| `AC-VAL-06` | A method change from date D leaves every movement before D unchanged and revalues only from D |
| `AC-VAL-07` | A method change writes exactly one audit event with previous method, new method, approver and reason |

---

## 10. Manufacturing

### 10.1 BOM model

A BOM is `(output item, output qty, revision) → components[] + additional costs[] + scrap`.

| Element | Fields |
|:--|:--|
| Component | item, qty, unit, wastage %, optional substitute group |
| Additional cost | description, amount or rate, absorption basis (per output unit / per component qty / lump sum) |
| Scrap | item, expected qty per output qty, expected rate |
| Revision | monotonic; orders pin a revision so a later BOM edit cannot change a posted run |

### 10.2 Consumption computation

```
scale            = output_qty ÷ bom_output_qty
qty_required(c)  = round4(bom_qty(c) × scale × (1 + wastage(c) ÷ 100))
```

Consumption is computed in the component's **base unit**, then presented in the entered unit (§8.1). The scaling factor is applied once; it is never applied again on the produced quantity.

### 10.3 Cost build

```
material_cost  = Σ (qty_consumed(c) × issue_rate(c))        // issue rate from §9
additional     = Σ absorption(basis)                         // labour, machine, overhead
scrap_credit   = Σ (scrap_qty × scrap_rate)
net_cost       = material_cost + additional − scrap_credit
unit_cost      = round6(net_cost ÷ output_qty)               // 6 dp for the rate
output_value   = round4(unit_cost × output_qty)              // residual to net_cost
```

`output_value` is computed as the residual (§9.3) where a rounding difference exists, so the WIP account closes to zero exactly.

### 10.4 Unit-aware reconciliation (`REQ-MFG-006`)

Quantity and cost are reconciled **in unit classes**, not merely in numbers:

```
For each unit class u (mass, count, volume, length):
    consumed_u = Σ qty_consumed(component) where unit class = u    (in base unit)
    produced_u = output_qty × nominal_content(output) where class = u
    variance_u = produced_u − consumed_u
```

`nominal_content` is the quantity of class `u` that one output unit is declared to contain (e.g. 100 g per Pcs). If the item declares no content for a class, no variance is computed for that class — the engine never invents a conversion.

| Variance | Treatment |
|:--|:--|
| Within tolerance (config, default 0) | Absorbed into output value |
| Material variance | Posted to a material-variance expense; consumed cost is **not** silently inflated |
| Unit-class mismatch (e.g. Kg consumed, Pcs produced, no declared content) | Refused at BOM validation — a BOM that cannot be unit-reconciled is not a valid BOM |

### 10.5 Worked example — clean run

BOM: 1 Kg → 10 Pcs, no wastage. Produce 20 Pcs. Consumption = 2 Kg × issue rate 110 = **220.0000**. Additional labour **120.0000**. Scrap 4 Pcs @ 5 = **20.0000** credit.

| Line | Dr | Cr |
|:--|--:|--:|
| WIP — material | 220.0000 | |
| WIP — labour | 120.0000 | |
| Inventory — component 2 Kg | | 220.0000 |
| Labour absorption | | 120.0000 |
| Scrap inventory (4 Pcs) | 20.0000 | |
| WIP — scrap credit | | 20.0000 |
| **Finished goods (20 Pcs)** | **320.0000** | |
| WIP — finished | | 320.0000 |

Net cost 220 + 120 − 20 = **320.0000** → unit cost **16.000000**/Pcs. Unit check: 2 000 g consumed = 20 × 100 g declared → variance 0.

### 10.6 Worked example — material variance

Issue 2.1 Kg instead of 2.0 Kg. Material cost = 231.0000. Unit variance = 2 100 − 2 000 = **+100 g** → cost variance **11.0000**.

| Treatment | Value |
|:--|--:|
| Capitalised into output (wrong) | 231 + 120 − 20 = 331 → 16.550000/Pcs |
| **Material variance to expense (adopted)** | output stays **16.000000**/Pcs; 11.0000 posts to material variance |

The second is adopted: capitalising an excess consumption into stock overstates inventory and defers the loss indefinitely. `AC-MFG-03` asserts it.

### 10.7 Acceptance criteria — manufacturing

| ID | Criteria |
|:--|:--|
| `AC-MFG-01` | A run reproduces `consumed + scrap = produced` in every declared unit class |
| `AC-MFG-02` | WIP closes to zero after the finished-goods receipt, to 4 decimals |
| `AC-MFG-03` | Excess consumption posts to variance, never into finished-goods cost |
| `AC-MFG-04` | A BOM without a declared unit class for a consumed/produced class is refused at validation |
| `AC-MFG-05` | Editing a BOM does not alter any already-posted run (revision pinning) |

---

## 11. Job Work

### 11.1 Out — material sent to a job worker

Ownership never transfers. Components move to a **job-worker godown**: still owned, still valued, no ledger effect on issue. Component tracking records who holds what, since when.

```
with_worker(component) = Σ issued − Σ consumed − Σ returned − Σ scrapped
```

### 11.2 In — finished goods received back

```
material_cost(received) = Σ (component issue_rate × component consumed)
job_charge             = Σ (job_rate × received_qty or × component qty per contract)
output_value           = round4(material_cost + job_charge)
unit_cost              = round6(output_value ÷ received_qty)
```

### 11.3 Reconciliation identity

```
issued_value = value(consumed into output) + value(returned) + value(scrapped) + value(still with worker) + variance
```

The variance term exists because scrap is usually valued lower than the issued rate. It must be posted, not absorbed — an unposted residue is stock that exists on paper only.

### 11.4 Statutory age

Every open job-work issue carries `days_outstanding = today − issue_date`, driving the 1-year / 3-year deemed-supply computation required by `REQ-TAX-009`. The engine exposes the age; the tax engine decides the consequence.

### 11.5 Worked example

Issue 100 Pcs @ 10 = 1 000.0000 to worker W. Receive 95 finished, 3 scrapped (valued 2.0000 each), 2 still with the worker. Job charge ₹5/Pcs.

| Component | Value |
|:--|--:|
| Issued | 1 000.0000 |
| Consumed into 95 Pcs (95 × 10) | 950.0000 |
| Scrap returned (3 × 2) | 6.0000 |
| Still with worker (2 × 10) | 20.0000 |
| **Variance to scrap loss** | **24.0000** |

Finished value = 950 + (95 × 5) = 1 425.0000 → **15.000000**/Pcs.
Check: 950 + 6 + 20 + 24 = 1 000.0000 ✔ (the 24.0000 is the 3 × (10 − 2) shortfall on scrap, posted once, visible, and attributable to the worker).

### 11.6 Acceptance criteria — job work

| ID | Criterion |
|:--|:--|
| `AC-JOB-01` | Issued = consumed + returned + scrapped + with-worker + posted variance, for every worker and component |
| `AC-JOB-02` | Material at a job worker is visible in owned stock value and in the with-worker register |
| `AC-JOB-03` | Customer-owned material (job work in) never enters owned stock value or the balance sheet |
| `AC-JOB-04` | Ageing is computed from issue date and exposed to the tax engine |
| `AC-JOB-05` | A scrap shortfall is posted to a named account, never absorbed silently |

---

## 12. Order Processing and Fulfilment

### 12.1 Line identity

```
outstanding(line) = ordered − fulfilled − closed        (never negative)
fulfilled         = Σ delivered/invoiced against the line
```

Fulfilment is recorded by notes and invoices that **reference the order line**, not by matching descriptions or dates.

### 12.2 Note semantics

| Document | Effect on order | Stock | Ledger |
|:--|:--|:--|:--|
| Delivery note | fulfils (provisional) | out | none (bills-to-make) |
| Receipt note | fulfils (provisional) | in | none (bills-to-come) |
| Invoice against order | fulfils (final) | out/in | full posting |
| Rejection out | reverses a receipt | out (back to supplier) | none |
| Rejection in | reverses a delivery | in (returned) | adjustment |

A note and its invoice cannot both fulfil the same quantity — the order line tracks which document currently owns the fulfilments, and invoicing converts a provisional fulfilment rather than adding a second one.

### 12.3 State machine

```
Open → Partially fulfilled → Fulfilled
  \→ Pre-closed (any state, with reason)
  \→ Cancelled (only while no fulfilment exists)
```

Pre-closure requires a reason, an approver and a permission; it sets `closed = outstanding` and records why. A pre-closed order is reportable separately from a fulfilled one — the distinction between "we got what we ordered" and "we gave up" is commercially important.

### 12.4 Worked example

Sales order SO-001: 48 Pcs.

| Step | Doc | Ordered | Fulfilled | Closed | Outstanding |
|:--|:--|--:|--:|--:|--:|
| 1 | Order | 48 | 0 | 0 | 48 |
| 2 | Delivery note 40 | 48 | 40 | 0 | 8 |
| 3 | Rejection in 2 | 48 | 38 | 0 | 10 |
| 4 | Invoice 38 | 48 | 38 | 0 | 10 |
| 5 | Pre-close 10, reason "short supply" | 48 | 38 | 10 | 0 |

At every row the identity holds: 48 = fulfilled + closed + outstanding.

### 12.5 Acceptance criteria — orders

| ID | Criterion |
|:--|:--|
| `AC-ORD-01` | ordered = fulfilled + closed + outstanding, for every line after every operation |
| `AC-ORD-02` | A note and its invoice never double-count a fulfilment |
| `AC-ORD-03` | Rejection reversals restore the order position exactly |
| `AC-ORD-04` | Pre-closure requires reason and approver and is reported separately from fulfilment |
| `AC-ORD-05` | Cancellation is refused once any fulfilment exists |

---

## 13. Inventory to Accounting Integration

### 13.1 Movement to posting map

| Movement | Debit | Credit |
|:--|:--|:--|
| Purchase receipt | Inventory | Creditor |
| Sale issue | COGS | Inventory |
| Godown transfer | — | — |
| Physical shortage | Stock loss (or variance) | Inventory |
| Physical excess | Inventory | Stock gain |
| Manufacturing issue | WIP | Inventory |
| Finished receipt | Inventory | WIP |
| Job-work issue / return | — (location change) / WIP | — / (as §11.2) |
| Negative-layer settlement | Inventory / price difference | Inventory |

### 13.2 Perpetual versus periodic truth

Under V01–V03 (perpetual methods) COGS is known at posting time and the movement posts both halves atomically.

Under V04–V05 (periodic methods) the issue value at posting is provisional; a period-close adjustment trues it up:

```
period_value   = opening_value + Σ receipts_value
provisional    = Σ issue_value posted during the period
final_issue    = round4(period_value × issues_qty ÷ (issues_qty + closing_qty))
adjustment     = final_issue − provisional        → COGS (or stock adjustment)
closing_value  = period_value − final_issue
```

The adjustment is a single, auditable voucher per item per period — never a silent rewrite of the postings.

### 13.3 Acceptance criteria — integration

| ID | Criterion |
|:--|:--|
| `AC-INT-01` | On-hand value in the balance sheet equals the stock summary to 4 decimals at any period end |
| `AC-INT-02` | A stock movement and its ledger effect commit in one transaction or neither |
| `AC-INT-03` | Periodic-method true-up is one visible voucher per item per period, and closing value = period value − final issue |
| `AC-INT-04` | Cancelling a stock-affecting voucher reverses both quantity and value, leaving no residue in WIP or COGS |

---

## 14. Transaction Boundaries and Concurrency

### 14.1 One command, one transaction

Every engine operation runs inside the single unit of work defined in `02-SYSTEM-ARCHITECTURE` §7.1. The engine never opens, commits or rolls back a transaction; it receives the ambient one.

| Inside the transaction | Outside the transaction |
|:--|:--|
| Voucher and lines, versions | Report projection refresh |
| Stock movements and layers | Document rendering and dispatch |
| Tax determination (via `ITaxPolicy`) | Webhooks and notifications |
| Valuation (via `IInventoryValuation`) | Audit archival export |
| Bill and cost allocations | Search index updates |
| Audit delta | — |
| Document-number allocation | — |
| Idempotency record | — |

### 14.2 Lock discipline

Deadlocks in an accounting engine come from two operators posting the same item and the same ledgers in opposite orders. The engine therefore acquires locks in a **fixed hierarchy**:

```
1. company (shared)
2. period (shared unless locking)
3. document number range (exclusive, brief)
4. ledgers, ascending ULID
5. items, ascending ULID
6. valuation layers, per item, ascending receipt sequence
```

Nothing acquires a lower-numbered lock while holding a higher-numbered one. This is a design rule, not a convention: a lock acquired out of order is a code-review defect and is asserted by the integration test that posts two opposite-direction transactions concurrently.

### 14.3 Isolation choices

| Operation | Isolation | Rationale |
|:--|:--|:--|
| Voucher posting | read committed + row locks on touched balances | shortest lock, no lost update |
| Valuation issue (per item) | **serialised per item** (advisory lock or `FOR UPDATE` on the item's valuation state) | layer consumption is order-dependent and cannot interleave |
| Master alteration | optimistic (`version`) | conflicts surface as a retry, not a block |
| Statement reads | repeatable read / snapshot | a statement must not see half a period |
| Imports | batch-scoped serialisation | prevents two imports interleaving numbers |

### 14.4 SPI purity

`ITaxPolicy` and `IInventoryValuation` execute inside the caller's transaction and must be side-effect free apart from their own persisted state (`tax_determination`, movement value). They may not: open a transaction, call a second module's facade, publish events, or perform I/O. An architecture test asserts that no SPI implementation references `IDbContextTransaction` or another module's project.

### 14.5 Concurrency acceptance criteria

| ID | Criterion |
|:--|:--|
| `AC-TX-01` | Two concurrent issues of the same item never consume the same layer quantity |
| `AC-TX-02` | Two opposite-direction postings touching the same ledgers complete without deadlock, or one retries cleanly |
| `AC-TX-03` | A forced failure at any step leaves no voucher, no movement, no layer change, no audit row |
| `AC-TX-04` | The same command replayed concurrently produces exactly one effect |

---

## 15. End-to-End Worked Example

One company, six documents, checked to the trial balance.

| # | Document | Calculation |
|:--|:--|:--|
| 1 | Capital introduced | Bank Dr 100 000.0000 / Capital Cr 100 000.0000 |
| 2 | Purchase 10 Kg @ 110, GST 18% intrastate | Inventory Dr 1 100.0000; input CGST 99.0000; input SGST 99.0000; Creditor Cr 1 298.0000 |
| 3 | Labour paid, then manufacturing: 2 Kg → 20 Pcs, labour 120, scrap 4 Pcs @ 5 | WIP Dr 220 (2 Kg @ 110) + Dr 120 (labour); Bank Cr 120 (labour paid); scrap Dr 20; WIP Cr 20 → FG Dr 320 for 20 Pcs (unit cost 16.000000) |
| 4 | Sale 15 Pcs @ 30, GST 18% | Sales Cr 450.0000; output CGST 40.5000; output SGST 40.5000; Debtor Dr 531.0000; COGS Dr 240.0000; Inventory Cr 240.0000 |
| 5 | Receipt from customer | Bank Dr 531.0000; Debtor Cr 531.0000 |
| 6 | Payment to supplier | Creditor Dr 1 298.0000; Bank Cr 1 298.0000 |

**Trial balance after all six**

| Ledger | Dr | Cr |
|:--|--:|--:|
| Bank | 99 113.0000 | |
| Inventory — raw material (8 Kg @ 110) | 880.0000 | |
| Inventory — finished (5 Pcs @ 16) | 80.0000 | |
| Inventory — scrap (4 Pcs @ 5) | 20.0000 | |
| Input CGST | 99.0000 | |
| Input SGST | 99.0000 | |
| COGS | 240.0000 | |
| Capital | | 100 000.0000 |
| Sales | | 450.0000 |
| Output CGST | | 40.5000 |
| Output SGST | | 40.5000 |
| **Total** | **100 531.0000** | **100 531.0000** |

**Checks**

| Check | Result |
|:--|:--|
| Σ Dr = Σ Cr | 100 531.0000 = 100 531.0000 ✔ |
| Balance sheet | Assets (bank 99 113 + inventory 980 + net tax 117) = 100 210 = capital 100 000 + profit 210 ✔ |
| P&L | Sales 450 − COGS 240 = **210.0000** ✔ |
| Inventory value conservation | 1 220 in (1 100 purchased + 120 labour) − 240 out = **980.0000** ✔ |
| WIP | 340 in − 320 out − 20 scrap credit = **0.0000** ✔ |
| Stock quantities | RM 10 − 2 = 8 Kg; FG 20 − 15 = 5 Pcs; scrap 4 Pcs ✔ |

---

## 16. Acceptance Summary

Every criterion above is executable without TallyPrime, and none of them asserts parity with Tally behaviour — they assert internal correctness against independently derived expected values.

| Engine | Criteria | Requirements proven |
|:--|--:|:--|
| Double-entry posting | `AC-ACC-01`…`06` | `REQ-ACC-001`…`005`, `NFR-INT-01/05` |
| Voucher lifecycle | `AC-LIF-01`…`06` | `REQ-ACC-006`…`013`, `019` |
| Bill-wise settlement | `AC-BIL-01`…`05` | `REQ-ACC-014` |
| Cost centres | `AC-CST-01`…`04` | `REQ-ACC-015` |
| Multi-currency | `AC-CUR-01`…`04` | `REQ-ACC-017` |
| Inventory core | `AC-INV-01`…`05` | `REQ-INV-001`…`008`, `015` |
| Valuation | `AC-VAL-01`…`07` | `REQ-INV-009`, `016` |
| Manufacturing | `AC-MFG-01`…`05` | `REQ-MFG-001`, `002`, `006` |
| Job work | `AC-JOB-01`…`05` | `REQ-MFG-003`…`005` |
| Orders | `AC-ORD-01`…`05` | `REQ-ORD-001`…`005` |
| Integration | `AC-INT-01`…`04` | `REQ-INV-013`, `NFR-INT-01` |
| Concurrency | `AC-TX-01`…`04` | `NFR-DAT-02`, `REQ-API-003` |

### 16.1 Fixtures required before implementation

| Fixture | Purpose | Gate |
|:--|:--|:--|
| 14-method valuation set with independently computed expected values | Prove `AC-VAL-02` | `DG-03`, `VAL-15` |
| Layer-consumption set with backdated receipts | Prove `AC-VAL-03` | `DG-03` |
| Negative-stock and settlement set | Prove `AC-VAL-05` | — |
| Method-change set | Prove `AC-VAL-06/07` | `DG-03` |
| Unit-class manufacturing set (Kg→Pcs with declared content) | Prove `AC-MFG-01/04` | — |
| Job-work reconciliation set | Prove `AC-JOB-01` | — |
| Order lifecycle set | Prove `AC-ORD-01`…`05` | — |

---

## 17. Open Design Items

| # | Item | Owner decision needed | Default until decided |
|:--|:--|:--|:--|
| `O-01` | Default valuation method for new items | Company-level default (V14 → which concrete method) | V03 moving average |
| `O-02` | Negative-stock default policy | `warn` vs `block` | `warn` |
| `O-03` | Periodic-method true-up frequency (V04/V05) | per period end only, or on demand | period end, one voucher per item |
| `O-04` | Scrap valuation basis in job work | expected rate vs realised net realisable value | expected rate per BOM/contract |
| `O-05` | `nominal_content` source for unit-class reconciliation | item master field, or BOM declaration | BOM declaration |
| `O-06` | Rounded display currency (2 dp) localisation | per company | company base currency, 2 dp |

None of these blocks design or implementation: each has a working default stated above, and each is reversible by configuration rather than by migration.

---

*End of `FINVIA-PHASE3.2-CORE-ENGINE-v1.0`. Logical design only; no physical schema, no code. Database design (`03-*`) must satisfy these contracts, not redefine them.*
