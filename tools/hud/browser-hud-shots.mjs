// U8 reference: the browser build's HUD playing Corner Courier on the real city, for the side-by-side with the Unity HUD (the
// mission-city smoke). Real keys (J) through the game's own input, the game's own mission layer, nothing hidden. The player is put
// where the Unity route has it (teleport, as the u7a capture does), the same anchors: they come from OpenCity's own
// missionPlaces(city) (tools/mission-places.mjs), the same data as Assets/OpenCity/Missions/Resources/OpenCityMissions.
//
// It runs inside an OpenCity checkout (it imports the vite build and the city generator from there), so copy it to
// <OpenCity checkout>/scripts/u8-browser-hud.mjs and run it through the GPU lock or farm, never Chrome directly:
//   node scripts/gpu-run.mjs --lane=u8 --local -- node scripts/u8-browser-hud.mjs --tiers high,medium,low,minimap --places <mission-places.json>
// Writes <out>/<tier>-<name>.png and <out>/browser-hud.json.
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
  tiers: { type: 'string', default: 'high,medium,low,minimal' }, port: { type: 'string', default: String(slotPort(5793)) },
  out: { type: 'string', default: 'test-results/u8-browser-hud' }, width: { type: 'string', default: '1920' }, height: { type: 'string', default: '1080' },
  places: { type: 'string' }, routes: { type: 'string' }, 'existing-dist': { type: 'boolean' },
} }).values;
const tiers = options.tiers.toUpperCase().split(',');
const out = resolve(root, options.out);
const dist = resolve(root, 'node_modules/.cache/u8-browser-hud-dist');
const width = Number(options.width), height = Number(options.height);
const chrome = process.env.CHROME_PATH || ['C:/Program Files/Google/Chrome/Application/chrome.exe',
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(existsSync);
const places = JSON.parse(readFileSync(resolve(options.places), 'utf8'));
const at = name => places.anchors.find(a => a.name === name).position;
const routes = options.routes ? JSON.parse(readFileSync(resolve(options.routes), 'utf8')).routes : [];
const START = at('corner-courier/start'), DROP = at('corner-courier/1');
const drop = routes.find(r => r.from === 'corner-courier/0' && r.to === 'corner-courier/1');
// A point 40% along the route to the drop and the heading the Unity route has there (JS yaw = atan2(dx, dz)).
const along = fraction => {
  if (!drop) return { position: [START[0] + (DROP[0] - START[0]) * fraction, START[1], START[2] + (DROP[2] - START[2]) * fraction], yaw: Math.atan2(DROP[0] - START[0], DROP[2] - START[2]) };
  let want = drop.length * fraction;
  for (let i = 1; i < drop.points.length; i++) {
    const [ax, az] = drop.points[i - 1], [bx, bz] = drop.points[i], len = Math.hypot(bx - ax, bz - az);
    if (want <= len || i === drop.points.length - 1) { const t = Math.min(1, want / len); return { position: [ax + (bx - ax) * t, 0.16, az + (bz - az) * t], yaw: Math.atan2(bx - ax, bz - az) }; }
    want -= len;
  }
};
const report = { start: START, drop: DROP, runs: [] };
let server, browser, failed = false;
try {
  await mkdir(out, { recursive: true });
  if (!options['existing-dist']) await build({ root, logLevel: 'warn', build: { outDir: dist, emptyOutDir: true } });
  server = await preview({ root, build: { outDir: dist }, preview: { host: '127.0.0.1', port: Number(options.port), strictPort: true } });
  browser = await puppeteer.launch({ executablePath: chrome, headless: true, protocolTimeout: 300_000, defaultViewport: { width, height }, args: chromeArgs() });
  for (const tier of tiers) {
    const context = await browser.createBrowserContext();
    const page = await context.newPage();
    const run = { tier, shots: [], errors: [], problems: [] };
    page.on('pageerror', error => run.errors.push(error.stack ?? error.message));
    const url = new URL(server.resolvedUrls.local[0]);
    url.search = new URLSearchParams({ test: '1', debug: '1', world: 'real', quality: tier, hour: '12', daySeconds: '1e15', tips: 'off',
      ambient: 'off', social: 'off', weather: 'clear', animals: 'off' });
    await page.goto(url.href, { waitUntil: 'load' });
    const wait = (fn, timeout = 90_000, ...args) => page.waitForFunction(fn, { timeout, polling: 'raf' }, ...args);
    await wait(() => window.__opencityTest && window.__opencity?.getFrameCount() > 0, 180_000);
    await page.evaluate(() => window.__opencity.waitForActivation());
    const put = async (position, yaw) => {
      await page.evaluate(({ position, yaw }) => { window.__opencity.player.teleport({ position, yaw }); window.__opencity.player.setView(yaw, 0.17); }, { position, yaw });
      await delay(1800);
    };
    await put([START[0] - 14, START[1], START[2] + 6], Math.PI);
    await page.click('#capture').catch(() => {});
    await wait(() => document.pointerLockElement, 10_000).catch(() => console.log(tier, 'no pointer lock (headless); the HUD is shot as is'));
    const snap = async name => {
      const file = `${tier.toLowerCase()}-${name}.png`;
      await page.screenshot({ path: resolve(out, file) });
      const state = await page.evaluate(() => ({ pose: window.__opencity.player.getPose(), hud: document.querySelector('.mission-hud')?.innerText ?? '' }));
      run.shots.push({ name, file, position: state.pose?.position ?? null, hudText: state.hud });
      console.log(tier, name, JSON.stringify(state.pose?.position?.map(x => +x.toFixed(2))), JSON.stringify(state.hud));
    };
    await delay(600);
    await snap('hud-01-idle');
    await put([START[0], START[1], START[2]], Math.PI);
    await delay(700);
    await snap('hud-02-prompt');
    await page.keyboard.press('KeyJ');
    await delay(250);
    await snap('hud-03-objective-pickup');
    await delay(1200);
    await snap('hud-04-objective-drop');
    for (const [fraction, name] of [[0.25, 'hud-05-underway'], [0.5, 'hud-06-halfway'], [0.8, 'hud-07-near-drop']]) {
      const p = along(fraction);
      await put(p.position, p.yaw);
      await snap(name);
    }
    await put([DROP[0], DROP[1], DROP[2]], Math.PI);
    await delay(1500);
    await snap('hud-08-passed');
    report.runs.push(run);
    if (run.errors.length || run.problems.length) failed = true;
    await context.close();
  }
} catch (error) {
  failed = true;
  console.error(error);
} finally {
  await writeFile(resolve(out, 'browser-hud.json'), JSON.stringify(report, null, 2) + '\n').catch(() => {});
  await browser?.close();
  await new Promise(done => server?.httpServer?.close(done) ?? done());
}
process.exit(failed ? 1 : 0);
