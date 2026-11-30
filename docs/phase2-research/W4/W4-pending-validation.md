# W4: Pending Statutory & Functional Validation Register

**Status**: Frozen for W4 Research Closure. Mandatory resolution required before Finvia Tax Engine Implementation.  
**Target Entity**: Finvia Test Company 2 (`C:\Tally\100002`)  
**Assessment Period**: AY 2027–28 (FY 2026–27)

---

## 1. Statutory Clarifications & Engine Validation Gaps

### GAP-W4-01: Configurable RCM on Plastic Scrap vs Official Legal Applicability
- **Empirical Observation**: TallyPrime permits setting `Applicable for Reverse Charge = Yes` on Stock Item `Plastic Scrap` (HSN 3915) and correctly routes inward vouchers to GSTR-3B Table 3.1(d) and enables Alt+J statutory adjustments.
- **Statutory Gap**:
  - Notification No. 06/2024-Central Tax (Rate) dated 08.10.2024 (effective 10.10.2024) specifically inserted Entry 8 under Section 9(3) for **Metal Scrap** (Chapters 72 to 81) supplied by unregistered persons to registered persons.
  - **Plastic Scrap (HSN 3915)** was **not** notified under Section 9(3). In general commercial practice, plastic scrap supplied by registered dealers is subject to **Forward Charge (18%)**.
  - Procurement of plastic scrap from unregistered persons can only attract RCM if specifically notified under Section 9(4).
- **Mandatory Tax Engine Rule**: The Finvia tax engine must **not** treat user-configurable RCM on scrap as proof of statutory mandate. The engine must evaluate RCM applicability strictly based on:
  1. Statutory HSN notification lists (e.g. metal scrap Ch. 72–81 vs plastic scrap Ch. 3915).
  2. Supplier GST registration type (Unregistered vs Regular).
  3. Effective gazette notification date range.

---

### GAP-W4-02: Goods Advance Exemption vs Taxable Service Advances
- **Empirical Observation**: Receipt voucher #4 was recorded with Bill-wise reference `Advance` from `Gujarat Containers Corp` for ₹2,000.00 and reflected in GSTR-1 Table 11A.
- **Statutory Gap**:
  - Under **Notification No. 66/2017-Central Tax dated 15.11.2017**, registered persons paying tax under Section 9 are **exempted from paying GST on advances received for supply of goods**.
  - Section 13(2) mandates GST payment on advance receipt **only for supply of services**.
- **Mandatory Tax Engine Rule**: The Finvia tax engine must differentiate between advances for goods and advances for services:
  1. Advances linked to goods orders must **not** generate tax liability at receipt (exempt per NN 66/2017-CT).
  2. Advances linked to service orders (or unlinked lumpsum advances) must accrue tax liability under GSTR-1 Table 11A and auto-reverse upon invoice adjustment under Table 11B.

---

### GAP-W4-03: Observed TDS/TCS Screen Structures vs Full Withholding Calculations
- **Empirical Observation**: Form 26Q (TDS) and Form 27EQ (TCS) return views, menu structures, voucher categorizations (32 included, 8 non-relevant, 0 uncertain), and Alt+J/Alt+S options were verified.
- **Functional Gap**:
  - TallyPrime's underlying TDS deduction calculation engine (auto-computing 1% for Individual/HUF contractors, 2% for corporate contractors, and enforcing single-contract threshold ₹30,000 / aggregate ₹1,00,000 under Section 194C / Income-tax Act 2025) was observed at menu and return levels, but individual statutory rate auto-split line items were not tested across all entity types.
  - Similarly, TCS collection under Section 206C (e.g. 0.1% on high-value sales or 1% on scrap) was observed at return structure level.
- **Mandatory Tax Engine Rule**: Finvia direct-tax module must implement:
  1. Entity classification logic (Individual/HUF vs Company/LLP/Firm).
  2. PAN validity check (higher rate of 20% under Section 206AA / new IT Act provisions if PAN is invalid/inoperative).
  3. Dynamic cumulative threshold tracking across financial year voucher sequences.

---

### GAP-W4-04: Offline Payload Generation vs Live Cloud Transmission
- **Empirical Observation**: e-Way Bill and e-Invoice screens, threshold filtering, and offline export options were observed.
- **Operational Limitation**: Direct real-time API transmission to NIC / IRP portals is restricted by TallyPrime Educational Edition and lack of live GSP production credentials.
- **Mandatory Tax Engine Rule**: Finvia must generate exact NIC-compliant offline JSON payloads (e-Way Bill Schema v1.04, e-Invoice Schema v1.1) and implement a mock sandbox integration gateway for automated testing.

---

### GAP-W4-05: Scope of Statutory Checkpoint Regression vs Full Automation Suite
- **Regression Audit Note**:
  - The 6 statutory checkpoints executed in `Run-WatcherRegression.ps1` (`REG-01` to `REG-06`) verify return consistency, ledger balances, and report drilldowns.
  - The historical automation test scripts (100+ scenario JSONs) cover exploratory edge cases, UI keystroke timing probes, and master alteration recovery dialogs.
  - The six core regression checkpoints represent the frozen statutory baseline for W4.

---

### GAP-W4-06: Database Concurrency, Semaphore State Locks & MAV Recovery
- **Empirical Observation**: During startup at 09:54:05 on 28-Nov-2026, TallyPrime crashed with `Software Exception c0000005 (Memory Access Violation)` while checking/loading `Finvia Test Company 2` (`C:\Tally\100002`), caused by stale/locked `.TSF` semaphore files following an abnormal automated process termination.
- **Architectural Requirement for Finvia**:
  1. Finvia's internal accounting and transactional database engine must enforce strict ACID guarantees with WAL (Write-Ahead Logging) or modern transactional MVCC.
  2. The database must eliminate single-process memory access violations by enforcing robust lock timeouts, connection pooling, and automatic recovery/rollback mechanisms so that an abnormal client disconnect or worker failure never corrupts company index states.

