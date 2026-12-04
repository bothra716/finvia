import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createHash, randomUUID } from 'node:crypto';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { test } from 'node:test';
import {
  assertExpoCliVersion, exportFreshMobileBundles, readMetroExport, recordCompletedExport,
} from '../scripts/export-mobile-notice-bundles.mjs';
import { validateMetroBundle } from '../scripts/metro-bundle-coverage.mjs';

function runDirectory(t) {
  const directory = mkdtempSync(join(tmpdir(), 'finvia-export-test-'));
  t.after(() => rmSync(directory, { recursive: true }));
  return join(directory, 'fresh');
}

function fixture(platform, payload = platform === 'android' ? 'x();y();' : 'x();z();') {
  const code = `__d(function(){${payload}},0,[]);\n__r(0);`;
  const contentHash = createHash('md5').update(code).digest('hex');
  const name = `index-${contentHash}`;
  const bundle = `_expo/static/js/${platform}/${name}.js`;
  const idHash = createHash('md5').update(name).digest('hex');
  const debugId = idHash.replace(/^(.{8})(.{4}).(.{3})(.)(.{3})(.{12})$/,
    (_, a, b, c, variant, d, e) => `${a}-${b}-4${c}-${'89ab'[variant.charCodeAt(0) % 4]}${d}-${e}`);
  return { bundle, code: `${code}\n//# sourceMappingURL=http://localhost:8081/${bundle}.map\n//# debugId=${debugId}`,
    map: { version: 3, debugId, sections: [{ offset: { line: 0, column: 0 }, map: {
      version: 3, sources: ['/index.ts'], sourcesContent: [payload], names: [], mappings: 'eAAA,IAAI',
    } }] },
  };
}

function writeBundles(staging, { omitted, empty } = {}) {
  const metadata = { version: 0, bundler: 'metro', fileMetadata: {} };
  for (const platform of ['android', 'ios']) {
    const { bundle, code, map } = fixture(platform);
    const file = join(staging, bundle);
    mkdirSync(dirname(file), { recursive: true });
    metadata.fileMetadata[platform] = { bundle, assets: [] };
    if (omitted !== platform) writeFileSync(file, code);
    if (omitted !== `${platform}.map`) {
      writeFileSync(`${file}.map`, empty === `${platform}.map` ? '' : JSON.stringify(map));
    }
  }
  writeFileSync(join(staging, 'metadata.json'), JSON.stringify(metadata));
}

async function stageCompletedExport([pending, runId], { stdio }, { edit, ...options } = {}) {
  const receiptSha256 = await recordCompletedExport(pending, runId, async () => {
    writeBundles(pending, options);
    edit?.(pending);
  });
  writeFileSync(stdio[1], `EXPO_EXPORT_RECEIPT_SHA256=${receiptSha256}\n`);
  return { status: 0, signal: null };
}

const mockExport = (_file, args, options) => stageCompletedExport(args.slice(-2), options);

test('the export adapter requires the tested locked and installed Expo CLI version', () => {
  assert.doesNotThrow(() => assertExpoCliVersion('58.1.22', { name: '@expo/cli', version: '58.1.22' }));
  assert.throws(() => assertExpoCliVersion('58.1.23', { name: '@expo/cli', version: '58.1.23' }), /58.1.22/);
  assert.throws(() => assertExpoCliVersion('58.1.22', { name: '@expo/cli', version: '58.1.23' }), /58.1.22/);
});

test('a rejected export does not record completion even when it wrote the files', async (t) => {
  const directory = runDirectory(t);
  await assert.rejects(recordCompletedExport(join(directory, 'pending'), randomUUID(), async () => {
    writeBundles(join(directory, 'pending'));
    throw new Error('Exporter rejected');
  }), /Exporter rejected/);
  assert.equal(existsSync(join(directory, 'export-complete')), false);
});

test('publishes fresh bundles after the worker acknowledges completion and exits zero', async (t) => {
  const directory = runDirectory(t);
  const { directory: output, receiptSha256 } = await exportFreshMobileBundles(directory, { launch: mockExport });
  assert.equal(output, join(directory, 'bundle'));
  assert.equal(existsSync(join(output, 'metadata.json')), true);
  assert.equal(existsSync(join(directory, 'pending')), false);
  assert.deepEqual(readMetroExport(output, receiptSha256).map(({ platform }) => platform), ['android', 'ios']);
  assert.throws(() => readMetroExport(output), /trusted Expo export receipt/i);
});

