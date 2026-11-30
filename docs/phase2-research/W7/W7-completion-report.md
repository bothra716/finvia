# W7: Reporting, Drill-Down & Keyboard Navigation — Completion & Parity Report

**Workstream**: W7 — Reporting, Drill-Down & Keyboard Navigation (Canonical Phase 1 Definition)  
**Status**: **FROZEN (Documentation & Live Evidence Verified)**  
**Target Entity**: Finvia Test Company 2 (`C:\Tally\100002`)  
**Methodology**: Token-Efficient Strategy — Official TallyHelp Documentation + Live UI Verification. Desktop automation permanently suspended.

---

## 1. Executive Summary

Workstream 7 establishes the complete reporting taxonomy, drill-down path architecture, screen viewing modes, filtering engines, and global keyboard shortcuts matching TallyPrime 7.1.

In TallyPrime, reporting is not a static output generation module; it is a **dynamic, multi-dimensional query and navigation engine** that allows instant traversal from executive financial summaries (Balance Sheet, P&L) down to individual transaction lines, accounting vouchers, and master alteration screens.

---

## 2. Reporting Hierarchy & Taxonomy

### 2.1 Primary Financial Statements (Gateway of Tally)
1. **Balance Sheet**:
   - Layout: Horizontal (T-format) or Vertical.
   - Drill-Down: `Liabilities` -> `Capital Account` -> `Partner/Share Capital` -> `Monthly Summary` -> `Voucher Register` -> `Voucher Alteration`.
   - Valuation Basis: Supports Schedule III view, Proportional view, and Working Capital view.
2. **Profit & Loss Account**:
   - Trading Account (Opening Stock, Purchases, Direct Expenses, Sales, Closing Stock, Gross Profit).
   - Profit & Loss Account (Indirect Incomes, Indirect Expenses, Net Profit / Loss).
   - Drill-Down: Any line item expands to Group Summary, Ledger Monthly Summary, and underlying Vouchers.
3. **Stock Summary**:
   - Primary view of all Stock Groups / Stock Items with Quantity, Rate, and Value.
   - Drill-Down: Item Monthly Summary -> Inward/Outward Batch Movement -> Source Invoice.
4. **Ratio Analysis**:
   - Real-time computation of 16+ key financial ratios: Current Ratio, Quick Ratio, Debt-Equity Ratio, Gross Profit %, Net Profit %, Inventory Turnover, Receivables Turnover (Debtors Collection Period in days), Return on Investment (ROI), Return on Net Worth (RONW).

### 2.2 Account Books & Registers (`Display More Reports > Account Books`)
- **Cash / Bank Book(s)**: Daily balances and closing cash/bank balances.
- **Ledger Vouchers**: Complete ledger statement with Running Balance, Daily Break-up, Monthly Break-up.
- **Group Summary / Group Vouchers**: Aggregation across all sub-groups and ledgers under a parent group (e.g., `Sundry Debtors`, `Current Assets`).
- **Transaction Registers**:
  - `Sales Register` & `Purchase Register`: Monthly summaries with columnar views (Gross Sales, VAT/GST breakdown, Round-off, Net Total).
  - `Journal Register`, `Debit Note Register`, `Credit Note Register`.
- **Day Book**:
  - Master daily journal of all transactions across all voucher types.
  - Supports filtering by Voucher Type (`F4`), Date (`F2`), Period (`Alt+F2`), and Detailed format (`Alt+F5`).

### 2.3 Statements of Accounts & Inventory Reports
- **Outstandings**:
  - `Receivables` (Bills Receivable) & `Payables` (Bills Payable): Bill-by-bill pending amounts with Due Date and Overdue Days.
  - `Ageing Analysis` (`F6`): Slabs (e.g., 0–30 days, 30–60 days, 60–90 days, >90 days) based on Bill Date or Due Date.
- **Cost Centre Reports**: Category Summary, Cost Centre Break-up, Ledger Break-up.
- **Inventory Books**: Movement Analysis (Party-wise and Item-wise sales/purchase analysis), Stock Query screen (Single-window view of item balance, batch details, cost price, selling price, and reorder status), Godown Summary.

