import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import {
  auditLock, metroSourceNotices, parseExceptionPolicy, renderNotices, selectLicence, verifyNotices, webBundlePackages,
} from '../scripts/npm-licences.mjs';

test('accepts approved SPDX identifiers and requires original tarballs for MPL', () => {
  for (const id of ['MIT', 'Apache-2.0', 'BSD-3-Clause', 'ISC', 'Unlicense']) {
    assert.equal(selectLicence(id), id);
  }
  assert.throws(() => selectLicence('MPL-2.0'), /unapproved/i);
  assert.equal(selectLicence('MPL-2.0', { originalTarball: true }), 'MPL-2.0');
});

test('rejects prohibited and unapproved SPDX terms', () => {
  for (const id of ['GPL-3.0-only', 'BUSL-1.1', 'BlueOak-1.0.0', 'Python-2.0', 'MIT+']) {
    assert.throws(() => selectLicence(id), /unapproved/i, id);
  }
});

test('rejects missing and legacy ambiguous declarations', () => {
  for (const licence of [undefined, null, '', ' ', ['MIT'], { type: 'MIT' }, 'SEE LICENSE IN COPYING', 'MIT/ISC']) {
    assert.throws(() => selectLicence(licence), /missing|invalid|unknown/i);
  }
});

test('does not hide unknown terms behind an approved OR branch', () => {
  for (const id of ['Some-New-Licence', 'LicenseRef-Proprietary']) {
    assert.throws(() => selectLicence('MIT OR ' + id), /unknown/i);
  }
  assert.throws(() => selectLicence('MIT OR (Apache-2.0 WITH Unknown-exception)'), /unknown/i);
});

test('selects a permitted OR branch and requires every applicable AND term', () => {
  assert.equal(selectLicence('(BSD-3-Clause OR GPL-2.0) AND ISC'), 'BSD-3-Clause AND ISC');
  assert.equal(selectLicence('GPL-2.0-only OR MIT'), 'MIT');
  assert.equal(selectLicence('MIT OR Apache-2.0 AND GPL-3.0-only'), 'MIT');
  assert.throws(() => selectLicence('(MIT OR Apache-2.0) AND GPL-3.0-only'), /unapproved/i);
  assert.throws(() => selectLicence('GPL-3.0-only OR BUSL-1.1'), /unapproved/i);
});

test('binds WITH to one licence and never inherits approval from the base licence', () => {
  assert.throws(() => selectLicence('Apache-2.0 WITH LLVM-exception'), /unapproved/i);
  assert.equal(selectLicence('GPL-2.0-only WITH Classpath-exception-2.0 OR MIT'), 'MIT');
  for (const expression of ['(MIT OR ISC) WITH LLVM-exception', 'MIT WITH', 'MIT WITH LLVM-exception WITH LLVM-exception']) {
    assert.throws(() => selectLicence(expression), /invalid/i);
  }
});

test('rejects malformed syntax even after a permitted branch', () => {
  for (const expression of ['MIT OR (ISC AND)', 'MIT OR ISC)', 'MIT and ISC', 'MIT +', 'MIT, ISC', 'MIT OR OR ISC', 'MIT+OR ISC']) {
    assert.throws(() => selectLicence(expression), /invalid/i, expression);
  }
});

const manifest = {
  name: 'test-app', version: '0.0.0', dependencies: { shipped: '1.0.0' }, devDependencies: { tool: '1.0.0' },
};

function archive(name, licence, fields = {}) {
  const version = fields.version ?? '1.0.0';
  return {
    version, resolved: `https://registry.npmjs.org/${name}/-/${name.split('/').at(-1)}-${version}.tgz`,
    integrity: `sha512-${Buffer.alloc(64).toString('base64')}`, license: licence, ...fields,
  };
}

function auditTestLock(extraPackages = {}) {
  return auditLock(manifest, {
    lockfileVersion: 3,
    packages: {
      '': manifest,
      'node_modules/shipped': archive('shipped', 'MIT'),
      'node_modules/tool': archive('tool', 'ISC', { dev: true }),
      ...extraPackages,
    },
  });
}

