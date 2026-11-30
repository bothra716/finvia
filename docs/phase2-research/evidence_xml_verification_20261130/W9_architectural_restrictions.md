# W9 Tally Architectural Restrictions & Edge-Case Classification

**Target Environment**: TallyPrime Release 7.1 (64-bit), Educational Mode  
**Scope**: Practical Limitations & Constraints for Finvia Platform

---

## 1. Interface & Transport Security
- **Protocol**: Unencrypted HTTP/1.1 over TCP port 9005. No native TLS/HTTPS support on the Tally HTTP listener.
- **Finvia Architectural Constraint**: Finvia Desktop Agent / Connector must reside on `localhost` or terminate TLS via a local reverse proxy (e.g., stunnel/nginx) if traversing any network segment. Clear-text XML transmissions expose sensitive financial and employee payroll data.

---

## 2. Concurrency & UI Thread Blocking
- **Architecture**: TallyPrime executes on a single main UI/event loop.
- **Observed Behavior**: Whenever Tally enters a modal input state (e.g., user is typing in a GUI screen, an unhandled TDL error modal appears, or an exception popup is displayed), the HTTP listener stops accepting/processing requests and hangs incoming TCP connections.
- **Finvia Architectural Constraint**: All XML HTTP calls must implement strict client-side timeouts (e.g., 5000ms - 8000ms) and retry policies with circuit breakers. Finvia must never assume constant real-time responsiveness from Tally.

---

## 3. AlterID Limitations (Non-Guaranteed CDC Watermark)
- **Observed Behavior**: `<ALTERID>` is an internal integer field incremented during local voucher and master modifications.
- **Limitation**: `<ALTERID>` cannot be classified as a guaranteed authoritative CDC watermark for external enterprise sync. Observed constraints include:
  1. Sequence non-determinism during bulk staging and exception resolution.
  2. Potential resets or discontinuity across company backup/restore cycles.
  3. Lack of row-level deleted-record tombstoning (deleted entities leave no incremental AlterID footprint in standard collections).
- **Finvia Architectural Constraint**: Finvia sync mechanisms must combine `<ALTERID>` with full periodic collection hash checks and GUID tracking (`<GUID>`) rather than relying exclusively on AlterID as an authoritative CDC stream.

---

## 4. Educational Mode Date Restrictions
- **Allowed Dates**: `01`, `02`, and `31` of any month (plus `28`/`29` for February in certain versions).
- **Observed Behavior**: Any voucher posted on an unsupported date (e.g., `30-Apr-2026`) is rejected immediately with a validation failure.
- **Finvia Architectural Constraint**: Test suites and synthetic transaction generators must strictly constrain test dates to the 1st, 2nd, or 31st to remain operational in EDU development environments.

---

## 5. BRS Report Non-Exportability
- **Observed Behavior**: Submitting `<REPORTNAME>Bank Reconciliation</REPORTNAME>` returns:
  ```xml
  <LINEERROR>Could not find Report 'Bank Reconciliation'</LINEERROR>
  ```
- **Finvia Architectural Constraint**: Finvia cannot fetch pre-computed BRS reports from Tally. Finvia's reporting engine must synthesize BRS independently by reconciling bank ledger vouchers against individual `<BANKALLOCATIONS.LIST><RECONCILATIONDATE>` tags.

---

## 6. ODBC vs. SQL-over-HTTP
- **Native ODBC Driver**: Not registerable without executing system-level binary registration (`regodbc32.exe`), which modifies system registry and host environment.
- **SQL-over-HTTP**: `<SQLREQUEST>SELECT $Name, $ClosingBalance FROM Ledger</SQLREQUEST>` is natively supported by Tally's XML interface without external drivers or registry modifications.
- **Finvia Architectural Constraint**: Finvia must standardize on SQL-over-HTTP for read queries and avoid dependencies on Windows ODBC DSNs or drivers.

---

## 7. Payroll Auto Fill Calendar Month Boundary
- **Calculation Rule**: Pay heads configured with `<CALCULATIONBASIS>0</CALCULATIONBASIS>` ("As per Calendar Period") strictly require the pay period to match a single complete calendar month (e.g., `01-Jul-2026` to `31-Jul-2026`).
- **Observed Behavior**: Specifying cross-month periods (e.g., `01-Apr-2026` to `01-May-2026`) returns "Oops! No Entries in Voucher!" even when employee attendance records exist.
- **Finvia Architectural Constraint**: Finvia payroll disbursement workflows must enforce calendar-month alignment for attendance-based pay structures.

---

## 8. Non-Atomic Import Staging (Exceptions)
- **Observed Behavior**: When an imported XML payload contains invalid references or malformed child elements, Tally increments `<EXCEPTIONS>1</EXCEPTIONS>` and stores a persistent staging record in `Alt+Y -> All Exceptions -> Import`, rather than executing an atomic transaction rollback.
- **Finvia Architectural Constraint**: Finvia's import gateway must check `<EXCEPTIONS>` in the XML response. Any response with `EXCEPTIONS > 0` must alert administrators to resolve or reject the staged exception in Tally's GUI.

---

## 9. Collision-Based Duplicate Master Alteration
- **Observed Behavior**: Submitting an existing master (matching `<NAME>`) with `<TALLYREQUEST>Import Data</TALLYREQUEST>` and `Action="Create"` results in `<CREATED>0</CREATED><ALTERED>1</ALTERED>`. Incoming fields silently overwrite existing values.
- **Finvia Architectural Constraint**: Master synchronization cannot rely on `Action="Create"` for idempotency. Finvia must check master existence before import to prevent unintentional field clobbering.
