# TallyPrime 7.1 Educational Edition Limitations & Testing Matrix

TallyPrime 7.1 Educational Edition provides full access to almost all local accounting, inventory, payroll, and reporting screens, but enforces specific licensing restrictions.

---

## 1. Features That CANNOT Be Tested in Educational Edition

| Feature / Area | Educational Edition Restriction | Impact on Testing | Mitigation / Alternative Reference |
| :--- | :--- | :--- | :--- |
| **Arbitrary Transaction Dates** | Data entry is restricted to specific dates of the month (typically the **1st, 2nd, and/or last date such as 30th/31st**). | Cannot test mid-month daily sequences, exact multi-day interest/ageing across arbitrary dates, or mid-month GST cutoffs in EDU. | Test date-agnostic logic on 1st/2nd/31st in EDU; verify arbitrary-date behavior against **Tally.ERP 9 6.5.5 Silver Edition** (where applicable) and official TallyHelp rules. |
| **Direct Printing (`Alt+P`)** | Printing invoices, vouchers, and reports is disabled. | Cannot test physical print output or printer spooling directly from EDU. | Test Print Preview / Print Configuration (`F12`), PDF/Excel Export (`Alt+E`) layouts, and compare printing behavior in **Tally.ERP 9 6.5.5 Silver Edition**. |
| **Live Connected GST Services** | No live GST portal authentication, GSTIN/UIN online fetch, online HSN/SAC validation, live GSTR upload/download, or 30-day GST session. | Cannot observe live GST portal API responses or live IMS portal sync. | Use official GST/IRP/NIC API schemas, TallyPrime 7.1 release docs, and offline GST JSON export/import validation. |
| **Live e-Invoice & e-Way Bill Generation** | Cannot generate live IRNs, QR codes, or e-Way Bills against government portals. | Cannot observe live IRP/NIC round-trips. | Validate offline JSON export payloads (`Alt+E`) and e-Invoice/e-Way Bill voucher flags/registers in EDU. |
| **Connected Banking** | Live bank payments (ICICI, Axis, SBI, Kotak) and live bank-feed sync are unavailable. | Cannot test live bank API calls. | Test Bank Reconciliation (`BRS`), Potential Matches UI, and Multi-Voucher Creation using sample bank statement files (Excel/CSV/MT940) in Finvia Test Company. |
| **Docs by Ira (AI Document Automation)** | Connected AI invoice scanning/auto-voucher service requires an active commercial/TSS license. | Cannot test live AI OCR ingestion in EDU. | Design Finvia's document-ingestion module from official TallyPrime 7.1 workflow specs. |
| **Remote Access, Tally.NET & Data Sync** | Multi-site Data Synchronization, Tally.NET remote access, and browser report access require active TSS/commercial licenses. | Cannot test live multi-location sync or Tally.NET relay. | Verify local XML-over-HTTP (`localhost:9000`) and ODBC in EDU; design sync from official TallyPrime Sync specs. |
| **WhatsApp & Live OAuth2 Email** | Connected WhatsApp Business sharing and live TSS-gated connected messaging cannot be executed end-to-end. | Cannot test live WhatsApp dispatch. | Verify Export (`Alt+E`) and E-mail configuration (`F12` / `Alt+M`) screens in EDU. |
| **Multi-User Concurrency** | Educational Edition is single-user local mode. | Cannot test multi-user record locking or concurrent voucher numbering. | Use **Tally.ERP 9 6.5.5 Silver Edition** (or official multi-user docs) to document single-user vs multi-user locking semantics. |

---

## 2. Features That CAN Be Tested in Educational Edition (Finvia Test Company)

* Company creation, `F11` Features, `F12` Configurations, Security roles & Audit Trail / Edit Log.
* Full Chart of Accounts (Groups, Ledgers, Cost Centres, Budgets, Scenarios, Multi-Currency).
* All Accounting, Inventory, Order, and Payroll vouchers on allowed dates (`1st`, `2nd`, `30th/31st`), including `Ctrl+H` modes, `Ctrl+L` Optional, `Ctrl+T` Post-Dated, and `Alt+A` Tax Analysis.
* Inventory masters (Items, Units, Godowns, Batches/Expiry, Price Lists, BOM/Manufacturing, Valuation methods).
* Offline GST master/voucher setup, HSN/SAC configuration, GST Registers, GSTR-1/3B/IMS Books View computation, and JSON/Excel export.
* TDS & TCS master setup, deduction calculations, and local return reports.
* Payroll masters, attendance, salary processing, and payslip/paysheet reports.
* All Gateway of Tally reports, drill-down paths, `Alt+F5` Detailed/Condensed, `Alt+F12`/`Ctrl+F12` filters, Cash/Funds Flow, and Ratio Analysis.
* Local **XML-over-HTTP (`localhost:9000`)**, **ODBC**, and **Export/Import (`Alt+E` / `Alt+O`)** using Finvia Test Company.
