#!/usr/bin/env node
// bake-vehicle-clips: the browser build's car entry, seated and exit clips, played per car on the exported player body and
// written as in-place glTF animations plus a sidecar of the car-frame root path, door curve, hand targets and events
// (lane U5e, docs/SLICE_PLAN.md). Node only, no GPU.
//
//   node tools/character/bake-vehicle-clips.mjs --gamesystems=<GameSystems checkout> --opencity=<OpenCity checkout>
//     [--glb=.cache/character/player-cc.glb] [--out=.cache/character/player-vehicles.glb]
//     [--meta=.cache/character/player-vehicles.raw.json] [--pose=.cache/character/player-vehicles-pose.raw.bytes]
//     [--report=<checks.json>]
//
// This is the raw bake, as the browser plays it: the body goes 8 to 14 cm into the cars. tools/character/vehicle-clearance
// moves the takes out of the car and writes the game's files (Resources/player-vehicles.json, player-vehicles-pose.bytes).
// The game plays the pose file with its own player (OpenCity.Vehicles VehiclePose), not through a Humanoid clip: Mecanim's
// Humanoid path put the seated feet up to 17 cm and the hips 5 cm from the baked pose (measured on the same takes).
// Source of truth: the code the browser runs. OpenCity's vendor.lock.json pins the GameSystems `anim-graph` (the keyed
// vehicle actions and the action runner), `vehicle` (anchors.js) and `humanoid` extensions; this tool `git archive`s
// exactly those into .cache/character/gs-veh-<pins> and imports them. The car anchors are GameSystems
// export/vehicles/<id>.anchors.json at the commit vehicles.lock.json pins. Per car and take the clip is played by the
// anim-graph action runner at the HIGH tier (motion warping onto the car's anchors, hand and foot contact IK, look-at,
// finger grips), stepped at 1/60 s of clip time with the door fraction fed back from the clip's door curve each step as
// OpenCity's car-entry.js does, and sampled every step:
//   - the pose (parent-relative canonical deltas) becomes bone rotations exactly as bake-clips.mjs does for locomotion,
//     and the pelvis offset (pose.root, character frame) goes into the Root translation track: IN PLACE, the armature
//     carries no travel and no yaw;
//   - the root (the runner's warped action-space root: x, y, z, yaw in the glTF car frame) goes to the sidecar, with the
//     door fraction the bake used, the wrist positions after IK and their contact weights, and the hips position.
// The Unity runtime parents the player to the car and places its root from the sidecar track each frame.
//
// Two deliberate differences from the browser (recorded in the sidecar `fixes`):
//   - GameSystems mirrorClip (clip.js) swaps only the marker effector names, so a `.mirrored` (+X door) clip warps and
//     solves its IK with driver-side offsets, hand orientations and poles. The bake negates x of every marker offset,
//     each rot direction and pole of the mirrored clips before playing them.
//   - plants: 'world' with an identity action frame, so a planted foot is held where the warped clip put it (the
//     browser's default action-space plant targets the unwarped authoring-car spot).
// Takes per car (clip names are OpenCity src/game/vehicles/car-actions.js ROLE_CLIPS; which clip plays at which door is
// car-entry.js enter()/exit()): plain F at the passenger door plays the passenger role's enter clip on the passenger
// anchors (vehicle_enter_passenger, mirrored), then the driver idle; an exit through the passenger door from the driver
// seat plays the driver role's exit clip on the passenger anchors (vehicle_exit, mirrored).
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { FPS, addAccessor, archive, makeBones, pinnedCommits, readGlb, writeGlb } from './bake-clips.mjs';

const here = fileURLToPath(new URL('.', import.meta.url));
const root = resolve(here, '..', '..');
const say = m => console.error(`[bake-vehicle-clips] ${m}`);

export const CARS = Object.freeze([
  { id: 'mote_hatch', short: 'mote' }, { id: 'vireo_coupe', short: 'vireo' }, { id: 'halden_suv', short: 'halden' },
  { id: 'linden_saloon', short: 'linden' }, { id: 'skarv_gt', short: 'skarv' }, { id: 'tolvan_box', short: 'tolvan' },
]);
// OpenCity src/game/vehicles/car-entry.js: ENTER_SPEED 1.45, EXIT_SPEED 1.5 (the seated idle plays at 1)
export const TAKES = Object.freeze([
  { suffix: 'enter_d', kind: 'enter', action: 'enter', source: 'vehicle_enter', seat: 'driver', speed: 1.45 },
  { suffix: 'enter_p', kind: 'enter', action: 'enterPassenger', source: 'vehicle_enter_passenger', seat: 'front-passenger', speed: 1.45 },
  { suffix: 'idle', kind: 'idle', action: 'driveIdle', source: 'vehicle_drive_idle', seat: 'driver', speed: 1.0 },
  { suffix: 'exit_d', kind: 'exit', action: 'exit', source: 'vehicle_exit', seat: 'driver', speed: 1.5 },
  { suffix: 'exit_p', kind: 'exit', action: 'exit', source: 'vehicle_exit', seat: 'front-passenger', speed: 1.5 },
]);
const FIXES = ['mirrorClip: marker offset/rot/pole x negated for .mirrored clips', 'plants: world, frame identity'];

