#!/usr/bin/env node
// BACKLOG 65: README's controls come from the same table as the in-game F1 sheet (Assets/OpenCity/Session/Resources/
// OpenCityControls.json). Writes the block between <!-- controls:begin --> and <!-- controls:end --> in README.md.
// BACKLOG 76 (v2): the rows are templates ({id}: the keys bound to an action, {pad:id}: its pad button); the README shows them
// with the default bindings, named as the game names them (GameSystems.Bindings BindingText.Label, OpenCity KeyBindings.Text).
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
export const SCHEMA = 'opencity.controls.v2';

/** The table read and checked as the game reads it (ControlsTable.Parse). */
export function parseTable(json) {
  const table = typeof json === 'string' ? JSON.parse(json) : json;
  if (!table || typeof table !== 'object' || Array.isArray(table)) throw new Error('the controls table is not a JSON object');
  if (table.schema !== SCHEMA) throw new Error(`the controls table is not ${SCHEMA}`);
  if (!Array.isArray(table.sections)) throw new Error('the controls table has no sections');
  if (!Array.isArray(table.actions)) throw new Error('the controls table has no actions');
  const ids = new Set();
  for (const a of table.actions) {
    if (!a || typeof a.id !== 'string' || !a.id.trim()) throw new Error('an action has no id');
    if (!Array.isArray(a.contexts) || a.contexts.length === 0) throw new Error(`action ${a.id} has no contexts`);
    if (ids.has(a.id)) throw new Error(`action ${a.id} is there twice`);
    ids.add(a.id);
    for (const side of ['keys', 'pad', 'keysAlt', 'padAlt']) parseChord(a[side]);
  }
  const named = (text, where) => {
    for (const { id } of templateIds(text)) if (!ids.has(id)) throw new Error(`${where}: '${text}' names no action '${id}'`);
  };
  for (const a of table.actions) for (const n of ['keysNote', 'padNote']) if (typeof a[n] === 'string') named(a[n], `action ${a.id}`);
  for (const s of table.sections) {
    if (!s || !s.id || !s.title) throw new Error('a section lacks its id or title');
    if (!Array.isArray(s.rows)) throw new Error(`section ${s.id} has no rows`);
    for (const r of s.rows) {
      if (!Array.isArray(r) || r.length !== 3 || !r.every((c) => typeof c === 'string')) throw new Error(`a row of ${s.id} is not [keys, pad, what]`);
      for (const c of r) named(c, `section ${s.id}`);
    }
    if (typeof s.note === 'string') named(s.note, `section ${s.id}`);
  }
  return table;
}

// ---- the game's labels (GameSystems.Bindings Chord / BindingText, OpenCity KeyBindings) ----

/** What a side with nothing bound shows (KeyBindings.Unbound). */
export const UNBOUND = '\u2013';

/** Chord.Parse: "Shift+F" to { control: 'F', modifier: 'Shift' }, "" to null (unbound). */
export function parseChord(text) {
  if (text == null || !String(text).trim()) return null;
  text = String(text);
  const plus = text.lastIndexOf('+');
  if (plus < 0) return { control: text.trim(), modifier: null };
  const control = text.slice(plus + 1).trim(), modifier = text.slice(0, plus).trim();
  if (!control) throw new Error(`'${text}' has no control after its '+'`);
  if (modifier.includes('+')) throw new Error(`'${text}' has more than one modifier`);
  return { control, modifier: modifier && modifier !== control ? modifier : null };
}

/** KeyBindings.KeyFallback: key names the table does not have, "NumpadPlus" to "Numpad Plus"; "F12" and "Q" as they are. */
export function keyFallback(name) {
  if (name.length <= 3) return name;
  let out = '';
  for (let i = 0; i < name.length; i++) {
    const ch = name[i];
    if (i > 0 && isUpper(ch) && !isUpper(name[i - 1])) out += ' ';
    out += ch;
  }
  return out;
}
const isUpper = (ch) => ch !== ch.toLowerCase() && ch === ch.toUpperCase();

/** BindingText.Label: "Shift+F" on the keys side, "LB + X" on the pad's; "" when unbound. */
export function chordLabel(chord, side, table) {
  if (!chord) return '';
  const names = (table.names && table.names[side]) || {};
  const name = (c) => (Object.prototype.hasOwnProperty.call(names, c) ? names[c] : side === 'keys' ? keyFallback(c) : c);
  const control = name(chord.control);
  if (!chord.modifier) return control;
  return name(chord.modifier) + (side === 'pad' ? ' + ' : '+') + control;
}

const actionOf = (table, id) => (table.actions || []).find((a) => a.id === id);

/** KeyBindings.Label with the defaults: the action's default chord of a side ("" when unbound or unknown). */
export function label(table, id, side = 'keys') {
  const a = actionOf(table, id);
  return a ? chordLabel(parseChord(a[side]), side, table) : '';
}

/** BindingText.Ids: the ids a template names, with the side of each. */
export function templateIds(template) {
  const list = [];
  if (!template) return list;
  for (let i = 0; i < template.length; i++) {
    if (template[i] !== '{') continue;
    const end = template.indexOf('}', i + 1);
    if (end < 0) break;
    const inner = template.slice(i + 1, end);
    list.push(inner.startsWith('pad:') ? { id: inner.slice(4), side: 'pad' } : { id: inner, side: 'keys' });
    i = end;
  }
  return list;
}

/** KeyBindings.Text with the defaults: each {id} and {pad:id} replaced by its label ("–" for one unbound). */
export function text(table, template) {
  if (!template || !template.includes('{')) return template ?? '';
  let out = '';
  for (let i = 0; i < template.length; i++) {
    const ch = template[i];
    const end = ch === '{' ? template.indexOf('}', i + 1) : -1;
    if (end < 0) { out += ch; continue; }
    const inner = template.slice(i + 1, end);
    const pad = inner.startsWith('pad:');
    const l = label(table, pad ? inner.slice(4) : inner, pad ? 'pad' : 'keys');
    out += l.length > 0 ? l : UNBOUND;
    i = end;
  }
  return out;
}

/** KeyBindings.Shown with the defaults: a side's label, else its note rendered ("left stick"), else "–". */
export function shown(table, id, side) {
  const l = label(table, id, side);
  if (l.length > 0) return l;
  const a = actionOf(table, id);
  const note = a && a[side === 'pad' ? 'padNote' : 'keysNote'];
  return typeof note === 'string' ? text(table, note) : UNBOUND;
}

const cell = (s) => s.replace(/\|/g, '\\|').trim();

/** The Markdown block: one table, a bold row per group, the templates filled in with the default bindings. */
export function render(table) {
  const lines = [BEGIN, '', '| Keyboard and mouse | Gamepad | What it does |', '|---|---|---|'];
  const t = (template) => cell(text(table, template));
  for (const s of table.sections) {
    lines.push(`| **${cell(s.title)}** | | |`);
    for (const [keys, pad, what] of s.rows) lines.push(`| ${t(keys) || '-'} | ${t(pad) || '-'} | ${t(what)} |`);
    if (s.note) lines.push(`| | | *${t(s.note)}* |`);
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
