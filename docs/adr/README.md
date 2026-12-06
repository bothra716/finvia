# Architecture Decision Records

One file per decision, immutable once accepted (`07-DEVELOPMENT-ROADMAP` §5.2). A decision is changed by
superseding it with a new record, never by editing the old one.

`AD-01`…`AD-14` are recorded in `02-SYSTEM-ARCHITECTURE.md` §0. `AD-15`…`AD-33` are recorded in
`08-ARCHITECTURE-DECISIONS-ADDENDUM.md` §0.4. Each file below is an index entry: the normative text,
rationale and rejected alternatives live in the source document, so the two cannot drift apart.

| ID | Decision | Source |
|:--|:--|:--|
| AD-01 | Modular monolith with 13 domain libraries and 3 client surfaces | `02-SYSTEM-ARCHITECTURE.md §0` |
| AD-02 | One project per module with architecture-tested internal folders | `02-SYSTEM-ARCHITECTURE.md §0` |
| AD-03 | PostgreSQL is the system of record; SQLite is a deployment mode | `02-SYSTEM-ARCHITECTURE.md §0` |
| AD-04 | Shared database with a company discriminator and a dedicated-database escape hatch | `02-SYSTEM-ARCHITECTURE.md §0` |
| AD-05 | Exactly one database transaction per command | `02-SYSTEM-ARCHITECTURE.md §0` |
| AD-06 | Outbox with at-least-once domain events | `02-SYSTEM-ARCHITECTURE.md §0` |
| AD-07 | Single writable site per company | `02-SYSTEM-ARCHITECTURE.md §0` |
| AD-08 | Authentication on every network surface | `02-SYSTEM-ARCHITECTURE.md §0` |
| AD-09 | AES-256-GCM at rest with a per-company data key | `02-SYSTEM-ARCHITECTURE.md §0` |
| AD-10 | Consistent logical backup with a SHA-256 manifest | `02-SYSTEM-ARCHITECTURE.md §0` |
| AD-11 | REST/JSON command facade plus three compatibility adapters | `02-SYSTEM-ARCHITECTURE.md §0` |
| AD-12 | Stateless API nodes behind a load balancer | `02-SYSTEM-ARCHITECTURE.md §0` |
| AD-13 | Reporting reads projections or a snapshot, never the posting path | `02-SYSTEM-ARCHITECTURE.md §0` |
| AD-14 | Money is decimal(19,4) end to end with no binary floating point | `02-SYSTEM-ARCHITECTURE.md §0` |
| AD-15 | Scaled-integer money on SQLite over one portable domain | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §1` |
| AD-16 | Company isolation is a database property with forced row-level security | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §2` |
| AD-17 | Company-level durable checkout with epoch fencing and quarantined recovery | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §3` |
| AD-18 | Exact equality for posted amounts with one rounding register | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §4` |
| AD-19 | Canonical requirement counts and gate identifiers | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §5` |
| AD-20 | Exact dependency pins and a commercial-licence allowlist | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §6` |
| AD-21 | Statutory parameters activate only on a signed per-domain verification record | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §7` |
| AD-22 | Staged import with row-level quarantine, correction and controlled retry | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §8` |
| AD-23 | Duplicate handling by explicit natural key, never an upsert | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §9` |
| AD-24 | Payroll proration on paid days and per-head rounding | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §10` |
| AD-25 | XML and read-only SQL surfaces; native ODBC stays unverified and unclaimed | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §11` |
| AD-26 | Banking reconciliation computed from first principles with stated signs | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §12` |
| AD-27 | An independent change log instead of the external AlterID counter | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §13` |
| AD-28 | M1 security architecture, M13 protection implementation | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §15` |
| AD-29 | Preserve historical audit anomalies and evidence | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §16` |
| AD-30 | Critical-engine quality and staged performance acceptance | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §17` |
| AD-31 | Separate customer-controlled offline security domains | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §18` |
| AD-32 | Owner-controlled GitHub and isolated hosted CI | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §19` |
| AD-33 | M1 hosted PostgreSQL recovery deferral and replacement assurance | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md §20` |
