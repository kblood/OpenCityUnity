#!/usr/bin/env node
// BACKLOG 65: README's controls come from the same table as the in-game F1 sheet (Assets/OpenCity/Session/Resources/
// OpenCityControls.json). Writes the block between <!-- controls:begin --> and <!-- controls:end --> in README.md.
//
//   node tools/controls-sheet.mjs           rewrite the block
//   node tools/controls-sheet.mjs --check   exit 1 when README's block is not what the table makes
import { readFileSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = resolve(fileURLToPath(new URL('../', import.meta.url)));
export const TABLE = resolve(ROOT, 'Assets/OpenCity/Session/Resources/OpenCityControls.json');
export const README = resolve(ROOT, 'README.md');
export const BEGIN = '<!-- controls:begin (made by node tools/controls-sheet.mjs from Assets/OpenCity/Session/Resources/OpenCityControls.json; F1 in the game shows the same) -->';
export const END = '<!-- controls:end -->';
export const SCHEMA = 'opencity.controls.v1';

/** The table read and checked as the game reads it (ControlsTable.Parse). */
export function parseTable(json) {
  const table = typeof json === 'string' ? JSON.parse(json) : json;
  if (!table || typeof table !== 'object' || Array.isArray(table)) throw new Error('the controls table is not a JSON object');
  if (table.schema !== SCHEMA) throw new Error(`the controls table is not ${SCHEMA}`);
  if (!Array.isArray(table.sections)) throw new Error('the controls table has no sections');
  for (const s of table.sections) {
    if (!s || !s.id || !s.title) throw new Error('a section lacks its id or title');
    if (!Array.isArray(s.rows)) throw new Error(`section ${s.id} has no rows`);
    for (const r of s.rows) if (!Array.isArray(r) || r.length !== 3 || !r.every((c) => typeof c === 'string')) throw new Error(`a row of ${s.id} is not [keys, pad, what]`);
  }
  return table;
}

const cell = (text) => text.replace(/\|/g, '\\|').trim();

/** The Markdown block: one table, a bold row per group. */
export function render(table) {
  const lines = [BEGIN, '', '| Keyboard and mouse | Gamepad | What it does |', '|---|---|---|'];
  for (const s of table.sections) {
    lines.push(`| **${cell(s.title)}** | | |`);
    for (const [keys, pad, what] of s.rows) lines.push(`| ${cell(keys) || '-'} | ${cell(pad) || '-'} | ${cell(what)} |`);
    if (s.note) lines.push(`| | | *${cell(s.note)}* |`);
  }
  lines.push('', END);
  return lines.join('\n');
}

/** README with its block replaced (line endings kept). */
export function splice(readme, block) {
  const a = readme.indexOf('<!-- controls:begin'), b = readme.indexOf(END);
  if (a < 0 || b < a) throw new Error('README.md has no <!-- controls:begin --> ... <!-- controls:end --> block');
  const eol = readme.includes('\r\n') ? '\r\n' : '\n';
  return readme.slice(0, a) + block.split('\n').join(eol) + readme.slice(b + END.length);
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const table = parseTable(readFileSync(TABLE, 'utf8'));
  const readme = readFileSync(README, 'utf8');
  const next = splice(readme, render(table));
  if (process.argv.includes('--check')) {
    if (next !== readme) { console.error('controls-sheet: README.md is out of date: run node tools/controls-sheet.mjs'); process.exitCode = 1; }
    else console.log(`controls-sheet: README matches the table (${table.sections.length} groups)`);
  } else if (next !== readme) {
    writeFileSync(README, next);
    console.log(`controls-sheet: README.md rewritten (${table.sections.length} groups, ${table.sections.reduce((n, s) => n + s.rows.length, 0)} rows)`);
  } else console.log('controls-sheet: README.md already up to date');
}
