# Finvia — Phase 3.8: Architecture Decisions Addendum

**Document ID**: `FINVIA-PHASE3.8-ADDENDUM-v1.0`
**Date**: 30 November 2026
**Status**: **AUTHORITATIVE.** Resolves the remaining Phase 3 architecture conflicts and supersedes the specific clauses listed in §14.1. Final architecture approval is requested against this document together with `01`–`07`.
**Inputs**: `PROJECT-HANDOVER.md`; `01-REQUIREMENTS-BASELINE.md` v1.1 (frozen); `02-SYSTEM-ARCHITECTURE.md`; `03-DATABASE-DESIGN.md`; `04-CORE-ENGINE-DESIGN.md`; `05-STATUTORY-BANKING-PAYROLL.md`; `06-SECURITY-SYNC-INTEGRATIONS.md`; `07-DEVELOPMENT-ROADMAP.md`; `TESTING-STRATEGY.md`; `FEATURE-REGISTRY.md`; `docs/phase2-research/RESEARCH-CHECKPOINT-FINAL.md`; `docs/phase2-research/evidence_xml_verification_20261130/VERIFICATION-REPORT.md`; `docs/phase2-research/evidence_xml_verification_20261130/FEATURE-REGISTRY-SUPPLEMENT.md`.

**Scope discipline.** This document adds no requirement, removes no requirement, changes no approved technology, reopens no Tally research, starts no Tally operation, touches no company data, and writes no application code. It closes architecture questions that the Phase 3 documents left contradictory or underspecified. Where an earlier document says something different, this document says so explicitly and states the replacement; it never leaves a reader to infer which text wins.

---

## 0. Authority, Method and Conflict Register

### 0.1 Precedence

| Rank | Document | Authority |
|--:|:--|:--|
| 1 | `01-REQUIREMENTS-BASELINE.md` v1.1 | Requirement identifiers, states and acceptance criteria. **Frozen.** This addendum may not contradict it; it corrects arithmetic in the *derived* counts other documents quote from it (§5). |
| 2 | `08-ARCHITECTURE-DECISIONS-ADDENDUM.md` (this document) | Resolution of conflicting architecture decisions. Wins over 02–07 and over `TESTING-STRATEGY.md` wherever they differ. |
| 3 | `02`, `04`, `05`, `06`, `07` | Architecture, engine, statutory, security and delivery design, except where superseded here. |
| 4 | `03-DATABASE-DESIGN.md` | The physical schema contract. Remains authoritative for tables, columns and indexes **except** the clauses this document supersedes (§1.2, §2, §3, §8, §13); those are amendments its owner must apply, and until then this document governs. |
| 5 | `TESTING-STRATEGY.md` | Test levels, fixtures and coverage floors. Superseded only on gate identifiers and on tolerance (§4.4, §5.3). |

A conflict with a *higher* rank is a defect in the lower document and is fixed there; a conflict among documents of the same rank is fixed here.

### 0.2 Why this document exists

Phase 3 produced six design documents of high quality and one property that a statutory ledger cannot tolerate: **decisions that disagree with each other in ways a developer would resolve silently and differently on two different days.** The fifteen conflicts below were found by reading the documents against each other and against the frozen research, not by re-deriving any approved arithmetic. Each is settled once, in one place, with the consequence stated.

### 0.3 Conflict register

| ID | Conflict | Where it appears | Resolved in |
|:--|:--|:--|:--|
| `C-01` | Money is "TEXT via value converter" on SQLite, which has no numeric ordering or aggregation; `ORDER BY` sorts lexicographically and `SUM()` coerces to floating point. Two documents also claim this is "exact decimal". | 02 §5.1, 03 §3.2 (rows 44–47), 03 §17.2 | §1 |
| `C-02` | PostgreSQL row-level security is "optional", or "enabled on hosted deployments", while the system architecture requires `FORCE ROW LEVEL SECURITY` on every tenant table. | 03 §17.1, 06 §3.6 vs 02 §9.4 | §2 |
| `C-03` | Isolation is "three layers" in one document and "six layers" in another, with different third layers. | 06 §3.1 vs 02 §9.4 | §2.1 |
| `C-04` | Offline checkout is modelled as an entity-level `locked_until_utc` expiry lock, while the architecture requires a company-level durable grant with an epoch. | 03 §4.7 vs 02 §8.1/§8.4, 06 §6.2 | §3 |
| `C-05` | "Lease holder" vocabulary and the code `COMPANY_NOT_LEASED_HERE` survive after the lease model was withdrawn. | 06 §6.1 | §3.6 |
| `C-06` | Posted amounts are compared with a ±0.0001 tolerance, while the engine requires exact equality at 4 decimals. | `TESTING-STRATEGY` §1.3 vs 04 §2.2/§3.1 | §4 |
| `C-07` | Non-functional requirement count is quoted as 26 in four documents; `01` contains 27 distinct `NFR-` identifiers. | 01 change log, 02 header, 07 header, `TESTING-STRATEGY` §1.3 | §5.1 |
| `C-08` | `IG-01`…`IG-05` and `AG-01`…`AG-03` mean one thing in the baseline and a different thing in the roadmap and security document. | 01 §8.4 vs 07 §7.2, 06 header/§7 | §5.2 |
| `C-09` | Legacy `G1`…`G6` gate aliases are declared as "6" and "15 gates", but only `G1`–`G3` are defined and `G6` is used for a different gate than `IG-04`. | `TESTING-STRATEGY` §2, §6.3, §1.3 | §5.3 |
| `C-10` | Primary keys are `bigint identity` in the schema design and ULID-in-the-domain in the architecture; offline creation and replay idempotency depend on the latter. | 03 §3.1 vs 02 §5.2 | §5.4 |
| `C-11` | All import batches (including master data) live in `bnk_import_batch`, owned by Banking, while the architecture places staged import under Data Management. | 03 §11.5/§16 vs 02 §7.6 | §8.1 |
| `C-12` | Native ODBC is presented as a delivered capability, while the frozen research records it as unregisterable without host driver modification and therefore unverified. | 06 §9.2, 07 M12 vs checkpoint §2, verification report §4 | §11 |
| `C-13` | The sync acceptance index claims 6 criteria while the section defines 9. | 06 §14 vs 06 §6.8 | §5.5 |
| `C-14` | Design gates `DG-02`/`DG-03`/`DG-04` are "open" in the architecture document, "closed" in the roadmap, and "closed for the model, open for values" in the statutory document. | 02 §13.1 vs 07 §0.1 vs 05 §8 | §5.2 |
| `C-15` | Tally `<ALTERID>` is described as an internal local counter that must not be trusted as a change watermark, yet no independent change log exists for the sync cursor. | checkpoint §2, supplement §2 vs 06 §6.3 | §13 |

### 0.4 Decision index

| ID | Decision | Item |
|:--|:--|:--|
| `AD-15` | Money, quantity, rate and FX amount are stored as **scaled 64-bit integers on SQLite** and native `numeric` on PostgreSQL, over a single portable domain enforced by `CHECK` on both providers. | 1 |
| `AD-16` | Company isolation is a **database property**: `FORCE ROW LEVEL SECURITY` is mandatory on every PostgreSQL tenant table, triggers are mandatory on SQLite, and both are verified from the catalog in the build. | 2 |
| `AD-17` | A company is writable at exactly one site under a **durable, company-level checkout grant with an increasing epoch**, a 90-day offline window, a break-glass takeover, and a quarantined recovery path that never auto-posts. | 3 |
| `AD-18` | Posted financial amounts compare by **exact equality** on canonical 4-decimal values; no epsilon, no tolerance, no float, and one rounding register. | 4 |
| `AD-19` | The identifier and gate registers are canonical: 210 functional + 3 constraint + 27 non-functional requirements, and `DG-01…07` / `IG-01…07` / `AG-01…06`. | 5 |
| `AD-20` | Dependencies are **exactly pinned** with committed lock files, and the licence allowlist excludes reciprocal, revenue-gated and source-available licences. | 6 |
| `AD-21` | No statutory parameter is activatable without a **signed, per-domain verification record**; the product refuses at activation rather than computing silently. | 7 |
| `AD-22` | Import is staged in a **Data-Management-owned batch with a row-level quarantine**, corrected in place, and retried as a new validated batch. | 8 |
| `AD-23` | Duplicate handling resolves by **explicit natural key with three outcomes**; there is no upsert, and no idempotency is ever inferred from content, filename or an external identifier. | 9 |
| `AD-24` | Payroll prorates on **paid days ÷ calendar days within one complete calendar month**, and rounds **each pay head to currency precision before summing**. | 10 |
| `AD-25` | **XML-over-HTTP and a read-only SQL-over-HTTP endpoint** are the supported integration surfaces; native ODBC remains a separate, unverified, unclaimed capability. | 11 |
| `AD-26` | Banking reconciliation is computed by Finvia from first principles, with stated signs, and every research limitation is carried as an explicit, withheld claim. | 12 |
| `AD-27` | Synchronisation uses an **independent, company-scoped, hash-chained change log**; `<ALTERID>` is stored as an opaque attribute with no ordering semantics. | 13 |
| `AD-28` | M1 finalizes the security and backup-protection architecture; M13 implements production Vault encryption, encrypted backups and signed manifests, after explicit security acceptance. | 15 |
| `AD-29` | Historical audit anomalies and their evidence are preserved; current technical acceptance uses independent clean fixtures, with customer-facing repair and reconciliation in M13. | 16 |
| `AD-30` | Reviewed M1 coverage floors remain; critical engines and defined scenarios receive explicit coverage, testing-method and staged-performance gates. | 17 |
| `AD-31` | Company authentication, permissions, optional Finvia Vault and backup encryption are separate controls using customer-controlled credentials and offline recovery. | 18 |
| `AD-32` | Source hosting is private and owner-controlled; hosted CI is isolated, separately evidenced and never runs on the owner's main PC. | 19 |
| `AD-33` | Owner-approved M1 disposition for specialized hosted PostgreSQL recovery; local-plus-hosted replacement assurance is closure-only, with hosted recovery still required before production release. | 20 |

---

## 1. Exact Money on SQLite (`AD-15`)

### 1.1 The defect this closes

`03-DATABASE-DESIGN.md` §3.2 specifies SQLite money as "`decimal(19,4)` stored as TEXT via a value converter; no `REAL`". The intent — never use binary floating point — is right. The mechanism is not exact, and it fails in four silent ways that reach a statutory report:

| Operation | What TEXT storage actually does | Consequence |
|:--|:--|:--|
| `ORDER BY amount` | Lexicographic string order: `"1000.0000" < "900.0000"` | Ageing and top-N reports list the wrong items first |
| `WHERE amount > 0` | String comparison, so `"1000.0000" > "0.0000"` is true but `"-1.0000" > "0.0000"` is also true | Sign filters silently include credits |
| `SUM(amount)` | TEXT is coerced to a numeric value, and a value that is not an integer becomes REAL | Aggregates drift into binary floating point — the exact failure the rule forbids |
| `MIN`/`MAX` | String order | Wrong extremes on every statement |
| Index scan | A text B-tree | Range predicates cannot use a numeric index |

A value converter makes this worse, not better: it maps the CLR `decimal` to a `string`, so EF Core no longer sees a numeric property and does not apply its own SQLite decimal translations.

### 1.2 Decision

**Money is stored as a scaled 64-bit integer on SQLite and as native `numeric` on PostgreSQL, behind one CLR value type, over one portable domain.**

| Kind | CLR | PostgreSQL | SQLite | Scale |
|:--|:--|:--|:--|--:|
| Money (base-currency amount) | `Money4` wrapping `decimal` | `numeric(19,4)` | `INTEGER` minor units, `×10^4` | 4 |
| Quantity | `Qty4` wrapping `decimal` | `numeric(19,4)` | `INTEGER`, `×10^4` | 4 |
| Unit rate | `Rate6` | `numeric(9,6)` | `INTEGER`, `×10^6` | 6 |
| Tax / statutory percentage | `Rate6` | `numeric(9,6)` | `INTEGER`, `×10^6` | 6 |
| FX rate | `FxRate8` | `numeric(19,8)` | `INTEGER`, `×10^8` | 8 |

Column naming is explicit about the unit so no reader can mistake it: `amount_minor`, `quantity_minor`, `rate_micro`, `fx_rate_nano` on SQLite; the same column names carry `numeric` on PostgreSQL. One name, two physical types, resolved in `Finvia.Persistence/Providers/` — never in domain code.

**Why an integer and not "native EF decimal".** EF Core's SQLite provider does translate `decimal` comparison, ordering, arithmetic and aggregates to registered functions and an `EF_DECIMAL` collation. That correctness is **connection-scoped and EF-scoped**: raw SQL, a view, the read-only SQL endpoint, a BI tool, a backup verifier or a support engineer's client all see un-collated TEXT and get the failures in §1.1. The SQL endpoint cannot reproduce a connection-registered collation, so the one surface `REQ-IOX-006` exists to serve would be the least exact. An integer has no collation, no translation and no per-connection state: its order, equality and sum are the same for every reader.

**The trade, stated.** SQL-side decimal arithmetic is impossible. That is acceptable because Finvia already forbids business arithmetic in SQL (§1.3). Division is the only real loss, and no posted figure needs it.

### 1.3 Arithmetic rules

1. **All arithmetic happens in .NET `decimal`**, inside the value types, with the rounding register of §4.2. No `+`, `-`, `*` or `/` on a money column appears in SQL, a view, a trigger or a report query; an architecture test scans migrations, views and raw SQL for arithmetic on the four suffixed columns.
2. **`AVG` on money is forbidden.** Average cost, average realisation and ageing averages are computed as `SUM(...) / COUNT(...)` in `decimal` with an explicit rounding point. `AVG` on an integer column returns a REAL in SQLite and a `numeric` with unbounded scale in PostgreSQL — two different wrong answers.
3. **Conversion happens at the boundary.** Read: integer → `decimal` → divide by the scale factor → `Money4`. Write: `Money4` → scale → `checked` integer. The divide and multiply are exact for scale factors that are powers of ten within `decimal`'s 28-digit range, which 10^4, 10^6 and 10^8 all are.
4. **Multiplication order is fixed.** `amount × rate` multiplies the unscaled integers in `decimal`, then scales once and rounds once (R5 of §4.2). Never multiply two already-rounded money values.
5. **`checked` everywhere.** Every cast to the integer form uses `checked` and every value type validates its own range on construction, so an out-of-domain value cannot exist in memory, let alone reach a column.

