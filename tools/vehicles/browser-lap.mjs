// U5 reference: the browser build drives the slice cars round the same downtown lap and into the same wall as the Unity
// car-drive smoke (Assets/OpenCity/Vehicles/Runtime/CarDriveRoute.cs), with the same key driver (scripts/driving-smoke.mjs
// followRoute, copied below unchanged but for the impact speed it records). Real keys through the game's own input; the car is
// spawned with the test API (spawnCar, approachSeat), entered with F, set down on the lap's start (placeCar) and left to settle.
// ambient=off stops the traffic, social=off and animals=off take the NPCs out (the Unity city has none yet). The car comes from
// the test API's 'vehicle-crash' fixture, whose yard is the lap's whole box: it removes the parked and kerb-slot cars there, keeps
// the kerb empty and closes those lanes to traffic (the Unity city has no parked cars yet either; with them, the first run's laps
// all ended stuck behind a kerb car and its wall run hit a parked car, not the building). The yard is the box round the lap, the
// wall run and 12 m beyond the wall, widened by --margin metres on every side (default 12; the fixture's own margin is 4 m, and with
// that the Halden swung wide at two corners into kerb cars parked just outside the box, which contaminated its lap). A lap that
// touches any other vehicle is a failed reference (run.problems), never a time to compare against.
// The lap time is in physics steps (1/120 s), as the Unity smoke counts ticks.
//
// It runs inside an OpenCity checkout, so copy it (and the lap) there and run it through the GPU lock or farm, never Chrome
// directly:
//   cp tools/vehicles/browser-lap.mjs <OpenCity>/scripts/u5-browser-lap.mjs
//   cp Assets/OpenCity/Vehicles/Resources/CarLaps/downtown.json <OpenCity>/scripts/u5-lap.json
//   node scripts/gpu-run.mjs --lane=u5 --local -- node scripts/u5-browser-lap.mjs --cars mote_hatch,vireo_coupe,halden_suv
// Writes <out>/browser-lap.json and <out>/<car>-<tier>-<shot>.png.
import { existsSync, readFileSync } from 'node:fs';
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

