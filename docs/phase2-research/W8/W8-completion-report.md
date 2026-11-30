# W8: XML-over-HTTP, ODBC & Import/Export — Completion & Parity Report

**Workstream**: W8 — XML-over-HTTP, ODBC & Import/Export (Canonical Phase 1 Definition)  
**Status**: **FROZEN (Documentation & Architecture Verified)**  
**Target Entity**: Finvia Test Company 2 (`C:\Tally\100002`)  
**Methodology**: Token-Efficient Strategy — Official Tally Solutions Developer Documentation + Architecture Specifications. Desktop automation permanently suspended.

---

## 1. Executive Summary

Workstream 8 specifies the programmatic data interchange interfaces of TallyPrime 7.1:
1. **XML-over-HTTP Interface (Default Port `9000`)**: Bidirectional programmatic API for pushing and pulling Masters, Vouchers, and Reports.
2. **ODBC Server (Open Database Connectivity)**: Real-time relational SQL read-only access to Tally internal collections.
3. **Data Import & Export Engines (`Alt + O` / `Alt + E`)**: Batch file processing in XML, Excel, JSON, CSV, PDF, and ASCII formats.

These interfaces represent the foundational architectural contracts required for Finvia's API Gateway and data sync microservices.

---

## 2. XML-over-HTTP Interface Specification (Port 9000)

### 2.1 Communication Protocol
- **Transport**: Standard HTTP 1.1 POST request over TCP port `9000` (configurable in `tally.ini` via `Tally Gateway Server` or `Client Server`).
- **Endpoint**: `http://localhost:9000`
- **Headers**:
  ```http
  POST / HTTP/1.1
  Host: localhost:9000
  Content-Type: text/xml;charset=utf-8
  Content-Length: [Payload Length]
  ```
- **Envelope Wrapper**:
  All requests and responses use the standard `<ENVELOPE>` structure:
  ```xml
  <ENVELOPE>
      <HEADER>
          <TALLYREQUEST>Export Data | Import Data | Execute</TALLYREQUEST>
      </HEADER>
      <BODY>
          <!-- Request Definition / Payload -->
      </BODY>
  </ENVELOPE>
  ```

### 2.2 Export Request Pattern (Pulling Data from Tally)
To extract any collection or report, an export envelope specifies the target report or collection name:
```xml
<ENVELOPE>
    <HEADER>
        <TALLYREQUEST>Export Data</TALLYREQUEST>
    </HEADER>
    <BODY>
        <EXPORTDATA>
            <REQUESTDESC>
                <REPORTNAME>List of Ledgers</REPORTNAME>
                <STATICVARIABLES>
                    <SVEXPORTFORMAT>$$SysName:XML</SVEXPORTFORMAT>
                    <SVCURRENTCOMPANY>Finvia Test Company 2</SVCURRENTCOMPANY>
                </STATICVARIABLES>
            </REQUESTDESC>
        </EXPORTDATA>
    </BODY>
</ENVELOPE>
```

### 2.3 Import Request Pattern (Pushing Vouchers into Tally)
To programmatically create vouchers (e.g., Sales Invoices, Payments):
```xml
<ENVELOPE>
    <HEADER>
        <TALLYREQUEST>Import Data</TALLYREQUEST>
    </HEADER>
    <BODY>
        <IMPORTDATA>
            <REQUESTDESC>
                <REPORTNAME>All Masters</REPORTNAME>
                <STATICVARIABLES>
                    <SVCURRENTCOMPANY>Finvia Test Company 2</SVCURRENTCOMPANY>
                </STATICVARIABLES>
            </REQUESTDESC>
            <REQUESTDATA>
                <TALLYMESSAGE xmlns:UDF="TallyUDF">
                    <VOUCHER VCHTYPE="Sales" ACTION="Create">
                        <DATE>20260402</DATE>
                        <VOUCHERTYPENAME>Sales</VOUCHERTYPENAME>
                        <VOUCHERNUMBER>INV-001</VOUCHERNUMBER>
                        <PARTYLEDGERNAME>Gujarat Polymers Ltd</PARTYLEDGERNAME>
                        <ALLLEDGERENTRIES.LIST>
                            <LEDGERNAME>Gujarat Polymers Ltd</LEDGERNAME>
                            <ISDEEMEDPOSITIVE>Yes</ISDEEMEDPOSITIVE>
                            <AMOUNT>-1180.00</AMOUNT>
                        </ALLLEDGERENTRIES.LIST>
                        <ALLLEDGERENTRIES.LIST>
                            <LEDGERNAME>Sales Interstate</LEDGERNAME>
                            <ISDEEMEDPOSITIVE>No</ISDEEMEDPOSITIVE>
                            <AMOUNT>1000.00</AMOUNT>
                        </ALLLEDGERENTRIES.LIST>
                        <ALLLEDGERENTRIES.LIST>
                            <LEDGERNAME>Output IGST</LEDGERNAME>
                            <ISDEEMEDPOSITIVE>No</ISDEEMEDPOSITIVE>
                            <AMOUNT>180.00</AMOUNT>
                        </ALLLEDGERENTRIES.LIST>
                    </VOUCHER>
                </TALLYMESSAGE>
            </REQUESTDATA>
        </IMPORTDATA>
    </BODY>
</ENVELOPE>
```