function args(argv) {
  const a = { glb: '.cache/character/player-cc.glb', out: '.cache/character/player-vehicles.glb',
    meta: '.cache/character/player-vehicles.raw.json', pose: '.cache/character/player-vehicles-pose.raw.bytes', report: '',
    gamesystems: process.env.GAMESYSTEMS_DIR, opencity: process.env.OPENCITY_DIR };
  for (const w of argv) {
    const m = /^--([\w-]+)=(.*)$/.exec(w);
    if (!m || !(m[1] in a)) throw new Error(`unknown argument ${w}`);
    a[m[1]] = m[2];
  }
  if (!a.gamesystems || !a.opencity) throw new Error('needs --gamesystems=<GameSystems checkout> and --opencity=<OpenCity checkout>');
  return a;
}

/** The anim-graph and vehicle pins next to bake-clips' avatar and humanoid pins (OpenCity vendor.lock.json). */
export function vehiclePins(opencity) {
  const lock = JSON.parse(readFileSync(join(opencity, 'vendor.lock.json'), 'utf8'));
  const commit = name => lock.extensions?.[name]?.commit;
  const out = { ...pinnedCommits(opencity), animGraph: commit('anim-graph'), vehicle: commit('vehicle') };
  if (!out.animGraph || !out.vehicle) throw new Error('vendor.lock.json lacks the anim-graph or vehicle extension pin');
  return out;
}

const r4 = v => { const x = Math.round(v * 1e4) / 1e4; return x === 0 ? 0 : x; };
const r6 = v => { const x = Math.round(v * 1e6) / 1e6; return x === 0 ? 0 : x; };
const smooth01 = x => { x = x < 0 ? 0 : x > 1 ? 1 : x; return x * x * (3 - 2 * x); };
// action.js ramp: 0 outside (t0, t3), smoothstep up over [t0, t1], 1 over [t1, t2], smoothstep down over [t2, t3]
const ramp = (m, t) => (t <= m.t0 || t >= m.t3 ? 0 : t < m.t1 ? smooth01((t - m.t0) / Math.max(1e-6, m.t1 - m.t0))
  : t <= m.t2 ? 1 : 1 - smooth01((t - m.t2) / Math.max(1e-6, m.t3 - m.t2)));
const yawOf = q => Math.atan2(2 * (q[0] * q[2] + q[3] * q[1]), 1 - 2 * (q[0] * q[0] + q[1] * q[1]));
const wrapPi = a => { a = (a + Math.PI) % (2 * Math.PI); if (a < 0) a += 2 * Math.PI; return a - Math.PI; };
function qrot(q, v) {
  const [x, y, z, w] = q, [vx, vy, vz] = v;
  const ix = w * vx + y * vz - z * vy, iy = w * vy + z * vx - x * vz, iz = w * vz + x * vy - y * vx, iw = -x * vx - y * vy - z * vz;
  return [ix * w + iw * -x + iy * -z - iz * -y, iy * w + iw * -y + iz * -x - ix * -z, iz * w + iw * -z + ix * -y - iy * -x];
}
const dist = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1], a[2] - b[2]);

const qmul = (a, b) => [a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1], a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
  a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3], a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2]];

/**
 * What the GLB take itself puts at `node` on frame k: FK through the glTF node tree with the take's rotation and Root
 * translation keys (rest TRS elsewhere), then the sidecar root (x, y, z, yaw). The check that the armature keys and the
 * sidecar tracks describe the same body (the Unity VehicleClipTests check the same of the pose file).
 */
function glbJointAt(json, parentOf, keyed, node, k, root) {
  const chain = [];
  for (let n = node; n != null; n = parentOf[n]) chain.unshift(n);
  let P = [0, 0, 0], Q = [0, 0, 0, 1];
  for (const n of chain) {
    const nd = json.nodes[n], kr = keyed.rot.get(n), kt = keyed.pos.get(n);
    const t = kt ? kt.slice(k * 3, k * 3 + 3) : nd.translation ?? [0, 0, 0];
    const r = kr ? kr.slice(k * 4, k * 4 + 4) : nd.rotation ?? [0, 0, 0, 1];
    const p = qrot(Q, t);
    P = [P[0] + p[0], P[1] + p[1], P[2] + p[2]];
    Q = qmul(Q, r);
  }
  const y = root[3], yq = [0, Math.sin(y / 2), 0, Math.cos(y / 2)], w = qrot(yq, P);
  return [root[0] + w[0], root[1] + w[1], root[2] + w[2]];
}

