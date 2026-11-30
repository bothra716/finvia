# W3 Feature Parity Matrix: Inventory, Stock Management, Orders & Manufacturing

| # | Feature / Capability | Status | Evidence / Verification Scope | Notes for Finvia Architecture |
|---|---|---|---|---|
| 1 | Stock Groups & Categories | **Functionally Verified** | `Raw Materials`, `Finished Plastic Products`, `Packing Materials`, `Plastic Scrap` in `Stock Summary` (`W3_31d`) | Hierarchical groups + orthogonal categories |
| 2 | Simple & Compound Units | **Functionally Verified** | `Kg`, `Pcs`, `Box`, `Doz`, `Doz of 12 Pcs` | Store conversion factors & decimal places |
| 3 | Alternate Units on Stock Items | **Functionally Verified** | `Moulded Plastic Container`: Base `Pcs`, Alt `1 Box = 24 Pcs` (`W3_26`, `W3_27g`) | Dual-unit display (`24 Pcs (1 Box)`) on lines |
| 4 | Godowns & Third-Party Locations | **Functionally Verified** | `Main Factory Godown`, `Finished Goods Store`, `Job Worker - Finvia Moulders` (`W3_24`, `W3_29c`) | `Our Stock with Third Party` flag isolates godown vs total stock |
| 5 | Batch-wise, Mfg & Expiry Dates | **Functionally Verified** | `HDPE-B1`, `HDPE-B2` (`Exp 31-3-2027`), `EXP-TEST` (`31-3-2026 < 2-Apr-26` blocked) (`W3_12`, `W3_30e`, `W3_39c`) | Batch ledger + hard cursor-lock expiry validation |
| 6 | Opening Stock (Qty, Rate, Value) | **Functionally Verified** | `₹15,500.00` opening (`HDPE 100 Kg`, `Color 20 Kg`, `Box 10 Box`) in `P&L` & `TB` (`W3_31e`) | Reflected in `Difference in opening balances` |
| 7 | Purchase & Sales Item Invoices | **Functionally Verified** | `Purchase #1 (₹4,400)`, `Sales #1 (₹500)`, `Sales #2 (₹570)` (`W3_14`, `W3_21`, `W3_26`) | Supports Actual/Billed qty & Price Levels |
| 8 | Purchase & Sales Orders | **Functionally Verified** | `PO-001 (50 Kg)`, `SO-001 (48 Pcs)` & Order Outstandings (`W3_30f`, `W3_30g`) | Order balance auto-reduces on Receipt/Delivery & Sales/Purchase |
| 9 | Receipt Note & Delivery Note | **Functionally Verified** | `RN-001 (50 Kg)`, `DN-001 (24 Pcs)` (`W3_12`, `W3_20b`) | Creates `Purchase Bills to Come` / `Sales Bills to Make` until invoiced |
| 10 | Rejections Out & Rejections In | **Functionally Verified** | `Rej Out (10 Kg vs RN-001)`, `Rej In (4 Pcs vs DN-001)` (`W3_13`, `W3_30f`, `W3_30g`) | Adjusts tracking & restores order balance |
| 11 | Stock Journal (Godown Transfer) | **Functionally Verified** | `Stock Journal #1`: `10 Kg HDPE-B1` `Main Factory` -> `FG Store` (`W3_24`) | Preserves batch & cost across godowns |
| 12 | Physical Stock Verification | **Functionally Verified** | `Physical Stock #1`: `Packing Box 24P` counted `8 Box` (-1 Box shrinkage) (`W3_22`) | Auto-reconciles book qty to physical count |
| 13 | Multiple BOMs | **Functionally Verified** | `Standard 24P BOM` (24 Pcs) & `Bulk Export BOM` (120 Pcs) (`W3_19f`, `W3_25`) | Selectable per Manufacturing Journal |
| 14 | Manufacturing Journal + Scrap + Addl. Cost | **Functionally Verified** | `Mfg #1` (`10%` scrap `₹31.50`), `Mfg #2` (`₹120` labour -> `₹1,695`, `₹14.13/Pcs`) (`W3_25`) | Additional cost capitalizes into inventory valuation |
| 15 | Job Work Out (`Track Components = Yes`) | **Functionally Verified** | `JW-OUT-002` BOM (`W3_33b`), `Mat Out #2` (`W3_33o`), `Mat In #2` (`W3_34e`), `Mat In #3` scrap/unused (`W3_34g`), `Purchase #2` (`W3_34h`), `W3_35i` | Auto-fills BOM allocations; tracks scrap & completion |
| 16 | Job Work In & Customer Stock Isolation | **Functionally Verified** | `Client Stock` (`Third party stock with us = Yes`), `Mat In #4`, `SJ #3`, `Mat Out #3`, `Sales #3` (`₹150`) (`W3_36d`–`W3_36k`) | Customer-owned stock excluded from owned `Stock Summary` |
| 17 | Stock Valuation Methods (`F8`) | **Functionally Verified** | All 14 methods tested on `Valuation Test Item` (`8 Pcs`) & reconciled (`W3_38_01`–`W3_38_14`) | Dynamic report-time revaluation; matches manual math |
| 18 | Reorder Levels & Status | **Functionally Verified** | `HDPE Granules` `200 Kg` reorder -> `50 Kg` shortfall (`W3_15`) | Computes `Closing + Pending PO - Pending SO` |
| 19 | Negative Stock Warning | **Functionally Verified** | `Sales` on `0`-stock `Moulded Plastic Container` (`W3_16`) | Native `Warning: Negative stock` prompt |
| 20 | Price Lists & Invoice Discounts (`F11`) | **Functionally Verified** | `Retail` Price List `5%` disc -> `₹570.00` (`W3_26a`, `W3_26`) | Requires `F11 -> Use Discount column = Yes` + `Discount Format` |
| 21 | Inventory Reports Suite | **Functionally Verified** | `Stock Summary`, `Godown Summary`, `Batch Summary`, `Movement Analysis`, `Ageing Analysis`, `PO/SO Outstandings` (`W3_29c`, `W3_30a`-`W3_30g`, `W3_31d`) | Complete drill-down & `F8`/`Alt+F5` views |
| 22 | Accounting Integration (`P&L`, `BS`, `TB`) | **Functionally Verified** | `P&L` (`Nett Profit ₹1,748.51`), `BS` (`₹35,168.51`), `TB` (`₹37,040.00`) (`W3_40b`–`W3_40d`) | Exact paise-level reconciliation |
| 23 | Inventory Voucher Alter / Cancel / Delete | **Functionally Verified** | `Purchase #4` Qty `10->15` & Rate `150->160` (`W3_39a`, `W3_39b`); `SJ #2` Cancel/Delete (`W3_31a`–`W3_31c`) | Full inventory & financial recalculation verified |
| 24 | Multi-date EDU Period (>2 days/month) | **Restricted (EDU)** | TallyPrime 7.1 EDU restricts dates to 1st, 2nd, and 31st | Impacts multi-day ageing & cross-month `Monthly Avg. Cost` |
