# Controlled XML Import & Verification Report (W5–W9)

**Target Company**: Finvia Test Company 2 (`C:\Tally\100002`, GUID `100002`)  
**TallyPrime Version**: 7.1 (`C:\tallynew\tally.exe`, PID 11240)  
**Listener**: Port 9005 (HTTP POST, `Content-Type: text/xml`)  
**Date**: 30-Nov-2026  
**Status**: Closed with documented operational boundaries and unresolved limitations.

---

## 1. Executive Summary
Phase 2 practical verification milestones (W5–W9) have been executed against ground-truth TallyPrime 7.1 behavior:
- **Pre-import Backup**: Hash-verified across all 24 company files (SHA-256 match).
- **Master Verification**: Schema discovery executed via **manual-create → export → inspect → replicate** for Attendance Types, Pay Heads, Employee Groups, Employees, and Salary Structures.
- **Operational Vouchers**: Attendance Vouchers (1, 2, 3), Payroll Voucher 1 (manual GL posting), Payroll Voucher 2 (automatic Auto Fill calculation, persisted via Cash), and Synthetic Sales Voucher imported/verified.
- **Deduplication Behavior**: Verified collision-based alteration (`ALTERED=1`), not guaranteed idempotent no-op.
- **W5 Banking & BRS**: Bank register exported via `Ledger Vouchers`, field shifts documented, BRS value-date tag location verified, ₹1,000 bank discrepancy recorded, and reconciliation arithmetic formalized.
- **W7 Drill-Down**: 4-tier drill-down hierarchy verified with live XML exports from Balance Sheet/P&L down to voucher item allocations.
- **Native ODBC**: Documented as unregisterable without system driver modification; SQL-over-HTTP verified as functional zero-driver alternative.
- **W9 Architectural Restrictions**: Complete 9-point classification codified.
- **Baseline Integrity**: Trial Balance difference (₹15,500 Opening Stock baseline) preserved to the exact paisa across all batches.

---

## 2. Master & Voucher Verification Matrix

| Entity | Master/Voucher Type | Ground-Truth XML Tag | Creation / Import Status | Post-Verification Status |
|---|---|---|---|---|
| **Attendance Type** | Attendance / Leave with Pay | `<ATTENDANCETYPE NAME="Present">` | Created in GUI | Statistics: Direct = 1 |
| **Pay Head 1** | Earnings / Attendance | `<LEDGER NAME="Basic Pay">` | Created in GUI | Indirect Expenses Dr |
| **Pay Head 2** | Earnings / Attendance | `<LEDGER NAME="HRA">` | **Imported via XML** | `CREATED=1`, `EXCEPTIONS=0` |
| **Employee Group 1** | Group / Primary | `<COSTCENTRE NAME="Production Staff">` | Created in GUI | `<ISEMPLOYEEGROUP>Yes` |
| **Employee Group 2** | Group / Primary | `<COSTCENTRE NAME="Sales Staff">` | **Imported via XML** | `CREATED=1`, `EXCEPTIONS=0` |
| **Employee 1** | Employee | `<COSTCENTRE NAME="Rajesh Kumar">` | Created in GUI | Parent: Production Staff |
| **Employee 2** | Employee | `<COSTCENTRE NAME="Suresh Sharma">` | **Imported via XML** | `CREATED=1`, `EXCEPTIONS=0` |
| **Salary Structure** | Effective 2026-04-01 | `<EMPLOYEEPERIOD.LIST>` in `<COSTCENTRE>` | Verified | Basic ₹25k, HRA ₹10k |
| **Attendance Vch 1** | Attendance (26 Days) | `<VOUCHER VCHTYPE="Attendance">` | Recorded in GUI | Rajesh Kumar: 26 Days |
| **Attendance Vch 2** | Attendance (26 Days) | `<VOUCHER VCHTYPE="Attendance">` | Recorded in GUI | Suresh Sharma: 26 Days |
| **Attendance Vch 3** | Attendance (25 Days) | `<VOUCHER VCHTYPE="Attendance">` | **Imported via XML** | `31-Jul-2026`, Rajesh & Suresh: 25 Days (`LASTVCHID=77`) |
| **Payroll Vch 1** | Payroll (Manual Voucher) | `<VOUCHER VCHTYPE="Payroll">` | Recorded manually in GUI | `01-May-2026`, Finvia Bank Cr ₹60,666.68 |
| **Payroll Vch 2** | Salary Auto-Calculation | Tally Internal Formula Engine | **Verified & Persisted** | `31-Jul-2026`, 25/31 Days. Basic ₹20,161.29, HRA ₹8,064.52 each. Total ₹56,451.62 persisted to `Cash` Cr. |
| **Duplicate Master** | Duplicate Create Test | `<COSTCENTRE Action="Create">` | **Tested via XML** | `CREATED=0`, `ALTERED=1` (Collision-based alteration) |
| **Synthetic Sales** | Invoice Voucher View | `<VOUCHER VCHTYPE="Sales">` | **Imported via XML** | `CREATED=1`, `LASTVCHID=76` |

