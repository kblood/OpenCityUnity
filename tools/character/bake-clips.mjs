#!/usr/bin/env node
// bake-clips: the browser build's procedural locomotion clips, sampled for the exported player body and written as glTF
// animations into a copy of the player GLB (lane U7a, docs/SLICE_PLAN.md). Node only, no GPU.
//
//   node tools/character/bake-clips.mjs --gamesystems=<GameSystems checkout> --opencity=<OpenCity checkout>
//     [--glb=.cache/character/player-cc.glb] [--out=.cache/character/player-anim.glb]
//     [--meta=Assets/OpenCity/Characters/Player/player-locomotion.json]
//
// Source of truth: the clip code the browser build runs. OpenCity's vendor.lock.json pins the GameSystems commits of the
// `avatar` (clips.js) and `humanoid` (applyPose, measure) extensions; this tool `git archive`s exactly those into
// .cache/character/gs-<commit> and imports them. The sampling follows CharacterCreator's own exporter (dc664c07,
// web/export/exporter.js sampleClips, MIT): rotation tracks on every mapped bone, a Root translation track with the pelvis
// bob plus the animator's ground lift (groundLift below, from web/animation/animator.js), 60 fps keys, quaternion signs
// continuous. Clips are in place: the travel is not baked, the game moves the capsule.
//
// The gaits are the browser build's speeds (src/game/player-speeds.js: walk 1.95 m/s, sprint 4.55 m/s) plus a jog at
// 3.0 m/s, each made by the clip generator itself at the speed scale that gives that ground speed for this body (cadence
// and stride come from the generator, not from playing a clip faster). walk_slow (0.5 x walk) is the low end of the
// locomotion blend, so a start or a stop never mixes the 8 s idle cycle into the step cadence.
//
// Also writes the metadata the Unity importer and the IK need (--meta, committed): per clip the duration, ground speed,
// stride, loop flag, and the foot contact windows of the clip generator (clip.contacts), plus expected foot positions
// at a few key times for the EditMode retarget check.
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = fileURLToPath(new URL('.', import.meta.url));
const root = resolve(here, '..', '..');
const say = m => console.error(`[bake-clips] ${m}`);

export const FPS = 60;
// Ground speeds (m/s). WALK and SPRINT are OpenCity src/game/player-speeds.js; JOG is the Unity client's third gait.
export const SPEEDS = Object.freeze({ walk: 1.95, jog: 3.0, sprint: 4.55 });
/** Output clips: name -> source clip, target ground speed (null: the clip's own speed scale 1), extras. */
export const CLIP_PLAN = Object.freeze([
  { name: 'idle', source: 'idle', speed: null },
  { name: 'walk_slow', source: 'walk', speed: SPEEDS.walk * 0.5 },
  { name: 'walk', source: 'walk', speed: SPEEDS.walk },
  { name: 'jog', source: 'run', speed: SPEEDS.jog },
  { name: 'sprint', source: 'run', speed: SPEEDS.sprint },
  // OpenCity player.js AIR_CLIP: the fall loop with the root height zeroed (the physics body owns the jump height).
  { name: 'fall', source: 'fall', speed: null, rootY: 0 },
]);

function args(argv) {
  const a = { glb: '.cache/character/player-cc.glb', out: '.cache/character/player-anim.glb',
    meta: 'Assets/OpenCity/Characters/Player/player-locomotion.json', gamesystems: process.env.GAMESYSTEMS_DIR, opencity: process.env.OPENCITY_DIR };
  for (const w of argv) {
    const m = /^--([\w-]+)=(.*)$/.exec(w);
    if (!m || !(m[1] in a)) throw new Error(`unknown argument ${w}`);
    a[m[1]] = m[2];
  }
  if (!a.gamesystems || !a.opencity) throw new Error('needs --gamesystems=<GameSystems checkout> and --opencity=<OpenCity checkout>');
  return a;
}

