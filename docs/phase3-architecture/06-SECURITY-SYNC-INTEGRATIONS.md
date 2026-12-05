# Finvia — Phase 3.6: Security, Synchronization and Integrations

**Document ID**: `FINVIA-PHASE3.3-SECURITY-v1.0`
**Date**: 29 November 2026
**Status**: **DRAFT for owner review.** Phase 3 (architecture and design) artifact — no application code. Apply owner-approved `AD-28`/`AD-31` in `08` §§15/18 to protection timing and key custody; no proprietary Tally implementation is claimed.
**Inputs**: `01-REQUIREMENTS-BASELINE.md` v1.1 (`REQ-SEC-*`, `REQ-PLT-*`, `REQ-IOX-*`, `REQ-API-*`, `REQ-DMG-*`, `REQ-MOB-*`, `NFR-SEC-*`, `NFR-DAT-*`), `02-SYSTEM-ARCHITECTURE.md` (`AD-01`…`AD-14`), `03-DATABASE-DESIGN.md` (schema, constraints), `TESTING-STRATEGY.md` (test levels and gates).
**Gates supported**: `DG-05` (encryption/key recovery), `DG-06` (audit persistence), `DG-07` (backup/restore integrity), `IG-06` (integration contracts), `IG-07` (offline sync durability), `AG-01` (data safety), `AG-04` (company isolation).

---

## 0. Scope, Evidence and Threat Method

### 0.1 What the research established, and what it did not

| Area | Verified | Not established |
|:--|:--|:--|
| Users and roles | A user/role concept exists; multi-company access observed | Permission granularity, enforcement point, session lifetime |
| Encryption | "TallyVault" is *claimed* by documentation only (`UC-08`) | Any verified cryptographic behaviour — **do not cite as design justification** |
| ODBC / XML | Endpoints exist and return data | Authentication strength, filtering, write behaviour, error semantics |
| Backup | A backup action exists | Consistency method, restore validation, tamper detection |
| Offline / sync | Not studied at all | Everything in §6 |

`UC-08` is a contradicted claim: no hashing, key derivation or cipher was observed. This document therefore designs security from first principles against `NFR-SEC-*`, and records nothing as "matching Tally" unless a verification entry exists.

### 0.2 Trust boundaries

| # | Boundary | Crossing | Control owner |
|:--|:--|:--|:--|
| B1 | User ↔ desktop shell (WPF) | Credentials, commands | §1, §2 |
| B2 | Desktop shell ↔ local API (loopback) | Commands, tokens | §11.1 |
| B3 | WebView2 ↔ shell | Rendered UI, IPC | §11.2 |
| B4 | Client ↔ API node | HTTPS, JWT | §1, §9 |
| B5 | API ↔ database | Connection credentials, `company_id` | §3, §4 |
| B6 | Installation ↔ GST/bank portals | Filing payloads, credentials | §10 |
| B7 | Installation ↔ file system / backup media | Snapshots, exports | §8 |
| B8 | Sync device ↔ sync service | Outbox batches, cursors | §6 |
| B9 | Third-party dependencies | Code executed in-process | §11.5 |

Every boundary has exactly one enforcement point. Controls implemented in the UI are advisory; controls implemented in the command bus or data access layer are normative.

### 0.3 Threat method

STRIDE per boundary, with Finvia-specific abuse cases (§12). A threat is only "mitigated" when a named control exists **and** an acceptance criterion (§14) tests it. Threats without a test remain `residual` and are listed in the risk register of `07-DEVELOPMENT-ROADMAP.md`.

### 0.4 Data classification

| Class | Examples | Rules |
|:--|:--|:--|
| `restricted` | Passwords, API keys, portal credentials, encryption keys | Never logged, never exported, never in a report; vault only |
| `confidential` | Salary, PAN, Aadhaar, bank account numbers, audit trail | Field-encrypted or masked by permission; masked in logs and exports by default |
| `internal` | Vouchers, masters, balances | Company-scoped; access per §2 |
| `public` | Product metadata, published schemas | No restriction |

Classification is a property of the **field**, declared once in the schema, and enforced centrally — not re-decided per screen.

---

## 1. Identity and Authentication

### 1.1 Principals

| Principal | Description |
|:--|:--|
| User | A named person with credentials and a permission set |
| Device | A registered desktop/mobile installation bound to a user |
| Service | API key holder (integration), scoped to company and permission set |
| System | Background jobs, outbox workers; no interactive login |

A principal always resolves to `(user_id, company_scope, permission_set, device_id?)`. A request without a resolved scope is rejected before any data access.

### 1.2 Local authentication (offline-first)

```
password_hash = Argon2id(password, salt, memory=64 MiB, iterations=3, parallelism=4)
verify: constant-time compare; on failure increment counter atomically
```

| Control | Value |
|:--|:--|
| Hash | Argon2id, parameters stored per user so they can be raised later |
| Lockout | Progressive delay after 5 failures, hard lock after 10 pending admin unlock |
| MFA | Optional TOTP for `admin.*` permissions; mandatory for statutory filing roles in a multi-user install |
| Bootstrap | First-run creates exactly one owner; the bootstrap token is single-use and printed to the install log once |
| Recovery | Owner-initiated reset with audit record; no security questions |

Local auth exists because `AD-03` allows single-user offline deployment; a company must be operable with no network and no identity provider.

### 1.3 Optional external identity (OIDC)

| Concern | Design |
|:--|:--|
| Mapping | External `sub` → Finvia user by explicit administrator link; never auto-provision |
| Scope | Identity only; authorisation stays in Finvia (§2) |
| Failure | Provider unreachable → local credentials still work for existing users (no lockout by dependency) |
| Claims | Used for display name and MFA assertion; never for permission decisions |

### 1.4 Tokens

