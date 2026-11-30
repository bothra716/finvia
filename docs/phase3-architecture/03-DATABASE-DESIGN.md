# Finvia Phase 3 — Relational Database Design

**Document ID**: `FINVIA-PHASE3-DATABASE-DESIGN-v1.0`
**Date**: 29 November 2026
**Status**: **DRAFT for owner review — design specification only. No schema, migration, or application code is written or executed by this document.**
**Inputs**: `01-REQUIREMENTS-BASELINE.md` v1.1 (`01-REQUIREMENTS-BASELINE`), `02-SYSTEM-ARCHITECTURE.md` v1.0 (`02-SYSARCH`), `PROJECT-HANDOVER.md` §1.2, `REGISTRY-REVIEW.md`.
**Compliance**: No existing document modified. No TallyPrime operated. No desktop automation started. No application code, migration, or physical table created. `STOP` sentinel remains active.

---

## 1. Purpose and Scope

This document specifies the complete logical relational schema for Finvia Phase 3 across all 16 modules (13 domain + 3 surfaces). It defines tables, columns, data types, keys, constraints and indexes; SQLite and PostgreSQL compatibility rules; company isolation; financial precision; accounting/inventory/voucher relationships; effective-dated statutory configuration; the atomic audit trail and transaction boundary; synchronisation metadata and conflict prevention; and migration/backup/recovery design.

It is a design artefact for Phase 3 (architecture and design). Implementation (EF mappings, migrations, providers) is deferred to Phase 4 per the baseline phase split. Where a baseline design gate (DG) remains open, this document states the decision needed and proceeds on a reversible default.

---
## 2. Governing Constraints from Baseline and Architecture

| ID | Requirement / decision | Design consequence |
|---|---|---|
| `NFR-DAT-01` | Same domain model on SQLite (single-user/offline) and PostgreSQL (multi-user), identical semantics including decimal arithmetic, isolation and concurrency. | No provider-specific SQL in domain code; all DDL expressible in both dialects; EF Core migrations are the single source of schema truth. |
| `NFR-DAT-02` | Exactly one transactional scope per command, spanning every module touched; no distributed transaction or compensating saga for posting. | All module tables for one command commit in a single `DbContext` transaction; SPIs (`ITaxPolicy`, `IInventoryValuation`) receive the ambient transaction. |
| `NFR-DAT-03` | Backup artifacts carry a manifest whose checksum is verified on restore; restore never partially replaces data. | `dmg_backup_manifest` + per-artifact SHA-256; restore validated before commit. |
| `NFR-DAT-04` | Schema versioned and migratable forward without data loss; migration tested against a populated pre-migration fixture. | Version table plus `dmg_schema_version`; forward-only migrations with tested restore path. |
| `NFR-DAT-05` | Recoverability is a design property; every schema version backed up at a transactionally consistent point and round-trip tested. | Online logical snapshot at a consistent transaction point; restore through validation pipeline. |
| `NFR-INT-01` | `Σ debits ≡ Σ credits` enforced in the database, not only in application code. | Commit-time check plus application invariant; zero unbalanced commits under fault injection. |
| `NFR-INT-05` | Mandatory audit records written in the same transaction as the financial change; no path commits a financial change without its audit record. | `plt_audit_event` written inside the command transaction; forced audit-write failure rolls the posting back. |
| `REQ-PLT-001` | Every row isolated by company; a query scoped to one company returns zero rows of another. | `company_id NOT NULL` on every company-scoped table; global query filter; composite indexes lead with `company_id`. |
| `REQ-PLT-002` | Financial year and period state per company; posting into a locked period refused and audited. | `company_period` with lock state; period checked at voucher commit. |
## 3. Naming, Dialect and Compatibility Conventions

### 3.1 Naming
- Schema: `dbo` (EF Core default); tables lower_snake_case prefixed by module: `plt_*`, `sec_*`, `acc_*`, `inv_*`, `mfg_*`, `ord_*`, `tax_*`, `bnk_*`, `pay_*`, `rpt_*`, `dmg_*`, `doc_*`.
- Primary keys: `<table>_id`, type `bigint` identity (PostgreSQL `BIGSERIAL`, SQLite `INTEGER PRIMARY KEY AUTOINCREMENT`).
- Natural/domain keys: ULID text (`char(26)`) for command/idempotency keys and document references where client-generated uniqueness is needed.
- Foreign keys: `<module>_<table>_id` referencing `<module>_<table>(<table>_id)`.
- Indexes: `IX_<module>_<table>_<columns>`, composite indexes lead with `company_id` on company-scoped tables.
- Read-only views for the SQL endpoint: `v_<module>_<entity>`, company-scoped, `SELECT`-only role.

### 3.2 Data types (dual-provider)
| Logical type | PostgreSQL | SQLite | Notes |
|---|---|---|---|
| Money / amount | `numeric(19,4)` | `decimal(19,4)` stored as TEXT via value converter; no `REAL`; application enforces 4dp; presentation rounds to 2dp only |
| Quantity | `numeric(19,4)` | `decimal(19,4)` stored as TEXT via value converter; no `REAL`; fractional and compound units |
| Rate / percentage | `numeric(9,6)` | `decimal(9,6)` stored as TEXT via value converter; no `REAL`; GST 18.000000%, TDS 1.000000% |
| FX rate | `numeric(19,8)` | `decimal(19,8)` stored as TEXT via value converter; no `REAL`; 8dp precision |
| Timestamp | `timestamptz` | `TEXT` (ISO-8601 UTC) | All times UTC; `created_at`/`updated_at` on mutable rows |
| Identifier (surrogate) | `bigint` | `INTEGER` | `IDENTITY`/`AUTOINCREMENT` |
| Identifier (domain/ULID) | `char(26)` | `TEXT` | Command keys, document refs |
| JSON | `jsonb` | `TEXT` (validated JSON) | Audit deltas, IMS state, tax determination payload |
| Boolean | `boolean` | `INTEGER` (0/1) | |
| Text (bounded) | `varchar(n)` | `TEXT` | Length enforced in application + migration |
| Text (unbounded) | `text` | `TEXT` | |

SQLite has no native `numeric(p,s)` enforcement; EF value converters and application validation enforce precision/scale identically on both providers (`NFR-DAT-01`).

### 3.3 Provider-specific notes (non-domain)
## 4. Cross-Cutting Tables (Owned by PLT, Serve Every Module)

### 4.1 `plt_company` — company master

| Column | Type | Null | Key | Description |
|---|---|---|---|---|
| `company_id` | bigint | NO | PK | Surrogate |
| `company_code` | varchar(20) | NO | UQ | Short code used in connection routing and file names |
| `company_name` | varchar(200) | NO | | Display name |
| `gstin` | varchar(15) | YES | | GST registration number |
| `pan` | varchar(10) | YES | | Income-tax PAN |
| `financial_year_start` | date | NO | | Books-beginning-from date (`REQ-PLT-002`) |
| `base_currency` | char(3) | NO | | ISO currency, default `INR` |
| `books_locked_until` | date | YES | | Period-lock boundary; posting on/before refused |
| `audit_trail_enabled` | boolean | NO | DEFAULT true | `REQ-PLT-013`; cannot be disabled once true |
| `encryption_policy` | varchar(40) | YES | | `D-07` policy in force (password-derived / customer-managed) |
| `vault_key_wrapped` | text | YES | | Wrapped data-encryption key (never raw) |
| `is_active` | boolean | NO | DEFAULT true | Company can be shut (`REQ-PLT-001`) |
| `created_at` | timestamptz / TEXT | NO | | |
| `created_by` | varchar(100) | NO | | Actor |

Constraints: `company_code` unique; `gstin`/`pan` unique when present; `financial_year_start` not null.

### 4.2 `plt_company_period` — open/closed periods

| Column | Type | Null | Key |
|---|---|---|---|
| `period_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company(company_id)` |
| `period_start` | date | NO | |
| `period_end` | date | NO | |
| `period_name` | varchar(20) | NO | e.g. `2026-27`, `Apr-26` |
| `is_locked` | boolean | NO | DEFAULT false |
| `locked_at` | timestamptz / TEXT | YES | |
| `locked_by` | varchar(100) | YES | |

