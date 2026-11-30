# TallyPrime 7.1 Comprehensive Feature Inventory

Compiled from official Tally Solutions documentation (TallyHelp & TallyPrime 7.1 Release Notes) as the functional parity target for **Finvia**.

---

## 1. Core Modules

| Module | Key Capabilities |
| :--- | :--- |
| **Company & Security Management** | Create/Alter/Select/Shut Company, Multi-Company operations, Financial Year & Books Beginning From, Security Control (User Roles, Password Policy), TallyVault (encrypted data), Edit Log / Audit Trail |
| **Accounting** | Chart of Accounts (28 pre-defined Groups + custom Groups), Ledgers, Bill-by-Bill receivables/payables, Cost Centres & Cost Categories, Budgets & Scenarios, Interest Calculation (simple/compound), Multi-Currency & Forex Gain/Loss, Post-Dated & Memorandum/Optional Vouchers |
| **Inventory** | Stock Groups, Stock Categories, Stock Items, Units of Measure (Simple & Compound), Godowns/Locations, Batch & Expiry Management, Price Lists & Price Levels, Reorder Levels, BOM (Bill of Materials) & Manufacturing, Stock Valuation Methods (FIFO, LIFO, Avg Cost, Std Cost, etc.), Physical Stock Verification |
| **Order Processing** | Sales Orders, Purchase Orders, Delivery Notes (Tracking Numbers), Receipt Notes (Tracking Numbers), Rejections In / Rejections Out, Pre-closure of Orders, Order Outstandings |
| **GST & Invoice Management System (IMS)** | Regular & Composition registration, Multi-GSTIN, HSN/SAC & Online HSN/SAC Validation, GST Classification, Fetch Party Details via GSTIN/UIN, GSTR-1 / GSTR-2A / GSTR-2B / GSTR-3B / GSTR-4 / CMP-08, IMS Books View & Reconciliation, e-Invoice (IRN/QR), e-Way Bill (single/bulk, voucher exclusion flag), Reverse Charge (RCM), Exports/SEZ/LUT, 30-day GST Portal Session, Global/Per-return GST Effective Date updates, Tobacco MRP tax-inclusive support |
| **TDS & TCS** | Nature of Payment / Collection, Deductee/Collectee Types, Threshold/Exemption Limits, Lower/Zero Deduction Certificates, Challan & Return Generation (Form 26Q, 27Q, 27EQ), Latest e-TDS / e-TCS modules |
| **Payroll & Statutory** | Employee Groups & Employees, Attendance/Production Types, Pay Heads (Earnings, Deductions, Statutory), Salary Details, Auto-fill Payroll Processing, PF, ESI, NPS, Professional Tax, Income Tax |
| **Banking & Connected Banking** | Cheque Printing (custom dimensions/alignment), Cheque Register, Deposit Slip, Payment Advice, Bank Reconciliation (BRS — manual & auto-import bank statements), Potential Matches Summary, Multi-Voucher Creation with Bill-wise Details, Connected Banking (ICICI, Axis, SBI, Kotak Mahindra) |
| **Financial Statements (Schedule III)** | Schedule III (Division I) ICAI-compliant Financial Statements (Excel-based tool for companies with net worth < ₹250 Cr) |
| **AI Document Automation (Docs by Ira)** | Scan/upload invoices to auto-create vouchers in TallyPrime |
| **Data Management & Sync** | Backup, Restore, Split Company Data, Repair/Rewrite, Data Synchronization (Client/Server), Tally.NET Remote Access |

---

## 2. Configuration Architecture (`F11` & `F12`)

### `F11`: Company Features (Company-Specific)
* **Accounting:** Maintain Accounts, Enable Bill-wise entry, Enable Cost Centres, Enable Interest Calculation.
* **Inventory:** Maintain Inventory, Integrate Accounts with Inventory, Enable Multiple Price Levels, Enable Batches, Maintain Expiry Date for Batches, Enable Job Order Processing, Enable Cost Tracking, Enable Job Costing.
* **Taxation:** Enable GST, Enable TDS, Enable TCS, Enable VAT/Excise/Service Tax (legacy).
* **Online Access & Others:** Enable Browser Access for Reports, Enable Tally.NET Services, Enable Payroll, Maintain Payroll Statutory, Enable Multiple Addresses.

### `F12`: Configure (Application / Screen-Specific & Context-Sensitive)
* **Master Configuration:** Alias, Language Alias, Part Numbers, Descriptions, Mailing/Contact/Bank details, Credit Limits.
* **Voucher Entry:** Skip Date/Particulars, Use Cr/Dr instead of To/By, Warn on Negative Cash/Stock, Show Current Balance of Ledgers, Default Accounting Allocations.
* **Invoice / Orders:** Separate Discount column, Buyer/Consignee details, Additional Costs of Purchase, Provide Dispatch/Order/Export details, Print after saving.
* **Banking:** Bank statement import mapping, Cheque printing dimensions/layouts.
* **Printing / Export / E-mail:** Invoice Print Templates (multi-logo, multi-address, classic Tally, watermarks, headers/footers, custom T&C, RGB/font themes, default per voucher type), Auto Wrap Text, OAuth2 Emailing, Default Export Path & Format.

---

## 3. Transactions & Voucher Types