// ---- GLB ---------------------------------------------------------------------------------------------------------
export function readGlb(buf) {
  if (buf.readUInt32LE(0) !== 0x46546c67) throw new Error('not a GLB');
  const jsonLen = buf.readUInt32LE(12);
  const json = JSON.parse(buf.subarray(20, 20 + jsonLen).toString('utf8'));
  const binAt = 20 + jsonLen;
  const bin = binAt < buf.length ? buf.subarray(binAt + 8, binAt + 8 + buf.readUInt32LE(binAt)) : Buffer.alloc(0);
  return { json, bin };
}

export function writeGlb(json, bin) {
  const pad = (b, fill) => b.length % 4 ? Buffer.concat([b, Buffer.alloc(4 - b.length % 4, fill)]) : b;
  const j = pad(Buffer.from(JSON.stringify(json), 'utf8'), 0x20);
  const b = pad(bin, 0);
  const head = Buffer.alloc(12);
  head.writeUInt32LE(0x46546c67, 0); head.writeUInt32LE(2, 4); head.writeUInt32LE(12 + 8 + j.length + 8 + b.length, 8);
  const ch = (len, type) => { const c = Buffer.alloc(8); c.writeUInt32LE(len, 0); c.writeUInt32LE(type, 4); return c; };
  return Buffer.concat([head, ch(j.length, 0x4e4f534a), j, ch(b.length, 0x004e4942), b]);
}

/** Appends float data as a new bufferView + accessor; returns the accessor index. */
export function addAccessor(json, chunks, state, floats, type, minmax = false) {
  const data = Buffer.from(new Float32Array(floats).buffer);
  const offset = state.length;
  chunks.push(data);
  state.length += data.length;
  json.bufferViews.push({ buffer: 0, byteOffset: offset, byteLength: data.length });
  const size = { SCALAR: 1, VEC3: 3, VEC4: 4 }[type];
  const acc = { bufferView: json.bufferViews.length - 1, componentType: 5126, count: floats.length / size, type };
  if (minmax) {
    acc.min = []; acc.max = [];
    for (let c = 0; c < size; c++) {
      let lo = Infinity, hi = -Infinity;
      for (let i = c; i < floats.length; i += size) { lo = Math.min(lo, floats[i]); hi = Math.max(hi, floats[i]); }
      acc.min.push(lo); acc.max.push(hi);
    }
  }
  json.accessors.push(acc);
  return json.accessors.length - 1;
}

// ---- skeleton (duck-typed bones for the humanoid extension) --------------------------------------------------------
export function makeBones(json) {
  const objs = json.nodes.map((n, i) => {
    const q = n.rotation ?? [0, 0, 0, 1], t = n.translation ?? [0, 0, 0];
    const o = { index: i, name: n.name ?? `node${i}`, children: [], parent: null,
      quaternion: { x: q[0], y: q[1], z: q[2], w: q[3], set(x, y, z, w) { this.x = x; this.y = y; this.z = z; this.w = w; } },
      position: { x: t[0], y: t[1], z: t[2] } };
    if (n.scale && n.scale.some(s => Math.abs(s - 1) > 1e-4)) throw new Error(`node ${o.name} has a scale; the humanoid extension assumes none`);
    return o;
  });
  json.nodes.forEach((n, i) => (n.children ?? []).forEach(c => { objs[c].parent = objs[i]; objs[i].children.push(objs[c]); }));
  const scene = { name: 'Scene', isScene: true, children: [], parent: null };
  for (const i of json.scenes[json.scene ?? 0].nodes) { objs[i].parent = scene; scene.children.push(objs[i]); }
  const skin = json.skins[0];
  return { objs, scene, mesh: { skeleton: { bones: skin.joints.map(j => objs[j]) } } };
}