| Token | Lifetime | Storage | Notes |
|:--|:--|:--|:--|
| Access (JWT) | 15 min | Memory only | Contains `user_id`, `company_id`, `perm_hash`, `device_id`; signed EdDSA |
| Refresh | 30 days, rotating | OS secure store (DPAPI / Keychain / Keystore) | Single use; reuse detection revokes the family |
| Offline grant | 30 days, renewable | OS secure store | Required for desktop offline operation; revocable server-side |
| API key | Rotatable, no expiry by default | Vault (hashed at rest) | Scoped; last-used timestamp exposed |

`perm_hash` binds a token to the permission set at issue time, so a permission reduction takes effect at the next refresh without a token blacklist. Revocation list is checked for `restricted` operations regardless.

### 1.5 Session rules

- One interactive session per device; a second login on the same device replaces the first.
- Idle timeout 30 min (configurable), absolute 12 h.
- Every login, logout, failure and lockout writes an audit record (§5).
- Concurrent sessions across devices are allowed but each carries its own device binding; a "sign out everywhere" action revokes all families.

---

## 2. Authorization

### 2.1 Permission vocabulary

Permissions are `resource.action` strings, grouped by module, declared in code as constants and stored per role:

| Group | Examples |
|:--|:--|
| Master data | `master.party.create`, `master.item.edit`, `master.employee.view_salary` |
| Transactions | `voucher.create`, `voucher.edit`, `voucher.delete`, `voucher.backdate`, `voucher.approve` |
| Statutory | `tax.file_return`, `tax.export_json`, `payroll.post_run` |
| Banking | `bank.import_statement`, `bank.reconcile`, `bank.payment_batch.approve` |
| Reporting | `report.view`, `report.export`, `report.financial_statements` |
| Administration | `admin.user.manage`, `admin.role.manage`, `admin.backup`, `admin.restore`, `admin.period_close` |
| Integration | `api.key.manage`, `odbc.read`, `xml.listen` |

### 2.2 Granularity

| Dimension | Applies to |
|:--|:--|
| Module × action | Every command and query |
| Company | A user may hold different roles in different companies |
| Branch / cost centre | Optional data-level filter for data entry roles |
| Field | `view_salary`, `view_bank_account`, `view_audit` mask `confidential` fields |
| Period | `voucher.backdate` beyond N days requires an approval permission |

Field-level masking is applied by the serialiser, not by the screen, so an API consumer cannot obtain a masked field by requesting the endpoint directly.

### 2.3 Role templates

| Role | Intent |
|:--|:--|
| Owner | Everything, including restore and permission change |
| Accountant | Full transactions and reports; no user administration |
| Data entry | Create/edit vouchers within a period and branch; no delete, no posting of statutory |
| Payroll officer | Payroll module plus `view_salary`; no banking |
| Auditor | Read-only including audit trail; no writes of any kind |
| Integration | API key with an explicit permission subset and no interactive login |

Templates are starting points copied into a company role; editing a template never silently changes existing users.

### 2.4 Separation of duties

| Action | Rule |
|:--|:--|
| Payment batch approval | Approver ≠ creator above a configurable amount |
| Backdated voucher beyond N days | Requires `voucher.approve` by a second user |
| Role/permission change | Recorded with before/after, and the actor cannot grant themselves a permission they do not hold |
| Restore | Requires owner plus a confirmation phrase; always audited |
| Statutory filing | Generate and file are separate permissions |

### 2.5 Enforcement

```
request -> authenticate (§1) -> resolve scope -> authorise(permission, scope)
        -> command handler validates business rules
        -> data access applies company predicate + permission-derived row filter
```

- **Deny by default.** An unlisted permission is denied.
- **One policy evaluator.** Both API and desktop route through the same `IAuthorizationPolicy`; no handler re-implements a check.
- **UI is not a control.** A hidden button is a convenience; the command bus rejects regardless.
- **Every authorisation denial is audited** with the permission requested, so privilege probing is visible.

### 2.6 Acceptance criteria — identity and authorisation

| ID | Criterion |
|:--|:--|
| `AC-SEC-01` | A command without the required permission is rejected even when the client calls the API directly |
| `AC-SEC-02` | A user with roles in company A cannot read any row of company B through any surface, including ODBC and XML |
| `AC-SEC-03` | A masked field is absent from the API payload, not merely hidden in the UI |
| `AC-SEC-04` | Password hashes are Argon2id with per-user parameters; no plaintext or reversible form exists anywhere |
| `AC-SEC-05` | Permission reduction applies at next token refresh without requiring a new password |
| `AC-SEC-06` | A refresh-token replay revokes the family and is audited |
| `AC-SEC-07` | An offline grant allows full local operation with the network permanently down, and is revocable when reconnected |
| `AC-SEC-08` | Every login, failure, lockout and authorisation denial produces exactly one audit record |

---

## 3. Company Isolation

### 3.1 Model

`AD-04`: one database per installation, many companies, every tenant-owned table carries `company_id`. Isolation is enforced in three layers, because a single layer is a single point of failure.

| Layer | Mechanism |
|:--|:--|
| L1 — Command | The command bus stamps `company_id` from the resolved scope; a command may not carry its own |
| L2 — Data access | A global query filter appends `company_id = @scope` to every entity query; raw SQL is forbidden outside a small reviewed set |
| L3 — Database | Composite keys `(company_id, id)` on every table; foreign keys include `company_id` so a cross-company reference cannot be stored; SQLite additionally gets `BEFORE INSERT/UPDATE` triggers rejecting rows whose parents belong elsewhere |

The database layer matters most on SQLite, which has no row-level security: the composite-key and trigger design is what makes cross-tenant references *impossible to insert*, not merely unlikely.

### 3.2 Escape hatch

