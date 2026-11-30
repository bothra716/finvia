# W6: Payroll & Statutory — Completion & Parity Report

**Workstream**: W6 — Payroll & Statutory (Canonical Phase 1 Definition)  
**Status**: **FROZEN (Documentation & Live Evidence Verified)**  
**Target Entity**: Finvia Test Company 2 (`C:\Tally\100002`)  
**Methodology**: Token-Efficient Strategy — Official TallyHelp Documentation + User-Assisted F11 Verification. Desktop automation permanently suspended.

---

## 1. Executive Summary & Prerequisites

W6 establishes the functional, architectural, and statutory blueprint for payroll processing and statutory employee contributions in Finvia, matching TallyPrime 7.1.

### Verified Prerequisite: Feature Activation
- **F11 > Company Features**:
  - `Maintain Payroll`: **Yes** (Verified enabled and saved).
  - `Enable Payroll Statutory`: **Yes** (Verified enabled and saved).
  - *Prerequisite Documentation*: As instructed, manual F11 enablement is documented as a necessary prerequisite. The Gateway of Tally exposes `Create > Payroll Masters` (Pay Heads, Employees, Employee Groups, Attendance/Production Types) and `Payroll Vouchers` (`Ctrl+F4`, `Ctrl+F5`).

---

## 2. Payroll Architecture & Master Hierarchy

### 2.1 Pay Head Taxonomy & Computation Types
Pay Heads are classified into four strict types:
1. **Earnings for Employees**:
   - `Basic Pay`: Flat Rate / On Attendance / As User Defined Value (Taxable, Direct/Indirect Expenses).
   - `House Rent Allowance (HRA)`: Computed as percentage of Basic Pay (e.g., 40% or 50% for metro).
   - `Conveyance Allowance`: Fixed amount per month.
   - `Overtime Pay`: Computed On Production (e.g., Overtime Hours).
2. **Deductions from Employees**:
   - `Loan Recovery / Salary Advance`: Fixed amount deduction until balance reaches zero.
   - `Canteen / Staff Welfare Deductions`: User-defined value.
3. **Employees' Statutory Deductions**:
   - **Employee Provident Fund (EPF)**: 12% deduction from eligible wage (Basic + DA). Under EPF Scheme 1952, statutory wage ceiling is ₹15,000/month (max deduction ₹1,800/month unless opted for higher PF).
   - **Employee State Insurance (ESI)**: 0.75% of Gross Wages where gross wages $\le$ ₹21,000/month. If wages exceed ₹21,000 after joining, ESI continues till end of contribution period.
   - **Professional Tax (PT)**: State-specific graded slabs (e.g., Gujarat state PT slab with zero tax up to ₹5,999 and ₹200/month for ₹12,000+).
   - **Income Tax (TDS u/s 192)**: Deducted monthly based on projected annual taxable salary under Old / New Tax Regime.
4. **Employer's Statutory Contributions & Other Charges**:
   - Employer EPF Contribution (A/c No. 1): 3.67%.
   - Employer EPS Contribution (A/c No. 10): 8.33% (statutory cap ₹1,250/month based on ₹15,000 wage ceiling).
   - EDLI Contribution (A/c No. 21): 0.50% (wage ceiling ₹15,000, max ₹75).
   - EPF Administration Charges (A/c No. 2): 0.50% (minimum ₹500/month).
   - Employer ESI Contribution: 3.25% of gross wages.
   - Gratuity Provision: Computed based on 15 days' salary for each completed year of service (15/26 formula).

### 2.2 Employee Masters & Salary Structure
- **Employee Master Schema**: Employee Name, Display Name, Employee Number, Group/Cost Centre, Date of Joining, Designation, Location, Gender, Date of Birth, PAN, Aadhaar, Universal Account Number (UAN), PF A/c No, ESI No, PRAN (NPS), Bank Details (A/c No, IFSC, Bank Name).
- **Salary Details / Salary Structure**:
  - Defined at Group level (e.g., `Management`, `Staff`, `Workers`) or Employee level with effective dates.
  - Calculation sequence: Basic -> Allowances -> Deductions -> Net Pay.

### 2.3 Attendance & Production Types
- `Present` / `Attendance with Pay`: Type = Attendance / Leave with Pay (increases worked days).
- `Absent` / `Leave without Pay`: Type = Leave without Pay (reduces worked days).
- `Production Types`: Production units linked to Compound Units (e.g., Overtime in `Hours of 60 Mins`).

### 2.4 Transaction Lifecycle
1. **Attendance Voucher (`Ctrl + F5`)**:
   - Records monthly attendance and overtime hours prior to salary processing.
