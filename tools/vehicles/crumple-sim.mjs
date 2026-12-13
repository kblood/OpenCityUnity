#!/usr/bin/env node
// Offline crumple (lane U5 polish 2): runs GameSystems' vehicle-damage crumple.js, the browser's own dent code, on a slice car GLB
// with the hits of a recorded wall run, and prints each dent and the crush at the rig parts' rest centres with the crush mode the
// browser gives them (visuals.js crushMode). Fed the Unity record's hits it shows what the browser would do with Unity's contacts,
// which separates "the crash landed elsewhere" from "the port crumples differently".
//
// usage: node tools/vehicles/crumple-sim.mjs --glb <car.glb> --tier HIGH|MEDIUM|LOW|MINIMAL
//          (--unity <car-drive.json> | --browser <browser-lap.json> --car <id> | --hits <hits.json>) [--crash-y <y>]
//   GAMESYSTEMS_DIR  a GameSystems checkout (extensions/vehicle-damage)          default ../GameSystems
//   THREE_MODULE     three's build/three.module.js (an OpenCity checkout has it)  default ../OpenCity/node_modules/three/...
// --crash-y moves the wall crash's contact to that model-frame height (the Vireo's bonnet turns on it; see docs/evidence/u5).
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { pathToFileURL } from 'node:url';
import { parseGlb, readAccessor } from './rig/glb.mjs';

const args = process.argv.slice(2);
const opt = name => { const i = args.indexOf(`--${name}`); return i >= 0 ? args[i + 1] : undefined; };
const glbPath = opt('glb'), tier = (opt('tier') ?? 'HIGH').toUpperCase();
if (!glbPath) { console.error('usage: crumple-sim.mjs --glb <car.glb> --tier <TIER> (--unity f | --browser f --car id | --hits f)'); process.exit(2); }
const root = resolve(import.meta.dirname, '../..');
const gs = resolve(process.env.GAMESYSTEMS_DIR ?? resolve(root, '../GameSystems'));
const threePath = process.env.THREE_MODULE ?? resolve(root, '../OpenCity/node_modules/three/build/three.module.js');
const THREE = await import(pathToFileURL(threePath));
const { createCrumple } = await import(pathToFileURL(resolve(gs, 'extensions/vehicle-damage/crumple.js')));
const { crushMode } = await import(pathToFileURL(resolve(gs, 'extensions/vehicle-damage/visuals.js')));

// The hits the renderer queues: every crumple, and the damage of a hit that carries no crash (the street prop's), as browser-lap.mjs
// and car-drive.json log them.
function hitsOf() {
  if (opt('hits')) return JSON.parse(readFileSync(opt('hits'), 'utf8'));
  const hits = [];
  if (opt('unity')) {
    for (const e of JSON.parse(readFileSync(opt('unity'), 'utf8')).crash?.log ?? []) {
      if (e.crumple) hits.push({ localPoint: e.localPoint, localNormal: e.localNormal, deltaV: e.deltaV, crash: e.crash });
      else if (e.damage > 0) hits.push({ localPoint: e.localPoint, damage: e.damage, zone: e.zone });
    }
    return hits;
  }
  const run = JSON.parse(readFileSync(opt('browser'), 'utf8')).runs.find(r => r.car === opt('car'));
  if (!run) throw new Error(`no run for ${opt('car')}`);
  for (const e of run.wall.crash.log) {
    if (e.type === 'crumple') hits.push({ localPoint: e.localPoint, localNormal: e.localNormal, deltaV: e.deltaV, crash: e.crash });
    else if (e.type === 'damaged' && e.crash == null) hits.push({ localPoint: e.localPoint, damage: e.damage, zone: e.zone });
  }
  return hits;
}

