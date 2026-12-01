# Development checkpoint

Updated 1 December 2026. Read this first: it states what is done, what the build proves, what is
unexecuted, and exactly how to resume.

## Commits

| Commit | Scope | State |
|:--|:--|:--|
| `9b77763` | M0 — repository and engineering foundation | Complete |
| `e73034b` | M1 — platform kernel | Complete |
| `2afdc39` | M1 — provider model conformance, CI drift gate, notices | Complete |
| `538de9b` | M1 — sessions, audit checkpoints, field masking | Complete |
| `566727b` | M1 — checkpoint and resume steps | Complete |
| `1b66ec3` | M1 finalisation — licence gate, financial range checks, skipped-not-passed, `03` amendments, PostgreSQL provisioning | Complete |
| `cf6b3c1` | M1 — PostgreSQL runtime conformance verified; `SET LOCAL` parameterisation, replay ordering and denial-audit commit fixed | Complete |

No remote is configured; nothing has been pushed.

## M1 functionality

Command bus with one transaction per command and in-transaction idempotency; outbox; per-company audit
hash chain with append-only checkpoints; Argon2id identity with revocable, device-bound sessions and
rotating refresh tokens; permissions, roles and declarative field masking; company isolation at filter,
key, trigger and RLS level; effective-dated statutory parameters with the activation gate; exact
`Money4`/`Qty4`/`Rate6`/`FxRate8` over scaled integers; fiscal periods with locking; two providers over
one model.

## Verification — actual results

Run on 1 December 2026 with `dotnet test Finvia.slnx -c Release --no-build` (`FINVIA_POSTGRES` unset, so
the PostgreSQL tests report as skipped rather than passing):

| Check | Result |
|:--|:--|
| `dotnet format --verify-no-changes` | clean |
| `dotnet restore --locked-mode` (CI=true) | succeeded |
| `dotnet build -c Release` | succeeded, **0 warnings, 0 errors** |
| `dotnet test -c Release` | **119 passed, 0 failed, 20 skipped** |
| · Finvia.UnitTests | 41 passed |
| · Finvia.ArchitectureTests | 30 passed (includes the licence gate) |
| · Finvia.IntegrationTests | 39 passed, **20 skipped** (the PostgreSQL tests) |
| · Finvia.AcceptanceTests | 9 passed |
| Migration drift, SQLite and PostgreSQL | no pending changes |
| SQLite `database update` on a scratch file | `InitialCreate`, `AddAuditCheckpoint`, `AddStatutoryParameterRangeChecks` applied |
| `dotnet list package --vulnerable --include-transitive` | no vulnerable package in any project |
| `scripts/check-secrets.sh --all` | clean |

### PostgreSQL against a real server

`scripts/run-conformance.ps1` runs the same tests with `FINVIA_POSTGRES` set, in a separate evidence
directory per run (`artifacts/postgres/<UTC run stamp>/`) so a later run cannot overwrite an earlier
result.

| Measure | Result |
|:--|:--|
| Total | 21 |
| Passed | **21** |
| Failed | 0 |
| Skipped | 0 |

Evidence: `artifacts/postgres/run-20261201T062902Z/Finvia.IntegrationTests.trx` (`warning="0"`) and its
`console.log`. PostgreSQL 18.6, single-role posture.

The 21 are the 19 runtime tests in `PostgresRuntimeTests`, the provider-model conformance test and the
ping pipeline. Together they prove, against the server rather than in memory: every migration applied and
none pending; `ENABLE` **and** `FORCE` row-level security on all fourteen tenant tables with exactly one
policy each; scoped reads, unset-scope reads returning nothing, and cross-company reads returning
nothing; writes refused by policy; the composite company-scoped foreign key; pooled connections not
leaking scope; `Money4`/`Rate6` parity with SQLite; both range constraints; a failed command leaving no
partial audit, outbox or idempotency row; replay returning the stored result with one audit entry;
concurrent duplicate claims rejected; the audit table refusing `UPDATE` and `DELETE`; a forged entry and
a truncated chain both detected (tamper tests run in a transaction that is rolled back, so the triggers
are never actually dropped); session rotation and device binding; period locking; the statutory
activation gate.