/**
 * The takes as bone rotations for our own pose player (Unity OpenCity.Vehicles VehiclePose). Per keyed joint j with the
 * nearest keyed ancestor a, in the armature frame: D(t) = W(t) W(rest)^-1 (how far the bone has turned from its rest), and
 * the file holds E_j = D_a^-1 D_j mirrored to Unity's axes (x, -y, -z, w). A skeleton with the same rest pose gets its local
 * rotation back as inv(restWorld(parent)) E_j restWorld(j), whatever its bones' own axes are. Layout, little-endian:
 * 'OCVP', u16 version 1, u16 fps, u16 joints, u16 takes; per joint its bone name (u8 length, ASCII); per take its name (u8
 * length, ASCII), u32 frames, then frames x joints x 4 i16 (quaternion / 32767), frames as in the sidecar.
 */
export function poseFile(json, parentOf, jointNodes, takes) {
  const inv = q => [-q[0], -q[1], -q[2], q[3]], rest = n => json.nodes[n].rotation ?? [0, 0, 0, 1];
  const keyed = new Set(jointNodes);
  const chain = n => { const c = []; for (let k = n; k != null; k = parentOf[k]) c.unshift(k); return c; };
  const chains = new Map(jointNodes.map(n => [n, chain(n)]));
  const ancestor = new Map(jointNodes.map(n => { let k = parentOf[n]; while (k != null && !keyed.has(k)) k = parentOf[k]; return [n, k ?? null]; }));
  const world = (n, rot) => chains.get(n).reduce((q, k) => qmul(q, rot(k)), [0, 0, 0, 1]);
  const restInv = new Map(jointNodes.map(n => [n, inv(world(n, rest))]));
  const u16 = v => { const b = Buffer.alloc(2); b.writeUInt16LE(v); return b; }, u32 = v => { const b = Buffer.alloc(4); b.writeUInt32LE(v); return b; };
  const text = t => { const b = Buffer.from(t, 'ascii'); return Buffer.concat([Buffer.from([b.length]), b]); };
  const parts = [Buffer.from('OCVP', 'ascii'), u16(1), u16(FPS), u16(jointNodes.length), u16(takes.length), ...jointNodes.map(n => text(json.nodes[n].name))];
  for (const take of takes) {
    const data = Buffer.alloc(take.frames * jointNodes.length * 8);
    const last = jointNodes.map(() => null);
    for (let f = 0, at = 0; f < take.frames; f++) {
      const rot = k => { const r = take.rot.get(k); return r ? r.slice(f * 4, f * 4 + 4) : rest(k); };
      const D = new Map(jointNodes.map(n => [n, qmul(world(n, rot), restInv.get(n))]));
      jointNodes.forEach((n, i) => {
        const a = ancestor.get(n);
        let q = a == null ? D.get(n) : qmul(inv(D.get(a)), D.get(n));
        const l = Math.hypot(...q), p = last[i];
        q = q.map(v => v / l);
        if (p && p[0] * q[0] + p[1] * q[1] + p[2] * q[2] + p[3] * q[3] < 0) q = q.map(v => -v);
        last[i] = q;
        for (const v of [q[0], -q[1], -q[2], q[3]]) { data.writeInt16LE(Math.round(Math.max(-1, Math.min(1, v)) * 32767), at); at += 2; }
      });
    }
    parts.push(text(take.name), u32(take.frames), data);
  }
  return Buffer.concat(parts);
}

/** Mirrored clip with the marker x fix (new arrays: markers share offset/rot arrays with the unmirrored clip). */
export function fixMirrored(clip) {
  const negX = v => (Array.isArray(v) || ArrayBuffer.isView(v) ? [-v[0], v[1], v[2]] : v);
  const markers = clip.markers.map(m => {
    const out = { ...m };
    if (m.offset) out.offset = negX(m.offset);
    if (m.pole) out.pole = negX(m.pole);
    if (m.rot) out.rot = m.rot.map(negX);
    return out;
  });
  return { ...clip, markers };
}

/** Flat [start, end, ...] normalized windows of a foot's plant markers (full weight, [t1, t2]). */
function plantWindows(clip, effector) {
  const d = clip.duration, out = [];
  for (const m of clip.markers) {
    if (m.type !== 'plant' || m.effector !== effector) continue;
    const a = Math.max(0, m.t1) / d, b = Math.min(d, m.t2) / d;
    if (b > a) out.push(r4(a), r4(b));
  }
  return out;
}

/**
 * Play one take on the HIGH action runner; returns per-key bone rotations / Root translations for the GLB and the
 * per-frame sidecar tracks.
 */