### 1.4 The portable domain and overflow

`numeric(19,4)` holds 15 integer digits, so its maximum is `999 999 999 999 999.9999`. Scaled by 10^4 that is `9 999 999 999 999 999 999` — larger than `long.MaxValue` (`9 223 372 036 854 775 807`). The two providers therefore **cannot** share the full `numeric(19,4)` range, and a design that pretends otherwise is an overflow defect waiting for a large consolidation entry.

| Limit | Value | Basis |
|:--|--:|:--|
| Portable money maximum | **922 337 203 685 477.5807** | `long.MaxValue / 10^4` |
| Portable money minimum | **−922 337 203 685 477.5807** | `−(long.MaxValue / 10^4)`, symmetric so the `CHECK` is one range |
| Portable quantity maximum | 922 337 203 685 477.5807 | same |
| Portable FX rate maximum | 92 233 720 368.54775807 | `long.MaxValue / 10^8` |
| Portable rate maximum | 999.999999 | `numeric(9,6)`, 10^6 scale, 9 digits |

The portable cap is ₹922 337 203 685 477.5807 per value. No plausible single posting approaches it: a company with ₹10 000 crore of annual revenue books ₹100 000 000 000.0000 in a year, which is under a ten-thousandth of the cap. What the cap buys is that **both providers accept exactly the same set of values**, which is what `NFR-DAT-01` means by identical semantics.

| Guard | Mechanism |
|:--|:--|
| Column range | `CHECK (amount_minor BETWEEN -9223372036854775807 AND 9223372036854775807)` on SQLite; `CHECK (amount BETWEEN -922337203685477.5807 AND 922337203685477.5807)` on PostgreSQL — the same set |
| Construction | `Money4.FromDecimal` throws `MONEY_OUT_OF_RANGE` with the value and the field name |
| Intermediate overflow | `decimal` has ~28 significant digits, so `quantity × rate` on domain-valid values cannot overflow `decimal`; the result is range-checked before it becomes a `Money4` |
| Aggregate overflow | SQLite `sum()` over INTEGER inputs raises `integer overflow` rather than silently widening to REAL. A `SUM` that overflows is not a wrong answer, it is a refusal; the aggregation service re-runs that aggregate in streaming `decimal` and returns an exact total. PostgreSQL `sum(numeric)` cannot overflow. |
| Behaviour pinning | Conformance test `T-MONEY-07` asserts the SQLite overflow behaviour on the pinned engine version. If a SQLite release changes it, that test fails and the aggregate path is revisited — the risk is pinned to a failing test, not to documentation. |
| Sign of zero | `-0.0000` normalises to `0.0000` at construction. `0` and `-0` are the same integer, and a `-0.0000` that survives into a printed statement is a credibility defect. |

### 1.5 Comparison, sorting and equality

- **Equality** of two `Money4` values is integer equality of their minor units. `1.5000` and `1.5000` are equal; `1.5000` and `1.50000` cannot both exist, because construction is at a fixed scale.
- **`decimal` is never used as a dictionary key, a hash input, a group-by key or a set member.** `1.5m == 1.50m` is true while their hash codes differ, so a `HashSet<decimal>` silently holds two "equal" values and a `Dictionary` misses. Keys use `Money4`, whose `GetHashCode` is the integer's.
- **Sorting** is integer ordering on every provider and every reader, including the SQL endpoint, exports and BI.
- **String comparison of an amount never occurs** outside presentation, and presentation formats with the invariant culture (`0.0000`), never a locale-dependent thousands separator, so a CSV export cannot be re-imported as a different number.
- **`decimal` ↔ `double` conversion is banned** in the financial path by the same architecture test that bans `double` fields; a JSON contract carries money as a **string** with 4 decimals, not a JSON number, because a JSON parser that yields a `double` reintroduces the whole class of defect at the API boundary.

### 1.6 Cross-provider conformance obligations

| Test | Assertion |
|:--|:--|
| `T-MONEY-01` | The same 2 000-value fixture (negatives, zero, scale-edge values, domain limits) round-trips identically on SQLite and PostgreSQL |
| `T-MONEY-02` | `ORDER BY amount_minor` returns the numerically sorted sequence on both providers, including mixed signs and magnitudes above 10^6 |
| `T-MONEY-03` | `SUM` over 100 000 rows equals an independently computed `decimal` total exactly on both providers |
| `T-MONEY-04` | `MIN`/`MAX` return the numeric extremes on both providers |
| `T-MONEY-05` | A value one unit above the portable maximum is refused by the `CHECK` on both providers, with the same error code |
| `T-MONEY-06` | A raw `SELECT` through the read-only SQL endpoint orders and aggregates correctly without any EF involvement |
| `T-MONEY-07` | SQLite integer-aggregate overflow raises rather than widening (behaviour pin, §1.4) |
| `T-MONEY-08` | `-0.0000` stored and read back is `0.0000`; the printed statement shows no negative zero |

---

## 2. Mandatory Company Isolation and Row-Level Security (`AD-16`)

### 2.1 One layer model, six layers deep

`06` §3.1 describes three layers; `02` §9.4 describes six. The six are canonical, and `06` §3.1's three are the first three of them. The reason the count matters is that layers 1 and 2 are **code**, and code is exactly what fails when a developer writes a new query, a hand-written migration or a support script.

| Layer | Mechanism | Survives a wrong query? |
|:--|:--|:--|
| 1 — Session | `company_id` fixed in the session/token; switching re-issues the token | no |
| 2 — Query | EF global query filter; a query without an ambient scope throws in **all** environments | no |
| 3 — Structure | `company_id NOT NULL` + non-empty `CHECK`; PK `(company_id, id)`; every FK composite and carrying `company_id`; per-company (not global) uniqueness; indexes led by `company_id` | **yes** |
| 4 — Guard | PostgreSQL: `FORCE ROW LEVEL SECURITY` with a policy on every tenant table. SQLite: `BEFORE INSERT/UPDATE` triggers rejecting a child whose parent is in another company | **yes** |
| 5 — Privilege | Runtime role: no `BYPASSRLS`, no `SUPERUSER`, no DDL, no `TRUNCATE`/`DROP` on tenant tables, and **not the table owner** | yes |
| 6 — Verification | Catalog test + isolation suite + direct-SQL attempts; any gap fails the build | yes |

### 2.2 Decision: RLS is mandatory, not optional

**Supersedes** `03` §17.1 ("Optional PostgreSQL RLS policies as defence-in-depth; default enforcement remains application-side") and `06` §3.6's qualifier ("RLS enabled on hosted deployments").

Row-level security is **mandatory on every PostgreSQL deployment**, including a single-server on-premises installation with one company. There is no hosted/on-premises split, no per-customer switch and no configuration flag that disables it. The reasons the "optional" framing was wrong:

1. **An optional control is an untested control.** A deployment that never enabled RLS never proved its policies were correct, so the first customer who needs them receives an untested feature.
2. **The multi-company database is the default** (`AD-04`), so the on-premises single-server installation that holds five companies is the common case, not the exception.
3. **`NFR-DAT-01` requires identical semantics.** SQLite cannot have RLS, so its trigger is mandatory; making PostgreSQL's equivalent optional would mean the stronger provider is the weaker guarantee.
4. **The threat is the application's own login.** A support engineer with a database client, a reporting query copied from a wiki, or a migration that forgets a predicate are all executed by the same role the application uses. Only a policy binds that role.

### 2.3 The PostgreSQL policy set

| Requirement | Rule |
|:--|:--|
| Enable and force | `ALTER TABLE <t> ENABLE ROW LEVEL SECURITY; ALTER TABLE <t> FORCE ROW LEVEL SECURITY;` — `FORCE` so the owner is not silently exempt |
| Policy shape | `CREATE POLICY <t>_company ON <t> USING (company_id = current_setting('app.company_id', true)) WITH CHECK (company_id = current_setting('app.company_id', true));` |
| Missing scope | `current_setting(..., true)` returns NULL when unset, so the predicate is NULL: reads return no rows and writes fail the `WITH CHECK`. A missing scope is a **denial**, never a wildcard |
| Scope source | `SET LOCAL app.company_id = '<ulid>'` inside the transaction, from the resolved token scope, never from a request body, header or query parameter |
| Pooling | `SET LOCAL` is transaction-scoped, so PgBouncer in transaction mode is safe. Session-level `SET` is forbidden: it leaks across pooled requests |
| Roles | `finvia_owner` owns the schema and runs migrations; `finvia_app` is the runtime role, owns nothing, has `BYPASSRLS` unset; `finvia_report` has `SELECT` on `v_*` only |
| Consolidation | The only multi-company read is the audited consolidation façade, which runs under a separate role whose policy enumerates the authorised companies. It never sets a wildcard, and every use writes an audit event |
| Migrations | A migration that creates a tenant table without its policy is refused by the migration harness, not merely by review |

### 2.4 Verification that fails the build

| Check | Fails when |
|:--|:--|
| Catalog policy check | Any table with a `company_id` column has RLS disabled, lacks `FORCE`, or has no policy |
| Role check | The runtime role is a superuser, has `BYPASSRLS`, owns a tenant table, or holds DDL on the schema |
| Direct-SQL check | A query issued as `finvia_app` with `company_id = '<other company>'` in the predicate returns one row or writes one row |
| Unset-scope check | A transaction with no `app.company_id` reads zero rows and cannot insert — proving NULL is a denial, not a bypass |
| Pooled-leak check | A new transaction on a reused connection reads zero rows before it sets its own scope |
| SQLite trigger check | An insert of a voucher line referencing another company's voucher fails at the trigger, and the trigger's absence fails company-database startup |
| View check | No `v_*` view joins across companies, and every view carries the scope predicate |

### 2.5 SQLite, where there is no RLS

SQLite gets the same guarantees by different means, and the difference is documented rather than glossed: composite foreign keys make a cross-company reference **unstorable**; `BEFORE INSERT/UPDATE` triggers reject a row whose parent is elsewhere even when foreign keys are disabled by a client; `PRAGMA foreign_keys=ON` is set on every connection by the connection factory, not by the caller; and the absence of the expected trigger set on a company file is a **startup failure**, because a company database that can serve cross-company rows is not a company database.

---

## 3. Checkout, Fencing, Expiry, Takeover and Divergent Recovery (`AD-17`)

### 3.1 Granularity is the company, not the entity

**Supersedes** `03` §4.7, which models checkout per entity with a `locked_until_utc` expiry lock and calls the mechanism "a fencing mechanism". That model cannot deliver `AD-07`: locking individual rows lets two sites hold the same company writable on different rows, which is multi-master with extra steps, and a lock that expires by a timer either blocks lawful work (short timer) or stops protecting anything (long timer).

The mutable unit of authority is **one company**. A site checks out a company, not a voucher, not a ledger, not a fiscal year. A site may hold several companies; an installation may hold dozens.

### 3.2 The grant

```
plt_checkout
  company_id            char(26)  not null
  checkout_id           char(26)  not null   -- ULID, the grant identity
  holder_site_id        char(26)  not null
  holder_device_id      char(26)  not null
  epoch                 bigint    not null   -- fencing token, per company, monotonic
  granted_at            timestamptz not null
  valid_until           timestamptz not null -- granted_at + offline_window
  offline_window_days   smallint  not null   -- parameter, default 90
  state                 text      not null   -- active | superseded | revoked | expired
  released_at           timestamptz null
  superseded_by         char(26)  null       -- checkout_id of the successor
  reason_code           text      null       -- release | takeover | lost_device | admin
  granted_by_user_id    char(26)  not null
  signature             bytea     not null   -- device-held copy is signed by the installation key
```

| Invariant | Enforcement |
|:--|:--|
| At most one `active` grant per company | Partial unique index on `(company_id) WHERE state = 'active'` |
| Two grants never share an epoch | Unique index on `(company_id, epoch)` |
| Epoch only increases | The issue path reads the company's epoch counter `FOR UPDATE`, writes `epoch + 1`, and the unique index makes a lost race a constraint violation rather than a duplicate authority |
| A grant is never edited into another grant | `checkout_id`, `epoch`, `holder_site_id` and `granted_at` are immutable; only `state`, `valid_until`, `released_at`, `superseded_by` and `reason_code` change, each through a named command |
| A device can prove its grant offline | The device stores the grant row plus the installation signature; it verifies the signature locally before opening the company writable |

### 3.3 Fencing at replay

Every offline command carries `(checkout_id, epoch, base_sequence)` and is written to `plt_operation_log` in the same transaction as the command.

On replay the server, inside the replay transaction:

1. Loads the company's current epoch.
2. Rejects the command if `epoch < current_epoch` → `CHECKOUT_FENCED`, applying nothing, preserving the log entry and returning the current epoch.
3. Rejects if `checkout_id` is not the active grant for that epoch → `CHECKOUT_SUPERSEDED`.
4. Otherwise replays through the **same command pipeline** as a live command — same validation, same idempotency, same audit.

The check is on the **command**, not on a timer. A device that was suspended for a week, or whose clock is wrong, or that reconnected after a takeover, presents work that is refused and preserved — it can never overwrite the current holder's ledger, because the server never trusts the device's belief about its own authority.

### 3.4 Expiry

| Moment | Behaviour |
|:--|:--|
| Before `valid_until` | Full local read/write with **no server contact whatsoever**. No heartbeat, no keep-alive, no ping |
| 7 days before | Warning banner and an operator notification. A warning is a courtesy, not a permission |
| At `valid_until` | Read-only for **new documents** (`CHECKOUT_EXPIRED_READ_ONLY`). Edits to existing unsynced drafts are still accepted, so an accountant mid-correction loses nothing |
| After `valid_until` | Export of the operation log and of a recovery workbook is always available, offline, with no server |

