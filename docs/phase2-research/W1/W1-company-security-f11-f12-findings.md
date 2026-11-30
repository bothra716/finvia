# Phase 2 — W1 Findings: Company, Security, F11 & F12 Baseline

**Target:** TallyPrime 7.1 Educational Edition (`C:\tallynew\tally.exe`, PE32+ `x86_64`, SHA-256 `7832f706...03607`)
**Test Company:** `Finvia Test Company` (only company loaded)
**Evidence Directory:** `docs/phase2-research/W1/screenshots/`

---

## 1. Gateway of Tally & Top Navigation Bar (Verified)

**Evidence:** [W1_inspect_baseline_20261126_174239_085.png](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/screenshots/W1_inspect_baseline_20261126_174239_085.png)

* **Window Class & UIA:** Custom Win32 canvas (`ClassName: "Ganeshji"`, `Title: "TallyPrime"`, `UiaElements: []`).
* **Top Bar Menus:**
  * `K: Company` (`Alt+K`) | `Y: Data` (`Alt+Y`) | `Z: Exchange` (`Alt+Z`) | `G: Go To` (`Alt+G`) | `O: Import` (`Alt+O`) | `E: Export` (`Alt+E`) | `M: Share` (`Alt+M`) | `P: Print` (`Alt+P`) | `F1: Help` (`F1`)
  * Global search bar: `Find details entered in masters and transactions. (Alt+F)`
* **Left Pane:** `CURRENT PERIOD` (`1-Apr-26 to 31-Mar-27`), `CURRENT DATE` (`Wednesday, 1-Apr-2026`), `NAME OF COMPANY` (`Finvia Test Company`, `(Schedule Backup)`), `DATE OF LAST ENTRY` (`No Vouchers Entered`).
* **Right Menu (`Gateway of Tally`):**
  * **MASTERS:** `Create`, `Alter`, `Chart of Accounts` (`H`)
  * **TRANSACTIONS:** `Vouchers` (`V`), `Day Book` (`K`)
  * **UTILITIES:** `Banking` (`N`)
  * **REPORTS:** `Balance Sheet` (`B`), `Profit & Loss A/c` (`P`), `Stock Summary` (`S`), `Ratio Analysis` (`R`), `Display More Reports` (`D`), `Dashboard` (`O`), `Quit` (`Q`)
* **Right Button Bar on Gateway:** `F2: Date`, `F3: Company` (**Note:** `F12: Configure` is intentionally absent on Gateway of Tally).

---

## 2. Company Menu (`Alt+K`) (Verified)

**Evidence:** [W1_diag_M3_WinForms_SendKeys_20261126_175539_343.png](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/screenshots/W1_diag_M3_WinForms_SendKeys_20261126_175539_343.png)

| Group | Item | Hotkey / Shortcut | State in EDU (`Finvia Test Company`) |
| :--- | :--- | :--- | :--- |
| **Company** | `Create` | `C` | Enabled |
| **Company** | `Alter` | `A` | Enabled |
| **Company** | `ChanGe` | `G` / `F3` | Enabled |
| **Company** | `Select` | `S` / `Alt+F3` | Enabled |
| **Company** | `SHut` | `H` / `Ctrl+F3` | Enabled |
| **ONLINE ACCESS** | `COnnect` | `O` | Enabled (requires TSS/net to connect) |
| **ONLINE ACCESS** | `Disconnect` | `D` | Disabled (greyed out when not connected) |
| **ONLINE ACCESS** | `ConnectiVity Status` | `V` | Disabled (greyed out when not connected) |
| **ONLINE ACCESS** | `ReMote Access` | `M` | Enabled |
| **ONLINE ACCESS** | `Browser Access` | `B` | Enabled |
| **CONFIGURE** | `Features` | `F` / `F11` | Enabled |
| **CONFIGURE** | `SEcurity` | `E` | Enabled |
| **CONFIGURE** | `TallyVault` | `T` | Enabled |
| **CONFIGURE** | `ONline Access` | `N` | Enabled |

---

## 3. Company Alteration (`Alt+K` → `A`) (Verified)

**Evidence:** [W1_03_company_alteration_20261126_180202_694.png](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/screenshots/W1_03_company_alteration_20261126_180202_694.png), [W1_FAIL_verify_company_20261126_180203_747.png](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/screenshots/W1_FAIL_verify_company_20261126_180203_747.png)