| Category | Standard Voucher Types |
| :--- | :--- |
| **Accounting Vouchers** | Contra (`F4`), Payment (`F5`), Receipt (`F6`), Journal (`F7`), Sales (`F8`), Purchase (`F9`), Debit Note (`Alt+F5`), Credit Note (`Alt+F6`) |
| **Inventory Vouchers** | Stock Journal (`Alt+F7`), Physical Stock (`Ctrl+F7`), Delivery Note (`Alt+F8`), Receipt Note (`Alt+F9`), Rejection Out (`Ctrl+F5`), Rejection In (`Ctrl+F6`), Material In, Material Out |
| **Order Vouchers** | Sales Order (`Ctrl+F8`), Purchase Order (`Ctrl+F9`) |
| **Payroll Vouchers** | Attendance (`Ctrl+F5` in Payroll context), Payroll (`Ctrl+F4`) |
| **Non-Accounting / Special** | Memorandum Voucher, Reversing Journal, Optional Voucher (`Ctrl+L`), Post-Dated Voucher (`Ctrl+T`) |
| **Voucher Modes (`Ctrl+H`)** | Item Invoice, Accounting Invoice, As Voucher (plus POS Invoice, Double/Single Entry modes) |

---

## 4. Reports Inventory

* **Primary (`Gateway of Tally`):** Balance Sheet, Profit & Loss A/c, Stock Summary, Ratio Analysis.
* **Account Books (`Display More Reports`):** Cash/Bank Books, Ledger, Group Summary, Group Vouchers, Sales/Purchase/Journal/Debit Note/Credit Note Registers, Day Book, Statistics.
* **Statements of Accounts:** Outstandings (Receivables, Payables, Ledger, Group, Ageing Analysis), Cost Centres (Category Summary, Cost Centre Break-up, Ledger Break-up), Interest Calculations.
* **Inventory Books & Statements:** Stock Item, Group Summary, Stock Transfers, Physical Stock Register, Batch Vouchers/Summary, Godown Summary, Stock Query, Movement Analysis, Ageing Analysis, Reorder Status, Purchase/Sales Order Outstandings.
* **Cash & Funds Flow:** Cash Flow (Operating/Investing/Financing), Funds Flow (Working Capital changes).
* **Statutory Reports:** GST Reports (GSTR-1, GSTR-2A, GSTR-2B, GSTR-3B, Annual Computation, HSN/SAC Summary, e-Invoice, e-Way Bill, IMS Books View), TDS Reports (Form 26Q, 27Q, Outstandings), TCS Reports (Form 27EQ).
* **Payroll Reports:** Pay Slip, Pay Sheet, Payroll Statement, Payment Advice, Attendance Sheet/Register, Expat/Statutory Reports.
* **Exception & Verification Reports:** Negative Stock, Negative Ledgers, Overdue Receivables/Payables, Memorandum/Reversing Journals/Optional Vouchers, Post-Dated Vouchers, Cancelled Vouchers, Analysis & Verification (Data Analysis, Voucher Verification).

---

## 5. Integrations & Data Exchange

* **XML over HTTP Server (Default Port `9000`):** Bidirectional XML `ENVELOPE` / `HEADER` / `BODY` requests to pull reports/masters or push masters/vouchers.
* **ODBC Server:** Real-time SQL read access to TallyPrime tables for Excel, Power BI, and external BI tools.
* **Import / Export (`Alt+O` / `Alt+E`):** XML, Excel (including Schedule III Division I), PDF, HTML, JPEG, SDF/ASCII.
* **Connected & Portal Integrations:** GST Portal (30-day session, GSTIN/UIN fetch, HSN/SAC validation, GSTR upload/download, IMS), e-Invoice (IRP), e-Way Bill, Connected Banking (ICICI, Axis, SBI, Kotak Mahindra), WhatsApp Business sharing, OAuth2 Email (`Alt+M`), Docs by Ira (AI invoice scan/upload).
* **Extensibility:** TDL (Tally Definition Language) customization & TCP add-ons.

---

## 6. Keyboard Shortcuts Summary

| Scope | Shortcut | Action |
| :--- | :--- | :--- |
| **Top Menu** | `Alt + G` / `Ctrl + G` | Go To / Switch To any report, master, or voucher |
| **Top Menu** | `Alt + K` / `Alt + Y` / `Alt + Z` | Company / Data / Exchange menus |
| **Top Menu** | `Alt + O` / `Alt + E` / `Alt + M` / `Alt + P` | Import / Export / E-mail / Print |
| **Global / Form** | `Ctrl + A` / `Esc` | Accept (Save) / Back or Cancel |
| **Global / Form** | `F1` / `Ctrl + F1` | Help & Settings / Context-sensitive TallyHelp |
| **Global / Form** | `F2` / `Alt + F2` / `F3` | Change Date or Period / Change Financial Period / Switch Company |
| **Global / Form** | `F11` / `F12` | Company Features / Configure |
| **Inline Master** | `Alt + C` / `Ctrl + Enter` | Create master on-the-fly / Alter selected master |
| **Vouchers** | `F4`–`F9`, `Alt + F5/F6/F7/F8/F9`, `Ctrl + F4/F5/F6/F7/F8/F9` | Standard Accounting, Inventory, Order, and Payroll vouchers |
| **Voucher Modes** | `Ctrl + H` / `Ctrl + L` / `Ctrl + T` / `Alt + A` | Change Mode / Optional / Post-Dated / Tax Analysis |
| **Reports** | `Enter` / `Alt + F5` / `Alt + F12` / `Ctrl + F12` | Drill down / Detailed-Condensed toggle / Range / Value Filter |