**Renewal requires the server.** Extending `valid_until` is an online operation and does not change the epoch, so renewal is not a re-election. A site that has already passed `valid_until` cannot renew itself offline and must re-check out when it reconnects — a new epoch, because time has passed during which another site could lawfully have taken the company. Nothing is deleted in that transition: the superseded log remains and §3.7 applies.

There is **no grace period on document creation**, because a grace period is just a longer window with a misleading name. The window is a parameter (`S-04`), default 90 days, and its value is recorded on the grant so a later change of policy does not retroactively invalidate a grant already issued.

### 3.5 Emergency takeover (break-glass)

A business does not stop because a laptop is at the bottom of a river. Takeover is a first-class, audited operation, not a support script.

| Element | Rule |
|:--|:--|
| Permission | `plat.company.takeover`, separate from checkout and never a role default |
| Authentication | MFA required for this permission (`S-02` extends to it); re-authentication within the session |
| Preconditions | (a) the caller is not the current holder, or (b) the current holder is explicitly reported as unreachable and the caller acknowledges the consequence: the previous holder's unsynced work will be fenced |
| Effect | `epoch + 1`; previous grant → `superseded` with `superseded_by`; new active grant issued; a `CHECKOUT_TAKEOVER` audit event records both checkout ids, both devices, the operator, the reason text and the acknowledgement |
| Notification | Every user of the superseded site receives an in-app and email notice naming the takeover time, the operator and the recovery route |
| Rate limit | One takeover per company per hour; a second requires an owner-role caller and writes a distinct audit event |
| Data effect | **None on the previous holder's local data.** Nothing is deleted, nothing is remotely wiped, nothing is overwritten. The device keeps its ledger and its log and is fenced only at replay |
| Irreversibility | A takeover cannot be "undone"; restoring the previous holder requires a fresh checkout, which issues a further epoch |

**What takeover cannot do.** It cannot rescue work that the previous holder has not yet synced, and it must not pretend to. The recovery path is §3.7, performed by a human, with a proposal for each item. A system that silently replayed a superseded site's work under a new epoch would be a system that let two accountants post conflicting entries to one ledger and then chose one by accident.

### 3.6 Vocabulary and error codes

**Supersedes** `06` §6.1's "Lease holder" role table and the code `COMPANY_NOT_LEASED_HERE`. A lease is exactly the short-lived mechanism §8.4 of doc 02 rejects; keeping its vocabulary invites its reintroduction.

| Code | Meaning | HTTP / surface |
|:--|:--|:--|
| `COMPANY_NOT_CHECKED_OUT` | This site holds no grant for the company | 409 on every write surface |
| `CHECKOUT_FENCED` | The command's epoch is below the company's current epoch | 409, command preserved |
| `CHECKOUT_SUPERSEDED` | The checkout id is not the active grant for that epoch | 409, command preserved |
| `CHECKOUT_EXPIRED_READ_ONLY` | Past `valid_until`; new documents refused, drafts editable | 409 with the expiry timestamp |
| `CHECKOUT_REQUIRES_ONLINE_RENEWAL` | A renewal was attempted offline or after expiry | 409 |
| `CHECKOUT_TAKEOVER_DENIED` | Precondition, permission or rate limit not met | 403 |

### 3.7 Divergent offline data recovery

This is the case the design must survive without lying: a site posted for three weeks, a takeover happened, and its work is now fenced. Nothing is lost, and nothing is applied automatically.

**Process.**

1. **Preserve.** The fenced `plt_operation_log` entries are immutable and retained for the audit retention period (7 years). They are evidence, not a queue.
2. **Classify.** Each fenced command is classified into exactly one of six outcomes, by the server, at replay time, with a stated reason:

| Class | Condition | Proposed recovery |
|:--|:--|:--|
| `APPEND_SAFE` | No master the command references has changed; no unique key collides; the period is open | Re-submit as a **new command** under the current epoch, same business content, new `command_id`, provenance `recovered_from` |
| `REFERENCE_CHANGED` | A referenced master was altered, deactivated or merged on the server | The operator chooses the current master; the command is then re-validated and re-submitted |
| `NUMBER_COLLISION` | The document number was allocated on the server in the meantime | Renumber on re-submission; the document keeps its business identity, not its provisional number |
| `PERIOD_LOCKED` | The voucher date falls in a period closed on the server | Post into an open period as a fresh entry, or record as a reversal with an explanatory narration — the operator decides, and the decision is recorded |
| `ALREADY_POSTED` | The same economic document already exists on the server (same party, amount, date, reference) | Discard with evidence; the operator acknowledges that the document is already in the ledger |
| `REJECTED_BY_RULE` | The command now violates a business rule (e.g. a balance check, a credit limit, a negative-stock policy) | Surfaced with the rule and the failing figures; corrected and re-submitted, or abandoned with a reason |

3. **Propose, never apply.** The server generates a *recovery workbook* — one row per fenced command, its class, the proposed new command, and the exact differences from the original. It is exportable (JSON and CSV) and importable at any site holding the current epoch, so recovery works even when the original device is gone.
4. **Acknowledge per item.** Nothing is re-submitted in bulk. Each row requires an explicit operator decision; a "recover all safe items" action is permitted only for `APPEND_SAFE` rows, and it still writes one audit event per command.
5. **Provenance is permanent.** A recovered command carries `recovery_batch_id`, the original `command_id`, the original `checkout_id` and `epoch` in its audit delta, so a later reviewer can see that this entry arrived late and why.
6. **No auto-post, ever.** There is no timer, no background job and no configuration flag that promotes a fenced command. A recovered entry exists only because a human decision created it under the current authority.

### 3.8 Clock trust

Fencing decisions never consult a device clock. `valid_until` is issued and signed by the server; the device enforces it locally so the accountant sees the correct state, and a device with a rolled-back clock can therefore keep writing past its window. That is an accepted, bounded risk: the server fences at replay whatever the device believed, so the worst outcome is refused-and-recoverable work, never a corrupted ledger or a second authority. No `base_sequence`, ordering or conflict decision uses a device timestamp; ordering is by server `seq` (`AD-27`).

### 3.9 Acceptance criteria

| ID | Criterion |
|:--|:--|
| `AC-SYNC-10` | A takeover bumps the epoch, notifies the previous holder, and every command from the previous grant is `CHECKOUT_FENCED` with nothing applied and nothing deleted |
| `AC-SYNC-11` | At `valid_until` a site refuses new documents, still accepts edits to unsynced drafts, and can export its log offline |
| `AC-SYNC-12` | Two concurrent checkout attempts produce exactly one `active` grant; the loser receives a constraint failure, never a second grant |
| `AC-SYNC-13` | A recovery workbook classifies every fenced command into exactly one class, and no class is applied without a per-item acknowledgement |
| `AC-SYNC-14` | A recovered command carries `recovery_batch_id` and the original `(checkout_id, epoch, command_id)` in its audit delta |

---

## 4. Exact Equality and One Rounding Register (`AD-18`)

### 4.1 Definition of equality

Two posted financial amounts are equal **if and only if** their canonical 4-decimal minor-unit integers are equal. There is no epsilon, no tolerance, no "close enough", and no comparison of rounded display values.

| Assertion | Exact form |
|:--|:--|
| Voucher balances | `Σ(debit minor) − Σ(credit minor) = 0` exactly |
| Trial balance | `Σ debit = Σ credit` exactly; a difference is a defect, never a rounding artefact |
| Statement ties to trial balance | Difference `= 0` exactly |
| Reconciliation | `balance_per_bank = balance_per_books + unpresented − uncredited ± adjustments` exactly |
| Statutory total | Equals the sum of its determinations exactly, or the residual is on the rounding line (R4) |
| Payroll | `net + employee deductions = gross` exactly, and `gross = Σ pay heads` exactly |

A tolerance is an admission that the arithmetic is not understood. Where a difference exists, the product must show it, not hide it behind a threshold: a trial balance that "ties within 0.0001" is a trial balance that does not tie.

### 4.2 The rounding register (normative, single source)

`04` §2.2 defines R1–R6; `05` §1.4 adds statutory rounding. The register is consolidated here and nothing else may define rounding.

