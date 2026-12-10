import assert from 'node:assert/strict';
import test from 'node:test';
import { summarize } from '../window-watch.mjs';

const fg = (hwnd, pid, name = 'explorer') => ({ hwnd, pid, name, title: '' });
const player = (pid, visible = []) => ({ pid, windows: 2, visible });

test('window-watch: a headless player with no visible window and the focus left alone passes', () => {
  const s = summarize([
    { t: 0, fg: fg(10, 1), players: [] },
    { t: 100, fg: fg(10, 1), players: [player(500)] },
    { t: 200, fg: fg(10, 1), players: [player(500)] },
    { t: 300, fg: fg(10, 1), players: [] },
  ]);
  assert.equal(s.verdict.ok, true);
  assert.equal(s.verdict.foregroundUnchanged, true);
  assert.equal(s.verdict.foregroundChangesWhilePlayerRan, 0);
  assert.deepEqual(s.phases, { before: 1, during: 2, after: 1 });
  assert.equal(s.players[0].samples, 2);
  assert.equal(s.foreground.before.hwnd, 10);
  assert.equal(s.foreground.after.hwnd, 10);
});

test('window-watch: a visible player window or a player in the foreground fails; other focus moves are only reported', () => {
  const shown = summarize([
    { t: 0, fg: fg(10, 1), players: [] },
    { t: 100, fg: fg(77, 500, 'OpenCity'), players: [player(500, [{ hwnd: 77, class: 'UnityWndClass', title: 'OpenCity', iconic: false, rect: [0, 0, 1920, 1080] }])] },
    { t: 200, fg: fg(10, 1), players: [] },
  ]);
  assert.equal(shown.verdict.ok, false);
  assert.equal(shown.verdict.visiblePlayerWindowSamples, 1);
  assert.equal(shown.verdict.playerTookForeground, true);
  assert.equal(shown.foreground.changes[0].player, true);

  const userMoved = summarize([
    { t: 0, fg: fg(10, 1), players: [player(500)] },
    { t: 100, fg: fg(11, 2, 'chrome'), players: [player(500)] },
  ]);
  assert.equal(userMoved.verdict.ok, true);
  assert.equal(userMoved.verdict.foregroundUnchanged, false);
  assert.equal(userMoved.verdict.foregroundChangesWhilePlayerRan, 1);
  assert.equal(userMoved.foreground.changes[0].name, 'chrome');
});

test('window-watch: no player seen is not a pass', () => {
  assert.equal(summarize([{ t: 0, fg: fg(10, 1), players: [] }]).verdict.ok, false);
});
