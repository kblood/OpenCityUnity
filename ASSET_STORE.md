# Unity Asset Store content

This repository is public. Unity Asset Store packages the owner has bought are imported on the owner's machine only and
must never reach the repository, a GitHub Release asset, a GPU-farm artifact or any public build.

## Why

The Standard Unity Asset Store EULA lets the licence holder use an asset inside a shipped game, but not redistribute the
asset's source files. A public repository is redistribution, so it can never contain them. Each package can also carry
its own terms; record them locally before using a package in a sold build.

## Where it goes

- Import or move every Asset Store package to `Assets/AssetStore/<Publisher>/<Package>/`. The whole folder and
  `Assets/AssetStore.meta` are gitignored, `.meta` files included.
- A package that insists on its own top-level folder (some do, and break when moved) is listed instead in the local,
  untracked `asset-store.local.json`:

  ```json
  { "paths": ["Assets/SomePublisher/", "Assets/Plugins/SomeTool/"] }
  ```

  and those folders go into `.git/info/exclude` of the clone, so they never show up as untracked files.
- Agents cannot download Asset Store content and never add it.
- `tools/unity-run.mjs` keeps `Assets/AssetStore/` out of the slot `git clean`, so the editor slots keep a local copy
  between jobs. Copy it into a slot by hand when a local build should use it.

## The check

`tools/check-asset-store.mjs` runs as the pre-commit hook (`git config core.hooksPath tools/hooks`) and in CI. It reads
the git index and fails when:

1. a tracked path is under `Assets/AssetStore/`, or is `Assets/AssetStore.meta`;
2. a tracked path is under a folder listed in `asset-store.local.json`;
3. a tracked scene, prefab, material, asset or `.meta` file references a GUID that belongs to local Asset Store content
   (found from the `.meta` files under those folders), because the public project would then build with missing
   references;
4. a tracked file is over 5 MB.

To fix a hit, unstage the file (`git rm --cached <path>`), or replace the reference with the CC0 fallback.

## How it may be used

- The public game must run on its CC0 fallbacks.
- Asset Store content may only be an optional local override: for example a material or prefab swap set that a local,
  untracked config selects at startup. Committed scenes and prefabs never reference it.
- A local build that includes it is tagged `flavour=local-assetstore` and is never uploaded as a public artifact or a
  Release asset.