---

### GAP-W4-07: Date-Effective GST Registration History, Voucher-Date Tax Determination & Multi-Tier Classification
- **Empirical Observation**: During automatic GST calculation testing on `Finvia Test Company 2`, transactions dated between 1-Apr-2026 and 30-Jun-2026 (such as 1-May-2026) skipped automatic GST tax allocation and routed directly to bill-wise allocation. Manual inspection confirmed that the company's GST registration in TallyPrime was configured as 'Composition' effective from 1-Apr-2026, and converted to 'Regular' registration effective from 1-Jul-2026. On vouchers dated 1-Jul-2026 or later, TallyPrime's automatic GST calculation engine engages under the Regular scheme:
  - **Intrastate Sales Voucher #15 (1-Jul-2026)**: Gujarat Containers Corp under Gujarat Registration: 20 Boxes `Packing Box 24P` @ ₹65.00 = Taxable ₹1,300.00 -> Automatic CGST 9% (₹117.00) + Automatic SGST 9% (₹117.00) = ₹1,534.00, verified via Detailed Tax Analysis (`Local Sales - Taxable`, HSN 9503, 18%) and saved to Day Book.
  - **Interstate Sales Voucher #16 (1-Jul-2026)**: Maharashtra Branch under Gujarat Registration: 20 Boxes `Packing Box 24P` @ ₹65.00 = Taxable ₹1,300.00 -> Automatic IGST 18% (₹234.00) = ₹1,534.00, verified via Detailed Tax Analysis (`Interstate Sales - Taxable`, HSN 9503, 18%) and saved to Day Book.
  - **Fresh Intrastate Purchase Voucher #11 (1-Jul-2026)**: Gujarat Polymers Ltd under Gujarat Registration: 20 Boxes `Packing Box 24P` @ ₹65.00 = Taxable ₹1,300.00 -> Automatic CGST 9% (₹117.00) + Automatic SGST 9% (₹117.00) = ₹1,534.00, verified via Detailed Tax Analysis (`Local Purchase - Taxable`, HSN 9503, 18%) and saved to Day Book.
  - **Composition Scheme Revalidation Status**: Earlier April 2026 GST tests (such as Purchase #6 and Sales #5) were directly governed by the Composition scheme, explaining why taxes were manually recorded or suppressed by Tally. These earlier April tests are explicitly marked as *Requiring Revalidation under Regular Scheme / Confined to Composition Scheme Interval (1-Apr-2026 to 30-Jun-2026)*. Historical registration intervals are strictly preserved without retrospective modification.
  - **HSN Discrepancy Resolution (HSN 9503 vs HSN 3923)**: In earlier Sales #8, HSN was reported as 3923 because the voucher used ledger `Finvia Sales`, which had `Specify Details Here: HSN 3923` explicitly configured at the ledger level, overriding the stock item's HSN. In Intrastate Sales #15, Interstate Sales #16, and Purchase #11, the vouchers used `Domestic Sales` and `Domestic Purchase`, which have `Source of details: As per Company/Group` (no HSN override). Thus, Tally fell back to the stock item master `Packing Box 24P`, correctly reporting its true master HSN `9503`.
  - In multi-GSTIN configurations (Section 25(4) CGST Act), inward supply tax determination depends on the active voucher registration header (`F3: Company/Tax Registration`). Inward supply under Maharashtra registration from a Gujarat vendor automatically computes 18% IGST as an interstate inward supply; inward supply under Gujarat registration from a Gujarat vendor automatically computes 9% CGST + 9% SGST as an intrastate inward supply.
- **Statutory & Architectural Gap**:
  - A business may transition between GST registration schemes (e.g. Composition under Section 10 to Regular under Section 9, or vice-versa) or alter registration details with specific date-effective applicability.
  - Tax calculation engines must not use a static company-level registration type. The applicable tax regime (Composition vs Regular) and calculation behavior must be resolved dynamically based on the **voucher date** matching the date-effective registration period.
- **Mandatory Tax Engine Rule**: The Finvia tax engine must:
  1. Store date-effective GST registration history (Effective From date, Registration Type, GSTIN, State).
  2. Evaluate the transaction date of every voucher against the registration history intervals.
  3. Under Composition periods, suppress tax ledger line auto-calculation and enforce composition billing rules (e.g. Bill of Supply, no tax charged to customer, no ITC availed).
  4. Under Regular periods, dynamically engage statutory tax calculation (CGST/SGST/IGST) from item HSN and rate masters.
  5. Respect hierarchical statutory precedence: Ledger-level HSN/Tax specifications override stock item master specifications; where ledger details are set to 'As per Company/Group', fallback to Stock Item Master HSN/Rate.

---

## 2. Freeze Status
- **W1 (Accounting Core)**: Frozen & Approved.
- **W2 (Inventory & Orders)**: Frozen & Approved.
- **W3 (Cost Centers & Manufacturing)**: Frozen & Approved.
- **W4 (Statutory GST & Direct Tax)**: Frozen & Formally Approved for research closure with documented limitations.
  - Core statutory regression checks: 6/6 PASSED (`docs/phase2-research/W4/logs/W4_regression_suite_results.log`).
  - Cross-workstream comprehensive regression: Pending full demonstration across all prior modules (W1-W4) in consolidated suite.
  - Entity backup preserved: `docs/phase2-research/backups/100002_post_W4_closure.zip`.