Indexes: `UK (company_id, period_start)`, `IX plt_company_period_company_id_period_start`. Check: `period_end >= period_start`.

### 4.3 `plt_feature_config` — F11/F12 feature gates

| Column | Type | Null | Key |
|---|---|---|---|
| `config_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `screen_id` | varchar(60) | NO | Context-sensitive configuration screen (`REQ-PLT-011`) |
| `feature_key` | varchar(60) | NO | e.g. `maintain_payroll`, `enable_payroll_statutory` |
| `feature_value` | text | YES | |
| `is_enabled` | boolean | NO | DEFAULT false |
| `updated_at` | timestamptz / TEXT | NO | |

Indexes: `IX (company_id, screen_id)`, `IX (company_id, feature_key)`. Child statutory gate unavailable while payroll disabled (`REQ-PAY-001`/`002`, `CF`/`BL` gating).

### 4.4 `plt_audit_event` — immutable audit trail

This is the `audit_trail_events` table referenced in H §1.3 and `REQ-PLT-013` / `NFR-INT-02` / `NFR-INT-05`.

| Column | Type | Null | Key |
|---|---|---|---|
| `event_id` | bigint | NO | PK |
| `command_id` | char(26) | NO | Idempotency key of the originating command |
| `company_id` | bigint | NO | FK → `plt_company` |
| `module` | varchar(20) | NO | Owning module code |
| `entity_type` | varchar(60) | NO | e.g. `ledger`, `voucher`, `stock_item` |
| `entity_id` | text | NO | Surrogate key of affected row |
| `operation` | varchar(10) | NO | `CREATE`, `ALTER`, `CANCEL` |
| `field_delta_json` | jsonb / TEXT | NO | Field-level JSON delta: `{field: {old, new}}` |
| `actor_user_id` | bigint | NO | FK → `sec_user(user_id)` |
| `occurred_at` | timestamptz / TEXT | NO | |
| `transaction_hash` | char(64) | YES | SHA-256 of previous row hash + this payload (tamper-evidence chain) |
| `is_reverted` | boolean | NO | DEFAULT false |

Constraints: append-only — no application path performs `UPDATE`/`DELETE` on this table; `occurred_at` not null; `transaction_hash` computed before commit. Tamper detection: hash chain validated at restore and integrity check (`REQ-DMG-004`, `DI-AUDIT-002`).

### 4.5 `plt_outbox` — outbox / domain events

| Column | Type | Null | Key |
|---|---|---|---|
| `outbox_id` | bigint | NO | PK |
| `event_id` | char(26) | NO | UQ — consumer idempotency key |
| `command_id` | char(26) | NO | |
| `company_id` | bigint | NO | FK → `plt_company` |
| `event_type` | varchar(80) | NO | e.g. `VoucherPosted`, `MasterChanged`, `AuditRecorded` |
## 5. M02 `SEC` — Security, Access & Encryption

### 5.1 `sec_user`

| Column | Type | Null | Key |
|---|---|---|---|
| `user_id` | bigint | NO | PK |
| `username` | varchar(100) | NO | UQ |
| `password_hash` | varchar(255) | YES | Null for OIDC-only users |
| `is_active` | boolean | NO | DEFAULT true |
| `failed_login_count` | int | NO | DEFAULT 0 |
| `locked_until` | timestamptz / TEXT | YES | |
| `password_changed_at` | timestamptz / TEXT | YES | |
| `created_at` | timestamptz / TEXT | NO | |

### 5.2 `sec_role`

| Column | Type | Null | Key |
|---|---|---|---|
| `role_id` | bigint | NO | PK |
| `role_name` | varchar(60) | NO | UQ |
| `description` | varchar(200) | YES | |

### 5.3 `sec_permission` — command-level policy (one row per command)

| Column | Type | Null | Key |
|---|---|---|---|
| `permission_id` | bigint | NO | PK |
| `command_name` | varchar(120) | NO | UQ |
| `module` | varchar(20) | NO | |
| `requires_company_scope` | boolean | NO | DEFAULT true |
| `description` | varchar(200) | YES | |

### 5.4 `sec_user_role`, `sec_role_permission` — many-to-many assignments

Standard junction tables with `(user_id, role_id)` and `(role_id, permission_id)` PKs, both `company_id`-scoped where applicable.

### 5.5 `sec_vault_key_ref` — key custody reference

| Column | Type | Null | Key |
|---|---|---|---|
## 6. M03 `ACC` — Accounting Masters & Voucher Engine

### 6.1 `acc_group` — chart of accounts groups

| Column | Type | Null | Key |
|---|---|---|---|
| `group_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `parent_group_id` | bigint | YES | FK → `acc_group(group_id)` (self) |
| `group_name` | varchar(100) | NO | |
| `nature` | varchar(20) | NO | `Asset`, `Liability`, `Income`, `Expense` |
| `is_user_defined` | boolean | NO | DEFAULT false |
| `is_deletable` | boolean | NO | DEFAULT true |

Indexes: `IX (company_id, parent_group_id)`, `IX (company_id, nature)`. Hierarchical and orthogonal grouping (`REQ-ACC-001`); custom group inherits parent nature.

### 6.2 `acc_ledger`

| Column | Type | Null | Key |
|---|---|---|---|
| `ledger_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `group_id` | bigint | NO | FK → `acc_group` |
| `ledger_name` | varchar(150) | NO | |
| `opening_balance` | numeric(19,4) | NO | DEFAULT 0 |
| `opening_balance_dr_cr` | char(2) | NO | DEFAULT `Dr` |
| `is_bill_wise` | boolean | NO | DEFAULT false |
| `is_cost_centre` | boolean | NO | DEFAULT false |
| `is_bank` | boolean | NO | DEFAULT false |
| `tax_registration_id` | bigint | YES | FK → `tax_tax_registration` |
| `is_active` | boolean | NO | DEFAULT true |
| `created_at` | timestamptz / TEXT | NO | |

Indexes: `IX (company_id, group_id)`, `IX (company_id, is_bank)`, `IX (company_id, tax_registration_id)`.

### 6.3 `acc_voucher`

| Column | Type | Null | Key |
|---|---|---|---|
| `voucher_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `voucher_type` | varchar(30) | NO | `Receipt`, `Payment`, `Contra`, `Journal`, `Sales`, `Purchase`, `DebitNote`, `CreditNote`, `StockJournal`, `ManufacturingJournal`, `Memo`, `Optional` |
| `voucher_number` | varchar(40) | NO | Allocated per company/type/period (`REQ-ACC-011`-style numbering) |
| `voucher_date` | date | NO | Effective date; drives tax/period (`REQ-TAX` effective-dating) |
| `period_id` | bigint | NO | FK → `plt_company_period` |
| `reference_no` | varchar(100) | YES | External reference (bill, invoice, challan) |
| `narration` | text | YES | |
| `is_cancelled` | boolean | NO | DEFAULT false |
| `is_optional` | boolean | NO | DEFAULT false (`REQ-ACC-009`) |
| `is_memorandum` | boolean | NO | DEFAULT false (`REQ-ACC-008`) |
| `is_posted` | boolean | NO | DEFAULT false |
| `posted_at` | timestamptz / TEXT | YES | |
| `total_debit` | numeric(19,4) | NO | DEFAULT 0 |
| `total_credit` | numeric(19,4) | NO | DEFAULT 0 |
| `command_id` | char(26) | NO | Idempotency key |
| `created_by` | bigint | NO | FK → `sec_user` |
| `created_at` | timestamptz / TEXT | NO | |

Constraints: `total_debit = total_credit` enforced at commit (`NFR-INT-01`, `REQ-ACC-003`); `voucher_date` must fall in an unlocked period (`REQ-PLT-002`). Indexes: `IX (company_id, voucher_date)`, `IX (company_id, voucher_type, voucher_number) UQ`, `IX (company_id, period_id)`.