test('rejects reuse of a directory even when it contains valid old bundles', async (t) => {
  const directory = runDirectory(t);
  writeBundles(join(directory, 'bundle'));
  await assert.rejects(exportFreshMobileBundles(directory, { launch: () => assert.fail('Must not launch') }), /already exists/i);
  assert.equal(existsSync(join(directory, 'bundle', 'metadata.json')), true);
});

for (const [label, options, message] of [
  ['missing Android bundle', { omitted: 'android' }, /missing.*android.*bundle/i],
  ['missing iOS source map', { omitted: 'ios.map' }, /missing.*ios.*source map/i],
  ['empty iOS source map', { empty: 'ios.map' }, /empty.*ios.*source map/i],
]) {
  test(`rejects a completed export with ${label}`, async (t) => {
    const directory = runDirectory(t);
    await assert.rejects(exportFreshMobileBundles(directory, { launch(_file, args, worker) {
      return stageCompletedExport(args.slice(-2), worker, options);
    } }), message);
    assert.equal(existsSync(join(directory, 'bundle')), false);
  });
}

test('zero exit with artifacts still requires the explicit completion record', async (t) => {
  const directory = runDirectory(t);
  await assert.rejects(exportFreshMobileBundles(directory, { launch(_file, args) {
    writeBundles(args.at(-2));
    return { status: 0, signal: null };
  } }), /completion record/i);
  assert.equal(existsSync(join(directory, 'bundle')), false);
});

test('rejects a real nonzero child exit even with a completion record and valid artifacts', async (t) => {
  const directory = runDirectory(t);
  await assert.rejects(exportFreshMobileBundles(directory, { async launch(file, args, options) {
    await stageCompletedExport(args.slice(-2), options);
    return spawnSync(file, ['-e', 'process.exit(7)'], options);
  } }), /exit code 7/i);
  assert.equal(existsSync(join(directory, 'bundle')), false);
});

test('a real subprocess timeout never publishes ready artifacts', async (t) => {
  const directory = runDirectory(t);
  await assert.rejects(exportFreshMobileBundles(directory, { timeoutMs: 300, async launch(file, args, options) {
    await stageCompletedExport(args.slice(-2), options);
    return spawnSync(file, ['-e', 'setInterval(() => {}, 50)'], options);
  } }), /timed out/i);
  assert.equal(existsSync(join(directory, 'bundle')), false);
});

const android = fixture('android').bundle;
const ios = fixture('ios').bundle;
const editJson = (path, edit) => {
  const value = JSON.parse(readFileSync(path, 'utf8'));
  edit(value);
  writeFileSync(path, JSON.stringify(value));
};

test('every executable span is mapped on a minified line with several calls', () => {
  const debugId = '11111111-1111-4111-8111-111111111111';
  const code = `__d(function(){x();y();z();},0,[]);\n__r(0);\n//# debugId=${debugId}`;
  const section = { version: 3, sources: ['/index.ts'], sourcesContent: ['x();y();z();'], names: [], mappings: 'eAAA,IAAI,IAAI' };
  const map = { version: 3, debugId, sections: [{ offset: { line: 0, column: 0 }, map: section }] };
  assert.doesNotThrow(() => validateMetroBundle(code, map));
  section.mappings = 'mBAAI,IAAI'; // Covers y() and z(), leaving x() before the first mapping.
  assert.throws(() => validateMetroBundle(code, map), /coverage/i);
});

test('an explicit unmapped segment can interrupt coverage on an otherwise mapped minified line', () => {
  const debugId = '11111111-1111-4111-8111-111111111111';
  const code = `__d(function(){x();y();z();},0,[]);\n__r(0);\n//# debugId=${debugId}`;
  const section = { version: 3, sources: ['/index.ts'], sourcesContent: ['x();y();z();'], names: [], mappings: 'eAAA,I,IAAQ' };
  const map = { version: 3, debugId, sections: [{ offset: { line: 0, column: 0 }, map: section }] };
  assert.throws(() => validateMetroBundle(code, map), /coverage/i);
});

