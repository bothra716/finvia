# W5 Practical Banking & BRS Verification Evidence

**Target**: Finvia Test Company 2 (`100002`)  
**Account**: `Finvia Bank` (`Bank Accounts`)  
**Method**: Live XML export (`http://127.0.0.1:9005`) and Trial Balance ledger reconciliation.

---

## 1. Bank Account & Instrument Profile
- **Ledger Name**: `Finvia Bank`
- **Parent Group**: `Bank Accounts`
- **Account Holder**: `Finvia Test Company 2`
- **IFSC / SWIFT Observed Field Shift**:
  - `BANKACCOUNTNUMBER`: empty on disk
  - `IFSCODE`: `50200012345` (account number string shifted into IFSC field)
  - `SWIFTCODE`: `DFC0000123` (IFSC string shifted into SWIFT field, missing leading 'H')
- **Cheque Book Configuration**:
  - Configured inside `<LEDMAILINGDETAILS.LIST>` with `<STATE>CHQ-BOOK-01</STATE>`
  - Book range: `100001` to `100050` (50 leaves)

---

## 2. Bank Register Live Export Verification
- **Evidence File**: `docs/phase2-research/evidence_xml_verification_20261130/W5_finvia_bank_register_post_payroll.xml`
- **Query Request**: `REPORTNAME=Ledger Vouchers`, `LEDGERNAME=Finvia Bank`, Date Range: `1-Apr-2026` to `31-Mar-2027`.
- **Observed Transaction Entries**:
  1. Date: `1-May-26` | Particulars: `Gujarat Polymers Ltd` | Type: `Pymt` | Amount: `₹1,000.00 Cr`
  2. Date: `1-May-26` | Particulars: `Basic Pay` (Payroll #1) | Type: `Pyrl` | Amount: `₹60,666.68 Cr`
- **Total Register Credits**: `₹61,666.68`
- **Account Position**: Starting from ₹1,000.00 Dr opening balance, net balance is `₹60,666.68 Cr` (Bank Overdraft). Note: Payroll Voucher #2 (31-Jul-2026 Auto Fill) was disbursed via `Cash` (`₹56,451.62 Cr`), leaving Finvia Bank position unaffected by Batch 4.

---

## 3. BRS Value-Date Persistence Ground Truth
- **XML Tag Location**: `<VOUCHER><ALLLEDGERENTRIES.LIST><BANKALLOCATIONS.LIST><RECONCILATIONDATE>`
- **Observed Tag Values**: All banking vouchers on disk (`Payment #3`, `Payment #4`, `Payroll #1`, etc.) persist empty tags `<RECONCILATIONDATE/>` when unreconciled.
- **Report Limitation**: Requesting `REPORTNAME=Bank Reconciliation` via XML returns:
  ```xml
  <LINEERROR>Could not find Report 'Bank Reconciliation'</LINEERROR>
  ```
  The TallyPrime 7.1 XML interface does not expose a native pre-calculated BRS report.
- **Finding**: Value-dates are persisted only when explicitly entered in GUI or imported with an 8-digit date (`YYYYMMDD`). When un-reconciled, Tally persists an empty tag.

---

## 4. Reconciliation Arithmetic Ground Truth for Finvia Engine
- **Reconciliation Equation**:
  ```
  Balance as per Company Books (Finvia Bank):   -₹60,666.68 (Cr / Overdraft)
  Add: Unpresented Cheques / Cheques Issued:
       Payment #3 (Gujarat Polymers):             +₹1,000.00
       Payroll #1 (Salary Disbursement):         +₹60,666.68
  Less: Uncredited Deposits / Cheques Received:
       (None pending in period)                       ₹0.00
  -------------------------------------------------------------
  Balance as per Bank Statement:                   ₹1,000.00 Dr (Opening Balance)
  ```
- **Finvia Engine Implementation Rule**:
  Because Tally's native BRS report is inaccessible via XML, Finvia must implement BRS synthetically:
  1. Query `REPORTNAME=Ledger Vouchers` for the bank ledger to extract all transaction lines and closing book balance.
  2. Extract `<BANKALLOCATIONS.LIST>` for each voucher to check `<RECONCILATIONDATE>`.
  3. Classify allocations where `<RECONCILATIONDATE>` is empty or `> statement_date` as reconciling items (timing differences).