### 6.4 `acc_voucher_line`

| Column | Type | Null | Key |
|---|---|---|---|
| `line_id` | bigint | NO | PK |
| `voucher_id` | bigint | NO | FK → `acc_voucher(voucher_id)` |
| `company_id` | bigint | NO | FK → `plt_company` (denormalised for isolation/indexing) |
| `ledger_id` | bigint | NO | FK → `acc_ledger` |
| `line_no` | int | NO | Sequence within voucher |
| `amount` | numeric(19,4) | NO | Signed amount (`REQ-ACC-003`) |
| `is_deemed_positive` | boolean | NO | DEFAULT false — deemed-positive flag |
| `effective_debit` | numeric(19,4) | NO | DEFAULT 0 — resolved debit |
| `effective_credit` | numeric(19,4) | NO | DEFAULT 0 — resolved credit |
| `cost_centre_id` | bigint | YES | FK → `acc_cost_centre` |
| `bill_allocation_id` | bigint | YES | FK → `acc_bill_allocation` |
| `narration` | varchar(500) | YES | |

Constraints: `effective_debit`/`effective_credit` consistent with `amount` + `is_deemed_positive` sign convention; Σ lines per voucher balanced (`REQ-ACC-003`). Indexes: `IX (company_id, voucher_id)`, `IX (company_id, ledger_id)`.

### 6.5 `acc_bill_allocation` — bill-wise settlement

| Column | Type | Null | Key |
|---|---|---|---|
| `allocation_id` | bigint | NO | PK |
## 7. M04 `INV` — Inventory & Valuation

### 7.1 `inv_stock_group`, `inv_unit`, `inv_godown`

`inv_stock_group`: `stock_group_id`, `company_id`, `parent_id`, `name`, `nature`. Hierarchical + orthogonal with `inv_stock_category`.

`inv_unit`: `unit_id`, `company_id`, `unit_name`, `decimal_places`, `is_compound`, `base_unit_id`, `conversion_factor numeric(19,4)`. Alternate units per item (`REQ-INV-002`: 1 Box = 24 Pcs).

`inv_godown`: `godown_id`, `company_id`, `godown_name`, `is_third_party`, `is_active`. Third-party stock excluded from owned value but visible in location reports (`REQ-INV-003`).

### 7.2 `inv_stock_item`

| Column | Type | Null | Key |
|---|---|---|---|
| `stock_item_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `stock_group_id` | bigint | NO | FK → `inv_stock_group` |
| `stock_category_id` | bigint | NO | FK → `inv_stock_category` |
| `item_name` | varchar(150) | NO | |
| `base_unit_id` | bigint | NO | FK → `inv_unit` |
| `alternate_unit_id` | bigint | YES | FK → `inv_unit` |
| `alternate_conversion` | numeric(19,4) | YES | |
| `hsn_sac` | varchar(20) | YES | Feeds `tax_hsn_code` |
| `is_batch_tracked` | boolean | NO | DEFAULT false |
| `is_expiry_tracked` | boolean | NO | DEFAULT false |
| `reorder_level` | numeric(19,4) | YES | |
| `is_active` | boolean | NO | DEFAULT true |
| `created_at` | timestamptz / TEXT | NO | |

Indexes: `IX (company_id, stock_group_id)`, `IX (company_id, hsn_sac)`.

### 7.3 `inv_batch`

| Column | Type | Null | Key |
|---|---|---|---|
| `batch_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `stock_item_id` | bigint | NO | FK → `inv_stock_item` |
| `batch_name` | varchar(100) | NO | |
| `mfg_date` | date | YES | |
| `expiry_date` | date | YES | Check: `expiry_date >= mfg_date` when both present (`REQ-INV-004`) |
| `is_active` | boolean | NO | DEFAULT true |

Indexes: `IX (company_id, stock_item_id)`, `IX (company_id, expiry_date)`.

### 7.4 `inv_stock_ledger` — quantity/value movements

| Column | Type | Null | Key |
|---|---|---|---|
| `ledger_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `stock_item_id` | bigint | NO | FK → `inv_stock_item` |
| `godown_id` | bigint | NO | FK → `inv_godown` |
| `batch_id` | bigint | YES | FK → `inv_batch` |
| `movement_date` | date | NO | |
| `movement_type` | varchar(30) | NO | `Receipt`, `Issue`, `Transfer`, `StockJournal`, `ManufacturingIn`, `ManufacturingOut`, `Opening` |
| `reference_voucher_id` | bigint | NO | FK → `acc_voucher` |
| `reference_line_id` | bigint | NO | FK → `acc_voucher_line` |
| `qty_change` | numeric(19,4) | NO | Signed: positive = in, negative = out |
| `rate` | numeric(19,4) | NO | Valuation rate at movement |
| `value_change` | numeric(19,4) | NO | `qty_change × rate` |
| `running_qty` | numeric(19,4) | NO | Post-movement on-hand |
| `running_value` | numeric(19,4) | NO | Post-movement stock value |
| `valuation_method_id` | bigint | NO | Method effective at this movement (`REQ-INV-009`, `REQ-INV-016`) |

Constraints: quantity/value conserved across every movement (`REQ-INV` invariant); `running_qty`/`running_value` recomputed deterministically per method. Partitioning candidate by `company_id` + fiscal year (AD-12 scaling lever, enabled at ~10 M lines). Indexes: `IX (company_id, stock_item_id, movement_date)`, `IX (company_id, godown_id)`, `IX (company_id, batch_id)`.

### 7.5 `inv_valuation_layer` — per-method valuation state

| Column | Type | Null | Key |
## 8. M05 `MFG` — Manufacturing & Job Work

### 8.1 `mfg_bom`

| Column | Type | Null | Key |
|---|---|---|---|
| `bom_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `stock_item_id` | bigint | NO | FK → `inv_stock_item` (finished item) |
| `bom_revision` | varchar(20) | NO | |
| `effective_from` | date | NO | |
| `effective_to` | date | YES | |
| `is_active` | boolean | NO | DEFAULT true |
| `scrap_percent` | numeric(9,6) | NO | DEFAULT 0 |

### 8.2 `mfg_bom_component`

| Column | Type | Null | Key |
|---|---|---|---|
| `bom_component_id` | bigint | NO | PK |
| `bom_id` | bigint | NO | FK → `mfg_bom` |
| `component_stock_item_id` | bigint | NO | FK → `inv_stock_item` |
| `qty_per_unit` | numeric(19,4) | NO | In the item's own unit |
| `component_unit_id` | bigint | NO | FK → `inv_unit` |
| `is_by_product` | boolean | NO | DEFAULT false |

### 8.3 `mfg_manufacturing_order`

| Column | Type | Null | Key |
|---|---|---|---|
| `manufacturing_order_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `mo_number` | varchar(40) | NO | |
| `bom_id` | bigint | NO | FK → `mfg_bom` |
| `stock_item_id` | bigint | NO | FK → `inv_stock_item` |
| `planned_qty` | numeric(19,4) | NO | |
| `produced_qty` | numeric(19,4) | NO | DEFAULT 0 |
| `scrap_qty` | numeric(19,4) | NO | DEFAULT 0 |
## 9. M06 `ORD` — Order Processing

### 9.1 `ord_order`

| Column | Type | Null | Key |
|---|---|---|---|
| `order_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `order_number` | varchar(40) | NO | |
| `order_type` | varchar(20) | NO | `SalesOrder`, `PurchaseOrder` |
| `ledger_id` | bigint | NO | FK → `acc_ledger` (party) |
| `order_date` | date | NO | |
| `required_by` | date | YES | |
| `status` | varchar(20) | NO | `Open`, `PartiallyDelivered`, `Delivered`, `Closed`, `PreClosed` |
| `ordered_qty_total` | numeric(19,4) | NO | DEFAULT 0 |
| `delivered_qty_total` | numeric(19,4) | NO | DEFAULT 0 |
| `outstanding_qty_total` | numeric(19,4) | NO | DEFAULT 0 |

Invariant: `ordered = delivered + outstanding + closed` (`REQ-ORD` module invariant). Indexes: `IX (company_id, ledger_id, status)`.

