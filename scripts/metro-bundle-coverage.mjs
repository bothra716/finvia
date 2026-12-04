import { createRequire } from 'node:module';

const require = createRequire(new URL('../mobile/package.json', import.meta.url));
const base64 = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';
const prelude = 'var __BUNDLE_START_TIME__=globalThis.nativePerformanceNow?nativePerformanceNow():Date.now(),__DEV__=false,process=globalThis.process||{},__METRO_GLOBAL_PREFIX__=\'\';process.env=process.env||{};process.env.NODE_ENV=process.env.NODE_ENV||"production";';
const environmentPolyfill = "'undefined'!=typeof globalThis?globalThis:'undefined'!=typeof global?global:'undefined'!=typeof window&&window;";
const polyfillArgument = "'undefined'!=typeof globalThis?globalThis:'undefined'!=typeof global?global:'undefined'!=typeof window?window:this";
const uuid = /^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/;
const lineBreak = /\r\n|[\r\n\u2028\u2029]/;
const punctuation = new Set(['{', '}', '(', ')', ',', ';', '.']);
const localSources = new Set([
  '__prelude__', '\0polyfill:environment-variables', '\0polyfill:external-require', '\0shim:HMRClientProdShim.js',
  '/index.ts', '/App.tsx',
]);

function decodeSegment(segment) {
  const values = [];
  let value = 0;
  let shift = 0;
  for (const char of segment) {
    const digit = base64.indexOf(char);
    if (digit < 0 || shift > 30) throw new Error('Invalid source map VLQ mapping.');
    value += (digit & 31) * 2 ** shift;
    if (digit & 32) {
      shift += 5;
    } else {
      if (value > 0xffffffff) throw new Error('Source map VLQ mapping value is out of range.');
      values.push((value % 2 ? -1 : 1) * Math.floor(value / 2));
      value = 0;
      shift = 0;
    }
  }
  if (shift || ![1, 4, 5].includes(values.length)) throw new Error('Malformed source map mapping segment.');
  return values;
}

function validateSection(map) {
  if (map?.version !== 3 || Object.hasOwn(map, 'sections') || (map.sourceRoot !== undefined && map.sourceRoot !== '') ||
      !Array.isArray(map.sources) || map.sources.length !== 1 || typeof map.sources[0] !== 'string' || !map.sources[0] ||
      !Array.isArray(map.sourcesContent) || map.sourcesContent.length !== 1 || typeof map.sourcesContent[0] !== 'string' ||
      !map.sourcesContent[0].length || !Array.isArray(map.names) || map.names.some((name) => typeof name !== 'string') ||
      typeof map.mappings !== 'string') {
    throw new Error('Invalid Metro source map section or source record.');
  }
  const source = map.sources[0];
  if (!localSources.has(source) &&
      (!source.startsWith('/node_modules/') || source.includes('\\') || source.split('/').some((part) => part === '.' || part === '..'))) {
    throw new Error(`Unclassified Metro source provenance ${JSON.stringify(source)}.`);
  }
  return source;
}

function mappingPositions(map, generated, offset) {
  const original = map.sourcesContent[0].split(lineBreak);
  let sourceIndex = 0;
  let originalLine = 0;
  let originalColumn = 0;
  let nameIndex = 0;
  return map.mappings.split(';').map((row, line) => {
    let column = 0;
    let previousColumn = -1;
    const columns = [];
    for (const segment of row ? row.split(',') : []) {
      const fields = decodeSegment(segment);
      column += fields[0];
      if (column <= previousColumn || column > generated[offset + line]?.length) {
        throw new Error('Generated source map mapping is out of order or outside the bundle.');
      }
      previousColumn = column;
      const mapped = fields.length !== 1;
      columns.push({ column, mapped });
      if (!mapped) continue;
      sourceIndex += fields[1];
      originalLine += fields[2];
      originalColumn += fields[3];
      if (sourceIndex !== 0 || original[originalLine] === undefined || originalColumn < 0 || originalColumn > original[originalLine].length) {
        throw new Error('Original source map mapping is outside the declared source.');
      }
      if (fields.length === 5) {
        nameIndex += fields[4];
        if (nameIndex < 0 || nameIndex >= map.names.length) throw new Error('Source map name index is out of range.');
      }
    }
    return columns;
  });
}

function statementCall(statement, name) {
  const call = statement?.type === 'ExpressionStatement' ? statement.expression : null;
  return call?.type === 'CallExpression' && call.callee.type === 'Identifier' && call.callee.name === name ? call : null;
}

// Metro/Babel leave these exact CommonJS interop shapes unmapped in the pinned export.
// Match the entire helper and require its references to agree before exempting any token.
const jsId = String.raw`[$A-Z_a-z][$\w]*`;
const moduleMarker = new RegExp(String.raw`Object\.defineProperty\((${jsId}),['"]__esModule['"],\{value:!0\}\)`, 'g');
const defaultHelper = new RegExp(
  String.raw`function ${jsId}\((?<input>${jsId})\)\{return \k<input>&&\k<input>\.__esModule\?\k<input>:\{default:\k<input>\}\}`, 'g');
