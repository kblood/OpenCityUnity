# Merge W4: lane/u5-polish + lane/u8-fix on main (2026-12-12)

Tree: main `abfb13b` + `lane/u5-polish` (`6e7b4bf`, fast-forward) + `lane/u8-fix` (`d2a4032`, merge `3c2dc0b`, no conflicts).
Kits: GameSystems main `04f584766a010a3f5a76a7e15b8b257fe71681e8` (vehicles 0.5.5, crowd 0.3.13, missions 0.1.0, weather 0.2.0, core 0.2.0); `fetch-kits verify`, `fetch-opencity --check`, `fetch-vehicles --check` exit 0.

| Check | Result |
| --- | --- |
| node tools tests (`node --test --test-concurrency=3 tools/tests/*.test.mjs`) | 36/36 |
| EditMode (unity-run `umxkwznuka53c`) | 78/78 |
| PlayMode (unity-run `umxkwzqpf36e2`) | 76/76 |
| IL2CPP `Ci.BuildWindows` (unity-run `umxkwztic57ac`) | exit 0, `win64-3c2dc0b86d.zip` 189.5 MB |
| car-drive Mote HIGH, 5090 (farm `jmxkxcqij0d88`) | exit 0, lap done 72.0 s, contact depth 0, frame p95 2.46 ms |
| mission-city HIGH, 5090 (farm `jmxkxlcw135ac`) | exit 0, Corner Courier passed, frame p95 2.17 ms |
| mission-city MINIMAL, 5090 (farm `jmxkxofje6052`) | exit 0, Corner Courier passed, frame p95 1.07 ms |
| player-crowd HIGH, 5090 (farm `jmxkxrbl5cad4`) | exit 0, frame p95 5.47 ms |

All runs headless through OpenCity `scripts/gpu-run.mjs` (master `ddb9ede7`). Shots checked by eye: car-lap-2 / car-lap-end
(Mote on the downtown lap), hud-02 (start prompt) and hud-08 (Mission passed, $115) at HIGH and MINIMAL, crowd-downtown.