test('scans nested, optional, and development-only entries with no licence exemption', () => {
  const { packages, violations } = auditTestLock({
    'node_modules/tool/node_modules/@tools/nested': archive('@tools/nested', null, { dev: true, optional: true }),
    'node_modules/@tools/foreign': archive('@tools/foreign', 'GPL-3.0-only', { os: ['linux'], optional: true }),
    'node_modules/tool/node_modules/questpdf': archive('questpdf', 'MIT', { dev: true }),
    'node_modules/shared': archive('shared', 'MIT', { devOptional: true }),
  });
  assert.equal(packages.size, 6);
  assert.equal(packages.get('node_modules/tool').scope, 'development-only');
  assert.equal(packages.get('node_modules/shared').scope, 'development/optional production');
  assert.equal(packages.get('node_modules/shipped').direct, 'dependencies');
  assert.equal(packages.get('node_modules/tool/node_modules/@tools/nested').direct, null);
  assert.equal(violations.length, 3);
  assert.match(violations.join('\n'), /nested.*missing/i);
  assert.match(violations.join('\n'), /foreign.*GPL-3.0-only/i);
  assert.match(violations.join('\n'), /questpdf.*denied/i);
});

test('rejects missing tarball identity, maltyped scope and missing direct lock entries', () => {
  const result = auditTestLock({
    'node_modules/shipped': archive('shipped', 'MPL-2.0', { integrity: null }),
    'node_modules/tool': archive('tool', 'ISC', { dev: 'false' }),
  });
  assert.match(result.violations.join('\n'), /integrity/i);
  assert.match(result.violations.join('\n'), /dev.*Boolean/i);
  assert.throws(() => auditLock(manifest, { lockfileVersion: 3, packages: { '': manifest } }), /missing direct/i);
});

test('Metro resolves flat and indexed source maps and retains inline attribution', () => {
  const header = '/* Copyright (c) Upstream project.\n * SPDX-License-Identifier: MIT\n */';
  const map = {
    version: 3,
    sections: [
      { map: { version: 3, sources: ['/index.ts', '/node_modules/@scope/lib/src.js'], sourcesContent: ['local', header] } },
      { map: { version: 3, sources: ['\\node_modules\\a\\node_modules\\b\\dist\\index.js', '\0polyfill:synthetic'], sourcesContent: [header, null] } },
    ],
  };
  assert.deepEqual([...metroSourceNotices(map)], [
    ['node_modules/@scope/lib', new Set([header])],
    ['node_modules/a/node_modules/b', new Set([header])],
  ]);
  assert.throws(() => metroSourceNotices({ version: 3, sections: [{ url: 'remote.map' }] }), /source map/i);
  assert.throws(() => metroSourceNotices({ version: 3, sources: ['/node_modules/unresolved'], sourcesContent: ['present'] }), /package source/i);
  assert.throws(() => metroSourceNotices({ version: 3, sources: ['/node_modules/lib/src.js'] }), /missing bundled source/i);
});

test('checks an explicit SPDX declaration in vendored source against policy', () => {
  assert.throws(() => metroSourceNotices({
    version: 3, sources: ['/node_modules/outer/vendor/file.js'],
    sourcesContent: ['/* SPDX-License-Identifier: GPL-3.0-only */'],
  }), /unapproved/i);
});