### 9.2 `ord_order_line`

| Column | Type | Null | Key |
|---|---|---|---|
| `order_line_id` | bigint | NO | PK |
| `order_id` | bigint | NO | FK → `ord_order` |
| `company_id` | bigint | NO | FK → `plt_company` |
| `stock_item_id` | bigint | NO | FK → `inv_stock_item` |
| `ordered_qty` | numeric(19,4) | NO | |
| `delivered_qty` | numeric(19,4) | NO | DEFAULT 0 |
| `outstanding_qty` | numeric(19,4) | NO | DEFAULT 0 |
| `rate` | numeric(19,4) | NO | |
| `is_closed` | boolean | NO | DEFAULT false |
## 10. M07 `TAX` — Statutory Tax Engine (effective-dated)

Tax is a pure function of (voucher date, place of supply, registration state, item classification) that never mutates on its own (`REQ-TAX` module invariant). All rate/section/threshold data is effective-dated and cited to primary sources (`NFR-LEG-01`, `REQ-TAX-019`).

### 10.1 `tax_registration`

| Column | Type | Null | Key |
|---|---|---|---|
| `tax_registration_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `registration_type` | varchar(30) | NO | `GSTRegular`, `GSTComposition`, `TDS`, `TCS`, `Pan` |
| `gstin` | varchar(15) | YES | |
| `state_code` | char(2) | NO | Place-of-supply determination |
| `effective_from` | date | NO | |
| `effective_to` | date | YES | |
| `is_active` | boolean | NO | DEFAULT true |

Indexes: `IX (company_id, registration_type, effective_from)`.

### 10.2 `tax_rate` — effective-dated rates (GST/TDS/TCS)

| Column | Type | Null | Key |
|---|---|---|---|
| `tax_rate_id` | bigint | NO | PK |
| `tax_type` | varchar(20) | NO | `CGST`, `SGST`, `IGST`, `UTGST`, `CESS`, `TDS_192`, `TDS_194C`, `TDS_194J`, `TDS_194Q`, `TCS_206C1`, `TCS_206C1F` |
| `section` | varchar(30) | YES | Income-tax Act section (1961 or 2025 mapping) |
| `hsn_sac` | varchar(20) | YES | |
| `place_of_supply_rule` | varchar(40) | NO | `IntraState`, `InterState` |
| `rate_percent` | numeric(9,6) | NO | |
| `threshold_applicable` | numeric(19,4) | YES | Threshold above which tax applies |
| `effective_from` | date | NO | |
| `effective_to` | date | YES | |
| `is_omitted` | boolean | NO | DEFAULT false | e.g. 206C(1H) omitted FY 2025-26+ (`REQ-TAX-019`) |
| `primary_source_citation` | varchar(200) | YES | Act/Rule/notification (`NFR-LEG-01`) |

Indexes: `IX (tax_type, effective_from)`, `IX (hsn_sac, place_of_supply_rule, effective_from)`. Dual mapping 1961→2025 Act resolved by transaction date (`NFR-CMP-02`).

### 10.3 `tax_hsn_code`

`hsn_code_id`, `hsn_sac`, `description`, `chapter`, `default_rate`, `effective_from`, `effective_to`, `is_active`.

### 10.4 `tax_determination` — computed tax per voucher line (auditable result)

| Column | Type | Null | Key |
|---|---|---|---|
| `determination_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `voucher_id` | bigint | NO | FK → `acc_voucher` |
| `line_id` | bigint | NO | FK → `acc_voucher_line` |
| `tax_type` | varchar(20) | NO | |
| `section_applied` | varchar(30) | NO | |
| `taxable_amount` | numeric(19,4) | NO | |
| `rate_percent` | numeric(9,6) | NO | |
| `tax_amount` | numeric(19,4) | NO | Rounded per rounding policy (`AD-14`) |
| `place_of_supply` | varchar(20) | NO | |
| `ims_state` | varchar(20) | YES | `Accepted`/`Rejected`/`Pending` (GST IMS, `REQ-TAX` ITC eligibility) |
| `effective_date_used` | date | NO | Rate version effective at voucher date |
| `computed_at` | timestamptz / TEXT | NO | |

Indexes: `IX (company_id, voucher_id)`, `IX (company_id, tax_type)`. Never mutates after voucher post; rate changes do not alter posted vouchers (`NFR-CMP-02`).

### 10.5 `tax_return_period`

## 11. M08 `BNK` — Banking & Reconciliation

### 11.1 `bnk_bank_account`

| Column | Type | Null | Key |
|---|---|---|---|
| `bank_account_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `bank_name` | varchar(100) | NO | |
| `account_number` | varchar(50) | NO | Encrypted at rest (`AD-09` column encryption) |
| `ifsc` | varchar(11) | YES | Encrypted |
| `account_type` | varchar(20) | NO | |
| `opening_balance` | numeric(19,4) | NO | DEFAULT 0 |
| `is_active` | boolean | NO | DEFAULT true |

### 11.2 `bnk_cheque_book`, `bnk_cheque`

`bnk_cheque_book`: cheque book master, leaf ranges. `bnk_cheque`: `cheque_id`, `bank_account_id`, `cheque_no`, `status` (`Issued`, `Presented`, `Cleared`, `Stopped`, `PostDated`), `amount`, `party_ledger_id`, `issue_date`, `presented_date`, `cleared_date`, `reference_voucher_id`. Post-dated cheques have no ledger impact until date (`REQ-BNK-008`, `VAL-06`).

### 11.3 `bnk_brs_statement` — Bank Reconciliation Statement

| Column | Type | Null | Key |
|---|---|---|---|
| `brs_statement_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `bank_account_id` | bigint | NO | FK → `bnk_bank_account` |
| `statement_date` | date | NO | |
| `book_balance` | numeric(19,4) | NO | |
| `bank_balance` | numeric(19,4) | NO | |
| `difference` | numeric(19,4) | NO | |
| `is_reconciled` | boolean | NO | DEFAULT false |
| `reconciled_at` | timestamptz / TEXT | YES | |
| `state_snapshot_json` | jsonb / TEXT | YES | Persisted BRS state (`REQ-BNK-010`, `VAL-03`) |
## 12. M09 `PAY` — Payroll & HR

### 12.1 `pay_employee`, `pay_employee_group`

`pay_employee`: `employee_id`, `company_id`, `employee_code`, `name`, `group_id`, `date_of_joining`, `date_of_exit`, `is_active`, wage ceiling, bank details (encrypted). `pay_employee_group`: group master.

### 12.2 `pay_pay_head`

`pay_head_id`, `company_id`, `pay_head_name`, `type` (`Earning`, `Deduction`), `calculation_basis`, `is_statutory`, `statutory_section` (EPF/ESI/PT/TDS), `applies_from`, `applies_to`.

### 12.3 `pay_salary_structure`

| Column | Type | Null | Key |
|---|---|---|---|
| `salary_structure_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `employee_id` | bigint | NO | FK → `pay_employee` |
| `effective_from` | date | NO | |
| `effective_to` | date | YES | |
| `gross` | numeric(19,4) | NO | |
| `components_json` | jsonb / TEXT | NO | Pay-head-wise breakdown |

Payroll enablement gating (`CF`/`BL`): `REQ-PAY-001`/`002`; structure assignment is `DC`/`GAP-W6-01`; no downstream design until `VAL-09`/`VAL-10` close (`G3`).

### 12.4 `pay_attendance`

`attendance_id`, `company_id`, `employee_id`, `attendance_date`, `attendance_type` (`Present`, `Absent`, `Leave`, `Overtime`), `production_type`, `units`, `is_regularised`.

### 12.5 `pay_payroll_run`

| Column | Type | Null | Key |
|---|---|---|---|
| `payroll_run_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
## 13. M10 `RPT` — Reporting & Drill-Down (read models)

Owns definitions and projections only; no module reads another module's tables (`02-SYSARCH` §2.3 rule 3).

### 13.1 `rpt_report_definition`

