# Development checkpoint

Updated 30 November 2026. This is the running record the owner reads first: what is done, what the
build proves, what is pending, and what is blocked.

## Commits

| Commit | Scope | State |
|:--|:--|:--|
| `9b777632c297ab2fa9e691087f65ab4e6366c104` | M0 — repository and engineering foundation | Complete, 41 tests |
| `e73034b` | M1 — platform kernel: command bus, audit, outbox, identity, authorisation, isolation, parameters, precision, periods, dual provider | Complete, 96 tests |

Nothing is pushed: no remote is configured, and pushing has not been authorised.

## M0 — complete

Solution of 24 projects, central exact pins with committed lock files, locked restore in CI, warnings as
errors, formatting verified, 19 architecture tests including a deliberate boundary violation that proves
the guard fires, web and mobile typechecking, secret scan hook, ADRs `AD-01`…`AD-27`, CI pipeline.
Verified by a fresh clone: restore → Release build → format → test, all green.

## M1 — complete

| Component | What exists | Where |
|:--|:--|:--|
| Command bus | One entry point, one transaction per command, idempotency record written in-transaction, denial audited | `src/Finvia.Modules.Platform/Infrastructure/CommandBus.cs` |
| Outbox | Event written in-transaction, dispatched after commit, consumer idempotency by event id | `Infrastructure/Outbox.cs` |
| Audit | Per-company hash chain, `SHA256(prev | seq | occurred | actor | command | entity | after)`, verification, DB-level append-only trigger | `Infrastructure/AuditTrail.cs`, both migrations |
| Identity | Argon2id (64 MiB, t=3, p=4, PHC string per user), progressive lockout, signed access tokens | `src/Finvia.Modules.Security/Identity/` |
| Authorisation | `resource.action` permission constants, role/role-grant/assignment tables, one evaluator, deny by default | `Authorization/PermissionPolicy.cs` |
| Company isolation | `company_id` NOT NULL, composite keys `(company_id, id)`, composite FKs, global query filter that throws when unset, SQLite company triggers, PostgreSQL RLS with `FORCE` | `Finvia.Persistence/`, migrations |
| Parameter store | Effective-dated rows, `draft` → `cited` → `active`, activation refused with stable codes, resolution by transaction date with no fallback | `Infrastructure/StatutoryParameterStore.cs` |
| Precision | `Money4`, `Qty4`, `Rate6`, `FxRate8` over scaled integers; INTEGER on SQLite, `numeric` on PostgreSQL | `src/Finvia.Kernel/Primitives/`, `Persistence/Converters/` |
| Period model | Fiscal periods, unique non-overlapping ranges, locked-period refusal, `books_locked_until` | `Infrastructure/CompanyContext.cs` |
| Dual provider | Separate migration assemblies, same model, same command pipeline, drift check in CI | `src/Finvia.Persistence.{Sqlite,Postgres}` |

## Verification at this checkpoint

| Check | Result |
|:--|:--|
| `dotnet build Finvia.slnx -c Release` | succeeded, zero warnings |
| `dotnet test Finvia.slnx` | **102 passed, 0 failed** (36 unit, 32 integration, 26 architecture, 8 acceptance) |
| `dotnet restore --locked-mode` with `CI=true` | succeeded |
| `dotnet list package --vulnerable --include-transitive` | no vulnerable package |
| Secret scan over tracked files | clean |
| SQLite schema | migrations applied by the same pipeline; money columns verified as INTEGER |
| PostgreSQL | migrations generated; **not executed** — no server available in this environment |

### The M1 exit criteria, point by point

| Criterion | Evidence |
|:--|:--|
| Idempotent replay | `CommandPipelineTests.Ping_is_applied_once_and_its_replay_returns_the_stored_result` |
| Audit entry with a valid chain | same test `+ The_audit_chain_detects_an_entry_that_does_not_link` |
| Permission denial | `A_command_without_its_permission_is_refused_and_the_denial_is_audited`, `CommandApiTests` 401/403 |
| Cross-company rejection at the constraint and the filter | `IsolationTests` (filter, stamped write, raw insert, unset scope) |
| Parameter resolution by date | `StatutoryParameterTests.Resolution_is_by_transaction_date_and_never_falls_back` |
| Identical behaviour on both providers | model-level conformance proved by `ProviderModelConformanceTests` (same tables, columns, keys and foreign keys; scaled values only ever INTEGER/numeric; no floating-point column; every company-owned entity filtered); SQL execution still **unproven** — the PostgreSQL suite self-skips without `FINVIA_POSTGRES` |

## Pending

1. **PostgreSQL execution.** The migrations, RLS policies and provider mapping are generated and
   reviewed, but no PostgreSQL instance exists here. The conformance test reports its skip explicitly
   rather than passing silently. This is the one M1 exit criterion that is implemented but unverified.
2. **Licence allowlist scanning** is still manual; `THIRD-PARTY-NOTICES.md` records the current set.
3. **DB-level money range CHECK** on `plt_statutory_parameter` is enforced in the value types only; the
   provider-specific literal (scaled integer vs `numeric`) is why it was not added generically. Add it
   with the first table that carries posted amounts.
4. **`03-DATABASE-DESIGN.md` amendments** (ULID keys, scaled money, checkout, RLS, change log) are
   applied in code but not yet written back into the design document.

## Blockers

None. Nothing requires the owner to unblock M2 work, but item 1 above cannot be closed without a
PostgreSQL instance or an owner decision to defer provider conformance to the milestone that ships it.