test('notices use the built package set and include every upstream notice file verbatim', (t) => {
  const dir = mkdtempSync(join(tmpdir(), 'finvia-licences-test-'));
  t.after(() => rmSync(dir, { recursive: true }));
  for (const [name, license] of [['shipped', 'MIT'], ['tool', 'ISC']]) {
    const packageDir = join(dir, 'node_modules', name);
    mkdirSync(packageDir, { recursive: true });
    writeFileSync(join(packageDir, 'package.json'), JSON.stringify({ name, version: '1.0.0', license }));
    writeFileSync(join(packageDir, 'LICENSE'), `Copyright ${name}\r\nFull licence text\r\n`);
    writeFileSync(join(packageDir, 'NOTICE'), `Third-party attribution from ${name}\n`);
  }
  const { packages } = auditTestLock();
  const sourceNotices = new Map([['node_modules/tool', new Set(['// Copyright (c) Embedded project'])]]);
  const text = renderNotices('web', dir, packages, ['node_modules/tool'], sourceNotices);
  assert.match(text, /tool@1.0.0/);
  assert.match(text, /Copyright tool\nFull licence text/);
  assert.match(text, /Third-party attribution from tool/);
  assert.match(text, /Copyright \(c\) Embedded project/);
  assert.doesNotMatch(text, /Copyright shipped/);
  assert.throws(() => renderNotices('web', dir, packages, ['node_modules/unknown']), /not in the lock/i);
  writeFileSync(join(dir, 'node_modules', 'tool', 'LICENSE'), ' ');
  assert.throws(() => renderNotices('web', dir, packages, ['node_modules/tool']), /empty/i);
  rmSync(join(dir, 'node_modules', 'tool', 'LICENSE'));
  assert.throws(() => renderNotices('web', dir, packages, ['node_modules/tool']), /missing upstream licence text/i);
  writeFileSync(join(dir, 'node_modules', 'tool', 'package.json'), JSON.stringify({ name: 'tool', version: '1.0.0', license: 'MIT' }));
  assert.throws(() => renderNotices('web', dir, packages, ['node_modules/tool']), /metadata differs/i);
});

test('an unmodified MPL tool cannot be bundled without a reviewed source offer', () => {
  const { packages, violations } = auditTestLock({ 'node_modules/tool': archive('tool', 'MPL-2.0', { dev: true }) });
  assert.deepEqual(violations, []);
  assert.throws(() => renderNotices('web', '.', packages, ['node_modules/tool']), /MPL source offer/);
});

test('stale or missing notice text fails verification', (t) => {
  const dir = mkdtempSync(join(tmpdir(), 'finvia-licences-test-'));
  t.after(() => rmSync(dir, { recursive: true }));
  const file = join(dir, 'THIRD-PARTY-NOTICES.md');
  assert.throws(() => verifyNotices(file, 'Copyright Holder\n'), /missing/i);
  writeFileSync(file, 'Changed Holder\n');
  assert.throws(() => verifyNotices(file, 'Copyright Holder\n'), /stale/i);
  writeFileSync(file, 'Copyright Holder\r\n');
  assert.doesNotThrow(() => verifyNotices(file, 'Copyright Holder\n'));
});

function exceptionFixture(t) {
  const directory = mkdtempSync(join(tmpdir(), 'finvia-licence-exception-'));
  t.after(() => rmSync(directory, { recursive: true }));
  const name = 'build-only-tool';
  const lockedPath = `node_modules/${name}`;
  const installed = join(directory, lockedPath);
  mkdirSync(installed, { recursive: true });
  const metadata = archive(name, 'BlueOak-1.0.0');
  const text = 'Original upstream licence\n';
  const licenceFile = join(installed, 'LICENSE');
  writeFileSync(licenceFile, text);
  writeFileSync(join(installed, 'package.json'), JSON.stringify({ name, version: '1.0.0', license: metadata.license }));
  const entry = {
    name, lockedPath, version: '1.0.0', spdx: metadata.license, integrity: metadata.integrity,
    licenceFile: 'LICENSE', licenceSha256: createHash('sha256').update(text).digest('hex'), approvedUse: 'host-build-tooling',
    rationale: 'Synthetic build dependency.', obligations: ['Retain the licence.'],
    upstream: { tarball: metadata.resolved, licence: 'https://example.com/licence', repository: 'https://example.com/repo' },
  };
  const policy = { schemaVersion: 1, application: 'mobile', approval: 'Synthetic owner approval.', exceptions: [entry] };
  const appManifest = { name: 'test-app', version: '0.0.0', dependencies: { tool: '1.0.0' } };
  const lock = {
    lockfileVersion: 3,
    packages: { '': appManifest, 'node_modules/tool': archive('tool', 'MIT'), [lockedPath]: metadata },
  };
  const check = (app = 'mobile') => auditLock(appManifest, lock, { app, directory, exceptionPolicy: parseExceptionPolicy(policy) });
  return { directory, entry, licenceFile, lock, metadata, policy, appManifest, check };
}

