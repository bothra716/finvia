import { spawnSync } from 'node:child_process';
import { createHash, randomUUID } from 'node:crypto';
import { closeSync, fstatSync, lstatSync, mkdirSync, openSync, readFileSync, readSync, realpathSync, renameSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { basename, dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { assertPublishedFiles, listPublishedFiles } from './ad20-published-files.mjs';
import { validateMetroBundle } from './metro-bundle-coverage.mjs';

const script = fileURLToPath(import.meta.url);
const mobile = fileURLToPath(new URL('../mobile/', import.meta.url));
const testedCliVersion = '58.1.22';
const completion = 'export-complete';
const receiptMarker = 'EXPO_EXPORT_RECEIPT_SHA256=';
const sha256Pattern = /^[a-f0-9]{64}$/;
const runIdPattern = /^[a-f0-9]{8}-[a-f0-9]{4}-4[a-f0-9]{3}-[89ab][a-f0-9]{3}-[a-f0-9]{12}$/;
const sha256 = (bytes) => createHash('sha256').update(bytes).digest('hex');
const utf8 = new TextDecoder('utf-8', { fatal: true, ignoreBOM: true });
const readJson = (file) => JSON.parse(readFileSync(file, 'utf8'));
const exportTimeoutMs = 480_000;

export function assertExpoCliVersion(locked, installed) {
  if (locked !== testedCliVersion || installed?.name !== '@expo/cli' || installed.version !== testedCliVersion) {
    throw new Error(`The export adapter requires @expo/cli ${testedCliVersion} in both the lockfile and node_modules.`);
  }
}

function requireArtifact(path, label) {
  const stat = lstatSync(path, { throwIfNoEntry: false });
  if (!stat?.isFile()) throw new Error(`Missing or non-regular ${label}.`);
  if (stat.size === 0) throw new Error(`Empty ${label}.`);
  return path;
}

function validateExpoHash(path, code, map, expectedHash) {
  // Expo's single, non-split entry uses the MD5 of its stable code, before the two Metro comments.
  // The serializer then derives its debug ID from the content filename stem.
  const trailer = /\n\/\/# sourceMappingURL=([^\r\n]+)\n\/\/# debugId=[a-f0-9-]+\n?$/.exec(code);
  if (!trailer?.[1].endsWith(`/${path}.map`) || createHash('md5').update(code.slice(0, trailer.index)).digest('hex') !== expectedHash) {
    throw new Error('Expo bundle content hash or sourceMappingURL does not match its filename.');
  }
  const hex = createHash('md5').update(basename(path, '.js')).digest('hex');
  const variant = '89ab'[hex.charCodeAt(16) % 4];
  const debugId = `${hex.slice(0, 8)}-${hex.slice(8, 12)}-4${hex.slice(13, 16)}-${variant}${hex.slice(17, 20)}-${hex.slice(20)}`;
  if (map.debugId !== debugId) throw new Error('Expo content filename and debugId do not match.');
}

function inspectMetroExport(directory, expectedHashes) {
  const actual = listPublishedFiles(directory);
  if (expectedHashes) assertPublishedFiles(actual, new Set(expectedHashes.keys()));
  const files = new Map();
  function read(name, label) {
    const bytes = readFileSync(requireArtifact(join(directory, name), label));
    if (expectedHashes && sha256(bytes) !== expectedHashes.get(name)) {
      throw new Error(`Expo artifact SHA-256 mismatch for ${name}.`);
    }
    files.set(name, bytes);
    return utf8.decode(bytes);
  }
  const metadata = JSON.parse(read('metadata.json', 'Metro export metadata'));
  if (metadata?.version !== 0 || metadata.bundler !== 'metro' || Object.keys(metadata.fileMetadata ?? {}).sort().join(',') !== 'android,ios') {
    throw new Error('Expected an Android and iOS Expo Metro export.');
  }
  const expected = new Set(['metadata.json']);
  const exports = ['android', 'ios'].map((platform) => {
    const entry = metadata.fileMetadata[platform];
    const relativeBundle = entry?.bundle;
    const pattern = new RegExp(`^_expo/static/js/${platform}/[A-Za-z0-9_.-]+-([a-f0-9]{32})\\.js$`);
    const filename = typeof relativeBundle === 'string' && pattern.exec(relativeBundle);
    if (!filename) {
      throw new Error(`Missing or invalid ${platform} Metro JavaScript bundle path.`);
    }
    if (!Array.isArray(entry.assets) || entry.assets.length) {
      throw new Error(`Unclassified ${platform} Metro assets in the M1 export.`);
    }
    const code = read(relativeBundle, `${platform} Metro JavaScript bundle`);
    const map = JSON.parse(read(`${relativeBundle}.map`, `${platform} Metro source map`));
    expected.add(relativeBundle);
    expected.add(`${relativeBundle}.map`);
    try {
      validateMetroBundle(code, map);
      validateExpoHash(relativeBundle, code, map, filename[1]);
    } catch (error) {
      throw new Error(`${platform} Metro bundle: ${error.message}`, { cause: error });
    }
    return { platform, maps: [map] };
  });
  assertPublishedFiles(actual, expected);
  return { exports, files };
}

function verifyMetroExport(directory, expectedReceiptSha256, runId) {
  if (typeof expectedReceiptSha256 !== 'string' || !sha256Pattern.test(expectedReceiptSha256)) {
    throw new Error('Supply the trusted Expo export receipt SHA-256 printed by the exporter.');
  }
  const runDirectory = realpathSync(dirname(directory));
  const path = requireArtifact(join(runDirectory, completion), 'Expo export completion record');
  const bytes = readFileSync(path);
  if (sha256(bytes) !== expectedReceiptSha256) throw new Error('Expo export receipt SHA-256 mismatch.');
  const receipt = JSON.parse(utf8.decode(bytes));
  if (receipt?.version !== 1 || receipt.cliVersion !== testedCliVersion || receipt.runDirectory !== runDirectory ||
      typeof receipt.runId !== 'string' || !runIdPattern.test(receipt.runId) || (runId && receipt.runId !== runId) ||
      !receipt.files || typeof receipt.files !== 'object' || Array.isArray(receipt.files)) {
    throw new Error('Invalid Expo export completion record for this run.');
  }
  const hashes = new Map(Object.entries(receipt.files));
  if ([...hashes.values()].some((hash) => typeof hash !== 'string' || !sha256Pattern.test(hash))) {
    throw new Error('Invalid Expo artifact SHA-256 in the completion record.');
  }
  return inspectMetroExport(directory, hashes).exports;
}

export function readMetroExport(directory, expectedReceiptSha256) {
  if (basename(directory) !== 'bundle') throw new Error('Expected the published Expo bundle directory.');
  return verifyMetroExport(directory, expectedReceiptSha256);
}

export async function recordCompletedExport(pending, runId, run) {
  await run();
  const runDirectory = realpathSync(dirname(pending));
  const { files } = inspectMetroExport(pending);
  const hashes = Object.fromEntries([...files.keys()].sort().map((file) => [file, sha256(files.get(file))]));
  const receipt = JSON.stringify({ version: 1, cliVersion: testedCliVersion, runDirectory, runId, files: hashes }) + '\n';
  writeFileSync(join(runDirectory, completion), receipt, { flag: 'wx' });
  return sha256(receipt);
}

export async function exportFreshMobileBundles(directory, { launch = spawnSync, timeoutMs = exportTimeoutMs } = {}) {
  if (!Number.isSafeInteger(timeoutMs) || timeoutMs < 1 || timeoutMs > exportTimeoutMs) {
    throw new Error(`Expo export timeout must be between 1 and ${exportTimeoutMs} ms.`);
  }
  const requested = resolve(directory);
  try {
    mkdirSync(requested);
  } catch (error) {
    if (error.code === 'EEXIST') throw new Error(`Export run directory already exists: ${requested}`);
    throw error;
  }
  const runDirectory = realpathSync(requested);
  const runId = randomUUID();
  const pending = join(runDirectory, 'pending');
  // Retain the worker's acknowledgement on a parent-owned handle. Managed Windows runners can
  // reject the anonymous pipes used by spawnSync.
  const stdout = openSync(join(runDirectory, 'export.log'), 'wx+', 0o600);
  let result;
  let log;
  try {
    result = await launch(process.execPath, [script, '--worker', pending, runId], {
      cwd: mobile,
      env: { ...process.env, CI: 'true', EXPO_OFFLINE: '1', EXPO_NO_TELEMETRY: '1', EXPO_NO_DOTENV: '1' },
      stdio: ['ignore', stdout, 'inherit'],
      timeout: timeoutMs,
      killSignal: 'SIGKILL',
    });
    const size = fstatSync(stdout).size;
    if (size > 4 * 1024 * 1024) throw new Error('Expo export log exceeds 4 MiB.');
    const bytes = Buffer.alloc(size);
    if (readSync(stdout, bytes, 0, size, 0) !== size) throw new Error('Incomplete Expo worker log.');
    log = bytes.toString('utf8');
  } finally {
    closeSync(stdout);
  }
  const receipts = [];
  for (const line of log.split(/\r?\n/)) {
    if (line.startsWith(receiptMarker)) receipts.push(line.slice(receiptMarker.length));
    else if (line) console.log(line);
  }
  if (result.error?.code === 'ETIMEDOUT') throw new Error(`Expo export timed out after ${timeoutMs} ms.`);
  if (result.error) throw new Error(`Expo export could not run: ${result.error.message}`);
  if (result.status !== 0 || result.signal) {
    throw new Error(`Expo export failed with ${result.signal ?? `exit code ${result.status}`}.`);
  }
  if (receipts.length !== 1 || !sha256Pattern.test(receipts[0])) throw new Error('Missing or invalid Expo export completion record.');
  const [receiptSha256] = receipts;
  verifyMetroExport(pending, receiptSha256, runId);
  const output = join(runDirectory, 'bundle');
  renameSync(pending, output);
  return { directory: output, receiptSha256 };
}

async function exportInWorker(pending, runId) {
  if (basename(pending) !== 'pending' || !runIdPattern.test(runId) || lstatSync(pending, { throwIfNoEntry: false })) {
    throw new Error('Expo requires a fresh staging directory.');
  }
  const cliDirectory = join(mobile, 'node_modules', '@expo', 'cli');
  const lock = readJson(join(mobile, 'package-lock.json'));
  assertExpoCliVersion(lock.packages?.['node_modules/@expo/cli']?.version, readJson(join(cliDirectory, 'package.json')));
  const require = createRequire(import.meta.url);
  const { expoExport } = require(join(cliDirectory, 'build', 'src', 'export', 'index.js'));
  const receiptSha256 = await recordCompletedExport(pending, runId, async () => {
    await expoExport(['--platform', 'android', '--platform', 'ios', '--source-maps', '--no-bytecode', '--max-workers', '1', '--output-dir', pending]);
    if (process.exitCode) throw new Error(`Expo set exit code ${process.exitCode}.`);
    for (const stream of [process.stdout, process.stderr]) {
      await new Promise((done, reject) => stream.write('', (error) => error ? reject(error) : done()));
    }
  });
  // Expo's post-export watchdog can return without scheduling a timer on Windows.
  process.stdout.write(`\n${receiptMarker}${receiptSha256}\n`, (error) => process.exit(error ? 1 : 0));
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  const [mode, pending, runId, ...extra] = process.argv.slice(2);
  try {
    if (mode === '--worker' && pending && runId && !extra.length) {
      await exportInWorker(pending, runId);
    } else if (mode && !pending && !extra.length && !mode.startsWith('-')) {
      const exported = await exportFreshMobileBundles(mode);
      console.log(`Expo export completed with exit code 0. Fresh bundles: ${exported.directory}`);
      console.log(`${receiptMarker}${exported.receiptSha256}`);
    } else {
      throw new Error('Usage: node scripts/export-mobile-notice-bundles.mjs <new-run-directory>');
    }
  } catch (error) {
    if (mode === '--worker') {
      process.stderr.write(`${error.message}\n`, () => process.exit(1));
    } else {
      console.error(error.message);
      process.exitCode = 1;
    }
  }
}