const doc = parseGlb(readFileSync(glbPath));
const { json } = doc;
const materials = (json.materials ?? []).map(m => {
  const mat = new THREE.MeshPhysicalMaterial({ name: m.name ?? '' });
  mat.transmission = m.extensions?.KHR_materials_transmission?.transmissionFactor ?? 0;
  mat.transparent = m.alphaMode === 'BLEND';
  mat.opacity = m.pbrMetallicRoughness?.baseColorFactor?.[3] ?? 1;
  return mat;
});
function build(index) {
  const n = json.nodes[index];
  let obj;
  if (n.mesh !== undefined) {
    const mesh = json.meshes[n.mesh];
    const meshes = mesh.primitives.filter(p => p.mode === undefined || p.mode === 4).map((p, i) => {
      const g = new THREE.BufferGeometry();
      g.setAttribute('position', new THREE.BufferAttribute(Float32Array.from(readAccessor(doc, p.attributes.POSITION).data), 3));
      if (p.attributes.NORMAL !== undefined) g.setAttribute('normal', new THREE.BufferAttribute(Float32Array.from(readAccessor(doc, p.attributes.NORMAL).data), 3));
      if (p.indices !== undefined) g.setIndex(new THREE.BufferAttribute(Uint32Array.from(readAccessor(doc, p.indices).data), 1));
      const m = new THREE.Mesh(g, materials[p.material] ?? new THREE.MeshStandardMaterial());
      m.name = mesh.primitives.length > 1 ? `${mesh.name ?? n.name}_${i}` : n.name;
      return m;
    });
    if (meshes.length === 1) obj = meshes[0];
    else { obj = new THREE.Group(); obj.name = n.name; meshes.forEach(m => obj.add(m)); }
  } else { obj = new THREE.Object3D(); obj.name = n.name ?? ''; }
  if (n.translation) obj.position.fromArray(n.translation);
  if (n.rotation) obj.quaternion.fromArray(n.rotation);
  if (n.scale) obj.scale.fromArray(n.scale);
  for (const c of n.children ?? []) obj.add(build(c));
  return obj;
}
const scene = new THREE.Group();
for (const i of json.scenes[json.scene ?? 0].nodes) scene.add(build(i));
scene.updateWorldMatrix(true, true);

// rig.js's slice-car parts: [node, kind, hinge axis]
const PARTS = [
  ['Hood', 'panel', [1, 0, 0]], ['Bumper_Front', 'panel', [1, 0, 0]], ['Glass_Windshield', 'glass'], ['Glass_Sunroof', 'glass'],
  ['Lamp_Head_L', 'light'], ['Lamp_Head_R', 'light'], ['Door_FR', 'panel', [0, 1, 0]], ['Door_FL', 'panel', [0, 1, 0]],
];
const centres = {};
for (const [name] of PARTS) {
  const node = scene.getObjectByName(name);
  if (node) centres[name] = new THREE.Box3().setFromObject(node).getCenter(new THREE.Vector3()).toArray();
}
const hits = hitsOf();
if (opt('crash-y') !== undefined) {
  const wall = hits.filter(h => h.deltaV !== undefined).sort((a, b) => b.deltaV - a.deltaV)[0];
  if (wall) wall.localPoint = [wall.localPoint[0], +opt('crash-y'), wall.localPoint[2]];
}
const crumple = createCrumple({ THREE, root: scene, quality: tier });
const out = { tier, glb: glbPath.split(/[\\/]/).pop(), hits, dents: [], parts: {} };
for (const hit of hits) {
  const r = crumple.hit(hit);
  out.dents.push(r ? { depth: +r.depth.toFixed(4), radius: +r.radius.toFixed(4), vertices: r.vertices, meshes: r.meshes } : null);
}
for (const [name, kind, axis] of PARTS) {
  if (!centres[name]) continue;
  const crush = crumple.crushAt(centres[name]);
  out.parts[name] = { centre: centres[name].map(v => +v.toFixed(3)), crush: +crush.toFixed(4), mode: crushMode({ kind, axis }, crush) };
}
out.stored = crumple.dents.map(d => ({ p: d.point.map(v => +v.toFixed(3)), n: d.normal.map(v => +v.toFixed(3)), depth: +d.depth.toFixed(3), radius: +d.radius.toFixed(3) }));
console.log(JSON.stringify(out));
