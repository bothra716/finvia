# W1 Feature Parity Matrix (Company, Security, F11 & F12 Baseline)

**Status Legend:**
* **`Verified`** — Directly observed live in TallyPrime 7.1 EDU (`Finvia Test Company`) screenshots / UIA / REA evidence.
* **`Documented`** — Confirmed via official TallyHelp / TallyPrime 7.1 release documentation.
* **`Untested`** — Available in TallyPrime 7.1 EDU, not yet captured in W1 (or reassigned to W2–W7).
* **`Restricted`** — Blocked or limited in TallyPrime 7.1 Educational Edition (requires TSS/commercial license).

| Feature ID | Module / Area | Feature / Behavior | Status | Evidence / Reference |
| :--- | :--- | :--- | :--- | :--- |
| `W1-GW-001` | Gateway of Tally | Top navigation bar (`K`, `Y`, `Z`, `G`, `O`, `E`, `M`, `P`, `F1`) & `Alt+F` search | `Verified` | `W1_inspect_baseline_20261126_174239_085.png` |
| `W1-GW-002` | Gateway of Tally | Left company pane (`Current Period`, `Current Date`, `Name of Company`, `Date of Last Entry`) | `Verified` | `W1_inspect_baseline_20261126_174239_085.png` |
| `W1-GW-003` | Gateway of Tally | Right Gateway menu (`Masters`, `Transactions`, `Utilities`, `Reports`, `Quit`) & `F2`/`F3` buttons | `Verified` | `W1_inspect_baseline_20261126_174239_085.png` |
| `W1-CMP-001` | Company (`Alt+K`) | Company dropdown menu (`Create`, `Alter`, `Change F3`, `Select Alt+F3`, `Shut Ctrl+F3`) | `Verified` | `W1_diag_M3_WinForms_SendKeys_20261126_175539_343.png` |
| `W1-CMP-002` | Company Alteration | Core fields (`Company Name`, `Mailing Name`, `Address`, `State`, `Country`, `Pincode`, contacts, `FY`, `Books`, `Currency`) | `Verified` | `W1_03_company_alteration_20261126_180202_694.png` |
| `W1-CMP-003` | Form Navigation | `Esc` on highlighted input clears field; `Ctrl+Q` (`Q: Quit`) exits form; `Ctrl+A` (`A: Accept`) saves | `Verified` | `W1_FAIL_verify_company_20261126_180203_747.png` |
| `W1-SEC-001` | Security (`Alt+K > E`) | `Security And User Access` (`Control User Access to Company Data`, `E-mail ID for Browser Access`) | `Verified` | `W1_04_company_security_20261126_181211_027.png` |
| `W1-SEC-002` | Security (`Alt+K > E`) | Dependent fields (`Username (Administrator)`, `Password`, `E-mail ID for Browser Access`, `Enable Tally Audit features`, `Disallow opening in Educational Mode`, `Add Users after saving Security settings`) | `Verified` | `W1_09_security_dependent_fields_20261126_182714_743.png` |
| `W1-SEC-003` | TallyVault (`Alt+K > T`) | `TallyVault` encryption dialog, permanent-loss warning, `List of Companies` selector | `Verified` | `W1_05_company_tallyvault_20261126_181215_908.png` |
| `W1-F11-001` | `F11` Features | `Show more features` & `Show all features` progressive disclosure toggles | `Verified` | `W1_06_f11_company_features_default_20261126_181219_815.png` |
| `W1-F11-002` | `F11` Accounting | `Maintain Accounts`, `Bill-wise entry`, `Cost Centres`, `Interest Calculation` | `Verified` | `W1_06_f11_company_features_default_20261126_181219_815.png` |
| `W1-F11-003` | `F11` Inventory | 10 inventory toggles + `Enable Batches` → `Maintain Expiry Date for Batches` dependency | `Verified` | `W1_06_f11_company_features_default_20261126_181219_815.png` |
| `W1-F11-004` | `F11` Taxation | `GST`, `GST Rate/Details`, `TDS`, `TCS`, `VAT`, `Excise`, `Service Tax` | `Verified` | `W1_06_f11_company_features_default_20261126_181219_815.png` |
| `W1-F11-005` | `F11` Online Access | `Enable Browser Access for Reports`, `Enable Tally.NET Services for Remote Access & Synchronisation` | `Verified` (toggle) / `Restricted` (live service) | `W1_06_f11_company_features_default_20261126_181219_815.png` |
| `W1-F11-006` | `F11` Payroll | `Maintain Payroll` → `Enable Payroll Statutory` dependency | `Verified` | `W1_06_f11_company_features_default_20261126_181219_815.png` |
| `W1-F11-007` | `F11` Others | `Enable Payment Request (QR/link)`, `Enable multiple addresses`, `Mark modified vouchers` | `Verified` | `W1_06_f11_company_features_default_20261126_181219_815.png` |
| `W1-F12-001` | Gateway `F12` | `F12: Configure` on Gateway of Tally | `Verified (N/A in TallyPrime 7.1)` | `W1_FAIL_Verify_F12_Configure_screen_opened_20261126_181902_035.png` + TallyHelp |
| `W1-F12-002` | Global Settings (`F1`) | `F1: Help` menu (`11` items) & `F1: Help > Settings` menu (`License`, `Language`, `Country`, `Startup`, `Find`, `Display`, `Connectivity`) | `Verified` (menus) / `Documented` (sub-screens) | `W1_10_f1_help_menu_20261126_182720_759.png`, `W1_11_f1_settings_menu_20261126_182722_239.png` |
| `W1-F12-003` | Company `F12` | Context-specific `F12: Configure` inside `Company Alteration` (`5` toggles) | `Verified` | `W1_08_f12_company_alteration_configure_20261126_182346_651.png` |
| `W1-F12-004` | Master/Voucher/Report `F12` | Context-specific `F12` for Ledgers, Vouchers, Inventory, GST, Banking, Payroll, Reports | `Reassigned to W2–W7` | Scope split per W2–W7 workstreams |
| `W1-ONL-001` | Connected Services | Live `Connect`, `Remote Access`, `Browser Access`, `TallyPrime Cloud Access`, `License` activation | `Restricted` | Educational Edition / TSS required |

---

## Remaining Verification Gaps & EDU Restrictions (W1 Closure Record)
* **Untested Live Sub-Screens (`Documented`):** Individual sub-dialogs under `F1: Help > Settings` (`License`, `Language`, `Country`, `Startup`, `Find`, `Display`, `Connectivity`), `Create Company` (`Alt+K > C`) wizard, and `Company Alteration > F12` sub-options (`Set Edit Log applicability = Yes`, `Provide Additional Base Currency details = Yes`).
* **EDU-Restricted Features:** Live `Tally.NET` / `Remote Access` / `Browser Access` sessions, `TallyPrime Cloud Access`, `Profile`, and commercial license management.
