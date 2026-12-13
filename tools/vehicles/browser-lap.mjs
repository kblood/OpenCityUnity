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
// touches any other vehicle is a failed reference (run.problems), never a time to compare against. A lap that scrapes static
// geometry (any vehicle:impact on the lap: a kerb, a post, a wall) is flagged too (run.scrapes) and the car is driven again, up to
// --retries more times (default 2): the driver decides once an animation frame, so frame timing differs from run to run and a
// re-run is often clean. Every attempt is kept in run.attempts; the run reported is the first clean one, else the last.
// The wall crash: every vehicle:crumple and vehicle:damaged event of the car (tick, crash id, delta-v, health damage, zone, model
// point and normal) is recorded in run.wall.crash, so the Unity crash bookkeeping can be compared hit by hit. The wall run clips a
// street prop on its way in (a knockable prop, about 2.6 s before the wall): its reports are counted apart
// (run.wall.crash.propHits, propDamage) and run.wall.crash.wallOnly.health is the health after the wall crash alone, since the
// Unity city's props have no physics yet.
// The lap time is in physics steps (1/120 s), as the Unity smoke counts ticks.
// The dent: before the wall run and after it (the car set back on the run's start, as the Unity smoke does) a camera fixed to the
// car (followCar) takes <car>-<tier>-dent-before/after.png with CarDriveRoute.FixedShot's framing, mirrored to the JS frame (x
// left) and pulled in to the browser's 59 degree field of view (the Unity shot uses 50); run.wall.dent is the crumple's stats
// (visualStats, which flushes the dent queue first). --hour 0 is the night reference (the browser lights the lamps itself after
// dark); --lap-shots takes lap-1..3 from the chase camera at 20, 50 and 80% of the lap distance, as the Unity smoke does.
// --suffix=-night (with the "=": a value starting with a dash) names the record browser-lap-night.json and the shots <car>-<tier>-night-*.png.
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
  hour: { type: 'string', default: '12' }, 'lap-shots': { type: 'boolean' }, suffix: { type: 'string', default: '' },
  retries: { type: 'string', default: '2' },
} }).values;
const lap = JSON.parse(readFileSync(resolve(root, options.lap), 'utf8'));
const out = resolve(root, options.out);
const dist = resolve(root, 'node_modules/.cache/u5-browser-lap-dist');
const width = Number(options.width), height = Number(options.height);
const chrome = process.env.CHROME_PATH || ['C:/Program Files/Google/Chrome/Application/chrome.exe',
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(existsSync);
// Car sizes (m: width, height, length) from the Unity car data, for the fixed dent camera when the state carries none.
const DIMS = { mote_hatch: [2.007, 1.482, 4.051], vireo_coupe: [2.064, 1.318, 4.621], halden_suv: [2.316, 1.731, 4.767] };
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
    let segment = 0, maxSpeed = 0, lastSpeed = 0, travelled = 0, last = points[0];
    window.__u5LapFraction = 0;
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
        travelled += Math.hypot(x - last[0], z - last[1]);
        last = [x, z];
        window.__u5LapFraction = travelled / routeMetres;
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

const report = { hour: Number(options.hour), lap: { source: lap.source, metres: lap.metres, start: lap.start, points: lap.points, wall: lap.wall }, tier: options.tier, runs: [] };
let server, browser, failed = false;
try {
  await mkdir(out, { recursive: true });
  if (!options['existing-dist']) await build({ root, logLevel: 'warn', build: { outDir: dist, emptyOutDir: true } });
  server = await preview({ root, build: { outDir: dist }, preview: { host: '127.0.0.1', port: Number(options.port), strictPort: true } });
  browser = await puppeteer.launch({ executablePath: chrome, headless: true, protocolTimeout: 600_000, defaultViewport: { width, height }, args: chromeArgs() });
  const retries = Math.max(0, Number(options.retries));
  for (const modelId of options.cars.split(',')) {
    const attempts = [];
    let run;
    for (let attempt = 0; attempt <= retries; attempt++) {
      run = await driveCar(modelId, attempt);
      attempts.push({ attempt, lapSeconds: run.lap?.seconds ?? null, scrapes: run.scrapes.length, problems: run.problems.length,
        health: run.wall?.health ?? null, crumples: run.wall?.crash?.crumples ?? null });
      if (!run.scrapes.length && !run.problems.length) break;
      console.log(modelId, `attempt ${attempt + 1} not clean (${run.scrapes.length} scrape(s), ${run.problems.length} problem(s))${attempt < retries ? '; driving again' : ''}`);
    }
    run.attempts = attempts;
    report.runs.push(run);
    if (run.errors.length) failed = true;
  }
} catch (e) {
  failed = true;
  report.error = e.stack ?? String(e);
  console.error(e);
} finally {
  await browser?.close();
  await new Promise(r => server ? server.httpServer.close(r) : r());
  await writeFile(resolve(out, `browser-lap${options.suffix}.json`), JSON.stringify(report, null, 2) + '\n');
}
process.exit(failed || report.runs.some(r => r.problems.length || r.scrapes.length) ? 1 : 0);

// One car: the lap, then the wall run. Returns the run record.
async function driveCar(modelId, attempt) {
    const context = await browser.createBrowserContext();
    const page = await context.newPage();
    const run = { car: modelId, attempt, errors: [], problems: [], scrapes: [] };
    page.on('pageerror', error => run.errors.push(error.stack ?? error.message));
    const url = new URL(server.resolvedUrls.local[0]);
    url.search = new URLSearchParams({ test: '1', debug: '1', world: 'real', quality: options.tier, hour: options.hour, daySeconds: '1e15', tips: 'off',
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
    const shot = async name => page.screenshot({ path: resolve(out, `${modelId}-${options.tier.toLowerCase()}${options.suffix}-${name}.png`) });
    // CarDriveRoute.FixedShot: eye (dims.x * 1.35, 1.35, dims.z / 2 + 3.1), target (0, 0.55, dims.z * 0.38) in Unity's car frame at a
    // 50 degree field of view; x mirrored to the JS frame and the eye pulled toward the target by tan(25) / tan(29.5) for the 59 degrees.
    const dims = await page.evaluate(id => { const c = window.__opencity.getState().vehicles.cars.find(c => c.id === id); return c.dimensions ?? null; }, id);
    const fixedShot = async name => {
      const [w, , l] = Array.isArray(dims) ? dims : [DIMS[modelId][0], 0, DIMS[modelId][2]];
      const at = [0, 0.55, l * 0.38], eye0 = [-w * 1.35, 1.35, l * 0.5 + 3.1], k = Math.tan(25 * Math.PI / 180) / Math.tan(29.5 * Math.PI / 180);
      const eye = eye0.map((v, i) => at[i] + (v - at[i]) * k);
      await page.evaluate((id, eye, at) => window.__opencityTest.followCar(id, eye, at), id, eye, at);
      const f0 = await page.evaluate(() => window.__opencity.getFrameCount());
      await wait(f => window.__opencity.getFrameCount() >= f + 6, 30_000, f0);
      await shot(name);
      await page.evaluate(() => window.__opencityTest.clearLookAt());
    };
    await place(sx, sz, lap.start.yaw);
    await shot('idle');
    const impacts0 = await page.evaluate(id => window.__opencity.getState().vehicles.events.filter(e => e.type === 'vehicle:impact' && e.id === id).length, id);
    const odo0 = await page.evaluate(id => window.__opencity.getState().vehicles.cars.find(c => c.id === id).core.distanceM, id);
    const lapRun = followRoute(page, lap.points, 8);
    if (options['lap-shots']) {
      for (const [i, f] of [0.2, 0.5, 0.8].entries()) {
        await page.waitForFunction(f => (window.__u5LapFraction ?? 0) >= f, { timeout: 200_000, polling: 100 }, f).catch(() => {});
        await shot(`lap-${i + 1}`);
      }
    }
    run.lap = await lapRun;
    run.lap.seconds = run.lap.ticks / 120;
    run.lap.odometerM = (await page.evaluate(id => window.__opencity.getState().vehicles.cars.find(c => c.id === id).core.distanceM, id)) - odo0;
    if (run.lap.timedOut) run.problems.push(`lap timed out on segment ${run.lap.segment}`);
    run.lap.impacts = await page.evaluate((id, n) => window.__opencity.getState().vehicles.events.filter(e => e.type === 'vehicle:impact' && e.id === id).slice(n), id, impacts0);
    for (const hit of run.lap.impacts) {
      if (hit.other?.vehicleId) run.problems.push(`lap hit vehicle ${hit.other.vehicleId} at ${hit.speed.toFixed(1)} m/s`);
      else run.scrapes.push(`lap scraped static geometry (${hit.surface ?? 'unknown'}) at (${hit.point?.[0]?.toFixed(1)}, ${hit.point?.[2]?.toFixed(1)}) at ${hit.speed.toFixed(1)} m/s`);
    }
    await shot('lap-end');
    console.log(modelId, 'lap', run.lap.seconds?.toFixed(2), 's', run.lap.timedOut ? 'TIMED OUT' : '');
    if (!options['no-wall'] && lap.wall) {
      await page.keyboard.down('KeyS'); await page.keyboard.down('Space');
      await wait(() => Math.hypot(...window.__opencity.getDriveState().car.linear) < 0.43, 10_000).catch(() => {});
      await page.keyboard.up('Space'); await page.keyboard.up('KeyS');
      const [fx, , fz] = lap.wall.from, [wx, wz] = lap.wall.wall;
      const yaw = Math.atan2(wx - fx, wz - fz), len = Math.hypot(wx - fx, wz - fz);
      await place(fx, fz, yaw);
      await fixedShot('dent-before');
      // every crumple and health-damage report of this car from here on, with the physics step it came in
      await page.evaluate(id => {
        const log = window.__u5Crash = [];
        const keep = type => detail => {
          if (detail?.id !== id) return;
          const r = value => Array.isArray(value) ? value.map(v => Math.round(v * 1e4) / 1e4) : value;
          log.push({ type, step: window.__opencity.getDriveState().steps, crash: detail.crash ?? null, deltaV: detail.deltaV ?? null,
            damage: detail.damage ?? null, speed: detail.speed ?? null, zone: detail.zone ?? null, localPoint: r(detail.localPoint ?? null),
            localNormal: r(detail.localNormal ?? null) });
        };
        window.__opencity.on('vehicle:crumple', keep('crumple'));
        window.__opencity.on('vehicle:damaged', keep('damaged'));
      }, id);
      const beyond = [wx + (wx - fx) / len * 12, wz + (wz - fz) / len * 12];
      run.wall = await followRoute(page, [beyond], lap.wall.targetMps, true);
      if (!run.wall.hit) run.problems.push('no wall impact');
      await delay(500);
      await shot('wall-hit');
      const crash = await page.evaluate(id => { const s = window.__opencity.getState(); return { events: s.vehicles.events.filter(e => e.type === 'vehicle:impact' && e.id === id).slice(-3), health: s.vehicles.cars.find(c => c.id === id).health }; }, id);
      Object.assign(run.wall, crash);
      const log = await page.evaluate(() => window.__u5Crash ?? []);
      // A street prop the run clips on its way (vehicles propImpact: crash 'prop-<n>', and a health report with no crash id in the
      // same step) is not the wall: the Unity city's props have no physics yet, so the wall crash alone is what Unity is compared
      // with. wallOnly sums the health damage of the numbered crashes; propHits counts the prop's reports.
      const propSteps = new Set(log.filter(e => String(e.crash).startsWith('prop-')).map(e => e.step));
      const isProp = e => String(e.crash).startsWith('prop-') || (e.crash === null && propSteps.has(e.step));
      const wallDamage = log.filter(e => e.type === 'damaged' && !isProp(e)).reduce((sum, e) => sum + (e.damage ?? 0), 0);
      run.wall.crash = { crumples: log.filter(e => e.type === 'crumple').length, damaged: log.filter(e => e.type === 'damaged').length,
        maxDeltaV: Math.max(0, ...log.map(e => e.deltaV ?? 0)), propHits: log.filter(isProp).length,
        propDamage: log.filter(e => e.type === 'damaged' && isProp(e)).reduce((sum, e) => sum + (e.damage ?? 0), 0),
        wallOnly: { health: 1 - wallDamage, reports: log.filter(e => !isProp(e)).length }, log };
      // as the Unity smoke: stop, set the car back on the run's start, settle, then the fixed camera
      await page.keyboard.down('KeyS'); await page.keyboard.down('Space');
      await wait(() => Math.hypot(...window.__opencity.getDriveState().car.linear) < 0.43, 10_000).catch(() => {});
      await page.keyboard.up('Space'); await page.keyboard.up('KeyS');
      await place(fx, fz, yaw);
      run.wall.dent = await page.evaluate(id => window.__opencityTest.visualStats(id) ?? null, id);
      await fixedShot('dent-after');
      console.log(modelId, 'wall', JSON.stringify({ hit: run.wall.hit, approachMps: run.wall.approachMps, health: crash.health }));
    }
    run.fps = await page.evaluate(() => window.__opencity.getState().fps ?? null);
    await context.close();
    return run;
}