// ---- clips ----------------------------------------------------------------------------------------------------------
/** Pinned GameSystems extension sources, from OpenCity's vendor.lock.json. */
export function pinnedCommits(opencity) {
  const lock = JSON.parse(readFileSync(join(opencity, 'vendor.lock.json'), 'utf8'));
  const commit = name => lock.extensions?.[name]?.commit;
  const out = { avatar: commit('avatar'), humanoid: commit('humanoid') };
  if (!out.avatar || !out.humanoid) throw new Error('vendor.lock.json lacks the avatar or humanoid extension pin');
  return out;
}

export function archive(gamesystems, commit, ext, dir) {
  const tar = join(dir, `${ext}.tar`);
  mkdirSync(dir, { recursive: true });
  execFileSync('git', ['-C', gamesystems, 'archive', '--format=tar', '-o', tar, commit, `extensions/${ext}`], { windowsHide: true });
  execFileSync('tar', ['-xf', `${ext}.tar`], { windowsHide: true, cwd: dir }); // relative: GNU tar reads "C:" as a host
  rmSync(tar, { force: true });
}

/** CharacterCreator dc664c07 web/animation/animator.js groundLift (MIT): lift that keeps feet and toes above rest. */
export function groundLift(fkPositions, heads, pose) {
  const P = fkPositions(heads, pose);
  let lift = 0;
  for (const j of ['leftFoot', 'rightFoot', 'leftToes', 'rightToes']) if (P[j] && heads[j]) lift = Math.max(lift, heads[j][1] - P[j][1]);
  return lift;
}

/** Speed scale that gives `speed` m/s for this body (bisection; ground speed rises with the scale). */
export function speedScaleFor(clip, makeContext, rig, body, speed) {
  const at = s => Math.hypot(...(clip.timing(makeContext(rig, { speedScale: s, body })).velocity ?? [0, 0, 0]));
  let lo = 0.25, hi = 2;
  if (speed < at(lo) - 1e-9 || speed > at(hi) + 1e-9) throw new Error(`speed ${speed} m/s is outside the clip's range ${at(lo).toFixed(3)}..${at(hi).toFixed(3)}`);
  for (let i = 0; i < 60; i++) { const mid = (lo + hi) / 2; if (at(mid) < speed) lo = mid; else hi = mid; }
  return (lo + hi) / 2;
}

/** Contact windows of a loop clip as [start, end) phase pairs per foot, from clip.contacts sampled at 600 steps. */
function contactWindows(clip, ctx, T) {
  if (!clip.contacts) return { left: [[0, 1]], right: [[0, 1]], source: 'no contacts(): both feet planted' };
  const N = 600, out = { left: [], right: [] };
  for (const side of ['left', 'right']) {
    let start = null;
    const on = k => clip.contacts((k % N) * T / N, ctx)[side] ? 1 : 0;
    for (let k = 0; k <= N; k++) {
      const v = k < N ? on(k) : 0;
      if (v && start === null) start = k;
      if (!v && start !== null) { out[side].push([+(start / N).toFixed(4), +(k / N).toFixed(4)]); start = null; }
    }
    // a window that wraps the loop end joins the one at phase 0
    const w = out[side];
    if (w.length > 1 && w[0][0] === 0 && on(N - 1)) { const last = w.pop(); w[0] = [last[0] - 1, w[0][1]]; }
  }
  out.source = 'clip.contacts';
  return out;
}

/** Flat [start, end, start, end, ...] phase lists (Unity's JsonUtility reads no nested arrays). */
function contactFields(w) {
  return { contactsLeft: w.left.flat(), contactsRight: w.right.flat(), contactsSource: w.source };
}

const r6 = v => { const x = Math.round(v * 1e6) / 1e6; return x === 0 ? 0 : x; };