const wildcardHelper = new RegExp(
  String.raw`function(?: ${jsId})?\((?<input>${jsId})\)\{if\(\k<input>&&\k<input>\.__esModule\)return \k<input>;` +
  String.raw`var (?<output>${jsId})=\{\};return \k<input>&&Object\.keys\(\k<input>\)\.forEach\(function\((?<key>${jsId})\)` +
  String.raw`\{if\('default'!==\k<key>\)\{var (?<descriptor>${jsId})=Object\.getOwnPropertyDescriptor\(\k<input>,\k<key>\);` +
  String.raw`Object\.defineProperty\(\k<output>,\k<key>,\k<descriptor>\.get\?\k<descriptor>:\{enumerable:!0,get:function\(\)` +
  String.raw`\{return \k<input>\[\k<key>\]\}\}\)\}\}\),\k<output>\.default=\k<input>,\k<output>\}`, 'g');
const inlineDefault = new RegExp(
  String.raw`\((?<assignment>(?<temporary>${jsId})=)${jsId}\)&&(?<fallback>\k<temporary>\.__esModule\?\k<temporary>:\{default:\k<temporary>\})`, 'dg');
const leadingTemporaries = new RegExp(String.raw`\bvar ((?:${jsId},)+)`, 'dg');

function generatedSpans(code, start, end, body, factory, tokens) {
  const spans = (body?.directives ?? []).filter((directive) => directive.value.value === 'use strict')
    .map(({ start, end }) => [start, end]);
  if (!factory) return spans;
  const text = code.slice(start, end);
  const starts = new Set(tokens.map((token) => token.start));
  const allow = (from, to) => {
    if (starts.has(start + from)) spans.push([start + from, start + to]);
  };
  for (const match of text.matchAll(moduleMarker)) {
    if (match[1] === factory.params[5]?.name) allow(match.index, match.index + match[0].length);
  }
  for (const pattern of [defaultHelper, wildcardHelper]) {
    for (const match of text.matchAll(pattern)) allow(match.index, match.index + match[0].length);
  }
  const temporaries = new Set();
  for (const match of text.matchAll(inlineDefault)) {
    if (!starts.has(start + match.index)) continue;
    temporaries.add(match.groups.temporary);
    allow(...match.indices.groups.assignment);
    allow(...match.indices.groups.fallback);
  }
  for (const match of text.matchAll(leadingTemporaries)) {
    if (!starts.has(start + match.index)) continue;
    let offset = match.indices[1][0];
    for (const name of match[1].slice(0, -1).split(',')) {
      if (temporaries.has(name)) allow(offset, offset + name.length);
      offset += name.length + 1;
    }
  }
  return spans.sort((left, right) => left[0] - right[0]);
}

function mappedToken(points, index, start, end, payloadColumn) {
  let position = start;
  for (let i = index; i < points.length; i++) {
    const point = points[i];
    if (!point.mapped || point.column > position || point.column < payloadColumn) return false;
    const next = points[i + 1];
    // Without a following boundary, the last mapping may cover the rest of its own token only.
    if (!next) return point.column >= start;
    if (next.column >= end) return true;
    position = next.column;
  }
  return false;
}

function checkCoverage(start, end, firstLine, rows, offsets, generated, tokens, source, exemptions) {
  const incomplete = () => new Error(`Incomplete Metro source map coverage for ${JSON.stringify(source)}.`);
  const anchors = rows.reduce((total, row, index) => total + row.filter(({ column, mapped }) =>
    mapped && offsets[firstLine + index] + column >= start && offsets[firstLine + index] + column < end).length, 0);
  if (anchors < 2) throw incomplete();

  const indexes = rows.map(() => 0);
  let exemption = 0;
  for (const token of tokens) {
    if (typeof token.type === 'string' || punctuation.has(token.type.label)) continue;
    while (exemptions[exemption]?.[1] <= token.start) exemption++;
    if (exemptions[exemption]?.[0] <= token.start && token.end <= exemptions[exemption][1]) continue;
    const from = token.loc.start.line - 1;
    const to = token.loc.end.line - 1;
    for (let line = from; line <= to; line++) {
      const column = line === from ? token.loc.start.column : 0;
      const limit = line === to ? token.loc.end.column : generated[line].length;
      if (column === limit) continue;
      const row = line - firstLine;
      const points = rows[row];
      while (points[indexes[row] + 1]?.column <= column) indexes[row]++;
      if (!mappedToken(points, indexes[row], column, limit, Math.max(0, start - offsets[line]))) {
        throw incomplete();
      }
    }
  }
}