| Column | Type | Null | Key |
|---|---|---|---|
| `report_definition_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `report_code` | varchar(60) | NO | `BalanceSheet`, `ProfitLoss`, `TrialBalance`, `StockSummary`, `DayBook`, `GSTR1`, `GSTR3B`, … |
| `report_name` | varchar(120) | NO | |
| `consistency_class` | varchar(20) | NO | `Strict` or `Projected` (`AD-13`) |
| `definition_json` | jsonb / TEXT | NO | Drill hierarchy, filters, columns |
| `is_active` | boolean | NO | DEFAULT true |

### 13.2 `rpt_drill_path`

`drill_path_id`, `report_definition_id`, `parent_node`, `child_node`, `hierarchy_level`, `aggregation_rule` (`parent = Σ children`, `REQ-RPT-001`, `VAL-16`/`G4`).

### 13.3 `rpt_saved_view` — projected read models

| Column | Type | Null | Key |
|---|---|---|---|
| `saved_view_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `view_code` | varchar(60) | NO | `DayBook`, `Dashboard`, `Ageing`, `MovementAnalysis`, … |
| `as_of` | timestamptz / TEXT | NO | Refresh timestamp |
| `payload_json` | jsonb / TEXT | NO | Projection payload |
| `refreshed_by_event_id` | char(26) | YES | FK-ish → `plt_outbox.event_id` |

Projected reports always show `as_of`; strict reports read live module tables in a snapshot transaction. Drill-down reaches the voucher (`REQ-RPT-001`).

---

## 14. M12 `DMG` — Data Management & Diagnostics

### 14.1 `dmg_schema_version`

| Column | Type | Null | Key |
|---|---|---|---|
| `version_id` | bigint | NO | PK |
| `version` | varchar(40) | NO | UQ (e.g. `2026.11.29.001`) |
| `applied_at` | timestamptz / TEXT | NO | |
| `applied_by` | varchar(100) | NO | |
| `checksum` | char(64) | NO | Migration script checksum |

Drives `NFR-DAT-04`/`05` versioning and tested restore path.

### 14.2 `dmg_backup_manifest`

| Column | Type | Null | Key |
|---|---|---|---|
| `manifest_id` | bigint | NO | PK |
| `backup_id` | varchar(60) | NO | UQ |
| `company_id` | bigint | YES | FK → `plt_company` (NULL = full installation) |
| `schema_version` | varchar(40) | NO | FK → `dmg_schema_version` |
| `artifact_path` | varchar(500) | NO | |
| `sha256_checksum` | char(64) | NO | Verified on restore (`NFR-DAT-03`) |
| `backup_type` | varchar(20) | NO | `Full`, `Company`, `Logical` |
| `taken_at` | timestamptz / TEXT | NO | |
## 15. M13 `DOC` — Documents, Printing & Dispatch

### 15.1 `doc_print_template`

`template_id`, `company_id`, `template_name`, `voucher_type`, `layout_json`, `logo_ref`, `theme_json`, `is_default_per_type`, `is_active`. Each feature independently switchable (`REQ-DOC-001`); default template per voucher type applies on first print.

### 15.2 `doc_document_job`

`document_job_id`, `company_id`, `template_id`, `source_document_type`, `source_document_id`, `output_format`, `output_path`, `status`, `created_at`.

### 15.3 `doc_dispatch_log`

`dispatch_log_id`, `company_id`, `document_job_id`, `channel` (`Email`, `WhatsApp`), `provider_message_id`, `dispatched_at`, `oauth_token_ref` (no password stored, `REQ-DOC-003`).
## 17. Isolation, Indexing and Integrity Enforcement

### 17.1 Company isolation
- Every company-scoped table: `company_id NOT NULL`.
- Composite indexes lead with `company_id` (`sec_user`, `acc_*`, `inv_*`, `tax_*`, `bnk_*`, `pay_*`, `ord_*`, `dmg_*`, `doc_*`).
- EF Core global query filter on every company-scoped entity; a query without an ambient company scope throws in all environments (`02-SYSARCH` §6.3).
- Optional PostgreSQL RLS policies as defence-in-depth; default enforcement remains application-side so SQLite and PostgreSQL behave identically (`NFR-DAT-01`).
- Build/architecture test: isolation suite seeds two companies and asserts zero cross-reads on every read path.

### 17.2 Financial precision
- Money/quantity `numeric(19,4)` (PostgreSQL) / `decimal(19,4)` stored as TEXT via value converter, no `REAL`; rates `decimal(9,6)` stored as TEXT via value converter; FX `decimal(19,8)` stored as TEXT via value converter; no `double` (`AD-14`, `A-07`).
- Rounding `MidpointRounding.ToEven` at line level, then sum; one policy, one place, tested.
- `Σ debits ≡ Σ credits` enforced at the atomic commit boundary per company and per period (`NFR-INT-01`, `REQ-ACC-003`); application invariant plus commit-time check.
- No orphan state after injected failure at any pipeline stage (`NFR-INT-03`).

### 17.3 Audit and immutability
- `plt_audit_event` written in the same transaction as the change (`NFR-INT-05`, `REQ-PLT-013`); forced audit-write failure rolls back the posting.
## 18. Synchronisation Metadata and Conflict Prevention

- `plt_outbox` + `dmg_sync_cursor` track command-level synchronisation cursors per company/site.
- Offline mode (SQLite) queues commands; on reconnect they upload atomically to PostgreSQL (`SYNC-001`, `REQ-PLT`, `NFR-DAT-01`).
- Same voucher edited offline and on server → conflict detected by command_id/version sequencing; conflict policy applied (`ManualReview`); conflicting edit surfaced, not silently overwritten (`SYNC-002`, `REQ-DMG-005`, `DC`).
- Sync interruption mid-batch resumes cleanly; no partial state (`SYNC-003`, `NFR-INT-03`).
- Client clock skew handled: effective-dated tax rates apply by transaction date, not sync date (`SYNC-004`, `REQ-TAX` effective-dating).
- Single-writer-per-company (`AD-07`): divergent concurrent writes to the same company are rejected, not merged.
## 19. Migration, Backup and Recovery Design

### 19.1 Schema versioning
- `dmg_schema_version` records every applied migration with checksum (`NFR-DAT-04`).
- Migrations forward-only; every migration has a tested restore path (`NFR-DAT-05`).
- Installer provisions database, applies migrations, seeds installation key; upgrade = backup → migrate → health check → roll forward or restore (`02-SYSARCH` §12.3). A failed migration leaves the previous version runnable against the restored backup.

### 19.2 Backup
- Consistent logical snapshot taken online at a transactionally consistent point (consistent `command_id` recorded in manifest) without stopping the service (`AD-10`, `NFR-DAT-05`).
- Manifest carries SHA-256 checksum of the artifact; restore refuses a corrupted artifact and never partially replaces data (`NFR-DAT-03`, `DMG-001`/`002`).
- Backup encrypted with company DEK; manifest carries key identifier, never the key (`AD-09`).
- Logical, company-scoped: restoring one company does not require restoring the installation (`AD-04` justification).
- Partial restore (single company) preserves referential integrity (`REQ-DMG-003`, `RSR`/P4).
- Corruption at startup: refuse to open company, offer restore or integrity repair; never auto-truncate (`02-SYSARCH` §12).

### 19.3 Recovery validation
- Backup → restore → checksum equality per supported schema version, run in CI from increment 4.1 onward (`NFR-DAT-05`).
## 20. Unresolved Decisions (Do Not Block Unrelated Design)

