# Finvia — Phase 3.2: System Architecture and Technology Design

**Document ID**: `FINVIA-PHASE3.2-SYSTEM-ARCHITECTURE-v1.0`
**Date**: 29 November 2026
**Status**: **DRAFT for owner review.** Phase 3 (architecture and design) artifact. Contains no application code. Read encryption and backup scope with owner-approved `AD-28` and `AD-31` in `08` §§15/18; these decisions set M1 design and M13 implementation boundaries.
**Inputs**: `01-REQUIREMENTS-BASELINE.md` v1.1 (210 functional + 27 non-functional requirements), `FEATURE-REGISTRY.md` v1.0, `PROJECT-HANDOVER.md` §1.2 (approved stack), `REGISTRY-REVIEW.md`.
**Constraints honoured**: stack unchanged (C#/.NET 10, ASP.NET Core, WPF + WebView2, React + TypeScript, React Native/Expo, SQLite, PostgreSQL, modular monolith, XML/ODBC/APIs). No frozen document modified. No Tally operation. No automation restart. No application code written.

---

## 0. Decision Summary

Every decision below is made here, not deferred. Where a baseline gate remains open, the architecture states the decision it needs and proceeds on a default that is reversible.

| ID | Decision | Basis |
|:--|:--|:--|
| `AD-01` | **Modular monolith, single deployable per host, 13 domain libraries + 3 client surfaces.** Modules communicate through contracts and three SPIs, never through each other's tables. | `REQ-*` §4.2; `NFR-DAT-02` |
| `AD-02` | **One project per module** (not four) with enforced internal folders. Architecture tests fail the build on a forbidden reference. | Economical; §3 |
| `AD-03` | **PostgreSQL is the system of record for multi-user installs; SQLite is a deployment mode for single-user/offline companies**, not a replication target. One authoritative store per company at any moment. | `NFR-DAT-01`; §5, §8 |
| `AD-04` | **Shared database with a company discriminator** (D-06 option a), with a documented escape hatch to a dedicated database per company for tenants that require physical isolation. Same schema, routed by provider. | D-06; §6 |
| `AD-05` | **Exactly one database transaction per command**, spanning all modules it touches, coordinated in-process. No distributed transactions, no sagas for posting. | `NFR-DAT-02`; §7 |
| `AD-06` | **Outbox + at-least-once domain events** for everything after commit (audit fan-out, report invalidation, dispatch, webhooks). Consumers idempotent by event ID. | §7.3 |
| `AD-07` | **Single-writer-per-company offline model.** A company is checked out to one site; divergent concurrent writes to the same company are not supported and are rejected, not merged. | §8; commercial reality |
| `AD-08` | **Authentication on every network surface** (desktop session, web, API, XML listener, SQL endpoint): local accounts + optional OIDC, JWT access tokens, per-request company scope. | `REQ-SEC-005`; §9 |
| `AD-09` | **Encryption: AES-256-GCM at rest, per-company data key wrapped by a key-encryption key.** SQLite files use SQLCipher; PostgreSQL relies on volume/TDE plus application-level column encryption for bank and identity fields. Production Vault implementation is M13 after explicit security acceptance (`AD-28/31`). | `08` AD-28/31; §10 |
| `AD-10` | **Backup is a consistent logical snapshot with a SHA-256 integrity manifest, taken online without stopping the service**, restored through a validation pipeline. Production backup encryption and cryptographic manifest signing are M13 (`AD-28`). | `REQ-DMG-001/002`, `NFR-DAT-05`; `08` AD-28; §10.4 |
| `AD-11` | **API is a REST/JSON command façade over the same in-process command bus as the desktop**, plus three compatibility adapters: XML-over-HTTP (port 9000), read-only SQL views, file import/export. | `REQ-API-*`, `REQ-IOX-*`; §11 |
| `AD-12` | **Stateless API nodes behind a load balancer; state lives in PostgreSQL and object storage.** Reporting reads projections, never the posting path. | `NFR-PRF-04`; §12 |
| `AD-13` | **Reporting uses read models refreshed inside the same transaction boundary or by the outbox**, never a second valuation or a nightly rebuild as the source of truth. | `REQ-RPT-001`, `NFR-INT-01`; §7.5 |
| `AD-14` | **Money is `decimal(19,4)` end-to-end**; quantities `decimal(19,4)`; rates `decimal(9,6)`. No `double` in any financial path. | `A-07`, `NFR-INT-01`; §5.3 |

**Assumptions accepted without further approval** (recorded, not blocking): the deployment target includes on-premises Windows servers and a hosted offering; company count per installation is in the tens to low hundreds, not tens of thousands; the reference workload is 100 000 vouchers per company over five fiscal years; and sites have intermittent but not absent connectivity.

---

## 1. Overall Architecture

### 1.1 Shape

Finvia is a **modular monolith** with three client surfaces and one compatibility edge. It runs as:

- **`Finvia.Api`** — ASP.NET Core host: REST API, identity, the web application's static assets, the XML-over-HTTP listener, the read-only SQL endpoint, and the background workers (outbox dispatcher, report refresh, backup scheduler).
- **`Finvia.Desktop`** — WPF shell hosting WebView2, which loads the same React application as the web client and calls the local API in-process or over loopback.
- **Finvia Mobile** — React Native/Expo client that talks only to `Finvia.Api`.
- **PostgreSQL** (multi-user) or **SQLite** (single-user/offline) as the store.

```
  Desktop (WPF + WebView2)      Browser            Mobile (RN/Expo)
        |  loopback HTTP            |  HTTPS              |  HTTPS
        +------------+--------------+------+--------------+
                     v                     v
              Finvia.Api  (stateless, N nodes)
        +--------------------------------------------------+
        |  Command bus -> 13 domain modules -> one txn      |
        |  Query/read models | Outbox | Identity | Adapters |
        +--------------------------------------------------+
             |                    |                  |
        PostgreSQL            Object storage     External (GSTN/IRP,
        (or SQLite)           (backups, docs)     bank APIs, SMTP)
```

### 1.2 Principles the design enforces

| # | Principle | Mechanical enforcement |
|:--|:--|:--|
| P1 | One transaction per command | Command handler receives an ambient unit of work; a second `BeginTransaction` throws |
| P2 | A module owns its tables | Architecture test: no module project references another module project |
| P3 | Contracts only across modules | Cross-module types live in `Finvia.Contracts`; no shared entity types |
| P4 | Clients hold no business rules | Clients call commands and render DTOs; no tax, valuation or balance logic |
| P5 | Commands are idempotent | Every command carries a client-generated `command_id`; duplicate is a no-op returning the original result |
| P6 | Every mutation is audited in the same commit | `NFR-INT-05`; the unit of work writes the audit row before commit and fails the whole command if it cannot |
| P7 | Company scope is applied centrally | Global query filter keyed on the ambient company context; a query without a company scope throws in development and is rejected in production |
| P8 | Reporting never mutates | Report paths use read-only connection/scopes; a write attempt from a report service is a test failure |

### 1.3 Why not microservices

`NFR-DAT-02` requires one transaction across posting, stock, tax and audit. Posting a single sales invoice must atomically move stock, compute GST, write ledgers and record the audit delta. Any service split converts that into a distributed transaction or a saga with compensating actions — the exact failure mode a statutory ledger cannot tolerate. The modular boundary is therefore enforced *in code and tests*, not on the network, and extraction remains possible later for genuinely independent concerns (reporting, document rendering, dispatch).

---

## 2. Modular Monolith and the 16 Module Boundaries

### 2.1 Module registry

Roles: **D** = domain library (`Finvia.Modules.*`), **S** = shell/host (`Finvia.Api`, `Finvia.Desktop`, mobile app), **E** = edge adapter inside `Finvia.Api`.

| # | Module | Role | Owns (schema) | Depends on | Serves |
|:--|:--|:--:|:--|:--|:--|
| M01 | `PLT` Platform, Company Context & Configuration | D | `plt_*` | kernel | all |
| M02 | `SEC` Security, Access & Encryption | D | `sec_*` | kernel, `plt` (read) | all |
| M03 | `ACC` Accounting Masters & Voucher Engine | D | `acc_*` | `plt`, `sec` | `inv`, `tax`, `bnk`, `pay`, `rpt`, `iox`, `doc` |
| M04 | `INV` Inventory & Valuation | D | `inv_*` | `acc` (posting SPI) | `mfg`, `ord`, `tax`, `rpt` |
| M05 | `MFG` Manufacturing & Job Work | D | `mfg_*` | `acc`, `inv` | `rpt` |
| M06 | `ORD` Order Processing | D | `ord_*` | `acc`, `inv` | `rpt` |
| M07 | `TAX` Statutory Tax Engine | D | `tax_*` | `acc` (read), `inv` (read) | `acc` (via `ITaxPolicy`), `pay`, `rpt`, `iox` |
| M08 | `BNK` Banking & Reconciliation | D | `bnk_*` | `acc` | `rpt`, `doc`, `iox` |
| M09 | `PAY` Payroll & HR | D | `pay_*` | `acc`, `tax` | `rpt`, `doc`, `bnk` |
| M10 | `RPT` Reporting & Drill-Down | D | `rpt_*` (definitions, projections) | all domain (read) | `iox`, clients |
| M11 | `IOX` Interoperability | E | none (adapters) | `acc`, `inv`, `rpt`, `plt` | external |
| M12 | `DMG` Data Management | D | `dmg_*` | all (data), `plt` | operators |
| M13 | `DOC` Documents, Printing & Dispatch | D | `doc_*` | `acc`, `inv`, `bnk`, `pay`, `tax` (DTOs) | clients, `iox` |
| X01 | `UIK` Desktop Shell & Keyboard | S | session state | all via API contracts | users |
| X02 | `API` API Surface | S | token metadata | all via command bus | web, mobile, partners |
| X03 | `MOB` Mobile Client | S | device cache | `API` only | users |

**Sixteen = 13 domain + 3 surfaces.** This is the count in baseline §4.2, and it is the count of module *identities*; the physical project count is 13 libraries plus 2 hosts plus the mobile app (§3).

### 2.2 The three inversion points (unchanged from baseline §4.4, now concrete)

| SPI | Declared in | Implemented by | Called from | Contract shape |
|:--|:--|:--|:--|:--|
| `ITaxPolicy` | `Finvia.Contracts.Accounting` | `Finvia.Modules.Tax` | `ACC` during voucher commit | `DetermineTaxableEvent(VoucherContext) -> TaxDetermination[]` |
| `IInventoryValuation` | `Finvia.Contracts.Accounting` | `Finvia.Modules.Inventory` | `ACC` during voucher commit | `ValueMovement(StockMovementRequest) -> ValuationResult` |
| `IDocumentSource` | `Finvia.Contracts.Documents` | `ACC`/`INV`/`BNK`/`PAY` | `DOC` at render time | `GetDocumentData(DocumentRef) -> DocumentDto` |

All three are **synchronous, in-transaction, and must not open their own transaction** — they receive the ambient unit of work. Violating that is the single most likely architectural defect, so it is asserted by a test that inspects the SPI call graph.

### 2.3 Boundary rules that the build enforces

1. A module exposes exactly one facade interface (`I<Module>Facade`) plus its published DTOs; everything else is `internal`.
2. No module references another module's project. Cross-module calls go through `Finvia.Contracts` interfaces resolved by the host.
3. No module reads another module's tables, including in reports. `RPT` reads **read models it owns** (`rpt_*`), populated from module-published projection events — not from other schemas directly.
4. `IOX` and `DOC` are adapters: they may reference contracts and hosts, never domain internals.
5. `DMG` operates on storage primitives and manifests, not on domain aggregates.

---

## 3. Solution and Project Structure

### 3.1 Physical layout

One solution, twenty projects. This is deliberately not 16 × 4 layered projects: a layered quartet per module produces 64 projects, four times the build and navigation cost, for a boundary that architecture tests already enforce.

```
finvia/
  Finvia.sln
  src/
    Finvia.Kernel/              shared kernel: IDs, Money, Result, Clock, Sequence, guards
    Finvia.Contracts/           module facades, DTOs, domain events, the three SPIs
    Finvia.Persistence/         DbContext per module, migrations, provider abstractions
    Finvia.Modules.Platform/    M01
    Finvia.Modules.Security/    M02
    Finvia.Modules.Accounting/  M03
    Finvia.Modules.Inventory/   M04
    Finvia.Modules.Manufacturing/ M05
    Finvia.Modules.Orders/      M06
    Finvia.Modules.Tax/         M07
    Finvia.Modules.Banking/     M08
    Finvia.Modules.Payroll/     M09
    Finvia.Modules.Reporting/   M10
    Finvia.Modules.Interop/     M11
    Finvia.Modules.DataManagement/ M12
    Finvia.Modules.Documents/   M13
    Finvia.Api/                 X02 host + M11 adapters + web assets + workers
    Finvia.Desktop/             X01 WPF + WebView2 shell
  web/                          React + TypeScript client (shared by web and desktop)
  mobile/                       React Native / Expo client (X03)
  tests/
    Finvia.UnitTests/
    Finvia.IntegrationTests/    both providers, real databases, no mocks of persistence
    Finvia.ArchitectureTests/   reference rules, SPI call graph, naming, no-raw-sql outside repositories
  docs/phase3-architecture/
```

### 3.2 Inside a module project

```
Finvia.Modules.Accounting/
  Domain/            aggregates, value objects, invariants (no EF, no HTTP types)
  Application/       command and query handlers, validation, unit-of-work use
  Infrastructure/    EF mappings, repositories, outbox writes
  Contracts/         facade implementation + DTO mapping
  AccountingModule.cs  IModule registration: services, mappings, migrations
```

`Domain/` and `Application/` may not reference EF Core directly; `Infrastructure/` may not reference another module. These are architecture-test rules, not conventions.

### 3.3 Composition and build order

The host discovers modules via `IModule` implementations and registers them in a fixed order — `PLT`, `SEC`, `ACC`, `INV`, `MFG`, `ORD`, `TAX`, `BNK`, `PAY`, `RPT`, `IOX`, `DMG`, `DOC` — because migrations and seed data depend on that order. A module that is not registered cannot be reached: there is no dynamic plugin discovery in v1 (`REQ-PLT-015` is designed in package 3.8, not silently pre-built).

### 3.4 Testing shape

| Layer | What it proves | Volume |
|:--|:--|:--|
| Unit | Domain invariants, tax and valuation formulas against hand-computed fixtures | High, fast, no I/O |
| Integration | Command → transaction → read model, run against **both** SQLite and PostgreSQL | Medium |
| Architecture | No illegal references, SPI purity, no `double`, no cross-company query | Small, fails fast |
| Contract | API and XML envelopes against fixtures | Medium |
| Performance | `NFR-PRF-01`…`04` targets on a seeded 100k-voucher company | Small, scheduled |

---

## 4. Desktop, Web and Mobile Architecture

### 4.1 One React application, two hosts

The web client and the desktop client are the **same React + TypeScript application**. The desktop differs only in host: WPF provides the window, tray, file dialogs, printing to a local printer, and offline storage; WebView2 renders the same UI and calls the same API. This is what makes `REQ-UIK-007` (identical keyboard model across clients) achievable without maintaining two UIs.

| Concern | Desktop (WPF + WebView2) | Web (React) | Mobile (RN/Expo) |
|:--|:--|:--|:--|
| Rendering | React in WebView2 | React | React Native |
| Command path | loopback HTTPS to local `Finvia.Api` | HTTPS to `Finvia.Api` | HTTPS, read-heavy subset |
| Keyboard parity | full command registry | full command registry | gesture + subset |
| Printing | Windows spooler via host bridge | download/print dialog | not supported |
| Offline | SQLite-backed local API | none (requires connectivity) | cached reads only |
| Identity | OS-integrated session + app login | OIDC or local | OIDC or local |

**Host bridge.** WPF exposes a narrow, typed bridge to the web layer (`window.finvia.host`): print, save/open file, pick folder, get device info, lock screen. Nothing else crosses it — no SQL, no filesystem paths beyond a user-chosen file, no business logic.

### 4.2 Client-side architecture

- **State**: server state via a query cache keyed by command/query ID; local UI state in component state. No client-side replica of the ledger.
- **Commands**: every mutation is a command DTO with a `command_id`; the client retries safely (`AD-05`, `REQ-API-003`).
- **Keyboard**: one command registry (JSON) is generated from the server's command catalogue and consumed by all clients, so `NFR-UX-02` shortcut parity is a build artifact rather than a manual checklist.
- **Offline (desktop only)**: the local `Finvia.Api` runs against SQLite; the UI is unaware of which provider is behind it. This is the only offline-capable surface.

### 4.3 Mobile

Read-mostly: outstandings, ageing, approval actions, document preview. No posting surface in v1. It uses the same API and the same authorisation policy (`REQ-MOB-001/002`). Offline caching is read-only with an explicit staleness indicator — a mobile client never becomes a second writer.

---

## 5. SQLite Offline and PostgreSQL Multi-User

### 5.1 One model, two providers

Both providers run the same EF Core model, the same migrations, and the same command handlers. Divergence is confined to `Finvia.Persistence/Providers/` and to documented capability differences.

| Concern | SQLite | PostgreSQL | How parity is kept |
|:--|:--|:--|:--|
| Concurrency | single writer, WAL | MVCC, row versions | commands serialise on the company; SQLite `busy_timeout` set; no handler assumes concurrency |
| Isolation | serialised | read committed + explicit locks | posting uses an advisory/optimistic version check, not provider-specific SQL |
| Identity | rowid / explicit ULID | same | **all primary keys are ULID**, assigned in the domain, never sequences |
| Decimal | stored as TEXT with a value converter | native `numeric(19,4)` | converter unit-tested on both |
| JSON | TEXT with validation | `jsonb` | written through a single serializer |
| Full-text | FTS5 (optional) | `tsvector` | search is an optional feature; disabled parity path |
| Backup | file copy at checkpoint | `pg_dump`/logical snapshot | both produce the same manifest format (§10.4) |

### 5.2 Why ULIDs and no database-generated keys

Server-generated keys make offline creation impossible and make idempotent replay ambiguous. A ULID is time-ordered (good for index locality), generated in the domain, and identical across providers. Client-generated IDs are also what makes `REQ-API-003` idempotency and the offline operation log (§8) work without a round trip.

### 5.3 Precision rules (`AD-14`)

| Kind | Type | Scale | Note |
|:--|:--|:--|:--|
| Money | `decimal` / `numeric(19,4)` | 4 | display rounded to 2 by the presentation layer only |
| Quantity | `decimal(19,4)` | 4 | supports fractional and compound units |
| Rate / percentage | `decimal(9,6)` | 6 | GST 18.000000%, TDS 1.000000% |
| FX rate | `decimal(19,8)` | 8 | |
| Rounding | `MidpointRounding.ToEven` at line level, then sum | — | one policy, one place, tested |

`double` and `float` are banned in financial paths by an architecture test.

### 5.4 SQLite configuration for a commercial product

`journal_mode=WAL`, `synchronous=FULL` (durability over speed for a ledger), `busy_timeout=5000`, `foreign_keys=ON`, `temp_store=MEMORY`, and a single writer connection pool with readers on separate connections. The database file is placed on a local disk, never a network share — a documented installation requirement, because SMB locking breaks SQLite durability silently.

### 5.5 PostgreSQL configuration baseline

One database per installation (many companies per database, `AD-04`), `synchronous_commit=on`, connection pooling via PgBouncer in transaction mode above ~100 connections, `statement_timeout` set per workload class (reports 120 s, commands 30 s), and autovacuum tuned for the append-heavy voucher tables.

---

## 6. Database Topology Recommendation (answers D-06)

### 6.1 Recommendation

**Adopt `AD-04`: one database per installation, many companies inside it, every row carrying `company_id`, with a supported escape hatch to a dedicated database per company for tenants that contractually require physical isolation.**

This is D-06 option (a) as the default, with option (c) available through the same schema and a routing layer.

### 6.2 Justification

1. **Multi-company is a product feature, not a tenant trick.** `FRV-U-01` and `REQ-PLT-003` require several companies open in one session; Tally parity expects switching without reconnecting. Cross-database switching per company turns a menu action into a connection-pool event.
2. **Cross-company reporting and consolidation** (`REQ-RPT-*`, cash flow, funds flow) are single queries with a `GROUP BY company_id` under option (a); under option (b) they are application-side merges over N connections.
3. **Migrations are one pass.** Schema evolution across hundreds of company databases is a migration orchestrator, a partial-failure surface and a support burden — a real cost for an on-premises product where the customer may run an upgrade unattended.
4. **Backup/restore granularity is preserved anyway**, because backup is logical and company-scoped (§10.4): restoring one company does not require restoring the installation.
5. **Cost and operability.** One connection pool, one backup target, one monitoring surface, one restore drill. For a commercial ERP sold to SMEs, this is the difference between a product a two-person IT team can run and one that needs a DBA.

### 6.3 Risks and mitigations

| Risk | Mitigation |
|:--|:--|
| A missing `company_id` predicate leaks data across companies | Global query filter on every entity; a query without an ambient company scope throws; integration test seeds two companies and asserts isolation on every read path; the SQL endpoint exposes company-scoped views only |
| A large tenant degrades neighbours | Per-company resource accounting, statement timeouts, and the dedicated-database escape hatch when a tenant exceeds thresholds |
| Restore blast radius | Physical restore is per-installation; the supported customer-facing restore is the logical per-company artifact, exercised as a product feature (`REQ-DMG-002`) |
| Noisy-neighbour reporting | Reports run on a read-only connection with its own pool and timeout, and may be routed to a read replica (§12.4) |

### 6.4 Escape hatch — when a tenant gets its own database

Triggers: contractual isolation requirement; a single company exceeding ~50 M voucher lines; regulatory residency; or a tenant whose load threatens co-tenants. The mechanism is a **company-to-connection routing table** in `PLT`: the same schema, the same migrations, resolved per request. No domain code changes, which is the test of whether the abstraction was honest.

### 6.5 Decision record status

D-06 is **closed by this document** with option (a) as the default and (c) as a supported variant. This closes design gate `DG-01`. The decision is reversible at the installation level — moving a company between topologies is a logical export/import (§10.4), which is the same path as backup/restore.

---

## 7. Transaction Management Across Modules

### 7.1 The command pipeline

Every mutation, from any client, follows one path. There is no second path, including for imports:

```
command (with command_id)
  -> idempotency lookup   (already applied? return stored result, commit nothing)
  -> authorisation        (policy: module.action on company scope)
  -> validation           (domain invariants, period lock, feature flags)
  -> BEGIN TRANSACTION
       -> allocate document numbers (per company, per type, per period)
       -> module work; SPIs called inline (ITaxPolicy, IInventoryValuation)
       -> write audit delta            (same transaction, NFR-INT-05)
       -> write outbox events          (same transaction)
       -> store idempotency record     (same transaction)
     COMMIT
  -> dispatch events (after commit, at-least-once)
```

Failure at any point rolls back everything, including the audit row and the allocated number. A number gap therefore signals a rolled-back attempt, not a lost document — and the number allocator records attempts so that gap auditing is possible.

### 7.2 The unit of work

The unit of work is an ambient, single-instance service scoped to one command. It owns the transaction, the company context and the audit collector. Modules receive it; they do not create one. A handler that attempts a nested transaction, a second `SaveChanges` outside the scope, or a manual `Commit` fails an architecture test and throws at runtime.

**Module participation is synchronous and in-process.** When a sales invoice posts, `ACC` calls `ITaxPolicy` and `IInventoryValuation` inside the open transaction; those modules write their own tables using the *same* connection and transaction handed to them. This is the whole reason the monolith exists (`NFR-DAT-02`).

### 7.3 Outbox and event delivery

Events are written to `plt_outbox` in the command's transaction and dispatched after commit by a single worker per installation (PostgreSQL: `FOR UPDATE SKIP LOCKED`; SQLite: a single-process loop). Delivery is at-least-once; every handler is idempotent by `event_id`.

| Event | Consumers | Effect |
|:--|:--|:--|
| `VoucherPosted` | `RPT`, `DMG` (statistics) | refresh affected read models |
| `MasterChanged` | `RPT` | invalidate ledger/stock dimension caches |
| `AuditRecorded` | external sink (optional) | SIEM / archival export |
| `DocumentQueued` | `DOC` | render and dispatch |
| `WebhookRaised` | `IOX` | external notification |

Events are **not** used for anything that must be atomic with posting. If a consequence must be guaranteed, it belongs inside the transaction, not in the outbox.

### 7.4 Idempotency and retry

`command_id` (client-generated ULID) is unique per company. The idempotency record stores the outcome and the response payload for 72 hours; a replay returns the original result with `replayed: true`. This makes the desktop retry, the offline log replay and the API retry all safe without coordination.

### 7.5 Read models and reporting consistency (`AD-13`)

Two consistency classes, chosen per report and documented in the report definition:

| Class | Mechanism | Used for |
|:--|:--|:--|
| **Strict** | Query executed inside a snapshot transaction against live module tables through the reporting facade | Trial balance, balance sheet, P&L, statutory returns — anything a statutory filing reads |
| **Projected** | `rpt_*` read models refreshed by outbox events, with a visible `as_of` timestamp | Day book, dashboards, ageing, movement analysis, mobile views |

A strict report never reads a projection; a projected report always shows its `as_of`. This resolves the tension between `REQ-RPT-001` (drill must reach the voucher) and `NFR-PRF-02` without inventing a second ledger.

### 7.6 Long-running operations

Bulk import (`REQ-IOX-007/008`) and payroll runs are **staged**: a batch record is created, rows are validated into a staging table, then the batch commits in bounded chunks under a batch-level ledger. A failed batch is resumable or cancellable without leaving partial postings visible, because staging rows are not vouchers and the batch ledger controls what has been promoted. Whole-file atomicity is preserved for files under a configurable threshold (default 5 000 rows).

---

## 8. Offline Synchronisation and Conflict Resolution

### 8.1 The site model (`AD-07`)

A **site** is one installation holding one writable copy of a company. Modes:

| Mode | Store | Writable by | Sync |
|:--|:--|:--|:--|
| Server (head office) | PostgreSQL | all authorised users | none needed |
| Offline desktop | SQLite | the checking-out user | bidirectional, explicit |
| Read replica | PostgreSQL | none | one-way, streaming |

**Rule: a company is writable in exactly one site at a time.** Two sites never hold the same company writable. This is a deliberate commercial decision — a multi-master ledger requires merge semantics that no statutory audit trail can justify — and it is enforced by a **durable checkout grant** recorded in `PLT`: `(company_id, holder_site_id, checkout_id, epoch, granted_at, valid_until, offline_window, released_at)`.

A grant is issued once and is honoured **offline** for its whole validity window. Writing never depends on a heartbeat, a lease renewal or the server being reachable: the device holds a signed copy of its grant and stamps every command with `(checkout_id, epoch)`. The `epoch` is the fencing token and only ever increases (§8.4).

### 8.2 The operation log

Every command applied in an offline site is also appended to `plt_operation_log` with: `command_id`, `command_type`, payload, `applied_at`, `base_sequence`, and a hash chain entry over the previous entry (tamper evidence for the audit trail). The log is appended in the same transaction as the command, so the log and the data cannot diverge.

### 8.3 Synchronisation protocol

1. Site requests a sync session, presenting its `checkout_id`, its `epoch` and the hash of its last acknowledged entry.
2. Server verifies the checkout and the epoch (§8.4), then issues a server sequence watermark.
3. Site uploads operation-log entries after its last acknowledged sequence.
4. Server replays each command through the **same command pipeline** as a live command — same validation, same idempotency by `command_id`, same audit. Nothing bypasses posting.
5. Accepted commands return their results and a new watermark; rejected commands return a conflict record (§8.5).
6. Server streams downstream changes the site has not seen (master data, other users' documents) and the site applies them through the same read-model/delta path.
7. Checkout validity extended, or released; the site is now current. Extension is a convenience, never a precondition for writing.

Replay is not a bulk copy: it is command replay, which is why it cannot create an unbalanced or unaudited state.

### 8.4 Checkout, fencing and extended disconnection

A checkout is a **state, not a heartbeat**. The grant is valid until `valid_until`, and inside that window a site writes with no server contact at all — the only model that survives a site being disconnected for weeks.

| Rule | Statement |
|:--|:--|
| F-1 | A grant is issued for one company to one site and carries a monotonically increasing `epoch`. Two grants for one company can never share an epoch. |
| F-2 | The default `offline_window` is **90 days**, renewable while online. Renewal extends `valid_until` and never changes the epoch, so renewal is not a re-election. |
| F-3 | Every offline command records `(checkout_id, epoch, base_sequence)` in `plt_operation_log`. At replay the server rejects any command whose `epoch` is below the company's current epoch (`CHECKOUT_FENCED`), applying nothing. |
| F-4 | A takeover ("check out here") bumps the epoch on the server and marks the previous grant `superseded`. The superseded device keeps its local data, can still read, and can export its unsynced log; nothing it recorded is deleted. |
| F-5 | Past `valid_until` a site becomes **read-only for new documents** and keeps accepting edits to unsynced drafts. It never discards local work and never auto-posts it under a new epoch. |
| F-6 | A device disconnected beyond the window continues to read and to export its operation log to a file, which can be imported at any site holding the company's current epoch. Import is validated by `command_id` idempotency, never by the device clock. |
| F-7 | Revoking a grant (lost device) bumps the epoch immediately; the stolen device is fenced at the first command it replays. |

**Why not a short online lease.** A 30-second heartbeat with a 2-minute expiry converts every network blip into a service interruption and makes lawful offline work impossible, contradicting `AD-03` and `AC-SEC-07`. Fencing, not expiry, is what prevents a second writer: the epoch is checked server-side at replay, so a device that resumes after any length of disconnection can only present work that is rejected and preserved — it cannot overwrite the current holder's ledger.

### 8.5 Conflict classes and resolution

| Class | Example | Resolution |
|:--|:--|:--|
| **No conflict** (append) | Two vouchers on different dates | Both accepted; numbering re-allocated server-side on replay |
| **Master edit vs master edit** | A ledger renamed in both sites | No automatic winner. The version mismatch is refused (`CONFLICT_REQUIRES_DECISION`), both versions persist as a `conflict_record`, and the user makes one effective by re-submitting it as a new command |
| **Master edit vs transaction** | A ledger deactivated offline while a voucher used it on the server | Command rejected with a stated reason; the offline voucher is retained in the log for correction, not deleted |
| **Number collision** | Same voucher number allocated in both sites | Not a conflict by design: numbering is re-allocated in the replay transaction; the site's display number is provisional until synced |
| **Period lock** | Offline voucher dated in a period locked on the server | Rejected on replay; surfaced with the lock reason |

**No silent financial overwrite, and no automatic financial merge.** Not field-level, not document-level, not by timestamp, not by site priority, not by "last write wins". A conflicting financial edit is either accepted whole (its base version matched) or refused whole and surfaced; the server never applies a partial or a guessed reconciliation of two versions of a voucher, a bill allocation, a stock movement or a balance-affecting master. The only values that may resolve automatically are presentation preferences that no ledger, document or referenced master depends on. A rejected command is a result, not an error, and the UI must present it.

### 8.6 What is explicitly not supported

Multi-master editing of one company; offline posting to a company that site has not checked out; conflict-free replication of inventory quantities across sites (inventory is company-scoped and company is single-writer); and offline approval workflows (`REQ-MOB-002` requires connectivity). These are documented product limits, not pending features — a support answer, not a bug report.

---

## 9. Authentication, Authorisation and Company Isolation

### 9.1 Identity

| Deployment | Identity source |
|:--|:--|
| On-premises, small | Local accounts in `sec_user`, Argon2id password hashes, optional TOTP |
| On-premises, enterprise | OIDC (Entra ID, Google Workspace, Keycloak) with local fallback for the break-glass admin |
| Hosted | OIDC only; local passwords disabled at the installation level |

Desktop sessions additionally bind to the OS user where available; this is convenience and audit context, never the sole factor.

### 9.2 Tokens

JWT access token (15 min, RS256, signed by the installation key), refresh token (8 h sliding, rotating, stored hashed and revocable), and API keys for integrations (scoped, read-only by default, no refresh). Tokens carry `user_id`, `company_ids`, `roles` and a `session_id` for revocation. No token carries business data.

### 9.3 Authorisation

Permissions are `module.action` (e.g. `acc.voucher.post_any_date`, `rpt.export`, `plat.company.shut`). Roles are named permission sets; users hold roles per company. Every command declares its required permission as metadata, so a missing permission is a **startup** failure of the command registry, not a runtime surprise. The same policy object is enforced by desktop, web, API, mobile and the XML listener (`NFR-SEC-02`).

Two permissions deserve emphasis: `audit.read` (browsing the audit trail, `REQ-PLT-016`) and `acc.voucher.backdate` (dating before the current period) — both are separate grants, not role defaults.

### 9.4 Company isolation — six layers

| Layer | Mechanism | Fails how |
|:--|:--|:--|
| 1. Session | `company_id` fixed in the session/token; switching company re-issues the token | no ambient scope ⇒ request rejected |
| 2. Query | EF Core global query filter on every company-scoped entity | a query without a scope throws in all environments |
| 3. Database — structure | Every tenant table: `company_id NOT NULL`, primary key `(company_id, id)`, **every** foreign key composite and including `company_id`, `CHECK` constraints on the scope column, and per-company unique constraints (voucher number, GSTIN + invoice, statement fingerprint) instead of global ones; indexes lead with `company_id` | a row referencing another company's parent cannot be stored: the composite FK fails on both providers |
| 4. Database — guard | SQLite: `BEFORE INSERT/UPDATE` triggers reject a child row whose parent lives in another company (no RLS exists there). PostgreSQL: row-level security policies on every tenant table using `company_id = current_setting('app.company_id')`, `FORCE ROW LEVEL SECURITY` so the table owner is not exempt, and a per-command `SET LOCAL` of the scope | a hand-written SQL statement returns no rows and writes none, including when it is issued by the application's own login |
| 5. Database — privilege | The runtime role holds no `BYPASSRLS`, no `SUPERUSER` and no DDL; the read-only SQL endpoint uses a role with `SELECT` on `v_*` views only; no runtime role may `TRUNCATE` or `DROP` a tenant table | disabling the guard requires an administrative account that does not exist at runtime and whose use is itself audited |
| 6. Test | Isolation suite seeds two companies and asserts zero cross-reads on every read path, plus direct SQL attempts that must return nothing | build failure |

Isolation is treated as a **database property, not a coding convention**: the application filter (layer 2) is the fast path, and layers 3–5 are what remain true when a developer writes raw SQL, a migration is written by hand, or a support engineer opens a client. No cross-company read is possible without an explicit, separately authorised `report.consolidate` permission that runs through a dedicated facade, and that facade is the only code permitted to set a multi-company scope.

### 9.5 Network surfaces (`REQ-SEC-005`)

| Surface | Authentication | Authorisation | Notes |
|:--|:--|:--|:--|
| Desktop → local API | loopback + session token | policy | loopback-only binding; no LAN exposure |
| Web / mobile → API | OIDC or local + JWT | policy + company scope | TLS required; HSTS |
| XML-over-HTTP listener (9000) | API key or token, IP allowlist | operation-scoped | **off by default**; enabled per installation with a warning |
| Read-only SQL endpoint | dedicated database role, view-only grants | view ownership (`v_*` are company-scoped) | no write privilege exists at the role level |
| Webhooks (outbound) | HMAC signature | — | consumer verifies |

Anonymous access to company data is impossible on every surface — there is no configuration switch that disables authentication.

---

## 10. Encryption, Backup, Restore and Crash Recovery

### 10.1 Encryption decision (answers D-07)

**M1 architecture decision (`AD-28/31`):** retain the per-company DEK and AES-256-GCM direction in `AD-09`, with the existing Argon2id design parameters below. The customer controls encryption and recovery credentials. There is no universal master password and no mandatory vendor key escrow. Company authentication, user permissions, optional Finvia Vault protection and backup protection are separate controls. Tally-style usability is a product objective, not a claim about Tally's proprietary implementation.

| Layer | Mechanism |
|:--|:--|
| Data at rest — SQLite | SQLCipher (AES-256) on the company file; key never written beside the file |
| Data at rest — PostgreSQL | Volume/disk encryption at the infrastructure layer **plus** application-level column encryption for bank account numbers, IFSC, identity numbers and vault secrets |
| Key hierarchy | Per-company **data key (DEK)** (AES-256-GCM) wrapped by a **key-encryption key (KEK)**; the existing Argon2id design uses 64 MiB, 3 iterations and parallelism 4. Any local OS keystore integration remains customer-controlled and must preserve offline recovery |
| In transit | TLS 1.2+ everywhere, including loopback where practical |
| Backups | M1 requires the consistent snapshot and integrity manifest. M13 encrypts production backup payloads and cryptographically signs manifests; manifests carry a key identifier, never key material |

**Recovery policy.** Customer-held encryption and recovery credentials must work offline. The customer is responsible for preserving them; loss can make protected data unrecoverable and is disclosed before Vault activation. There is no vendor-held recovery path or mandatory escrow. M1 records the key-provider and recovery interfaces, key identifiers and versions, rotation behavior, and refusal behavior for unknown versions. Protected production use waits for M13 implementation and explicit security acceptance.

### 10.2 Key lifecycle

Each envelope records its format/key version and the algorithm/KDF identifiers and parameters required to read it. Unknown or unsupported versions fail closed; no downgrade or guessed interpretation is allowed. Rotation re-wraps the DEK under a new customer-controlled KEK and retains the prior version until the transition is verified. Recovery works without a network or vendor service. M13 verifies these behaviors against the approved M1 design.

### 10.3 Secrets

No secret in code, config files, logs or client assets (`NFR-SEC-03`). Installation secrets live in the OS credential store or a sealed configuration file encrypted with the machine key; service credentials (bank APIs, GSTN GSP, SMTP) are per-company records encrypted with the company DEK.

### 10.4 Backup (`AD-10`)

| Aspect | Design |
|:--|:--|
| Unit | One company (customer-facing) or the whole installation (operator) |
| Method | Online logical snapshot: PostgreSQL → consistent snapshot transaction + `COPY` stream, or `pg_dump`; SQLite → `VACUUM INTO` at a checkpoint |
| Contents | Company rows, schema version, configuration, key identifier, attachment manifest |
| Manifest | SHA-256 per part + overall, schema version, company ID, `as_of`, row counts per table |
| Schedule | Hourly incremental (WAL/oplog shipping) optional; nightly full; on-demand before upgrade |
| Retention | 7 daily, 4 weekly, 12 monthly, configurable per installation |
| Verification | Automatic restore-to-scratch of the latest backup weekly, comparing row counts and a sampled checksum |
| Off-site | Object storage target (S3-compatible or SMB share); baseline access and integrity controls remain mandatory. Production client-side backup encryption is delivered in M13 |

Consistent backup, integrity manifests, restore validation and recoverability remain required by baseline §4.6 and `NFR-DAT-05`; they are not deferred. Production encrypted backups and cryptographically signed manifests are M13 deliverables under `AD-28`. A checksum does not authenticate a manifest.

### 10.5 Restore

Restore is a product feature (`REQ-DMG-002`), not a DBA procedure: validate manifest → verify checksums → check schema compatibility and migrate forward if needed → stage into a scratch schema → integrity checks (double-entry balance per period, orphan checks, audit-chain continuity) → promote, or refuse with a stated reason and leave existing data untouched. Partial restore of one company into an installation that already has others is supported; restore never silently overwrites another company.

### 10.6 Crash recovery

| Failure | Behaviour |
|:--|:--|
| Process kill mid-command | PostgreSQL/ SQLite roll back the open transaction; audit and outbox roll back with it (`NFR-INT-05`) |
| Power loss | WAL replay; `synchronous=FULL`/`synchronous_commit=on` bounds loss to the in-flight transaction |
| Disk full | Command fails cleanly; the installation enters read-only mode with a stated reason rather than corrupting a write |
| Corruption detected at startup | Refuse to open the company, offer restore (newer backup) or integrity repair (`REQ-DMG-004`), never auto-truncate |
| Half-applied import | Staging model prevents partial promotion (§7.6) |
| Duplicate command after crash | Idempotency record returns the original result (§7.4) |

Startup runs a fast integrity check (page checksum for SQLite, `amcheck` sample for PostgreSQL) and writes an event to the operational log; a failed check blocks the company from opening rather than serving questionable data.

### 10.7 Recovery objectives

| Scenario | RPO | RTO |
|:--|:--|:--|
| Process crash | 0 | < 1 min |
| Disk loss (server) | ≤ 24 h (nightly) or ≤ 15 min with WAL shipping | ≤ 2 h (install + restore) |
| Accidental deletion of one company | ≤ 24 h | ≤ 1 h (single-company restore) |
| Ransomware on server volume | ≤ 24 h | ≤ 4 h (restore from off-site, verify, repoint) |

---

## 11. API and Integration Architecture

### 11.1 REST API (`AD-11`)

- Base path `/api/v1`, JSON only, `ProblemDetails` for all errors with a stable `code`.
- Resource reads (`GET`) map to query facades; mutations (`POST`) map to **commands**, never to CRUD on tables. There is no `PUT /ledger/{id}` that writes columns.
- Paging is cursor-based (ULID) for large collections; reports use an explicit `page_token` returned by the report engine.
- Every mutation requires `Idempotency-Key` (must equal the command's `command_id`).
- Versioning: additive changes within `v1`; a breaking change opens `v2` and `v1` is supported for 12 months.
- OpenAPI 3.1 is generated from the command catalogue, so the document cannot drift from the implementation.

### 11.2 XML-over-HTTP compatibility listener (`REQ-IOX-001`…`005`)

A separate, disable-by-default endpoint on port 9000 speaking the Tally-compatible `ENVELOPE/HEADER/BODY` shape. Internally it is an **adapter**: parse → validate → map to the same commands → return `CREATED`/`ALTERED`/`LINEERROR`. It is not a second write path. Import honours `ISDEEMEDPOSITIVE` semantics at the mapping boundary, converting to Finvia's signed-amount representation once (`REQ-IOX-004`).

### 11.3 Read-only SQL surface (`REQ-IOX-006`)

A database role with `SELECT` on `v_*` views only. Views are company-scoped, stable-named, documented, and versioned with `v_<domain>_<entity>`. No view joins across companies; a `company_code` column is exposed so BI tools can filter. The role has no table grants, so a write attempt fails at the privilege level rather than in application code.

### 11.4 Files, events and outbound integration

| Channel | Use | Contract |
|:--|:--|:--|
| Import (`Alt+O`) | Masters, vouchers | staged batch (§7.6), per-row result |
| Export (`Alt+E`) | Excel, PDF, JSON, CSV, HTML | byte-stable for unchanged data (`REQ-IOX-009`) |
| Webhooks | Voucher posted, approval required | HMAC-signed, retried with backoff, dead-letter after 24 h |
| Partner APIs | GSTN GSP, IRP, bank APIs | per-company credentials, circuit breaker, outbound-only from the API node |

### 11.5 Limits

Per-installation rate limits on the API (default 600 req/min/user) and on the XML listener (60 req/min); request size cap 25 MB; import file cap 250 MB with streaming parse. Limits are configuration, published in `/api/v1/meta/limits`.

---

## 12. Deployment Architecture and Scalability

### 12.1 Three deployment tiers

| Tier | Shape | Store | Clients |
|:--|:--|:--|:--|
| **A — Single PC** | `Finvia.Desktop` + local `Finvia.Api` | SQLite (encrypted file) | desktop only |
| **B — On-premises server** | `Finvia.Api` on Windows Server or Linux, PostgreSQL on the same or a second host | PostgreSQL | desktop (LAN), web, mobile, integrations |
| **C — Hosted** | N stateless API nodes behind a load balancer, managed PostgreSQL, object storage | PostgreSQL | web, mobile, desktop (HTTPS) |

Tier B is the primary commercial target; Tier A is the branch/small-office case, and Tier C is the same code path as B with more nodes.

### 12.2 On-premises topology (Tier B)

```
  LAN clients ─┐
  Web users ───┼─ TLS ─> reverse proxy (IIS/nginx) ─> Finvia.Api (1..2 nodes)
  Mobile ──────┘                                          |
  Integrations ── port 9000 (optional) ──────────────────┤
                                                          v
                                              PostgreSQL (5432, local only)
                                                          |
                                                  backup target (NAS/offsite)
```

Only the proxy is exposed. PostgreSQL binds to loopback. The XML listener is off unless enabled. Backups leave the host through a service account with write-only access to the target.

### 12.3 Install and upgrade

Single installer (MSI/`systemd` unit) that provisions the database, applies migrations, seeds the installation key, and starts the service. Upgrade is: backup → migrate → health check → roll forward or restore. Migration is forward-only with a tested restore path (`NFR-DAT-05`); a failed migration leaves the previous version runnable against the restored backup.

### 12.4 Scaling levers, in the order they should be pulled

1. **Vertical** — SQLite→PostgreSQL is a tier change; PostgreSQL node sizing covers most SMEs.
2. **Indexes and query shape** on the strict-report path; the 100k-voucher target is an indexing problem before it is a hardware problem.
3. **API nodes** — stateless, add behind the proxy; sessions live in tokens, not memory.
4. **Read replica** — route projected reports and the SQL endpoint; strict reports stay on primary until lag is proven irrelevant.
5. **Per-company database** (§6.4) for a tenant that outgrows co-tenancy.
6. **Table partitioning** by `company_id` and fiscal year on `acc_voucher_line` and `inv_stock_ledger` — designed in, enabled when a company passes ~10 M lines.

### 12.5 Sizing guidance

| Workload | vCPU | RAM | Disk | Notes |
|:--|:--|:--|:--|:--|
| Tier A (1 user, 1 company) | 4 | 8 GB | SSD 100 GB | SQLite |
| Tier B (up to 25 concurrent users, 3 companies, 100k vouchers each) | 8 | 16 GB | SSD 500 GB | PostgreSQL local |
| Tier B+ (up to 75 users, 10 companies) | 16 | 32 GB | NVMe 1 TB | API ×2 + DB host |
| Tier C (per 100 companies, pooled) | 8–16 | 32 GB | managed | scale by adding API nodes |

These are planning figures consistent with `NFR-PRF-01`…`04`; they are not benchmark results and must be validated by the performance test suite before being published to customers.

### 12.6 Operability

Structured logs with `correlation_id` and `command_id`; metrics for command latency p50/p95, report latency, outbox lag, backup success, failed logins; a health endpoint per node; a diagnostic bundle export (`NFR-OPS-01`) that excludes business data and secrets. Alerts: outbox lag > 5 min, backup failure, disk < 15%, restore verification failure.

---

## 13. Traceability, Open Items and Gate Status

### 13.1 Gates closed or advanced by this document

| Gate | Status after 3.2 |
|:--|:--|
| `DG-01` persistence topology (D-06) | **Closed** — §6, shared database default, per-company escape hatch |
| `DG-05` encryption and key recovery (D-07) | **Architecture closed in M1** — owner-approved `AD-28/31`; customer-controlled offline recovery, no universal master or mandatory vendor escrow. Production implementation and explicit acceptance remain M13 |
| `DG-06` audit persistence mechanism | **Closed** — §7.1/§7.2 and `NFR-INT-05` atomicity boundary |
| `DG-07` backup/restore/integrity design | **Closed** — §10.4/§10.5 |
| `DG-02` drill contract | Open — design package 3.6 |
| `DG-03` valuation semantics and method change | Open — design package 3.2 detail |
| `DG-04` payroll rule set and run model | Open — design package 3.5 |

### 13.2 Requirement coverage of this document

| Area | Covered by |
|:--|:--|
| `REQ-PLT-001/002/003`, `REQ-SEC-005` | §9 |
| `REQ-ACC-003`, `NFR-INT-01/05` | §7 |
| `REQ-INV-009/016`, `REQ-MFG-006` | §5.3, §7.2 (calculation detail in 3.3) |
| `REQ-RPT-001`, `NFR-PRF-02` | §7.5 |
| `REQ-IOX-*`, `REQ-API-*` | §11 |
| `REQ-DMG-001/002`, `NFR-DAT-03/05` | §10.4, §10.5 |
| `REQ-DMG-005` | §8 |
| `NFR-DAT-01/02`, `NFR-PRF-04` | §5, §7, §12 |
| `NFR-SEC-01/02/03` | §9, §10 |
| `NFR-UX-01/02` | §4.2 |
| `NFR-OPS-01` | §12.6 |

### 13.3 Open items for the owner

1. **Production security acceptance** — required before protected production use. M13 must implement and verify the customer-controlled offline key lifecycle and encrypted/signed backup path specified by the M1 architecture (`AD-28/31`).
2. **Offline scope** — the design supports one writable site per company (§8). If branch-level concurrent posting to the same company is required, that is a different product decision and must be taken now, not retrofitted.
3. **Sizing figures** — §12.5 are planning targets pending the performance suite.
4. **XML listener exposure** — off by default; enabling it on a public interface should require an explicit acknowledgement.

### 13.4 What this document does not do

It writes no code, no schema and no migrations; it defines no physical table (that is 3.3/3.4); it does not close the valuation, drill or payroll design gates; and it modifies no existing document.
