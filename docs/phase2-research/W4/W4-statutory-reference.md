# W4 Statutory Reference — GST & Direct Tax (TDS/TCS) Effective-Date Matrix

**Purpose:** Record enacted statutory notifications, sections, effective dates, and historical vs. current rules for W4 research and Finvia's future effective-date-based compliance engine.  
**Test Entity:** `Finvia Test Company 2` (`C:\Tally\100002`) — Educational Edition (valid voucher dates: 1st, 2nd, and 31st of each month).  
**Synthetic Identifiers:** All GSTINs used in W4 are Mod-36 checksum-validated synthetic test GSTINs (never official GSTINs).

---

## 1. GST Rate Notifications & Classifications (Goods & Services)

| Item / Service | Official Classification | Enacted Notification / Provision | Rate | Effective Date / Historical Notes |
|---|---|---|---|---|
| **HDPE Granules** (Raw Material) | **HSN 3901** (`3901 20 00`: Polyethylene, specific gravity >= 0.94) | Notification No. 01/2017-Central Tax (Rate), Schedule III | **18% GST** (9% CGST + 9% SGST / 18% IGST), **Nil Cess** | Effective `01-Jul-2017` (retained at 18% under GST 2.0 rationalization). |
| **Moulded Plastic Containers / Packing Boxes** (Finished Goods) | **HSN 3923** (`3923 10 90`: Articles for conveyance/packing of goods, of plastics) | Notification No. 01/2017-Central Tax (Rate), Schedule III | **18% GST** (9% CGST + 9% SGST / 18% IGST), **Nil Cess** | Effective `01-Jul-2017`. |
| **Plastic Waste & Scrap** | **HSN 3915** (Waste, parings and scrap, of plastics) | Notification No. 01/2017-Central Tax (Rate), Schedule III | **18% GST** (9% CGST + 9% SGST / 18% IGST), **Nil Cess** | Subject to RCM from `01-Nov-2026` when procured from unregistered person (see §2). |
| **Job Work Manufacturing Services on Plastics** | **SAC 9988** (Manufacturing services on physical inputs owned by others) | Notification No. 11/2017-Central Tax (Rate), Heading 9988 (residual entry) | **18% GST** (9% CGST + 9% SGST / 18% IGST) | **Historical rule (`01-Oct-2019` to GST 2.0 12%-slab rationalization):** Notification 20/2019-CT(R) prescribed **12%** for general job work for a registered principal and **18%** for unregistered principals. **Current rule:** Residual/general job work on non-concessional goods (plastics/Ch. 39) is **18%** (5% applies only to specified sectors like textiles, food, leather, printing, pharma; 1.5% to diamonds). |

---

## 2. Reverse Charge Mechanism (RCM) — Effective-Date Rules

| Supply Category | Enacted Notification / Section | Statutory Rule | Effective Date | W4 Test Date Constraint |
|---|---|---|---|---|
| **GTA / Advocate / Security Services** | Notification No. 13/2017-CT (Rate) | Recipient liable to pay GST under RCM (e.g., GTA @ 5% without ITC or 12% forward charge; legal/security as specified). | `01-Jul-2017` | Valid on `01-Apr-2026` / `02-Apr-2026`. |
| **Plastic Waste & Scrap (HSN 3915) from Unregistered Supplier** | **Notification No. 04/2026-CT (Rate)** dated `27-Oct-2026` (with Notification 06/2026-CT & 07/2026-CT) | Registered recipient liable to pay GST under RCM on purchase of plastic waste & scrap (HSN 3915) from an unregistered supplier. | **`01-Nov-2026`** | **Must NOT be tested as RCM on `01-Apr-2026`.** Test on **`01-Nov-2026`** or **`02-Nov-2026`** (historical vs. effective-date behavior). |

---

## 3. Advance Receipts, ITC, Job Work, SEZ, Multi-GSTIN, Returns, E-Invoicing & E-Way Bills

| Topic | Enacted Provision / Notification | Statutory Requirement | Effective Date |
|---|---|---|---|
| **Advance Receipt — Goods** | **Notification No. 66/2017-CT** (Sec 148 CGST Act) | Registered regular taxpayers are **exempt** from paying GST on advances received for supply of **goods**; time of supply = invoice date. | `15-Nov-2017` |
| **Advance Receipt — Services** | **Sec 13(2), CGST Act, 2017** | Notification 66/2017-CT does **not** apply to services; GST is payable on receipt of advance for services (Receipt Voucher + tax adjustment on final invoice). | `01-Jul-2017` |
| **Interstate Transfer Between Distinct GSTINs** | **Sec 25(4) & Schedule I Para 2, CGST Act** | Supply of goods/services between distinct registrations of same PAN (e.g., Gujarat `24` → Maharashtra `27`) is a **taxable supply attracting IGST** even without consideration. | `01-Jul-2017` |
| **SEZ Supply for Authorised Operations** | **Sec 16, IGST Act, 2017** & **Rule 96A, CGST Rules (LUT Form RFD-11)** | Zero-rated supply to SEZ unit/developer **for authorised operations** without payment of IGST under valid LUT (or with IGST + refund). | `01-Jul-2017` |
| **Job Work & Form GST ITC-04** | **Sec 143 CGST Act**, **Rule 55** (Delivery Challan), **Notification 35/2021-CT** | Dispatch on Delivery Challan is not a supply; inputs must return within **1 year** (capital goods **3 years**). **ITC-04** filing: **Half-yearly** if turnover > ₹5 Cr; **Annual** if ≤ ₹5 Cr. | `01-Oct-2021` (frequency) |
| **GSTR-2B Reconciliation & ITC** | **Sec 16(2)(aa) CGST Act** & **Rule 36(4)** | ITC claimable only to the extent reflected in supplier-filed GSTR-1/IFF and auto-populated in static **GSTR-2B** statement. | `01-Jan-2022` (Sec 16(2)(aa)) |
| **E-Invoicing** | **Notification No. 10/2023-CT** (Rule 48(4)) | Mandatory for B2B & export supplies if aggregate turnover > **₹5 Crore** in any FY from 2017-18 onwards. *(Tested strictly offline in W4 — no live IRP/IRN generation).* | `01-Aug-2023` |
| **E-Way Bill** | **Rule 138, CGST Rules** & Gujarat State Notifications | Mandatory for interstate supply > **₹50,000**, and **mandatory irrespective of value** for interstate job-work movement. Gujarat intrastate movement requires e-way bill only for notified goods > ₹50,000 (exempt intra-city). *(Tested strictly offline).* | `01-Apr-2018` |

---

## 4. Direct Tax (TDS & TCS) — Income-tax Act, 2025 vs. Historical 1961 Act

| Provision | Applicable Period | Statutory Rule |
|---|---|---|
| **Income-tax Act, 2025 — Section 393 (TDS)** | **From `01-Apr-2026`** | Unified non-salary TDS section consolidating former 194C/194J/194I/194Q etc. into table-driven rules with 4-digit TRACES payment codes (Form 140 for resident TDS). TDS on contractor/job-work services is deducted on base value **excluding GST** when GST is indicated separately on the invoice. |
| **Income-tax Act, 2025 — Section 394 (TCS)** | **From `01-Apr-2026`** | Unified TCS section consolidating TCS provisions (Form 143). |
| **Former Section 206C(1H) (1961 Act)** | **Historical (up to `31-Mar-2026` / omitted prior)** | **Not applicable from `01-Apr-2026`.** Preserved in Finvia specification strictly as a historical rule for pre-`01-Apr-2026` periods. |
