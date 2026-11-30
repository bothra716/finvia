# Phase 2 — W3 Research Plan: Inventory, Stock Management, Orders & Manufacturing

**Target:** TallyPrime 7.1 Educational Edition (`Finvia Test Company 2` ONLY, `C:\Tally\100002`)
**Execution Mode:** Autonomous Interactive Desktop Watcher (`Start-DesktopWatcher.ps1` + `TallyAutomation.psm1`)
**Guardrails:** Exact `Finvia Test Company 2` verification, `Test-TallyFatalError` (OS modal + `tallyerr.log` check), `tx_ledger` duplicate prevention, verified backups before major batches.

---

## 1. Realistic Plastic Manufacturing Dummy Dataset
To test all 20 W3 areas end-to-end without touching live data:
* **Accounting Baseline (Preserved from W2):** `Finvia Bank` (`₹10,000.00 Dr`), `Finvia Capital` (`₹10,000.00 Cr`), `Finvia Customer A` (`Sundry Debtors`), `Finvia Vendor B` (`Sundry Creditors`), `Finvia Rent Expense` (`Indirect Expenses`).
* **New W3 Accounting Ledgers:**
  * `Finvia Purchases` (`Purchase Accounts`)
  * `Finvia Sales` (`Sales Accounts`)
  * `Finvia Moulding Labour` (`Direct Expenses` — for Manufacturing Journal additional cost)
  * `Finvia Moulders (Job Worker)` (`Sundry Creditors` — for Job Work Out)
  * `Finvia Job Client` (`Sundry Debtors` — for Job Work In)
* **Units of Measure:**
  * Simple: `Kg` (Kilograms, decimal places `2`), `Pcs` (Pieces, decimal places `0`), `Box` (Packing Boxes, decimal places `0`)
  * Compound: `Doz` (`1 Doz = 12 Pcs`)
  * Alternate Unit on Item: `Moulded Plastic Container` base `Pcs`, alternate `Box` (`1 Box = 24 Pcs`)
* **Godowns / Locations:**
  * `Main Factory Godown` (Raw materials & production)
  * `Finished Goods Store` (Finished plastic products)
  * `Job Worker - Finvia Moulders` (Third-party godown: `Our Stock with Third Party = Yes`)
* **Stock Groups & Categories:**
  * Stock Groups: `Raw Materials`, `Finished Plastic Products`, `Packing Materials`, `Plastic Scrap`
  * Stock Categories: `HDPE Grade`, `Consumer Containers`
* **Stock Items:**
  * `HDPE Granules` (`Raw Materials` / `HDPE Grade`, Unit: `Kg`, Batch-wise: `Yes`, Mfg/Expiry: `Yes`, Valuation: `FIFO`, Opening Stock: `100.00 Kg @ ₹100 = ₹10,000.00` in `Main Factory Godown`, Batch `HDPE-B1`, Mfg `1-Apr-26`, Exp `31-Mar-27`, Reorder Level: `50 Kg`)
  * `Color Masterbatch` (`Raw Materials` / `HDPE Grade`, Unit: `Kg`, Valuation: `Avg. Cost`, Opening Stock: `20.00 Kg @ ₹250 = ₹5,000.00` in `Main Factory Godown`)
  * `Packing Box 24P` (`Packing Materials`, Unit: `Box`, Valuation: `Avg. Cost`, Opening Stock: `10 Box @ ₹50 = ₹500.00` in `Main Factory Godown`)
  * `Moulded Plastic Container` (`Finished Plastic Products` / `Consumer Containers`, Base Unit: `Pcs`, Alternate Unit: `Box` (`1 Box = 24 Pcs`), Batch-wise: `Yes`, Valuation: `Avg. Cost`, Multiple BOMs: `Standard 24P BOM` and `Bulk Export BOM`)
  * `Plastic Scrap` (`Plastic Scrap`, Unit: `Kg`, Valuation: `Avg. Cost` — co-product / by-product from Manufacturing Journal)

---

## 2. W3 Feature Inventory & Test Batches (20 Areas)

| Batch | Areas Covered | Verification Target |
| :--- | :--- | :--- |
| **Batch 0 (Baseline)** | `InspectOnly`, `F11` Inventory features, `F12` Stock Item & Voucher configurations, `Create Master` Inventory list | Capture baseline `F11`, enable Batches/Expiry/Godowns/Job Work/Price Levels, capture `F12` toggles |
| **Batch 1 (Masters & Opening Stock)** | #1 Stock Groups/Categories/Items, #2 Simple/Compound/Alternate Units, #3 Godowns, #4 Batches/Mfg/Expiry, #5 Opening Stock, #14 Valuation (`FIFO` / `Avg. Cost`), #15 Reorder Levels | Verify `Chart of Accounts -> Stock Items`, `Godown Summary`, `Batch Summary`, `Stock Summary` (`₹15,500.00` Opening Stock), `Balance Sheet` Opening Stock |
| **Batch 2 (Orders, Notes, Invoices & Pricing)** | #6 Purchase/Sales Item Invoices, #7 PO & SO, #8 Receipt/Delivery Notes, #9 Rejections In/Out, #15 Negative Stock, #16 Price Lists/Levels/Discounts/Alt Qty | End-to-end PO -> Receipt Note -> Rejections Out -> Purchase; SO -> Delivery Note -> Rejections In -> Sales; `Order Outstandings`; `Price List` (`Wholesale` / `Retail`) auto-rate & discount; Negative Stock warning |
| **Batch 3 (Transfers, Physical Stock, BOM, Manufacturing & Job Work)** | #3 Stock Transfers, #10 Stock Journal & Physical Stock, #11 Multiple BOMs, #12 Manufacturing Journal (consumption, FG, scrap/by-product, extra cost), #13 Job Work In & Job Work Out | Inter-godown transfer; Physical Stock count adjustment; Manufacturing Journal using `Standard 24P BOM` + `Bulk Export BOM` + `Plastic Scrap` + `Finvia Moulding Labour`; Job Work Out (`Material Out` -> `Material In`) & Job Work In reconciliation |
| **Batch 4 (Valuation, Reports, Integration, Lifecycle & Reconciliation)** | #14 Valuation comparison (`FIFO` vs `Avg. Cost`), #17 `Stock Summary`, `Movement Analysis`, `Ageing Analysis`, `Batch/Godown/Order` reports, #18 Accounting integration (`BS`, `P&L`, `TB`), #19 Voucher `Alter`/`Cancel`/`Delete` | Verify `FIFO` vs `Avg. Cost` closing stock math, COGS in `P&L`, `Closing Stock` in `BS`, Alter/Cancel/Delete recalculation, and final independent mathematical reconciliation |

---

## 3. Backup Checkpoints Planned
1. `FTC2_100002_w3_baseline_20261127` (Before any W3 changes — already created & verified)
2. `FTC2_100002_w3_post_masters_20261127` (After Batch 1 masters & opening stock)
3. `FTC2_100002_w3_post_orders_20261127` (After Batch 2 orders, notes & invoices)
4. `FTC2_100002_w3_post_mfg_20261127` (After Batch 3 BOM, manufacturing & job work)
