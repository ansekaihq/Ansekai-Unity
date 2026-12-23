# unity-editor: Editor scripts and packaging tools of the Unity SDK

Repo: Ansekai-Unity (folder `SDKs/unity`). Details: [part-1.md](part-1.md). Architecture: [ARCHITECTURE.md](../../arch/Editor/ARCHITECTURE.md). Turkish: [README](../../tr/unity-editor/README.md).

## What this module is

Everything in the Unity package that does not run inside a player's game. Two groups.

1. `Editor/` runs only inside the Unity Editor (the program you build the game in). It adds the menu **Ansekai > Export Scene...** which reads the still colliders (Unity's invisible physics shapes) of your open scenes and sends them to Ansekai as a **world** (the saved still collision shape of a level, used by the server for physics and anti-cheat, shown in the Worlds tab of the panel). It also forces the Internet permission on Android builds.
2. `tools~/` has three Python scripts for the people who release the package. Unity ignores folders ending in `~`, so they are never imported as assets.

Words: **Ansekai** = the game backend. **main** = the central server (accounts, API). **home** = the server (node) where a game lives. **deploy key** = a secret key of one game that may write (panel, Settings > Deploy keys). **AnsekaiSync** / **AnsekaiIgnore** = components of the runtime part of the package (sync of a GameObject; marker that keeps an object out of the export). **Native libraries** = the compiled SDK core from the repo Ansekai-Native.

## Where it sits

```
 game developer --menu--> SceneExport --> WorldFile --> bytes --> WorldUpload --HTTP--> main (ticket) -> home (store world)
                              |  reads Runtime: AnsekaiSync, AnsekaiIgnore, JsonValue, Vec3, Quat
 Unity (build)  --callback--> AndroidInternet
 release people / CI --> assemble.py --> make-meta.py ;  make-asset-store.py
```

Who calls it: Unity (menu item, build callback), the developer (clicks), CI (`.github/workflows/release.yml` runs `assemble.py --require-all --check`; `ci.yml` runs `make-meta.py` and checks nothing changes). What it calls: the Ansekai HTTP routes `POST /api/worlds/ticket` and `POST /api/worlds/upload`, Unity Editor APIs, `git`, `tar`, the `typst` Python module.

## Files

| File | What it holds | Where |
|---|---|---|
| `Editor/AndroidInternet.cs` | build step that sets `forceInternetPermission` | [part-1](part-1.md#editorandroidinternetcs--forces-the-internet-permission-on-android-builds) |
| `Editor/World/SceneExport.cs` | the export window, `gather`, `add`, `add_mesh`, `add_terrain`, `unique_key` | [part-1](part-1.md#editorworldsceneexportcs--the-export-to-ansekai-window) |
| `Editor/World/WorldFile.cs` | `WorldFile`, `Surface`, `Moving`: writes the binary "AWLD" file, flips axes | [part-1](part-1.md#editorworldworldfilecs--writes-the-binary-world-file-awld) |
| `Editor/World/WorldUpload.cs` | `WorldUpload.send`, `WorldUploadException`: the two HTTP calls | [part-1](part-1.md#editorworldworlduploadcs--sends-the-file-to-the-server) |
| `Editor/Ansekai.Editor.asmdef` | assembly definition: name `Ansekai.Editor`, Editor platform only, references `Ansekai.Runtime` | (this file only, no part entry) |
| `tools~/assemble.py` | `LIBRARIES`, `main`: copies native libraries into `Runtime/Plugins` | [part-1](part-1.md#toolsassemblepy--put-native-libraries-in-the-package) |
| `tools~/pin-native.py` | `main`: writes `tools~/native.json`, the native release of the package with its digests | [part-1](part-1.md#toolspin-nativepy--names-the-native-release-of-the-package) |
| `tools~/make-asset-store.py` | `KEPT`, `PLAIN_IMPORTER`, `meta`, `main`: Asset Store folder | [part-1](part-1.md#toolsmake-asset-storepy--builds-the-asset-store-folder) |
| `tools~/make-meta.py` | `ROOTS`, `PLUGINS`, `LIBRARIES`, `plugin_importer`, `write`: missing `.meta` files | [part-1](part-1.md#toolsmake-metapy--writes-missing-meta-files) |

Other sections of part-1: "How it works from start to finish", "Settings, constants and limits", "Things that bite", "How to change it".

## Key concepts

- World: still collision of a level, uploaded as a locked world; same name again = next version.
- Still body versus moving object: only `AnsekaiSync` with authority Server becomes a moving object (with a key).
- Axis flip: Unity is left handed, the server flips z. Only `WorldFile` does this.
- Ticket: main gives a short permission and the address of the home; the file goes to the home.
- `.meta` guid: md5 of the path, so it is stable until a file moves.

## Reading order for a newcomer

1. This README, then "What this part is" and the first diagram in [part-1](part-1.md).
2. `WorldFile` (small, no Unity code, covered by tests).
3. `SceneExport`: `gather`, then `add`.
4. `WorldUpload`.
5. "Things that bite" in part-1.
6. [ARCHITECTURE.md](../../arch/Editor/ARCHITECTURE.md) for flows, failures and recipes.
7. The `tools~` scripts only if you release the package.
