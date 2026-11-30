# Third-party notices

Every dependency below is on the allowlist of `08-ARCHITECTURE-DECISIONS-ADDENDUM` §6.2. Versions are
the exact pins in `Directory.Packages.props` and `package.json`; a version change is a change to this
file, and the two are checked against each other before a release.

**No paid, source-available-restricted or copyleft dependency is present.** In particular there is no
MediatR, AutoMapper, MassTransit, FluentAssertions or QuestPDF (§6.3), and no GPL, AGPL, SSPL, BUSL,
RPL or revenue-gated package.

## .NET

| Package | Version | SPDX | Obligation |
|:--|:--|:--|:--|
| Microsoft.EntityFrameworkCore | 10.0.15 | MIT | Notice |
| Microsoft.EntityFrameworkCore.SqLite | 10.0.15 | MIT | Notice |
| Microsoft.EntityFrameworkCore.Design | 10.0.15 | MIT | Notice (design-time only) |
| Npgsql.EntityFrameworkCore.PostgreSQL | 10.0.4 | PostgreSQL | Notice |
| Konscious.Security.Cryptography.Argon2 | 1.3.1 | MIT | Notice |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.11 | MIT | Test only |
| Microsoft.NET.Test.Sdk | 17.14.1 | MIT | Test only |
| xunit, xunit.runner.visualstudio | 2.9.3 / 3.1.4 | Apache-2.0 | Notice + licence text |
| coverlet.collector | 6.0.4 | MIT | Test only |

The password-hashing dependency is the one security-critical third-party choice. `Konscious
Security.Cryptography.Argon2` 1.3.1 was verified at M0/M1 as required by §6.3: MIT, published
2024-06-19, and used only through `IPasswordHasher` so it can be replaced without touching callers.

## Web (`web/package.json`)

| Package | Version | SPDX |
|:--|:--|:--|
| react, react-dom | 19.3.1 | MIT |
| vite | 8.4.0 | MIT |
| @vitejs/plugin-react | 6.3.0 | MIT |
| typescript | 7.0.2 | Apache-2.0 |
| @types/react, @types/react-dom | 19.3.3 / 19.3.0 | MIT |

## Mobile (`mobile/package.json`)

| Package | Version | SPDX |
|:--|:--|:--|
| expo | 58.1.0 | MIT |
| react, react-native | 19.3.1 / 0.88.1 | MIT |
| typescript | 5.9.3 | Apache-2.0 |
| @types/react | 19.3.3 | MIT |

## Obligations not yet discharged

1. **An automated licence scan is not wired.** This file is maintained by hand and the build currently
   enforces pinning, lock files and vulnerability advisories. A scanner over the SBOM is the M1+ gate
   named in §6.4 and is not yet implemented; until it is, a licence regression would be caught by review
   rather than by the build.
2. **The in-app `Licences` screen does not exist.** SQLCipher — the one dependency with a mandatory
   user-accessible notice obligation — is not referenced yet; when it is, the screen becomes a release
   blocker rather than a formality.