A tenant requiring physical isolation gets a dedicated database with the same schema (`AD-04`). The routing decision is per company, resolved at connection time from the company registry — never from a client-supplied connection string.

### 3.3 Files and attachments

Object storage keys are `company/{company_id}/{entity}/{id}/{name}`; a read requires the company predicate before the object is fetched. Export bundles record their company and are refused on import into a different one unless an explicit remap is chosen.

### 3.4 Inter-company transactions

Deliberate cross-company documents are explicit paired vouchers with a shared `link_id`, each posted inside its own company transaction, and reconciled by a job that reports an unmatched pair. There is no implicit cross-company read.

### 3.5 Verification

| Test | Level |
|:--|:--|
| Property test: for random query shapes, no foreign-company row is returned | unit/integration |
| Attempt to insert a voucher referencing another company's party | integration (must fail at FK) |
| ODBC/XML/API enumeration of all entity ids for a low-privilege user | integration |
| Two-account end-to-end data isolation | acceptance (`AG-04`) |
| Direct SQL as the runtime role with a foreign `company_id` in the predicate | integration (must return and write nothing) |

### 3.6 Database-level safeguards

The three layers above are not equal: L1 and L2 are code and can be bypassed by a new query, a migration or a support engineer with a client. The safeguards below are the ones that hold when the code is wrong.

| Safeguard | Mechanism | Providers |
|:--|:--|:--|
| Scope column is mandatory | `company_id NOT NULL`, non-empty `CHECK`, no default that could invent a scope | both |
| Composite identity | Primary key `(company_id, id)`; every reference is a composite FK including `company_id` | both |
| Per-company uniqueness | Voucher number, GSTIN + invoice, statement fingerprint, party code are unique **within** a company, never globally — a global unique index both leaks existence and blocks legitimate duplicates | both |
| Row guard | SQLite `BEFORE INSERT/UPDATE` triggers reject a row whose parent belongs to another company; PostgreSQL RLS policy `company_id = current_setting('app.company_id')` with `FORCE ROW LEVEL SECURITY` | SQLite triggers mandatory; RLS enabled on hosted deployments |
| Scope is set per transaction | The connection issues `SET LOCAL app.company_id` from the resolved scope, never from a client-supplied value, and the setting is cleared at transaction end | PostgreSQL |
| Least privilege | Runtime role has no `BYPASSRLS`, no `SUPERUSER`, no DDL; reporting role holds `SELECT` on `v_*` only; no runtime grant of `TRUNCATE`/`DROP` | both |
| View barrier | The SQL/ODBC surface exposes company-scoped views only; a view never joins across companies except in the audited consolidation facade | both |

Where a provider cannot offer a row-level policy (SQLite), the trigger is not optional: it is the enforcement, and its absence is a startup failure of the company database, not a warning. On PostgreSQL, the application filter remains the default path for portability, and RLS is the second line that survives a hand-written statement.

---

## 4. Encryption and Key Management

### 4.1 At rest

| Store | Mechanism |
|:--|:--|
| SQLite (desktop) | M1 architecture retains SQLCipher/AES-256 and the per-company key hierarchy; production Vault encryption is implemented in M13 |
| PostgreSQL | Mandatory baseline infrastructure/data protection remains. Production application-level AES-256-GCM for `confidential` columns is implemented and explicitly accepted in M13 |
| Object storage | Baseline access controls remain mandatory; production application-level protection is completed with the M13 protection implementation |
| Backups | M1 consistent snapshot and checksum/integrity manifest remain required. M13 encrypts production backup payloads and cryptographically signs manifests; the payload is not readable without customer-controlled recovery material |

`AD-09` remains the encryption design baseline. Production Vault and backup protection are M13 work under `AD-28`; a SHA-256 checksum does not authenticate a manifest. Customer login, permissions, optional Vault protection and backup protection are separate controls (`AD-31`).

### 4.2 In transit

TLS 1.2 minimum (1.3 preferred), HSTS on web, no plaintext fallback for the XML listener — a listener configured without TLS refuses to start rather than silently downgrading.

### 4.3 Key hierarchy

```
customer-controlled credential --approved KDF--> versioned KEK --wraps--> per-company DEK
```

| Concern | Rule |
|:--|:--|
| Credential boundary | Customer-controlled encryption and recovery credentials; independent from company authentication and permissions |
| Offline | Unlock and recovery must be available without a vendor service or network connection |
| Versioning | The envelope identifies its format/key version and required algorithm/KDF parameters; unknown versions fail closed without downgrade |
| Rotation | Re-wrap under the new customer-controlled key and retain the prior version until verification; preserve audit evidence |
| Loss | No universal master password and no mandatory vendor key escrow. Disclose that lost customer-held recovery material may make protected data unrecoverable |
| Production gate | M1 records the interface and lifecycle contract; M13 implements it and requires explicit security acceptance before activation |

### 4.4 Secrets

Connection strings, portal credentials, API keys and signing keys live in the OS secret store or an encrypted settings row, never in source, never in a project file, never in a log. A startup check fails the install if a secret-shaped value is found in a configuration file.

---

## 5. Audit Trail and Tamper Detection

### 5.1 What is recorded

| Event class | Examples |
|:--|:--|
| Financial | Voucher create/edit/delete/cancel, posting, period close, opening balance |
| Master | Party, item, employee, bank, tax registration changes (before/after) |
| Access | Login, logout, failure, lockout, authorisation denial, token revocation |
| Administration | User, role, permission, company, backup, restore, migration |
| Data movement | Import, export, sync push/pull, API call affecting data |
| Sensitive read | Salary view, audit view, statement download, backup download |
| Statutory | Return generation, filing, e-invoice/e-way submission |

### 5.2 Record structure