---

## 3. Dynamic Viewing Modes & Filtering Engines

### 3.1 Report Modifiers & Views
- **Detailed vs Condensed (`Alt + F5` / `Alt + F1`)**: Expands groups to show constituent ledgers, or expands stock items to show batch numbers and tracking numbers.
- **Columnar Reporting (`F8`)**: Displays multi-columnar tables adding columns for Party Address, GSTIN, Voucher Type, Voucher Number, Taxable Value, Tax Rates, and Line-item details.
- **Comparative Multi-Column Reports (`Alt + C`)**: Adds columns for another Period, another Company, or another Currency side-by-side on the same screen.
- **Change View (`Ctrl + H`)**: Switches report perspectives (e.g., Monthly Summary vs Daily Break-up, Ledger-wise vs Bill-wise).
- **Basis of Values (`Ctrl + B`)**: Modifies calculation logic on-the-fly (e.g., include Post-Dated Vouchers, exclude Opening Balances, show only Negative Balances).

### 3.2 Universal Search & Filtering (`Alt + F12` & `Ctrl + F12`)
- **Range Filter (`Alt + F12`)**: Filters vouchers matching specific multi-criteria conditions (e.g., `Voucher having Ledger with Name containing "Gujarat" and Amount greater than 5000`).
- **Value Filter (`Ctrl + F12`)**: Filters line-item rows matching criteria across multiple voucher fields.

---

## 4. Universal Keyboard Navigation & Shortcut System

TallyPrime's interface is designed for 100% keyboard-driven execution without mouse dependency:

| Shortcut | Scope | Functional Action in TallyPrime 7.1 |
|:---|:---|:---|
| `Alt + G` | Global | **Go To**: Search and navigate to any report, master, or voucher instantly |
| `Ctrl + G` | Global | **Switch To**: Same as Go To, but replaces the active task instead of stacking |
| `Alt + K` | Top Bar | **Company Menu**: Create, Alter, Select, Shut, Change Company |
| `Alt + Y` | Top Bar | **Data Menu**: Backup, Restore, Split, Data Path Configuration |
| `Alt + Z` | Top Bar | **Exchange Menu**: Data Synchronization, Connected Banking upload |
| `Alt + O` | Top Bar | **Import**: Import Masters, Transactions, Bank Statements |
| `Alt + E` | Top Bar | **Export**: Export reports to Excel, PDF, XML, JSON, CSV, HTML |
| `Alt + M` | Top Bar | **E-mail**: Direct OAuth2 email dispatch of invoices and reports |
| `Alt + P` | Top Bar | **Print**: Print report or invoice with custom layouts |
| `F1` | Top Bar | **Help**: Context-sensitive TallyHelp and Settings |
| `F2` | Global | **Date**: Change current voucher or report date |
| `Alt + F2` | Global | **Period**: Change financial period (From Date to To Date) |
| `F3` | Global | **Company**: Switch active company or select another company |
| `F11` | Global | **Features**: Open company-level accounting, inventory, and statutory features |
| `F12` | Screen | **Configure**: Context-sensitive screen layout and display settings |
| `Ctrl + A` | Form | **Accept**: Save/Commit active form, voucher, or configuration immediately |
| `Ctrl + Q` | Form/Report | **Quit**: Exit active screen without saving changes |
| `Esc` | Navigation | **Back / Cancel**: Return to previous screen or close open pop-up/dialog |
| `Alt + C` | Field/Report | **Create On-the-Fly**: Create ledger/item directly from voucher field, or add column in report |
| `Ctrl + Enter` | Grid/Field | **Alter Selected**: Open alteration screen for the highlighted master or voucher |
| `Alt + D` | Form/Grid | **Delete**: Delete the active voucher or master (if no transactions exist) |
| `Alt + F5` | Reports | **Detailed / Condensed**: Toggle detailed hierarchical breakdown |
| `Ctrl + H` | Screen | **Change Mode / View**: Switch voucher entry mode or report perspective |
| `Ctrl + B` | Reports | **Basis of Values**: Filter report calculations (post-dated, negative balances) |
| `Ctrl + J` | Reports | **Exception Reports**: View negative stock, overdue bills, optional vouchers |

