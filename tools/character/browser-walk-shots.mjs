// U7a reference: the browser build's player walking, as the player sees it, for the side-by-side with the Unity player-city
// smoke (PlayerRoute.City.cs walks the same route with the same keys). Real keys through the game's own input (pointer lock,
// W, Shift, S), the game's own chase camera, the HUD hidden. The route: from the sidewalk spawn nearest the downtown
// district's centre (the export anchor downtown-street), south (-z) along the sidewalk, down the kerb onto the zebra
// crossing of street u2, over it and up the far kerb, a sprint, a release until the player has really stopped, a settle,
// a 180 degree turn (S); then on the plaza (anchor plaza-centre) a few steps toward the market and a stop. Shots are taken
// where the player is (kerbs, crossing) or when it has stopped, not after a fixed delay.
//
// It runs inside an OpenCity checkout (it imports the city generator and the vite build from there), so copy it to
// <OpenCity checkout>/scripts/u7a-browser-walk.mjs and run it through the GPU lock or farm, never Chrome directly:
//   node scripts/gpu-run.mjs --lane=u7a --local -- node scripts/u7a-browser-walk.mjs --tiers high,medium,low,minimal
// Writes <out>/<tier>-<name>.png and <out>/browser-walk.json (pose, speed and fps per shot).
import { existsSync } from 'node:fs';
import { mkdir, writeFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseArgs } from 'node:util';
import { setTimeout as delay } from 'node:timers/promises';
import puppeteer from 'puppeteer-core';
import { build, preview } from 'vite';
import { chromeArgs } from './lib/chrome-args.mjs';
import { slotPort } from './lib/slot-port.mjs';
import './lib/polling-floor.mjs';
import { REAL_FRAME, generateRealCity } from '../src/game/city/real-city.js';

