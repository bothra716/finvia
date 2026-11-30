# W3 Findings: Inventory, Stock Management, Orders & Manufacturing (TallyPrime 7.1 EDU)

**Target Company:** `Finvia Test Company 2` (`C:\Tally\100002`) — TallyPrime 7.1 Educational Edition (`1-Apr-26` and `2-Apr-26` date constraint).

## 1. Key Architectural & Behavioural Findings

### 1.1 Units, Compound Units & Alternate Units
- Simple units (`Kg`, `Pcs`, `Box`, `Doz`) and compound units (`Doz of 12 Pcs`) are supported cleanly.
- Stock items support a Base Unit (`Pcs`) plus an Alternate Unit (`1 Box = 24 Pcs`) with automatic conversion in both Stock Item Allocations and invoice Quantity (`24 Pcs (1 Box)`).
- Enabling `F11 -> Use separate Actual and Billed Quantity columns in invoices = Yes` adds `Actual` and `Billed` sub-columns on `Sales`, `Purchase`, `Delivery Note`, `Receipt Note`, and `Sales Order` / `Purchase Order`.

### 1.2 Godowns, Locations & Third-Party Stock
- Godowns (`Main Factory Godown`, `Finished Goods Store`) and third-party job-worker godowns (`Job Worker - Finvia Moulders` with `Our Stock with Third Party = Yes`) track stock balances independently while rolling up into company-wide `Stock Summary`.
- Inter-godown `Stock Journal` (`Alt+F7`) transfers (`10.00 Kg HDPE Granules`, batch `HDPE-B1`, `Main Factory Godown` -> `Finished Goods Store`) preserve batch identity and rate (`₹100.00/Kg`), and when transferring into an empty godown, typing an existing batch name triggers a `New Number` confirmation prompt.

### 1.3 Batch-wise Inventory, Manufacturing & Expiry Dates
- Enabling `F11 -> Enable Batches = Yes` and `Maintain Expiry Date for Batches = Yes` allows per-item `Maintain in Batches`, `Track Date of Manufacturing`, and `Use Expiry Dates`.
- On **Inward** allocations (`Receipt Note`, `Stock Journal` Destination, `Material In`), if `Use Expiry Dates = Yes` and `Expiry Date` is blank, `Ctrl+A` jumps to `Expiry Date` rather than closing the modal until a valid future expiry date (e.g., `31-3-2027`) is provided.

### 1.4 Order Management & Rejections Flow
- **Purchase cycle:** `Purchase Order (PO-001: 50 Kg @ ₹110)` -> `Receipt Note (RN-001: 50 Kg, HDPE-B2)` -> `Rejections Out (10 Kg against RN-001)` -> `Purchase (40 Kg @ ₹110 = ₹4,400.00 against RN-001)` clears `Purchase Bills to Come` in P&L and leaves `10.00 Kg (₹1,100.00)` pending in `Purchase Orders (Due Only)`.
- **Sales cycle:** `Sales Order (SO-001: 48 Pcs)` -> `Delivery Note (DN-001: 24 Pcs, FG-B1)` -> `Rejections In (4 Pcs against DN-001)` -> `Sales (20 Pcs @ ₹25 = ₹500.00 against DN-001)` clears `Sales Bills to Make` in P&L and leaves `28 Pcs (₹700.00)` pending in `Sales Orders (Due Only)`.

### 1.5 Discounts & Price Lists (Discrepancy #2 Resolved)
- **Root Cause:** `Delivery Note #1` recorded `₹600.00` instead of `₹570.00` (`5%` discount from `Retail` Price List) because `F11 -> Use Discount column in invoices` was `No`.
- **Sub-modal Discovery:** Setting `F11 -> Use Discount column in invoices = Yes` opens a `Discount Format` sub-modal (`Percentage`, `Amount`, `Both Percentage & Amount`).
- **Functional Verification:** Once `Percentage` was confirmed and `F11` saved, `Sales #2` (`Finvia Customer A`, `Price Level: Retail`, `1 Box = 24 Pcs @ ₹25.00`) automatically applied `Disc % = 5 %` and computed **`Amount = ₹570.00`**, updating `Finvia Sales` in P&L to **`₹1,070.00`**.

