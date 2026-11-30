# W6: Payroll & HR — Research Plan

**Workstream**: W6  
**Initiated**: 29 November 2026  
**Protocol**: Token-Efficient (see `RESEARCH-PROTOCOL.md`)  
**Entity**: Finvia Test Company 2 (`C:\Tally\100002`)  
**Data**: Synthetic employees only. No real payroll data.

---

## Research Scope (10 Areas)

| # | Area | Automation Strategy | Classification Target |
|---|---|---|---|
| W6-01 | Employee masters, groups & categories | Inspect + create 2 synthetic employees | Functionally Verified |
| W6-02 | Attendance & production types | Inspect masters; create 1 attendance type | Observed/Verified |
| W6-03 | Pay heads & salary structures | Create pay heads (Basic, HRA, PF, ESI, PT); define salary structure | Functionally Verified |
| W6-04 | Salary processing & payroll vouchers | Process 1-month payroll for synthetic employees | Functionally Verified |
| W6-05 | Overtime, bonus, arrears & deductions | Inspect/document voucher types | Observed/Documented |
| W6-06 | PF, ESI, Professional Tax & salary TDS | Inspect statutory configuration; verify auto-computation | Functionally Verified |
| W6-07 | Loans & salary advances | Record 1 loan voucher; inspect repayment | Observed/Verified |
| W6-08 | Payslips, payroll & statutory reports | Generate payslip; inspect Form 24Q structure | Functionally Verified |
| W6-09 | Bank payment integration | Inspect payment summary → bank voucher link | Observed |
| W6-10 | Educational Edition limitations | Document date restrictions, e-filing blocks | Documented |

## Synthetic Employee Data

| Field | Employee 1 | Employee 2 |
|---|---|---|
| Name | Rahul Sharma | Priya Patel |
| Employee No | EMP-001 | EMP-002 |
| Group | Primary Cost Centre | Primary Cost Centre |
| Department | Operations | Accounts |
| Designation | Executive | Executive |
| Date of Joining | 1-Apr-2026 | 1-Apr-2026 |
| PAN | ABCRS1234D | ABCPP5678E |
| PF UAN | 100000000001 | 100000000002 |
| Gross Salary | ₹20,000/month | ₹25,000/month |

## Synthetic Pay Head Structure

| Pay Head | Type | Computation |
|---|---|---|
| Basic Pay | Earning (for Payroll) | Fixed (₹12,000 / ₹15,000) |
| HRA | Earning (for Payroll) | 40% of Basic |
| Conveyance Allowance | Earning (for Payroll) | Fixed ₹1,600 |
| Employee PF | Deduction | 12% of Basic (max ₹15,000 basis) |
| Employee ESI | Deduction | 0.75% of Gross (if Gross ≤ ₹21,000) |
| Professional Tax | Deduction | As per Gujarat slab |
| TDS on Salary | Deduction | Computed by Tally (observe only) |

## Execution Order

1. Enable Payroll in F11 Company Features
2. Create Pay Heads (Basic, HRA, Conveyance, PF, ESI, PT)
3. Create Employee Masters (Rahul Sharma, Priya Patel) with salary details
4. Inspect Attendance Type masters
5. Process Payroll for April 2026
6. Inspect generated Payroll Vouchers and Employee Pay Statement
7. Inspect Payslip output
8. Inspect statutory reports (Form 24Q structure, PF, ESI)
9. Inspect bank payment summary
10. Document Educational Edition limits

## Success Criteria

- At least 1 payroll voucher persisted with correct deduction computation.
- Pay slip generated with correct gross, deductions, and net pay.
- Statutory configuration (PF 12%, ESI 0.75%) confirmed in pay head setup.
- All 10 areas classified correctly per RESEARCH-PROTOCOL.md.
