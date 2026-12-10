#!/usr/bin/env node
// window-watch: proves a player smoke stays off the desktop. Samples, every 100 ms, the foreground window and every
// top-level window of each running OpenCity.exe whose path contains --match (the unpacked build's folder, e.g. its sha256),
// until the players have exited (tools/window-watch.ps1 does the Win32 calls: EnumWindows, IsWindowVisible,
// GetForegroundWindow). Start it before the gpu-run job, let it run alongside:
//
//   node tools/window-watch.mjs --match=<sha256 of the build zip> --out=test-results/watch/street-high.jsonl
//        [--interval-ms=100] [--max-s=3600] [--idle-exit-s=20] [--stop-file=<path>]
//   node tools/window-watch.mjs --summarize=test-results/watch/street-high.jsonl
//
// Writes <out>.summary.json and prints it. Exit 0 when no player ever had a visible top-level window and the foreground
// window never belonged to a player; 1 otherwise; 2 bad arguments or no player seen. "foregroundUnchanged" (whole sampled time)
// and "foregroundChangesWhilePlayerRan" are reported apart: the desktop's own user (or another lane's windowed player)
// may move the focus while a smoke runs.
import { spawn } from 'node:child_process';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));

/** Summary of window-watch samples (one parsed JSON line each: { t, fg: { hwnd, pid, name, title }, players: [...] }). */
export function summarize(samples) {
  const players = new Map();
  let first = -1;
  let last = -1;
  samples.forEach((s, i) => {
    if (!s.players?.length) return;
    if (first < 0) first = i;
    last = i;
    for (const p of s.players) {
      const e = players.get(p.pid) ?? { pid: p.pid, firstT: s.t, lastT: s.t, samples: 0, maxWindows: 0, visibleSamples: 0, visible: [] };
      e.lastT = s.t;
      e.samples += 1;
      e.maxWindows = Math.max(e.maxWindows, p.windows ?? 0);
      if (p.visible?.length) {
        e.visibleSamples += 1;
        for (const v of p.visible) if (!e.visible.some(x => x.hwnd === v.hwnd)) e.visible.push(v);
      }
      players.set(p.pid, e);
    }
  });
  const pids = new Set(players.keys());
  const phase = i => (first < 0 || i < first ? 'before' : i > last ? 'after' : 'during');
  // Process names only: the summary goes into evidence, and other windows' titles are the desktop user's business.
  const fgOf = s => ({ hwnd: s.fg?.hwnd ?? 0, pid: s.fg?.pid ?? 0, name: s.fg?.name ?? '' });
  const changes = [];
  let playerForegroundSamples = 0;
  samples.forEach((s, i) => {
    if (pids.has(s.fg?.pid)) playerForegroundSamples += 1;
    if (i === 0 || s.fg?.hwnd !== samples[i - 1].fg?.hwnd) changes.push({ t: s.t, phase: phase(i), ...fgOf(s), player: pids.has(s.fg?.pid) });
  });
  const visibleSamples = [...players.values()].reduce((n, p) => n + p.visibleSamples, 0);
  const counts = { before: 0, during: 0, after: 0 };
  samples.forEach((s, i) => { counts[phase(i)] += 1; });
  return {
    samples: samples.length,
    sampledS: samples.length ? Math.round((samples.at(-1).t - samples[0].t) / 100) / 10 : 0,
    phases: counts,
    players: [...players.values()],
    foreground: {
      before: first > 0 ? fgOf(samples[first - 1]) : samples.length ? fgOf(samples[0]) : null,
      after: last >= 0 && last < samples.length - 1 ? fgOf(samples.at(-1)) : null,
      changes: changes.slice(1),
      playerForegroundSamples,
    },
    verdict: {
      playersSeen: players.size,
      visiblePlayerWindowSamples: visibleSamples,
      playerTookForeground: playerForegroundSamples > 0,
      foregroundUnchanged: changes.length <= 1,
      // Foreground switches while a player ran (other windows included): 0 means the focus never moved during the smoke.
      foregroundChangesWhilePlayerRan: changes.slice(1).filter(change => change.phase === 'during').length,
      ok: players.size > 0 && visibleSamples === 0 && playerForegroundSamples === 0,
    },
  };
}

export const readSamples = file => readFileSync(file, 'utf8').split(/\r?\n/).filter(Boolean).map(line => JSON.parse(line));

function finish(out) {
  const summary = summarize(readSamples(out));
  writeFileSync(`${out}.summary.json`, `${JSON.stringify(summary, null, 2)}\n`);
  console.log(JSON.stringify({ out, ...summary.verdict, samples: summary.samples, phases: summary.phases,
    foregroundChanges: summary.foreground.changes.length }));
  return summary.verdict.playersSeen === 0 ? 2 : summary.verdict.ok ? 0 : 1;
}

async function main(argv) {
  const opts = Object.fromEntries(argv.map(a => a.replace(/^--/, '').split(/=(.*)/s)).map(([k, v = true]) => [k, v]));
  if (opts.summarize) return finish(resolve(String(opts.summarize)));
  if (process.platform !== 'win32') { console.error('window-watch: Windows only'); return 2; }
  if (!opts.match || !opts.out || !/^[\w.-]{4,}$/.test(String(opts.match))) {
    console.error('usage: node tools/window-watch.mjs --match=<build folder or sha256> --out=<file.jsonl> [--interval-ms=100] [--max-s=3600] [--idle-exit-s=20] [--stop-file=<path>]');
    return 2;
  }
  const out = resolve(String(opts.out));
  mkdirSync(dirname(out), { recursive: true });
  const args = ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', join(here, 'window-watch.ps1'), '-Match', String(opts.match), '-Out', out,
    '-IntervalMs', String(Number(opts['interval-ms'] ?? 100)), '-MaxS', String(Number(opts['max-s'] ?? 3600)), '-IdleExitS', String(Number(opts['idle-exit-s'] ?? 20))];
  if (opts['stop-file']) args.push('-StopFile', resolve(String(opts['stop-file'])));
  const code = await new Promise(done => {
    const child = spawn('powershell.exe', args, { stdio: ['ignore', 'inherit', 'inherit'], windowsHide: true });
    child.on('error', error => { console.error(`window-watch: ${error.message}`); done(127); });
    child.on('exit', c => done(c ?? 1));
  });
  if (code !== 0) return code;
  return finish(out);
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main(process.argv.slice(2)).then(code => { process.exitCode = code; });
}