| Decision | Status | Blocked design | Non-blocked design |
|---|---|---|---|
| `D-07` encryption / key custody / rotation policy (`NFR-SEC-01`, `DC`) | Pending architectural review | Exact KEK derivation, rotation cadence, escrow schema columns | All other tables; `sec_vault_key_ref` supports both policies |
| `VAL-17` legal review of 206C(1H) omission + 1961→2025 Act mapping (`REQ-TAX-019`, `G5`) | Pending | Final `tax_rate.section` values and omission flags for FY 2026-27+ | `tax_rate` structure including `is_omitted` and `effective_from/to` |
| `VAL-15` independent valuation fixtures (`REQ-INV-009`, `G4`) | Pending | Expected values per method in test fixtures | `inv_valuation_layer`, `inv_stock_ledger` structure |
| `VAL-16` drill contract spec (`REQ-RPT-001`, `G4`) | Pending | `rpt_drill_path` aggregation rules detail | `rpt_report_definition`, `rpt_saved_view` structure |
| Dedicated-database escape hatch adoption (`AD-04` option c) | Optional variant | `plt_company_routing` population logic | Shared-schema default with `company_id` |
| PostgreSQL RLS enablement | Defence-in-depth option | RLS DDL | Application-side global query filter (default) |

## 21. REQ → Table Traceability (Selected)

| REQ | Tables primarily involved |
|---|---|
| `REQ-PLT-001` | `plt_company`, all `*_*` tables via `company_id` |
| `REQ-PLT-002` | `plt_company_period` |
| `REQ-PLT-012`/`013` | `plt_company`, `plt_audit_event`, `plt_feature_config` |
| `REQ-ACC-001`…`003` | `acc_group`, `acc_ledger`, `acc_voucher`, `acc_voucher_line` |
| `REQ-ACC-008`/`009` | `acc_voucher` (`is_memorandum`, `is_optional`) |
| `REQ-INV-001`…`004` | `inv_stock_group`, `inv_unit`, `inv_godown`, `inv_batch` |
| `REQ-INV-009`/`016` | `inv_stock_ledger`, `inv_valuation_layer` |
| `REQ-MFG-001`…`006` | `mfg_bom`, `mfg_bom_component`, `mfg_manufacturing_order` |
| `REQ-ORD` | `ord_order`, `ord_order_line`, `ord_note` |
| `REQ-TAX-001`…`021` | `tax_registration`, `tax_rate`, `tax_hsn_code`, `tax_determination`, `tax_return_period`, `tax_ims_action` |
| `REQ-TAX-019` | `tax_rate` (`section`, `is_omitted`, `primary_source_citation`) |
| `REQ-PAY-001`…`025` | `pay_employee`, `pay_pay_head`, `pay_salary_structure`, `pay_attendance`, `pay_payroll_run`, `pay_payslip` |
| `REQ-BNK-003`…`014` | `bnk_bank_account`, `bnk_cheque`, `bnk_brs_statement`, `bnk_brs_matched_item`, `bnk_import_batch` |
| `REQ-DMG-001`…`005` | `dmg_schema_version`, `dmg_backup_manifest`, `dmg_integrity_report`, `dmg_sync_cursor` |
| `REQ-IOX-001`…`009` | `bnk_import_batch`, `sec_api_key`, `v_*` views |
| `REQ-PLT-015` extensions | Custom fields handled by extension model, not core schema (P4/RSR) |

---

*End of `FINVIA-PHASE3-DATABASE-DESIGN-v1.0`. Design specification only — no schema, migration, or application code is produced by this document.*
None of these block the core schema; each is isolated to a well-bounded table or policy column.

---
- Integrity report lists affected objects after repair (`REQ-DMG-004`); repair refuses to silently rewrite history (audit-trail breach).
- Split company (`REQ-DMG-003`, `RSR`): post-split balances chain to pre-split closing; no orphan references.

---

---
- Append-only: no application `UPDATE`/`DELETE` on `plt_audit_event`; direct-DML tamper detected via hash-chain validation at restore/integrity check (`DI-AUDIT-001`/`002`).
- Audit-trail/edit-log applicability per company exposed on company alteration (`REQ-PLT-012`).

---

---

## 16. Edge Surfaces (M11 IOX, X02 API, X03 MOB)

- `M11 IOX`: owns no tables — adapters and mappings only (`REQ-IOX` import idempotent per envelope ID). Import batches live in `bnk_import_batch`; XML envelopes parsed → validated → mapped to the same commands → `CREATED`/`ALTERED`/`LINEERROR`; `ISDEEMEDPOSITIVE` converted to Finvia's signed representation once at the mapping boundary.
- `X02 API`: token/key metadata — `sec_api_key` (`api_key_id`, `company_id`, `key_prefix`, `key_hash`, `scopes`, `revoked_at`, `last_used_at`), `sec_refresh_token` (`user_id`, `token_hash`, `expires_at`, `revoked`), `sec_session` (`session_id`, `user_id`, `company_id`, `created_at`, `last_activity`, `locked`). Tokens carry `user_id`, `company_ids`, `roles`, `session_id`; no business data. Read-only SQL endpoint exposes only `v_*` views with a `SELECT`-only database role (`NFR-IOP-02`).
- `X03 MOB`: device-local cache only — no computation; reads projections and issues commands (`REQ-MOB`); no persistent schema owned.

---
| `consistent_at_transaction` | char(26) | YES | Command_id at snapshot point |
| `is_verified` | boolean | NO | DEFAULT false |

### 14.3 `dmg_integrity_report`

`integrity_report_id`, `company_id`, `check_type` (`DoubleEntry`, `Referential`, `AuditChain`, `ValuationConservation`), `checked_at`, `result_json`, `affected_object_count`, `repaired` (`REQ-DMG-004`, `DI-AUDIT-002`).

### 14.4 `dmg_sync_cursor` — synchronisation metadata (`REQ-DMG-005`, `REQ-PLT` offline sync)

| Column | Type | Null | Key |
|---|---|---|---|
| `sync_cursor_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `site_id` | varchar(60) | NO | Offline site identifier |
| `last_synced_command_id` | char(26) | YES | |
| `last_synced_at` | timestamptz / TEXT | YES | |
| `conflict_policy` | varchar(30) | NO | `ManualReview` |

Single-writer-per-company model (`AD-07`): divergent concurrent writes to the same company are rejected, not merged. Conflict detection via command_id sequencing; conflicting edit surfaced, not silently overwritten (`REQ-DMG-005`, `DC`).

---
| `run_month` | date | NO | First of month |
| `status` | varchar(20) | NO | `Draft`, `Posted`, `Locked` |
| `total_gross` | numeric(19,4) | NO | DEFAULT 0 |
| `total_deductions` | numeric(19,4) | NO | DEFAULT 0 |
| `total_net` | numeric(19,4) | NO | DEFAULT 0 |
| `posted_at` | timestamptz / TEXT | YES | |
| `reference_voucher_id` | bigint | YES | FK → `acc_voucher` |

A payroll run is reproducible from its inputs; no retroactive mutation of a posted run (module invariant). Statutory computation (`EPF 12%`, `ESI 0.75%`, `PT` slabs, `TDS u/s 192`) and Forms 24Q/27EQ are `BL` — fixtures assert Finvia spec against hand-computed amounts; parity withheld until `VAL-09`/`VAL-10` (`G3`).

### 12.6 `pay_payslip`

`payslip_id`, `company_id`, `payroll_run_id`, `employee_id`, `run_month`, `gross`, `deductions`, `net_pay`, `generated_at`.

---

Reconciliation never alters a GL balance; it only classifies timing differences (module invariant). Persistence across save/exit/restart is `BL`/`VAL-03`–`VAL-06` dependent; modelled as separate aggregate that never writes the ledger directly.

### 11.4 `bnk_brs_matched_item`

`brs_matched_item_id`, `brs_statement_id`, `bank_transaction_ref`, `voucher_id`, `matched_amount`, `matched_at`, `match_type` (`Auto`, `Manual`).

### 11.5 `bnk_import_batch` — statement import

`import_batch_id`, `company_id`, `bank_account_id`, `file_name`, `imported_at`, `status`, `row_count`, `matched_count`. Idempotent per batch ID (`REQ-IOX-004`).

---
| Column | Type | Null | Key |
|---|---|---|---|
| `return_period_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `return_type` | varchar(20) | NO | `GSTR1`, `GSTR3B`, `Form26Q`, `Form27EQ` |
| `period_start` | date | NO | |
| `period_end` | date | NO | |
| `filing_status` | varchar(20) | NO | `NotStarted`, `Prepared`, `Filed` |
| `payload_json` | jsonb / TEXT | YES | Return data set |
| `filed_at` | timestamptz / TEXT | YES | |

