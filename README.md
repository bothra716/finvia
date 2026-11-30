# Finvia

An independent, AI-native business management and ERP platform providing accounting, inventory,
statutory compliance, payroll and reporting parity with TallyPrime 7.1, with cloud collaboration, open
APIs and document intelligence.

**Current milestone: M0 — repository and engineering foundation. Complete.**
No accounting, database schema or synchronisation code exists yet, by design.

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