function playTake({ AG, H, skel, h, fake, rec, joints, restRoot, clip, seat, doorMounted, take, loop }) {
  const d = clip.duration;
  const frames = loop ? Math.round(d * FPS) : Math.ceil(d * FPS - 1e-9) + 1;
  const keys = loop ? frames + 1 : frames;             // a loop also gets the closing key at t = d (its first pose)
  const runner = AG.createActionRunner(skel, { tier: 'HIGH' });
  const state = { doorFraction: 0, steer: 0 };
  const provider = seat.provider(state);
  const frame = { position: [0, 0, 0], quaternion: [0, 0, 0, 1] };
  const opts = { anchors: provider, frame, plants: 'world', blend: 0, speed: 1 };
  if (take.kind === 'enter') opts.from = { position: [seat.data.approach[0], 0, seat.data.approach[2]], yaw: seat.data.approachYaw };
  runner.start(clip, opts);
  const canon = AG.canonicalTarget();
  const q = Object.fromEntries(joints.map(j => [j, []]));
  const rootT = [];
  const T = { root: [], door: [], handL: [], handR: [], handLW: [], handRW: [], handLDoor: [], handRDoor: [], hips: [] };
  const raw = { root: [], handL: [], handR: [], hips: [], door: [], curve: [], warp: [] };   // unrounded, for the checks
  const contacts = clip.markers.filter(m => m.type === 'contact' && (m.effector === 'leftHand' || m.effector === 'rightHand'));
  const A3 = new Float32Array(3);
  const fkOut = AG.createFK();                         // FK of the final pose (after IK and the limit clamp): what the GLB keys
  let lastYaw = null;
  for (let i = 0; i < keys; i++) {
    const t = Math.min(d, i / FPS);
    state.doorFraction = runner.curve('door');      // the browser feeds the door's fraction (the curve one step back)
    runner.update(t - runner.t);
    const pose = runner.pose;
    H.applyPose(fake, AG.toCanonical(pose, canon));
    for (const j of joints) {
      const v = rec[j], prev = q[j].length ? q[j].slice(-4) : null;
      const flip = prev && prev[0] * v[0] + prev[1] * v[1] + prev[2] * v[2] + prev[3] * v[3] < 0 ? -1 : 1;
      q[j].push(v[0] * flip, v[1] * flip, v[2] * flip, v[3] * flip);
    }
    rootT.push(restRoot[0] + pose.root[0], restRoot[1] + pose.root[1], restRoot[2] + pose.root[2]);
    if (i >= frames) continue;                       // the loop's closing key is GLB-only
    const pos = runner.position, quat = runner.quaternion;
    let yaw = yawOf(quat);
    if (lastYaw !== null) yaw = lastYaw + wrapPi(yaw - lastYaw);
    lastYaw = yaw;
    AG.fk(skel, pose, fkOut.W, fkOut.P);
    const P = fkOut.P, world = j => { const k = AG.JOINT_INDEX[j] * 3, p = qrot(quat, [P[k], P[k + 1], P[k + 2]]); return [p[0] + pos[0], p[1] + pos[1], p[2] + pos[2]]; };
    const hl = world('leftHand'), hr = world('rightHand'), hips = world('hips');
    const hand = side => {
      let w = 0, door = 0;
      for (const m of contacts) {
        if (m.effector !== `${side}Hand`) continue;
        const r = ramp(m, runner.t);
        if (r <= 0 || !provider(m.anchor, A3, 0)) continue;   // an anchor the seat lacks (a passenger's wheel) is skipped, as at runtime
        if (r > w) { w = r; door = doorMounted.has(m.anchor) ? 1 : 0; }
      }
      return [w, door];
    };
    const [lw, ld] = hand('left'), [rw, rd] = hand('right');
    T.root.push(r4(pos[0]), r4(pos[1]), r4(pos[2]), r4(yaw));
    T.door.push(r4(state.doorFraction));
    T.handL.push(...hl.map(r4)); T.handR.push(...hr.map(r4));
    T.handLW.push(r4(lw)); T.handRW.push(r4(rw)); T.handLDoor.push(ld); T.handRDoor.push(rd);
    T.hips.push(...hips.map(r4));
    raw.root.push([pos[0], pos[1], pos[2], yaw]); raw.handL.push(hl); raw.handR.push(hr); raw.hips.push(hips);
    raw.door.push(state.doorFraction); raw.curve.push(runner.curve('door')); raw.warp.push(Array.from(runner.warpOffset));
  }
  let closure = null;
  if (loop) {
    // the closing key must equal the first pose; report how far the runner's own t = d sample was, then copy it exactly
    let maxAng = 0;
    for (const j of joints) {
      const a = q[j].slice(0, 4), b = q[j].slice(-4);
      const dot = Math.min(1, Math.abs(a[0] * b[0] + a[1] * b[1] + a[2] * b[2] + a[3] * b[3]));
      maxAng = Math.max(maxAng, 2 * Math.acos(dot));
      const k = q[j].length - 4, s = a[0] * b[0] + a[1] * b[1] + a[2] * b[2] + a[3] * b[3] < 0 ? -1 : 1;
      for (let c = 0; c < 4; c++) q[j][k + c] = a[c] * s;
    }
    const k = rootT.length - 3;
    const rootGap = Math.hypot(rootT[k] - rootT[0], rootT[k + 1] - rootT[1], rootT[k + 2] - rootT[2]);
    for (let c = 0; c < 3; c++) rootT[k + c] = rootT[c];
    closure = { maxJointRad: r6(maxAng), rootM: r6(rootGap) };
  }
  return { frames, keys, q, rootT, tracks: T, raw, closure, contacts };
}

