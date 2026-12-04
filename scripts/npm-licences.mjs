import { createHash } from 'node:crypto';
import { existsSync, lstatSync, readFileSync, readdirSync, realpathSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { assertPublishedFiles, listPublishedFiles } from './ad20-published-files.mjs';
import { readMetroExport } from './export-mobile-notice-bundles.mjs';

const root = fileURLToPath(new URL('../', import.meta.url));
// Use the registry spec parser and semver library bundled with the Node runner's npm.
const nodeModules = process.platform === 'win32' ? 'node_modules' : '../lib/node_modules';
const requireFromNpm = createRequire(join(dirname(realpathSync(process.execPath)), nodeModules, 'npm', 'package.json'));
const npmSpec = requireFromNpm('./node_modules/npm-package-arg');
const semver = requireFromNpm('./node_modules/semver');
const readJson = (file) => JSON.parse(readFileSync(file, 'utf8'));
const nugetPolicy = readJson(join(root, 'build', 'licence-allowlist.json'));
const allowed = new Set([
  ...nugetPolicy.allowedLicenses.filter((id) => ['MIT', 'Apache-2.0', 'PostgreSQL'].includes(id)),
  'ISC', 'BSD-2-Clause', 'BSD-3-Clause', 'MS-PL', 'CC0-1.0', 'Unlicense',
]);
const deniedPackages = new Set(nugetPolicy.deniedPackages.map((name) => name.toLowerCase()));
const deniedSpdx = new Set([
  'GPL-2.0', 'GPL-2.0-only', 'GPL-2.0-or-later', 'GPL-3.0', 'GPL-3.0-only', 'GPL-3.0-or-later',
  'AGPL-3.0', 'AGPL-3.0-only', 'AGPL-3.0-or-later', 'SSPL-1.0', 'BUSL-1.1', 'Commons-Clause', 'Elastic-2.0', 'RPL-1.5',
]);

// Recognising an SPDX term allows it to be parsed in an OR expression. Approval is separate.
const known = new Set([
  ...allowed, ...[...deniedSpdx].filter((id) => id !== 'Commons-Clause'), 'MPL-2.0',
  '0BSD', 'BlueOak-1.0.0', 'CC-BY-4.0', 'Python-2.0',
  'LGPL-2.1', 'LGPL-2.1-only', 'LGPL-2.1-or-later', 'LGPL-3.0', 'LGPL-3.0-only', 'LGPL-3.0-or-later',
]);
const knownExceptions = new Set(['Classpath-exception-2.0', 'GCC-exception-3.1', 'LLVM-exception']);
const identifier = /^[A-Za-z0-9][A-Za-z0-9.-]*$/;

export function selectLicence(expression, { originalTarball = false } = {}) {
  if (typeof expression !== 'string' || !expression.trim()) {
    throw new Error('Missing or invalid SPDX licence declaration.');
  }
  const tokens = [...expression.matchAll(/[A-Za-z0-9.-]+|[^ \t\r\n]/g)];
  const operators = new Set(['AND', 'OR', 'WITH']);
  let position = 0;
  const peek = () => tokens[position]?.[0];
  const invalid = () => new Error(`Invalid SPDX expression ${JSON.stringify(expression)}.`);
  const separated = () => {
    const previous = tokens[position - 1];
    return tokens[position].index > previous.index + previous[0].length;
  };

  function atom() {
    if (peek() === '(') {
      position++;
      const selected = disjunction();
      if (peek() !== ')') throw invalid();
      position++;
      return selected;
    }
    const id = peek();
    if (!id || !identifier.test(id) || operators.has(id)) throw invalid();
    if (!known.has(id)) throw new Error(`Unknown SPDX licence ${JSON.stringify(id)}.`);
    position++;
    let qualified = false;
    if (peek() === '+') {
      if (separated()) throw invalid();
      position++;
      qualified = true;
    }
    if (peek() === 'WITH') {
      if (!separated()) throw invalid();
      position++;
      const exception = peek();
      if (!exception || !identifier.test(exception) || operators.has(exception) || !separated()) throw invalid();
      if (!knownExceptions.has(exception)) throw new Error(`Unknown SPDX exception ${JSON.stringify(exception)}.`);
      position++;
      qualified = true;
    }
    return !qualified && !deniedSpdx.has(id) && (allowed.has(id) || (id === 'MPL-2.0' && originalTarball)) ? id : null;
  }

  function consumeOperator(operator) {
    if (peek() !== operator) return false;
    if (tokens[position - 1][0] !== ')' && !separated()) throw invalid();
    position++;
    if (peek() && peek() !== '(' && !separated()) throw invalid();
    return true;
  }

  function conjunction() {
    let selected = atom();
    while (consumeOperator('AND')) {
      const next = atom();
      selected = selected && next ? `${selected} AND ${next}` : null;
    }
    return selected;
  }

  function disjunction() {
    let selected = conjunction();
    while (consumeOperator('OR')) {
      const next = conjunction();
      selected ??= next;
    }
    return selected;
  }

  const selected = disjunction();
  if (position !== tokens.length) throw invalid();
  if (!selected) throw new Error(`Unapproved SPDX expression ${JSON.stringify(expression)}.`);
  return selected;
}

const record = (value) => value !== null && typeof value === 'object' && !Array.isArray(value);
const versionPattern = /^\d+\.\d+\.\d+(?:-[A-Za-z0-9.-]+)?(?:\+[A-Za-z0-9.-]+)?$/;
const packageName = '(?:@[a-z0-9_.-]+/)?[a-z0-9][a-z0-9_.-]*';
const namePattern = new RegExp(`^${packageName}$`);
const pathPattern = new RegExp(`^node_modules/${packageName}(?:/node_modules/${packageName})*$`);
const directFields = ['peerDependencies', 'dependencies', 'optionalDependencies', 'devDependencies'];
const integrityPattern = /^sha512-[A-Za-z0-9+/]{86}==$/;
const string = (value) => typeof value === 'string' && value.trim().length > 0;
const registryTarball = (name, version) => `https://registry.npmjs.org/${name}/-/${name.split('/').at(-1)}-${version}.tgz`;

function assertExceptionLicence(spdx) {
  if (deniedSpdx.has(spdx)) throw new Error(`AD-20 explicitly denied SPDX licence ${spdx}.`);
  if (!known.has(spdx)) throw new Error('A technical licence exception requires a single SPDX identifier.');
}

export function parseExceptionPolicy(policy) {
  if (policy?.schemaVersion !== 1 || policy.application !== 'mobile' || !string(policy.approval) ||
      !Array.isArray(policy.exceptions) || !policy.exceptions.length) {
    throw new Error('Invalid npm licence exception policy.');
  }
  const entries = new Map();
  for (const entry of policy.exceptions) {
    if (!record(entry) || !string(entry.name) || !namePattern.test(entry.name) ||
        entry.lockedPath !== `node_modules/${entry.name}` || !string(entry.version) || !versionPattern.test(entry.version) ||
        !string(entry.integrity) || !integrityPattern.test(entry.integrity) ||
        !string(entry.licenceSha256) || !/^[a-f0-9]{64}$/.test(entry.licenceSha256) ||
        !string(entry.licenceFile) || !/^LICENSE(?:\.[A-Za-z0-9]+)?$/.test(entry.licenceFile) ||
        !['host-build-tooling', 'host-build-data'].includes(entry.approvedUse) || !string(entry.rationale) ||
        !Array.isArray(entry.obligations) || !entry.obligations.length || !entry.obligations.every(string) ||
        !record(entry.upstream) || entry.upstream.tarball !== registryTarball(entry.name, entry.version) ||
        ![entry.upstream.licence, entry.upstream.repository].every((url) => string(url) && url.startsWith('https://'))) {
      throw new Error(`Invalid npm licence exception for ${entry?.name ?? '<missing name>'}.`);
    }
    assertExceptionLicence(entry.spdx);
    if (entries.has(entry.name)) throw new Error(`Duplicate npm licence exception for ${entry.name}.`);
    entries.set(entry.name, entry);
  }
  return { application: policy.application, entries };
}

function directDependencies(manifest) {
  const resolved = new Map();
  const declared = [];
  for (const field of directFields) {
    if (!Object.hasOwn(manifest, field)) continue;
    if (!record(manifest[field])) throw new Error(`Invalid ${field} in npm manifest.`);
    for (const name of Object.keys(manifest[field]).sort()) {
      const version = manifest[field][name];
      if (!namePattern.test(name) || typeof version !== 'string' || !versionPattern.test(version)) {
        throw new Error(`Expected an exact npm package name and version in ${field} for ${name}.`);
      }
      const optionalPeer = field === 'peerDependencies' && manifest.peerDependenciesMeta?.[name]?.optional === true;
      const edge = { field, version, optionalPeer };
      declared.push([name, edge]);
      resolved.set(name, edge);
    }
  }
  return { resolved, declared };
}

function resolveLockedDependency(packages, owner, name) {
  let from = owner;
  while (true) {
    const candidate = `${from ? `${from}/` : ''}node_modules/${name}`;
    if (Object.hasOwn(packages, candidate)) return candidate;
    if (!from) return null;
    const parent = from.lastIndexOf('/node_modules/');
    from = parent === -1 ? '' : from.slice(0, parent);
  }
}

function auditLockEdges(packages, owner, metadata, violations) {
  const edges = new Map();
  const label = owner || '<root>';
  // npm prefers ordinary and optional dependencies over overlapping peer declarations.
  const fields = owner ? directFields.slice(0, -1) : directFields;
  for (const field of fields) {
    const group = metadata[field];
    if (group === undefined) continue;
    if (!record(group)) {
      violations.push(`${label}: invalid ${field}.`);
      continue;
    }
    for (const [name, spec] of Object.entries(group)) {
      if (!namePattern.test(name) || !string(spec)) {
        violations.push(`${label}: invalid ${field} entry for ${name}.`);
        continue;
      }
      try {
        const requested = npmSpec.resolve(name, spec);
        if (!requested.registry || !['version', 'range'].includes(requested.type)) {
          throw new Error('Expected a registry version or range.');
        }
        edges.set(name, { field, spec, range: requested.fetchSpec });
      } catch {
        violations.push(`${label}: ${field} for ${name} has an unsupported specifier ${JSON.stringify(spec)}.`);
      }
    }
  }
  const peerMeta = metadata.peerDependenciesMeta;
  if (peerMeta !== undefined && (!record(peerMeta) || Object.values(peerMeta).some((meta) =>
    !record(meta) || (Object.hasOwn(meta, 'optional') && typeof meta.optional !== 'boolean')))) {
    violations.push(`${label}: invalid peerDependenciesMeta.`);
  }
  for (const [name, { field, spec, range }] of edges) {
    const peer = field === 'peerDependencies';
    const target = resolveLockedDependency(packages, owner, name);
    if (!target) {
      if (!(peer && peerMeta?.[name]?.optional === true)) {
        violations.push(`${label}: ${field} requires ${name}, missing from lock resolution.`);
      }
    } else if (peer && owner && target === `${owner}/node_modules/${name}`) {
      violations.push(`${owner}: locally installed peer ${name} must resolve outside its consumer.`);
    } else if (range !== '*' && !semver.satisfies(packages[target]?.version, range, { loose: true })) {
      // npm Arborist accepts any concrete version for '*', including prereleases.
      violations.push(`${label}: ${field} requires ${name}@${spec}, but ${target} resolves to ${packages[target]?.version}.`);
    }
  }
}

export function auditLock(manifest, lock, { app, directory, exceptionPolicy } = {}) {
  const lockedRoot = lock?.packages?.[''];
  if (lock?.lockfileVersion !== 3 || !record(lock.packages) || !record(lockedRoot) ||
      lockedRoot.name !== manifest.name || lockedRoot.version !== manifest.version) {
    throw new Error('Expected a matching npm lockfile v3 root.');
  }
  const { resolved: direct, declared } = directDependencies(manifest);
  if (JSON.stringify(declared) !== JSON.stringify(directDependencies(lockedRoot).declared)) {
    throw new Error('Direct dependencies differ between package.json and package-lock.json.');
  }
  for (const [name, { version, optionalPeer }] of direct) {
    const path = `node_modules/${name}`;
    if (optionalPeer && !Object.hasOwn(lock.packages, path)) continue;
    if (lock.packages[path]?.version !== version) {
      throw new Error(`Missing direct npm lock entry for ${name}@${version}.`);
    }
  }

  const packages = new Map();
  const violations = [];
  const archives = new Map();
  auditLockEdges(lock.packages, '', lockedRoot, violations);
  for (const path of Object.keys(lock.packages).filter(Boolean).sort()) {
    const metadata = lock.packages[path];
    const name = path.split('/node_modules/').at(-1).replace(/^node_modules\//, '');
    const version = metadata?.version;
    const key = `${name}@${version}`;
    const exception = exceptionPolicy?.entries.get(name);
    let selected = null;
    try {
      if (!pathPattern.test(path) || !record(metadata) || metadata.name !== undefined || metadata.link || metadata.inBundle ||
          typeof version !== 'string' || !versionPattern.test(version) || !semver.valid(version)) {
        throw new Error('Invalid or unsupported npm lock entry.');
      }
      auditLockEdges(lock.packages, path, metadata, violations);
      for (const flag of ['dev', 'devOptional', 'optional', 'hasInstallScript']) {
        if (Object.hasOwn(metadata, flag) && typeof metadata[flag] !== 'boolean') {
          throw new Error(`${flag} flag must be Boolean.`);
        }
      }
      const expectedTarball = registryTarball(name, version);
      if (metadata.resolved !== expectedTarball || typeof metadata.integrity !== 'string' ||
          !integrityPattern.test(metadata.integrity)) {
        throw new Error('Expected a versioned npm registry tarball and SHA-512 integrity.');
      }
      const identity = JSON.stringify([metadata.integrity, metadata.license]);
      if (archives.has(key) && archives.get(key) !== identity) throw new Error('Conflicting locked package identities.');
      archives.set(key, identity);
      if (deniedPackages.has(name.toLowerCase()) || deniedPackages.has(name.split('/').at(-1).toLowerCase())) {
        throw new Error('Package is denied by AD-20.');
      }
      if (exception) {
        if (app !== exceptionPolicy.application || path !== exception.lockedPath || direct.has(name) || metadata.hasInstallScript) {
          throw new Error('Package is outside the approved host-only exception scope.');
        }
        selected = verifyException(directory, exception, metadata);
      } else {
        selected = selectLicence(metadata.license, { originalTarball: !metadata.hasInstallScript });
      }
    } catch (error) {
      violations.push(`${key} (${path})  ${error.message}`);
    }
    packages.set(path, {
      name, version, licence: metadata?.license ?? null,
      direct: path === `node_modules/${name}` ? direct.get(name)?.field ?? null : null,
      scope: metadata?.dev === true ? 'development-only' : metadata?.devOptional === true ? 'development/optional production' : 'production',
      optional: metadata?.optional === true, selected, exceptionUse: exception?.approvedUse ?? null,
    });
  }
  if (exceptionPolicy && exceptionPolicy.application === app) {
    for (const entry of exceptionPolicy.entries.values()) {
      if (!packages.has(entry.lockedPath)) violations.push(`Stale npm licence exception for ${entry.name}@${entry.version}.`);
    }
  }
  if (!packages.size) throw new Error('Empty npm lock inventory.');
  return { packages, violations };
}

const normalizeNotice = (text) => text.replace(/\r\n?/g, '\n').replace(/[ \t]+$/gm, '').trimEnd();

export function metroSourceNotices(map) {
  const notices = new Map();
  const packageSource = new RegExp(`(?:^|/)((?:node_modules/${packageName}/)+)`);
  function visit(section) {
    if (section?.version !== 3 || section.sourceRoot) throw new Error('Invalid or unsupported Metro source map.');
    if (Array.isArray(section.sections) && section.sections.length && !Object.hasOwn(section, 'sources')) {
      for (const child of section.sections) visit(child?.map);
      return;
    }
    if (!Array.isArray(section.sources) || !Array.isArray(section.sourcesContent) ||
        section.sourcesContent.length !== section.sources.length || Object.hasOwn(section, 'sections')) {
      throw new Error('Invalid Metro source map or missing bundled source contents.');
    }
    for (const [index, source] of section.sources.entries()) {
      if (typeof source !== 'string') throw new Error('Invalid Metro source map source.');
      const normal = source.replaceAll('\\', '/');
      if (!/(?:^|\/)node_modules(?:\/|$)/.test(normal)) continue;
      const match = normal.match(packageSource);
      const path = match?.[1].slice(0, -1);
      const file = match && normal.slice(match.index + match[0].length);
      const content = section.sourcesContent[index];
      if (!file || normal.includes('/../') || /(?:^|\/)node_modules(?:\/|$)/.test(file) || typeof content !== 'string') {
        throw new Error(`Unresolved Metro package source ${JSON.stringify(source)}.`);
      }
      if (!notices.has(path)) notices.set(path, new Set());
      const comments = content.matchAll(/^[ \t]*(?:\/\*[\s\S]*?\*\/|\/\/[^\n]*(?:\n[ \t]*\/\/[^\n]*)*)/gm);
      for (const [comment] of comments) {
        if (/\bcopyright\s+(?:\(c\)|©|\d)|@licen[cs]e\b|SPDX-License-Identifier:|all rights reserved/i.test(comment)) {
          for (const [, expression] of comment.matchAll(/\bSPDX-License-Identifier:[ \t]*([^\r\n]*)/g)) {
            selectLicence(expression.replace(/\*\/$/, '').trim());
          }
          // Minification can discard these comments, including attributions for embedded code.
          notices.get(path).add(normalizeNotice(comment.trimStart()));
        }
      }
    }
  }
  visit(map);
  return notices;
}

const webInventory = '.vite/finvia-outputs.json';
const viteLicenceIndex = '.vite/npm-licences.json';
const viteVirtualPackages = new Map([
  ['\0rolldown/runtime.js', 'node_modules/rolldown'],
  ['\0vite/modulepreload-polyfill.js', 'node_modules/vite'],
]);
const packageModule = new RegExp(`^((?:node_modules/${packageName}/)+)([^?]+)$`);

export function webBundlePackages(directory, packages) {
  const actual = listPublishedFiles(directory);
  const inventory = readJson(join(directory, webInventory));
  if (inventory?.version !== 1 || !Array.isArray(inventory.files) || !inventory.files.length) {
    throw new Error('Missing or invalid Vite build output inventory.');
  }
  const expected = new Set([webInventory]);
  const paths = new Set();
  const vitePackages = new Map();
  const required = new Set(['html', 'stylesheet', 'licence-index', 'javascript']);
  for (const file of inventory.files) {
    const { name, kind, sources, sha256 } = file ?? {};
    if (typeof name !== 'string' || expected.has(name) || !Array.isArray(sources) ||
        sources.some((source) => !string(source)) || typeof sha256 !== 'string' || !/^[a-f0-9]{64}$/.test(sha256)) {
      throw new Error('Invalid Vite output inventory record.');
    }
    const classified = (kind === 'html' && name === 'index.html' && sources.length === 1 && sources[0] === 'index.html') ||
      (kind === 'stylesheet' && /^assets\/[A-Za-z0-9_-]+\.css$/.test(name) && sources.length === 1 && sources[0] === 'src/styles.css') ||
      (kind === 'licence-index' && name === viteLicenceIndex && !sources.length) ||
      (kind === 'javascript' && /^assets\/[A-Za-z0-9_-]+\.js$/.test(name) && sources.length);
    if (!classified) throw new Error(`Unclassified Vite output or provenance for ${name}.`);
    required.delete(kind);
    expected.add(name);
    if (!actual.has(name)) throw new Error(`Missing published output ${name}.`);
    const bytes = readFileSync(join(directory, name));
    if (!bytes.length || createHash('sha256').update(bytes).digest('hex') !== sha256) {
      throw new Error(`Vite output SHA-256 mismatch for ${name}.`);
    }
    if (kind !== 'javascript') continue;
    for (const source of sources) {
      if (source === 'index.html' || source === 'src/styles.css' || /^src\/(?:[A-Za-z0-9_-]+\/)*[A-Za-z0-9_.-]+\.[jt]sx?$/.test(source)) continue;
      const match = source.match(packageModule);
      const virtual = viteVirtualPackages.get(source);
      const path = virtual ?? match?.[1].slice(0, -1);
      const pkg = packages.get(path);
      if (!pkg || (match && (/(?:^|\/)node_modules(?:\/|$)/.test(match[2]) ||
          match[2].split('/').some((part) => !part || part === '.' || part === '..') || /[\\\0]/.test(match[2])))) {
        throw new Error(`Unclassified Vite JavaScript source ${JSON.stringify(source)}.`);
      }
      paths.add(path);
      if (!virtual) vitePackages.set(`${pkg.name}@${pkg.version}`, pkg.licence);
    }
  }
  assertPublishedFiles(actual, expected);
  if (required.size) throw new Error(`Missing Vite output classifications: ${[...required].join(', ')}.`);

  const licences = readJson(join(directory, viteLicenceIndex));
  if (!Array.isArray(licences) || !licences.length) throw new Error('Missing Vite bundle licence inventory.');
  for (const item of licences) {
    const key = `${item?.name}@${item?.version}`;
    if (!vitePackages.has(key) || vitePackages.get(key) !== item.identifier) {
      throw new Error(`Vite bundle licence for ${key} differs from its emitted modules or lockfile.`);
    }
    vitePackages.delete(key);
  }
  if (vitePackages.size) throw new Error(`Missing Vite bundle licence entries: ${[...vitePackages.keys()].join(', ')}.`);
  return [...paths].sort();
}

function mobileBundlePackages(directory, receiptSha256) {
  const notices = new Map();
  for (const { platform, maps } of readMetroExport(directory, receiptSha256)) {
    let foundPackages = false;
    for (const map of maps) {
      const selected = metroSourceNotices(map);
      foundPackages ||= selected.size > 0;
      for (const [path, comments] of selected) {
        if (!notices.has(path)) notices.set(path, new Set());
        for (const comment of comments) notices.get(path).add(comment);
      }
    }
    if (!foundPackages) throw new Error(`Missing ${platform} Metro package sources.`);
  }
  return { paths: [...notices.keys()], notices };
}

const noticeName = /^(?:(?:un)?licen[cs]e|copying|notice|copyright|third[-_ ]party[-_ ](?:notices?|licen[cs]es?)|patents|authors)(?:$|[._ -])/i;
const licenceName = /^(?:(?:un)?licen[cs]e|copying)(?:$|[._ -])(?!third[-_ ]party)/i;
const reactNativeSource = 'git+https://github.com/react/react-native.git';
const sharedReactNativeLicence = new Set([
  '@react-native/asset-utils', '@react-native/js-polyfills', '@react-native/normalize-colors', '@react-native/virtualized-lists',
]);

function installedManifest(directory, pkg) {
  const installed = readJson(join(directory, 'package.json'));
  if (installed.name !== pkg.name || installed.version !== pkg.version || installed.license !== pkg.licence) {
    throw new Error(`Installed metadata differs from the lockfile for ${pkg.name}@${pkg.version}. Run npm ci.`);
  }
  return installed;
}

function verifyException(directory, exception, metadata) {
  assertExceptionLicence(exception.spdx);
  if (metadata.version !== exception.version) throw new Error('Package version differs from the licence exception.');
  if (metadata.integrity !== exception.integrity || metadata.resolved !== exception.upstream.tarball) {
    throw new Error('Tarball identity or integrity differs from the licence exception.');
  }
  if (metadata.license !== exception.spdx) throw new Error('Declared SPDX differs from the licence exception.');
  const installed = join(directory, exception.lockedPath);
  if (!lstatSync(installed, { throwIfNoEntry: false })?.isDirectory()) throw new Error('Missing or non-regular installed exception package. Run npm ci.');
  installedManifest(installed, { name: exception.name, version: exception.version, licence: exception.spdx });
  const file = join(installed, exception.licenceFile);
  if (!lstatSync(file, { throwIfNoEntry: false })?.isFile()) throw new Error('Missing or non-regular installed licence file.');
  const sha256 = createHash('sha256').update(readFileSync(file)).digest('hex');
  if (sha256 !== exception.licenceSha256) throw new Error('Installed licence SHA-256 differs from the licence exception.');
  return exception.spdx;
}

function verifyInstalledMetadata(appDirectory, packages) {
  for (const [path, pkg] of packages) {
    if (!pathPattern.test(path)) throw new Error(`Invalid npm install path ${path}.`);
    const directory = join(appDirectory, path);
    if (pkg.optional && !existsSync(directory)) continue;
    installedManifest(directory, pkg);
  }
}

function findNotices(appDirectory, path, pkg, packages) {
  const directory = join(appDirectory, path);
  const installed = installedManifest(directory, pkg);
  const files = readdirSync(directory).filter((name) => noticeName.test(name) && lstatSync(join(directory, name)).isFile()).sort();
  const sources = files.map((name) => [name, join(directory, name)]);
  if (!files.some((name) => licenceName.test(name))) {
    // These four tarballs omit the file their source headers reference. Use the same release's
    // source-tree licence, as shipped in react-native, and require review on a version change.
    const donor = packages.get('node_modules/react-native');
    if (!sharedReactNativeLicence.has(pkg.name) || pkg.version !== '0.88.1' || pkg.selected !== 'MIT' ||
        installed.repository?.url !== reactNativeSource || donor?.version !== pkg.version || donor.selected !== 'MIT') {
      throw new Error(`Missing upstream licence text for ${pkg.name}@${pkg.version}.`);
    }
    const donorDirectory = join(appDirectory, 'node_modules', 'react-native');
    if (installedManifest(donorDirectory, donor).repository?.url !== reactNativeSource) {
      throw new Error('React Native source-tree licence provenance changed.');
    }
    sources.unshift([`react-native@${donor.version}/LICENSE (shared source tree)`, join(donorDirectory, 'LICENSE')]);
  }
  return sources.map(([name, file]) => {
    const text = new TextDecoder('utf-8', { fatal: true }).decode(readFileSync(file));
    if (!text.trim()) throw new Error(`Empty upstream ${name} for ${pkg.name}@${pkg.version}.`);
    return [name, normalizeNotice(text)];
  });
}

export function renderNotices(app, directory, packages, paths, sourceNotices = new Map()) {
  if (!paths.length) throw new Error('Empty bundle package inventory.');
  const entries = new Map();
  for (const path of [...new Set(paths)].sort()) {
    const pkg = packages.get(path);
    if (!pkg) throw new Error(`Bundle package ${path} is not in the lockfile.`);
    if (pkg.exceptionUse) throw new Error(`Build-only exception for ${pkg.name}@${pkg.version} forbids JavaScript distribution.`);
    if (!pkg.selected) throw new Error(`Bundle package ${path} has no approved licence.`);
    if (pkg.selected.split(' AND ').includes('MPL-2.0')) {
      throw new Error(`Bundled ${pkg.name}@${pkg.version} requires a reviewed MPL source offer.`);
    }
    const key = `${pkg.name}@${pkg.version}`;
    const notices = findNotices(directory, path, pkg, packages);
    if (entries.has(key) && JSON.stringify(entries.get(key).notices) !== JSON.stringify(notices)) {
      throw new Error(`Conflicting upstream notices for ${key}.`);
    }
    const headers = entries.get(key)?.headers ?? new Set();
    for (const header of sourceNotices.get(path) ?? []) headers.add(header);
    entries.set(key, { pkg, notices, headers });
  }
  const lines = [
    `# Third-party notices for Finvia ${app}`, '',
    '<!-- Generated by scripts/npm-licences.mjs. Regenerate from a clean locked build. -->', '',
    app === 'web' ? 'npm packages in the web bundle.' : 'npm packages in the Android and iOS JavaScript bundles.',
  ];
  for (const key of [...entries.keys()].sort()) {
    const { pkg, notices, headers } = entries.get(key);
    lines.push('', `## ${key}`, '', `Declared \`${pkg.licence}\`, selected \`${pkg.selected}\`.`);
    const sources = [...notices];
    if (headers.size) sources.push(['Bundled source notices', [...headers].sort().join('\n\n')]);
    for (const [name, text] of sources) {
      const fence = '`'.repeat(Math.max(3, ...Array.from(text.matchAll(/`+/g), ([run]) => run.length + 1)));
      lines.push('', `### ${name}`, '', fence, text, fence);
    }
  }
  return `${lines.join('\n')}\n`;
}

export function verifyNotices(file, expected) {
  if (!existsSync(file)) throw new Error(`Missing notices at ${file}. Regenerate them from a clean locked build.`);
  if (readFileSync(file, 'utf8').replaceAll('\r\n', '\n') !== expected) {
    throw new Error(`Stale notices at ${file}. Regenerate them and review the attribution diff.`);
  }
}

function main([operation, app, outputDirectory, receiptSha256, ...extra]) {
  const mobileExport = app === 'mobile' && ['generate', 'verify'].includes(operation);
  if (!['audit', 'inventory', 'generate', 'verify'].includes(operation) || !['web', 'mobile'].includes(app) || extra.length ||
      (outputDirectory && ['audit', 'inventory'].includes(operation)) || (mobileExport && (!outputDirectory || !receiptSha256)) ||
      (!mobileExport && receiptSha256)) {
    throw new Error('Usage: node scripts/npm-licences.mjs audit|inventory|generate|verify web|mobile\n' +
      'For mobile generate or verify, append <bundle-directory> <trusted-export-receipt-sha256>.');
  }
  const directory = join(root, app);
  const exceptionPolicy = parseExceptionPolicy(readJson(join(root, 'scripts', 'npm-licence-exceptions.json')));
  const { packages, violations } = auditLock(readJson(join(directory, 'package.json')), readJson(join(directory, 'package-lock.json')),
    { app, directory, exceptionPolicy });
  const deps = [...packages.values()];
  const direct = deps.filter((pkg) => pkg.direct).length;
  const dev = deps.filter((pkg) => pkg.scope === 'development-only').length;
  if (operation === 'inventory') {
    console.log(JSON.stringify([...packages].map(([path, pkg]) => ({ path, ...pkg })), null, 2));
  } else {
    console.log(`${app}: ${deps.length} locked entries (${direct} direct, ${deps.length - direct} transitive; ${dev} development-only by npm).`);
    const count = deps.filter((pkg) => pkg.selected && pkg.exceptionUse).length;
    if (count) console.log(`${app}: ${count} host-only exceptions verified against the lock and installed licence files.`);
  }
  for (const failure of violations) console.error(`${app}: ${failure}`);
  if (violations.length) {
    process.exitCode = 1;
    return;
  }
  if (operation === 'verify' || operation === 'generate') {
    verifyInstalledMetadata(directory, packages);
    const output = outputDirectory ? resolve(outputDirectory) : join(directory, 'dist');
    const bundle = app === 'web' ? { paths: webBundlePackages(output, packages) } : mobileBundlePackages(output, receiptSha256);
    const { paths, notices } = bundle;
    const text = renderNotices(app, directory, packages, paths, notices);
    const file = join(directory, 'THIRD-PARTY-NOTICES.md');
    if (operation === 'generate') writeFileSync(file, text, 'utf8');
    else verifyNotices(file, text);
    console.log(`${app}: ${new Set(paths.map((path) => `${packages.get(path).name}@${packages.get(path).version}`)).size} bundled package notices ${operation === 'generate' ? 'generated' : 'verified'}.`);
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  try {
    main(process.argv.slice(2));
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}