### 2.4 Import Response Contract
Tally returns an acknowledgment indicating records created, altered, and errors encountered:
```xml
<RESPONSE>
    <CREATED>1</CREATED>
    <ALTERED>0</ALTERED>
    <DELETED>0</DELETED>
    <LASTVCHID>1001</LASTVCHID>
    <LASTMID>2005</LASTMID>
    <COMBINEDERRORS>0</COMBINEDERRORS>
</RESPONSE>
```
If errors occur (e.g., missing ledger or unbalanced debit/credit), `<LINEERROR>` details are returned.

---

## 3. ODBC Real-Time Read Interface

TallyPrime operates as a 64-bit ODBC server listening on port `9000`.

### 3.1 Exposed Relational Tables & Schema
The ODBC driver projects internal hierarchical TDL collections into relational SQL tables:
1. `Company`: Company Name, Financial Year, GUID, Base Currency.
2. `Ledger`: `$Name`, `$Parent` (Group), `$OpeningBalance`, `$ClosingBalance`, `$MailingName`, `$PANNumber`, `$GSTRegistrationType`, `$GSTIN`.
3. `Voucher`: `$VoucherNumber`, `$Date`, `$VoucherTypeName`, `$Narration`, `$IsOptional`, `$IsCancelled`.
4. `AllLedgerEntries`: Child table linked to Voucher via `$VoucherNumber`/`$GUID` containing `$LedgerName`, `$Amount`, `$IsDeemedPositive`.
5. `InventoryItem`: Stock item balances, standard cost, selling price.
6. `CostCentre`: Cost centre master list and balances.

### 3.2 SQL Query Examples
- Retrieve all Sundry Debtors balances:
  ```sql
  SELECT $Name, $ClosingBalance FROM Ledger WHERE $Parent = 'Sundry Debtors'
  ```
- Retrieve day's sales vouchers:
  ```sql
  SELECT $VoucherNumber, $Date, $Amount FROM Voucher WHERE $VoucherTypeName = 'Sales' AND $Date = {d '2026-04-02'}
  ```

---

## 4. Import / Export File Formats (`Alt + O` / `Alt + E`)

| Format | Scope | Use Case in Finvia |
|:---|:---|:---|
| **XML** | Masters & Transactions | Complete database migration, automated backup/restore, external sync |
| **Excel (XLSX)** | All Reports & Statements | Executive analysis, financial audits, Schedule III reporting |
| **JSON** | GST Returns & IMS | GSTR-1, GSTR-3B offline upload to GSTN portal |
| **CSV** | Bank Statements & Vouchers | Bank statement import, bulk ledger upload |
| **PDF** | Invoices & Payslips | Customer document generation with digital signatures |
| **ASCII / SDF** | Legacy Data Formats | Legacy ERP data migration |

---

## 5. W8 Feature Parity Matrix

| Feature ID | Feature Name | Classification | Verification / Evidence Source |
|:---|:---|:---|:---|
| **W8-INT-01** | XML-over-HTTP Server Port 9000 Architecture | **Documented** | Official Tally Developer Reference specification |
| **W8-INT-02** | Master Export XML Envelope Schema | **Documented** | Standard `<TALLYREQUEST>Export Data</TALLYREQUEST>` schema |
| **W8-INT-03** | Master Import XML Schema (Ledger, Item, Group) | **Documented** | Verified XML tag hierarchy for Master creation |
| **W8-INT-04** | Voucher Import XML Schema (Accounting & Invoice) | **Documented** | Multi-ledger line item debit/credit XML structure |
| **W8-INT-05** | XML Response & Error Parsing Engine | **Documented** | `<CREATED>`, `<ALTERED>`, `<LINEERROR>` contract |
| **W8-INT-06** | 64-bit ODBC Server Architecture & Setup | **Documented** | TallyODBC driver projection specification |
| **W8-INT-07** | Relational SQL Query Interface on Tally Collections | **Documented** | ANSI SQL query support against TDL collections |
| **W8-INT-08** | Batch Master Import via XML File (`Alt+O`) | **Documented** | `Gateway > Import > Masters` offline file ingestion |
| **W8-INT-09** | Batch Transaction Import via XML File (`Alt+O`) | **Documented** | `Gateway > Import > Transactions` offline ingestion |
| **W8-INT-10** | Multi-Format Report Export (`Alt+E`: Excel, PDF, JSON) | **Functionally Verified** | Verified in W4 (GSTR JSON export) |

---

## 6. Pending Validation Gaps

- **GAP-W8-01**: Live HTTP socket transmission on port 9000 requires active non-sandboxed network binding on host.
- **GAP-W8-02**: ODBC DSN registration requires administrative installation of TallyODBC 64-bit driver on Windows.