### 1.6 Multiple BOMs, By-Product/Scrap & Additional Manufacturing Costs (Discrepancy #1 Resolved)
- **Multiple BOMs:** `Moulded Plastic Container` supports multiple BOMs (`Standard 24P BOM` for `24 Pcs` and `Bulk Export BOM` for `120 Pcs`).
- **Co-Product / By-Product / Scrap Allocation:** `Manufacturing Journal #1` (`Standard 24P BOM`) produced `24 Pcs` finished goods (`90%` cost = `₹283.50`, `₹11.81/Pcs`) and `0.20 Kg` `Plastic Scrap` (`10%` cost = `₹31.50`, `₹157.50/Kg`) from `₹315.00` raw/packing components.
- **Additional Manufacturing Cost Capitalization:** `Manufacturing Journal #2` (`Bulk Export BOM`, `120 Pcs`, `FG-B2`) consumed `₹1,575.00` components (`12.00 Kg HDPE @ ₹100 + 0.50 Kg Color @ ₹250 + 5 Box @ ₹50`) and added `Finvia Moulding Labour ₹120.00` (`Total Addl. Cost: ₹120.00`), yielding `Effective Cost = ₹1,695.00` (`₹14.13/Pcs`).
- **Accounting Impact:** Additional cost in `Manufacturing Journal` capitalizes into `Closing Stock` (`+₹120.00`) without automatically crediting a liability/bank ledger; the corresponding expense entry (`Payment` / `Journal`) must be booked separately to offset the `Closing Stock` credit in P&L.

### 1.7 Physical Stock & Negative Stock Validation
- `Physical Stock` (`Ctrl+F7`) on `Packing Box 24P` (`8 Box` counted vs `9 Box` book) automatically wrote off `1 Box (₹50.00)` shrinkage in `Closing Stock` / `Gross Profit`.
- Attempting `Sales (F8)` on `0`-stock `Moulded Plastic Container` triggered TallyPrime's native `Warning: Negative stock. (-)1 Pcs` validation.

### 1.8 Job Work Out & Job Work In
- With `F11 -> Enable Job Order Processing = Yes`, `Job Work Out Order`, `Job Work In Order`, `Material Out`, and `Material In` are active under `F10 -> Other Vouchers`.
- `Job Work Out Order (JW-OUT-001)` with `Track Components = Yes` auto-expands `Components Allocations` from `Standard 24P BOM` (`2.40 Kg HDPE`, `0.10 Kg Color`, `1 Box`), while `Track Components = No` allows direct order rate entry (`24 Pcs @ ₹5.00 = ₹120.00`).
- `Material Out #1` (`10.00 Kg HDPE-B1` -> `Job Worker - Finvia Moulders`) and `Material In #1` (`2.00 Kg` returned unused -> `Main Factory Godown`, `Consider as Scrap = No`) reconciled third-party godown stock to **`8.00 Kg (₹800.00)`** while keeping company-wide `HDPE Granules` at `125.60 Kg`.
- `Job Work In Order (JW-IN-001)` for `Finvia Job Client` (`24 Pcs`) auto-populated `₹13.74/Pcs` (`₹329.76`).

### 1.9 Stock Valuation Methods & Voucher Lifecycle
- `Stock Summary -> F8: Valuation` exposes 14 valuation methods (`At Zero Cost`, `At Zero Price`, `Avg. Cost`, `Avg. Price`, `Default`, `FIFO`, `FIFO Perpetual`, `Last Purchase Cost`, `Last Sale Price`, `LIFO Annual`, `LIFO Perpetual`, `Monthly Avg. Cost`, `Std. Cost`, `Std. Price`).
- `Stock Journal #2` (`1 Box Packing Box 24P`) was created, opened in `Inventory Voucher Alteration (Secondary)`, cancelled (`Alt+X -> (cancelled)`), and deleted (`Alt+D`), restoring `Stock Summary` cleanly to `₹19,394.75`.