export async function bake({ glbPath, gs, body }) {
  const H = await import(pathToFileURL(join(gs, 'extensions', 'humanoid', 'index.js')).href);
  const { CLIPS, makeContext } = await import(pathToFileURL(join(gs, 'extensions', 'avatar', 'clips.js')).href);
  const src = readFileSync(glbPath);
  const { json, bin } = readGlb(src);
  const { objs, scene, mesh } = makeBones(json);
  const h = H.createHumanoid(mesh, { root: scene });
  if (h.missing.length) throw new Error(`the player skeleton lacks canonical joints: ${h.missing.join(', ')}`);
  const rig = H.measure(h);
  const rootBone = objs.find(o => o.name === H.MPFB_ROOT_BONE);
  if (!rootBone) throw new Error(`no ${H.MPFB_ROOT_BONE} bone`);
  const restRoot = [rootBone.position.x, rootBone.position.y, rootBone.position.z];
  const joints = Object.keys(h.bones);
  const rec = {};
  const fake = { ...h, bones: Object.fromEntries(joints.map(j => [j, { quaternion: { set: (x, y, z, w) => { rec[j] = [x, y, z, w]; } } }])) };

  json.animations = [];
  const chunks = [bin];
  const state = { length: bin.length };
  // keep the BIN 4-byte aligned before appending
  if (state.length % 4) { const p = Buffer.alloc(4 - state.length % 4); chunks.push(p); state.length += p.length; }
  const meta = [];
  for (const plan of CLIP_PLAN) {
    const clip = CLIPS[plan.source];
    if (!clip) throw new Error(`no clip ${plan.source}`);
    const speedScale = plan.speed == null ? 1 : speedScaleFor(clip, makeContext, rig, body, plan.speed);
    const ctx = makeContext(rig, { speedScale, body });
    const tm = clip.timing(ctx), T = tm.duration;
    // n whole frames per cycle: phase i/n is keyed at frame i, so the FBX bake (integer frames) keeps every key and the
    // loop closes exactly. The cycle is retimed to n/FPS (at most half a frame); speed is restated for that duration.
    const n = Math.max(2, Math.round(T * FPS)), Tk = n / FPS;
    const times = Array.from({ length: n + 1 }, (_, i) => i / FPS);
    const q = Object.fromEntries(joints.map(j => [j, []]));
    const rootT = [];
    const feet = [];
    for (let i = 0; i <= n; i++) {
      const pose = clip.sample(i * T / n, ctx);
      if (plan.rootY === 0 && pose.root) pose.root = [pose.root[0], 0, pose.root[2]];
      const lift = groundLift(H.fkPositions, rig.heads, pose);
      H.applyPose(fake, pose);
      for (const j of joints) {
        const v = rec[j], prev = q[j].length ? q[j].slice(-4) : null;
        const flip = prev && prev[0] * v[0] + prev[1] * v[1] + prev[2] * v[2] + prev[3] * v[3] < 0 ? -1 : 1;
        q[j].push(v[0] * flip, v[1] * flip, v[2] * flip, v[3] * flip);
      }
      const r = pose.root ?? [0, 0, 0];
      rootT.push(restRoot[0] + r[0], restRoot[1] + r[1] + Math.max(0, lift), restRoot[2] + r[2]);
      if (i % Math.max(1, Math.round(n / 8)) === 0 && feet.length < 8) {
        const P = H.fkPositions(rig.heads, pose);
        feet.push({ t: r6(i / FPS), phase: r6(i / n), lift: r6(Math.max(0, lift)),
          leftFoot: P.leftFoot.map(r6), rightFoot: P.rightFoot.map(r6), leftToes: P.leftToes.map(r6), rightToes: P.rightToes.map(r6) });
      }
    }
    const input = addAccessor(json, chunks, state, times, 'SCALAR', true);
    const channels = [], samplers = [];
    const add = (node, path, values, type) => {
      const output = addAccessor(json, chunks, state, values, type);
      samplers.push({ input, output, interpolation: 'LINEAR' });
      channels.push({ sampler: samplers.length - 1, target: { node, path } });
    };
    for (const j of joints) add(h.bones[j].index, 'rotation', q[j], 'VEC4');
    add(rootBone.index, 'translation', rootT, 'VEC3');
    const v = tm.velocity ?? [0, 0, tm.speed ?? 0], speed = Math.hypot(...v) * T / Tk;
    json.animations.push({ name: plan.name, channels, samplers,
      extras: { loop: clip.loop !== false, source: plan.source, speedScale: r6(speedScale), rootMotion: { mode: 'in-place', speed: r6(speed) } } });
    meta.push({ name: plan.name, source: plan.source, loop: clip.loop !== false, speedScale: r6(speedScale), duration: r6(Tk), sourceDuration: r6(T),
      frames: n, speed: r6(speed), stride: r6(tm.stride ?? 0), ...contactFields(contactWindows(clip, ctx, T)), feet });
  }
  const outBin = Buffer.concat(chunks);
  json.buffers[0].byteLength = outBin.length;
  json.asset.extras = { ...(json.asset.extras ?? {}), opencityUnity: 'clips baked by tools/character/bake-clips.mjs' };
  return { glb: writeGlb(json, outBin), meta, rig: { legLength: r6(rig.legLength), hipHeight: r6(rig.hipHeight), height: r6(rig.height),
    footLength: r6(rig.footLength), ankleHeight: r6(rig.ankleHeight), toesHeight: r6(rig.toesHeight), hipWidth: r6(rig.hipWidth) } };
}

