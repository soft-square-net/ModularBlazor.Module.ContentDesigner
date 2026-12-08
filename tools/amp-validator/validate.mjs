#!/usr/bin/env node
// The official AMP validator (the amphtml-validator npm package, pinned in package.json) on AMP pages: files, folders
// (every *.html in them, recursively) and http(s) addresses. Exit code: 0 every page passes, 1 a page fails, 2 nothing
// to check or the validator could not be loaded.
//
//   node validate.mjs <file|folder|url>... [--validator <path|url>] [--refresh] [--format text|github] [--fetch-only]
//
// The validator itself is JavaScript the AMP CDN serves (https://cdn.ampproject.org/v0/validator_wasm.js); the npm
// package only loads it. To keep runs offline and repeatable it is downloaded once (with retries) into a cache file:
// AMP_VALIDATOR_JS names it (default: .cache/validator_wasm.js beside this script). --refresh downloads it again and
// keeps the cached copy only when the CDN can't be reached, so CI checks with today's rules but is not flaky when the
// CDN is (CI keeps the file in actions/cache). --fetch-only fills the cache and stops. --validator (or AMP_VALIDATOR_JS pointing at a file that exists)
// uses that copy as it is.
//
// As a module: import { loadValidator, validatePages } from './validate.mjs' (for the e2e suite: pass it the page
// addresses or saved pages; each result is { page, status, errors: [{ line, col, severity, code, message, specUrl }] }).

import { readFile, readdir, stat, writeFile, mkdir, rename } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import { dirname, join, resolve, relative, extname } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);
const amphtml = require('amphtml-validator');

const here = dirname(fileURLToPath(import.meta.url));
export const VALIDATOR_URL = 'https://cdn.ampproject.org/v0/validator_wasm.js';
export const DEFAULT_CACHE = join(here, '.cache', 'validator_wasm.js');

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

/** GET a URL as text, with retries (the AMP CDN and the site under test can both blip). */
async function fetchText(url, { attempts = 4, what = url } = {}) {
  let last;
  for (let i = 1; i <= attempts; i++) {
    try {
      const response = await fetch(url, { headers: { 'user-agent': 'contentdesigner-amp-validator' } });
      if (!response.ok) throw new Error(`HTTP ${response.status}`);
      return await response.text();
    } catch (error) {
      last = error;
      if (i < attempts) await sleep(1000 * 2 ** (i - 1));
    }
  }
  throw new Error(`Could not fetch ${what}: ${last?.message ?? last}`);
}

/**
 * The validator's script: the cached file when there is one, otherwise downloaded from the AMP CDN into the cache.
 * @param {{ validator?: string, cache?: string, log?: (s: string) => void }} [options]
 * @returns {Promise<string>} the path of the script on disk
 */
export async function ensureValidatorScript({ validator, cache, refresh = false, log = () => {} } = {}) {
  if (validator && !/^https?:\/\//.test(validator)) {
    if (!existsSync(validator)) throw new Error(`The validator script ${validator} does not exist.`);
    return validator;
  }
  const file = resolve(cache ?? process.env.AMP_VALIDATOR_JS ?? DEFAULT_CACHE);
  const cached = existsSync(file);
  if (cached && !refresh) return file;
  const url = validator ?? VALIDATOR_URL;
  log(`Downloading the AMP validator from ${url} to ${file}`);
  let script;
  try {
    script = await fetchText(url, { what: 'the AMP validator' });
  } catch (error) {
    if (!cached) throw error;
    log(`${error.message}; checking with the cached copy instead.`);
    return file;
  }
  if (!script.includes('amp')) throw new Error(`${url} did not answer with the validator script.`);
  await mkdir(dirname(file), { recursive: true });
  await writeFile(file + '.part', script, 'utf8');
  await rename(file + '.part', file);
  return file;
}

/** The validator instance (amphtml-validator's getInstance over the cached script). */
export async function loadValidator(options = {}) {
  return amphtml.getInstance(await ensureValidatorScript(options));
}

async function* htmlFiles(folder) {
  for (const entry of await readdir(folder, { withFileTypes: true })) {
    const path = join(folder, entry.name);
    if (entry.isDirectory()) yield* htmlFiles(path);
    else if (['.html', '.htm'].includes(extname(entry.name).toLowerCase())) yield path;
  }
}

