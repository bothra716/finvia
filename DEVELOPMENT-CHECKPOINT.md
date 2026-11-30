# Development checkpoint

Updated 30 November 2026 (end of session). Read this first: it says what is done, what the build proves,
what is pending, and exactly how to resume.

## Commits

| Commit | Scope | State |
|:--|:--|:--|
| `9b77763` | M0 — repository and engineering foundation | Complete, 41 tests |
| `e73034b` | M1 — platform kernel (command bus, audit, outbox, identity, authorisation, isolation, parameters, precision, periods, both providers) | Complete, 96 tests |
| `2afdc39` | M1 — cross-provider model conformance, CI migration-drift gate, third-party notices, M1 checkpoint | Complete, 102 tests |
| `538de9b` | M1 — sessions with refresh rotation, audit checkpoints, field masking | Complete, 114 tests |

No remote is configured and nothing was pushed.

## M1 — what exists now

| Component | What exists | Where |
|:--|:--|:--|
| Command bus | One entry point, one transaction per command, in-transaction idempotency record, denial audited | `src/Finvia.Modules.Platform/Infrastructure/CommandBus.cs` |
| Outbox | Event written in-transaction, dispatched after commit, consumers dedupe by event id | `Infrastructure/Outbox.cs` |
| Audit | Per-company hash chain with verification, append-only trigger, and **checkpoints** that expose entries deleted from the end of the chain | `Infrastructure/AuditTrail.cs`, both migrations |
| Identity | Argon2id, progressive lockout, signed access tokens, **sessions with rotating refresh tokens and device binding** | `src/Finvia.Modules.Security/Identity/` |
| Authorisation | `resource.action` permissions, roles/grants/assignments, one evaluator, deny by default, **field masking** (`[SensitiveField]`) | `Authorization/PermissionPolicy.cs`, `Authorization/FieldMasking.cs` |
| Company isolation | `company_id` NOT NULL, composite keys and FKs, query filter that throws when unset, SQLite company triggers, PostgreSQL RLS with `FORCE` | `Finvia.Persistence/`, migrations |
| Parameter store | Effective-dated rows, `draft`/`cited`/`active`, activation gate with the six stable codes, resolution by transaction date with no fallback | `Infrastructure/StatutoryParameterStore.cs` |
| Precision | `Money4`, `Qty4`, `Rate6`, `FxRate8` over scaled integers; INTEGER on SQLite, `numeric` on PostgreSQL | `src/Finvia.Kernel/Primitives/` |
| Period model | Fiscal periods, non-overlapping ranges, lock and `books_locked_until` refusal | `Infrastructure/CompanyContext.cs` |
| Dual provider | Separate migration assemblies, one model, drift check in CI, model-level conformance tests | `src/Finvia.Persistence.{Sqlite,Postgres}` |
| HTTP surface | `/health`, `/health/live`, `/health/ready`, `/api/session/login`, `/api/session/refresh`, `/api/session/logout`, `/api/ping` | `src/Finvia.Api/` |

## Verification at this checkpoint (run locally, all green)

| Check | Result |
|:--|:--|
| `dotnet build Finvia.slnx -c Release` | succeeded, **zero warnings** |
| `dotnet test Finvia.slnx -c Release` | **114 passed, 0 failed** (41 unit, 38 integration, 26 architecture, 9 acceptance) |
| `dotnet format Finvia.slnx --verify-no-changes` | clean |
| `dotnet ef migrations has-pending-model-changes` (both providers) | no pending changes |
| `bash scripts/check-secrets.sh --all` | clean |
| SQLite migrations applied in every integration run | `InitialCreate` + `AddAuditCheckpoint` |

### M1 exit criteria

| Criterion | Evidence |
|:--|:--|
| Idempotent replay | `CommandPipelineTests.Ping_is_applied_once_and_its_replay_returns_the_stored_result` |
| Audit entry with a valid chain | same test, plus `AuditTrail.VerifyAsync` and checkpoint tests |
| Permission denial | `A_command_without_its_permission_is_refused_and_the_denial_is_audited`; HTTP 401 refusal |
| Cross-company rejection at constraint **and** filter | `IsolationTests` (filter, stamped write, raw insert across companies, unset scope) |
| Parameter resolution by date | `StatutoryParameterTests.Resolution_is_by_transaction_date_and_never_falls_back` |
| Identical behaviour on both providers | model conformance proved (`ProviderModelConformanceTests`); SQL execution **not executed** — see below |

## Failed or unexecuted tests — read before claiming M1 complete

1. **PostgreSQL conformance is skipped, not passed.** `PostgresConformanceTests` self-skips with an
   explicit message when `FINVIA_POSTGRES` is unset; no PostgreSQL server exists on this machine. The
   PostgreSQL migrations are generated, reviewed and drift-checked, and the model is proved identical to
   SQLite by `ProviderModelConformanceTests`, but **no PostgreSQL SQL has been executed**. The M1 exit
   criterion "identical behaviour on both providers" is therefore only half verified.
   To close it: provision any PostgreSQL 15+ instance, then
   `FINVIA_POSTGRES="Host=...;Database=...;Username=...;Password=..." dotnet test tests/Finvia.IntegrationTests --filter FullyQualifiedName~Postgres`.
2. Nothing else failed. No test was disabled, skipped or weakened to reach green.

## Pending (carried, not started)

1. PostgreSQL execution of the conformance suite (above).
2. An automated licence allowlist scan over the SBOM; `THIRD-PARTY-NOTICES.md` is still maintained by hand.
3. A database-level money-range `CHECK` on the first table that carries posted amounts (AD-15 §1.4); the
   value types enforce the domain today.
4. Writing the applied schema decisions (ULID keys, scaled money, checkpoint table, RLS) back into
   `03-DATABASE-DESIGN.md`.
5. Field masking is implemented and unit-tested but not yet consumed by any read path, because no module
   exposes a read model yet — M2's master screens are where it first applies.

**M2 has not been started.** No M2 code, schema or document change exists.

## Resume tomorrow

```bash
cd ~/OneDrive/Desktop/finvia
git log --oneline -3                 # expect 538de9b at the top, tree clean
dotnet restore Finvia.slnx --locked-mode
dotnet build Finvia.slnx -c Release
dotnet test Finvia.slnx -c Release   # expect 114 passed, 0 failed
bash scripts/check-secrets.sh --all
dotnet ef migrations has-pending-model-changes -p src/Finvia.Persistence.Sqlite -s src/Finvia.Persistence.Sqlite
dotnet ef migrations has-pending-model-changes -p src/Finvia.Persistence.Postgres -s src/Finvia.Persistence.Postgres
```

Then either (a) close the PostgreSQL gap by pointing `FINVIA_POSTGRES` at an instance and running the
filtered integration suite, or (b) obtain owner approval to begin M2 and start with masters and
configuration. Do not begin M2 without that approval.