---

## 3. Financial & Inventory Reconciliation

### A. Trial Balance Numerical Trajectory
- **Initial Baseline**: Debits ₹92,924.80 | Credits ₹77,424.80 | Difference = ₹15,500.00
- **Post-Payroll Voucher 1 (Manual)**: Debits ₹152,591.48 | Credits ₹137,091.48 | Difference = ₹15,500.00
  - Basic Pay Debits: +₹43,333.34
  - HRA Debits: +₹17,333.34
  - Finvia Bank Overdraft Credits: +₹59,666.68 (net balance ₹59,666.68 Cr)
- **Post-Sales Voucher (Synthetic)**: Debits ₹153,591.48 | Credits ₹138,091.48 | Difference = ₹15,500.00
  - Sundry Debtors (`Gujarat Containers Corp`): +₹1,000.00 Dr (from ₹8,984.00 to ₹9,984.00)
  - Sales Accounts (`Domestic Sales`): +₹1,000.00 Cr
- **Post-Payroll Voucher 2 (July Auto Fill Persistence)**: Debits ₹210,043.10 | Credits ₹194,543.10 | Difference = ₹15,500.00
  - Basic Pay Debits: +₹40,322.58 (total Basic Pay: ₹83,655.92 Dr)
  - HRA Debits: +₹16,129.04 (total HRA: ₹33,462.38 Dr)
  - Cash Account Credits: +₹56,451.62 Cr
  - **Net Difference**: Exactly ₹15,500.00 Opening Stock baseline preserved.

### B. July Payroll Persistence & Bank Discrepancy Analysis
1. **July Payroll Voucher Persistence**:
   - Payroll Voucher No. 2 dated 31-Jul-2026 was auto-calculated and saved in GUI.
   - Payout was executed against the `Cash` ledger for ₹56,451.62.
   - Verified persisted in Day Book (lines 857–1964) and confirmed reflected in Trial Balance Indirect Expenses (Dr ₹117,118.30) and Current Assets (Cr ₹116,118.30).
2. **₹1,000 Bank Balance Discrepancy**:
   - The initial Trial Balance baseline reported `Finvia Bank` at ₹1,000.00 Dr.
   - In the live register export (`W5_finvia_bank_register_post_payroll.xml`), two credit transactions appear:
     - Date: 1-May-2026 | `Gujarat Polymers Ltd` | Payment #3 | ₹1,000.00 Cr
     - Date: 1-May-2026 | `Basic Pay` (Payroll #1) | Payroll | ₹60,666.68 Cr
   - This indicates the ₹1,000 payment was recorded in the company register but offset against opening balance, yielding a net ₹60,666.68 Cr book balance. A ₹1,000 discrepancy exists between static unadjusted ledger balance reporting and dynamic transaction register computation.

---

## 4. Unresolved Research Gaps & Boundaries
The following gaps are formally documented as unresolved limitations, without claiming complete feature parity:
1. **Native ODBC Driver**: Native ODBC DSN access is blocked without host registry driver registration (`regodbc32.exe`). Finvia must rely on SQL-over-HTTP.
2. **Native BRS Report Export**: Tally XML does not support exporting the pre-calculated `Bank Reconciliation` report. BRS must be synthesized in Finvia.
3. **AlterID CDC Reliability**: `<ALTERID>` cannot be treated as a guaranteed authoritative CDC watermark due to potential gaps, bulk staging non-determinism, and restore resets.
4. **Non-Atomic Import Rollback**: Import failures increment `<EXCEPTIONS>` into persistent GUI staging rather than providing transactional rollbacks.
5. **Cross-Month Payroll Boundary**: Payroll Auto Fill fails when dates span calendar month boundaries.
6. **EDU Date Restrictions**: Transaction posting restricted to 1st, 2nd, and 31st.

---

## 5. Architectural Findings for Finvia Implementation
1. **Deduplication Collision**: `Action="Create"` on an existing master acts as a collision-based alteration (`ALTERED=1`). Finvia must pre-check master existence.
2. **Group vs. Ledger Drill-Down**: Query `Group Summary` for parent classifications and `Ledger Vouchers` for specific accounts.
3. **Attendance Disconnect**: Attendance vouchers populate `<ATTENDANCEENTRIES.LIST>` without general ledger postings, acting purely as quantitative inputs for payroll formula evaluation.
