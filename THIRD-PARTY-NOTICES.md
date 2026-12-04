# Third-party notices

Dependency approval and notice freshness are release gates. [AD-20, §6.1–6.4](docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md#6-dependency-pinning-and-licence-compatibility-ad-20)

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
| Xunit.SkippableFact | 1.5.85 | MIT | Test only |
| coverlet.collector | 6.0.4 | MIT | Test only |

The password-hashing dependency is the one security-critical third-party choice. `Konscious
Security.Cryptography.Argon2` 1.3.1 was verified at M0/M1 as required by §6.3: MIT, published
2024-06-19, and used only through `IPasswordHasher` so it can be replaced without touching callers.

`LicenseAllowlistTests` checks the committed NuGet lockfiles against `build/licence-allowlist.json`,
including stale entries and the AD-20 denied packages. SQLCipher is still absent. Before shipping
it, add the required user-accessible `Licences` screen and operator guide attribution. [AD-20 §6.3](docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md#63-decisions-on-the-known-traps)

## Web and mobile npm policy

The gate audits every package-lock v3 entry, including nested, development, optional and
platform-specific entries. It follows npm's nested and hoisted lookup for declared dependency
edges, requires off-platform optional dependencies in the lock, and allows missing peers only
when marked optional. Peers resolve outside the consumer's own `node_modules`. The gate checks
each resolved version against its effective dependency range using `npm-package-arg` and `semver`
from the Node 22 distribution's bundled npm. Direct dependencies remain exact pins. The gate
rejects aliases, tags, Git, file, URL and workspace specifiers. A present optional peer must
satisfy its range. `inventory` prints the exact version, declared
licence, selected terms, direct declaration and npm lock scope for each instance. `devOptional` can be shared
with optional production dependencies. The installed manifests are checked against the lock
when verifying a build. Clean CI installs use the locked registry tarballs with lifecycle
scripts disabled.

The npm gate shares the NuGet policy for MIT, Apache-2.0, PostgreSQL and the denied package names.
It also uses the unconditional SPDX categories already approved under AD-20 §6.2 (ISC, BSD-2-Clause,
BSD-3-Clause, MS-PL, CC0-1.0 and Unlicense). Unmodified MPL-2.0 registry tarballs are eligible for
tooling. A bundle containing MPL-covered code requires a reviewed source offer. LGPL requires
owner approval and a linkage review. Unknown terms and custom references block verification.

`AND` requires all terms. `OR` selects the first fully approved alternative in expression order
after parsing all branches. `WITH` binds to a single licence and requires approval of the exact
combination. The current policy has no approved `WITH` combinations or `+` offers. An unknown
identifier or exception anywhere in the expression blocks verification, even in an `OR`.
AD-20 expressly denied licences are excluded from approved branches and technical exceptions.
Each host-only exception is limited to one exact SPDX identifier.

### Approved mobile build exceptions

The owner authorised six exact mobile build uses on 4 December 2026 (IST). The policy records
each scope, rationale, upstream reference, and licence obligation. The gate matches app, package
name, transitive lock path, exact version, SPDX, registry tarball and lockfile SHA-512 integrity.
It checks the installed package metadata and SHA-256 of the original licence bytes, even during
the pre-export audit. A changed or stale approval blocks the audit. An approved package found
in a distributed JavaScript inventory blocks notice verification. The general allowlist still
governs all other packages. [Machine-readable exceptions](scripts/npm-licence-exceptions.json)

Re-review any change to the approved identity or use before updating the policy. Verify the new
archive against the lock, check the upstream licence text, record obligations and obtain owner
approval for the exact host use. A request to distribute any of these packages or their data
requires a separate owner and legal review. Changes to a supported licence category require an
explicit AD-20 decision. [Architecture approval](docs/phase3-architecture/08-ARCHITECTURE-DECISIONS-ADDENDUM.md#145-approval-statement)

## Generated distribution notices

- Web inventories every output file and checks its SHA-256 against the Vite build record. It
  links JavaScript modules to the lock and checks the Vite licence index. Notices include the
  Vite and Rolldown runtime modules emitted under virtual IDs. The M1 profile classifies its
  first-party HTML and self-contained stylesheet. Copied or separately emitted files without
  matching provenance block verification. [Web notices](web/THIRD-PARTY-NOTICES.md)
- Mobile inventories the full export directory against Metro's declared Android and iOS bundles,
  their maps and export metadata. The M1 profile rejects undeclared files, extra chunks and
  unclassified assets, including copied package data. Notices include published
  licence and attribution files plus legal headers from those sources. Four React Native 0.88.1
  subpackages reference the source tree's MIT licence, which the same locked `react-native`
  release supplies. [Mobile JavaScript notices](mobile/THIRD-PARTY-NOTICES.md)

CI verifies the notice files independently against the build and copies them into the respective
outputs after the full licence gate passes. The mobile export wrapper checks the installed and
locked Expo CLI version, waits for acknowledged export completion, and requires a zero worker
exit within eight minutes. The worker records SHA-256 for both bundles, both source maps and
`metadata.json` after Expo finishes. The create-only `export-complete` record binds those files
to the canonical run directory and a fresh run ID. Before publishing `bundle`, the wrapper checks
the worker's receipt digest, run ID and the full file set. It prints `EXPO_EXPORT_RECEIPT_SHA256`
only on success. CI passes that value to the independent licence check, which rehashes the receipt
and all five outputs and validates the bytes it hashed. Keep the digest from the successful
command output. Recomputing the expected digest from the on-disk receipt would defeat that check.
The current Expo profile also verifies the filename's stable-code MD5 and derived `debugId`.
Expo supplies no separate content hash for the map or export metadata.

The validator checks the complete spans of substantive JavaScript tokens against mapped ranges
in each indexed section. Explicit unmapped ranges break coverage, including on minified lines with
several expressions. Only recognised Metro framing, exact Babel-generated boilerplate and empty
factories may lack mappings. Attribution depends on a trusted Expo/Metro producer and its source
maps. These checks cannot establish attribution against arbitrary coordinated bundle/map forgery.
A failed or timed-out export leaves staging output in its run directory for inspection. Use a
new directory for the next attempt.

### Mandatory Android and iOS release gate

Inspect the actual release AAB/APK and IPA before shipping. Record their hashes and reconcile their
packaged JavaScript or Hermes bytecode with the matching release build inventory and source maps.
Inspect bundled data and assets, linked SDKs and frameworks, Maven artifacts, CocoaPods, and
vendored native code. Confirm the six host-only packages and their data are absent, or obtain
separate distribution approval and fulfil the applicable obligations. Check that the release
includes the required attribution and licence texts. Missing artifact evidence, unauthorised
distribution, or missing notices block release. The local JavaScript export covers the notice
verification build. Actual native release inspection remains pending.

### Regenerate and verify

From the repository root with Node 22 and its bundled npm, use the existing locked dependencies.

```powershell
npm --prefix web ci --ignore-scripts
npm --prefix web run build
node scripts/npm-licences.mjs generate web
node scripts/npm-licences.mjs verify web

npm --prefix mobile ci --ignore-scripts
npm --prefix mobile run typecheck
node scripts/npm-licences.mjs audit mobile
if ($LASTEXITCODE -ne 0) { throw 'Mobile licence audit failed.' }
$run = Join-Path ([IO.Path]::GetTempPath()) ('finvia-mobile-notices-' + [Guid]::NewGuid().ToString('N'))
$exportLog = @(node scripts/export-mobile-notice-bundles.mjs $run)
$exportExit = $LASTEXITCODE
$exportLog | Write-Output
if ($exportExit -ne 0) { throw 'Mobile export failed.' }
$receiptLines = @($exportLog | Where-Object { $_ -cmatch '^EXPO_EXPORT_RECEIPT_SHA256=' })
if ($receiptLines.Count -ne 1 -or $receiptLines[0] -cnotmatch '^EXPO_EXPORT_RECEIPT_SHA256=[a-f0-9]{64}$') {
    throw 'Missing or invalid exporter receipt digest.'
}
$receiptSha256 = $receiptLines[0].Substring('EXPO_EXPORT_RECEIPT_SHA256='.Length)
$bundle = Join-Path $run 'bundle'
node scripts/npm-licences.mjs generate mobile $bundle $receiptSha256
if ($LASTEXITCODE -ne 0) { throw 'Mobile notice generation failed.' }
node scripts/npm-licences.mjs verify mobile $bundle $receiptSha256
if ($LASTEXITCODE -ne 0) { throw 'Mobile licence or notice verification failed.' }
```

Review any attribution changes in the generated files. Use `node scripts/npm-licences.mjs inventory web`
or `inventory mobile` for a JSON inventory. Audit violations block notice generation and verification.
[M1 licence verification](DEVELOPMENT-CHECKPOINT.md#m1-npm-licence-and-notice-verification)
