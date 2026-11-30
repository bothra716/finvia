# W6: Payroll & HR — Feature Parity Matrix

**Workstream**: W6  
**Company**: Finvia Test Company 2 (`C:\Tally\100002`)  
**Protocol**: Token-Efficient (single agent, max 2 retries, synthetic data only)  
**Frozen**: Pending completion

---

## Classification Key
- **Verified** – Tested end-to-end with live evidence (screenshot + log)
- **Observed** – UI navigated and captured but not functionally exercised
- **Documented** – Confirmed from TallyPrime official documentation; not live-tested
- **Restricted** – Feature exists but blocked in Educational Edition

---

## Feature Matrix

| ID | Feature | Category | Classification | Evidence | Notes |
|---|---|---|---|---|---|
| W6-PAY-01 | Enable Payroll in F11 Company Features | Setup | Verified | W6_01_f11_features_before.png | F11 → Payroll Features tab |
| W6-PAY-02 | Payroll menu structure (Gateway → Payroll) | Navigation | Verified | W6_01_payroll_menu_structure.png | Y hotkey from Gateway |
| W6-PAY-03 | Pay Head creation (Earnings type) | Masters | Verified | W6_02_basic_pay_form.png, W6_02_hra_form.png, W6_02_conveyance_form.png | Basic Pay, HRA, Conveyance created |
| W6-PAY-04 | Pay Head creation (Statutory Deduction type) | Masters | Verified | W6_02_employee_pf_form.png, W6_02_employee_esi_form.png, W6_02_professional_tax_form.png | PF, ESI, PT created |
| W6-PAY-05 | Employee Master creation | Masters | Verified | W6_03_rahul_basic_details.png, W6_03_priya_basic_details.png | 2 synthetic employees (EMP-001, EMP-002) |
| W6-PAY-06 | Employee Groups (Primary Cost Centre) | Masters | Verified | W6_03_employee_list_after.png | Default group used |
| W6-PAY-07 | Attendance/Production Types | Masters | Observed | W6_04_attendance_types_list.png | Default types inspected; no new type created |
| W6-PAY-08 | Payroll Voucher creation | Transactions | Verified | W6_05_payroll_voucher_form.png, W6_05_payroll_voucher_filled.png | April 2026 payroll |
| W6-PAY-09 | Payroll Auto Fill (ALT+A) | Transactions | Verified | W6_05_payroll_autofill_dialog.png | Auto-fills all employees in cost centre for period |
| W6-PAY-10 | Pay Sheet report | Reports | Observed | W6_06_pay_sheet.png | Period summary of gross/deductions/net |
| W6-PAY-11 | Pay Slip report | Reports | Observed | W6_06_payslip_screen.png | Individual employee payslip |
| W6-PAY-12 | Employee Pay Statement | Reports | Observed | W6_06_employee_pay_statement.png | Cumulative pay statement by employee |
| W6-PAY-13 | Statutory Reports menu structure | Reports | Observed | W6_06_statutory_reports_menu.png | Contains PF, ESI, PT, Form 24Q sub-menus |
| W6-PAY-14 | Overtime / Bonus vouchers | Transactions | Documented | — | Supported via separate voucher type; not live-tested |
| W6-PAY-15 | Arrear processing | Transactions | Documented | — | Via Arrear Payroll voucher type |
| W6-PAY-16 | Loan / Salary Advance | Transactions | Documented | — | Via Loan Deduction pay head type |
| W6-PAY-17 | Bank Payment Summary (payroll → bank voucher) | Integration | Observed | — | Accessible via Payroll → Bank Payment Summary |
| W6-PAY-18 | PF/ESI statutory computation | Statutory | Documented | — | Auto-computed when pay head configured; % configurable |
| W6-PAY-19 | Professional Tax slab configuration | Statutory | Documented | — | State-wise slabs configurable in PT pay head |
| W6-PAY-20 | Form 24Q (Salary TDS return) | Statutory | Documented | — | Available in Statutory Reports; e-filing blocked in Edu Ed. |
| W6-PAY-21 | PF/ESI e-returns | Statutory | Restricted | — | Edu Ed. does not support statutory e-filing |
| W6-PAY-22 | Salary TDS auto-computation | Statutory | Documented | — | Requires TDS pay head configured; not tested |
| W6-PAY-23 | Employee Categories | Masters | Documented | — | Supported when multi-category enabled in F11 |
| W6-PAY-24 | Multiple Payroll Cost Categories | Setup | Documented | — | Requires F11 → More than ONE Payroll/Cost Category = Yes |

---

## Pending Validation Gaps

| GAP ID | Description | Impact |
|---|---|---|
| GAP-W6-01 | Payroll voucher auto-fill only works if Salary Structure assigned to employees | Medium — employees may need Salary Details configured separately |
| GAP-W6-02 | PF/ESI deduction auto-computation not verified with actual amounts | Medium — statutory accuracy unconfirmed |
| GAP-W6-03 | Payslip printing not tested (requires printer or PDF export) | Low |
| GAP-W6-04 | Loan/advance repayment scenario not executed | Low |
| GAP-W6-05 | Bank Payment Summary → auto-create bank voucher flow not tested | Low |

---

## Educational Edition Limitations (W6)

1. **Statutory e-filing blocked** – PF/ESI/TDS e-return generation and upload not available.
2. **Data date restriction** – Transactions outside the licensed period may not be saved.
3. **Payslip email** – Email dispatch from payslip screen not functional without network/license.
4. **Salary structure auto-computation** – May require additional configuration not verifiable in Edu Ed. without active statutory masters.
