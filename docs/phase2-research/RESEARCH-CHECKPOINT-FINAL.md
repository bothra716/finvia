# Finvia Phase 2 — Final Research Checkpoint

**Date**: 30 November 2026  
**Status**: **PHASE 2 RESEARCH FORMALLY CLOSED**  
**Target Entity**: Finvia Test Company 2 (`C:\Tally\100002`, GUID `100002`)  
**TallyPrime Version**: 7.1 (`C:\tallynew\tally.exe`, PID 11240, Port 9005)

---

## 1. Checkpoint Financial State
- **Trial Balance (Post-Verification)**:
  - Total Debits: `₹210,043.10`
  - Total Credits: `₹194,543.10`
  - **Difference**: `₹15,500.00` (Opening Stock baseline preserved to the exact paisa).
- **Voucher Inventory on Disk**:
  - Attendance: 3 vouchers (Apr #1, Apr #2, Jul #3)
  - Payroll: 2 vouchers (May #1 manual bank disbursement ₹60,666.68; Jul #2 Auto Fill cash disbursement ₹56,451.62)
  - Sales: 15 vouchers (14 baseline + 1 synthetic `TEST-SALES-001` ₹1,000)
- **Persisted Discrepancy & Balances**:
  - July Payroll Voucher No. 2 persists with `Cash` payout of ₹56,451.62.
  - Finvia Bank reflects ₹1,000 timing discrepancy between opening ledger balance and statement register view.

---

## 2. Verified Capabilities & Operational Boundaries
- **Master & Voucher XML Imports**: Successfully verified for Pay Heads, Employee Groups, Employees, Attendance, and Sales vouchers.
- **Duplicate Master Import**: Confirmed collision-based alteration (`ALTERED=1`), not idempotent no-op.
- **Payroll Auto Fill**: Attendance-based calculation verified (`₹20,161.29` Basic + `₹8,064.52` HRA per employee). Enforces strict single-calendar-month boundary.
- **Report Drill-Down**: 4 tiers verified from P&L/Trial Balance down to Cost Centre allocations.
- **Native ODBC Limitation**: Unregisterable without modifying host registry; SQL-over-HTTP verified as zero-driver alternative.
- **AlterID CDC Status**: Internal counter only; not guaranteed as an authoritative CDC stream.
- **Import Exception Staging**: Staged to persistent GUI queue (`Alt+Y -> All Exceptions`), non-atomic.

---

## 3. Preservation & Security Sentinel Status
- **Pre-Import Backup**: `docs/phase2-research/backups/FTC2_100002_pre_payroll_import_20261130.zip` (24 files SHA-256 verified).
- **Evidence Directory**: `docs/phase2-research/evidence_xml_verification_20261130/` (contains all XML exports, responses, and verification documents).
- **STOP Sentinel**: `docs/phase2-research/STOP` is **ACTIVE** (`True`).
- **Desktop Watcher**: Permanently stopped.
- **Development**: Not started. Phase 2 research is officially concluded.