export async function bake({ glbPath, gs, gsCommit, anchorsDocs, entryDocs }) {
  const H = await import(pathToFileURL(join(gs, 'extensions', 'humanoid', 'index.js')).href);
  const AG = await import(pathToFileURL(join(gs, 'extensions', 'anim-graph', 'index.js')).href);
  const { createVehicleAnchors } = await import(pathToFileURL(join(gs, 'extensions', 'vehicle', 'anchors.js')).href);
  const { json, bin } = readGlb(readFileSync(glbPath));
  const { objs, scene, mesh } = makeBones(json);
  const h = H.createHumanoid(mesh, { root: scene });
  if (h.missing.length) throw new Error(`the player skeleton lacks canonical joints: ${h.missing.join(', ')}`);
  const rig = H.measure(h);
  const skel = AG.createSkeleton(rig);
  const actions = AG.bakeVehicleActions(skel);   // the browser's lazy per-body bake (car-actions.js actions())
  const rootBone = objs.find(o => o.name === H.MPFB_ROOT_BONE);
  if (!rootBone) throw new Error(`no ${H.MPFB_ROOT_BONE} bone`);
  const restRoot = [rootBone.position.x, rootBone.position.y, rootBone.position.z];
  const joints = Object.keys(h.bones);
  const rec = {};
  const fake = { ...h, bones: Object.fromEntries(joints.map(j => [j, { quaternion: { set: (x, y, z, w) => { rec[j] = [x, y, z, w]; } } }])) };
  const parentOf = json.nodes.map(() => null);
  json.nodes.forEach((n, i) => (n.children ?? []).forEach(c => { parentOf[c] = i; }));

  json.animations = [];
  const chunks = [bin];
  const state = { length: bin.length };
  if (state.length % 4) { const p = Buffer.alloc(4 - state.length % 4); chunks.push(p); state.length += p.length; }
  const clips = [], checks = [], takesOut = [];
  for (const car of CARS) {
    const doc = anchorsDocs[car.id];
    const anchors = createVehicleAnchors(doc);
    const doorMounted = new Set(doc.doorMounted ?? ['handle', 'innerHandle']);
    for (const take of TAKES) {
      const seat = anchors.forSeat(take.seat);
      const base = actions[take.action];
      if (!base) throw new Error(`no baked vehicle action ${take.action}`);
      const mirrored = seat.side > 0;                  // car-actions.js clipFor
      const clip = mirrored ? fixMirrored(base.mirrored) : base;
      const loop = Boolean(clip.loop);
      const name = `veh_${car.short}_${take.suffix}`;
      const r = playTake({ AG, H, skel, h, fake, rec, joints, restRoot, clip, seat, doorMounted, take, loop });
      // glTF animation, as bake-clips: rotation channels on every mapped bone, the Root translation (pose.root), LINEAR 60 fps
      const times = Array.from({ length: r.keys }, (_, i) => Math.min(clip.duration, i / FPS));
      const input = addAccessor(json, chunks, state, times, 'SCALAR', true);
      const channels = [], samplers = [];
      const add = (node, path, values, type) => {
        const output = addAccessor(json, chunks, state, values, type);
        samplers.push({ input, output, interpolation: 'LINEAR' });
        channels.push({ sampler: samplers.length - 1, target: { node, path } });
      };
      for (const j of joints) add(h.bones[j].index, 'rotation', r.q[j], 'VEC4');
      add(rootBone.index, 'translation', r.rootT, 'VEC3');
      json.animations.push({ name, channels, samplers, extras: { loop, source: take.source, mirrored, car: car.id, seat: take.seat,
        tier: 'HIGH', rootMotion: { mode: 'in-place', track: 'player-vehicles.json root' } } });
      const door = take.kind === 'idle' ? null : doc.seats[take.seat];
      const doorPart = door ? door.door : '';
      const doorData = doorPart ? entryDocs[car.id].doors.find(x => x.id === doorPart) : null;
      if (doorPart && !doorData) throw new Error(`${car.id}: door ${doorPart} is not in CarEntry/${car.id}.json`);
      if (doorData && Math.abs(doorData.openAngle - door.openAngle) > 1e-9) throw new Error(`${car.id}: ${doorPart} openAngle ${door.openAngle} vs vehicle.json ${doorData.openAngle}`);
      clips.push({
        name, car: car.id, kind: take.kind, seat: take.seat, endSeat: take.kind === 'exit' ? '' : take.seat,
        doorId: doorPart, doorNode: doorData ? doorData.node : '', openAngle: door ? door.openAngle : 0,
        source: take.source, mirrored, loop, duration: r6(clip.duration), speed: take.speed, frames: r.frames,
        contactsLeft: plantWindows(clip, 'leftFoot'), contactsRight: plantWindows(clip, 'rightFoot'),
        events: clip.events.map(e => ({ name: e.name, t: r4(e.t) })),
        startRoot: r.tracks.root.slice(0, 4),
        ...r.tracks,
      });
      const chk = checkTake({ AG, skel, car, take, name, clip, seat, doc, doorMounted, r });
      // the GLB keys against the sidecar: hips and wrists over every frame
      const keyed = { rot: new Map(joints.map(j => [h.bones[j].index, r.q[j]])), pos: new Map([[rootBone.index, r.rootT]]) };
      takesOut.push({ name, frames: r.frames, rot: keyed.rot });
      const glbErr = { hips: 0, leftHand: 0, rightHand: 0 };
      for (let k = 0; k < r.frames; k++) {
        const rt = r.raw.root[k];
        for (const [j, track] of [['hips', r.raw.hips], ['leftHand', r.raw.handL], ['rightHand', r.raw.handR]]) {
          glbErr[j] = Math.max(glbErr[j], dist(glbJointAt(json, parentOf, keyed, h.bones[j].index, k, rt), track[k]));
        }
      }
      chk.glbVsSidecarMaxM = Object.fromEntries(Object.entries(glbErr).map(([k, v]) => [k, r6(v)]));
      checks.push(chk);
      say(`${name.padEnd(18)} ${take.source}${mirrored ? '.mirrored' : ''}  ${r.frames} frames (${r.keys} keys)  ${clip.duration} s`);
    }
  }
  const outBin = Buffer.concat(chunks);
  json.buffers[0].byteLength = outBin.length;
  json.asset.extras = { ...(json.asset.extras ?? {}), opencityUnity: `vehicle clips baked by tools/character/bake-vehicle-clips.mjs (GameSystems ${gsCommit.slice(0, 10)})` };
  const pose = poseFile(json, parentOf, joints.map(j => h.bones[j].index), takesOut);
  return { glb: writeGlb(json, outBin), clips, checks, rig, pose };
}