| Field | Purpose |
|:--|:--|
| `seq` | Monotonic per company; the ordering authority |
| `occurred_at` | UTC timestamp from the server clock |
| `actor` | User/device/service |
| `company_id` | Scope |
| `command` | Command name and idempotency key |
| `entity` | Type and id |
| `before_hash` / `after_hash` | SHA-256 of canonical serialised state |
| `parameters` | Statutory parameter versions used, when applicable |
| `prev_hash` / `entry_hash` | Hash chain |
| `correlation_id` | Ties a command to its events, jobs and sync batch |

Storing hashes rather than full snapshots keeps the trail small; full state is reconstructable from the entity's version history and the chain proves nothing was skipped.

### 5.3 Append-only enforcement

- No application code path issues `UPDATE` or `DELETE` against the audit table; there is no repository method that could.
- Database triggers reject `UPDATE` and `DELETE` on the audit table for all roles except a maintenance role used only by the archive job, which writes to an archive table with its own chain.
- The archive job records the archive boundary in the live chain, so a gap is detectable.

### 5.4 Hash chain and checkpoints

```
entry_hash = SHA256(prev_hash || seq || occurred_at || actor || command || entity || after_hash)
```

| Control | Rule |
|:--|:--|
| Chain scope | Per company — one company's archive does not invalidate another's chain |
| Checkpoint | Every N entries (default 1 000) or nightly, the current head is signed with an Ed25519 installation key and stored separately from the chain |
| Verification | A job re-walks the chain and compares against checkpoints; any mismatch quarantines the company, blocks posting, and alerts |
| Deletion detection | A removed row breaks `prev_hash` linkage at the next entry — removal is not a silent operation |
| Truncation detection | The signed checkpoint names the head `seq`, so a truncated tail is visible |

### 5.5 Reconstruction and disclosure

Replay of the audit trail plus entity versions reconstructs any voucher as at any point (the "who changed what, when, from what" view). Auditors receive a signed export bounded to a period; the export states its own chain head so the recipient can verify completeness with the public key.

### 5.6 Retention

Configurable per company with a legal minimum enforced by validation (statutory retention is a parameter, not a constant). Deletion before the minimum is refused; after it, archival moves entries to a signed archive, never silent deletion.

### 5.7 Acceptance criteria — audit

| ID | Criterion |
|:--|:--|
| `AC-SEC-09` | Any attempted `UPDATE`/`DELETE` on the audit table fails, including from an admin account |
| `AC-SEC-10` | Removing one audit row is detected by the next verification run and blocks posting |
| `AC-SEC-11` | An audit export can be verified against its checkpoint by a third party holding only the public key |
| `AC-SEC-12` | Every accepted command produces exactly one audit entry, and every rejected command produces a denial entry where a permission was the cause |

---

## 6. Offline Synchronization

### 6.1 Model: single writer per company (`AD-07`)

Finvia **rejects** divergent concurrent writes to one company rather than merging them. Merging financial documents produces arbitration logic that has no correct answer — two accountants both editing the same voucher create a state that is neither edit. The rule:

| Role of a site | Allowed |
|:--|:--|
| Lease holder | Full read/write for that company |
| Replica site | Read-only for that company; commands are refused with `COMPANY_NOT_LEASED_HERE` |
| Any site | Full read/write for companies it has checked out |

A company is checked out to one site at a time; a site may hold several checkouts, and an installation may hold dozens of companies.

### 6.2 Durable checkout with epoch fencing

Writing does **not** depend on holding a short online lease. A checkout is a durable grant with a long validity window; the device keeps a signed copy and writes for the whole window with no server contact.

```
Checkout = { company_id, holder_site_id, checkout_id, epoch,
             granted_at, valid_until, offline_window, released_at }

check_out: epoch' = epoch + 1; grant issued for offline_window (default 90 days)
renew:     extends valid_until; epoch unchanged          (online, at the holder's convenience)
expire:    at valid_until the site stops creating documents, keeps drafts and its outbox
every command carries (checkout_id, epoch); offline commands also log base_sequence
server rejects any command whose epoch < current epoch   // fencing, enforced at replay
```

Fencing, not expiry, is the safeguard. A takeover bumps the epoch, so a command from a superseded device is rejected server-side even though that device still believes it holds its grant — and it is rejected on the *command*, not on a timer, so a device suspended for a week cannot overwrite the current holder's ledger. A device that resumes after extended disconnection presents its work under a stale epoch: the work is refused and preserved for export, never applied and never merged. Nothing in this mechanism requires a heartbeat, a ping or a reachable server while the accountant is posting.

### 6.3 Change capture

| Direction | Mechanism |
|:--|:--|
| Up | Outbox table written in the same transaction as the command (`AD-06`); batch push with a client-generated `command_id` |
| Down | Per-company monotonic `seq`; the client pulls `since=cursor`, receives ordered changes, applies them in one local transaction, advances the cursor |
| Acks | Applied cursor per device, so a new device starts from a snapshot plus the tail |

Ordering is by server `seq`, never by device clock; a device with a wrong clock cannot reorder history.

### 6.4 Idempotency and retries

| Concern | Rule |
|:--|:--|
| Command identity | UUIDv7 generated on the client; the server keeps an idempotency table keyed by `command_id` |
| Duplicate push | Returns the original result, does not re-post |
| Partial batch | Per-item results; the client advances only past acknowledged items |
| Retry budget | Exponential backoff, capped; the UI shows queued count and the reason |
| Poison message | An item that fails validation N times moves to a dead-letter view with its error, never silently retried forever |

### 6.5 Conflict prevention, in order of strength

1. **Checkout + epoch fencing** — a second writer cannot exist for a company (structural), enforced at replay rather than by expiry.
2. **Aggregate version** — an edit carries the version it read; a mismatch is refused (`CONCURRENCY_CONFLICT`) rather than overwritten.
3. **Unique natural keys** — voucher number, GSTIN+invoice, statement line fingerprint; a duplicate insert fails at the constraint.
4. **Dependency ordering** — masters before the vouchers that reference them; the sync applies in `seq` order, so this follows automatically.

