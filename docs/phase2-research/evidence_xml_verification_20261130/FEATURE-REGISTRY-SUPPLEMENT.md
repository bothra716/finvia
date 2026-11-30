# Finvia Feature Registry Supplement — Practical Verification (W5–W9)

**Document Reference**: `FINVIA-FEATURE-REGISTRY-SUPPLEMENT-20261130`  
**Date**: 30 November 2026  
**Status**: Supplemental Practical Verification Record (Read-Only Addendum)  
**Parent Registry**: `docs/phase3-architecture/FEATURE-REGISTRY.md`

---

## 1. Newly Verified Capabilities Matrix

| Feature Ref | Capability Domain | Specific Behavior | Verification Mode | Evidence Reference |
|---|---|---|---|---|
| **FR-SUP-01** | Master XML Import | Automated XML import of Pay Head (`<LEDGER FORPAYROLL="Yes">`) and Employee (`<COSTCENTRE>`) | **Functionally Verified** | `W6_hra_pay_head_imported.xml`, `W6_employee_imported.xml` (`CREATED=1`) |
| **FR-SUP-02** | Master Deduplication | Submitting existing master with `Action="Create"` acts as collision alteration (`ALTERED=1`) | **Functionally Verified** | `W8_duplicate_import_response.xml` |
| **FR-SUP-03** | Exception Management | Malformed XML triggers persistent staging queue (`Alt+Y -> All Exceptions`), non-atomic | **Functionally Verified** | `batch1_attendance_type.xml` import rejection & GUI clearance |
| **FR-SUP-04** | Attendance Vouchers | XML attendance voucher import (`<VOUCHER VCHTYPE="Attendance">`) with zero GL impact | **Functionally Verified** | `batch4_attendance_july.xml` (`LASTVCHID=77`) |
| **FR-SUP-05** | Payroll Auto Fill | Automated attendance-based gross salary computation per calendar month boundary | **Functionally Verified** | GUI auto-fill, `W6_payroll_autofill_voucher_actual.xml` |
| **FR-SUP-06** | Synthetic Sales Import | Perpetual inventory decrement & debtor debit via Sales XML invoice | **Functionally Verified** | `W8_synthetic_sales_import_response.xml` (`LASTVCHID=76`) |
| **FR-SUP-07** | Bank Register Extraction | Live bank transaction register extraction via `REPORTNAME=Ledger Vouchers` | **Functionally Verified** | `W5_finvia_bank_register_post_payroll.xml` |
| **FR-SUP-08** | Multi-Tier Drill-Down | Hierarchical report navigation from Group Summary down to Cost Centre allocations | **Functionally Verified** | `W7_indirect_expenses_group_summary.xml`, `W7_basic_pay_ledger_vouchers.xml` |

---

## 2. Updated Restriction & Boundary Classifications

1. **AlterID CDC Status**: `<ALTERID>` is strictly classified as an internal local counter, **NOT** a guaranteed authoritative CDC watermark. Finvia sync must augment AlterID tracking with periodic collection checksums.
2. **Native ODBC Gap**: System-level ODBC DSN access is blocked without driver registration (`regodbc32.exe`). SQL-over-HTTP (`<SQLREQUEST>`) is the verified operational mechanism.
3. **BRS Reporting Gap**: Native `Bank Reconciliation` report export returns `LINEERROR`. Reconciliation must be computed synthetically in Finvia engine from `<BANKALLOCATIONS.LIST>`.
4. **Calendar Period Formula Boundary**: Payroll Auto Fill strictly requires single complete calendar month boundaries (`CALCULATIONBASIS=0`).