| Field | Observed Value (`Finvia Test Company`) | Behavioral / Validation Notes |
| :--- | :--- | :--- |
| `Company Name` | `Finvia Test Company` | Required; pressing `Esc` once while text is highlighted clears the field rather than exiting the form |
| `Mailing Name` | `Finvia Test Company` | Auto-defaults to Company Name |
| `Address` | `Relief Road / Kalupur / Ahmedabad` | Multi-line address block |
| `State` | `Gujarat` | List of States |
| `Country` | `India` | Drives regional/currency/tax defaults |
| `Pincode` | `380001` | Postal code |
| `Telephone` | *(blank)* | Optional |
| `Mobile` | `+91 - 9898989898` | Optional |
| `Fax` | *(blank)* | Optional |
| `E-mail` | `finviatest@company.com` | Optional |
| `Website` | *(blank)* | Optional |
| `Financial year beginning from` | `1-Apr-26` | Accounting FY start date |
| `Books beginning from` | `1-Apr-26` | Must be `>= Financial year beginning from` |
| `Base Currency symbol` | `₹` | Derived from Country (`India`) |
| `Formal name` | `INR` | Derived from Country (`India`) |

* **Action Bar:** `Q: Quit` (`Ctrl+Q`), `A: Accept` (`Ctrl+A`), `F12: Configure` (bottom-right, context-sensitive).

---

## 4. Security And User Access (`Alt+K` → `E`) (Verified)

**Evidence:** [W1_04_company_security_20261126_181211_027.png](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/screenshots/W1_04_company_security_20261126_181211_027.png), [W1_09_security_dependent_fields_20261126_182714_743.png](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/screenshots/W1_09_security_dependent_fields_20261126_182714_743.png)

* **Default State (`Finvia Test Company`):**
  * `Company Name`: `Finvia Test Company` (read-only header)
  * `Control User Access to Company Data`: `No` (verified unchanged after discarding temporary `Yes` toggle via `Ctrl+Q` → `Quit ? Yes`)
  * `E-mail ID for Browser Access`: *(blank)*
* **Dependent Fields Revealed When `Control User Access to Company Data = Yes`:**
  * `Username (Administrator)`: `<blank>` (required)
  * `Password`: `<blank>` (required)
  * `E-mail ID for Browser Access`: `<blank>`
  * `Enable Tally Audit features`: `No`
  * `Disallow opening in Educational Mode`: `No`
  * `Add Users after saving Security settings`: `No`
* **Action Bar:** `Q: Quit` (`Ctrl+Q`), `A: Accept` (`Ctrl+A`).

---

## 5. TallyVault (`Alt+K` → `T`) (Verified)

**Evidence:** [W1_05_company_tallyvault_20261126_181215_908.png](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/screenshots/W1_05_company_tallyvault_20261126_181215_908.png)

* **Warning Banner:** *"TallyVault Password encrypts your Company Data. (If you forget your TallyVault Password, you will permanently lose access to your Company Data.)"*
* **Fields:** `Company Name` (selectable from `List of Companies` on right: `Finvia Test Company (100000)`), `Password`.
* **Action Bar:** `Q: Quit` (`Ctrl+Q`), `A: Accept` (`Ctrl+A`).

---

## 6. `F11` Company Features Alteration (Verified)

**Evidence:** [W1_06_f11_company_features_default_20261126_181219_815.png](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/screenshots/W1_06_f11_company_features_default_20261126_181219_815.png) and [W1_06b_f11_verify_unchanged_20261126_181550_763.png](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/screenshots/W1_06b_f11_verify_unchanged_20261126_181550_763.png)

* **Header Toggles:** `Show more features: Yes`, `Show all features: Yes`
* **Accounting:**
  * `Maintain Accounts`: `Yes`
  * `Enable Bill-wise entry`: `Yes`
  * `Enable Cost Centres`: `No`
  * `Enable Interest Calculation`: `Yes`
* **Inventory:**
  * `Maintain Inventory`: `Yes`
  * `Integrate Accounts with Inventory`: `Yes`
  * `Enable multiple Price Levels`: `No`
  * `Enable Batches`: `No` → **Dependency:** `Maintain Expiry Date for Batches` (`No`, greyed out/disabled until `Enable Batches = Yes`)
  * `Enable Job Order Processing`: `No`
  * `Enable Cost Tracking`: `No`
  * `Enable Job Costing`: `No`
  * `Use Discount column in invoices`: `Yes`
  * `Use separate Actual and Billed Quantity columns in invoices`: `No`
