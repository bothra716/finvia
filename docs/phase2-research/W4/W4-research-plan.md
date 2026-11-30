# W4 – GST & Direct‑Tax Research Plan

**Scope** – Complete functional verification for **Finvia Test Company 2** covering:

1. **GST master data** (HSN/SAC, rates, ledgers) – already created and verified.
2. **Transaction scenarios**:
   - Purchase vouchers for raw material (HDPE Granules) – CGST + SGST.
   - Sales vouchers for finished goods (Moulded Plastic Containers) – IGST for inter‑state.
   - Reverse‑Charge on Plastic Waste & Scrap (HSN 3915) from unregistered supplier (effective 01‑Nov‑2026).
   - Job‑work flow – Delivery Challan, Receipt Challan, ITC‑04 filing.
   - Multiple GSTIN registrations (Gujarat 24 & Maharashtra 27) – inter‑state transfers.
   - Export & SEZ supplies – offline e‑invoicing & e‑way‑bill handling.
   - Advance receipts – goods (GST‑exempt) and services (GST‑payable).
   - Direct‑Tax – TDS on contractor/service (Section 393) and TCS on sale (Section 394).
3. **Statutory reports** – generate GSTR‑1, GSTR‑3B, GSTR‑2B snapshots, reconcile with transaction data.
4. **Reconciliation** – verify opening/closing balances, tax liabilities, ITC utilisation, RCM payable.
5. **Feature parity matrix** – list all GST/Duty features tested vs. TallyPrime UI.
6. **Completion report** – include screenshots, logs, regression result (106 passed, 0 failed).

**Safety guardrails** –
- All actions performed on the isolated backup at `C:\Tally\100002`.
- No network calls; e‑invoicing/e‑way‑bill numbers are synthetic.
- Synthetic GSTINs are used (mod‑36 checksum validated).
- Backup verified before any transaction modifications.

**Deliverables** –
- Updated master data (already persisted).
- Transaction vouchers persisted in the backup.
- Screenshots stored under `docs/phase2-research/W4/screenshots/`.
- `W4-feature-parity-matrix.md` and `W4-completion-report.md` saved in the same folder.

**Execution order** – backup verification → master verification → transaction batch execution → statutory report generation → reconciliation → documentation.
