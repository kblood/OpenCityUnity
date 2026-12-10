# Third editor slot (s3), 2026-12-10

Owner decision 2026-12-10: three editor slots. `tools/unity-run.mjs` now defaults to 3 slots (machine-wide override:
`<slots root>/slots.json`, e.g. `{ "slots": 2 }`).

| Step | Result | Record |
|---|---|---|
| Seed s3 warm | `--seed-slot=3 --from=2`: s2 was unlocked and no job was queued, so both locks were taken and s2 (1.52 GB, Library warm at `35dbedb`) was mirrored with robocopy in 7.2 s | `seed-s3.json` |
| Free space on C: | 404.2 GB before, 402.6 GB after (guard: 50 GB) | `seed-s3.json` |
| First job on s3 | `u0s3proof1`, EditMode 5/5 passed, request to ready **88.3 s** (≤ 90 s). This run includes a full script recompile (67 s): the copied Bee graph pointed at s2's path, and the checkout moved from `35dbedb` to `da9867e` | `u0s3proof1.json` |
| Second job on s3 | `u0s3proof2`, EditMode 5/5 passed, request to ready **13.4 s** (same as U0's 13.6 s warm start on s2) | `u0s3proof2.json` |

The first job after any seed pays one script recompile; seed from the slot whose checkout is nearest to the work that
will run there, and expect the ≤ 90 s bound to get tight once the project has more scripts. Seeding refuses when the
target or every warm donor is held, when any job is waiting in the queue, or when the copy would leave under 50 GB.