## 6. Deep W3 Functional Verification (Pre-Approval Batch)
**Pre-Deep-Test Backup:** `FTC2_100002_w3_pre_deep_20261127` (`27/27` files, `1,612,288` bytes).

### 6.1 Job Work Out Lifecycle with `Track Components = Yes` (`JW-OUT-002`)
- **Order with BOM (`W3_33b`):** `Job Work Out Order No. 2` (`JW-OUT-002`) created for `Finvia Moulders (Job Worker)` to manufacture `24 Pcs (1 Box)` `Moulded Plastic Container` (`JW-B2`) with `Track Components = Yes` (`Standard 24P BOM`: `2.40 Kg HDPE-B1`, `0.10 Kg CM-JW2`, `1 Box Packing Box 24P`, total `₹329.76`, `₹13.74/Pcs`).
- **Component Dispatch (`Material Out No. 2`, `W3_33f`–`W3_33o`):** Selecting `JW-OUT-002` in `Item Allocations` auto-populated `Godown`, `Batch`, `Quantity`, `Rate`, `Amount`, `Mfg Dt.`, and `Expiry Date`. Dispatched all 3 BOM components (`₹339.00`) to `Job Worker - Finvia Moulders`.
- **Finished Goods Receipt (`Material In No. 2`, `W3_34c`–`W3_34e`):** Received `24 Pcs (1 Box)` `Moulded Plastic Container` (`JW-B2`) into `Finished Goods Store` against `JW-OUT-002` (`₹329.76`), closing `JW-OUT-002` completely (`0` pending in `Job Orders Details` `W3_35i`, while `JW-OUT-001` remained pending).
- **Scrap & Unused Material Return (`Material In No. 3`, `W3_34f`–`W3_34g`):** Returned `0.10 Kg Plastic Scrap` (`Consider as Scrap = Yes @ ₹20.00 = ₹2.00`) and `0.50 Kg HDPE Granules` (`HDPE-B1 @ ₹110.00 = ₹55.00`) from `Job Worker - Finvia Moulders` to `Main Factory Godown`.
- **Job Worker Charges Invoice (`Purchase No. 2`, `W3_34h`):** Recorded `Accounting Invoice` `JW-BILL-002` for `Finvia Moulders (Job Worker)` debiting `Finvia Moulding Labour` `₹120.00`.

### 6.2 Job Work In Lifecycle & Customer-Owned Stock Separation
- **Third-Party Godown (`W3_36b`–`W3_36d`):** Enabled `Godown Creation -> F12 -> Enable third party stock details = Yes` and created `Client Stock - Finvia Job Client` (`Our stock with third party = No`, `Third party stock with us = Yes`).
- **Customer Material Receipt (`Material In No. 4`, `W3_36e`):** Received `5.00 Kg HDPE Granules` (`CLIENT-B1`, `₹550.00`) from `Finvia Job Client` into `Client Stock - Finvia Job Client`.
- **Owned vs Customer Stock Isolation (`W3_36f`):** Verified `Stock Summary` (`HDPE Granules = 125.60 Kg`, `₹12,989.00`) **excluded** the `5.00 Kg (₹550.00)` customer-owned stock in `Client Stock - Finvia Job Client`.
- **Processing, Dispatch & Service Billing:** Processed `2.40 Kg HDPE Granules (CLIENT-B1)` into `24 Pcs Moulded Plastic Container (CLIENT-FG1)` via `Stock Journal No. 3` (`W3_36i`), dispatched `24 Pcs (₹329.76)` via `Material Out No. 3` against `JW-IN-001` (`W3_36j`), and billed `Finvia Job Client` `₹150.00` for `Job Work Service Charges` (`Direct Incomes`) via `Sales No. 3` (`W3_36k`).