test('accepts the exact build-only package without broadening the SPDX allowlist', (t) => {
  const { entry, check } = exceptionFixture(t);
  const { packages, violations } = check();
  assert.deepEqual(violations, []);
  assert.equal(packages.get(entry.lockedPath).exceptionUse, 'host-build-tooling');
  for (const spdx of ['BlueOak-1.0.0', 'Python-2.0', 'CC-BY-4.0', '0BSD']) {
    assert.throws(() => selectLicence(spdx), /unapproved/i);
  }
});

for (const [field, value, message] of [
  ['version', '1.1.0', /version/i],
  ['integrity', `sha512-${Buffer.alloc(64, 1).toString('base64')}`, /integrity/i],
  ['license', 'MIT', /SPDX/i],
]) {
  test(`rejects an exception whose locked ${field} changed`, (t) => {
    const { entry, metadata, check } = exceptionFixture(t);
    metadata[field] = value;
    if (field === 'version') metadata.resolved = metadata.resolved.replace('1.0.0.tgz', '1.1.0.tgz');
    const { packages, violations } = check();
    assert.match(violations.join('\n'), message);
    assert.equal(packages.get(entry.lockedPath).selected, null);
  });
}

test('requires the exact raw installed licence bytes and a present licence file', (t) => {
  const { check, licenceFile } = exceptionFixture(t);
  writeFileSync(licenceFile, 'Original upstream licence\r\n');
  assert.match(check().violations.join('\n'), /licence.*SHA-256/i);
  rmSync(licenceFile);
  assert.match(check().violations.join('\n'), /missing.*licence file/i);
});

test('a matching licence file cannot cover different installed package metadata', (t) => {
  const { directory, entry, check } = exceptionFixture(t);
  writeFileSync(join(directory, entry.lockedPath, 'package.json'), JSON.stringify({ name: entry.name, version: '1.1.0', license: entry.spdx }));
  assert.match(check().violations.join('\n'), /installed metadata differs/i);
});

test('an exception cannot move to a different application, lock location or direct dependency', (t) => {
  const { check, entry, lock, metadata, appManifest } = exceptionFixture(t);
  assert.match(check('web').violations.join('\n'), /scope/i);
  appManifest.dependencies[entry.name] = entry.version;
  assert.match(check().violations.join('\n'), /scope/i);
  delete appManifest.dependencies[entry.name];
  delete lock.packages[entry.lockedPath];
  lock.packages[`node_modules/tool/${entry.lockedPath}`] = metadata;
  assert.match(check().violations.join('\n'), /scope/i);
});

test('rejects a host-only exception found in a Metro JavaScript source map', (t) => {
  const { directory, entry, check } = exceptionFixture(t);
  const sources = metroSourceNotices({ version: 3, sources: [`/${entry.lockedPath}/main.js`], sourcesContent: ['module.exports = 1;'] });
  const { packages } = check();
  assert.throws(() => renderNotices('mobile', directory, packages, [...sources.keys()], sources), /build-only.*distribution/i);
  assert.throws(() => renderNotices('web', directory, packages, [entry.lockedPath]), /build-only.*distribution/i);
});

test('rejects stale, duplicate and distribution-scoped exception records', (t) => {
  const { entry, lock, policy, check } = exceptionFixture(t);
  delete lock.packages[entry.lockedPath];
  assert.match(check().violations.join('\n'), /stale.*exception/i);
  policy.exceptions.push({ ...entry });
  assert.throws(() => parseExceptionPolicy(policy), /duplicate/i);
  policy.exceptions.pop();
  entry.approvedUse = 'distributed';
  assert.throws(() => parseExceptionPolicy(policy), /invalid.*exception/i);
});

test('a technical exception cannot admit explicitly denied SPDX terms or compound grants', (t) => {
  const { directory, entry, lock, metadata, policy, appManifest } = exceptionFixture(t);
  for (const spdx of ['GPL-3.0-only', 'AGPL-3.0-or-later', 'SSPL-1.0', 'BUSL-1.1', 'Elastic-2.0', 'RPL-1.5',
    'MIT OR GPL-3.0-only', 'MIT AND GPL-3.0-only', 'GPL-2.0-only WITH Classpath-exception-2.0']) {
    entry.spdx = spdx;
    assert.throws(() => parseExceptionPolicy(policy), /denied|single SPDX/i, spdx);
  }
  entry.spdx = metadata.license = 'GPL-3.0-only';
  writeFileSync(join(directory, entry.lockedPath, 'package.json'), JSON.stringify({ name: entry.name, version: entry.version, license: entry.spdx }));
  const result = auditLock(appManifest, lock, { app: 'mobile', directory,
    exceptionPolicy: { application: 'mobile', entries: new Map([[entry.name, entry]]) },
  });
  assert.match(result.violations.join('\n'), /denied/i);
  assert.equal(selectLicence('MIT OR GPL-3.0-only'), 'MIT');
});