| Rule | Statement | Applies to |
|:--|:--|:--|
| **R1** | Round once, at the line, to 4 decimals; sum the rounded values and never re-round the sum | Tax lines, valuation, discount allocation, FX translation |
| **R2** | Mode is `MidpointRounding.ToEven` (banker's): `0.00005 → 0.0000`, `0.00015 → 0.0002` | Every R1/R5 rounding |
| **R3** | Tax is computed per line **per component** at its own rate, then summed by component; never on a summed taxable value | CGST, SGST, IGST, cess, TDS, TCS |
| **R4** | A residual created by an external requirement (a form-mandated total, a document-level discount) posts to an explicit rounding line against the designated ledger; the voucher still balances to 0 | GST returns, invoice totals, FX |
| **R5** | Currency conversion rounds once, when the base-currency amount is produced; the residual goes to the same rounding line | Multi-currency |
| **R6** | Display rounding is presentation only; a 2-decimal display never writes back | Every screen, every print |
| **R7** | **Payroll pay heads round to currency precision (2 decimals) per head, before summing.** R1's 4-decimal rule does not apply to a pay head, because the payslip, the payment advice and the bank instruction are all 2-decimal instruments | Earnings, deductions, PF, ESI, PT, salary tax |
| **R8** | A statutory rounding rule (whole rupee, nearest ten, per-deductee) is a **parameter**, applied after computation, before posting, and recorded with its parameter version | TDS, TCS, PT, income tax |
| **R9** | No tolerance anywhere in posting, balancing or reconciliation. Tolerance is permitted only for non-posted analytical outputs (ratios, day counts, percentage change) and must be named as such in the report definition | — |

### 4.3 Worked examples that pin the register

**R7 — why payroll rounds per head (verified by the frozen research).** Empirically recorded July auto-fill: Basic 25 000, HRA 10 000, 25 paid days of 31, two employees, payout ₹56 451.62.

| Path | Basic | HRA | Per employee | × 2 | Matches research |
|:--|--:|--:|--:|--:|:--|
| Exact: `25 000 × 25 ÷ 31`, `10 000 × 25 ÷ 31` | 20 161.290322… | 8 064.516129… | 28 225.806451… | 56 451.612902… | — |
| Round per head to 2 dp (R7) | **20 161.29** | **8 064.52** | **28 225.81** | **56 451.62** | **yes** |
| Carry 4 dp then round the total | 20 161.2903 | 8 064.5161 | 28 225.8064 | 56 451.61 | no — one paisa short |

R7 is not a stylistic preference. The second path produces a payment that differs from the payslip by one paisa per document, which is exactly the class of defect that makes an accountant distrust a system. The rule is: **round the instrument, then sum the instruments.**

**R1/R2 — discount allocation.** Three lines of ₹33.33 at 10%: `3.3330` each; sum `9.9990`. At 2-decimal presentation the same data reads `3.33 × 3 = 9.99` against `10.00`; the ledger keeps `9.9990` and only an external 2-decimal requirement invokes R4 to post `0.0010` to the rounding line.

**R3 — componentisation.** Taxable ₹1 234.5600 at 18% intrastate: CGST `111.1104`, SGST `111.1104`, total `222.2208`. Computed per component, as the rule requires; total-first computation happens to agree here and would not with a cess or mixed rates, which is why the rule is categorical.

**Verified GST case.** ₹1 300.0000 at 18% = `234.0000`; invoice total `1 534.0000` — exact, both sides, no rounding line.

**Reconciliation.** `100 000.0000 + 5 000.0000 − 8 000.0000 = 97 000.0000` — exact, with three open timing items that do not alter the ledger balance.

**End-to-end trial balance.** Both sides `100 531.0000`; assets `99 113.0000 + 980.0000 + 117.0000 = 100 210.0000`; capital `100 000.0000` plus profit `210.0000`. Every equality is exact at 4 decimals.

### 4.4 Tolerance, and the supersession

**Supersedes** `TESTING-STRATEGY` §1.3's "4dp tolerance assertions: allowable tolerance of ±0.0001 for all financial calculations".

| Was | Becomes |
|:--|:--|
| Financial assertions use ±0.0001 | Financial assertions are **exact equality** on `Money4`; a test that needs a tolerance for a posted amount is a failing test, not a passing one |
| Tax and valuation fixtures compare within tolerance | Fixtures compare **exactly**, because the expected value is computed by hand at the same rounding points as the register mandates |
| Reconciliation differences tolerated | Reconciliation differences are exact; an unexplained difference is a finding |

Tolerance survives only for quantities that are not money and are not posted — an ageing bucket in days, a percentage growth rate, a benchmark throughput. Those assertions name their tolerance in the test name.

### 4.5 Where exactness is asserted, and by what

| Location | Mechanism |
|:--|:--|
| Commit | The unit of work asserts `Σ signed = 0` in `decimal` before commit; failure rolls back the whole command |
| Period integrity | A recompute over every period re-asserts the invariant; a mismatch blocks period close |
| Ledger balance | Stored as `Money4`; a read path never recomputes a balance from a rounded display |
| Statement | Trial balance, P&L and balance sheet derive from the same signed lines, so they cannot disagree by construction |
| Property test | FsCheck generates random balanced voucher sets and asserts the identity holds after arbitrary command sequences, restarts and replays |
| Cross-provider | The same fixture asserts identical results on SQLite and PostgreSQL (§1.6) |

---

## 5. Canonical Counts and Gate Identifiers (`AD-19`)

### 5.1 Requirement counts

**Supersedes** the figure "26 non-functional requirements" in `02` (header and `AD-14` inputs), `07` (header, §0.1, §4), `TESTING-STRATEGY` (§1.3 and principle 1) and `01`'s own change log. The count is what the document **contains**, enumerated by identifier.

| Family | Count | Identifiers |
|:--|--:|:--|
| Functional requirements | **210** | `REQ-ACC` 21, `REQ-INV` 16, `REQ-MFG` 6, `REQ-ORD` 5, `REQ-DMG` 5, `REQ-PLT` 16, `REQ-TAX` 37, `REQ-BNK` 20, `REQ-RPT` 25, `REQ-DOC` 4, `REQ-IOX` 9, `REQ-UIK` 7, `REQ-API` 3, `REQ-MOB` 2, `REQ-SEC` 5, `REQ-PAY` 29 |
| Constraint requirements | **3** | `CR-01`, `CR-02`, `CR-03` |
| Non-functional requirements | **27** | `NFR-INT` 5, `NFR-DAT` 5, `NFR-SEC` 3, `NFR-CMP` 2, `NFR-PRF` 4, `NFR-UX` 3, `NFR-IOP` 2, `NFR-OPS` 1, `NFR-LEG` 1, `NFR-UI` 1 |
| **Total traceable identifiers** | **240** | 210 + 3 + 27 |

The 16 functional group counts sum to 210 exactly; the 10 non-functional groups sum to 27 exactly.

**The 26-versus-27 discrepancy, recorded rather than smoothed.** `01`'s change log states that v1.0 defined 24 non-functional requirements and that v1.1 added two, which gives 26; the document body contains 27 distinct `NFR-` identifiers. This addendum does **not** guess which identifier was added undeclared, and it does **not** delete one to make the arithmetic work — removing an `NFR` from a frozen baseline is precisely the kind of quiet scope change the no-removal rule exists to prevent. The canonical count is therefore **27**, because an identifier that a requirement table defines is a requirement; the 24+2=26 statement is a **baseline erratum** for the next authorised baseline revision, and the enumeration above is its evidence. Every downstream document quotes 27 from this point.

### 5.2 The gate register

The three families are the baseline's (`01` §8.4): design gates close by decision, implementation gates close before the corresponding code is written, acceptance gates close before a requirement is accepted or a claim is made. `06` and `07` redefined them, which is how one identifier came to mean two things. This register is canonical.

| Gate | Question | Closes by | Status after Phase 3 (authoritative) |
|:--|:--|:--|:--|
| `DG-01` | Persistence topology | Recorded decision | **Closed** — `02` §6, shared database with per-company escape hatch |
| `DG-02` | Drill contract: hierarchy metadata, leaf query, parent = Σ children | `VAL-16` fixture | **Open, non-blocking.** Physical design exists (`03` §13.1–13.2: `rpt_report_definition`, `rpt_drill_path`); the contract closes on a seeded fixture, before the reporting slice closes |
| `DG-03` | Valuation semantics and method change | `VAL-15` expected values + `REQ-INV-016` procedure | **Closed for semantics** (`04` §9: methods, layer model, method-change procedure, worked examples); **open for independent fixtures** until `VAL-15` |
| `DG-04` | Payroll rule set and run model | Cited rule set + specified run model | **Closed for the model** (`05` §5.2/5.3/5.8); **open for values** until `VAL-09` and `L-07` |
| `DG-05` | Encryption, key derivation, rotation, custody, recovery | Recorded decision | **Conditionally closed** — `02` §10.1 recommends password-derived KEK with no escrow; the owner must confirm the escrow policy before the first company is encrypted, because it is not reversible without re-encryption |
| `DG-06` | Audit persistence, retention, immutability | Mechanism specified including atomicity boundary | **Closed** — `02` §7, `06` §5 |
| `DG-07` | Backup, restore, integrity | Consistent-point backup, manifest, restore validation | **Closed** — `02` §10.4–10.5, `06` §8 |
| `IG-01` | Export fidelity | `VAL-08`, or the format specified and validated against its consumer | Open |
| `IG-02` | Return table mappings | `VAL-02`, or generators built from the GSTN schema with per-table assertions | Open |
| `IG-03` | Payroll statutory computation | `VAL-09`, `VAL-10` | Open |
| `IG-04` | BRS persistence and instrument output | `VAL-03`…`VAL-06`, or owner-authorised first-principles semantics (D-01) | Open |
| `IG-05` | Statutory legal basis | `VAL-17` with primary citations, **signed per domain** (`L-01`…`L-10`) | Open |
| `IG-06` | Integration contract conformance | One rule enforced identically on API, XML, SQL and import surfaces | Open |
| `IG-07` | Offline sync durability | Checkout/fencing, extended-offline, replay, rebuild, recovery-workbook tests | Open |
| `AG-01` | Is the data actually safe? | Balanced under fault injection, every commit carried its audit record or failed as a unit, backup → restore round-trips to an identical checksum | Open |
| `AG-02` | Is the statutory figure actually right? | Every rate, threshold and section cites a primary source with an effective date; every computed amount matches a hand-computed fixture | Open |
| `AG-03` | May we claim parity here? | Only where a source of truth exists (`VE`, or a recorded decision with documented divergence). A `BL`/`DC`/`OB`/`RS`/`CF`/`DG`/`RSR` requirement carries **no** parity claim | Open |
| `AG-04` | Is company isolation actually enforced? | Two-company end-to-end plus direct-SQL attempts as the runtime role, on both providers | Open |
| `AG-05` | Do performance targets hold? | Benchmark suite against `NFR-PRF-01`…`06` on seeded 100k-voucher data | Open |
| `AG-06` | Is the requirement set actually closed? | All 210 functional requirements traced to a passing test or an owner-approved deferral | Open |

Twenty gate identifiers, three families. "Fifteen gates" is not a count of anything; it was a stale figure.

### 5.3 Legacy `G` aliases

`TESTING-STRATEGY` declares `G-n` as "build gate, 6" and defines only three, while its validation table references `G6` for BRS persistence (which is `IG-04`) and `G2` for return mappings. Aliases are **deprecated**: they are not extended, no new `G` identifier may be minted, and every existing use remaps as follows.

| Legacy | Canonical |
|:--|:--|
| `G1` Export fidelity | `IG-01` |
| `G2` Return mappings | `IG-02` |
| `G3` Payroll statutory | `IG-03` |
| `G4`, `G5` (undefined in the text) | Retired; no meaning assigned |
| `G6` (used for BRS persistence) | `IG-04` |

### 5.4 Identifier decisions

**Primary keys are ULIDs** (`char(26)`, lexicographically sortable, generated in the domain), not `bigint identity`. **Supersedes** `03` §3.1's "type `bigint` identity (`BIGSERIAL` / `INTEGER PRIMARY KEY AUTOINCREMENT`)", which contradicts `02` §5.2 and breaks three things at once: offline creation (a device cannot wait for a sequence), idempotent replay (a replayed command must carry the id it was applied under) and sync deduplication (the id must exist before the server sees the row).

| Rule | Detail |
|:--|:--|
| Key type | `char(26)` ULID / `TEXT(26)`; UUIDv7 is acceptable only where a platform API requires a UUID |
| Where generated | Domain, before the command is sent; never by the database |
| Server-assigned numbers | Document numbers (voucher number, journal number) remain server-allocated per company/type/period inside the transaction; the primary key and the document number are different things and are never conflated |
| Permitted `bigint` | Monotonic **sequence** columns that are not keys and are never authored by a client: `plt_change_log.seq`, `plt_outbox.seq`, `rpt_projection.version`. These are server-side ordering devices |
| Forbidden | `AUTOINCREMENT`/`BIGSERIAL` as a primary key on any table that a client can create a row in, offline or otherwise |

### 5.5 Acceptance-criteria index hygiene

`06` §14 indexes `AC-SYNC-01`…`06` as 6 while §6.8 defines 9, and this addendum adds 5 more. Rather than restate a number that will drift again, the index is regenerated from the text and **a documentation check enforces it**: `T-DOC-01` enumerates every `AC-`, `AD-`, `DG-`, `IG-` and `AG-` identifier across `docs/phase3-architecture/`, and fails on a duplicate identifier, an identifier defined but absent from its index, or an index entry with no definition. A count in prose is a claim; a check is a fact.

---

## 6. Dependency Pinning and Licence Compatibility (`AD-20`)

### 6.1 Pinning

| Mechanism | Rule |
|:--|:--|
| Central versions | `Directory.Packages.props` with `ManagePackageVersionsCentrally` — one version per package for the whole solution |
| Exact versions | `Version="x.y.z"` only. No ranges, no floating `*`, no `1.*` |
| Lock files | `packages.lock.json` committed per project; CI restores with `RestoreLockedMode=true`, so a restore that would change a resolved version fails the build |
| SDK | `global.json` pins the .NET 10 SDK band with `rollForward: latestPatch` — a feature-band roll must be a deliberate change, never an accident of a build agent |
| Transitive control | `CentralPackageTransitivePinningEnabled`; a transitive package that arrives above the allowlist is pinned explicitly |
| Resolution strictness | `NU1603` (approximate match) and `NU1605` (downgrade) are errors, not warnings |
| Supply chain | SBOM emitted per release; `dotnet list package --vulnerable --include-transitive` is a blocking CI step; build provenance recorded in release notes |
| Change control | A version change is a change to the frozen contract: one PR, its own ADR line, full suite, and a re-run of the money conformance tests (§1.6) on both providers |

A pinned version is not a preference; it is part of what was tested. "Latest at build time" makes the artefact unreproducible and the test result non-transferable.

### 6.2 Licence allowlist

| Allowed | SPDX | Conditions |
|:--|:--|:--|
| MIT, ISC, BSD-2-Clause, BSD-3-Clause, Apache-2.0, MS-PL, PostgreSQL, CC0-1.0, Unlicense | as listed | Attribution/notice obligations reproduced in `THIRD-PARTY-NOTICES.md` and, where the licence requires it, in a user-accessible in-app screen |
| MPL-2.0 | file-level copyleft | Allowed only for an **unmodified** dependency; a local patch must be published |
| LGPL-2.1/3.0 | dynamic linkage only | Discouraged; requires owner approval and a static-linkage review |

| Denied | Why |
|:--|:--|
| GPL-2.0/3.0, AGPL-3.0 | Copyleft reaches a distributed product |
| SSPL, BUSL-1.1, Commons-Clause, Elastic-2.0 | Non-open or delayed-open terms incompatible with a perpetual on-premises licence |
| **RPL-1.5** | Reciprocal: it would force publication of Finvia's own source |
| Revenue-gated source-available licences | A customer's revenue, not Finvia's engineering, would decide whether the product may run |

### 6.3 Decisions on the known traps

These are the packages most likely to be chosen by habit and to cost either a licence fee or a legal problem.

| Package | Position | Decision |
|:--|:--|:--|
| **MediatR** | Versions ≥ 13.0.0 are RPL-1.5 + commercial (Lucky Penny); ≤ 12.x was Apache-2.0 with no support or security updates | **Do not use.** `AD-01`/`AD-05` already specify Finvia's own in-process command bus with idempotency, ambient unit of work and audit — a mediator library adds a dispatch layer Finvia must control anyway |
| **AutoMapper** | Versions ≥ 15.0.0 are RPL-1.5 + commercial; ≤ 14.x was MIT, unsupported | **Do not use.** Explicit mapping methods are reviewable, allocation-free and greppable; a mapping profile that hides a field conversion is the last place a money bug should live |
| **MassTransit** | v9 is commercial (Massient); v8 was Apache-2.0 | **Not needed.** The outbox and dispatcher are in-house (`AD-06`, `02` §7.3); no message broker is in the approved stack |
| **FluentAssertions** | 8.x moved to a commercial licence (Xceed); 7.x was Apache-2.0 | **Do not use.** xUnit's own assertions, or Shouldly (BSD-3), cover the need |
| **QuestPDF** | Source-available community licence: free under USD 1 m revenue, with public-sector and publicly-traded entities ineligible, and a 90-day transition on crossing the threshold | **Do not ship by default.** Use an MIT-licensed PDF generator and treat QuestPDF as a paid upgrade only if layout fidelity demands it and the owner buys a licence. A document renderer is a commodity; a licence trap on it is not |
| **SQLCipher (Community Edition)** | BSD-3-Clause; closed-source commercial use **permitted**, with a hard obligation to reproduce the copyright notice and licence text in a user-accessible location | **Approved**, with a mandatory `Licences` screen in the desktop and web clients and the notice reproduced in the operator guide. This is an obligation, not a formality: shipping without it is a licence breach |
| **WebView2 runtime** | Microsoft redistributable, no royalty | Approved; the Evergreen runtime is a documented installation prerequisite |
| **.NET 10, ASP.NET Core, EF Core, `Microsoft.Data.Sqlite`, Npgsql, xUnit, FsCheck, Testcontainers, Playwright, FlaUI, BenchmarkDotNet** | Permissive (MIT / Apache-2.0 / PostgreSQL / BSD) | Approved; the SPDX identifier of each is confirmed from its SBOM entry at M0 and recorded in `THIRD-PARTY-NOTICES.md` |
| **Argon2id implementation** | Candidate implementations are permissive, but the specific package is a security dependency | **Verify at M0**: licence, maintenance status and the exact version are recorded in the ADR before it is referenced; an unmaintained password-hashing library is a worse risk than a licence one |

### 6.4 Enforcement

| Gate | Fails the build when |
|:--|:--|
| Licence scan | A dependency's SBOM licence is not on the allowlist, or a package on the denied list appears transitively |
| Notice check | `THIRD-PARTY-NOTICES.md` is stale relative to the SBOM |
| Version check | A floating or ranged version exists, or the lock file differs from the restore |
| Vulnerability check | A high or critical advisory affects a direct or transitive dependency |

The licence gate is not advisory. A licence defect discovered after a customer deployment is a recall, not a fix.

---

## 7. Statutory Verification Gates (`AD-21`)

### 7.1 What is being protected

`05` §7 records ten questions (`L-01`…`L-10`) that no document in this project may answer, and `SR-1`…`SR-6` govern how a statutory number is held. The gate is not a formality: a wrong threshold deducts money from a supplier who is entitled to it, and the liability is the customer's, not the vendor's. The architecture must therefore make an unverified figure **impossible to activate**, not merely discouraged.

This addendum answers none of `L-01`…`L-10`. It defines the mechanism that keeps them open until a professional closes them.

### 7.2 Parameter lifecycle

| State | Meaning | Who may set it | Usable in production |
|:--|:--|:--|:--|
| `draft` | Structure exists; value is a placeholder or a research-recorded figure | Engineering | No — activation refused |
| `cited` | Value has a primary legal source, an effective date range and the text of the provision | Engineering, with the citation | No — activation refused until reviewed |
| `verified` | A named professional has reviewed this value for this domain and signed a record | Owner + professional | Yes, once activated |
| `active` | `verified` and activated **for a company**, with an activation event | Owner-role user with `tax.parameter.activate` | Yes |
| `superseded` | A later effective-dated row replaces it | Automatic on the new activation | Read-only for history |

A parameter row carries: `domain` (`GST` | `TDS` | `TCS` | `PT` | `PAYROLL`), `section_ref`, `effective_from`, `effective_to`, `source_citation`, `citation_text_hash`, `l_item`, `reviewer_name`, `review_record_ref`, `reviewed_at`, `fixture_id`. A row missing any of the first seven cannot leave `draft`; a row missing `review_record_ref` cannot leave `cited`.

### 7.3 Verification is per domain, not per product

| Domain | Gate record | What must be signed | Release blocked |
|:--|:--|:--|:--|
| `GST` | `IG-05/GST` | Rates, HSN mapping basis, place of supply, ITC order, return table mappings, e-invoice thresholds | R1 statutory features |
| `TDS` | `IG-05/TDS` | Section thresholds and modes, deduction basis on crossing, PAN modifiers, certificate rates | R2 statutory features |
| `TCS` | `IG-05/TCS` | Which provisions survive 206C(1H)'s omission, collection basis, Form 27EQ mappings | R2 statutory features |
| `PT` | `IG-05/PT` | Each state's slab set, period basis, annual cap handling | R2 payroll features in that state |
| `PAYROLL` | `IG-05/PAYROLL` | PF wage definition, ceiling, rates; ESI ceiling and rates; salary-tax regime, slabs, rebate, cess; statutory rounding per statute | R2 payroll features |

One signature does not cover another domain. A GST review that mentions TDS in passing does not close `IG-05/TDS`.

### 7.4 The activation gate

A company may activate a statutory parameter only when **all six** hold:

1. The parameter's `domain` has a signed `IG-05/<domain>` record on file.
2. The specific `L-` item or items the parameter depends on are recorded as closed in that record.
3. The parameter itself is `cited` with a primary source, an effective range and a citation text hash.
4. The value's fixture has been promoted from `[Trait("Statutory","Draft")]` and passes exactly (R9, §4.2).
5. The activating user holds `tax.parameter.activate` and re-authenticates for the action.
6. An activation event is written: company, parameter row, domain, review record reference, operator, timestamp, and the effective range that now applies.

Otherwise the action **fails loudly** with a stable code, and the company continues on the last active set — or on none, in which case the affected feature is unavailable rather than computing a guess.

| Code | Meaning |
|:--|:--|
| `STATUTORY_DOMAIN_NOT_VERIFIED` | No signed `IG-05/<domain>` record |
| `STATUTORY_L_ITEM_OPEN` | The controlling `L-` item is open |
| `STATUTORY_PARAMETER_NOT_CITED` | No primary citation with an effective range |
| `STATUTORY_FIXTURE_NOT_PROMOTED` | The draft fixture has not been promoted |
| `STATUTORY_PARAMETER_EXPIRED` | The effective range ended and has no successor |
| `STATUTORY_PARAMETER_CONFLICT` | Two active rows overlap for the same key and date |

### 7.5 What activation may not do

- **No bulk activation.** There is no "activate all", no "trust this domain", no company-creation default that starts active.
- **No build-time or seed-time activation.** A migration cannot activate a parameter; a seed script cannot either. The activation event requires a user identity.
- **No retroactive edit.** A corrected value is a **new effective-dated row** whose range starts on a stated date. A posted voucher keeps the parameter version it used, and `AC-PAY-06` / `SR-5` keep it reproducible. An in-place `UPDATE` of an active parameter is a defect, not a correction.
- **No silent substitution.** If no parameter resolves for a date, the engine refuses (`STATUTORY_PARAMETER_UNRESOLVED`) rather than falling back to a nearby year or a global default.
- **No unverified computation presented as verified.** A figure computed under a `draft` parameter may appear in a test and in a clearly labelled preview, and never in a production document, a filed return or an export that a customer could submit.

### 7.6 Preserved professional gates

`L-01`…`L-10` remain exactly as recorded in `05` §7: open questions owned by the owner and an independent professional. `IG-05` remains the gate. `AG-02` remains the acceptance test. `DG-04` remains open for values. The 206C(1H) position stays as corrected: the omission of that sub-section does not repeal `206C(1)`, `206C(1F)` or `206C(1G)`, and `194Q` is computed by the TDS engine irrespective of any seller-side TCS obligation (`AC-TDS-09`). No number in this addendum asserts law.

---

## 8. Import Quarantine, Correction, Validation and Retry (`AD-22`)

### 8.1 Ownership and the superseded placement

**Supersedes** `03` §11.5/§16, where every import batch — including master data — lives in `bnk_import_batch` owned by Banking, and `03` §6's claim that `IOX` owns no tables at all while batches live elsewhere.

Staged import is a **Data Management** concern (`02` §7.6). `DMG` owns the batch and its rows; `IOX` stays an adapter with no schema of its own; `BNK` keeps `bnk_import_batch` only if it is renamed to what it is — a **statement** batch — or, better, uses the shared `dmg_import_batch` with `source_kind = 'bank_statement'` and keeps its statement-specific columns in `bnk_statement`. One batch mechanism, one quarantine, one retry semantics, regardless of what is being imported.

### 8.2 Tables

```
dmg_import_batch
  import_batch_id   char(26)  pk
  company_id        char(26)  not null
  source_kind       text      not null  -- master | voucher | bank_statement | opening_balance | payroll_attendance
  source_system     text      not null  -- csv | xlsx | xml | json | api
  file_name         text      not null
  file_sha256       char(64)  not null  -- content hash, not a name
  mode              text      not null  -- all_or_nothing | per_row
  row_count         integer   not null
  status            text      not null  -- parsed | validated | previewed | committing | committed | partially_committed | cancelled
  retry_of_batch_id char(26)  null
  created_by        char(26)  not null
  created_at        timestamptz not null
  committed_at      timestamptz null
  idempotency_key   char(26)  not null  -- this batch's own command identity

dmg_import_row
  import_row_id     char(26)  pk
  import_batch_id   char(26)  not null
  company_id        char(26)  not null
  row_number        integer   not null  -- 1-based, as the user sees it
  raw_payload       text      not null  -- immutable original
  normalised_json   text      not null  -- editable by correction
  payload_hash      char(64)  not null
  status            text      not null  -- staged | valid | quarantined | promoted | rejected | superseded
  severity          text      not null  -- error | warning
  error_code        text      null
  error_field       text      null
  error_message     text      null
  duplicate_class   text      null      -- see §9
  attempt_count     smallint  not null  -- corrections + retries
  resolved_by       char(26)  null
  resolved_at       timestamptz null
```

`raw_payload` is immutable forever: it is what the customer sent, and a dispute about "the file said 1 500" is settled by it. `normalised_json` is what Finvia understood, and it is the only part a correction may change.

### 8.3 Pipeline

| Stage | Failure behaviour |
|:--|:--|
| Parse | A malformed file fails the batch; nothing is staged |
| Schema validation (types, required fields, ranges, date/amount formats) | Row → `quarantined`, code `IMP_SCHEMA_*` |
| Referential validation (company, ledger, party, item, unit, period) | Row → `quarantined`, code `IMP_REF_*`, naming the missing reference |
| Business validation (balance, credit limit, negative stock policy, duplicate class) | Row → `quarantined`, code `IMP_RULE_*` or `IMP_DUP_*` |
| Statutory resolution (registration, rate, threshold for the transaction date) | Row → `quarantined`, code `STATUTORY_*` — the same engine as a live command, so an import cannot evade a statutory refusal |
| Preview | Every row's outcome is shown before anything commits: counts by status, errors by row number, and the duplicate report |
| Commit | `all_or_nothing` commits the batch in one transaction (up to the row threshold); `per_row` commits valid rows and leaves quarantined rows quarantined |
| Report | Batch summary plus a per-row report, exportable, retained with the batch |

Validation uses the **same command validation** as a live post, in a dry-run mode that performs every check and writes nothing. An import path with its own validator is a second business-rules engine, and two rule engines always diverge.

### 8.4 Quarantine semantics

- A failing row **never partially posts**. A quarantined row has no voucher, no master, no ledger effect — this is provable by the absence of any `command_id` for that row.
- Quarantine is a **row state**, not a log line. It is queryable, filterable, exportable and reviewable, and it survives a restart.
- In `all_or_nothing` mode a single quarantined row blocks the batch commit and the batch cannot be forced through; the operator either corrects the row, excludes it explicitly, or switches to `per_row` with that consequence stated.
- In `per_row` mode, promoted rows are final and quarantined rows remain in the batch. The batch status is `partially_committed`, which is a truthful state and not an error.

This deliberately does **not** reproduce what the research observed — an import failure that increments a persistent, non-transactional GUI exception queue with no rollback (`VERIFICATION-REPORT` §4 item 4, `FR-SUP-03`). Finvia's quarantine is the designed equivalent of that queue with the two properties it lacked: nothing is posted before validation, and the queue is durable and queryable rather than a modal window.

### 8.5 Correction

| Rule | Detail |
|:--|:--|
| Scope | Only `normalised_json` changes; `raw_payload` and `payload_hash` do not |
| Revalidation | A correction re-runs the whole pipeline for that row, from schema to statutory — a correction that fixes one field cannot smuggle past a rule the first attempt failed |
| Audit | The correction writes a field-level delta (`NFR-INT-05`) with the operator, the before and after values and the attempt count |
| Limit | `attempt_count` increments; at the cap (default 5) the row requires a supervisor to continue, so a loop cannot be mistaken for progress |
| Eligibility | A corrected row is promotable only when its status is `valid` after revalidation; `quarantined` rows are never committed "as is" |

### 8.6 Controlled retry

A retry is **a new batch**, never a re-run of the old one.

1. The operator selects quarantined rows (all, or a filtered subset) and retries.
2. A new `dmg_import_batch` is created with `retry_of_batch_id` set, containing **only** those rows, copied from `normalised_json` (including any corrections).
3. The new batch is validated from scratch. It is not assumed to be better because it is a retry.
4. Committing the retry promotes only the rows that now validate; the parent batch keeps its historical status and its row outcomes.
5. Rows that fail repeatedly are visible as a dead-letter view with their code and attempt count. Nothing retries automatically, ever — no timer, no background loop, no "retry on reconnect".

A retry that re-reads the original file and hopes for a different outcome is how the same malformed voucher gets imported three times; the design forbids it by construction, because the retry batch carries rows, not a file.

### 8.7 The size threshold

Whole-file atomicity is preserved up to a configurable threshold (default 5 000 rows): one transaction, all or nothing. Above it, the batch commits in bounded chunks under a batch ledger, and a failure leaves the batch `partially_committed` with the exact promoted set recorded — never a half-written voucher, because a voucher is one command and one transaction whatever the chunk size.

### 8.8 Acceptance criteria

| ID | Criterion |
|:--|:--|
| `AC-IMP-01` | A batch with one invalid row promotes nothing in `all_or_nothing` mode and reports the row number, field and code |
| `AC-IMP-02` | A quarantined row has no `command_id` and produced no ledger, master or stock effect — verified by a control total before and after |
| `AC-IMP-03` | Quarantine state survives restart and is queryable by batch, status, code and row |
| `AC-IMP-04` | Correcting a field revalidates every rule, including statutory resolution, and the audit delta names the operator and both values |
| `AC-IMP-05` | A retry creates a new batch with `retry_of_batch_id`, promotes only newly valid rows, and leaves the parent batch's history unchanged |
| `AC-IMP-06` | `raw_payload` is byte-identical after any number of corrections and retries |
| `AC-IMP-07` | No retry occurs without an explicit operator action; a week of idleness produces zero attempts |

---

## 9. Duplicate Imports Without Assuming Idempotency (`AD-23`)

### 9.1 The evidence that forbids the assumption

Resubmitting an existing master with `Action="Create"` **alters it** (`CREATED=0`, `ALTERED=1`) — collision-based alteration, not an idempotent no-op (`VERIFICATION-REPORT` §2, `FR-SUP-02`; checkpoint §2). A system that assumed "posting the same record twice is harmless" would have silently rewritten a master's opening balance.

### 9.2 Two different mechanisms, often confused

| Mechanism | Identity | Guarantee | Never used for |
|:--|:--|:--|:--|
| **Command idempotency** | `command_id` / `idempotency_key` that **Finvia** generates | A replay of the same command returns the original result and posts nothing twice | Deciding whether a *business* record already exists |
| **Duplicate detection** | A **business natural key** derived from the data | A second record that denotes the same real-world thing is detected before it is created | Making a re-import safe — it is a detection, not a permission |

`AD-05`'s idempotency is a protocol property of Finvia's own commands. It says nothing about two different files that describe the same invoice, and it cannot: the second file has a different `command_id` because it is a different command.

### 9.3 Natural keys

| Entity | Match key, in priority order |
|:--|:--|
| Company | Registration number → GSTIN → normalised name |
| Ledger | Normalised name within company (case, whitespace, punctuation folded) |
| Party | GSTIN → PAN → normalised name + state |
| Stock item | Normalised name + base unit |
| Employee | Employee code → PAN → UAN → normalised name + joining date |
| Voucher | `external_ref` within (company, source system, voucher type) → (voucher type, date, party, amount, narration hash) |
| Bank statement line | (account, value date, amount, bank reference) plus the running balance when present |

Normalisation rules are data, versioned, and applied identically in the UI, the import pipeline and the API — one function, one test.

### 9.4 Three outcomes, no fourth

| Outcome | Condition | Action |
|:--|:--|:--|
| `DUPLICATE_IDENTICAL` | Same key and every business field equal | Report and skip. Nothing is written; the row status is `rejected` with the existing record's reference |
| `DUPLICATE_CONFLICT` | Same key, at least one business field differs | **Refuse.** The row is quarantined with both versions shown side by side. Resolving it requires an explicit **amend command** with its own audit delta — never an automatic alteration |
| `NEW` | No match on any key | Create |

The absence of a fourth outcome ("merge", "update", "last wins") is the decision. Merging two parties because their names normalise alike is how a receivable ends up on the wrong account with no trace of when it moved.

### 9.5 Prohibitions

- No `INSERT … ON CONFLICT DO UPDATE`, no `INSERT OR REPLACE`, no `MERGE` and no "create-or-alter" endpoint, in any module. A test scans migrations and repository code for these forms.
- Import never alters an existing master. An alteration is a distinct command (`AmendMasterCommand`), with a version precondition, a field-level audit delta and the operator's identity.
- A duplicate is never resolved by trusting the *source* system's behaviour. The frozen research is explicit that the source alters on collision; Finvia must not inherit that semantic even when the source sends the envelope.

### 9.6 File-level fingerprints

`file_sha256` detects a byte-identical re-upload and produces a **warning** (`IMP_FILE_SEEN_BEFORE`) with the earlier batch reference. It never auto-skips: re-uploading a corrected file that happens to hash the same is rare, but a legitimate re-import after a partial failure is normal, and silently doing nothing is the worse failure. Content hash, never filename — two different exports are routinely called `data.csv`.

### 9.7 External identifiers

An `external_ref` (a Tally voucher number, a supplier's invoice number, a portal acknowledgement) is scoped per (company, source system, entity type) and stored in a mapping table, never used as a primary key. Two suppliers may legitimately issue the same invoice number; two source systems certainly will. A missing `external_ref` never means "new" for a voucher — §9.3's business key decides, and the absence of a reference is itself reported as a warning because it weakens future matching.

### 9.8 Acceptance criteria

| ID | Criterion |
|:--|:--|
| `AC-IMP-08` | Re-importing an identical master reports `DUPLICATE_IDENTICAL` and changes no field of the existing record |
| `AC-IMP-09` | Re-importing a master with one changed field reports `DUPLICATE_CONFLICT` and quarantines the row; the existing record is untouched until an amend command is issued |
| `AC-IMP-10` | No code path in the repository uses an upsert form; the scan test fails the build if one appears |
| `AC-IMP-11` | A re-uploaded byte-identical file produces a warning and still allows the operator to proceed |
| `AC-IMP-12` | Two companies, or two source systems, may hold the same `external_ref` without collision |

---

## 10. Payroll Proration, Calendar Periods and Pay-Head Rounding (`AD-24`)

### 10.1 The period is one complete calendar month

The research is unambiguous: auto-fill enforces a strict single-calendar-month boundary and fails when dates span months (`checkpoint` §2, `FR-SUP-05`; `VERIFICATION-REPORT` §4 item 5). Finvia makes that a rule rather than a limitation.

| Rule | Detail |
|:--|:--|
| Run period | `[first day of month, last day of month]`; the run stores both dates |
| Spanning | A run whose period spans two months is refused (`PAY_PERIOD_SPANS_MONTHS`) — there is no pro-rata split of a month across runs |
| Attendance outside the period | Refused (`PAY_ATTENDANCE_OUT_OF_PERIOD`) |
| `paid_days > calendar_days` | Refused (`PAY_PAID_DAYS_EXCEED_CALENDAR`) |
| Calendar basis | `calendar_days` comes from the period itself (28–31), never from a 30-day convention. A 30-day convention is a different, wrong denominator in seven months of the year |
| Parameter | `CALCULATIONBASIS` selects `calendar` (default) or `working`; the value is recorded on the run line so a later change cannot rewrite history |

### 10.2 Proration

| Head kind | Formula | Rounded at |
|:--|:--|:--|
| `attendance_based` earnings | `structure_amount × paid_days ÷ calendar_days` | Per head, 2 dp (R7) |
| Per-day-rate head | `daily_rate × paid_days` | Per head, 2 dp |
| `fixed` earnings | `structure_amount` | 2 dp; prorated **only** if the head is explicitly flagged `prorate = true` |
| `percentage_of(base)` | `rate × base`, base being an already-rounded head | 2 dp |
| `slab` | Slab lookup on the gross-to-date base | 2 dp |
| `production_based` | `rate × production_quantity` from the production type | 2 dp; **never** prorated by attendance — the quantity already reflects the work |

`paid_days` counts attendance entries whose type is paid: present days plus paid leave. Leave without pay is excluded. Whether weekly offs and holidays count as paid days is a **parameter** (`include_holidays_in_paid_days`, default true) because it changes the amount and it is a company policy, not an arithmetic fact.

**Verified example.** Basic 25 000, HRA 10 000, 25 paid days of 31, two employees:

| Head | Exact | 2 dp (R7) |
|:--|--:|--:|
| Basic | 25 000 × 25 ÷ 31 = 20 161.290322… | **20 161.29** |
| HRA | 10 000 × 25 ÷ 31 = 8 064.516129… | **8 064.52** |
| Gross per employee | — | **28 225.81** |
| Two employees | — | **56 451.62** |

The payout matches the persisted July voucher to the paisa. The alternative — carrying 4 decimals and rounding the total — yields 56 451.61, one paisa less, and the payslip would then disagree with the bank instruction. R7 exists because this case is real and was measured, not hypothesised.

### 10.3 Pay-head rounding

| Rule | Detail |
|:--|:--|
| Precision | Every pay head amount is rounded to the currency's minor unit (2 dp for INR) at the head, before any summation |
| Mode | `rounding_mode` is a property of the pay head, default `ToEven` at 2 dp; a head may declare `AwayFromZero` only where a statute prescribes it (R8) |
| Gross | `gross = Σ rounded earnings` — no residual, no rounding line, because the sum of 2-decimal values is a 2-decimal value |
| Deductions | `net = gross − Σ rounded employee deductions`; `net + Σ deductions = gross` exactly (`AC-PAY-07`) |
| Statutory bases | PF and ESI bases are built from the **rounded** head amounts, because a contribution base is a currency figure. Applying a rate to an unrounded base and rounding afterwards produces a contribution that does not agree with the wage it is derived from |
| PF ceiling | Applied to the base **before** the rate, and the wage definition is a parameter (`O-12`) |
| ESI eligibility | All-or-nothing per period: above the ceiling both contributions are zero, never a reduced amount |
| PT | State slab set, evaluated monthly, with any annual cap reconciled in the final period (`O-09`) |
| Salary tax | Annual projection, statutory rounding (R8), recovery rule as a parameter (`O-08`) |

Worked statutory values, which the register must reproduce exactly: PF on a capped 15 000 base — employee `1 800.00`, employer pension `1 249.50`, employer PF `550.50`; uncapped employee would be `2 400.00`. ESI on gross 18 000 — employee `135.00`, employer `585.00`; at gross 29 600 both are `0.00`. Salary tax on the illustrative slab set — annual `270.4000`, monthly `22.5333`.

### 10.4 Mid-period joiners, leavers and arrears

- A joiner or leaver is prorated by `paid_days` exactly as §10.2 states; there is no separate "part month" formula, because two formulas for one idea diverge.
- Statutory eligibility (PF/ESI) is still evaluated **per period**, not per part-period.
- Arrears are a **new run for the prior period**, never an edit of a posted run (`05` §5.8). The new run carries the prior period's dates and its own parameter versions.
- A reversal is a new run with negative amounts; the original remains, immutable.

### 10.5 Acceptance criteria

| ID | Criterion |
|:--|:--|
| `AC-PAY-10` | The 25-of-31 fixture reproduces 20 161.29 / 8 064.52 and a two-employee payout of 56 451.62 exactly |
| `AC-PAY-11` | A run spanning two calendar months is refused with `PAY_PERIOD_SPANS_MONTHS` |
| `AC-PAY-12` | Paid days exceeding calendar days, or attendance dated outside the period, is refused |
| `AC-PAY-13` | `net + employee deductions = gross` exactly for every employee in a 50-employee fixture, with gross equal to the sum of rounded heads |
| `AC-PAY-14` | A production-based head is not prorated by attendance, and a fixed head without `prorate` is paid in full |

---

## 11. XML, SQL-over-HTTP and the ODBC Status (`AD-25`)

### 11.1 Three surfaces, two delivered, one unverified

`06` §9.2 is titled "ODBC / SQL views" and `07` M12 lists "Read-only ODBC views" as a deliverable. The frozen research does not support that: a native ODBC DSN is **unregisterable without modifying the host registry** (`regodbc32.exe`), and `SQL-over-HTTP` was verified as the zero-driver alternative (`VERIFICATION-REPORT` §4 item 1, supplement §2 item 2). Presenting them as one capability would either overclaim ODBC or underclaim the SQL surface.

| Surface | Mechanism | Evidence state | Claim permitted |
|:--|:--|:--|:--|
| **XML over HTTP** | Envelope → validate → map → the same commands | Verified: masters and vouchers imported (`CREATED=1`), duplicate collision (`ALTERED=1`), exception staging | Supported, for the documented envelope subset |
| **SQL over HTTP** | Read-only query endpoint over `v_*` views | Verified as the functional zero-driver access path | Supported |
| **Native ODBC** | A redistributable driver plus DSN registration on the host | **Not verified; blocked by host driver registration** | **Not supported and not scheduled.** No parity claim, no marketing claim |
| REST/JSON API | Finvia's own façade | Design (`AD-11`) | Supported |

### 11.2 XML-over-HTTP

| Concern | Rule |
|:--|:--|
| Transport | HTTPS only; a listener without TLS refuses to start (`06` §9.1) |
| Envelope | Tally-compatible `ENVELOPE/HEADER/BODY` shape; `request_id` and company scope in the header |
| Adapter only | Parse → validate → map to the same commands; no second write path, no direct table write |
| Response vocabulary | `CREATED`, `ALTERED`, `LINEERROR`, `EXCEPTIONS` preserved as **response codes**, and each maps to a Finvia outcome: `ALTERED` only when an amend command was explicitly requested, never as a side effect of a create |
| Unknown elements | Rejected, not ignored — silent ignoring is how a field disappears between systems |
| Schema | Versioned XSD published; the supported subset is documented per entity |
| Duplicates | `request_id` governs command idempotency; the business duplicate rules of §9 govern whether the record exists |
| Forbidden content | A submitted `<ALTERID>` is stored as an opaque attribute (`§13.6`) and never used as an ordering or change signal |
| Deemed positive | `ISDEEMEDPOSITIVE` is honoured at the mapping boundary and converted to Finvia's signed representation **once** (`REQ-IOX-004`) |

### 11.3 SQL-over-HTTP

The SQL surface exists so that Excel, Power BI and a reporting script can read without a driver. It is a **query service**, not a database connection.

| Concern | Rule |
|:--|:--|
| Verb | A single query operation; the SQL is supplied as a request body, never as a URL (no query string logging of SQL) |
| Grammar | A **restricted SELECT dialect**: `SELECT` list, `FROM` a `v_*` view, `WHERE`, `ORDER BY`, `GROUP BY`, aggregate functions from a published list, `LIMIT`. No DDL, no DML, no `;` stacking, no subquery to a base table, no function outside the list |
| Privilege | Executed by a role with `SELECT` on `v_*` only, so even a grammar escape cannot write |
| Company scope | Injected from the API key's scope, never from the SQL text; a key sees one company unless it is a consolidation key, which must name each company explicitly |
| Money representation | The views expose `amount_minor` (integer) and `amount_text` (invariant 4-decimal string) side by side, plus the scale factor; aggregation uses the integer, presentation uses the text, and neither is a float (§1.5) |
| Limits | Row cap, byte cap, statement timeout, per-key concurrency; a truncated result says so rather than returning a silently short answer |
| Stability | Views are versioned; a column is deprecated before removal; a view never joins across companies |
| Errors | A parse or privilege failure returns a structured error naming the token that failed |

### 11.4 Native ODBC: the honest position

ODBC is a **separate capability with its own prerequisite** (a signed, redistributable driver and host registration), and it is **unverified**. Therefore:

- It is not built in R1, R2 or R3 and has no committed milestone.
- `REQ-IOX-006` is satisfied by §11.3, and it is recorded as satisfied **by the SQL surface**, not by ODBC.
- `U-03` stands: no write capability, whatever the driver story becomes.
- No document, release note or sales conversation claims "ODBC compatible" until a driver exists and has been verified on a clean host. A withheld claim is cheap; a withdrawn claim is not.
- If a driver is commissioned later, it exposes the same `v_*` views with the same read-only role — it is another transport for §11.3, not a new data path.

### 11.5 One rule, four surfaces (`IG-06`)

API, XML, SQL and file import all reach the same command bus and query services. `IG-06` closes only when a single business rule — a statutory resolution, a period lock, a permission, a currency rule — is changed in one place and observed to change on all four surfaces in the same test run.

| ID | Criterion |
|:--|:--|
| `AC-INT-07` | A restricted-dialect violation is refused, and no statement can read a base table through the SQL surface |
| `AC-INT-08` | The SQL surface returns money as integer minor units and invariant text, and a client that sums the integers obtains the exact total |
| `AC-INT-09` | An XML envelope carrying `<ALTERID>` in descending order imports identically to one carrying none |
| `AC-INT-10` | Disabling the XML listener leaves the API, SQL and import surfaces unaffected, and the reverse |

---

## 12. Banking Reconciliation and Research Limitations (`AD-26`)

### 12.1 The equation and its signs

`05` §4.2–4.3 states the reconciliation correctly; this is the authoritative restatement, because a sign error here is the single most common defect in a BRS implementation.

```
balance_per_bank = balance_per_books
                 + unpresented withdrawals      (cheques issued, not yet presented)
                 − uncredited deposits          (deposits recorded, not yet credited)
                 ± unmatched adjustments
```

| Item | Sign | Why the direction is what it is |
|:--|:--:|:--|
| Unpresented cheque | **+** | The books already reduced the balance; the bank has not paid yet, so the bank's figure is **higher** |
| Uncredited deposit | **−** | The books already increased the balance; the bank has not received it, so the bank's figure is **lower** |
| Bank charge not in the books | adjustment **−** | Creating the book entry from the statement line brings the books down to the bank |
| Interest credited by the bank | adjustment **+** | The book entry from the statement line brings the books up to the bank |

Worked: `100 000.0000 + 5 000.0000 − 8 000.0000 = 97 000.0000`, with two unpresented cheques of 2 500.0000 each and one uncredited deposit of 8 000.0000. Both sides agree at 97 000.0000 **with three open items**, and none of the three touches the general ledger.

**A reconciliation with open items is correct, not incomplete.** Presenting an open item as an error is how an accountant learns to stop trusting the report.

### 12.2 Reconciliation is an aggregate, never a flag

The research recorded reconciliation state failing to persist across a session (`UC-01`), so Finvia does not model it as a boolean on a voucher. Statement, statement line, match and adjustment are rows with audit stamps, which makes persistence structural: there is no code path that could forget it, and a restart cannot lose it.

| Rule | Detail |
|:--|:--|
| No ledger effect from matching | A match never changes a balance; an **adjustment** does, and it is a real voucher with an audit trail |
| Value date independence | The reconciliation uses the statement's value date for matching and the voucher's posting date for the ledger; neither rewrites the other |
| Statement validity | `opening + Σ lines ≠ closing` refuses the whole import and stores nothing |
| Statement idempotency | Fingerprint of `(account, period, opening, closing, line count, content hash)`; a re-import of the same file is a no-op |
| Line deduplication | `(account, value date, amount, bank reference)` plus the running balance when present |
| Matching tolerance | **Zero** on amount (R9). A near-match is a *candidate*, never an automatic match |
| Ambiguity | Two candidates with equal top score produce no automatic match; both are surfaced |
| Payment batch | Reconciles as one statement line while its constituent vouchers remain individually visible |

### 12.3 Unresolved research limitations, carried explicitly

| Limitation | Consequence for Finvia | Claim status |
|:--|:--|:--|
| BRS persistence across save/exit/restart never verified (`VAL-03`; `UC-01`) | Finvia implements persistence structurally (§12.2) and tests it independently | Parity claim **withheld** until `IG-04` closes |
| Pre-book unpresented cheques in an opening BRS never verified (`VAL-04`) | Opening BRS supports pre-book items as first-principles design; a fixture proves the arithmetic, not the source behaviour | Withheld |
| Instrument output (cheque printing, CTS layout) never verified (`VAL-05/VAL-06`) | Designed from the instrument specification; `IG-04` gates the claim | Withheld |
| Native `Bank Reconciliation` report export returns `LINEERROR` | Finvia **synthesises** the statement from its own aggregate and does not depend on any exported report | No dependency |
| Automatic matching was never observed live (`GAP-W5-01`) | Tiered scoring is designed, threshold-parameterised and ambiguity-refusing; fixtures prove the scoring, not the source engine | Withheld |
| ₹1 000 discrepancy between the static opening ledger balance and the register view; ₹15 500 opening-stock baseline difference | These are **research-environment artefacts** of a static report versus a computed register, and of an incomplete opening stock. They are not target values, not regression targets and not Finvia behaviour | Not applicable |
| Live bank feeds and e-payment were blocked by the research edition (`CR-02`) | Finvia does not gate banking on edition; connectivity is credential-dependent | Independent |

A limitation that is written down is a support answer. A limitation that is not is a bug report from a customer.

### 12.4 Acceptance criteria

| ID | Criterion |
|:--|:--|
| `AC-BNK-09` | The equation holds exactly after every match, adjustment, restart and re-import |
| `AC-BNK-10` | An unpresented cheque increases the bank-side figure and an uncredited deposit decreases it; a sign inversion fails the test |
| `AC-BNK-11` | Value-date matching never alters a posting date or a ledger balance |
| `AC-BNK-12` | Reconciliation state is reconstructed from the aggregate after a crash, with no stored flag consulted |
| `AC-BNK-13` | A near-match inside a 1 paisa difference is surfaced as a candidate and never auto-matched |

---

## 13. Synchronisation Independent of `<ALTERID>` (`AD-27`)

### 13.1 Why the source counter cannot be the cursor

The frozen research classifies `<ALTERID>` as an internal local counter, not an authoritative change-data-capture watermark: it can have gaps, bulk staging is non-deterministic in how it assigns values, and a restore resets it (`checkpoint` §2; supplement §2 item 1; `VERIFICATION-REPORT` §4 item 3). A sync cursor built on it would miss changes after a restore and duplicate them after a bulk import — silently, because a gap looks like "nothing changed".

`06` §6.3 specifies a per-company monotonic `seq` for downstream changes but names no table, which leaves the upstream half undefined. This section defines both halves.

### 13.2 The change log

```
plt_change_log
  company_id     char(26)  not null
  seq            bigint    not null   -- per company, allocated in-transaction
  entity_type    text      not null   -- voucher | ledger | item | party | employee | ...
  entity_id      char(26)  not null
  op             text      not null   -- insert | update | delete_logical
  version        integer   not null   -- aggregate version after the change
  payload_hash   char(64)  not null   -- hash of the changed row's business columns
  command_id     char(26)  not null   -- the command that caused it
  occurred_at    timestamptz not null -- server clock
  prev_hash      char(64)  not null   -- chain over (prev_hash, company_id, seq, payload_hash)
  entry_hash     char(64)  not null
  primary key (company_id, seq)
  unique      (company_id, entity_type, entity_id, version)
```

| Property | Mechanism |
|:--|:--|
| One entry per committed change | Written in the **same transaction** as the command, exactly like the audit row and the outbox row |
| No gaps | `seq` is allocated from a per-company counter row taken `FOR UPDATE` when the entry is written; a rolled-back command releases the counter value with its transaction, so no number is consumed |
| No out-of-order visibility | Because the counter lock is taken on the commit path and held to commit, a reader at `seq = n` can never later discover a committed entry at `n − 1`. This is the difference between a change log and a bare database sequence, and it is why the counter is transactional |
| Cost, stated | Commits within one company serialise briefly on that counter. This is the same contention class as per-company document numbering and is acceptable for a ledger whose write throughput is bounded by its postings, not by this row. If a company ever exceeds the measured ceiling, the escape is to shard the counter by `entity_type` with one watermark per type — never to permit unordered visibility |
| No duplicates | The unique constraint on `(company_id, entity_type, entity_id, version)` makes a second entry for one version impossible |
| Tamper evidence | `entry_hash` chains over `prev_hash`; a deleted or edited entry is detectable, and the chain is verified on backup, restore and audit export |
| Ordering | Server `seq` only. No device clock, no source counter, no wall-clock tiebreak |

### 13.3 Three tables, three purposes

Conflating these is the most likely implementation error, so they are separated explicitly.

| Table | Purpose | Consumer | Ordered by |
|:--|:--|:--|:--|
| `plt_outbox` | Dispatch work **after** commit (projections, documents, webhooks) | Internal workers | Enqueue time |
| `plt_change_log` | Tell **other sites** what changed, in order | Sync clients | `seq` per company |
| `plt_audit_event` | Statutory field-level delta, immutable, MCA | Auditors, `audit.read` | Event time + chain |

The outbox is not a sync feed (it can be pruned after dispatch); the change log is not an audit trail (it records that a row changed and its hash, not the field deltas); the audit trail is not a sync feed (it is not ordered per company for replay).

### 13.4 Cursor, snapshot and tail

| Step | Rule |
|:--|:--|
| Snapshot | A new device receives a consistent snapshot at `seq = S` (taken in one transaction, with the manifest recording `S`) |
| Tail | It then pulls `since = S`, receiving ordered entries; a batch is applied in one local transaction and the cursor advances only after commit |
| Incremental | A steady-state device pulls from its acknowledged cursor; nothing else |
| Acknowledgement | Per device, so a lost device does not hold the global cursor back |
| Pruning | Entries are retained for the audit retention period. A device whose cursor is older than the retention receives a fresh snapshot, not a gap |

### 13.5 Drift detection

Ordered entries prove that every change the server *knew about* arrived. They do not prove the two sides hold the same data. A nightly job computes a **partition checksum** per `entity_type` (hash over ordered `(entity_id, version, payload_hash)`) for the server and, where online, for each writable site.

| Result | Action |
|:--|:--|
| Checksums equal | Nothing |
| Mismatch | Report the partition and the first divergent `entity_id`; the site re-pulls that partition from its last common version |
| Repeated mismatch after re-pull | Open a reconciliation case with both checksum histories; **never** wipe and re-copy automatically |

A full silent re-copy is how a replica deletes the one record that mattered. The repair is targeted, reported and reversible.

### 13.6 External identifiers, including `<ALTERID>`

```
iox_external_ref
  company_id     char(26)
  source_system  text        -- tally | bank | portal | erp
  entity_type    text
  external_id    text
  internal_id    char(26)
  external_attr  jsonb       -- opaque: alterid, guid, masterid, ...
  first_seen_at  timestamptz
  last_seen_at   timestamptz
  primary key (company_id, source_system, entity_type, external_id)
```

| Rule | Detail |
|:--|:--|
| `<ALTERID>` is an attribute | Stored in `external_attr` for diagnostics and round-tripping; never ordered by, never compared for recency, never used as a cursor |
| Absence is not deletion | A source record that stops appearing in an export is not marked deleted; deletion needs an explicit signal or a human decision |
| Change means change | A differing `ALTERID` does not imply a differing record; the payload hash decides |
| Round-trip fidelity | On export, the original external identifiers are returned unchanged where the mapping knows them, so a source system's own tooling is not confused |

### 13.7 Rebuild

A corrupted local database is rebuilt from the latest snapshot plus the tail, and the result is verified by comparing balances and partition checksums to the server's. Unacknowledged local commands are replayed only if their `command_id` is unknown to the server — which is what makes replay safe (`§9.2`).

### 13.8 Acceptance criteria

| ID | Criterion |
|:--|:--|
| `AC-SYNC-15` | A restore that resets a source counter changes no Finvia cursor and loses no change |
| `AC-SYNC-16` | `seq` has no gaps after a rolled-back command, and no duplicate after a retry |
| `AC-SYNC-17` | Rebuilding from snapshot + tail reproduces identical balances and identical partition checksums |
| `AC-SYNC-18` | An import carrying descending or repeated `<ALTERID>` values produces the same result as one carrying none |

---

## 14. Supersession, Downstream Amendments and Approval

### 14.1 Supersession register

Every row states the exact earlier clause that no longer governs, and what governs instead.

| # | Superseded clause | Replaced by |
|--:|:--|:--|
| 1 | `02` §5.1 row "Decimal \| stored as TEXT with a value converter \| native `numeric(19,4)`" | §1.2 — scaled integer on SQLite, portable domain on both |
| 2 | `02` §5.3 precision table's implicit two-decimal ceiling for payroll-derived amounts | §4.2 R7 — pay heads round at currency precision per head |
| 3 | `02` header and `AD-14` inputs: "210 functional + 26 non-functional" | §5.1 — 210 + 3 + 27 |
| 4 | `02` §13.1 design-gate statuses (DG-02/03/04 "open" without qualification) | §5.2 — qualified statuses, with what each still waits for |
| 5 | `03` §3.1 — primary keys `bigint identity` / `AUTOINCREMENT` | §5.4 — ULID primary keys; `bigint` only for server-side sequence columns |
| 6 | `03` §3.2 rows for Money, Quantity, Rate and FX ("`decimal(p,s)` stored as TEXT via value converter") | §1.2 |
| 7 | `03` §4.7 — `plt_offline_checkout` entity-level checkout gated by `locked_until_utc` | §3.2–§3.3 — company-level grant with `epoch`, `valid_until`, `superseded_by` |
| 8 | `03` §11.5 and §16 — all import batches in `bnk_import_batch`, owned by Banking; IOX owns no tables | §8.1–§8.2 — `dmg_import_batch` / `dmg_import_row`, owned by Data Management |
| 9 | `03` §17.1 — "Optional PostgreSQL RLS policies as defence-in-depth; default enforcement remains application-side" | §2.2 — mandatory, forced, on every PostgreSQL deployment |
| 10 | `03` §17.2 first bullet (TEXT storage) and its rounding sentence | §1.2 and §4.2 |
| 11 | `06` header "Gates supported: … `IG-03` (integration contracts), `IG-04` (offline sync), `AG-02` (data isolation acceptance)" | §5.2/§5.3 — `IG-06`, `IG-07`, `AG-04` |
| 12 | `06` §3.1 "three layers" as the complete model | §2.1 — six layers, the first three being those three |
| 13 | `06` §3.6 — "RLS enabled on hosted deployments" | §2.2 |
| 14 | `06` §6.1 — "Lease holder" roles and `COMPANY_NOT_LEASED_HERE` | §3.6 — `COMPANY_NOT_CHECKED_OUT` and the checkout vocabulary |
| 15 | `06` §9.2 — "ODBC / SQL views" as one capability | §11.3–§11.4 — SQL-over-HTTP delivered; native ODBC separate and unverified |
| 16 | `06` §14 acceptance index — `AC-SYNC-01…06`, count 6 | §5.5 — index regenerated from the text; `AC-SYNC` now runs to 18 |
| 17 | `07` header and §0.1, §4 — "210 functional + 3 constraint + 26 NFR" | §5.1 |
| 18 | `07` §0.1 — design gates "closed by documents 02, 04, 05 and 06 except where noted in §11" | §5.2 — per-gate status, including the three that are only partly closed |
| 19 | `07` §7.2 — the `IG`/`AG` definitions (accounting engine, integration contracts, offline sync, functional/isolation/performance acceptance) | §5.2/§5.3 — canonical definitions and the remap table |
| 20 | `07` M12 — "Read-only ODBC views" as a deliverable | §11.4 — SQL-over-HTTP is the deliverable; ODBC is unscheduled and unclaimed |
| 21 | `TESTING-STRATEGY` §1.3 — "26 NFRs", "15 gate/checkpoint validations" | §5.1, §5.2 |
| 22 | `TESTING-STRATEGY` §1.3 — "allowable tolerance of ±0.0001 for all financial calculations" | §4.4 — exact equality; tolerance only for non-posted analytics |
| 23 | `TESTING-STRATEGY` §2 and §6.3 — `G-n` build gates ("6"), with `G1`–`G3` defined and `G6` used for BRS | §5.3 — deprecated aliases with a fixed remap |
| 24 | `TESTING-STRATEGY` §1.3 output-format artefacts (`numeric(19,4)` boundary tests written as if the SQLite column were numeric) | §1.4 — the portable domain is the tested boundary |

Nothing else in documents 02–07 or the testing strategy is superseded. In particular `AD-01`…`AD-14`, the technology stack, the module map, the three SPIs, the accounting and statutory engines, the audit design, the backup design and every requirement identifier remain exactly as approved.

### 14.2 Downstream amendments required

These are the edits another owner must make so the documents agree with this one. They are listed rather than performed because `03` is owned by the database workstream and editing it here would recreate the divergence this document exists to end.

| Document | Amendment | Owner |
|:--|:--|:--|
| `03` §3.1 | Replace identity primary keys with ULID keys | Database workstream |
| `03` §3.2, §17.2 | Replace TEXT money/quantity/rate storage with scaled integers and the `CHECK` range | Database workstream |
| `03` §4.7 | Replace `plt_offline_checkout` with `plt_checkout` (company-level, epoch, `valid_until`, states) | Database workstream |
| `03` §11.5, §16 | Move import batches to `dmg_import_batch` / `dmg_import_row`; keep statement-specific columns in `bnk_statement` | Database workstream |
| `03` §17.1 | Make RLS mandatory, forced, and catalog-verified | Database workstream |
| `03` §18 | Add `plt_change_log` and `iox_external_ref`; drop `alterid` from any cursor role | Database workstream |
| `06` §3.1, §3.6, §6.1, §9.2, §14 | Apply rows 12–16 of §14.1 | Security workstream |
| `07` §0.1, §4, §7.2, M12, §12 | Apply rows 17–20 of §14.1 | Delivery workstream |
| `TESTING-STRATEGY` §1.3, §2, §6.3 | Apply rows 21–24 of §14.1 | Testing workstream |
| `01` (frozen) | Record the `NFR` count erratum at the next authorised baseline revision; **no identifier is added or removed** | Owner |

### 14.3 Open items that remain the owner's

This addendum closes architecture questions. It cannot close these, and does not pretend to.

| Item | Question | Default in force |
|:--|:--|:--|
| `DG-02` | Drill-contract fixture (`VAL-16`) | Physical design as specified; claim withheld |
| `DG-05` | Key escrow policy | No vendor recovery; must be confirmed before the first company is encrypted |
| `L-01`…`L-10` | Statutory law | Features disabled, parameters `draft` (§7) |
| `S-01`…`S-06` | Security options, including the 90-day checkout window | Defaults as recorded in `06` §15 and §3.4 |
| `U-03` | ODBC write capability | Never |
| New | PDF generator: MIT alternative, or a paid QuestPDF licence | MIT alternative (§6.3) |
| New | Whether a native ODBC driver is ever commissioned | Not commissioned (§11.4) |
| `O-12` | PF wage definition; `include_holidays_in_paid_days` | `basic + DA`; holidays included |

### 14.4 Approval checklist

| # | Item | Resolved by | Evidence in this document |
|--:|:--|:--|:--|
| 1 | SQLite decimal storage, arithmetic, sorting, aggregation, comparison, overflow | `AD-15` | §1, `T-MONEY-01`…`08` |
| 2 | Mandatory PostgreSQL isolation and RLS | `AD-16` | §2 |
| 3 | Durable checkout, epoch fencing, expiry, takeover, divergent recovery | `AD-17` | §3, `AC-SYNC-10`…`14` |
| 4 | Exact equality for posted amounts and rounding rules | `AD-18` | §4, R1–R9 |
| 5 | Consistent requirement counts and gate identifiers | `AD-19` | §5, `T-DOC-01` |
| 6 | Dependency pinning and licence compatibility | `AD-20` | §6 |
| 7 | Statutory verification gates before activation | `AD-21` | §7 |
| 8 | Import quarantine, correction, validation, controlled retry | `AD-22` | §8, `AC-IMP-01`…`07` |
| 9 | Duplicate handling without assuming idempotency | `AD-23` | §9, `AC-IMP-08`…`12` |
| 10 | Verified proration, calendar periods, pay-head rounding | `AD-24` | §10, `AC-PAY-10`…`14` |
| 11 | XML and SQL-over-HTTP; ODBC separate and unverified | `AD-25` | §11 |
| 12 | Banking reconciliation and unresolved research limits | `AD-26` | §12 |
| 13 | Synchronisation without `<ALTERID>` | `AD-27` | §13, `AC-SYNC-15`…`18` |

### 14.5 Approval statement

With this document, the thirteen requested architecture questions have a single answer each, the fifteen cross-document conflicts have a stated resolution, and every superseded clause is named. The approved technology stack is unchanged; no requirement has been added, removed or renumbered; no frozen research document was edited; no Tally operation was performed and no company data was touched; no application code was written and no implementation started.

**Architecture approval remains the owner's decision.** On approval, Phase 4 begins at `M0` per `07` §2, with the §14.2 amendments as its first contract-freeze items — and with the statutory gates of §7 and the professional review of `L-01`…`L-10` running in parallel, as designed.

This statement records the status of the original `AD-15`…`AD-27` addendum. On 6 December 2026 the owner separately approved `AD-28`…`AD-33` below. Those decisions amend only the identified requirement wording, delivery boundaries and acceptance evidence. Under `AD-33`, formal M1 closure remains conditional on independent review and commitment of the final acceptance documentation; no other architecture or release gate is closed by that condition.

---

## 15. M1 Security Architecture and M13 Protection Delivery (`AD-28`, D1)

### 15.1 Decision

M1 finalizes the production security architecture: company and backup protection boundaries, key-provider interface responsibilities, key-version metadata and compatibility rules, rotation, customer recovery and offline operation. The existing per-company data-key and AES-256-GCM direction in `AD-09` remains the architecture baseline; the key derivation and operating parameters are documented and security-reviewed in M1, not silently inferred from Tally.

M1 does not claim that production Vault encryption, encrypted backups or cryptographically signed manifests have shipped. Their production implementation, migration, recovery exercises and operational controls are M13 deliverables. The existing checksum/integrity manifest remains required for M1 backup verification; a SHA-256 checksum is not a digital signature. Baseline data protection, authentication, authorization, isolation, audit integrity, secret handling and recoverability are not deferred or weakened. Explicit security acceptance is required before protected production use.

### 15.2 Interfaces and versioning contract

The M1 design records separate interfaces for company unlock/key lifecycle and backup protection/restore. They do not reuse user authentication or permission checks as encryption keys, and backup protection does not depend on the company being online. The key envelope records a stable key identifier, format/key version and the algorithm/KDF identifiers and parameters needed to interpret it. A reader must reject an unknown or unsupported version; it must not guess, downgrade or silently fall back. Rotation and recovery preserve the previous version until a verified transition is complete.

The customer controls encryption and recovery credentials. Recovery must work offline using customer-held material; there is no universal master password or mandatory vendor key escrow. Credential loss may make protected data unrecoverable and must be clearly disclosed before activation. Exact user-flow and credential-sharing choices across the independent controls are recorded in the M1 security design.

### 15.3 Requirement and milestone amendments

| Existing requirement or clause | Explicit amendment |
|:--|:--|
| `REQ-SEC-003`, `NFR-SEC-01`, `DG-05`, `AD-09` | Finalize the architecture and interfaces in M1; implement and security-accept production Vault encryption in M13. Customer-controlled keys replace any interpretation of a universal master credential. |
| `REQ-DMG-001/002`, `NFR-DAT-03/05`, `AD-10`, `DG-07` | M1 backup consistency, integrity checks, restore validation and recovery requirements remain. Production encrypted backups and cryptographically signed manifests are M13; checksums are not signatures. |
| `REQ-SEC-004` | The explicit data-loss warning applies when the customer enables the optional Finvia Vault protection, not to company login or permission administration. |

No baseline recoverability, integrity, audit, access-control or secret-handling requirement is waived. `01` §14 records the formal amendment without renumbering or deleting the original requirements.

## 16. Historical Audit Anomalies and Evidence (`AD-29`, D2)

Historical databases, corrupted archives, recovered backups and incident evidence are preserved in place. Historical audit anomalies are not repaired, deleted, rewritten, filtered from results or suppressed. Technical acceptance uses independently verified clean fixtures and reports them separately from historical contaminated or unresolved evidence. A likely test-contamination classification is not proof of provenance; unresolved anomalies remain explicitly unresolved.

The M13 customer-facing workflow must provide controlled repair/recovery and reconciliation with before-and-after exception reporting. It must preserve the original evidence and audit trail, identify every proposed and completed change, and never turn a historical anomaly into a clean result by rewriting its history. This scopes `REQ-DMG-004`; it does not weaken `REQ-PLT-013`, `NFR-INT-02/05` or audit-chain verification.

## 17. Testing and Quality Bar (`AD-30`, D3)

Reviewed M1 test scope and coverage floors remain unchanged. The separate minimum for each critical financial calculation engine is 95% line coverage, with every documented worked example and every defined critical financial and security scenario verified. A percentage does not substitute for scenario verification, requirement traceability, independent expected values or a passing test; tests must not be weakened, skipped or removed to obtain a pass.

Property-based testing, fault injection, mutation testing and end-to-end business-process acceptance testing are required techniques for the critical financial and security scopes. Statutory calculations require professional verification against applicable primary authority before production release; automated fixtures alone do not constitute professional sign-off.

Performance testing progresses at 10,000, 100,000 and 1,000,000 vouchers. Before performance acceptance is enforced, the owner must approve reference hardware, representative workloads and measurable budgets (including concurrency, data shape and measurement conditions). Existing `NFR-PRF` values remain proposals until that basis is recorded; no performance result is implied by this decision.

## 18. Customer-Controlled, Offline Security (`AD-31`, D4)

Company authentication, user permissions, optional Finvia Vault encryption and backup encryption are independent security controls with separately documented authorization, lifecycle and recovery behavior. Customer-controlled encryption and recovery credentials remain usable offline. There is no universal master password and no mandatory vendor key escrow. Company authentication and permissions cannot be presented as a substitute for encryption, nor can Vault unlock be treated as authorization to perform company actions.

Finvia adopts Tally-style security usability as a product objective only. It makes no claim to know or reproduce Tally's proprietary internal implementation. Detailed key custody and recovery mechanisms must be finalized before encrypted companies are activated; M13 production activation also requires explicit security acceptance.

## 19. Owner-Controlled Repository and Isolated Hosted CI (`AD-32`, D5)

The source repository is private and controlled by the owner; two-factor authentication is required. Before initial upload, scan the complete Git history. Do not upload credentials, actual accounting data, backups, proprietary binaries or raw research captures. Hosted CI uses isolated environments. The owner's main PC is never a self-hosted runner. Specialized Windows PostgreSQL recovery tests run only in a dedicated isolated environment. No paid service is adopted without explicit owner approval.

Local test results and hosted CI results are separate evidence classes and must be labelled as such. A local pass cannot be reported as hosted verification. Subject only to the M1-closure disposition in `AD-33` §20, missing hosted artifacts remain an acceptance or release gap until collected from the isolated workflow.

---

*End of the original `FINVIA-PHASE3.8-ADDENDUM-v1.0` body. Where this document and an earlier one disagree, this one governs and §14.1 names the clause. The owner-approved amendment below is part of the authoritative addendum.*

## 20. M1 Specialized Hosted PostgreSQL Recovery Disposition (`AD-33`, D6)

### 20.1 Context

The specialized `postgres-m1-recovery.yml` workflow has no hosted runs. The retained local
six-profile recovery and hosted single-role/separated-role conformance provide complementary
assurance, but neither proves that the specialized workflow executed. The owner defers that
execution until a dedicated isolated Windows runner is used. The owner's main PC cannot be
registered, and any paid runner requires separate approval.

### 20.2 Decision

The owner approves deferring hosted execution of both the `current` and `populated-prior`
profiles in `postgres-m1-recovery.yml` for formal M1 closure. For this closure decision only,
the accepted replacement assurance is the combination of:

1. The retained owner-run, isolated six-profile PostgreSQL recovery evidence: profiles 1–6,
   five direct upgrades, six rollback scenarios and 12/12 valid audit chains.
2. Successful hosted PostgreSQL single-role and separated-role conformance in `ci.yml` Run
   `47616401529` at commit `1373a8d16bb7ee6af710352d9f0d161995b28bf8`.

This is a documented substitution for the M1 closure evidence requirement, not a claim that the
specialized hosted recovery workflow ran or that local evidence is hosted evidence. The
specialized hosted `current` and `populated-prior` recovery remains mandatory before production
release.

### 20.3 Amendment to AD-32 acceptance evidence

This decision narrowly amends the final acceptance requirement in `AD-32` §19: the absence of
hosted `current` and `populated-prior` recovery artifacts is accepted for M1 closure only when
the replacement assurance in §20.2 is recorded and independently reviewed. The specialized
hosted recovery remains a pre-production-release gate. All other AD-32 requirements remain
unchanged, including private owner-controlled hosting, isolated hosted CI, separate evidence
labelling, the prohibition on using the owner's main PC as a runner, use of a dedicated isolated
Windows environment for specialized recovery, and separate approval before any paid service.

### 20.4 Preserved requirements and consequences

Historical audit anomalies, the orphaned audit head and the December 3 negative-test fixtures
remain preserved without deletion, repair, rewriting or integrity exceptions. No further
investigation is required for M1 closure. Customer-data recovery and reconciliation obligations
remain under `AD-29` for the applicable later milestone.

The owner approves the documented requirement traceability/naming transition and the M1/M13
backup implementation boundary. M1 closure does not waive production durability, Vault
encryption, encrypted backup, signed-manifest, security acceptance, operational RPO/RTO, or other
M13 and release gates. The three moderate mobile npm vulnerabilities remain subject to assessment
and documented disposition before release. `DG-05`/`D-07` approval remains mandatory before the
first company is encrypted; the approved Finvia Vault, optional encrypted backup and
customer-controlled recovery architecture remain in force.

The owner's approval of formal M1 closure takes effect only after `AD-33` and the final acceptance
documentation have received independent review and have been committed. The owner separately
authorizes M2 planning and contract finalization only after formal M1 closure; this does not
authorize M2 implementation.

---

*End of owner-approved `AD-33` amendment.*