/** Self-checks of one take (metres, radians); numbers the lane report quotes. */
function checkTake({ AG, skel, car, take, name, clip, seat, doc, doorMounted, r }) {
  const c = { name, car: car.id };
  const raw = r.raw, n = raw.root.length;
  const at = t => Math.min(n - 1, Math.round(t * FPS));
  const S = doc.seats[take.seat];
  // root continuity: largest per-frame step
  let stepXZ = 0, stepY = 0, stepYaw = 0;
  for (let i = 1; i < n; i++) {
    const a = raw.root[i - 1], b = raw.root[i];
    stepXZ = Math.max(stepXZ, Math.hypot(b[0] - a[0], b[2] - a[2])); stepY = Math.max(stepY, Math.abs(b[1] - a[1])); stepYaw = Math.max(stepYaw, Math.abs(b[3] - a[3]));
  }
  c.rootStep = { xzM: r6(stepXZ), yM: r6(stepY), yawRad: r6(stepYaw) };
  if (r.closure) c.loopClosure = r.closure;
  // the mirrored clips play on the +X side: root and hips never cross to the driver side
  const xs = raw.root.map(p => p[0]), hx = raw.hips.map(p => p[0]);
  c.rootX = { min: r6(Math.min(...xs)), max: r6(Math.max(...xs)) };
  c.hipsX = { min: r6(Math.min(...hx)), max: r6(Math.max(...hx)) };
  c.sideOk = seat.side > 0 ? Math.min(...xs, ...hx) > 0 : Math.max(...xs, ...hx) < 0;
  if (take.kind === 'enter') {
    const s0 = raw.root[0];
    c.startRoot = { dxzM: r6(Math.hypot(s0[0] - S.approach[0], s0[2] - S.approach[2])), dyM: r6(s0[1]), dyawRad: r6(wrapPi(s0[3] - S.approachYaw)) };
    const k = at(3.05);
    c.hipsAtSeat305 = { t: r6(k / FPS), errM: r6(dist(raw.hips[k], S.seat)), hips: raw.hips[k].map(r6), seat: S.seat };
    // start key vs the handle align: equal for a nominal start when the marker offsets are mirrored right
    const w0 = raw.warp[0], w45 = raw.warp[at(0.45)];
    c.startVsHandleWarpXZM = r6(Math.hypot(w45[0] - w0[0], w45[2] - w0[2]));
  }
  if (take.kind === 'idle' || take.kind === 'exit') c.hipsAtSeat0 = { errM: r6(dist(raw.hips[0], S.seat)) };
  if (take.kind === 'exit') {
    const k = at(2.5), p = raw.root[k];
    c.rootAtExitPoint25 = { t: r6(k / FPS), errM: r6(Math.hypot(p[0] - S.exitPoint[0], p[1] - S.exitPoint[1], p[2] - S.exitPoint[2])) };
    const e = raw.root[n - 1];
    c.endRoot = e.map(r6);
  }
  // door: the track is the fraction the anchors read (the clip curve one step back); the curve passes the authored keys
  if (take.kind !== 'idle') {
    // the authored door keys of the spec the clip was baked from (vehicle-actions.js), at the passenger role for enter_p
    const spec = take.kind === 'enter' ? AG.vehicleEnterSpec(skel, { role: take.action === 'enterPassenger' ? 'passenger' : 'driver' })
      : AG.vehicleExitSpec(skel, { role: 'driver' });
    const keysAuth = spec.curves.door;
    let lagMax = 0, keyMax = 0;
    for (let i = 1; i < n; i++) lagMax = Math.max(lagMax, Math.abs(raw.door[i] - raw.curve[i - 1]));
    for (const [t, f] of keysAuth) keyMax = Math.max(keyMax, Math.abs(AG.sampleCurve(clip, 'door', t) - f));
    // the 60 fps track at the authored key times (one step of lag, so read at t + 1/60)
    let trackMax = 0;
    for (const [t, f] of keysAuth) { const k = Math.min(n - 1, Math.round(t * FPS) + 1); trackMax = Math.max(trackMax, Math.abs(raw.door[k] - f)); }
    c.door = { keys: keysAuth.length, curveVsKeysMax: r6(keyMax), trackVsKeysMax: r6(trackMax), trackIsCurveOneStepBackMax: r6(lagMax), max: r6(Math.max(...raw.door)) };
  }
  // hand contacts: wrist vs anchor (+ the marker offset) while the ramp is 1
  const A3 = new Float32Array(3);
  const res = {};
  for (const m of r.contacts) {
    const side = m.effector === 'leftHand' ? 'handL' : 'handR';
    for (let i = 0; i < n; i++) {
      const t = Math.min(clip.duration, i / FPS);
      if (ramp(m, t) < 0.999) continue;
      const p2 = seat.provider({ doorFraction: raw.door[i], steer: 0 });
      if (!p2(m.anchor, A3, 0)) continue;
      const tgt = [A3[0] + (m.offset?.[0] ?? 0), A3[1] + (m.offset?.[1] ?? 0), A3[2] + (m.offset?.[2] ?? 0)];
      const e = dist(raw[side][i], tgt), key = `${side}@${m.anchor}${doorMounted.has(m.anchor) ? '(door)' : ''}`;
      if (!res[key] || e > res[key].maxM) res[key] = { maxM: r6(e), t: r6(t) };
    }
  }
  c.handResiduals = res;
  return c;
}