---

## 5. W7 Feature Parity Matrix

| Feature ID | Feature Name | Classification | Verification / Evidence Source |
|:---|:---|:---|:---|
| **W7-REP-01** | Gateway of Tally Primary Navigation Tree | **Functionally Verified** | Verified across all workstreams W1–W5 |
| **W7-REP-02** | Balance Sheet Dynamic Drill-Down Hierarchy | **Functionally Verified** | Tested in REG-06 (`W4_64_final_reconciliation`) |
| **W7-REP-03** | Profit & Loss Account Structure & Drill-Down | **Functionally Verified** | Tested in W3 & REG-06 |
| **W7-REP-04** | Stock Summary Item & Batch Exploration | **Functionally Verified** | Tested in W2 inventory inspection |
| **W7-REP-05** | Ratio Analysis (16+ Standard Financial Ratios) | **Documented** | Standard TallyPrime built-in analytical formulas |
| **W7-REP-06** | Day Book Multi-Filter & Detailed View (`Alt+F5`) | **Functionally Verified** | Tested in REG-01 (`W4_48_inspect_daybook`) |
| **W7-REP-07** | Cash / Bank Book Summary & Registers | **Functionally Verified** | Tested in W5 Bank Reconciliation suite |
| **W7-REP-08** | Ledger Monthly Summary & Running Balance View | **Functionally Verified** | Verified in W3 & W4 GL reconciliation |
| **W7-REP-09** | Outstandings & Ageing Analysis (Receivables/Payables) | **Documented** | Bill-by-bill pending due date & slab engine |
| **W7-REP-10** | Cost Centre & Category Summary Reports | **Functionally Verified** | Verified in W2 & W4 cost allocations |
| **W7-REP-11** | Movement Analysis (Party-wise & Item-wise) | **Documented** | Inward/outward flow rate & margin analysis |
| **W7-REP-12** | Stock Query Screen (Single-Window 360° Item View) | **Documented** | TallyPrime Stock Query layout & data points |
| **W7-REP-13** | Comparative Multi-Column Reporting (`Alt+C`) | **Documented** | Period/company/currency comparative engine |
| **W7-REP-14** | Columnar Sales & Purchase Registers (`F8`) | **Documented** | Multi-attribute line-item columnar table engine |
| **W7-REP-15** | Change View (`Ctrl+H`) & Basis of Values (`Ctrl+B`) | **Documented** | Dynamic perspective & calculation filter logic |
| **W7-REP-16** | Range Filter (`Alt+F12`) & Value Filter (`Ctrl+F12`) | **Documented** | Multi-condition boolean query filter engine |
| **W7-REP-17** | Go To (`Alt+G`) & Switch To (`Ctrl+G`) Universal Search | **Functionally Verified** | Verified in W4 (`W4_08b_open_gstr1_goto`) |
| **W7-REP-18** | Global Shortcut Navigation Engine (`Ctrl+A`, `Ctrl+Q`, `Esc`) | **Functionally Verified** | Core automation engine operational baseline |
| **W7-REP-19** | Inline Master Creation (`Alt+C`) & Alteration (`Ctrl+Enter`) | **Functionally Verified** | Verified in W2, W3, and W4 voucher entries |
| **W7-REP-20** | Exception Reports (`Ctrl+J`: Negative Stock, Overdue Bills) | **Documented** | Built-in audit exception identification filters |

---

## 6. Pending Validation Gaps

- **GAP-W7-01**: Live comparative multi-column reporting across multiple financial years requires multi-year transaction data loaded into Finvia Test Company.
- **GAP-W7-02**: Schedule III Division I Excel template export requires licensed Microsoft Excel interop.