### Why these tests were skipped before, and what that hid

The provider had never been exercised. Turning it on exposed three product defects, all fixed in
`cf6b3c1`: `SET LOCAL app.company_id = $1` is not valid PostgreSQL and made every command fail; the
idempotency lookup ran before the transaction that carries the company scope, so RLS hid the stored
record and a retry re-applied the command instead of replaying it; and a denial audit was written outside
any transaction, so on PostgreSQL it was lost.

## PostgreSQL on this machine

| Fact | Value |
|:--|:--|
| Installed | PostgreSQL 17.6 (`C:\Program Files\PostgreSQL\17`) and 18.6 (`...\18`) |
| Running | **18.6**, service `postgresql-x64-18`, listening `0.0.0.0:5432` (PID 4732) |
| 17.6 | installed, service `postgresql-x64-17` **stopped** |
| Requirement | PostgreSQL 15+ — **met** (18.6) |
| Authentication | `pg_hba.conf` requires **scram-sha-256** on every local and host line, so a password is required; no password is stored in the repository and none was guessed or reset |
| Current role | `finvia_test` — non-superuser, owns schema `public` in database `finvia_test` |

### Role separation — written, reviewed, **not executed**

`08-ARCHITECTURE-DECISIONS-ADDENDUM` §2.3 requires the schema owner and the application runtime role to
be different. `scripts/provision-postgres-roles.sql` implements that and has **not been run**: it is
awaiting owner approval. Nothing in the current green result depends on it.

When it is approved, in this order:

```powershell
# 1. Create the roles, move ownership, apply grants. Takes no password argument.
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" -h 127.0.0.1 -p 5432 -U postgres -d finvia_test `
  -v ON_ERROR_STOP=1 -f scripts/provision-postgres-roles.sql

# 2. Set both passwords interactively; \password never echoes and never reaches a shell history.
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" -h 127.0.0.1 -p 5432 -U postgres -d finvia_test
#   finvia_test=# \password finvia_owner
#   finvia_test=# \password finvia_app
```

The script is one transaction, refuses if either role already exists, refuses if any object outside the
approved list would change hands, and raises rather than prints when a guarantee does not hold. It moves
ownership for an enumerated list of 16 tables and one trigger function, grants per table (no `DELETE`,
no `TRUNCATE`, `SELECT`/`INSERT` only on the append-only tables, nothing on `__EFMigrationsHistory`),
creates no default privileges, and removes `CONNECT` and `TEMPORARY` from `PUBLIC` as well as `CONNECT`
from `finvia_test`.

**After it runs, `finvia_test` can no longer connect**, so the suite must be run with `-SeparatedRoles`
from then on: `finvia_owner` applies migrations through `FINVIA_POSTGRES_OWNER` and `finvia_app` runs
everything else. That wiring exists in `PlatformHarness` and in the runner and is exercised by nothing
yet.

## Not executed, and why

1. **Role separation.** Script complete, deliberately not run: it changes privileges on a shared local
   server and needs the owner's approval first.
2. **The tamper tests under separated roles.** They drop a trigger, which requires table ownership. Under
   separation the runtime role does not own the tables, so those two tests must run on the owner
   connection. This is the first thing to fix when the roles are approved — before the first
   `-SeparatedRoles` run, not after a failure.

## Carried forward (not started)

1. npm-side licence gate (the NuGet side is automated by `LicenseAllowlistTests`).
2. `CHECK` bounds for posted voucher amounts — no table carries an amount until M3.
3. Extending `03-DATABASE-DESIGN.md` §22 as later modules create their tables.

**M2 has not been started.** No M2 code, schema or document change exists.

## Resume

```bash
cd ~/OneDrive/Desktop/finvia
git log --oneline -3
dotnet build Finvia.slnx -c Release
dotnet test Finvia.slnx -c Release      # expect 119 passed, 0 failed, 20 skipped
bash scripts/check-secrets.sh --all
```

Then, for the PostgreSQL result, run `scripts/run-conformance.ps1` and enter the password at the prompt.
Do not begin M2 without owner approval.