Return-level claims depend on `VAL-02` / `G2` (`REQ-TAX-010`…`015`); computation tier proceeds as `VE`.

### 10.6 `tax_ims_action` — GST Invoice Management System state

`ims_action_id`, `company_id`, `invoice_reference`, `supplier_gstin`, `action_state` (`Accepted`/`Rejected`/`Pending`), `action_date`, `source_document_id`. Recipient ITC eligibility depends on IMS state (`REQ-TAX` IMS).

---

### 9.3 `ord_note` — delivery/receipt notes, rejections

`note_id`, `company_id`, `note_type` (`DeliveryNote`, `ReceiptNote`, `RejectionOut`, `RejectionIn`), `reference_order_id`, `reference_voucher_id`, `note_date`, `status`.

### 9.4 `ord_order_status` — status history

`order_status_id`, `order_id`, `status`, `changed_at`, `changed_by`.

---
| `status` | varchar(20) | NO | `Planned`, `InProcess`, `Completed`, `Closed` |
| `reference_voucher_id` | bigint | NO | FK → `acc_voucher` (manufacturing journal) |

Invariant: `consumed = produced + scrap + by-product` per BOM revision, in each item's own unit and in value (`REQ-MFG-001`…`005`, `REQ-MFG-006` unit-aware reconciliation). Indexes: `IX (company_id, stock_item_id, status)`.

### 8.4 `mfg_job_work_order` — job work out/in, component tracking

`job_work_order_id`, `company_id`, `job_work_number`, `component_stock_item_id`, `qty_sent`, `qty_returned`, `scrap_qty`, `godown_id` (third-party job worker), `status`, dates.

---
|---|---|---|---|
| `layer_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `stock_item_id` | bigint | NO | FK → `inv_stock_item` |
| `batch_id` | bigint | YES | FK → `inv_batch` |
| `method` | varchar(30) | NO | `Average Cost`, `FIFO`, `LIFO`, `Standard Cost`, … (`REQ-INV-009`, `VP`) |
| `layer_date` | date | NO | |
| `qty_in_layer` | numeric(19,4) | NO | |
| `rate_in_layer` | numeric(19,4) | NO | |
| `value_in_layer` | numeric(19,4) | NO | |
| `is_consumed` | boolean | NO | DEFAULT false |

Supports 14 methods (`VP` — independently derived fixtures required by `VAL-15` / `G4`; no Tally parity claimed). Controlled method change with effective dates, recalculation and audit history (`REQ-INV-016`, `DG-03`).

### 7.6 `inv_price_list` — price masters

`price_list_id`, `company_id`, `stock_item_id`, `effective_from`, `effective_to`, `price numeric(19,4)`, `price_type` (sale/purchase), `is_active`.

---
| `company_id` | bigint | NO | FK → `plt_company` |
| `ledger_id` | bigint | NO | FK → `acc_ledger` (bill-wise ledger) |
| `reference_voucher_id` | bigint | NO | FK → `acc_voucher` (the original bill/invoice) |
| `allocating_voucher_id` | bigint | NO | FK → `acc_voucher` (payment/receipt settling it) |
| `allocating_line_id` | bigint | NO | FK → `acc_voucher_line` |
| `amount_allocated` | numeric(19,4) | NO | |
| `allocation_date` | date | NO | |

Indexes: `IX (company_id, reference_voucher_id)`, `IX (company_id, allocating_voucher_id)`.

### 6.6 `acc_cost_centre`, `acc_budget`, `acc_currency_rate`

- `acc_cost_centre`: `cost_centre_id`, `company_id`, `name`, `parent_id`, `category_id`, `is_active`.
- `acc_budget`: `budget_id`, `company_id`, `ledger_id` or `cost_centre_id`, `period_id`, `amount`, `type` (revenue/capital).
- `acc_currency_rate`: `currency_rate_id`, `company_id`, `from_currency`, `to_currency`, `effective_from`, `rate numeric(19,8)`, `source`.

Multi-currency support (`REQ-ACC` scope); effective-dated FX rates.

---
| `key_ref_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `kek_id` | varchar(100) | NO | Key-encryption-key identifier (OS keystore or customer-managed) |
| `kek_type` | varchar(30) | NO | `password_argon2id` / `customer_managed` / `os_keystore` |
| `dek_wrapped` | text | NO | Per-company data key wrapped by KEK (`AD-09`) |
| `algorithm` | varchar(20) | NO | `AES-256-GCM` |
| `created_at` | timestamptz / TEXT | NO | |
| `rotated_at` | timestamptz / TEXT | YES | |

Unresolved: `D-07` encryption/custody/rotation policy pending (`NFR-SEC-01` is `DC`). Schema supports both policies; selection recorded per company and cannot be changed without a re-encryption migration.

---
| `payload_json` | jsonb / TEXT | NO | |
| `occurred_at` | timestamptz / TEXT | NO | |
| `processed_at` | timestamptz / TEXT | YES | Set after successful dispatch |
| `retry_count` | int | NO | DEFAULT 0 |

Indexes: `IX (occurred_at) WHERE processed_at IS NULL` (dispatch cursor), `IX (company_id)`. Written in the same transaction as the command (`AD-06`, `NFR-DAT-02`); dispatched after commit at-least-once; consumers idempotent by `event_id`.

### 4.6 `plt_company_routing` — dedicated-database escape hatch (`AD-04` option c)

| Column | Type | Null | Key |
|---|---|---|---|
| `routing_id` | bigint | NO | PK |
| `company_id` | bigint | NO | FK → `plt_company` |
| `connection_name` | varchar(100) | NO | |
| `provider` | varchar(20) | NO | `Sqlite` or `Npgsql` |
| `connection_string_ref` | varchar(200) | NO | Named connection, secret never stored raw |

Optional table; absent in the default shared-database topology. Same schema, routed per request — no domain code changes (`AD-04`).

---
- PostgreSQL: `FOR UPDATE SKIP LOCKED` for outbox dispatch; optional row-level security (RLS) policies as defence-in-depth on `company_id`; `timestamptz`.
- SQLite: single-process outbox loop (no `SKIP LOCKED`); `synchronous=FULL`; WAL mode recommended for concurrent readers.
- No provider-specific branch may appear in domain code or migrations (`NFR-DAT-01`).

---
| `REQ-PLT-013` | Immutable field-level delta for every create/alter/cancel, same transaction, cannot be disabled or rewritten (even by admin). | Append-only `plt_audit_event`; no `UPDATE`/`DELETE` path on audit rows; direct-DML tamper detected at restore/integrity check. |
| `AD-04` | One database per installation, many companies, every row carrying `company_id`; escape hatch to dedicated database via routing table. | Shared schema with `company_id` discriminator; optional `plt_company_routing` table for the escape hatch. |
| `AD-05` | One database transaction per command, in-process, coordinated. | Single connection per command; modules write via SPI into the ambient transaction. |
| `AD-06` | Outbox + at-least-once domain events; consumers idempotent by `event_id`. | `plt_outbox` table written in the same transaction; dispatched after commit. |
| `AD-13` | Reporting read models owned by `RPT` (`rpt_*`), populated by outbox events, never the posting path. | Separate `rpt_*` projection tables; strict reports read live module tables in a snapshot transaction. |
| `AD-14` | Money `decimal(19,4)`, quantities `decimal(19,4)`, rates `decimal(9,6)`, FX `decimal(19,8)`; no `double` in any financial path; `MidpointRounding.ToEven` at line level, then sum. | Monetary/quantity columns `decimal(19,4)` (PostgreSQL) / `decimal(19,4)` stored as TEXT via value converter, no `REAL` (SQLite); rate columns `decimal(9,6)` stored as TEXT via value converter; FX columns `decimal(19,8)` stored as TEXT via value converter; no `double` in any financial path; `MidpointRounding.ToEven` at line level, then sum. |