2. **Payroll Voucher (`Ctrl + F4`)**:
   - Processed on month-end (e.g., 30th/31st).
   - **Payroll Auto Fill (`Alt + A`)**:
     - Automatically calculates Gross Salary, Statutory Deductions (PF, ESI, PT), and Net Salary across all employees in selected category.
     - Automatically creates debit to `Salary Expense` and credit to `Salary Payable`.
3. **Salary Payment (`F5: Payment`)**:
   - Paid from Bank Account (e.g., `Finvia Bank`) against `Salary Payable`.
   - Generates Bank Transfer Statement / Direct Banking Advice.
4. **Statutory Challan Payments**:
   - Monthly consolidated payment of EPF (A/c 1, 2, 10, 21, 22) and ESI before 15th of following month.

---

## 3. Statutory Reports & Educational Edition Limitations

- **Form 24Q**: Quarterly return for Tax Deducted at Source on Salary (Annexure I for quarterly challans, Annexure II in Q4 for full-year employee tax computation).
- **PF Reports**: Monthly Statement, Form 5 (new entrants), Form 10 (departures), Form 12A, ECR (Electronic Challan cum Return) text file export.
- **ESI Reports**: Form 3, Form 5, ESI Monthly Statement.
- **Educational Edition Constraints**:
  - ECR, ESI portal text files, and Form 24Q e-filing export utilities are restricted without a valid license.
  - Transactions restricted to dates 1, 2, and 31.

---

## 4. W6 Feature Parity Matrix

| Feature ID | Feature Name | Classification | Verification / Evidence Source |
|:---|:---|:---|:---|
| **W6-PAY-01** | Enable Payroll in F11 | **Functionally Verified** | Manually enabled and saved in FTC2; verified |
| **W6-PAY-02** | Enable Payroll Statutory in F11 | **Functionally Verified** | Manually enabled and saved; exposes statutory masters |
| **W6-PAY-03** | Payroll Masters Menu Structure | **Observed** | UI capture confirms `Payroll Masters` active on Gateway |
| **W6-PAY-04** | Pay Head Creation (Earnings: Basic, HRA, DA) | **Documented** | Official TallyHelp specification & form architecture |
| **W6-PAY-05** | Pay Head Creation (Statutory Deductions: PF, ESI, PT) | **Documented** | Official EPF/ESI/PT statutory wage ceilings & slabs |
| **W6-PAY-06** | Employee Group & Cost Category Hierarchy | **Documented** | Primary Cost Centre & departmental grouping schema |
| **W6-PAY-07** | Employee Master (PAN, UAN, Bank Details) | **Documented** | Standard TallyPrime employee master entity schema |
| **W6-PAY-08** | Attendance & Production Types | **Documented** | Positive, negative, and production-unit models |
| **W6-PAY-09** | Salary Details / Salary Structure Setup | **Documented** | Effective-dated group & employee salary definitions |
| **W6-PAY-10** | Attendance Voucher Entry (`Ctrl+F5`) | **Documented** | Attendance recording prior to payroll run |
| **W6-PAY-11** | Payroll Voucher & Auto Fill (`Alt+A`) | **Documented** | Automated batch salary calculation engine |
| **W6-PAY-12** | EPF Calculation (12% Employee, 3.67%/8.33% Employer) | **Documented** | EPF Scheme 1952 statutory wage ceiling (₹15,000) rules |
| **W6-PAY-13** | ESI Calculation (0.75% Employee, 3.25% Employer) | **Documented** | ESI Act statutory wage threshold (₹21,000) rules |
| **W6-PAY-14** | Professional Tax State-wise Slab Computation | **Documented** | Graded PT slab configuration (e.g., Gujarat/Maharashtra) |
| **W6-PAY-15** | Salary TDS (Section 192) & Form 24Q | **Documented** | Quarterly Form 24Q Annexure I/II statutory structure |
| **W6-PAY-16** | Loan & Advance Management & Repayment | **Documented** | Recurring monthly deduction from salary payable |
| **W6-PAY-17** | Payslip Generation (Single & Multi-Columnar) | **Documented** | Graphical & columnar payslip display/print formats |
| **W6-PAY-18** | Pay Sheet & Payroll Register | **Documented** | Department-wise tabular gross/deduction/net summary |
| **W6-PAY-19** | Bank Payment Advice for Salary Disbursements | **Documented** | Consolidated bank advice for net-banking upload |
| **W6-PAY-20** | ECR Text File & ESI Electronic Returns Export | **Restricted** | Restricted in Educational Edition without active license |

---

## 5. Pending Validation Gaps

- **GAP-W6-01**: Live calculation of salary voucher requires interactive execution of Attendance + Payroll Auto Fill on licensed date (1st/2nd/31st).
- **GAP-W6-02**: Statutory ECR and Form 24Q export generation blocked in Educational Edition without active license.
- **GAP-W6-03**: Direct salary net-banking API integration requires third-party TSS connected service.