test('an unmapped segment inside an executable token fails even when its first character is mapped', () => {
  const debugId = '11111111-1111-4111-8111-111111111111';
  const code = `__d(function(){first();y();},0,[]);\n__r(0);\n//# debugId=${debugId}`;
  const section = { version: 3, sources: ['/index.ts'], sourcesContent: ['first();y();'], names: [], mappings: 'eAAA,GAAG,KAAK' };
  const map = { version: 3, debugId, sections: [{ offset: { line: 0, column: 0 }, map: section }] };
  assert.doesNotThrow(() => validateMetroBundle(code, map));
  section.mappings = 'eAAA,E,CAAG,KAAK'; // Column 17 is explicitly unmapped within the identifier starting at 15.
  assert.throws(() => validateMetroBundle(code, map), /coverage/i);
});

test('only the known unmapped CommonJS module marker qualifies for the compiler exemption', () => {
  const debugId = '11111111-1111-4111-8111-111111111111';
  const code = `__d(function(g,r,i,a,m,e,d){'use strict';Object.defineProperty(e,'__esModule',{value:!0}),x();y();},0,[]);\n__r(0);\n//# debugId=${debugId}`;
  const section = { version: 3, sources: ['/index.ts'], sourcesContent: ['x();y();'], names: [], mappings: '0FAAA,IAAI' };
  const map = { version: 3, debugId, sections: [{ offset: { line: 0, column: 0 }, map: section }] };
  assert.doesNotThrow(() => validateMetroBundle(code, map));
  assert.throws(() => validateMetroBundle(code.replace('value:!0', 'value:!1'), map), /coverage/i);
});

test('independent validation rejects a structurally valid bundle and map substituted after export', async (t) => {
  const directory = runDirectory(t);
  const { directory: output, receiptSha256 } = await exportFreshMobileBundles(directory, { launch: mockExport });
  const bundle = join(output, android);
  const replacement = readFileSync(bundle, 'utf8').replace('localhost:8081/', 'localhost:8082/');
  editJson(`${bundle}.map`, (map) => { map.sections[0].map.sources[0] = '/App.tsx'; });
  assert.doesNotThrow(() => validateMetroBundle(replacement, JSON.parse(readFileSync(`${bundle}.map`))));
  // Both copies still have Expo's content filename hash and corresponding debugId.
  assert.throws(() => readMetroExport(output, receiptSha256), /SHA-256 mismatch.*\.js\.map/i);
  writeFileSync(bundle, replacement);
  assert.throws(() => readMetroExport(output, receiptSha256), /SHA-256 mismatch.*\.js\.$/i);
});

test('independent validation checks metadata and rejects missing or additional published files', async (t) => {
  const { directory: output, receiptSha256 } = await exportFreshMobileBundles(runDirectory(t), { launch: mockExport });
  const metadata = join(output, 'metadata.json');
  const original = readFileSync(metadata);
  writeFileSync(metadata, Buffer.concat([original, Buffer.from('\n')]));
  assert.throws(() => readMetroExport(output, receiptSha256), /SHA-256 mismatch.*metadata\.json/i);
  writeFileSync(metadata, original);
  const extra = join(output, 'extra.js');
  writeFileSync(extra, 'x();');
  assert.throws(() => readMetroExport(output, receiptSha256), /Unclassified published output extra\.js/i);
  rmSync(extra);
  rmSync(join(output, ios));
  assert.throws(() => readMetroExport(output, receiptSha256), /Missing published output.*ios/i);
});

test('a receipt from another completed run cannot be used even with identical artifacts', async (t) => {
  const firstRun = runDirectory(t);
  const secondRun = runDirectory(t);
  const first = await exportFreshMobileBundles(firstRun, { launch: mockExport });
  const second = await exportFreshMobileBundles(secondRun, { launch: mockExport });
  writeFileSync(join(firstRun, 'export-complete'), readFileSync(join(secondRun, 'export-complete')));
  assert.throws(() => readMetroExport(first.directory, first.receiptSha256), /receipt SHA-256 mismatch/i);
  assert.throws(() => readMetroExport(first.directory, second.receiptSha256), /completion record for this run/i);
});

test('the parent rejects an acknowledged receipt issued for a different run ID', async (t) => {
  const directory = runDirectory(t);
  await assert.rejects(exportFreshMobileBundles(directory, { launch(_file, args, options) {
    return stageCompletedExport([args.at(-2), randomUUID()], options);
  } }), /completion record for this run/i);
  assert.equal(existsSync(join(directory, 'bundle')), false);
});