/** JSON with numeric arrays on one line (the tracks would otherwise take a line per number). */
function stringify(value, indent = '') {
  const next = `${indent}  `;
  if (Array.isArray(value)) {
    if (value.every(v => typeof v === 'number' || typeof v === 'string' || typeof v === 'boolean')) return JSON.stringify(value);
    return `[\n${value.map(v => next + stringify(v, next)).join(',\n')}\n${indent}]`;
  }
  if (value && typeof value === 'object') {
    const entries = Object.entries(value).filter(([, v]) => v !== undefined);
    if (!entries.length) return '{}';
    return `{\n${entries.map(([k, v]) => `${next}${JSON.stringify(k)}: ${stringify(v, next)}`).join(',\n')}\n${indent}}`;
  }
  return JSON.stringify(value);
}

async function main() {
  const a = args(process.argv.slice(2));
  const opencity = resolve(a.opencity), gamesystems = resolve(a.gamesystems);
  const pins = vehiclePins(opencity);
  const vlock = JSON.parse(readFileSync(join(root, 'vehicles.lock.json'), 'utf8'));
  const gsCommit = vlock.commit;
  const cache = join(root, '.cache', 'character');
  const gs = join(cache, `gs-veh-${pins.animGraph.slice(0, 10)}-${pins.vehicle.slice(0, 10)}-${pins.humanoid.slice(0, 10)}`);
  if (!existsSync(join(gs, 'extensions', 'anim-graph', 'vehicle-actions.js')) || !existsSync(join(gs, 'extensions', 'vehicle', 'anchors.js'))
    || !existsSync(join(gs, 'extensions', 'humanoid', 'index.js'))) {
    rmSync(gs, { recursive: true, force: true });
    archive(gamesystems, pins.animGraph, 'anim-graph', gs);
    archive(gamesystems, pins.vehicle, 'vehicle', gs);
    archive(gamesystems, pins.humanoid, 'humanoid', gs);
  }
  const anchorsDocs = Object.fromEntries(CARS.map(c => [c.id, JSON.parse(execFileSync('git', ['-C', gamesystems, 'show',
    `${gsCommit}:export/vehicles/${c.id}.anchors.json`], { windowsHide: true, encoding: 'utf8', maxBuffer: 1 << 26 }))]));
  // the CarEntry data (tools/vehicles/export-entry.mjs, same GameSystems commit) names each door's GLB node
  const entryDocs = Object.fromEntries(CARS.map(c => [c.id, JSON.parse(readFileSync(join(root, 'Assets/OpenCity/Vehicles/Resources/CarEntry', `${c.id}.json`), 'utf8'))]));
  for (const c of CARS) if (entryDocs[c.id].source.commit !== gsCommit) throw new Error(`CarEntry/${c.id}.json is from ${entryDocs[c.id].source.commit}, not ${gsCommit}: run tools/vehicles/export-entry.mjs`);
  const glbPath = resolve(root, a.glb);
  const sha = buf => createHash('sha256').update(buf).digest('hex');
  const exportRecord = JSON.parse(readFileSync(join(dirname(glbPath), 'player-cc.export.json'), 'utf8'));
  const loco = JSON.parse(readFileSync(join(root, 'Assets/OpenCity/Characters/Player/player-locomotion.json'), 'utf8'));
  const glbSha = sha(readFileSync(glbPath));
  if (glbSha !== loco.sources.playerGlbSha256) throw new Error(`${a.glb} sha256 ${glbSha.slice(0, 12)} is not the body player-locomotion.json was baked from (${loco.sources.playerGlbSha256.slice(0, 12)})`);
  const { glb, clips, checks, rig, pose } = await bake({ glbPath, gs, gsCommit, anchorsDocs, entryDocs });
  const rigBlock = { legLength: r6(rig.legLength), hipHeight: r6(rig.hipHeight), height: r6(rig.height), footLength: r6(rig.footLength),
    ankleHeight: r6(rig.ankleHeight), toesHeight: r6(rig.toesHeight), hipWidth: r6(rig.hipWidth) };
  for (const [k, v] of Object.entries(loco.rig)) if (Math.abs(rigBlock[k] - v) > 1e-6) throw new Error(`rig.${k} ${rigBlock[k]} differs from player-locomotion.json ${v}`);
  const out = resolve(root, a.out);
  mkdirSync(dirname(out), { recursive: true });
  writeFileSync(out, glb);
  const posePath = resolve(root, a.pose);
  writeFileSync(posePath, pose);
  const record = {
    schema: 'opencity-unity.player-vehicles.v1',
    note: 'Written by tools/character/bake-vehicle-clips.mjs. Takes are in place (armature root: no travel, no yaw); the root '
      + 'track places the player root in the car frame. Tracks are per frame at fps (sample i at clip time i/fps; non-loop clips '
      + 'end on t = duration; loop clips have `frames` samples over one cycle and wrap, the cached GLB take also has the closing key). '
      + 'root: x, y, z, yaw (rad, JS sign; y holds the seat warp). door: the door fraction the bake read (the clip curve one step '
      + 'back, as the browser feeds it). handL/handR: wrists after HIGH IK; handLW/handRW: contact ramp; handLDoor/handRDoor: 1 '
      + 'while that contact anchor is door-mounted. hips: hips joint. contactsLeft/contactsRight: plant marker [t1, t2] windows / '
      + 'duration. endSeat: the seat the root ends in ("" for exits). doorId/doorNode/openAngle: the door the clip drives ("" for idle).',
    fps: FPS,
    frame: 'JS car frame (see CarEntry json); root yaw in radians, JS sign',
    sources: {
      gamesystems: gsCommit, animGraph: pins.animGraph, vehicle: pins.vehicle, humanoid: pins.humanoid, avatar: pins.avatar,
      body: exportRecord.glb?.sha256 ?? glbSha, characterCreator: exportRecord.characterCreator, bakedGlbSha256: sha(glb),
      tool: 'tools/character/bake-vehicle-clips.mjs', tier: 'HIGH', fixes: FIXES,
      licence: 'MIT (GameSystems vehicle-actions.js, original keyed poses; CharacterCreator dc664c07 MIT humanoid)',
    },
    rig: rigBlock,
    clips,
  };
  const metaPath = resolve(root, a.meta);
  mkdirSync(dirname(metaPath), { recursive: true });
  const text = `${stringify(record)}\n`;
  writeFileSync(metaPath, text);
  if (a.report) { mkdirSync(dirname(resolve(a.report)), { recursive: true }); writeFileSync(resolve(a.report), `${JSON.stringify(checks, null, 2)}\n`); }
  for (const c of checks) {
    const parts = [`step xz ${c.rootStep.xzM} y ${c.rootStep.yM} yaw ${c.rootStep.yawRad}`, `side ${c.sideOk ? 'ok' : 'WRONG'}`];
    if (c.startRoot) parts.push(`start d ${c.startRoot.dxzM}/${c.startRoot.dyawRad}`, `hips@3.05 ${c.hipsAtSeat305.errM}`, `start-vs-handle ${c.startVsHandleWarpXZM}`);
    if (c.hipsAtSeat0) parts.push(`hips@0 ${c.hipsAtSeat0.errM}`);
    if (c.rootAtExitPoint25) parts.push(`root@2.5 ${c.rootAtExitPoint25.errM}`);
    if (c.loopClosure) parts.push(`loop ${c.loopClosure.maxJointRad} rad ${c.loopClosure.rootM} m`);
    parts.push(`glb-vs-sidecar hips ${c.glbVsSidecarMaxM.hips} hands ${c.glbVsSidecarMaxM.leftHand}/${c.glbVsSidecarMaxM.rightHand}`);
    say(`${c.name.padEnd(18)} ${parts.join('  ')}`);
  }
  say(`wrote ${out} (${(glb.length / 1048576).toFixed(2)} MB) ${metaPath} (${(Buffer.byteLength(text) / 1048576).toFixed(2)} MB) and ${posePath} (${(pose.length / 1048576).toFixed(2)} MB)`);
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch(e => { console.error(`[bake-vehicle-clips] FAIL: ${e.stack ?? e}`); process.exit(1); });
}