**No silent financial overwrite and no automatic financial conflict merge.** A version mismatch is refused (`CONCURRENCY_CONFLICT`); the stored version is untouched and the arriving version is preserved for the user to inspect. Resolution *UI* exists only for the version-mismatch case, where the user chooses which version becomes effective by submitting it as a new command — never for a background merge. There is no field-level merge, no last-writer-wins rule, no site-priority rule and no clock-based arbitration for financial data; only presentation preferences (grid widths, last filters) may resolve automatically, and they touch no balance.

### 6.6 Recovery

| Failure | Recovery |
|:--|:--|
| Network lost mid-push | Resume from the per-item ack; duplicates are no-ops |
| Device lost/stolen | Checkout revoked server-side; the new holder bumps the epoch; the stolen device is fenced at its first replay |
| Extended disconnection (weeks) | The site keeps posting inside its `valid_until`; at expiry it becomes read-only for new documents and exports its outbox; on reconnection the log replays in `seq` order under epoch fencing, and any superseded work is refused and preserved |
| Local database corrupted | Rebuild from the latest server snapshot + replay the outbox tail; unacknowledged local commands are replayed if their `command_id` is unknown to the server |
| Stale replica | Cursor-based catch-up; a replica that falls beyond the snapshot retention receives a fresh snapshot |
| Epoch collision (two claims) | Server rejects the lower epoch; the loser is informed and refreshes |

### 6.7 What is never synced

Secrets, session tokens, audit-table mutations, backup archives and `restricted` fields travel out of band or not at all. Audit entries are generated server-side from commands, so a compromised client cannot fabricate or suppress trail entries.

### 6.8 Acceptance criteria — sync

| ID | Criterion |
|:--|:--|
| `AC-SYNC-01` | A command from a superseded epoch is rejected server-side even if the old device believes it holds its checkout |
| `AC-SYNC-02` | Pushing the same batch twice posts nothing twice and returns the original results |
| `AC-SYNC-03` | After 24 h offline, a device syncs with no lost or duplicated voucher, verified by count and checksum |
| `AC-SYNC-04` | Replica sites cannot post to a company they have not checked out, on any surface |
| `AC-SYNC-05` | A device with a clock 6 h fast produces no reordering and no duplicate document numbers |
| `AC-SYNC-06` | Rebuilding a corrupted local database from snapshot + tail reproduces identical balances |
| `AC-SYNC-07` | A site offline for 30 days posts throughout its validity window with no server contact and reconciles with no lost or duplicated work |
| `AC-SYNC-08` | A conflicting financial edit is refused and preserved for the user; it is never auto-merged and never silently overwrites the stored version |
| `AC-SYNC-09` | Two overlapping checkout grants are impossible: the second bumps the epoch and every command from the first is fenced |

---

## 7. Concurrency Inside an Installation

### 7.1 Levels

| Concern | Mechanism |
|:--|:--|
| Command atomicity | One transaction per command (`AD-05`); no nested commits |
| Optimistic | `version` column per aggregate root; stale write refused |
| Pessimistic | Numbering series, period close, payroll run posting, payment batch approval |
| Deadlock | Fixed lock order by `(table, id)`; no lock acquisition inside a loop over unordered ids |
| Read consistency | Reports read projections with a snapshot timestamp, never the live posting tables mid-command |

### 7.2 Database-specific behaviour

| Store | Setting |
|:--|:--|
| PostgreSQL | `READ COMMITTED`; explicit `SELECT … FOR UPDATE` on series and close rows; `synchronous_commit=on`; `statement_timeout` per workload class |
| SQLite | WAL mode; single writer by nature; `busy_timeout` with retry; long reports run on a read connection |

### 7.3 Voucher numbering under concurrency

```
BEGIN
  SELECT next_number FROM series WHERE company_id=? AND series=? FOR UPDATE
  assigned = next_number; next_number = next_number + 1
  INSERT voucher(number=assigned)
COMMIT
```

Gapless numbering requires the lock and the allocation in one transaction: allocation in a separate transaction produces gaps on rollback, which the domain refuses. A rollback after allocation therefore consumes the number and records an explicit `void` marker in the series, keeping the sequence auditable rather than appearing broken.

### 7.4 Period close

Closing a period takes an exclusive row lock on the period record; in-flight commands into that period either complete before the lock is granted or fail with `PERIOD_CLOSED`. A command never posts into a closed period by accident, and reopening is a permissioned, audited action.

---

## 8. Backup, Restore, Migration and Crash Recovery

### 8.1 Backup

| Type | Content | Frequency |
|:--|:--|:--|
| Full | Consistent logical snapshot of all companies + integrity manifest; production encryption and manifest signing are M13 | Nightly + on demand |
| Incremental | WAL/log archive since the last full | Continuous (server) |
| Company export | Single company archive with schema version, row counts and SHA-256 integrity data; production encryption is M13 | On demand, portable |
| Pre-migration | Full snapshot before any schema change | Automatic |

A snapshot is taken through the database's online backup API, never by copying files: copying a live SQLite file yields a torn database that passes a size check and fails an integrity check later.

### 8.2 Manifest

The M1 manifest carries schema/version, company identity, row counts, creation metadata and integrity checksums. In M13 it also carries a cryptographic signature and required key identifier; it never contains key material. A checksum detects accidental change but does not establish authenticity.

M1 restore verifies the trusted integrity metadata, schema compatibility and per-company checksums before admission. M13 additionally verifies the signature and backup decryption before staging. Both paths fail closed and leave existing data untouched on verification failure.

### 8.3 Restore

