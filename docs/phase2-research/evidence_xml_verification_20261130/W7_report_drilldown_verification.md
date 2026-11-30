# W7 Representative Report Drill-Down Verification

**Target**: Finvia Test Company 2 (`100002`)  
**Method**: XML HTTP Interface (`http://127.0.0.1:9005`)  
**Status**: Verified across all 4 drill-down tiers against live XML evidence files.

---

## 1. 4-Tier Drill-Down Hierarchy (Indirect Expenses & Payroll)

```
[Tier 1: Balance Sheet / P&L]
   └─ Profit & Loss / Trial Balance -> Indirect Expenses = ₹117,118.30 Dr
      Evidence: docs/phase2-research/evidence_xml_verification_20261130/W6_trial_balance_final.xml
        │
        ▼
[Tier 2: Group Summary / Trial Balance]
   └─ Report: Group Summary -> Group: Indirect Expenses
        ├─ Ledger: Basic Pay = ₹83,655.92 Dr
        └─ Ledger: HRA       = ₹33,462.38 Dr
      Evidence: docs/phase2-research/evidence_xml_verification_20261130/W7_indirect_expenses_group_summary.xml
        │
        ▼
[Tier 3: Account Register / Ledger Vouchers]
   └─ Report: Ledger Vouchers -> Ledger: Basic Pay
        ├─ Vch #1 (01-May-2026): Pyrl | Account: Finvia Bank | Dr: ₹43,333.34
        └─ Vch #2 (31-Jul-2026): Pyrl | Account: Cash        | Dr: ₹40,322.58
      Evidence: docs/phase2-research/evidence_xml_verification_20261130/W7_basic_pay_ledger_vouchers.xml
        │
        ▼
[Tier 4: Voucher & Cost Category Breakdown]
   └─ Voucher #2 (31-Jul-2026, Auto Fill, 25/31 Days Attendance)
        ├─ Employee: Rajesh Kumar
        │    ├─ Basic Pay: ₹20,161.29 (Dr)
        │    └─ HRA:       ₹8,064.52 (Dr)
        ├─ Employee: Suresh Sharma
        │    ├─ Basic Pay: ₹20,161.29 (Dr)
        │    └─ HRA:       ₹8,064.52 (Dr)
        └─ Payout Ledger: Cash = ₹56,451.62 (Cr)
      Evidence: docs/phase2-research/evidence_xml_verification_20261130/W6_payroll_autofill_voucher_actual.xml
```

---

## 2. 4-Tier Drill-Down Hierarchy (Sales & Inventory)

```
[Tier 1: Balance Sheet / P&L]
   └─ Sales Accounts = ₹40,620.00 Cr
      Evidence: docs/phase2-research/evidence_xml_verification_20261130/W6_trial_balance_final.xml
        │
        ▼
[Tier 2: Trial Balance / Subsidiary Ledger]
   └─ Sundry Debtors -> Gujarat Containers Corp = ₹9,984.00 Dr (includes ₹1,000 synthetic sale)
   └─ Stock Summary  -> Moulded Plastic Container = 90 Pcs (reduced from 100 Pcs)
      Evidence: docs/phase2-research/evidence_xml_verification_20261130/W8_synthetic_sales_import_response.xml
        │
        ▼
[Tier 3: Account Register / Ledger Vouchers]
   └─ Report: Ledger Vouchers -> Ledger: Domestic Sales
        └─ Entry: Date: 1-Jul-26 | Party: Gujarat Containers Corp | Type: Sale | Cr: ₹1,000.00
      Evidence: docs/phase2-research/evidence_xml_verification_20261130/W7_domestic_sales_ledger_vouchers.xml
        │
        ▼
[Tier 4: Transaction Breakdown]
   └─ Voucher: TEST-SALES-001 (01-Jul-2026)
        ├─ Item: Moulded Plastic Container | Qty: 10 Pcs @ ₹100.00/Pcs = ₹1,000.00
        ├─ Godown: Main Location | Batch: Primary Batch
        └─ Accounting Allocation: Domestic Sales = ₹1,000.00 Cr
      Evidence: docs/phase2-research/evidence_xml_verification_20261130/W8_synthetic_sales_voucher_imported.xml
```

---

## 3. Practical Drill-Down Ground Truth Findings for Finvia
1. **Group vs. Ledger Report Disambiguation**: In Tally XML, requesting `REPORTNAME=Ledger Vouchers` with a Group name (e.g., `Indirect Expenses`) returns an empty `<ENVELOPE></ENVELOPE>`. Finvia must query `REPORTNAME=Group Summary` with `GROUPNAME` for parent classifications (Tier 2), and `REPORTNAME=Ledger Vouchers` with `LEDGERNAME` for ledger endpoints (Tier 3).
2. **Negative Dr/Cr Encoding**: Tally XML exports debits in Group Summary and Ledger Vouchers as negative strings (e.g. `<DSPCLDRAMTA>-83655.92</DSPCLDRAMTA>`). Finvia's parsing pipeline must apply absolute values (`Math.abs()`) while checking the container element tag (`DSPCLDRAMT` vs. `DSPCLCRAMT`) to assign standard double-entry signs.
3. **Multi-Employee Aggregation**: When drill-down reaches Tier 4 on a Payroll voucher, cost allocations are encapsulated inside `<CATEGORYENTRY.LIST><EMPLOYEEENTRIES.LIST>` rather than flat `<ALLLEDGERENTRIES.LIST>`.
