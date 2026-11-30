# W2 Comprehensive Research & Dummy-Data Test Plan

**Target:** TallyPrime 7.1 Educational Edition (`Finvia Test Company` only)
**Allowed EDU Dates:** `1-Apr-2026`, `2-Apr-2026`, `30-Apr-2026`

---

## 1. Read-Only UI & Master/Voucher Sweep (`W2_comprehensive_suite.json`)
Covers items 1, 3, 4, 6, and 8 in one checkpointed run:
* **Accounting Vouchers:** `F4` Contra, `F6` Receipt, `F7` Journal, `F8` Sales, `F9` Purchase, `Alt+F5` Debit Note, `Alt+F6` Credit Note, `F10` Other Vouchers (Memorandum, Reversing Journal).
* **Group Creation:** `Nature of Group`, `Group behaves like a sub-ledger`, `Nett Debit/Credit Balances for Reporting`, `Used for calculation`, `Method to allocate when used in purchase invoice`.
* **Voucher Type Creation:** `Select type of voucher`, `Method of Voucher Numbering` (`Automatic`, `Automatic (Manual Override)`, `Manual`, `Multi-user Auto`, `None`), `Retain original Voucher No. behaviour`, `Prevent creating duplicate`.

---

## 2. Dummy Data & Accounting Balance Verification Plan (Next Step After Sweep)

| Test Case | Dummy Masters / Vouchers (`Finvia Test Company`) | Date (EDU) | Expected Accounting & Validation Result |
| :--- | :--- | :--- | :--- |
| **W2-T1** | Create dummy ledgers: `Finvia Cash` (or `Cash`), `Finvia Bank` (`Bank Accounts`), `Finvia Customer A` (`Sundry Debtors`, Bill-by-bill=Yes, Op Bal `₹10,000 Dr`), `Finvia Vendor B` (`Sundry Creditors`, Bill-by-bill=Yes) | `1-Apr-2026` | Trial Balance reflects `₹10,000 Dr` Opening Balance; `Diff in Opening Balances` = `₹10,000 Cr` until balanced |
| **W2-T2** | **Receipt (`F6`):** `Finvia Bank` Dr `₹4,000` / `Finvia Customer A` Cr `₹4,000` (`Agst Ref` opening bill) | `1-Apr-2026` | `Finvia Customer A` pending bill reduces to `₹6,000 Dr`; `Finvia Bank` = `₹4,000 Dr` |
| **W2-T3** | **Contra (`F4`):** `Cash` Dr `₹1,500` / `Finvia Bank` Cr `₹1,500` | `2-Apr-2026` | `Finvia Bank` = `₹2,500 Dr`; `Cash` = `₹1,500 Dr`; P&L unaffected |
| **W2-T4** | **Payment (`F5`) Negative Cash Warning:** Attempt Cash payment `₹5,000` when Cash is `₹1,500` | `2-Apr-2026` | `Warn on negative Cash Balance: Yes` triggers warning (`Negative Cash!`) |
| **W2-T5** | **Journal (`F7`) + Cost Centre:** `Rent Expense` (`Indirect Expenses`) Dr `₹2,000` (allocated to `Admin` Cost Centre) / `Finvia Vendor B` Cr `₹2,000` (`New Ref: RENT-01`) | `2-Apr-2026` | P&L Indirect Expenses = `₹2,000 Dr`; Cost Centre `Admin` = `₹2,000`; Vendor payable = `₹2,000 Cr` |
| **W2-T6** | **Optional (`Ctrl+L`) & Post-Dated (`Ctrl+T`):** Mark a `₹1,000` Payment as Optional (`Ctrl+L`) and a `₹500` Receipt as Post-Dated (`30-Apr-2026`) | `2-Apr-2026` / `30-Apr-2026` | Neither affects Trial Balance / Ledger closing balance until regularized or date reached |
| **W2-T7** | **Alter, Cancel (`Alt+X`), Delete (`Alt+D`):** Alter `W2-T3` amount, Cancel (`Alt+X`) a voucher (retains voucher number, zeroes amount), Delete (`Alt+D`) a dummy voucher | `2-Apr-2026` | Cancelled voucher remains in Day Book as `(Cancelled)` with `0` balance impact; Deleted voucher is removed |

* **Recovery Procedure:** Every checkpoint returns to Gateway of Tally via `return_to_gateway` (`Ctrl+Q`, never saving unintended edits).
