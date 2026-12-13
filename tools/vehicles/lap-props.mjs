// U5 polish 2: the street-prop hit of each car's browser wall run, written into the lap's wall.props for the Unity smoke's
// --prop-replay. The browser's wall run clips a knockable street prop about 2.5 s before the wall (OpenCity vehicles
// propImpact: a crumple report of crash 'prop-<n>' at a point clamped onto the body, with a level normal, and a health-damage
// report with no crash id in the same step). The Unity city's props have no physics yet, so the smoke replays that hit through
// PlayerCar.PropImpact to compare like with like: the prop's front-zone damage (1.35 x 0.04) is what takes the Vireo's and the
// Halden's front zone past the 0.26 that cracks their glass in the browser.
//   node tools/vehicles/lap-props.mjs <browser-lap.json> [--lap Assets/OpenCity/Vehicles/Resources/CarLaps/downtown.json]
// <browser-lap.json> is tools/vehicles/browser-lap.mjs's record. tools/vehicles/car-lap.mjs rewrites the lap without
// wall.props: run this again after it.
import { readFileSync, writeFileSync } from 'node:fs';
import { parseArgs } from 'node:util';

const { values, positionals } = parseArgs({ allowPositionals: true, options: {
  lap: { type: 'string', default: 'Assets/OpenCity/Vehicles/Resources/CarLaps/downtown.json' },
  source: { type: 'string' },
} });
if (positionals.length !== 1) {
  console.error('usage: node tools/vehicles/lap-props.mjs <browser-lap.json> [--lap <lap.json>] [--source <label>]');
  process.exit(2);
}
const record = JSON.parse(readFileSync(positionals[0], 'utf8'));
const lap = JSON.parse(readFileSync(values.lap, 'utf8'));
if (!lap.wall) throw new Error(`${values.lap} has no wall run`);
const round = value => Math.round(value * 1e4) / 1e4;
const props = {};
for (const run of record.runs ?? []) {
  const log = run.wall?.crash?.log ?? [];
  const crumple = log.find(e => e.type === 'crumple' && String(e.crash).startsWith('prop-'));
  if (!crumple) { console.warn(`${run.car}: no prop hit on the wall run`); continue; }
  // the prop's health damage: the damage report with no crash id in the prop's step
  const damaged = log.find(e => e.type === 'damaged' && e.crash === null && e.step === crumple.step);
  props[run.car] = {
    localPoint: crumple.localPoint.map(round), localNormal: crumple.localNormal.map(round), deltaV: round(crumple.deltaV),
    damage: round(damaged?.damage ?? 0), zone: damaged?.zone ?? null,
    source: `${values.source ?? positionals[0].replace(/\\/g, '/')} (${run.car}, step ${crumple.step}, ${crumple.crash})`,
  };
  console.log(run.car, JSON.stringify(props[run.car]));
}
lap.wall.props = props;
writeFileSync(values.lap, JSON.stringify(lap, null, 2) + '\n');