const root = fileURLToPath(new URL('../', import.meta.url));
const options = parseArgs({ options: {
  cars: { type: 'string', default: 'mote_hatch,vireo_coupe,halden_suv' }, tier: { type: 'string', default: 'HIGH' },
  lap: { type: 'string', default: 'scripts/u5-lap.json' }, port: { type: 'string', default: String(slotPort(5793)) },
  out: { type: 'string', default: 'test-results/u5-browser-lap' }, width: { type: 'string', default: '1600' }, height: { type: 'string', default: '900' },
  'existing-dist': { type: 'boolean' }, 'no-wall': { type: 'boolean' }, margin: { type: 'string', default: '12' },
} }).values;
const lap = JSON.parse(readFileSync(resolve(root, options.lap), 'utf8'));
const out = resolve(root, options.out);
const dist = resolve(root, 'node_modules/.cache/u5-browser-lap-dist');
const width = Number(options.width), height = Number(options.height);
const chrome = process.env.CHROME_PATH || ['C:/Program Files/Google/Chrome/Application/chrome.exe',
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(existsSync);
const HIDE_HUD = 'body *:not(canvas) { visibility: hidden !important; } canvas { visibility: visible !important; } .minimap, .minimap * { display: none !important; }';

// scripts/driving-smoke.mjs followRoute (2026-12, OpenCity b557d566), plus the speed just before an impact.
async function followRoute(page, waypoints, limit, stopOnImpact = false) {
  return page.evaluate(async ({ waypoints, limit, stopOnImpact }) => {
    const keys = new Set();
    function set(code, down) {
      if (keys.has(code) === down) return;
      if (down) keys.add(code);
      else keys.delete(code);
      window.dispatchEvent(new KeyboardEvent(down ? 'keydown' : 'keyup', { code, bubbles: true }));
    }
    const { car, impacts, steps } = window.__opencity.getDriveState();
    const points = [[car.position[0], car.position[2]], ...waypoints];
    let segment = 0, maxSpeed = 0, lastSpeed = 0;
    const reached = [];
    const routeMetres = waypoints.reduce((sum, point, i) => sum + Math.hypot(point[0] - points[i][0], point[1] - points[i][1]), 0);
    const deadline = performance.now() + Math.max(85_000, routeMetres * 506);
    try {
      while (performance.now() < deadline) {
        await new Promise(requestAnimationFrame);
        const now = window.__opencity.getDriveState();
        const { position: [x, , z], quaternion: [qx, qy, qz, qw], speed } = now.car;
        const yaw = Math.atan2(2 * (qw * qy + qx * qz), 1 - 2 * (qx ** 2 + qy ** 2));
        maxSpeed = Math.max(maxSpeed, speed);
        if (stopOnImpact && now.impacts > impacts) return { hit: true, position: now.car.position, maxSpeed, approachMps: lastSpeed, ticks: now.steps - steps };
        lastSpeed = speed;
        const [fromX, fromZ] = points[segment];
        const [toX, toZ] = points[segment + 1];
        const dx = toX - fromX, dz = toZ - fromZ;
        const length = Math.hypot(dx, dz);
        const progress = ((x - fromX) * dx + (z - fromZ) * dz) / length;
        const passed = Math.hypot(x - toX, z - toZ) < 3.2 || progress >= length;
        if (passed) {
          reached.push([x, z]);
          segment++;
          if (segment === points.length - 1) return { reached, maxSpeed, position: now.car.position, ticks: now.steps - steps };
        }
        let ahead = (passed ? 0 : Math.max(0, progress)) + 4.2 + Math.max(0, speed) * 0.21;
        let targetX, targetZ;
        for (let look = segment; look < points.length - 1; look++) {
          const [sx, sz] = points[look], [ex, ez] = points[look + 1];
          const distance = Math.hypot(ex - sx, ez - sz);
          if (ahead <= distance || look === points.length - 2) {
            targetX = sx + (ex - sx) * Math.min(1, ahead / distance);
            targetZ = sz + (ez - sz) * Math.min(1, ahead / distance);
            break;
          }
          ahead -= distance;
        }
        const desired = Math.atan2(targetX - x, targetZ - z);
        const error = Math.atan2(Math.sin(desired - yaw), Math.cos(desired - yaw));
        set('KeyA', error > 0.065);
        set('KeyD', error < -0.065);
        const speedTarget = stopOnImpact ? limit : Math.min(limit, Math.abs(error) > 0.36 ? 5 : 8);
        set('KeyW', speed < speedTarget);
        set('KeyS', speed > speedTarget + 0.9);
      }
      const failed = window.__opencity.getDriveState();
      return { timedOut: true, segment, ticks: failed.steps - steps, position: failed.car.position };
    } finally {
      for (const code of keys) set(code, false);
    }
  }, { waypoints, limit, stopOnImpact });
}

const report = { lap: { source: lap.source, metres: lap.metres, start: lap.start, points: lap.points, wall: lap.wall }, tier: options.tier, runs: [] };
let server, browser, failed = false;
try {
  await mkdir(out, { recursive: true });
  if (!options['existing-dist']) await build({ root, logLevel: 'warn', build: { outDir: dist, emptyOutDir: true } });
  server = await preview({ root, build: { outDir: dist }, preview: { host: '127.0.0.1', port: Number(options.port), strictPort: true } });
  browser = await puppeteer.launch({ executablePath: chrome, headless: true, protocolTimeout: 600_000, defaultViewport: { width, height }, args: chromeArgs() });
  for (const modelId of options.cars.split(',')) {
    const context = await browser.createBrowserContext();
    const page = await context.newPage();
    const run = { car: modelId, errors: [], problems: [] };
    report.runs.push(run);
    page.on('pageerror', error => run.errors.push(error.stack ?? error.message));
    const url = new URL(server.resolvedUrls.local[0]);
    url.search = new URLSearchParams({ test: '1', debug: '1', world: 'real', quality: options.tier, hour: '12', daySeconds: '1e15', tips: 'off',
      ambient: 'off', social: 'off', weather: 'clear', animals: 'off' });
    await page.goto(url.href, { waitUntil: 'load' });
    const wait = (fn, timeout = 90_000, ...args) => page.waitForFunction(fn, { timeout, polling: 'raf' }, ...args);
    await wait(() => window.__opencityTest && window.__opencity?.getFrameCount() > 0, 180_000);
    await page.evaluate(() => window.__opencity.waitForActivation());
    const [sx, , sz] = lap.start.position;
    const [ox, , oz] = await page.evaluate(() => window.__opencityTest.plaza());
    const clear = [...lap.points];
    if (lap.wall) {
      const [fx, , fz] = lap.wall.from, [wx, wz] = lap.wall.wall, len = Math.hypot(wx - fx, wz - fz);
      clear.push([fx, fz], [wx + (wx - fx) / len * 12, wz + (wz - fz) / len * 12]);
    }
    // widen the fixture's box (bounding box of the points + 4 m) by `margin` metres on each side with two corner points
    const margin = Number(options.margin);
    if (margin > 0) {
      const xs = clear.map(p => p[0]), zs = clear.map(p => p[1]);
      clear.push([Math.min(...xs) - margin, Math.min(...zs) - margin], [Math.max(...xs) + margin, Math.max(...zs) + margin]);
    }
    run.clearBox = [Math.min(...clear.map(p => p[0])) - 4, Math.min(...clear.map(p => p[1])) - 4, Math.max(...clear.map(p => p[0])) + 4, Math.max(...clear.map(p => p[1])) + 4];
    const fixture = await page.evaluate((name, args) => window.__opencityTest.run(name, args), 'vehicle-crash', {
      cars: [{ modelId, at: [sx - ox, sz - oz], yaw: lap.start.yaw }], clear: clear.map(([x, z]) => [x - ox, z - oz]),
      watch: [sx - ox - 6, sz - oz - 6], closeRoads: true });
    const id = fixture.cars[0];
    run.cleared = fixture.cleared?.length ?? null;
    await page.evaluate(id => window.__opencityTest.approachSeat(id, 'driver'), id);
    await delay(300);
    await page.keyboard.press('f');
    await wait(() => window.__opencity.getDriveState().car?.occupants?.driver === 'player', 30_000);
    await wait(() => { const v = window.__opencity.getState().vehicles; return !v.transfer || v.transfer.kind === 'seated'; }, 30_000);
    await page.addStyleTag({ content: HIDE_HUD });
    const place = async (x, z, yaw) => {
      await page.evaluate((id, p, yaw) => window.__opencityTest.placeCar(id, p, yaw), id, [x, 0.1, z], yaw);
      const s0 = await page.evaluate(() => window.__opencity.getDriveState().steps);
      await wait(s => window.__opencity.getDriveState().steps >= s + 180, 30_000, s0);
    };
    const shot = async name => page.screenshot({ path: resolve(out, `${modelId}-${options.tier.toLowerCase()}-${name}.png`) });
    await place(sx, sz, lap.start.yaw);
    await shot('idle');
    const impacts0 = await page.evaluate(id => window.__opencity.getState().vehicles.events.filter(e => e.type === 'vehicle:impact' && e.id === id).length, id);
    const odo0 = await page.evaluate(id => window.__opencity.getState().vehicles.cars.find(c => c.id === id).core.distanceM, id);
    run.lap = await followRoute(page, lap.points, 8);
    run.lap.seconds = run.lap.ticks / 120;
    run.lap.odometerM = (await page.evaluate(id => window.__opencity.getState().vehicles.cars.find(c => c.id === id).core.distanceM, id)) - odo0;
    if (run.lap.timedOut) run.problems.push(`lap timed out on segment ${run.lap.segment}`);
    run.lap.impacts = await page.evaluate((id, n) => window.__opencity.getState().vehicles.events.filter(e => e.type === 'vehicle:impact' && e.id === id).slice(n), id, impacts0);
    for (const hit of run.lap.impacts) if (hit.other?.vehicleId) run.problems.push(`lap hit vehicle ${hit.other.vehicleId} at ${hit.speed.toFixed(1)} m/s`);
    await shot('lap-end');
    console.log(modelId, 'lap', run.lap.seconds?.toFixed(2), 's', run.lap.timedOut ? 'TIMED OUT' : '');
    if (!options['no-wall'] && lap.wall) {
      await page.keyboard.down('KeyS'); await page.keyboard.down('Space');
      await wait(() => Math.hypot(...window.__opencity.getDriveState().car.linear) < 0.43, 10_000).catch(() => {});
      await page.keyboard.up('Space'); await page.keyboard.up('KeyS');
      const [fx, , fz] = lap.wall.from, [wx, wz] = lap.wall.wall;
      const yaw = Math.atan2(wx - fx, wz - fz), len = Math.hypot(wx - fx, wz - fz);
      await place(fx, fz, yaw);
      const beyond = [wx + (wx - fx) / len * 12, wz + (wz - fz) / len * 12];
      run.wall = await followRoute(page, [beyond], lap.wall.targetMps, true);
      if (!run.wall.hit) run.problems.push('no wall impact');
      await delay(500);
      await shot('wall-hit');
      const crash = await page.evaluate(id => { const s = window.__opencity.getState(); return { events: s.vehicles.events.filter(e => e.type === 'vehicle:impact' && e.id === id).slice(-3), health: s.vehicles.cars.find(c => c.id === id).health }; }, id);
      Object.assign(run.wall, crash);
      console.log(modelId, 'wall', JSON.stringify({ hit: run.wall.hit, approachMps: run.wall.approachMps, health: crash.health }));
    }
    run.fps = await page.evaluate(() => window.__opencity.getState().fps ?? null);
    if (run.errors.length) failed = true;
    await context.close();
  }
} catch (e) {
  failed = true;
  report.error = e.stack ?? String(e);
  console.error(e);
} finally {
  await browser?.close();
  await new Promise(r => server ? server.httpServer.close(r) : r());
  await writeFile(resolve(out, 'browser-lap.json'), JSON.stringify(report, null, 2) + '\n');
}
process.exit(failed || report.runs.some(r => r.problems.length) ? 1 : 0);