## 4.7 plt_offline_checkout — offline entity checkout / fencing (REQ-PLT offline sync)

| Column | Type | Null | Key |
|---|---|---|---|
| checkout_id | char(26) | NO | PK |
| company_id | bigint | NO | FK → plt_company |
| user_id | varchar(120) | NO | |
| entity_type | varchar(30) | NO | CHECK (entity_type IN ('Voucher','InventoryItem','PayrollRun','TaxConfiguration','BankTransaction','Customer','Supplier','JournalEntry')) |
| entity_id | char(26) | NO | |
| locked_until_utc | timestamptz | NO | |
| ersion_at_checkout | bigint | NO | |

A fencing mechanism: when a user checks out an entity offline, locked_until_utc prevents concurrent edits. The lock expires at the stated UTC time. On resume, if the entity has been modified, a conflict is recorded in plt_sync_conflict and resolution follows ManualReview policy. No ManualReview for financial records.

## 4.8 plt_operation_log — operation logging for offline sync and audit (REQ-DMG-005, NFR-INT-05)

| Column | Type | Null | Key |
|---|---|---|---|
| log_id | char(26) | NO | PK |
| company_id | bigint | NO | FK → plt_company |
| user_id | varchar(120) | NO | |
| entity_type | varchar(30) | NO | CHECK (entity_type IN ('Voucher','InventoryItem','PayrollRun','TaxConfiguration','BankTransaction','Customer','Supplier','JournalEntry')) |
| entity_id | char(26) | NO | |
| operation | varchar(40) | NO | CHECK (operation IN ('CHECKOUT','EDIT','UPLOAD','SYNC','CONFLICT_RESOLUTION')) |
| old_values | jsonb | YES | |
| 
ew_values | jsonb | YES | |
| 	imestamp_utc | timestamptz | NO | DEFAULT now() |
| session_id | varchar(255) | YES | |

Append-only log of all offline operations. Every CHECKOUT/EDIT/UPLOAD/SYNC generates exactly one row. Paired with plt_audit_event for financial changes; old_values/
ew_values enable diff-based integrity checks. Used by crash recovery to reconstruct last committed state.

## 4.9 plt_command_idempotency — command idempotency guard (REQ-PLT-006, AD-06)

| Column | Type | Null | Key |
|---|---|---|---|
| command_id | char(26) | NO | PK |
| company_id | bigint | NO | FK → plt_company |
| ttempt_number | integer | NO | DEFAULT 1 |
| status | varchar(20) | NO | CHECK (status IN ('PENDING','PROCESSED','FAILED','DUPLICATE')) |
| 
esult_json | jsonb | YES | |
| created_utc | timestamptz | NO | DEFAULT now() |
| processed_utc | timestamptz | YES | |

Every committed command inserts a row. Duplicate command_id arrival returns existing result without re-execution (status = 'DUPLICATE'). 
esult_json stores the serialized posting effect. Enables deterministic replay after crash. ttempt_number increments on each retry.

## 4.10 plt_sync_conflict — conflict resolution surface (REQ-DMG-005, DC)

| Column | Type | Null | Key |
|---|---|---|---|
| conflict_id | char(26) | NO | PK |
| company_id | bigint | NO | FK → plt_company |
| command_id_a | char(26) | NO | |
| command_id_b | char(26) | NO | |
| conflict_type | varchar(30) | NO | CHECK (conflict_type IN ('VOUCHER_POST','INVENTORY_MOVEMENT','PAYROLL_RUN','TAX_DETERM')) |
| 
esolved | boolean | NO | DEFAULT false |
| 
esolution | varchar(20) | YES | CHECK (
esolution IN ('COMMIT_A','COMMIT_B','MANUAL','ABORT')) |
| 
esolved_by | varchar(120) | YES | |
| 
esolved_utc | timestamptz | YES | |

Records divergent concurrent writes. LastWriterWins forbidden for financial records; ManualReview policy: conflict surfaced, no silent overwrite. 
esolution = COMMIT_A/COMMIT_B only if both are structurally valid per invariants. 
esolved = false means conflict pending manual resolution. Linked from plt_operation_log.conflict_id and plt_sync_cursor records.

---

---

## 22. Phase 4 M1 amendments (traceability to `08-ARCHITECTURE-DECISIONS-ADDENDUM`)

This section records where the implemented schema departs from the text above. It is additive: no
earlier section was rewritten, so the original design stays readable next to its correction. Each row
names the authority in `08-ARCHITECTURE-DECISIONS-ADDENDUM`, which overrides this document where the two
disagree.

| Area | This document said | The schema now does | Authority | Where it lives |
|:--|:--|:--|:--|:--|
| Primary keys | `bigint identity` surrogate keys (§3.1) | 26-character ULID strings, generated by the client before the request, so an offline creation keeps its identity through replay | `C-10` resolved in `08` §5.4 | Every table; `FinviaDbContext`, both `InitialCreate` migrations |
| Money storage | `decimal(19,4)` as TEXT on SQLite (§3.2) | Scaled signed integers: `INTEGER` minor units on SQLite, `numeric(19,4)`/`(9,6)`/`(19,8)` on PostgreSQL | `AD-15`, `C-01`, `08` §1 | `Finvia.Kernel.Primitives`, `Converters/PrecisionConverters.cs` |
| Money range | Not constrained at the database | `CHECK` constraints on statutory rate (both providers) and amount (PostgreSQL); SQLite's amount is a 64-bit integer and cannot exceed the portable domain | `AD-15` §1.4 | `AddStatutoryParameterRangeChecks` migrations |
| Company isolation | Three layers described in prose (§17.1) | `company_id` NOT NULL, composite `(company_id, id)` keys and composite foreign keys, a global query filter that refuses an unset scope, ten `COMPANY_MISMATCH` triggers on SQLite and `ENABLE`/`FORCE ROW LEVEL SECURITY` with a `*_company_scope` policy on all fourteen tenant tables of PostgreSQL | `AD-16`, `C-02`, `08` §2 | `FinviaDbContext`, both `InitialCreate` migrations |
| Audit immutability | Table described, no enforcement (§4.4) | `UPDATE`/`DELETE` refused by trigger on both providers, hash chain per company, plus an append-only `plt_audit_checkpoint` digest that exposes a deleted tail | `06` §5, `08` §5 | `AuditTrail.cs`, `AddAuditCheckpoint` migrations |
| Command idempotency | Described in §4.9 as a guard table | `plt_command_idempotency` with a 72-hour retention window, written inside the command transaction | `AD-06`, `08` §5 | `CommandBus.cs`, `InitialCreate` |
| Statutory parameters | Value tables without a lifecycle | `plt_statutory_parameter` with `draft`/`cited`/`active`/`superseded`, effective-dated ranges and an activation gate that refuses without a signed domain record, a closed `L-` item, a citation and a promoted fixture | `AD-21`, `08` §7 | `StatutoryParameterStore.cs` |
| Sessions | `sec_session` implied by tokens only | `sec_session` rows with a hashed refresh token, rotation on every renewal, device binding and revocation | `06` §1.3 | `SessionService.cs`, `InitialCreate` |
| Column naming | Mixed casing in the tables above | One `snake_case` convention applied centrally to every column of every table | `03` §3.1 | `FinviaDbContext.ApplySnakeCaseColumns` |
| Provider split | One schema, two dialects (§3.2–§3.3) | Two migration assemblies over one model; drift checked in CI for both, model equivalence proved by test | `A-3`, `AD-15` | `Finvia.Persistence.Sqlite`, `Finvia.Persistence.Postgres` |

### 22.1 What is still only design

The tables for Accounting, Inventory, Banking, Orders, Manufacturing, Payroll, Tax, Documents,
Reporting, Interop and Data Management remain as specified in §5–§16 and are not yet created. Their
migrations begin at the milestone that owns each module (M2 onwards) and will be recorded here in the
same form.

### 22.2 Unapplied amendment

`CHECK` bounds for posted voucher amounts cannot be added yet: no table carries an amount until M3. The
value types enforce the domain today, and §22's range rows are the template for those constraints.
