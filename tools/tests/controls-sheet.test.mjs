// node --test tools/tests/controls-sheet.test.mjs   (no Unity)
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { BEGIN, END, README, TABLE, parseTable, render, splice } from '../controls-sheet.mjs';

test('controls-sheet: the shipped table parses and every row says what it does', () => {
  const table = parseTable(readFileSync(TABLE, 'utf8'));
  assert.ok(table.sections.length >= 8);
  for (const s of table.sections) for (const [keys, pad, what] of s.rows) {
    assert.ok(what.trim(), `${s.id}: ${keys}`);
    assert.ok(keys.trim() || pad.trim(), `${s.id}: ${what} has no key and no button`);
  }
});

test('controls-sheet: a bad table is refused', () => {
  assert.throws(() => parseTable('[]'));
  assert.throws(() => parseTable({ schema: 'x', sections: [] }));
  assert.throws(() => parseTable({ schema: 'opencity.controls.v1', sections: [{ id: 'a', title: 'A', rows: [['W', 'LS']] }] }));
});

test('controls-sheet: render escapes pipes and splice keeps the rest of README', () => {
  const block = render({ schema: 'opencity.controls.v1', sections: [{ id: 'a', title: 'A', note: 'n', rows: [['W | Up', '', 'walk']] }] });
  assert.match(block, /\| W \\\| Up \| - \| walk \|/);
  assert.match(block, /\| \| \| \*n\* \|/);
  const readme = `top\r\n${BEGIN}\r\nold\r\n${END}\r\nbottom\r\n`;
  const next = splice(readme, block);
  assert.ok(next.startsWith('top\r\n') && next.endsWith(`${END}\r\nbottom\r\n`));
  assert.ok(!next.includes('old'));
  assert.throws(() => splice('no block', block));
});

test('controls-sheet: README.md matches the table', () => {
  const readme = readFileSync(README, 'utf8');
  assert.equal(splice(readme, render(parseTable(readFileSync(TABLE, 'utf8')))), readme, 'run node tools/controls-sheet.mjs');
});
