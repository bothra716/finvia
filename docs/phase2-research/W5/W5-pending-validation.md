# W5: Banking Engine — Documented Limitations & Implementation Gaps

**Target Scope**: Finvia Banking & Treasury Module  
**Research Entity**: Finvia Test Company 2 (`C:\Tally\100002`)  
**Status**: **FROZEN — W5 Research Closure. Mandatory Resolution Prior to Engine Build.**  
**Last Updated**: 29 November 2026 (Live verification session)

---

### GAP-W5-01: Electronic Banking Protocol & Host-to-Host Encryption
- **ERP Observation**: TallyPrime includes an `e-Payments` menu (`Gateway -> Banking -> e-Payments`) allowing direct bulk payment transmission, electronic statement fetching, and bank reconciliation. In the Educational / Offline test environment without active Tally Software Services (TSS) and corporate banking credentials, direct API communication shows `Not Applicable`.
- **Implementation Requirement for Finvia**:
  1. Finvia must implement standard Open Banking / Account Aggregator APIs (ISO 20022 format: pain.001 for credit transfer, camt.053 for bank-to-customer statement).
  2. For offline ERP parity, Finvia must implement standard bank CSV / Excel / XML parsers for major Indian banks (HDFC, ICICI, SBI, Axis, Kotak).
  3. Encryption and signing (HMAC-SHA256, RSA-2048) must be handled at the gateway layer, never storing raw banking credentials in plain text.

---

### GAP-W5-02: Automatic Reconciliation Multi-Tier Matching Engine
- **ERP Observation**: Tally's automated reconciliation operates under three distinct tiers:
  - *Tier 1 (Deterministic)*: Exact match on Instrument Number (Cheque No. / UTR / Reference) AND Exact Amount.
  - *Tier 2 (Heuristic)*: Match on Exact Amount within user-defined date tolerance window (e.g. ±3 days).
  - *Tier 3 (Unmatched Handling)*: Transactions appearing only in bank statement prompt an inline voucher creation modal (`Alt+J: Create Voucher`) to record bank charges, interest, or direct debits without leaving BRS.
- **Implementation Requirement for Finvia**:
  1. Finvia's reconciliation service must support configurable matching rules and tolerance thresholds.
  2. One-click voucher generation from unmatched statement lines (e.g., auto-categorizing NEFT/RTGS debits with narration keywords into Bank Charges or Vendor Payments).

---

### GAP-W5-03: Cheque Book Lifecycle & Leaf-Level State Machine
- **ERP Observation**: Cheque books in Tally are assigned to specific bank accounts with strict start-end ranges. A cheque leaf can exist in only one of five states:
  - `Available`: Unissued leaf in active book.
  - `Unused`: Allocated to voucher but voucher pending realization/printing.
  - `Used`: Voucher accepted and committed to ledger.
  - `Cancelled`: Marked spoilt/voided via Cheque Register without creating a financial voucher.
  - `Post-Dated`: Realization date in future period; tracked in `Post-dated Summary` without impacting current ledger balance.
- **Implementation Requirement for Finvia**:
  1. Finvia must enforce a leaf-level unique constraint preventing duplicate cheque number issuance within the same bank account.
  2. Implement an atomic state transition model (`Available -> Used / Cancelled / Post-Dated`).

---

### GAP-W5-04: Opening BRS vs General Ledger Independence
- **ERP Observation**: `Opening BRS` (`Alt+H`) allows recording uncleared cheques and deposits dating before the books beginning date (`31-Mar-2026`). These entries update the *Expected Bank Balance* and *Amounts not reflected in Bank* without generating general ledger journal entries or altering the Trial Balance.
- **Implementation Requirement for Finvia**:
  1. Maintain a separate `opening_reconciliation_items` table decoupled from the double-entry `ledger_entries` table.
  2. In the BRS reporting engine, calculate:
     $$\text{Balance as per Bank} = \text{Book Balance} + \text{Unpresented Cheques (Opening + Period)} - \text{Uncredited Deposits (Opening + Period)}$$

---

### GAP-W5-05: BankingMenu Screen Classifier Missing from Automation Engine
- **Observed Failure (29-Nov-2026)**: The automation's `ReturnToGateway` function (`TallyAutomation.psm1`) exits with `Unrecognized screen 'Unknown' -- refusing to send blind ESC/Enter` when TallyPrime is on the Banking sub-menu. OCR detects both `"Gateway of Tally"` and `"Banking"` simultaneously; no `BankingMenu` pattern exists in `$screenPatterns`.
- **Evidence**: `W5_FAIL_unknown_screen_return_20261128_104529_650.png`, `W5_FAIL_unknown_screen_return_20261128_104817_484.png`, `W5_FAIL_unknown_screen_return_20261128_105003_412.png`, `W5_FAIL_unknown_screen_return_20261129_105013_396.png`.
- **Fix Required Before W6**:
  1. Add `BankingMenu` classifier to `$screenPatterns` in `TallyAutomation.psm1`:
     - `All = @("Banking")`; `Any = @("Banking Activities", "Imported Bank Data", "Cheque Printing", "Cheque Register", "Post-dated Summary", "Deposit Slip", "Payment Advice")`; `MinAny = 1`; `Reject = @()`.
  2. Add `BankingMenu` to the ESC-exit list in `Invoke-TallyReturnToGateway` (send `ESC` once to return to `GatewayOfTally`).
  3. Verify `GatewayOfTally` classifier does not have `"Banking"` in its `Reject` list when the Banking overlay is closed.
- **Impact**: Low — only affects automation exit path; all W5 research data remains intact.