export function validateMetroBundle(code, map) {
  const { parse } = require('@babel/parser');
  const { program, comments, tokens } = parse(code, { sourceType: 'script', tokens: true });
  const debugIds = comments.filter((comment) => comment.value.startsWith('# debugId='));
  if (debugIds.length !== 1 || debugIds[0].type !== 'CommentLine' || code.slice(debugIds[0].end).trim() ||
      typeof map?.debugId !== 'string' || !uuid.test(map.debugId) || debugIds[0].value !== `# debugId=${map.debugId}`) {
    throw new Error('Metro bundle and source map debugId values must match.');
  }
  if (map.version !== 3 || !Array.isArray(map.sections) || !map.sections.length || Object.hasOwn(map, 'sources') ||
      Object.hasOwn(map, 'mappings') || program.directives.length) {
    throw new Error('Expected nonempty indexed Metro source map sections for the M1 export profile.');
  }

  const generated = code.split(lineBreak);
  const lineStarts = [0, ...Array.from(code.matchAll(/\r\n|[\r\n\u2028\u2029]/g), (match) => match.index + match[0].length)];
  const moduleIds = new Set();
  let statementIndex = 0;
  let tokenIndex = 0;
  let previousLine = -1;
  for (const section of map.sections) {
    const line = section?.offset?.line;
    if (!Number.isSafeInteger(line) || line <= previousLine || section.offset.column !== 0 || Object.hasOwn(section, 'url')) {
      throw new Error('Invalid Metro source map section offset.');
    }
    previousLine = line;
    const source = validateSection(section.map);
    if (source === '__prelude__') {
      // The pinned production serializer deliberately emits the generated prelude without mappings.
      if (line !== 0 || generated[0] !== prelude || section.map.sourcesContent[0] !== prelude || section.map.mappings !== '') {
        throw new Error('Unexpected unmapped Metro prelude.');
      }
      while (program.body[statementIndex]?.loc.start.line === 1) statementIndex++;
      continue;
    }
    const statement = program.body[statementIndex++];
    if (!statement || statement.loc.start.line !== line + 1 || statement.loc.start.column !== 0) {
      throw new Error('Incomplete Metro source map coverage at a generated statement boundary.');
    }
    const rows = mappingPositions(section.map, generated, line);
    if (rows.length !== statement.loc.end.line - line) throw new Error('Incomplete Metro source map coverage for the generated line span.');
    const definition = statementCall(statement, '__d');
    const factory = definition?.arguments[0];
    if (definition) {
      const [, id, dependencies] = definition.arguments;
      if (definition.arguments.length !== 3 || factory?.type !== 'FunctionExpression' || factory.async || factory.generator ||
          factory.params.some((param) => param.type !== 'Identifier') || id?.type !== 'NumericLiteral' ||
          !Number.isSafeInteger(id.value) || id.value < 0 || moduleIds.has(id.value) || dependencies?.type !== 'ArrayExpression' ||
          dependencies.elements.some((dep) => dep?.type !== 'NumericLiteral' || !Number.isSafeInteger(dep.value) || dep.value < 0)) {
        throw new Error('Unexpected Metro module definition.');
      }
      moduleIds.add(id.value);
      if (!factory.body.body.length && !factory.body.directives.length && !dependencies.elements.length &&
          rows.every((points) => points.every((point) => !point.mapped))) continue;
    } else if (moduleIds.size) {
      throw new Error('Unexpected mapped statement after Metro module definitions.');
    }
    if (source === '\0polyfill:environment-variables') {
      if (generated[line] !== environmentPolyfill || section.map.sourcesContent[0] !== '//' ||
          rows.some((points) => points.some((point) => point.mapped))) {
        throw new Error('Unexpected unmapped Expo environment polyfill.');
      }
      continue;
    }
    const expr = statement.expression;
    const callee = expr?.type === 'UnaryExpression' && expr.operator === '!' ? expr.argument.callee : null;
    const polyfill = callee?.type === 'FunctionExpression' && !callee.async && !callee.generator &&
      callee.params.length === 1 && callee.params[0].type === 'Identifier' &&
      code.slice(statement.start, callee.start) === '!(' && code.slice(callee.body.end, statement.end) === `)(${polyfillArgument});`;
    const body = factory?.body ?? (polyfill ? callee.body : null);
    const start = body ? body.start + 1 : statement.start;
    const end = body ? body.end - 1 : statement.end;
    while (tokens[tokenIndex]?.start < statement.start) tokenIndex++;
    const first = tokenIndex;
    while (tokens[tokenIndex]?.start < statement.end) tokenIndex++;
    const payload = tokens.slice(first, tokenIndex).filter((token) => token.start >= start && token.end <= end);
    checkCoverage(start, end, line, rows, lineStarts, generated, payload, source, generatedSpans(code, start, end, body, factory, payload));
  }
  const startup = program.body.slice(statementIndex);
  if (!moduleIds.size || !startup.length || startup.some((statement) => {
    const call = statementCall(statement, '__r');
    return call?.arguments.length !== 1 || call.arguments[0].type !== 'NumericLiteral' || !moduleIds.has(call.arguments[0].value);
  })) {
    throw new Error('Incomplete Metro source map coverage or unmapped JavaScript after the module inventory.');
  }
}