async function main() {
  const a = args(process.argv.slice(2));
  const pins = pinnedCommits(resolve(a.opencity));
  const cache = join(root, '.cache', 'character');
  const gs = join(cache, `gs-${pins.avatar.slice(0, 10)}-${pins.humanoid.slice(0, 10)}`);
  if (!existsSync(join(gs, 'extensions', 'avatar', 'clips.js'))) {
    rmSync(gs, { recursive: true, force: true });
    archive(resolve(a.gamesystems), pins.avatar, 'avatar', gs);
    archive(resolve(a.gamesystems), pins.humanoid, 'humanoid', gs);
  }
  const glbPath = resolve(root, a.glb);
  const exportRecord = JSON.parse(readFileSync(join(dirname(glbPath), 'player-cc.export.json'), 'utf8'));
  const body = exportRecord.settings.values;
  const { glb, meta, rig } = await bake({ glbPath, gs, body });
  const out = resolve(root, a.out);
  writeFileSync(out, glb);
  const sha = buf => createHash('sha256').update(buf).digest('hex');
  const record = {
    schema: 'opencity-unity.player-locomotion.v1',
    note: 'Written by tools/character/bake-clips.mjs. Clips are in place; speed is the ground speed (m/s) the clip was made for. contactsLeft/contactsRight: foot stance windows as flat [start, end, ...] phases of the loop (start < 0 wraps). feet: expected joint positions (character frame: +x left, +y up, +z forward, metres) at clip times, for the retarget check.',
    sources: { opencityVendorLock: { avatar: pins.avatar, humanoid: pins.humanoid }, characterCreator: exportRecord.characterCreator,
      playerGlbSha256: exportRecord.glb.sha256, bakedGlbSha256: sha(glb) },
    fps: FPS, speeds: SPEEDS, body, rig, clips: meta,
  };
  const metaPath = resolve(root, a.meta);
  mkdirSync(dirname(metaPath), { recursive: true });
  writeFileSync(metaPath, `${JSON.stringify(record, null, 2)}\n`);
  for (const c of meta) say(`${c.name.padEnd(10)} ${c.source.padEnd(5)} scale ${c.speedScale.toFixed(4)}  T ${c.duration.toFixed(3)} s  ${c.speed.toFixed(3)} m/s  stride ${c.stride.toFixed(3)} m  contacts L ${JSON.stringify(c.contactsLeft)} R ${JSON.stringify(c.contactsRight)}`);
  say(`wrote ${out} (${(glb.length / 1048576).toFixed(2)} MB) and ${metaPath}`);
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch(e => { console.error(`[bake-clips] FAIL: ${e.stack ?? e}`); process.exit(1); });
}
