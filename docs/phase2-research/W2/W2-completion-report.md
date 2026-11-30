# Phase 2 — W2 Completion Report: Accounting Masters & Voucher Engine

**Target:** TallyPrime 7.1 Educational Edition (`Finvia Test Company` core batch preserved; `Finvia Test Company 2` final advanced batch)
**Execution Mode:** Autonomous Interactive Desktop Watcher (`Start-DesktopWatcher.ps1` + `TallyAutomation.psm1`)

---

## 1. Root Cause of Earlier Contra False-Commit & Verification Fix
* **Why `W2_T3_contra_1500` previously marked `verified_committed` without persisting:**
  1. Entering an amount for a `Bank Accounts` ledger (`Finvia Bank`) in `Contra` opens the **`Bank Allocations`** sub-screen; the earlier `CTRL+A` accepted `Bank Allocations` rather than saving the voucher, and `return_to_gateway` discarded the unsaved voucher.
  2. The earlier `verify_commit` rule used `"expectAny": ["No. 2", "Contra"], "minMatches": 1`, which matched the static `"Contra"` header on screen even when the voucher had not saved.
* **Fix Implemented in [TallyAutomation.psm1](file:///c:/Users/mukes/OneDrive/Desktop/finvia/tools/tally-automation/TallyAutomation.psm1):**
  * Added `BankAllocations` screen classification and `handle_bank_allocations` action.
  * Strengthened `verify_commit` to reject open sub-dialogs (`BankAllocations`, `BillwiseDialog`, `ErrorOopsDialog`, `AcceptConfirmDialog`) and added `daybookCheck` (navigating via `Alt+G -> Day Book` to verify persisted date, voucher type, ledgers, and amounts before marking `verified_committed`).
  * Tightened `GatewayOfTally` classification (`All = @("MASTERS", "TRANSACTIONS", "REPORTS")`) and added `GatewaySubMenu`, `BillsOutstandings`, `PostDatedRegister`, `BudgetOrCurrencyCreation`, `CurrencyPromptDialog`, and `VerificationScreen`.

---

## 2. Actual Execution Results (Autonomous Watcher Runs)
* **`W2_contra_and_reconcile.json` (`W2_RunScenario_20261126_195848.log`):** Saved `Contra No. 1` (`2-Apr-26`, `Cash` Dr `₹1,500` / `Finvia Bank` Cr `₹1,500`) after `handle_bank_allocations` and verified it persisted in `2-Apr-26` Day Book.
* **`W2_reconcile_statements.json` (`W2_RunScenario_20261126_200136.log`):** Captured Detailed Day Book (`2-Apr-26`), Detailed Balance Sheet, Detailed P&L, and Detailed Trial Balance (`₹12,000.00` each side).
* **`W2_batch_a_part2.json` & `W2_batch_a_part3.json` (`W2_RunScenario_20261126_202436.log`, exit `0`):**
  * Created disposable `Journal` (`New Ref BILL-001`, `₹1,000`), verified `Bills Payable` (`₹1,000.00`), posted `Payment` (`₹400.00` `Agst Ref BILL-001`), verified `Bills Payable` reduced to `₹600.00`.
  * Verified `Accounting Voucher Alteration (Secondary)`, `Alt+X` Cancellation (`(cancelled)`), `Alt+D` Deletion, and deleted disposable test vouchers cleanly.
* **`W2_batch_b_functional.json`, `W2_batch_b_part2.json`, `W2_batch_b_part3.json`, `W2_f11_features.json` (exit `0`):**
  * Verified Negative Cash red balance indicator (`3,500.00 Cr` on `₹5,000` vs `₹1,500` Cash).
  * Verified EDU date rejection (`3-4-2026` and `30-4-2026` rejected; `1-5-2026` accepted).
  * Saved `Post-Dated (Ctrl+T)` Payment (`1-May-26`, `₹300`), verified in `Post-Dated Voucher Register`, and deleted via `Alt+D`.
  * Captured `F10 -> Show Inactive` (`Reversing Journal` / `Memorandum`), `Voucher Type Alteration` (`Contra` numbering & retain-original-no. settings), `Master Creation -> Show More`, `Budget Creation`, `Currency` prompt, and `F11` Company Features (`Enable Cost Centres: No`).

---

## 3. Accounting Reconciliation (`Finvia Test Company`, `1-Apr-26 to 2-Apr-26`)

| Ledger / Account | Expected Balance | Observed in TallyPrime (BS / P&L / TB) | Match |
| :--- | :--- | :--- | :--- |
| `Finvia Bank` (`Bank Accounts`) | `₹8,500.00 Dr` | `₹8,500.00 Dr` (`Bank Accounts` in BS & TB) | **Yes** |
| `Cash` (`Cash-in-Hand`) | `₹1,500.00 Dr` | `₹1,500.00 Dr` (`Cash-in-Hand` in BS & TB) | **Yes** |
| `Finvia Capital` (`Capital Account`) | `₹10,000.00 Cr` | `₹10,000.00 Cr` (BS & TB) | **Yes** |
| `Finvia Rent Expense` (`Indirect Expenses`) | `₹2,000.00 Dr` | `₹2,000.00 Dr` (P&L `Nett Loss` & TB) | **Yes** |
| `Finvia Vendor B` (`Sundry Creditors`) | `₹2,000.00 Cr` | `₹2,000.00 Cr` (BS & TB) | **Yes** |
| `Optional Payment (₹1,000, Ctrl+L)` | Excluded (`₹0` impact) | Excluded from BS, P&L, and TB | **Yes** |
| **Trial Balance Totals** | `₹12,000.00 Dr = ₹12,000.00 Cr` | `₹12,000.00 Dr = ₹12,000.00 Cr` (`Grand Total`) | **Yes** |

---

## 4. Final Advanced Batch (`Finvia Test Company 2`, `C:\Tally\100002`)
* **Guardrails & Backups:** Authorized **only exact `Finvia Test Company 2`**, added `Test-TallyFatalError` (OS `#32770` modal + `tallyerr.log` byte-length check), preserved `010007` (`docs/phase2-research/W2/backups/010007_20261126`), archived `33` prior checkpoints, and created verified cold backups (`FTC2_100002_baseline_20261126`, `FTC2_100002_pre_adv_stage2_20261126`, `FTC2_100002_pre_memorandum_20261126`).
* **Cost Categories & Cost Centres (`W2_ftc2_stage1b_cost_cat.json`, exit `0`):** Created `Finvia Dept Category` (`C: Create New`), `Finvia Marketing` & `Finvia Operations`, posted `₹1,000` (`700/300`) Payment, verified `Cost Category Summary` (`Finvia Dept Category: 1,000.00 Dr`), and cleaned up + restored `F11`.
* **Voucher Numbering & Duplicate Prevention (`W2_ftc2_stage2_num_alter_bills.json`):** Created `Finvia Test Payment` (`Manual` + `Prevent duplicate = Yes`), committed `DUP-101` (`₹100`), captured `Error | Oops! | Duplicate Voucher Number` on duplicate attempt, then deleted `DUP-101` and `Finvia Test Payment`.
* **Voucher Alteration & Recalculation (`W2_ftc2_stage2b_alter_and_bills.json`):** Altered `Payment ₹500 -> ₹750` and verified Balance Sheet recalculated (`Finvia Bank ₹9,500 -> ₹9,250`, `P&L Loss ₹500 -> ₹750`), then deleted.
* **Bills Receivable, Advance & On Account (`W2_ftc2_stage2c_bills_only.json` + `W2_ftc2_stage2_cleanup.json`, exit `0`):** Verified `CUST-001 ₹1,200` in `Bills Receivable`, posted `Receipt ₹1,700` (`Agst Ref CUST-001 ₹1,200`, `Advance ADV-001 ₹300`, `On Account ₹200`), verified `Ledger Outstandings` (`ADV-001 300.00 Cr`, `On Account 200.00 Cr`, `Total 500.00 Cr`), and cleaned up.
* **Memorandum & Conversion (`W2_ftc2_stage3_memorandum.json` + `W2_ftc2_stage3b_verify_and_clean.json`, exit `0`):** Activated `Memorandum (F10)`, posted `₹300` (`2-Apr-26`), verified `List of All Memorandum Vouchers`, converted to `Receipt (F6)`, verified in `2-Apr-26` Day Book, and deleted cleanly with zero crashes.
* **Final Post-Cleanup Reconciliation (`Finvia Test Company 2`, `W2_ftc2_stage4_final_reconcile.json` + `W2_ftc2_stage4b_pl_tb.json`, exit `0`):** `7` Ledgers (`Chart of Accounts`), `Day Book` (`1-Apr-26` `Receipt ₹10,000` only), `Balance Sheet` (`Finvia Capital ₹10,000.00 = Bank Accounts ₹10,000.00`), `Profit & Loss` (`₹0.00`), `Trial Balance` (`Finvia Bank ₹10,000.00 Dr = Finvia Capital ₹10,000.00 Cr`, `Grand Total ₹10,000.00`).

---

## 5. Regression Test Results
* [Test-W1ScreenClassification.ps1](file:///c:/Users/mukes/OneDrive/Desktop/finvia/tools/tally-automation/Test-W1ScreenClassification.ps1): **`Passed=80, Failed=0`** (exit code `0`), covering all W1 + W2 + `Finvia Test Company 2` screenshots, `CompanyGuard_OriginalTestCompany_Blocked`, `TitleBarGuard_OriginalTestCompany_Blocked`, `CostCategoryPromptDialog`, and `List of All Memorandum Vouchers`.

---

## 6. Unverified Features & Limitations
* **EDU Restrictions:** Only `1st`, `2nd`, and `31st` of each month are accepted (`3-4-2026` and `30-4-2026` were both rejected); direct printing (`Alt+P`) is disabled.
* **Deferred to W3/W4:** `Sales (F8)`, `Purchase (F9)`, `Debit Note (Alt+F5)`, `Credit Note (Alt+F6)`, and `Group Creation` live item/GST postings (inventory & GST flows).

---

## 7. Evidence File Locations
* **W2 Docs:** [W2-findings.md](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W2/W2-findings.md), [W2-feature-parity-matrix.md](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W2/W2-feature-parity-matrix.md), [W2-completion-report.md](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W2/W2-completion-report.md), [W2-backup-recovery-procedure.md](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W2/W2-backup-recovery-procedure.md).
* **W2 Screenshots:** `docs/phase2-research/W2/screenshots/` (`W2_01`–`W2_18`, `W2_R1`–`W2_R4`, `W2_A1`–`W2_A6`, `W2_B1`–`W2_B9`, `W2_ADV*`, `W2_W2_FTC2_*`).
* **W2 Backups:** `docs/phase2-research/W2/backups/` (`010007_20261126`, `FTC2_100002_baseline_20261126`, `FTC2_100002_pre_adv_stage2_20261126`, `FTC2_100002_pre_memorandum_20261126`).

---

## 8. W3 Readiness
* **Ready for W3 (Inventory, Batches, Godowns, Orders & BOM)** on `Finvia Test Company 2` upon your final W2 approval.
