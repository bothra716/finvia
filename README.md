# Finvia

An independent, AI-native business management and ERP platform providing accounting, inventory,
statutory compliance, payroll and reporting parity with TallyPrime 7.1, with cloud collaboration, open
APIs and document intelligence.

**Current milestone: M1 — platform kernel. Complete.**
The command bus, audit chain, outbox, identity, authorisation, company isolation, parameter store,
precision types and period model exist and are tested on SQLite. No accounting or synchronisation
behaviour exists yet, by design.

## Approved stack

C# / .NET 10 · ASP.NET Core · WPF + WebView2 · React + TypeScript · React Native / Expo ·
SQLite (single user, offline) · PostgreSQL (multi-user) · modular monolith.

## Prerequisites

| Tool | Version |
|:--|:--|
| .NET SDK | 10.0.400 (pinned in `global.json`, patch roll-forward only) |
| Node.js | 22 or later |
| npm | 11 or later |

## Layout

```
Finvia.slnx                  solution (SDK 10 native format)
src/
  Finvia.Kernel/             shared kernel: identifiers, module contracts
  Finvia.Contracts/          module facades and cross-module contracts
  Finvia.Persistence/        provider selection and mappings (M1)
  Finvia.Modules.*/          13 domain modules (Platform … Documents)
  Finvia.Api/                ASP.NET Core host, health endpoints
  Finvia.Desktop/            WPF + WebView2 shell
web/                         React + TypeScript client, shared by browser and desktop
mobile/                      React Native / Expo client
tests/
  Finvia.UnitTests/          domain and kernel tests
  Finvia.IntegrationTests/   both providers, real databases (M1 onward)
  Finvia.ArchitectureTests/  boundaries, pinning, precision, documentation contracts
  Finvia.AcceptanceTests/    end-to-end against the in-process API
  Fixtures/                  deliberate violations that prove the guards fire
docs/
  phase1-research/           frozen observation baseline
  phase2-research/           frozen research, evidence and checkpoints
  phase3-architecture/       requirements, architecture and decisions (01 … 08)
  adr/                       one record per accepted decision
.github/workflows/ci.yml     build, format, test and web build
```

## Commands

```bash
dotnet restore Finvia.slnx --locked-mode    # locked restore
dotnet build   Finvia.slnx                  # warnings are errors
dotnet test    Finvia.slnx                  # unit, integration, architecture, acceptance
dotnet format  Finvia.slnx --verify-no-changes
dotnet run --project src/Finvia.Api         # health at /health, /health/live, /health/ready

# migrations: the schema is the migration history, on both providers
dotnet ef migrations add <Name> -p src/Finvia.Persistence.Sqlite -s src/Finvia.Persistence.Sqlite -o Migrations
dotnet ef migrations add <Name> -p src/Finvia.Persistence.Postgres -s src/Finvia.Persistence.Postgres -o Migrations
dotnet ef migrations has-pending-model-changes -p src/Finvia.Persistence.Sqlite -s src/Finvia.Persistence.Sqlite

cd web && npm ci && npm run dev             # http://127.0.0.1:5173
cd web && npm run build
cd mobile && npm install && npm start
```

## Conventions that the build enforces

- **Warnings are errors.** A warning is a defect that has not been triaged.
- **Central package management.** Exact versions in `Directory.Packages.props`; no inline versions;
  `packages.lock.json` committed per project and locked restore in CI.
- **Module boundaries.** A module references only `Finvia.Kernel` and `Finvia.Contracts`; an architecture
  test fails the build on a cross-module reference, and a fixture proves the rule fires.
- **No binary floating point** in product source; money is exact decimal (`AD-14`, `AD-15`).
- **Test names carry the requirement**: `Requirement_Behaviour_Expectation` with the `REQ` id.
- **Documentation contracts.** The requirement counts (210 functional, 3 constraint, 27 non-functional)
  and the gate register are asserted by tests, so prose cannot drift from the identifiers.

## The platform kernel

Every mutation is a command with a client-generated ULID. The bus authorises it, applies it in exactly
one transaction spanning every module it touches, and writes three things inside that transaction: the
audit entry, the outbox event, and the idempotency record. A replay returns the stored result instead of
applying the command twice; a failure rolls all three back.

| Guarantee | Mechanism |
|:--|:--|
| Money is exact | `Money4`/`Qty4`/`Rate6`/`FxRate8` over scaled integers; `INTEGER` on SQLite, `numeric` on PostgreSQL |
| Companies cannot leak | Scope from the token, query filter that throws without a scope, composite keys and foreign keys, SQLite triggers, PostgreSQL `FORCE ROW LEVEL SECURITY` |
| History cannot be rewritten | Per-company hash chain plus a database trigger that refuses `UPDATE`/`DELETE` on the audit table |
| Statutory values cannot be invented | Effective-dated parameters resolved by transaction date; activation refused without a signed domain record, a closed `L-` item, a citation and a promoted fixture |
| Periods cannot be posted into twice | Period rows with unique non-overlapping ranges and an explicit lock, checked before any command that posts |

## Security

No secret, key, credential, company database or backup is committed: `.gitignore` excludes them and the
policy is stated there. Research evidence and company backups remain on disk and are deliberately not
versioned. Nothing in this repository authenticates to anything by itself.

## Documentation

| Document | Purpose |
|:--|:--|
| `docs/phase3-architecture/01-REQUIREMENTS-BASELINE.md` | 210 functional, 3 constraint, 27 non-functional requirements (frozen) |
| `docs/phase3-architecture/02-SYSTEM-ARCHITECTURE.md` | modules, transactions, sync, isolation, deployment |
| `docs/phase3-architecture/03-DATABASE-DESIGN.md` | physical schema contract |
| `docs/phase3-architecture/04-CORE-ENGINE-DESIGN.md` | posting, valuation, numbers |
| `docs/phase3-architecture/05-STATUTORY-BANKING-PAYROLL.md` | GST, TDS/TCS, banking, payroll |
| `docs/phase3-architecture/06-SECURITY-SYNC-INTEGRATIONS.md` | identity, audit, sync, durability |
| `docs/phase3-architecture/07-DEVELOPMENT-ROADMAP.md` | milestones M0–M14 and gates |
| `docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md` | authoritative resolution of conflicts |
| `PROJECT-HANDOVER.md` | project state and phase transition blueprint |

Where `08` and an earlier document disagree, `08` governs and names the superseded clause.

## Scope discipline

Phase 2 research is closed. The Tally environment is preserved but **not** operated: no automation runs,
no company data is read or modified, and the `STOP` sentinel under `docs/phase2-research/` stays intact.