test('the real web lock requires its off-platform fsevents entry', () => {
  const manifest = JSON.parse(readFileSync(new URL('../web/package.json', import.meta.url)));
  const lock = JSON.parse(readFileSync(new URL('../web/package-lock.json', import.meta.url)));
  assert.deepEqual(auditLock(manifest, lock).violations, []);
  delete lock.packages['node_modules/fsevents'];
  assert.match(auditLock(manifest, lock).violations.join('\n'), /vite.*optionalDependencies.*fsevents/i);
});

test('resolves a scoped nested dependency, hoisted peer and absent optional peer', () => {
  const { violations } = auditTestLock({
    'node_modules/tool': archive('tool', 'MIT', { dependencies: { '@scope/child': '^1.0.0' } }),
    'node_modules/tool/node_modules/@scope/child': archive('@scope/child', 'MIT', {
      dependencies: { 'local-helper': '1.0.0' }, peerDependencies: { sibling: '*', optional: '*' },
      peerDependenciesMeta: { optional: { optional: true } },
    }),
    'node_modules/tool/node_modules/@scope/child/node_modules/local-helper': archive('local-helper', 'MIT'),
    'node_modules/tool/node_modules/sibling': archive('sibling', 'MIT'),
  });
  assert.deepEqual(violations, []);
});

test('rejects an incompatible nearer dependency instead of falling back to a compatible hoisted version', () => {
  const { violations } = auditTestLock({
    'node_modules/tool': archive('tool', 'MIT', { dependencies: { child: '^1.0.0' } }),
    'node_modules/tool/node_modules/child': archive('child', 'MIT', { version: '2.0.0' }),
    'node_modules/child': archive('child', 'MIT'),
  });
  assert.match(violations.join('\n'), /dependencies.*child.*\^1\.0\.0.*2\.0\.0/i);
});

test('checks the range of an off-platform optional dependency and a present optional peer', () => {
  const { violations } = auditTestLock({
    'node_modules/tool': archive('tool', 'MIT', {
      optionalDependencies: { foreign: '~1.0.0' }, peerDependencies: { host: '^2.1.0' },
      peerDependenciesMeta: { host: { optional: true } },
    }),
    'node_modules/foreign': archive('foreign', 'MIT', { os: ['darwin'], optional: true, version: '1.1.0' }),
    'node_modules/host': archive('host', 'MIT', { version: '2.1.1-beta.1' }),
  });
  assert.equal(violations.length, 2);
  assert.match(violations.join('\n'), /optionalDependencies.*foreign.*~1\.0\.0.*1\.1\.0/i);
  assert.match(violations.join('\n'), /peerDependencies.*host.*\^2\.1\.0.*2\.1\.1-beta\.1/i);
});

test('accepts compatible hyphen, alternative, zero-major and prerelease ranges', () => {
  const { violations } = auditTestLock({
    'node_modules/tool': archive('tool', 'MIT', { dependencies: {
      zero: '^0.2.3', alternate: '1.0.0 - 1.4.0 || 2.x', beta: '^3.1.0-beta.1', wildcard: '*',
    } }),
    'node_modules/zero': archive('zero', 'MIT', { version: '0.2.9' }),
    'node_modules/alternate': archive('alternate', 'MIT', { version: '2.5.0' }),
    'node_modules/beta': archive('beta', 'MIT', { version: '3.1.0-beta.2' }),
    'node_modules/wildcard': archive('wildcard', 'MIT', { version: '1.0.0-beta.1' }),
  });
  assert.deepEqual(violations, []);
});

