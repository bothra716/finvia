# Development checkpoint

Updated 30 November 2026. Read this first: it states what is done, what the build proves, what is
unexecuted, and exactly how to resume.

## Commits

| Commit | Scope | State |
|:--|:--|:--|
| `9b77763` | M0 — repository and engineering foundation | Complete |
| `e73034b` | M1 — platform kernel | Complete |
| `2afdc39` | M1 — provider model conformance, CI drift gate, notices | Complete |
| `538de9b` | M1 — sessions, audit checkpoints, field masking | Complete |
| `566727b` | M1 — checkpoint and resume steps | Complete |
| (this commit) | M1 finalisation — licence gate, financial range checks, skipped-not-passed, `03` amendments, PostgreSQL provisioning | Complete |

No remote is configured; nothing has been pushed.

## M1 functionality

Command bus with one transaction per command and in-transaction idempotency; outbox; per-company audit
hash chain with append-only checkpoints; Argon2id identity with revocable, device-bound sessions and
rotating refresh tokens; permissions, roles and declarative field masking; company isolation at filter,
key, trigger and RLS level; effective-dated statutory parameters with the activation gate; exact
`Money4`/`Qty4`/`Rate6`/`FxRate8` over scaled integers; fiscal periods with locking; two providers over
one model.

## Verification — actual results

| Check | Result |
|:--|:--|
| `dotnet format --verify-no-changes` | clean |
| `dotnet restore --locked-mode` (CI=true) | succeeded |
| `dotnet build -c Release` | succeeded, **0 warnings** |
| `dotnet test -c Release` | **119 passed, 0 failed, 1 skipped** |
| · Finvia.UnitTests | 41 passed |
| · Finvia.ArchitectureTests | 30 passed (includes the new licence gate) |
| · Finvia.IntegrationTests | 39 passed, **1 skipped** (PostgreSQL conformance) |
| · Finvia.AcceptanceTests | 9 passed |
| Migration drift, SQLite and PostgreSQL | no pending changes |
| SQLite `database update` on a scratch file | `InitialCreate`, `AddAuditCheckpoint`, `AddStatutoryParameterRangeChecks` applied |
| `dotnet list package --vulnerable --include-transitive` | no vulnerable package in any project |
| `scripts/check-secrets.sh --all` | clean |

### The single skipped test

`PostgresConformanceTests.The_ping_pipeline_behaves_identically_on_postgresql` is reported by the runner
as **skipped**, not passed, because `FINVIA_POSTGRES` is unset. It runs the full pipeline — idempotent
replay, audit chain verification — against a real PostgreSQL and fails the suite if any of it diverges.

## PostgreSQL on this machine

| Fact | Value |
|:--|:--|
| Installed | PostgreSQL 17.6 (`C:\Program Files\PostgreSQL\17`) and 18.6 (`...\18`) |
| Running | **18.6**, service `postgresql-x64-18`, listening `0.0.0.0:5432` (PID 4732) |
| 17.6 | installed, service `postgresql-x64-17` **stopped** |
| Requirement | PostgreSQL 15+ — **met** (18.6) |
| Authentication | `pg_hba.conf` requires **scram-sha-256** on every local and host line, so a password is required; no password is stored in the repository and none was guessed or reset |

### Owner action required (once)

```powershell
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" -h 127.0.0.1 -p 5432 -U postgres `
  -v ON_ERROR_STOP=1 -v pw='<choose-a-password>' -f scripts/provision-postgres-test.sql
```

That script creates only `finvia_test` (role, non-superuser) and `finvia_test` (database), grants the
role ownership of `public` inside that database, and touches nothing else — every statement is guarded
by an existence check. Then, without writing the password into any file:

```bash
FINVIA_POSTGRES="Host=127.0.0.1;Port=5432;Database=finvia_test;Username=finvia_test;Password=<the-password>" \
  dotnet test tests/Finvia.IntegrationTests --filter FullyQualifiedName~PostgresConformanceTests
```

Expected: the skip disappears and the test runs. The migrations apply from
`Finvia.Persistence.Postgres` on first run.

## Not executed, and why

1. **PostgreSQL conformance and RLS verification.** Correctly reported as skipped. Blocked only on the
   one-time provisioning above; the suite and the migrations are ready.
2. **PostgreSQL row-level-security behaviour under a second role.** Cannot be proved until 1 is done.

## Carried forward (not started)

1. npm-side licence gate (the NuGet side is now automated by `LicenseAllowlistTests`).
2. `CHECK` bounds for posted voucher amounts — no table carries an amount until M3.
3. Extending `03-DATABASE-DESIGN.md` §22 as later modules create their tables.

**M2 has not been started.** No M2 code, schema or document change exists.

## Resume

```bash
cd ~/OneDrive/Desktop/finvia
git log --oneline -3
dotnet build Finvia.slnx -c Release
dotnet test Finvia.slnx -c Release      # expect 119 passed, 0 failed, 1 skipped
bash scripts/check-secrets.sh --all
```

Then run the two commands in "Owner action required", record the PostgreSQL result, and only after that
criterion passes consider M1 closed. Do not begin M2 without owner approval.