### 6.3 14-Method Stock Valuation Comparison (`Valuation Test Item`)
Controlled test on `Valuation Test Item` (`Pcs`, `Std. Cost = ₹120.00`, `Std. Price = ₹220.00`): Purchase `10 Pcs @ ₹100.00` (`VAL-P1`) + Purchase `10 Pcs @ ₹150.00` (`VAL-P2`) - Sales `12 Pcs @ ₹200.00` = **Closing `8 Pcs`** (`W3_38_01`–`W3_38_14`):

| # | Valuation Method | Expected Rate (₹) | Expected Value (₹) | Observed Rate (₹) | Observed Value (₹) | Match |
|---|---|---:|---:|---:|---:|---|
| 1 | `At Zero Cost` | `0.00` | `0.00` | *(blank)* | *(blank / 0.00)* | Exact |
| 2 | `At Zero Price` | `0.00` | `0.00` | *(blank)* | *(blank / 0.00)* | Exact |
| 3 | `Avg. Cost` | `125.00` | `1,000.00` | `125.00` | `1,000.00` | Exact |
| 4 | `Avg. Price` | `200.00` | `1,600.00` | `200.00` | `1,600.00` | Exact |
| 5 | `Default` | `125.00` | `1,000.00` | `125.00` | `1,000.00` | Exact |
| 6 | `FIFO` | `150.00` | `1,200.00` | `150.00` | `1,200.00` | Exact |
| 7 | `FIFO perpetual` | `150.00` | `1,200.00` | `150.00` | `1,200.00` | Exact |
| 8 | `Last Purchase Cost` | `150.00` | `1,200.00` | `150.00` | `1,200.00` | Exact |
| 9 | `Last Sale Price` | `200.00` | `1,600.00` | `200.00` | `1,600.00` | Exact |
| 10 | `LIFO Annual` | `100.00` | `800.00` | `100.00` | `800.00` | Exact |
| 11 | `LIFO Perpetual` | `100.00` | `800.00` | `100.00` | `800.00` | Exact |
| 12 | `Monthly Avg. Cost` | `125.00` | `1,000.00` | `125.00` | `1,000.00` | Exact *(same-month EDU)* |
| 13 | `Std. Cost` | `120.00` | `960.00` | `120.00` | `960.00` | Exact |
| 14 | `Std. Price` | `220.00` | `1,760.00` | `220.00` | `1,760.00` | Exact |

### 6.4 Qty/Rate Alteration Recalculation, Expiry Validation & EDU Restrictions
- **Qty & Rate Alteration (`W3_39a`, `W3_39b`):** Altered `Purchase No. 4` (`VAL-P2`) from `10 Pcs @ ₹150.00 (₹1,500.00)` to `15 Pcs @ ₹160.00 (₹2,400.00)`. Verified `Finvia Vendor B` & `Finvia Purchases` increased by `+₹900.00` (`₹6,900.00 -> ₹7,800.00`), `Valuation Test Item` recalculated to `13 Pcs @ ₹136.00 = ₹1,768.00`, and `Stock Summary` rose from `₹20,780.51` to `₹21,548.51`.
- **Batch Expiry Validation (`W3_39c`):** Entering `Expiry Date = 31-3-2026` earlier than `Mfg Dt. = 2-Apr-26` on `HDPE Granules` locked the cursor on `Expiry Date` and blocked advancement.
- **Educational Edition Restrictions:** TallyPrime 7.1 EDU restricts voucher dates to `1st`, `2nd`, and `31st` of each month (and current period `2-Apr-26` rejected `2-May-26` during `VAL-P2`), preventing multi-day ageing buckets and cross-month `Monthly Avg. Cost` differentiation without period alteration.