test('rejects non-registry specs and tags even for absent optional peers', () => {
  for (const spec of ['npm:other@1.0.0', 'file:../other', 'https://example.invalid/other.tgz', 'github:example/other', 'latest']) {
    const { violations } = auditTestLock({
      'node_modules/tool': archive('tool', 'MIT', {
        dependencies: { child: spec }, peerDependencies: { host: spec }, peerDependenciesMeta: { host: { optional: true } },
      }),
      'node_modules/child': archive('child', 'MIT'),
    });
    assert.equal(violations.length, 2, spec);
    assert.match(violations.join('\n'), /dependencies.*child.*unsupported/i);
    assert.match(violations.join('\n'), /peerDependencies.*host.*unsupported/i);
  }
});

test('refuses a missing required peer or a peer installed inside its consumer', () => {
  const child = archive('child', 'MIT', { peerDependencies: { sibling: '*' } });
  assert.match(auditTestLock({ 'node_modules/child': child }).violations.join('\n'), /child.*peerDependencies.*sibling/i);
  const { violations } = auditTestLock({
    'node_modules/child': child,
    'node_modules/child/node_modules/sibling': archive('sibling', 'MIT'),
    'node_modules/sibling': archive('sibling', 'MIT'),
  });
  assert.match(violations.join('\n'), /peer.*inside|locally installed peer/i);
});

test('allows an absent optional root peer and uses npm precedence for overlapping direct declarations', () => {
  const manifest = {
    name: 'test-app', version: '0.0.0',
    peerDependencies: { optional: '1.0.0' }, peerDependenciesMeta: { optional: { optional: true } },
    dependencies: { tool: '2.0.0' }, optionalDependencies: { tool: '1.0.0' },
  };
  const lock = { lockfileVersion: 3, packages: { '': manifest, 'node_modules/tool': archive('tool', 'MIT') } };
  assert.deepEqual(auditLock(manifest, lock).violations, []);
  const requiredPeer = structuredClone(manifest);
  delete requiredPeer.peerDependenciesMeta;
  lock.packages[''] = requiredPeer;
  assert.throws(() => auditLock(requiredPeer, lock), /missing direct.*optional/i);
});

function webOutputFixture(t) {
  const directory = mkdtempSync(join(tmpdir(), 'finvia-web-inventory-'));
  t.after(() => rmSync(directory, { recursive: true }));
  mkdirSync(join(directory, 'assets'));
  mkdirSync(join(directory, '.vite'));
  const files = [
    ['index.html', 'html', ['index.html'], '<html></html>'],
    ['assets/index-app.css', 'stylesheet', ['src/styles.css'], 'body{}'],
    ['assets/index-app.js', 'javascript', ['node_modules/shipped/index.js'], 'console.log(1);'],
    ['.vite/npm-licences.json', 'licence-index', [], '[{"name":"shipped","version":"1.0.0","identifier":"MIT"}]'],
  ].map(([name, kind, sources, text]) => {
    writeFileSync(join(directory, name), text);
    return { name, kind, sources, sha256: createHash('sha256').update(text).digest('hex') };
  });
  const writeInventory = () => writeFileSync(join(directory, '.vite/finvia-outputs.json'), JSON.stringify({ version: 1, files }));
  writeInventory();
  return { directory, files, writeInventory };
}

test('requires producer provenance for published Vite files and rejects copied JavaScript and data', (t) => {
  const { directory } = webOutputFixture(t);
  const { packages } = auditTestLock();
  assert.deepEqual(webBundlePackages(directory, packages), ['node_modules/shipped']);
  for (const filename of ['worker.js', 'package-data.json', 'extra.woff2']) {
    writeFileSync(join(directory, filename), 'unclassified');
    assert.throws(() => webBundlePackages(directory, packages), /unclassified/i);
    rmSync(join(directory, filename));
  }
  writeFileSync(join(directory, 'assets/index-app.css'), 'changed{}');
  assert.throws(() => webBundlePackages(directory, packages), /SHA-256|digest/i);
});

test('an inventory label alone does not classify package-owned CSS', (t) => {
  const { directory, files, writeInventory } = webOutputFixture(t);
  files.find((file) => file.kind === 'stylesheet').sources = ['node_modules/shipped/theme.css'];
  writeInventory();
  assert.throws(() => webBundlePackages(directory, auditTestLock().packages), /provenance|unclassified/i);
});