1. Validate the integrity manifest. In M13, also verify its cryptographic signature and required decryption metadata.
2. Restore into a **staging** database, never over the live one.
3. Run integrity checks: FK validity, audit chain verification, trial balance per company, row counts vs manifest.
4. Only on success, swap; the swap is audited and notifies all sessions.

A restore that fails validation leaves the live installation untouched. This is why staging is mandatory: a partial restore over production is unrecoverable without a backup of the backup.

### 8.4 Objectives

| Scenario | Target |
|:--|:--|
| Accidental deletion of a voucher | Detectable via audit; correction is a reversing voucher, not a restore |
| Corruption of the installation database | Restore from last snapshot + log archive; RPO ≤ 15 min, RTO ≤ 2 h |
| Failed migration | Automatic rollback to the pre-migration snapshot; RTO ≤ 30 min |
| Lost device with offline work | Checkout revoke + replay of acknowledged commands; unacknowledged work is exported where possible, and what cannot be recovered is reported as such rather than silently reconstructed |

### 8.5 Migration

| Rule | Detail |
|:--|:--|
| Versioned, forward-only | `NNNN_description`, applied exactly once, recorded in a migration table |
| Idempotent and transactional | Each step commits with its version marker |
| Expand/contract | Add nullable → backfill → dual-write → switch reads → drop, across at least two releases |
| No destructive step in the same release as the code that stops using the column | A rollback must always be possible within one release |
| Tested on a production-shaped copy | Row counts and timings recorded before release |
| Data migrations separate from schema migrations | So a long backfill can be resumed |

### 8.6 Crash recovery

On startup, before accepting commands:

1. Database integrity check (page checksums, `PRAGMA integrity_check` for SQLite).
2. Audit chain verification from the last signed checkpoint.
3. Outbox sweep: unsent events are re-queued by `event_id`, consumers idempotent.
4. Series continuity check: allocated-but-unused numbers are marked void, not reused silently.
5. Incomplete command detection: a command with no completion record is rolled back by the database and its idempotency row removed, so the client's retry succeeds.

Any failure in steps 1–2 puts the installation into a read-only quarantine with a clear diagnostic, rather than serving data that may be wrong.

### 8.7 Acceptance criteria — durability

| ID | Criterion |
|:--|:--|
| `AC-SEC-13` | A restore that fails validation leaves the live database byte-identical |
| `AC-SEC-14` | A snapshot taken during active posting restores to a state whose trial balance is balanced for every company |
| `AC-SEC-15` | Killing the process during a command leaves either the whole command or none of it, with a usable series |
| `AC-SEC-16` | A migration failure returns to the pre-migration snapshot with no data loss |
| `AC-SEC-17` | An interrupted restore cannot leave a partially written live database |

---

## 9. Integration Surfaces

All four surfaces (`AD-11`) are façades over the **same command bus and query services** as the desktop. None has its own business logic, so a rule cannot hold on one surface and not another.

### 9.1 XML over HTTP

| Concern | Design |
|:--|:--|
| Transport | HTTPS only; a listener without TLS refuses to start |
| Auth | API key in a header plus company scope; source IP allow-list optional |
| Envelope | `<ENVELOPE><HEADER version, request_id, company/><BODY>…</BODY></ENVELOPE>` |
| Idempotency | `request_id` required; a repeat returns the stored response |
| Schema | Versioned XSD, published; unknown elements rejected, not ignored (silent ignoring is how data disappears) |
| Errors | Structured `<ERROR code, field, message/>`; never a stack trace |
| Size limit | Configurable, default 8 MiB; larger requests are refused with a clear code |
| Rate | Per-key token bucket |

### 9.2 ODBC / SQL views

| Concern | Design |
|:--|:--|
| Shape | Published read-only views, one per integration entity; no base-table access |
| Auth | API key mapped to a permission set; the connection applies the company filter automatically |
| Writes | Not supported. There is no write path, so no ODBC consumer can violate a business rule |
| Row filter | `company_id` from the key's scope; a key with several companies sees a union and must pass an explicit company column |
| Stability | Views are versioned; a column is deprecated before removal |
| Performance | Views read projections, not posting tables, so a heavy query cannot slow posting |

An ODBC consumer that needs to *write* must use the API. This is a deliberate limitation: a driver that bypasses command validation is a data-integrity hole with a friendly interface.

### 9.3 Import and export

```
upload -> parse -> validate (schema + business rules) -> preview (counts, errors by row)
       -> user confirms -> staged commit in one transaction per batch -> result report
```

| Concern | Rule |
|:--|:--|
| Formats | CSV, XLSX, XML, JSON for masters and vouchers; the same mapping abstraction as bank statements |
| Validation | Every row validated; nothing is written until the preview is accepted |
| Errors | Row number, column, expected vs actual, in the user's language |
| Duplicates | Natural-key check before commit; duplicates are reported, not silently skipped |
| Partial | All-or-nothing per batch by default, with an explicit per-row mode for corrections |
| Export | Includes schema version and checksum; `confidential` fields masked unless explicitly permitted |

### 9.4 Documented APIs

| Concern | Design |
|:--|:--|
| Style | REST/JSON, resource-oriented reads, command endpoints for writes |
| Contract | OpenAPI 3.1 published per version; generated clients for the React and mobile apps |
| Versioning | `/v1/` prefix; additive changes only within a version; breaking changes get `/v2/` and an overlap window |
| Pagination | Cursor-based; stable under inserts |
| Concurrency | `If-Match` with the aggregate version; `409` on mismatch |
| Errors | RFC 9457 problem details with a stable machine `code` |
| Webhooks | Emitted from the outbox; signed payload, retry with backoff, dead-letter after N attempts, replay endpoint |
| Rate limits | Per key, surfaced in headers |

### 9.5 API key lifecycle

