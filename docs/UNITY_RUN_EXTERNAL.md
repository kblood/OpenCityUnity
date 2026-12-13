# Independent projects using the shared editor slots

Use the up-to-date runner from an OpenCityUnity worktree:

```powershell
node tools/unity-run.mjs --project=<absolute-project-directory> --lane=cloth -- -runTests -testPlatform EditMode
node tools/unity-run.mjs --project=<absolute-project-directory> --lane=cloth -- -executeMethod OpenCity.EditorTools.Ci.BuildWindows -- --out Builds/win64
```

The external project must contain `Assets`, `Packages/manifest.json` and
`ProjectSettings/ProjectVersion.txt`. The project's editor version selects the
editor. Run from the runner worktree so its origin/main launcher check applies;
the external project needs no copy of OpenCity's launcher or game assets.

`--project` takes an ordinary FIFO ticket from the same three-slot semaphore and
holds the selected slot's lock until the editor exits or fails. It runs in the
external project's existing directory. It does **not** check out, clean, copy
locked content, install a guard into, or write anything in `s1`, `s2` or `s3`.
Their warm imports survive. Only the shared `.locks` lease is used. A second lock
in the external project prevents two slots from running that project together.
Projects inside the slots root (native Windows paths and file identities cover
8.3, subst and directory links), linked project folders into slots, UNC paths and already-open editors
are refused. Existing external launcher locks, including stale or malformed ones,
are preserved and refused; inspect ownership before removing one.

The normal disk guard also applies to the external project's volume. The existing
method/test argument allow-list, stale-launcher refusal, private desktop,
`-batchmode -nographics` flags, timeout and own-process-tree termination remain.
The external project runs live rather than from a snapshot: use an isolated
project and do not edit it while its job runs. `--dry-run` validates and prints
the plan without taking a slot or changing either checkout.

This job's editor log, Package Manager log and test XML are written under the
external project's `test-results/unity-run/<job>` and copied into the runner
worktree at the same relative path. Its record is beside them. A successful
`--out Builds/...` player build is zipped into the runner worktree's ignored
`Builds/` directory; rendering it still requires `gpu-run --local`. No player or
rendering editor test is started by this mode outside the GPU queue.

The external path currently performs one editor attempt; unlike normal slot
mode it does not retry a Package Manager connection failure automatically. Rerun
after inspecting the retained logs. No changes were made to the normal snapshot
or warm-slot flow.

Busy external projects return exit 2 (PROJECT_BUSY), whether discovered before or after taking
a slot. Cleanup errors are reported explicitly and release the slot in a finally
block. A UnityLockfile absent before launch is removed only after this job's own
editor PID is confirmed dead. Results use native path comparison, including drive
letter casing. External results from an OpenCityUnity worktree are **not merge
evidence**: external mode runs the live directory, not the normal verified snapshot.
Timeout returns124; an interrupted run returns130. Cleanup/copy/archive failures
are explicitly recorded in `outputErrors`/`error` and preserve the editor's exit
code; inspect that record before treating a build artifact as available. Job ids
may be reused: only that job's output directory is cleared before launch.

Validation: `node --test tools/tests/unity-external.test.mjs tools/tests/unity-external-integration.test.mjs tools/tests/launcher.test.mjs tools/tests/tools.test.mjs`.
