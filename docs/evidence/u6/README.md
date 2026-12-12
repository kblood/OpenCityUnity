# U6 evidence: traffic in Unity

Build `93a56f2` (IL2CPP, Windows, RTX 5090 farm runner). JS reference: `tools/traffic/traffic-reference.mjs` -> `js-reference.json` (real-traffic-sim rules over the exported lane graph).
- `results/sim-*.json`, `results/soak-high.json`: headless `traffic-sim` route (TrafficRun on the export graph, per tier x seeds 7, 1704, 20261210, 240 s; soak 600 s, seed 1704, 35 cars).
- `results/city-*.json`: `traffic-city` route (city dressing, signal heads, cars, junction camera, 600 timed frames).
- Shots: `city-<tier>-{junction,far,later}.jpg`; `later` is taken after the signals changed. `city-high-35-*` is the 35-car run, `city-high-night-*` midnight.
Observer: the signalled junction nearest the spawn (j:152.24:252.679), same in JS and Unity.
