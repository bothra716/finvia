# W5: Banking, Payments and Bank Reconciliation — Research & Test Plan

**Workstream**: W5 (Banking, Payments and Bank Reconciliation)  
**Target Entity**: Finvia Test Company 2 (`C:\Tally\100002`, PID: 12300)  
**Tally Executable**: `C:\tallynew\tally.exe` (Educational Edition)  
**Protocol**: Non-intrusive interactive desktop watcher queue (`queue.json` -> `queue_result.json`)  
**Safety Protocol**: Strictly synthetic banking data; zero real financial credentials, zero live external API transmissions; preserved historical checkpoints (W1–W4).

---

## 1. Scope & Research Objectives

The purpose of Workstream W5 is to reverse-engineer and document the end-to-end architecture, transaction lifecycle, and data structures of TallyPrime's Banking and Bank Reconciliation system. The research is divided into 10 core areas:

1. **Bank Ledger Creation & Configuration**:
   - Master fields: Account Number, IFS Code, Swift Code, Bank Name, Branch, Currency.
   - BRS Configuration: Enable auto-reconciliation, reconciliation format selection.
   - Cheque Book Configuration: Range naming, starting/ending cheque numbers, leaf count, duplicate detection.
   - e-Payments & Cheque Printing Configuration: Dimensions, payee printing alignment, electronic transfer setup.

2. **Bank Allocations in Vouchers (Receipt, Payment, Contra)**:
   - Transaction Types: `Cheque/DD`, `e-Fund Transfer`, `Electronic Cheque`, `Electronic DD/PO`, `Card`, `Others`.
   - Allocation fields: Instrument Number, Instrument Date, Bank Name, Transfer Mode, Favouring Name, Remarks.
   - Flow mechanics: Sub-form invocation, Enter-key navigation, validation rules.

3. **Cheque Printing & Cheque Book Management**:
   - Leaf state model: `Available`, `Unused`, `Used`, `Cancelled`, `Post-Dated`, `Out of Period`.
   - Status alteration: `Alt+S (Alter Status)` without accounting vouchers.
   - Cheque Register hierarchy: Bank Summary -> Cheque Range Register -> Instrument-Wise leaf views.

4. **Bank Statement Import & Supported Formats**:
   - Statement formats: MT940, Excel (.xlsx/.xls), CSV, XML (CamT.053 / OFX).
   - Ingestion workflow: `Gateway -> Banking -> Imported Bank Data` and BRS Statement Import.
   - File parsing constraints and header mapping.

5. **Automatic & Manual Bank Reconciliation (BRS)**:
   - Manual value-date entry: Recording Bank Dates against book transactions.
   - Summary math:
     $$\text{Balance as per Bank} = \text{Book Balance} + \text{Unpresented Cheques} - \text{Uncredited Deposits}$$
   - Clearing dates verification, audit trails, and reconciliation persistence.

6. **Partial Matches, Unmatched Transactions & Opening Reconciliation**:
   - `Opening BRS` (`Alt+H`): Recording uncleared items prior to books beginning (`31-Mar-2026`) without impacting General Ledger / Trial Balance.
   - Handling amount discrepancies, partial clearings, and stale cheques.

7. **Bank Charges, Interest & Direct Bank Transactions**:
   - Direct debits (bank charges, processing fees) appearing on statement.
   - Direct credits (interest credited, dividend receipts).
   - In-situ voucher creation via `Alt+J: Create Voucher` within BRS screen.

8. **Payment Advice & Electronic Payment Workflows**:
   - Vendor payment advice generation (`Gateway -> Banking -> Payment Advice`).
   - Multi-voucher consolidation per vendor, printing and email layouts.
   - Offline e-payments file generation (encrypted CSV / XML format).

9. **Banking Reports & Reconciliation Statements**:
   - Cheque Register (`Banking -> Cheque Register`).
   - Post-Dated Summary (`Banking -> Post-dated Summary`) with monthly realization matrices.
   - Deposit Slips (`Banking -> Deposit Slip` for Cheque and Cash with denomination breakdown).
   - Bank Reconciliation Statement (`Banking -> Bank Reconciliation`).

10. **Educational Edition Limitations**:
    - Live net-banking API and TSS connected services restrictions.
    - Transaction date restriction (1st, 2nd, 31st) vs unrestricted BRS Bank Date entry.

---

## 2. Test Scenarios & Execution Matrix

| Test ID | Area | Scenario Description | Target Screen / Vch | Verification Artifact |
|:---|:---|:---|:---|:---|
| **W5-SCEN-01** | Bank Ledger & Config | Inspect & verify `Finvia Bank` ledger, IFS code, account number, cheque books | Ledger Alteration | `W5_01_finvia_bank_alter_screen` |
| **W5-SCEN-02** | Contra Voucher | Record cash deposit into bank (Contra F4) ₹2,000 with denomination details | Contra (F4) | `W5_contra_cash_deposit_saved` |
| **W5-SCEN-03** | Bank Allocations | Verify payment voucher (F5) with cheque allocation, instrument number, favouring name | Payment (F5) | `W5_payment_cheque_allocated` |
| **W5-SCEN-04** | Cheque Register | Verify leaf state breakdown (Available, Used, Reconciled) in Cheque Register | Cheque Register | `W5_cheque_register_detailed` |
| **W5-SCEN-05** | BRS Manual Matching | Enter bank clearing date in BRS and verify updated balance as per bank | Bank Reconciliation | `W5_brs_manual_cleared` |
| **W5-SCEN-06** | Opening BRS | Verify Opening BRS sub-form (`Alt+H`) for uncleared pre-period cheques | Opening BRS | `W5_opening_brs_modal` |
| **W5-SCEN-07** | Bank Charges / Interest | Record bank charges direct debit (Payment/Journal) and verify in BRS | Journal / BRS | `W5_bank_charges_reconciled` |
| **W5-SCEN-08** | Payment Advice | Generate and inspect Payment Advice for vendor payments | Payment Advice | `W5_payment_advice_screen` |
| **W5-SCEN-09** | Deposit Slips | Generate Cheque and Cash deposit slips with denomination breakdown | Deposit Slip | `W5_deposit_slip_verified` |
| **W5-SCEN-10** | Banking Reports | Full audit of Banking menu reports, Post-Dated Summary, and Educational Edition constraints | Banking Menu | `W5_banking_menu_audited` |

---

## 3. Automation Engine Safety & Reusability Rules
1. **Screen-Aware State Verification**: Before every key combination or text transmission, assert active screen state using OCR classifiers (`VoucherEntry`, `BankAllocations`, `BankReconciliation`, `ChequeRegister`, `PaymentAdvice`).
2. **Zero Manual Overrides**: All calculations and allocations must be derived from ERP rules.
3. **No Uncontrolled Restarts**: If an unexpected screen is encountered, capture diagnostic screenshot and stop safely via bounded ESC / Ctrl+Q.
4. **Preservation of Entity State**: Never modify or delete vouchers from W1, W2, W3, or W4.