const root = fileURLToPath(new URL('../', import.meta.url));
const options = parseArgs({ options: {
  tiers: { type: 'string', default: 'high,medium,low,minimal' }, port: { type: 'string', default: String(slotPort(5791)) },
  out: { type: 'string', default: 'test-results/u7a-browser-walk' }, width: { type: 'string', default: '1600' }, height: { type: 'string', default: '900' },
  'existing-dist': { type: 'boolean' },
} }).values;
const tiers = options.tiers.toUpperCase().split(',');
const out = resolve(root, options.out);
const dist = resolve(root, 'node_modules/.cache/u7a-browser-walk-dist');
const width = Number(options.width), height = Number(options.height);
const chrome = process.env.CHROME_PATH || ['C:/Program Files/Google/Chrome/Application/chrome.exe',
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(existsSync);

// The same marks as PlayerRoute.City.cs (JS frame): kerbs where tile 1_1's slabs end and start again around road u2.
const KERB_NORTH = 258.43, KERB_SOUTH = 246.93, CROSSING = 252.68, STOP_SPEED = 0.05;
const PLAZA = { position: [72.97, 0.16, 90.791], yaw: 0 };
const city = generateRealCity();
const near = (id) => {
  const d = REAL_FRAME.districts.find(x => x.id === id);
  const xs = d.polygon.map(p => p[0]), zs = d.polygon.map(p => p[1]);
  const cx = (Math.min(...xs) + Math.max(...xs)) / 2, cz = (Math.min(...zs) + Math.max(...zs)) / 2;
  return city.spawns.sidewalks.reduce((a, b) => Math.hypot(a.position[0] - cx, a.position[2] - cz) < Math.hypot(b.position[0] - cx, b.position[2] - cz) ? a : b);
};
const spawn = near('downtown');
const spot = { position: spawn.position, yaw: Math.PI }; // facing south, down the sidewalk toward the crossing
const report = { spot, plaza: PLAZA, marks: { kerbNorth: KERB_NORTH, kerbSouth: KERB_SOUTH, crossing: CROSSING, stopSpeed: STOP_SPEED }, runs: [] };
// Everything but the game's canvas: the masthead, telemetry, player HUD, minimap (a canvas of its own), prompts, hint bar
// and any overlay added later.
const HIDE_HUD = 'body *:not(canvas) { visibility: hidden !important; } canvas { visibility: visible !important; } ' +
  '.minimap, .minimap * { display: none !important; }';
let server, browser, failed = false;
try {
  await mkdir(out, { recursive: true });
  if (!options['existing-dist']) await build({ root, logLevel: 'warn', build: { outDir: dist, emptyOutDir: true } });
  server = await preview({ root, build: { outDir: dist }, preview: { host: '127.0.0.1', port: Number(options.port), strictPort: true } });
  browser = await puppeteer.launch({ executablePath: chrome, headless: true, protocolTimeout: 300_000,
    defaultViewport: { width, height }, args: chromeArgs() });
  for (const tier of tiers) {
    const context = await browser.createBrowserContext();
    const page = await context.newPage();
    const run = { tier, shots: [], errors: [], problems: [] };
    page.on('pageerror', error => run.errors.push(error.stack ?? error.message));
    const url = new URL(server.resolvedUrls.local[0]);
    // ambient=off (with debug=1) stops the traffic, social=off and animals=off take out the NPCs that walk up to the player:
    // the Unity city has no traffic or crowd yet. Parked cars and some pedestrians stay. Noon, clear sky.
    url.search = new URLSearchParams({ test: '1', debug: '1', world: 'real', quality: tier, hour: '12', daySeconds: '1e15', tips: 'off',
      ambient: 'off', social: 'off', weather: 'clear', animals: 'off' });
    await page.goto(url.href, { waitUntil: 'load' });
    const wait = (fn, timeout = 90_000, ...args) => page.waitForFunction(fn, { timeout, polling: 'raf' }, ...args);
    await wait(() => window.__opencityTest && window.__opencity?.getFrameCount() > 0 && !document.getElementById('capture').disabled, 180_000);
    await page.evaluate(() => window.__opencity.waitForActivation());
    await page.evaluate(start => window.__opencity.player.teleport({ position: start.position, yaw: start.yaw }), spot);
    await delay(2500);
    await page.click('#capture');
    await wait(() => document.pointerLockElement, 10_000);
    await page.addStyleTag({ content: HIDE_HUD });
    // No mouse move after the lock: puppeteer's pointer starts at (0, 0), so a move to the centre would arrive as a look
    // delta and pitch the camera to its upper clamp. Start from the game's own neutral view instead (player.js: pitch 0.17).
    await page.evaluate(yaw => window.__opencity.player.setView(yaw, 0.17), spot.yaw);
    const start = Date.now();
    const pose = () => page.evaluate(() => window.__opencity.player.getPose());
    const snap = async name => {
      const state = await page.evaluate(() => ({ pose: window.__opencity.player.getPose(), fps: window.__opencity.getState().fps ?? null }));
      const file = `${tier.toLowerCase()}-${name}.png`;
      await page.screenshot({ path: resolve(out, file) });
      const p = state.pose?.position ?? null;
      const v = state.pose?.velocity ?? [0, 0, 0];
      run.shots.push({ name, file, t: (Date.now() - start) / 1000, position: p, speed: Math.hypot(v[0], v[2]), fps: state.fps, pose: state.pose });
      console.log(tier, name, JSON.stringify(p?.map(x => +x.toFixed(2))));
    };
    const down = async codes => { for (const c of codes) await page.keyboard.down(c); };
    const up = async codes => { for (const c of [...codes].reverse()) await page.keyboard.up(c); };
    const untilZ = async (z, what, timeout = 15_000) => {
      try { await wait(limit => window.__opencity.player.getPose().position[2] <= limit, timeout, z); }
      catch { run.problems.push(`did not ${what} within ${timeout / 1000} s (z ${(await pose()).position[2].toFixed(2)})`); }
    };
    const untilStopped = async () => {
      const t0 = Date.now();
      try {
        await wait(limit => { const v = window.__opencity.player.getPose().velocity; return Math.hypot(v[0], v[2]) < limit; }, 3000, STOP_SPEED);
        return (Date.now() - t0) / 1000;
      } catch { run.problems.push('did not stop within 3 s'); return -1; }
    };
    await delay(800);
    await snap('idle');
    await down(['KeyW']);
    await delay(2000);
    for (const k of [1, 2, 3]) { await snap(`walk-${k}`); await delay(130); }
    await untilZ(KERB_NORTH - 1.0, 'step off the kerb', 20_000);
    await snap('kerb-down');
    await untilZ(CROSSING, 'reach the middle of the crossing');
    await snap('crossing');
    await untilZ(KERB_SOUTH - 1.0, 'step up the kerb');
    await snap('kerb-up');
    await down(['ShiftLeft']);
    await delay(1800);
    for (const k of [1, 2, 3]) { await snap(`sprint-${k}`); await delay(90); }
    await up(['ShiftLeft']);
    await up(['KeyW']);
    run.secondsToStop = await untilStopped();
    await snap('stop');
    await delay(1500);
    await snap('stop-settled');
    await down(['KeyS']);
    await delay(350);
    await snap('turn-180');
    await up(['KeyS']);
    await delay(1200);
    await snap('turn-settled');
    await page.evaluate(at => window.__opencity.player.teleport({ position: at.position, yaw: at.yaw }), PLAZA);
    await page.evaluate(yaw => window.__opencity.player.setView(yaw, 0.17), PLAZA.yaw);
    await delay(1500);
    await snap('plaza-idle');
    await down(['KeyW']);
    await delay(2000);
    await snap('plaza-walk');
    await up(['KeyW']);
    run.plazaSecondsToStop = await untilStopped();
    await snap('plaza-stop');
    await delay(1200);
    await snap('plaza-settled');
    report.runs.push(run);
    if (run.errors.length || run.problems.length) failed = true;
    await context.close();
  }
} catch (error) {
  failed = true;
  console.error(error);
} finally {
  await writeFile(resolve(out, 'browser-walk.json'), JSON.stringify(report, null, 2) + '\n').catch(() => {});
  await browser?.close();
  await new Promise(done => server?.httpServer?.close(done) ?? done());
}
process.exit(failed ? 1 : 0);