/** Expands the inputs: an address stays, a folder becomes its HTML files (sorted), a file stays. */
export async function expandInputs(inputs) {
  const pages = [];
  for (const input of inputs) {
    if (/^https?:\/\//.test(input)) { pages.push(input); continue; }
    const info = await stat(input).catch(() => null);
    if (!info) throw new Error(`${input} does not exist.`);
    if (info.isDirectory()) {
      const found = [];
      for await (const file of htmlFiles(input)) found.push(file);
      pages.push(...found.sort());
    } else pages.push(input);
  }
  return pages;
}

/**
 * Validates pages: addresses (fetched), files or HTML strings ({ name, html }).
 * @returns {Promise<Array<{ page: string, status: string, errors: Array<object> }>>}
 */
export async function validatePages(pages, { validator, ...options } = {}) {
  const instance = validator ?? (await loadValidator(options));
  const results = [];
  for (const page of pages) {
    const name = typeof page === 'string' ? page : page.name;
    const html = typeof page === 'string'
      ? (/^https?:\/\//.test(page) ? await fetchText(page) : await readFile(page, 'utf8'))
      : page.html;
    const result = instance.validateString(html, 'AMP');
    results.push({
      page: name,
      status: result.status,
      errors: result.errors.map((e) => ({
        line: e.line, col: e.col, severity: e.severity, code: e.code, message: e.message, specUrl: e.specUrl || null
      }))
    });
  }
  return results;
}

/** Writes the results; returns whether every page passed. */
export function report(results, { format = 'text', out = console.log } = {}) {
  const escape = (s) => String(s).replace(/%/g, '%25').replace(/\r/g, '%0D').replace(/\n/g, '%0A');
  for (const { page, status, errors } of results) {
    const shown = /^https?:\/\//.test(page) ? page : relative(process.cwd(), page) || page;
    out(`${status === 'PASS' ? 'PASS' : 'FAIL'} ${shown}`);
    for (const e of errors) {
      const text = `${e.message}${e.specUrl ? ` (see ${e.specUrl})` : ''} [${e.code}]`;
      if (format === 'github' && !/^https?:\/\//.test(page)) {
        const kind = e.severity === 'ERROR' ? 'error' : 'warning';
        out(`::${kind} file=${escape(shown)},line=${e.line},col=${e.col + 1},title=AMP validator::${escape(text)}`);
      }
      out(`  ${e.severity} ${e.line}:${e.col + 1} ${text}`);
    }
  }
  const failed = results.filter((r) => r.status !== 'PASS').length;
  out(`${results.length - failed} of ${results.length} AMP page(s) pass the official validator.`);
  return failed === 0;
}

async function main(argv) {
  const inputs = [];
  let validator, format = process.env.GITHUB_ACTIONS === 'true' ? 'github' : 'text', fetchOnly = false, refresh = false;
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === '--validator') validator = argv[++i];
    else if (arg.startsWith('--validator=')) validator = arg.slice('--validator='.length);
    else if (arg === '--format') format = argv[++i];
    else if (arg.startsWith('--format=')) format = arg.slice('--format='.length);
    else if (arg === '--fetch-only') fetchOnly = true;
    else if (arg === '--refresh') refresh = true;
    else if (arg === '--help' || arg === '-h') {
      console.log('node validate.mjs <file|folder|url>... [--validator <path|url>] [--refresh] [--format text|github] [--fetch-only]');
      return 0;
    } else inputs.push(arg);
  }
  const log = (s) => console.error(s);
  try {
    const script = await ensureValidatorScript({ validator, refresh, log });
    if (fetchOnly) { console.log(`The AMP validator is at ${script}.`); return 0; }
    const pages = await expandInputs(inputs);
    if (pages.length === 0) { console.error('No AMP pages to check.'); return 2; }
    const instance = await amphtml.getInstance(script);
    return report(await validatePages(pages, { validator: instance }), { format }) ? 0 : 1;
  } catch (error) {
    console.error(error?.message ?? error);
    return 2;
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  process.exitCode = await main(process.argv.slice(2));
}