test('the parent rejects a replacement receipt even if the worker reported success', async (t) => {
  const directory = runDirectory(t);
  await assert.rejects(exportFreshMobileBundles(directory, { async launch(file, args, options) {
    const result = await mockExport(file, args, options);
    const receipt = join(directory, 'export-complete');
    writeFileSync(receipt, readFileSync(receipt, 'utf8') + '\n');
    return result;
  } }), /receipt SHA-256 mismatch/i);
  assert.equal(existsSync(join(directory, 'bundle')), false);
});

test('the parent rejects changes to staged bytes after the worker acknowledged the receipt', async (t) => {
  const directory = runDirectory(t);
  await assert.rejects(exportFreshMobileBundles(directory, { async launch(file, args, options) {
    const result = await mockExport(file, args, options);
    const map = join(args.at(-2), `${ios}.map`);
    writeFileSync(map, readFileSync(map, 'utf8') + '\n');
    return result;
  } }), /SHA-256 mismatch.*\.js\.map/i);
  assert.equal(existsSync(join(directory, 'bundle')), false);
});

for (const [label, edit, expected] of [
  ['swapped Android and iOS maps', (staging) => {
    const androidMap = join(staging, `${android}.map`);
    const iosMap = join(staging, `${ios}.map`);
    const saved = readFileSync(androidMap);
    writeFileSync(androidMap, readFileSync(iosMap));
    writeFileSync(iosMap, saved);
  }, /debugId/i],
  ['absent debug ID', (staging) => editJson(join(staging, `${android}.map`), (map) => { delete map.debugId; }), /debugId/i],
  ['empty indexed map', (staging) => editJson(join(staging, `${android}.map`), (map) => { map.sections = []; }), /section/i],
  ['empty source list', (staging) => editJson(join(staging, `${android}.map`), (map) => { map.sections[0].map.sources = []; }), /source/i],
  ['malformed VLQ segment', (staging) => editJson(join(staging, `${android}.map`), (map) => { map.sections[0].map.mappings = '!!!!!'; }), /mapping|VLQ/i],
  ['incomplete mapping with the correct debug ID', (staging) => editJson(join(staging, `${android}.map`), (map) => { map.sections[0].map.mappings = 'eAAA'; }), /coverage/i],
  ['two valid anchors that omit the end of the module', (staging) => editJson(join(staging, `${android}.map`), (map) => { map.sections[0].map.mappings = 'eAAA,CAAC'; }), /coverage/i],
  ['unmapped module with a matching debug ID', (staging) => {
    const f = join(staging, android);
    writeFileSync(f, readFileSync(f, 'utf8').replace('__r(0);', '__d(function(){z();},1,[]);\n__r(0);'));
  }, /coverage|unmapped/i],
  ['unclassified separately emitted JavaScript', (staging) => writeFileSync(join(staging, '_expo/static/js/android/extra.js'), 'x();'), /unclassified/i],
  ['copied package data', (staging) => writeFileSync(join(staging, 'browser-data.json'), '{}'), /unclassified/i],
  ['unclassified declared Expo assets', (staging) => editJson(join(staging, 'metadata.json'), (meta) => { meta.fileMetadata.ios.assets = [{ path: 'assets/image.png' }]; }), /asset/i],
  ['a mismatched Expo filename hash', (staging) => {
    const file = join(staging, android);
    writeFileSync(file, readFileSync(file, 'utf8').replace('x();', 'w();'));
  }, /Expo bundle content hash/i],
  ['matching debug IDs that differ from the Expo filename binding', (staging) => {
    const file = join(staging, android);
    const substituteId = '11111111-1111-4111-8111-111111111111';
    writeFileSync(file, readFileSync(file, 'utf8').replace(/debugId=.*/, `debugId=${substituteId}`));
    editJson(`${file}.map`, (map) => { map.debugId = substituteId; });
  }, /Expo content filename and debugId/i],
]) {
  test(`rejects ${label} at the export boundary`, async (t) => {
    const directory = runDirectory(t);
    await assert.rejects(exportFreshMobileBundles(directory, { launch(_file, args, options) {
      return stageCompletedExport(args.slice(-2), options, { edit });
    } }), expected);
    assert.equal(existsSync(join(directory, 'bundle')), false);
    assert.equal(existsSync(join(directory, 'export-complete')), false);
  });
}
