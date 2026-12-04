import { lstatSync, readdirSync } from 'node:fs';
import { join } from 'node:path';

export function listPublishedFiles(directory) {
  if (!lstatSync(directory, { throwIfNoEntry: false })?.isDirectory()) {
    throw new Error(`Missing or non-regular export directory ${directory}.`);
  }
  const files = new Set();
  function visit(prefix) {
    for (const entry of readdirSync(join(directory, prefix), { withFileTypes: true })) {
      const path = prefix ? `${prefix}/${entry.name}` : entry.name;
      if (entry.isDirectory()) visit(path);
      else if (entry.isFile()) files.add(path);
      else throw new Error(`Unclassified published file or symbolic link ${path}.`);
    }
  }
  visit('');
  return files;
}

export function assertPublishedFiles(actual, expected) {
  for (const name of actual) {
    if (!expected.has(name)) throw new Error(`Unclassified published output ${name}.`);
  }
  for (const name of expected) {
    if (!actual.has(name)) throw new Error(`Missing published output ${name}.`);
  }
}