Creation requires `api.key.manage`; the secret is shown once and stored hashed. Keys are scoped to a company and a permission subset, carry a last-used timestamp, and can be rotated with an overlap window. A key can never exceed the creating user's permissions, so an offboarding user cannot leave a super-key behind.

---

## 10. External Integrations

### 10.1 Adapter contract

Every external system sits behind one interface so failure handling is uniform:

| Element | Rule |
|:--|:--|
| Call | Outbox-driven job, never inside the posting transaction |
| Timeout | Bounded per adapter; no unbounded HTTP call |
| Retry | Exponential backoff with jitter; classified retryable vs terminal |
| Idempotency | A stable external key per submission (our document id + attempt group) |
| Circuit breaker | Opens after N consecutive failures; the UI shows degraded state, posting continues |
| Dead letter | After the retry budget, the item is parked with its last error and is manually replayable |
| Secrets | Read from the vault per call; never cached in a log or a payload |
| Audit | Submission, response, retry and failure each audited with the correlation id |

### 10.2 GST portal

| Concern | Design |
|:--|:--|
| Channel | GSP/ASP or direct API per the current scheme; the adapter isolates which |
| Credentials | Vault; per-GSTIN; rotated without code change |
| Flow | Generate JSON from the determination set → validate against schema → submit → store acknowledgement → reconcile return status |
| Reconciliation | Filed returns are compared against generated ones; a mismatch is a report, not an automatic resubmission |
| Failure | Portal outage leaves the return generated and queued; nothing is filed twice because the submission key is idempotent |
| Evidence | Response payloads retained immutably — they are the proof of what was filed |

### 10.3 E-invoicing (IRP) and e-way bills

Same contract. The payload is derived from the posted voucher; an IRN, acknowledgement number and signed QR are stored against it. A voucher whose submission failed is visibly `pending` — never silently treated as registered.

### 10.4 Banking

| Integration | Design |
|:--|:--|
| Statement pull | SFTP or API with vault credentials; the file is fingerprinted and deduplicated (§4 of doc 05) |
| Payment files | Bank-specific formats from a declarative template; file generation is audited and the batch is approved before generation |
| Acknowledgements | Stored per batch; an unacknowledged batch is flagged, not assumed paid |
| Credentials | Never embedded in a generated file or a log |

### 10.5 Other systems

Accounting-adjacent systems (CRM, e-commerce, payroll bureaus) connect through the API and webhooks (§9.4), not through bespoke adapters, so every external write passes the same validation. Only statutory and banking channels — which have no alternative interface — receive dedicated adapters.

---

## 11. Platform Security

### 11.1 Desktop (WPF + WebView2)

| Control | Detail |
|:--|:--|
| Local API | Bound to `127.0.0.1` on an ephemeral port with a per-session bearer token handed to WebView2 only |
| WebView2 | Isolated user-data folder; navigation restricted to the app origin; no remote script |
| Database | SQLCipher, key from the OS store, file ACL restricted to the installing user |
| Keys | DPAPI (Windows) / Keychain (macOS); never in the database |
| Updates | Signed binaries; signature verified before apply; rollback retained |
| Single instance | Named mutex; a second launch focuses the first rather than opening a second writer |
| Bridge | A narrow, typed message channel; no `eval`, no arbitrary file paths from the page |

### 11.2 Web

| Control | Detail |
|:--|:--|
| Session | HTTP-only, `Secure`, `SameSite=Lax` cookies for the web shell; tokens not in `localStorage` |
| CSRF | Double-submit token on every state-changing request; same-origin check server-side |
| XSS | Output encoding by default in React; no `dangerouslySetInnerHTML` outside a reviewed allow-list |
| CSP | Strict policy, no `unsafe-inline`; report-only rollout before enforcement |
| Headers | HSTS, `X-Content-Type-Options`, `Referrer-Policy`, frame-ancestors `none` |

### 11.3 Mobile (React Native / Expo)

| Control | Detail |
|:--|:--|
| Storage | Keychain / Keystore for tokens; the offline cache is encrypted with a device-bound key |
| Lock | Biometric or PIN gate on resume; configurable timeout |
| Transport | TLS with pinning; a pin failure blocks sync and reports, rather than silently downgrading |
| Remote revoke | Sign-out everywhere revokes the device family; the app wipes its cache on the next contact |
| Screenshots | Sensitive screens (salary, audit) marked secure where the OS supports it |
| Scope | Mobile is read/approve-first; posting rights are a per-role decision, not a default |

### 11.4 Build and supply chain

| Control | Detail |
|:--|:--|
| Dependencies | Pinned, lockfile committed, vulnerability scan per build, SBOM produced |
| Signing | Binaries and containers signed; the pipeline holds the key, developers do not |
| Secrets in CI | Injected at build, never echoed; a scan fails the build on a secret-shaped string |
| Least privilege | Service accounts scoped to the task; no shared admin credential |

---

## 12. Threat Model