* **Taxation:**
  * `Enable Goods and Services Tax (GST)`: `Yes` → sub-option `Set/Alter Company GST Rate and Other Details`: `No`
  * `Enable Tax Deducted at Source (TDS)`: `No`
  * `Enable Tax Collected at Source (TCS)`: `No`
  * `Enable Value Added Tax (VAT)`: `No`
  * `Enable Excise`: `No`
  * `Enable Service Tax`: `No`
* **Online Access:**
  * `Enable Browser Access for Reports`: `Yes`
  * `Enable Tally.NET Services for Remote Access & Synchronisation`: `No`
* **Payroll:**
  * `Maintain Payroll`: `No` → **Dependency:** `Enable Payroll Statutory` (`No`, greyed out/disabled until `Maintain Payroll = Yes`)
* **Others:**
  * `Enable Payment Request to share payment link/QR code`: `No`
  * `Enable multiple addresses`: `No`
  * `Mark modified vouchers`: `No`
* **Right Button Bar:** `I: More Details`.

---

## 7. Company Alteration `F12: Configure` (`Alt+K` → `A` → `F12`) (Verified)

**Evidence:** [W1_08_f12_company_alteration_configure_20261126_182346_651.png](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/screenshots/W1_08_f12_company_alteration_configure_20261126_182346_651.png)

| Configuration Option | Default (`Finvia Test Company`) |
| :--- | :--- |
| `Provide Contact Details` | `Yes` |
| `Set Edit Log applicability` | `No` |
| `Use TallyVault Password to encrypt Company Data` | `No` |
| `Use User Access Control` | `No` |
| `Provide Additional Base Currency details` | `No` |

---

## 8. `F1: Help` & `F1: Help > Settings` (Global Settings) (Menu Verified; Sub-Screens Documented)

**Evidence:** [W1_10_f1_help_menu_20261126_182720_759.png](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/screenshots/W1_10_f1_help_menu_20261126_182720_759.png), [W1_11_f1_settings_menu_20261126_182722_239.png](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/screenshots/W1_11_f1_settings_menu_20261126_182722_239.png)

### `F1: Help` Menu (Verified)
* `TallyHelp` (`Ctrl+F1` / `H`), `What's New` (`N`), `Upgrade` (`U`), `TallyShop` (`T`), `TRoubleshooting >` (`R`), `Settings >` (`S`), `TDLs & AddOns` (`O`), `ProFile` *(greyed out)*, `ABout` (`B`), `SubsCriptions & Services` (`C`), `TAllyPrime Cloud Access` (`A`).

### `F1: Help > Settings` Menu (Verified) & Sub-Screens (Documented / Untested Live)
* **`License >` (`L`):** *(Documented, untested live)* — View license status, Activate, Reactivate, Surrender, Update, Configure Gateway/Network license.
* **`LanGuage >` (`G`):** *(Documented, untested live)* — Display Language (`Ctrl+K`) and Data Entry Language (`Ctrl+W`).
* **`Country` (`C`):** *(Documented, untested live)* — Base Country/State defaults, Date & Number Format (separators, `DD-MM-YYYY`).
* **`Startup` (`S`):** *(Documented, untested live)* — Load companies on startup, Open Dashboard on loading a company.
* **`Find` (`F`):** *(Documented, untested live)* — Search (`Alt+F`) configuration.
* **`Display` (`D`):** *(Documented, untested live)* — Visual scaling, theme/display preferences.
* **`CoNnectivity` (`N`):** *(Documented, untested live)* — Client/Server HTTP port, ODBC Server, Proxy Server, HTTP timeout / absolute URL settings.

### Gateway `F12` Architectural Finding (Verified)
* **Verified via [W1_FAIL_Verify_F12_Configure_screen_opened_20261126_181902_035.png](file:///c:/Users/mukes/OneDrive/Desktop/finvia/docs/phase2-research/W1/screenshots/W1_FAIL_Verify_F12_Configure_screen_opened_20261126_181902_035.png) & TallyHelp:** TallyPrime 7.1 has **no `F12: Configure` on Gateway of Tally**. Global settings live in `F1: Help > Settings`, and `F12: Configure` is strictly context-sensitive inside active Masters/Vouchers/Reports (covered in **W2–W7**).
