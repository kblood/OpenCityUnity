// U5e reference: the browser build's car entry and exit at the driver door, as stills from a fixed side camera at set clip times,
// for the side-by-side with the Unity car-entry smoke (Assets/OpenCity/Vehicles/Runtime/CarEntryRoute.cs, compare stills).
// Modelled on OpenCity's scripts/b1-car-entry-smoke.mjs (the entry with F: approachSeat, still car, F, seated, F) and on
// tools/vehicles/browser-lap.mjs (world=real, the car on the downtown lap's start, the HUD hidden, one page per car).
//
// Per car: the car is set down parked on the lap's start (the 'vehicle-crash' fixture clears the yard round it), the player is
// put at the driver door (approachSeat), the camera is fixed in the car's frame (JS frame: +Z forward, driver door at -X):
//   eye (side * (halfWidth + 3.6), 1.0, 1.2), target (side * 0.75, 0.85, -0.1), side = -1 (driver door),
// transformed to world once with the parked car's pose (position and quaternion), field of view 42 (vertical) in a 4:5 view
// like the Unity sequence camera (480 x 600, FOV 42). halfWidth is half the car's dimensionsM width (vehicle.json).
// F starts the entry (the game's own walk to the door, then the enter clip at 1.45x), F seated starts the exit (1.5x).
// A still is taken on the first rendered frame at or past each clip time:
//   enter t in 0.45 1.1 1.55 1.9 2.15 2.4 2.75 3.05 4.15, exit t in 0.6 1.0 1.3 1.6 1.95 2.2 2.5 3.0 3.8
// player().transfer.t is the action runner's clip time (authored seconds; it advances dt * speed). A requestAnimationFrame loop
// in the page reads it every frame and, once it passes the key, calls holdStill(true) (the pause path: no frame runs, the
// clip, the door and the physics stand still), so the still is the frame with that t. The t is read again after the shot;
// if it moved, holdStill did not freeze the transfer and the run falls back to nearest-frame stills (both t are recorded).
//
// It runs inside an OpenCity checkout, so copy it there and run it through the GPU farm or lock, never Chrome directly:
//   cp tools/vehicles/browser-entry-frames.mjs <OpenCity>/scripts/u5e-browser-entry.mjs
//   node scripts/gpu-run.mjs --lane=u5e --machine=DESKTOP-N09QOSU -- node scripts/u5e-browser-entry.mjs
// Options: --cars mote_hatch,vireo_coupe,halden_suv --tier HIGH --out test-results/u5e-browser-entry --width 960 --height 1200
//   --fov 42 --spot lap|plaza --existing-dist --no-hold --extras (adds <tier>-<car>-cmp-ready.png and -cmp-seated.png)
// Writes <out>/<TIER>-<car>-cmp-<enter|exit>-<k>.png (k = 0..8) and <out>/report.json.
import { existsSync, readFileSync } from 'node:fs';
import { mkdir, writeFile } from 'node:fs/promises';
import { spawnSync } from 'node:child_process';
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
  port: { type: 'string', default: String(slotPort(5795)) }, out: { type: 'string', default: 'test-results/u5e-browser-entry' },
  width: { type: 'string', default: '960' }, height: { type: 'string', default: '1200' }, fov: { type: 'string', default: '42' },
  spot: { type: 'string', default: 'lap' }, hour: { type: 'string', default: '12' },
  'existing-dist': { type: 'boolean' }, 'no-hold': { type: 'boolean' }, extras: { type: 'boolean' },
} }).values;
const out = resolve(root, options.out);
const dist = resolve(root, 'node_modules/.cache/u5e-browser-entry-dist');
const width = Number(options.width), height = Number(options.height), fov = Number(options.fov);
const tier = options.tier.toUpperCase();
const chrome = process.env.CHROME_PATH || ['C:/Program Files/Google/Chrome/Application/chrome.exe',
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(existsSync);
const HIDE_HUD = 'body *:not(canvas) { visibility: hidden !important; } canvas { visibility: visible !important; } .minimap, .minimap * { display: none !important; }';

// Clip times (authored seconds) of the compare stills: the same lists as CarEntryRoute's (docs: U5e spec section 7).
const ENTER_KEYS = [0.45, 1.1, 1.55, 1.9, 2.15, 2.4, 2.75, 3.05, 4.15];
const EXIT_KEYS = [0.6, 1.0, 1.3, 1.6, 1.95, 2.2, 2.5, 3.0, 3.8];
const SIDE = -1; // the driver door (door_fl) is at -X in the JS car frame
// The camera in the car's JS frame; halfWidth is added to the eye's x per car.
const cameraLocal = halfWidth => ({ eye: [SIDE * (halfWidth + 3.6), 1.0, 1.2], target: [SIDE * 0.75, 0.85, -0.1] });
// Car width (dimensionsM[0], m) from GameSystems export/vehicles/<id>.vehicle.json, for when the vendored file is missing.
const WIDTH = { mote_hatch: 2.007, vireo_coupe: 2.064, halden_suv: 2.316 };
// The downtown lap's start (OpenCityUnity Assets/OpenCity/Vehicles/Resources/CarLaps/downtown.json, world=real, OpenCity
// b557d566): where CarDriveRoute spawns the car, so the backdrop is the Unity city's.
const LAP_START = { position: [302.773, 0, 268.429], yaw: 0 };

function carWidth(modelId) {
  const file = resolve(root, `src/vendor/vehicles/${modelId}.vehicle.json`);
  try {
    const width = JSON.parse(readFileSync(file, 'utf8')).dimensionsM?.[0];
    if (Number.isFinite(width)) return { width, source: `src/vendor/vehicles/${modelId}.vehicle.json dimensionsM[0]` };
  } catch { /* fall through */ }
  return { width: WIDTH[modelId], source: 'GameSystems export/vehicles vehicle.json dimensionsM[0] (built in)' };
}

const git = args => { const r = spawnSync('git', args, { cwd: root, encoding: 'utf8', windowsHide: true }); return r.status === 0 ? r.stdout.trim() : null; };
const report = {
  schema: 'opencity-unity.browser-entry-frames.v1', tier, viewport: { width, height, deviceScaleFactor: 1 }, fov,
  opencity: { head: git(['rev-parse', 'HEAD']), farmJob: process.env.OPENCITY_FARM_JOB ?? null, machine: process.env.OPENCITY_FARM_MACHINE ?? null },
  camera: { frame: 'JS car frame: +Z forward, +Y up, ground y=0, driver door at -X; world = car position + car quaternion * local, once, before F',
    eye: '(side * (halfWidth + 3.6), 1.0, 1.2)', target: '(side * 0.75, 0.85, -0.1)', side: SIDE, fovVertical: fov },
  keys: { enter: ENTER_KEYS, exit: EXIT_KEYS, note: 'clip seconds (player().transfer.t); enter plays at 1.45x, exit at 1.5x' },
  spot: options.spot, hold: options['no-hold'] ? 'off' : 'holdStill', holdStillWorks: null, renderer: null,
  runs: [], compare: [], errors: [],
};

/** Pause (holdStill) on the first frame where the transfer `kind` plays its clip at t >= key; returns what that frame showed. */
async function waitForKey(page, kind, key, hold, timeout = 30_000) {
  return page.evaluate((kind, key, hold, timeout) => new Promise(done => {
    const test = window.__opencityTest, game = window.__opencity;
    const until = performance.now() + timeout;
    const check = () => {
      const transfer = test.player().transfer;
      if (transfer && transfer.kind === kind && transfer.phase === kind && transfer.t >= key) {
        if (hold) test.holdStill(true);
        done({ ok: true, t: transfer.t, clip: transfer.clip, phase: transfer.phase, events: transfer.events, tier: transfer.tier,
          frame: game.getFrameCount(), at: performance.now() });
        return;
      }
      if (performance.now() > until) { done({ ok: false, transfer }); return; }
      requestAnimationFrame(check);
    };
    requestAnimationFrame(check);
  }), kind, key, hold, timeout);
}

const readTransfer = page => page.evaluate(() => {
  const transfer = window.__opencityTest.player().transfer;
  return { t: transfer?.t ?? null, kind: transfer?.kind ?? null, frame: window.__opencity.getFrameCount(), at: performance.now() };
});
const doorFractions = (page, id) => page.evaluate(id => Object.fromEntries(Object.entries(window.__opencityTest.car(id).parts ?? {})
  .filter(([name]) => name.startsWith('door')).map(([name, part]) => [name, Number((part?.fraction ?? part ?? 0).toFixed(4))])), id);

let server, browser, failed = false;
try {
  if (!chrome) throw new Error('Set CHROME_PATH to Chrome or Edge');
  await mkdir(out, { recursive: true });
  if (!options['existing-dist']) await build({ root, logLevel: 'warn', build: { outDir: dist, emptyOutDir: true } });
  server = await preview({ root, build: { outDir: dist }, preview: { host: '127.0.0.1', port: Number(options.port), strictPort: true } });
  browser = await puppeteer.launch({ executablePath: chrome, headless: true, protocolTimeout: 600_000,
    defaultViewport: { width, height, deviceScaleFactor: 1 }, args: chromeArgs() });
  let hold = !options['no-hold'];
  for (const modelId of options.cars.split(',')) {
    const context = await browser.createBrowserContext();
    const page = await context.newPage();
    const run = { car: modelId, errors: [], problems: [], stills: [] };
    report.runs.push(run);
    page.on('pageerror', error => run.errors.push('pageerror ' + (error.stack ?? error.message)));
    page.on('console', message => { if (message.type() === 'error') run.errors.push('console ' + message.text()); });
    // The field of view is the player's setting (opencity.settings.fov, default 59): 42 here, as the Unity camera.
    await page.evaluateOnNewDocument(fov => {
      try {
        const key = 'opencity.settings';
        localStorage.setItem(key, JSON.stringify({ ...JSON.parse(localStorage.getItem(key) || '{}'), fov }));
      } catch { /* no storage: the default field of view */ }
    }, fov);
    const url = new URL(server.resolvedUrls.local[0]);
    url.search = new URLSearchParams({ test: '1', debug: '1', world: 'real', quality: tier, hour: options.hour, daySeconds: '1e15', tips: 'off',
      ambient: 'off', social: 'off', weather: 'clear', animals: 'off' });
    run.url = url.search;
    await page.goto(url.href, { waitUntil: 'load' });
    const wait = (fn, timeout = 30_000, ...args) => page.waitForFunction(fn, { timeout, polling: 100 }, ...args);
    await wait(() => window.__opencityTest && window.__opencity?.getFrameCount() > 0, 180_000);
    await page.evaluate(() => window.__opencity.waitForActivation());
    report.renderer ??= await page.evaluate(() => {
      const gl = document.querySelector('#game canvas')?.getContext('webgl2');
      const info = gl?.getExtension('WEBGL_debug_renderer_info');
      return info ? gl.getParameter(info.UNMASKED_RENDERER_WEBGL) : null;
    });
    if (!report.renderer || /swiftshader|llvmpipe|basic render/i.test(report.renderer)) throw new Error('software renderer: ' + report.renderer);

    // The car, parked: on the lap's start (world=real), or the b1 'vehicle' fixture's open spot by the plaza.
    let id;
    if (options.spot === 'lap') {
      const [ox, , oz] = await page.evaluate(() => window.__opencityTest.plaza());
      const [sx, , sz] = LAP_START.position, dx = sx - ox, dz = sz - oz;
      const fixture = await page.evaluate((args) => window.__opencityTest.run('vehicle-crash', args), {
        cars: [{ modelId, at: [dx, dz], yaw: LAP_START.yaw }], watch: [dx - 6, dz - 6], closeRoads: true,
        clear: [[dx - 9, dz - 9], [dx + 9, dz + 9]] });
      id = fixture.cars[0];
      run.cleared = fixture.cleared?.length ?? null;
    } else {
      ({ car: id } = await page.evaluate(modelId => window.__opencityTest.run('vehicle', { modelId, yaw: 0.6 }), modelId));
    }
    await page.evaluate(id => window.__opencityTest.approachSeat(id, 'driver'), id);
    await wait(() => window.__opencity.player.getPose().grounded);
    // as b1: a car spawned a moment ago may still settle on its springs, and F on a moving car is refused
    await wait(id => { const c = window.__opencityTest.car(id);
      return c && Math.hypot(...c.linear) <= 0.4 && Math.hypot(...c.angular) <= 0.5; }, 15_000, id);
    await delay(500);
    await page.addStyleTag({ content: HIDE_HUD });

    // The fixed camera: car frame -> world with the parked car's pose, once.
    const { width: carW, source } = carWidth(modelId);
    const local = cameraLocal(carW / 2);
    run.camera = { halfWidth: carW / 2, halfWidthSource: source, eyeLocal: local.eye, targetLocal: local.target };
    Object.assign(run.camera, await page.evaluate((id, local) => {
      const c = window.__opencityTest.car(id);
      const [qx, qy, qz, qw] = c.quaternion;
      const world = ([x, y, z]) => { // q * v * q^-1 + p
        const ix = qw * x + qy * z - qz * y, iy = qw * y + qz * x - qx * z, iz = qw * z + qx * y - qy * x, iw = -qx * x - qy * y - qz * z;
        return [ix * qw + iw * -qx + iy * -qz - iz * -qy + c.position[0], iy * qw + iw * -qy + iz * -qx - ix * -qz + c.position[1],
          iz * qw + iw * -qz + ix * -qy - iy * -qx + c.position[2]];
      };
      const eye = world(local.eye), target = world(local.target);
      // draw every frame (a still player with ambient=off lets the game go idle, and the test camera needs a frame)
      window.__opencityTest.benchmarkContinuousRender();
      window.__opencityTest.lookAt(eye, target);
      return { eyeWorld: eye, targetWorld: target, carPosition: c.position, carQuaternion: c.quaternion,
        carYaw: Math.atan2(2 * (qw * qy + qx * qz), 1 - 2 * (qy * qy + qx * qx)) };
    }, id, local));
    run.seat = await page.evaluate(id => window.__opencityTest.seat(id, 'driver'), id);
    const f0 = await page.evaluate(() => window.__opencity.getFrameCount());
    await wait(f => window.__opencity.getFrameCount() >= f + 6, 30_000, f0);
    run.camera.fovRendered = await page.evaluate(() => window.__opencity.getState().camera.fov);
    if (Math.abs(run.camera.fovRendered - fov) > 0.01) run.problems.push(`camera fov ${run.camera.fovRendered}, wanted ${fov}`);
    const name = (clip, k) => `${tier}-${modelId}-cmp-${clip}-${k}`;
    const plainShot = async file => { await page.screenshot({ path: resolve(out, file + '.png') }); run.stills.push(file + '.png'); };
    if (options.extras) await plainShot(`${tier}-${modelId}-cmp-ready`);

    const captureClip = async (clip, keys) => {
      let previous = null;
      for (const [k, key] of keys.entries()) {
        const hit = await waitForKey(page, clip, key, hold);
        if (!hit.ok) { run.problems.push(`${clip} k=${k} t=${key}: no frame (transfer ${JSON.stringify(hit.transfer)})`); return false; }
        const file = name(clip, k);
        await page.screenshot({ path: resolve(out, file + '.png') });
        const after = await readTransfer(page);
        const frozen = after.frame === hit.frame && after.t === hit.t;
        const held = hold;
        // game time runs again from here (a pause is not game time)
        let resumedAt = hit.at;
        if (hold) {
          resumedAt = await page.evaluate(() => { window.__opencityTest.holdStill(false); return performance.now(); });
          if (!frozen) {
            report.holdStillWorks = false;
            run.problems.push(`holdStill did not freeze the ${clip} clip at k=${k}: t ${hit.t} -> ${after.t}, frame ${hit.frame} -> ${after.frame}; nearest-frame stills from here`);
            hold = false;
          } else if (report.holdStillWorks === null) report.holdStillWorks = true;
        }
        // game seconds between this still and the previous one (pauses excluded): clip dt / game dt is the clip's speed
        const entry = { car: modelId, clip, k, t: key, actualT: Number(hit.t.toFixed(4)), tAfterShot: after.t === null ? null : Number(after.t.toFixed(4)),
          held: held && frozen, frame: hit.frame, framesDuringShot: after.frame - hit.frame, clipName: hit.clip, events: hit.events,
          speed: previous ? Number(((hit.t - previous.t) / ((hit.at - previous.resumedAt) / 1000)).toFixed(3)) : null,
          file: file + '.png' };
        report.compare.push(entry);
        run.stills.push(entry.file);
        previous = { t: hit.t, resumedAt };
        console.log(`${modelId} ${clip} k=${k} t=${key} actual ${entry.actualT}${entry.held ? ' (held)' : ` (after shot ${entry.tAfterShot})`}`);
      }
      return true;
    };

    // Entry: F at the door, the walk-up, the enter clip; then the seated loop.
    const pressedAt = Date.now();
    await page.keyboard.press('f');
    await wait(() => window.__opencityTest.player().transfer?.kind === 'enter', 5000);
    const entered = await captureClip('enter', ENTER_KEYS);
    await wait(id => window.__opencityTest.player().transfer?.kind === 'seated' && window.__opencityTest.player().car === id, 20_000, id);
    run.enter = { ok: entered, realSecondsToSeated: (Date.now() - pressedAt) / 1000, note: 'includes the walk-up and the held stills' };
    await delay(600);
    if (options.extras) await plainShot(`${tier}-${modelId}-cmp-seated`);

    // Exit: F seated, the exit clip, back on foot.
    await page.keyboard.press('f');
    await wait(() => window.__opencityTest.player().transfer?.kind === 'exit', 5000);
    const exited = await captureClip('exit', EXIT_KEYS);
    await wait(() => !window.__opencityTest.player().transfer && !window.__opencityTest.player().car && window.__opencity.player.getPose().grounded, 20_000);
    run.exit = { ok: exited, doorsAfter: await doorFractions(page, id) };
    if (Object.values(run.exit.doorsAfter).some(f => f >= 0.05)) run.problems.push('a door is open after the exit: ' + JSON.stringify(run.exit.doorsAfter));
    run.fps = await page.evaluate(() => window.__opencity.getState().fps ?? null);
    const stills = report.compare.filter(entry => entry.car === modelId).length;
    if (stills !== ENTER_KEYS.length + EXIT_KEYS.length) run.problems.push(`${stills} compare stills, wanted ${ENTER_KEYS.length + EXIT_KEYS.length}`);
    if (run.errors.some(error => error.startsWith('pageerror')) || run.problems.length) failed = true;
    await context.close();
  }
} catch (error) {
  failed = true;
  report.errors.push(error.stack ?? String(error));
  console.error(error);
} finally {
  await browser?.close();
  await new Promise(done => server ? server.httpServer.close(done) : done());
  await mkdir(out, { recursive: true }).catch(() => {});
  await writeFile(resolve(out, 'report.json'), JSON.stringify(report, null, 2) + '\n');
}
console.log(failed ? 'U5E BROWSER ENTRY FAIL' : 'U5E BROWSER ENTRY PASS', report.compare.length, 'stills');
process.exit(failed ? 1 : 0);