| ID | Boundary | Threat (STRIDE) | Control | Residual |
|:--|:--|:--|:--|:--|
| `T-01` | B1 | Stolen laptop with a signed-in desktop | SQLCipher + OS-store key + idle lock + remote revoke | Data readable if the OS session is also unlocked — accepted, disclosed |
| `T-02` | B1/B2 | Malicious insider with accountant rights alters a posted voucher | Audit chain + reversal-only corrections + separation of duties | Collusion between two privileged users — detection only |
| `T-03` | B4 | Privilege escalation via a crafted API call | Server-side policy evaluator; UI-independent enforcement | None identified |
| `T-04` | B5 | Tenant crossover through a missed filter | Three-layer isolation, composite FKs, property tests | A new raw-SQL query — mitigated by forbidding raw SQL outside a reviewed allow-list |
| `T-05` | B7 | Backup theft | M1 baseline access/integrity controls; customer-controlled backup encryption and signed manifest before protected production use in M13 | Production protection is not accepted until explicit security acceptance |
| `T-06` | B8 | Rogue device writes after takeover | Fencing token; epoch rejection | Loss of unacknowledged local work — by design |
| `T-07` | B8 | Replay of a captured sync batch | `command_id` idempotency + token binding | None identified |
| `T-08` | B6 | Portal credential theft | Vault storage, per-GSTIN scope, rotation, no logging | Compromised operator workstation |
| `T-09` | B6 | Filing the wrong company's data | Return generated only from the scoped determination set; company shown in the payload and the acknowledgement | None identified |
| `T-10` | B9 | Malicious dependency executes in-process | Pinning, SBOM, scanning, signed builds | Zero-day in a transitive package — accepted |
| `T-11` | All | Tampering with the audit trail to hide a change | Append-only triggers, hash chain, signed checkpoints | Full database write access plus key access — out of scope, stated |
| `T-12` | B3 | Malicious content in an imported statement or XML | Schema validation, size limits, no script execution, staged import | Parser vulnerability |
| `T-13` | B4 | Denial of service by a heavy report or import | Rate limits, statement timeouts, report workload isolation | Sustained resource exhaustion — operational |
| `T-14` | B1 | Credential stuffing against local accounts | Argon2id, progressive delay, lockout, optional MFA | Weak user passwords — policy enforced |

### 12.1 Abuse cases that must be tested

1. An accountant exports all salaries of a company they can otherwise read.
2. An integration key is used to read a company it is not scoped to.
3. A restored backup from company A is imported into company B.
4. A captive device replays yesterday's sync batch.
5. An admin deletes an audit row and re-verifies.
6. A statement file is truncated but internally plausible.
7. A user whose role was just reduced continues with an old access token.

---

## 13. Failure Scenarios

| Scenario | Detection | Containment | Recovery | Data loss bound |
|:--|:--|:--|:--|:--|
| Database corruption | Integrity check at startup, checksums | Read-only quarantine | Restore snapshot + log | ≤ 15 min |
| Disk full mid-command | Write error, transaction rollback | Command refused, clear message | Free space, retry | None |
| Crash during migration | Migration marker absent | Live DB untouched | Pre-migration snapshot | None |
| Portal outage | Adapter circuit breaker | Posting continues; queue grows | Auto-retry, replay | None |
| Bank file malformed | Balance/parse validation | Import refused, nothing stored | Re-upload | None |
| Audit chain mismatch | Verification job | Posting blocked for that company | Forensic review; restore from checkpoint | Bounded by checkpoint interval |
| Two sites claim one company | Epoch check | Lower epoch rejected | Refresh checkout | Unacknowledged local work |
| Clock skew | Server seq authoritative | Ordered application | — | None |
| Token theft | Reuse detection on refresh | Family revoked | Re-authenticate | None |
| Restore of wrong backup | M1 integrity/catalog and company-scope checks; M13 also verifies signature and decryption | Refused at staging | Choose correct snapshot | None |

---

## 14. Acceptance Criteria Index

| Group | IDs | Count |
|:--|:--|--:|
| Identity and authorisation | `AC-SEC-01`…`08` | 8 |
| Audit and tamper | `AC-SEC-09`…`12` | 4 |
| Durability | `AC-SEC-13`…`17` | 5 |
| Offline sync | `AC-SYNC-01`…`06` | 6 |
| Integration | `AC-INT-01`…`06` (below) | 6 |

| ID | Criterion |
|:--|:--|
| `AC-INT-01` | XML, API, ODBC and import all enforce the same business rule; changing a rule changes behaviour on all four |
| `AC-INT-02` | Replaying a submission with the same request key files nothing twice and returns the first response |
| `AC-INT-03` | An ODBC key cannot write, on any view, under any grant |
| `AC-INT-04` | A failed portal submission leaves the voucher posted, the item queued and the status visible as pending |
| `AC-INT-05` | An import with one invalid row writes nothing in all-or-nothing mode, and reports the row number |
| `AC-INT-06` | An API key can never hold a permission its creating user lacks |

---

## 15. Traceability and Open Items

| Requirement | Section |
|:--|:--|
| `REQ-SEC-001`…`005` | §1–§5 |
| `REQ-PLT-001`…`016` | §3, §7, §11 |
| `REQ-IOX-001`…`009` | §9.1–9.3 |
| `REQ-API-001`…`003` | §9.4 |
| `REQ-DMG-001`…`005` | §8 |
| `REQ-MOB-001`…`002` | §11.3 |
| `NFR-SEC-01`…`03` | §1, §4, §5, §12 |
| `NFR-DAT-01`…`05` | §6, §7, §8 |
| `AD-04`…`AD-12` | throughout |
| `AD-28`, `AD-31` | §4, §8, §12 |

| # | Open item | Default |
|:--|:--|:--|
| `S-02` | MFA mandatory for which roles | `tax.file_return`, `admin.*` in multi-user installs |
| `S-03` | Audit retention minimum | parameter `STAT.RETENTION.AUDIT`, `draft` |
| `S-04` | Checkout validity window and renewal policy | 90-day `offline_window`, renewable online; read-only for new documents at expiry, never auto-posting |
| `S-05` | Whether mobile may post vouchers | approve-only by default |
| `S-06` | GSP vs direct portal channel | adapter-selected, not architectural |

`D-07`/`S-01` key-custody alternatives are resolved by owner-approved `AD-28/31`: customer-controlled offline recovery, no universal master password and no mandatory vendor escrow. Production protection remains gated on M13 implementation and explicit security acceptance. "Tally-style" describes usability only; no proprietary internal behavior is asserted.

---

*End of `FINVIA-PHASE3.3-SECURITY-v1.0`. Controls are specified; penetration testing and independent review remain implementation gates.*
