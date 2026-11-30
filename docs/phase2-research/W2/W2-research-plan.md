# Phase 2 — W2 Research Plan: Accounting Masters & Voucher Engine

**Target:** TallyPrime 7.1 Educational Edition (`Finvia Test Company` only)
**Automation Engine:** `Start-TallyObservation.ps1` + `TallyAutomation.psm1` (WinForms SendKeys, Windows OCR verification, `return_to_gateway`, checkpoints)

---

## 1. W2 Scope & Test Blocks

| Block | Scope | Scenario / Method | Safety & Data Policy |
| :--- | :--- | :--- | :--- |
| **W2-B1** | **Chart of Accounts & Masters Menu** (`H`, `C` → `Group` / `Ledger` + `F12`) | `W2_masters_and_vouchers.json` (read-only UI + `F12` capture) | Exits via `Ctrl+Q` (`return_to_gateway`), zero master changes saved |
| **W2-B2** | **Accounting Vouchers (`F4`–`F9`, `Alt+F5`, `Alt+F6`) + `Ctrl+H` Modes + `F12`** | `W2_masters_and_vouchers.json` (steps 6–15) | Cycles through voucher types & `Ctrl+H` / `F12` without saving vouchers |
| **W2-B3** | **Dummy Transaction & Posting Verification** (allowed EDU dates: `1-Apr-2026`, `2-Apr-2026`, `30-Apr-2026`) | Separate controlled test (after B1–B2 baseline) | Uses synthetic dummy ledgers (`Finvia Test Cash`, `Finvia Test Vendor`) only in `Finvia Test Company` |

---

## 2. Recovery & Safety Rules for W2
* **Pre-run lock:** `Assert-FinviaTestCompany` verifies ONLY `Finvia Test Company` is loaded on Gateway of Tally.
* **No accidental saves:** `return_to_gateway` exits any Master/Voucher/`F12` screen via `Ctrl+Q` and answers `N` to any `Accept ?` dialog.
* **Screen-state support:** `TallyAutomation.psm1` will be extended with W2 screen rules (`ChartOfAccounts`, `LedgerCreation`, `VoucherEntry`, `ChangeModeDialog`) as needed, verified by offline regression tests.
