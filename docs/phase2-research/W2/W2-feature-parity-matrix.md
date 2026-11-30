# W2 Feature Parity Matrix (Accounting Masters & Voucher Engine)

Status definitions:
- **`Functionally Verified`**: Executed end-to-end with dummy data in `Finvia Test Company` and verified in Day Book / Reports / Financial Statements.
- **`Observed Screen`**: UI screen, fields, and options captured and inspected live in TallyPrime 7.1 EDU without full transactional posting.
- **`Documented`**: Behavior confirmed via official TallyPrime structure / `F11` dependency without creating persistent test records.
- **`Restricted`**: Blocked or limited by TallyPrime 7.1 Educational Edition licensing.

| Feature ID | Area | Feature / Behavior | Status | Evidence / Reference |
| :--- | :--- | :--- | :--- | :--- |
| `W2-COA-001` | Chart of Accounts | `28 Group(s)` default structure + `7 Ledger(s)` after dummy setup | `Functionally Verified` | `W2_01`, `W2_02`, `W2_R1` |
| `W2-GRP-001` | Group Creation | `Name`, `alias`, `Under`, `Sub-ledger`, `Nett Dr/Cr`, `Used for calculation`, `Purchase allocation` | `Observed Screen` | `W2_17` |
| `W2-LDG-001` | Ledger Creation | Created 5 dummy ledgers (`Finvia Bank`, `Customer A`, `Capital`, `Vendor B`, `Rent Expense`) | `Functionally Verified` | `W2_04`, `W2_R1` |
| `W2-LDG-002` | Ledger `F12` | `27` configuration toggles (`Bill-by-Bill`, `Mailing`, `Bank`, `GST Reg`, `GST Details`) | `Observed Screen` | `W2_05` |
| `W2-VCH-001` | Payment (`F5`) | Single Entry default, `Agst Ref` bill settlement, `Optional`, `Post-Dated` | `Functionally Verified` | `W2_06`, `W2_A2`, `W2_B3` |
| `W2-VCH-002` | Change Mode (`Ctrl+H`) | `Change Voucher Mode` (`Double Entry` / `Single Entry`); `Ctrl+Q` closes dialog | `Observed Screen` | `W2_07` |
| `W2-VCH-003` | Voucher `F12` | `15` toggles (`Cr/Dr vs To/By`, `Negative Cash warning`, `Bill selection`, `Cheque`, `GST`) | `Observed Screen` | `W2_08` |
| `W2-VCH-004` | Contra (`F4`) | Single Entry `Cash` Dr `₹1,500` / `Finvia Bank` Cr `₹1,500` + `Bank Allocations` | `Functionally Verified` | `W2_09`, `W2_R4_daybook`, `W2_R4_balance_sheet` |
| `W2-VCH-005` | Receipt (`F6`) | Single Entry `Finvia Bank` Dr `₹10,000` / `Finvia Capital` Cr `₹10,000` | `Functionally Verified` | `W2_10`, `W2_R2` |
| `W2-VCH-006` | Journal (`F7`) | Double Entry `By`/`To` (`T` + `ENTER` for `To`), `₹2,000` Rent/Vendor B | `Functionally Verified` | `W2_11`, `W2_R4_profit_loss` |
| `W2-VCH-007` | Sales (`F8`) & Purchase (`F9`) | Item Invoice default (`Party A/c`, `Sales/Purchase ledger`, `Supplier Inv No.`, `Items`) | `Observed Screen` | `W2_12`, `W2_13` |
| `W2-VCH-008` | Debit Note (`Alt+F5`) & Credit Note (`Alt+F6`) | Item Invoice default (`Party A/c`, `Ledger account`, `Items`) | `Observed Screen` | `W2_14`, `W2_15` |
| `W2-VCH-009` | Other Vouchers (`F10`) & Reversing Journal | `Reversing Journal` accrual + `Finvia Forecast` Scenario (`P&L ₹2,500` vs Actual `₹2,000`) | `Functionally Verified` | `W2_16`, `W2_B4`, `W2_ADV4` |
| `W2-MEM-001` | Memorandum Vouchers | Activated `Memorandum (F10)`, posted `₹300`, verified Register, converted to `Receipt (F6)` in Day Book | `Functionally Verified` | `W2_FTC2_memorandum_register`, `W2_FTC2_memo_converted_receipt_daybook` |
| `W2-VTM-001` | Voucher Type & Numbering | `Manual` numbering + `Prevent duplicate voucher numbers = Yes`: `DUP-101` committed, duplicate blocked (`Oops! Duplicate Voucher Number`) | `Functionally Verified` | `W2_18`, `W2_B5`, `W2_FTC2_duplicate_vch_no_error` |
| `W2-BIL-001` | Bill-wise & Outstandings | `Bills Payable` (`BILL-001`), `Bills Receivable` (`CUST-001 ₹1,200`), `Agst Ref`, `Advance (ADV-001 ₹300)`, `On Account (₹200)` | `Functionally Verified` | `W2_A1`, `W2_A2`, `W2_FTC2_bills_receivable_before`, `W2_FTC2_bills_receivable_after` |
| `W2-OPT-001` | Optional (`Ctrl+L`) | `Optional Payment ₹1,000` excluded from BS, P&L, and Trial Balance | `Functionally Verified` | `W2_R4_daybook`, `W2_R4_balance_sheet` |
| `W2-PDT-001` | Post-Dated (`Ctrl+T`) | `1-May-26` Post-Dated Payment saved to `Post-Dated Voucher Register`, then deleted | `Functionally Verified` | `W2_B3`, `W2_B3b` |
| `W2-LIF-001` | Voucher Lifecycle & Recalculation | `Alter` (`₹500 -> ₹750` with BS recalculation `Bank ₹9,500 -> ₹9,250`, `Loss ₹500 -> ₹750`), `Cancel (Alt+X)`, `Delete (Alt+D)` | `Functionally Verified` | `W2_A4`, `W2_A5b`, `W2_A6`, `W2_FTC2_before_alter_500`, `W2_FTC2_after_alter_750` |
| `W2-VAL-001` | Negative Cash & Validation | Cash `₹5,000` > `₹1,500` triggers red `3,500.00 Cr` balance indicator | `Functionally Verified` | `W2_B1` |
| `W2-FIN-001` | Financial Statements | Core BS/TB (`₹12,000`) + Final Post-Cleanup FTC2 BS/P&L/TB (`₹10,000 Dr = Cr`, `P&L ₹0.00`) | `Functionally Verified` | `W2_R4_*`, `W2_FTC2_final_balance_sheet`, `W2_FTC2_final_profit_loss`, `W2_FTC2_final_trial_balance` |
| `W2-CST-001` | Cost Centres & Cost Categories | `Finvia Dept Category` (`Finvia Marketing ₹700` / `Finvia Operations ₹300`) -> `Cost Category Summary` (`₹1,000.00 Dr`) + `Cost Centre Summary` | `Functionally Verified` | `W2_B7`, `W2_FTC2_cost_category_summary` |
| `W2-BGT-001` | Budgets & Variance | `Finvia Rent Budget` (`₹2,500`) + `Budget Variance` actual-vs-budget comparison | `Functionally Verified` | `W2_B6`, `W2_B8`, `W2_ADV2` |
| `W2-CUR-001` | Multi-Currency & Forex | `$` created (`$10 @ ₹80` vs `$10 @ ₹82`) -> `₹20.00` unadjusted forex difference in BS | `Functionally Verified` | `W2_B6`, `W2_B9`, `W2_ADV3` |
| `W2-EDU-001` | EDU Date & Print Restrictions | `3-4-2026` and `30-4-2026` rejected in `Voucher Date`; only `1st`, `2nd`, `31st` allowed; `Alt+P` blocked | `Restricted` | `W2_B2`, `W2_FAIL_set_date` |
