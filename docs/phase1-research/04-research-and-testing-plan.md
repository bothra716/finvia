# Finvia Phase 1–N Research & Testing Plan

**Target:** Complete, independently implemented ERP application (**Finvia**) with **TallyPrime 7.1 functional parity**.
**Test Target:** **Finvia Test Company** only.

---

## 1. Governance & Non-Negotiable Restrictions

1. **No Installation Modification:** Neither TallyPrime 7.1 Educational Edition nor Tally.ERP 9 6.5.5 Silver Edition binaries, configs, or program directories will be modified.
2. **No Business Data Access:** Only the dedicated **Finvia Test Company** will be opened, queried, or exported.
3. **No License Bypass or Code Copying:** No licensing workarounds, no proprietary source/binary copying; all Finvia code will be written cleanly from observed behavior, documented schemas, and official specifications.
4. **No Unapproved Tool Installs:** Only existing host tools (Windows UI Automation, PowerShell, Node.js, REA MCP `rea@6.10.1`) will be used.
5. **No Application Development Yet:** Phase 1 is strictly research, inventory, and test-plan design.

---

## 2. Workstreams & Execution Order

| ID | Workstream | Primary Method | Reference Target | Deliverable |
| :--- | :--- | :--- | :--- | :--- |
| **W1** | **Company, Security, `F11` & `F12` Baseline** | UI walkthrough + UI Automation tree capture | TallyPrime 7.1 EDU (Finvia Test Company) | Complete `F11`/`F12` option matrix & default state table |
| **W2** | **Accounting Masters & Voucher Engine** | Voucher entry on 1st/2nd/31st + Ledger/Trial Balance verification | TallyPrime 7.1 EDU (Finvia Test Company) | Accounting rules, Cr/Dr & To/By behavior, Bill-wise & Cost Centre specs |
| **W3** | **Inventory, Batches, Godowns, Orders & BOM** | Multi-godown, batch/expiry, order-to-invoice & BOM walkthrough | TallyPrime 7.1 EDU (Finvia Test Company) | Inventory valuation, tracking-number linking, and stock journal specs |
| **W4** | **GST, IMS, TDS & TCS** | Offline tax configuration, `Alt+A` Tax Analysis, GSTR/IMS Books View, JSON export | TallyPrime 7.1 EDU (Finvia Test Company) | Tax calculation matrix, HSN/SAC rules, GSTR/IMS/TDS/TCS report specs |
| **W5** | **Banking & Reconciliation** | Sample bank statement import, BRS Potential Matches, Cheque config | TallyPrime 7.1 EDU (Finvia Test Company) | BRS matching rules, multi-voucher creation, cheque layout specs |
| **W6** | **Payroll & Statutory** | Employee/Pay Head setup, Attendance & Payroll (`Ctrl+F4`) runs | TallyPrime 7.1 EDU (Finvia Test Company) | Pay head formula engine, PF/ESI/PT/IT calculation specs |
| **W7** | **Reporting, Drill-Down & Keyboard Navigation** | Systematic traversal of Gateway of Tally, `Alt+G`, `Alt+F5`, `Alt+F12`/`Ctrl+F12` | TallyPrime 7.1 EDU (Finvia Test Company) | Complete report hierarchy, drill-down map, and shortcut table |
| **W8** | **XML-over-HTTP, ODBC & Import/Export** | Query `localhost:9000` XML & ODBC against Finvia Test Company; inspect `Alt+E` exports | TallyPrime 7.1 EDU (Finvia Test Company) | Exact XML `ENVELOPE` schemas, ODBC table catalog, Excel/JSON specs |
| **W9** | **EDU-Restricted Feature Verification** | Cross-check arbitrary dates & printing workflows; document connected APIs from official specs | Tally.ERP 9 6.5.5 Silver + Official TallyHelp / GST Specs | Gap-closure specification for EDU-blocked features |

---

## 3. Acceptance Criteria for Phase 1 Completion

* [x] Windows observation methods and REA MCP capabilities/gaps documented.
* [x] Official TallyPrime 7.1 documentation researched.
* [x] Comprehensive feature inventory covering modules, `F11`/`F12`, vouchers, reports, integrations, and shortcuts created.
* [x] Educational Edition limitations and mitigation matrix documented.
* [x] Structured research and testing plan saved in the Finvia workspace.
* [ ] User approval received before starting Phase 2 detailed testing on Finvia Test Company.
