# Architecture: unity-editor (Editor/ and tools~/ of Ansekai-Unity)

Index: [README](../../en/unity-editor/README.md). Details: [part-1](../../en/unity-editor/part-1.md). Turkish: [ARCHITECTURE.tr.md](ARCHITECTURE.tr.md).

Folder: `Ansekai/SDKs/unity` of the repo Ansekai-Unity. Words: **Ansekai** = the game backend; **main** = central server (accounts, API); **home** = the server (node) where a game lives; **world** = the still collision of a level, used by the server for physics and anti-cheat; **deploy key** = secret key of one game that may write; **sync** = `AnsekaiSync`, the component that syncs a GameObject; **Tsunagi** = io_uring network engine and **Kura** = object store (both on the server side, not used here).

## 1. The parts and how they talk

```
  Unity Editor (Mono, main thread)                                      Ansekai servers
 +-------------------------------------------------------+
 | menu "Ansekai/Export Scene..."                        |
 |    SceneExport (EditorWindow)                         |
 |      OnEnable/OnGUI --EditorPrefs--> machine prefs    |
 |      export() -> gather() -> add()/add_mesh()/        |
 |                  add_terrain()/unique_key()           |
 |                     |  reads scenes, Colliders,       |
 |                     |  AnsekaiSync, AnsekaiIgnore     |
 |                     v                                 |
 |                  WorldFile (plain C#, no Unity)       |
 |                     | to_bytes(source) -> byte[] AWLD |
 |                     v                                 |
 |                  WorldUpload.send (HttpClient) -------+--> main  POST /api/worlds/ticket
 |                                                       |            (Bearer deploy key)
 |                                                       +--> home  POST /api/worlds/upload
 |                                                       |            (X-Ansekai-Ticket)
 | build start -> AndroidInternet.OnPreprocessBuild      |
 +-------------------------------------------------------+

  Release machine / CI (Python 3, run from the repo root)
    release assets --assemble.py--> Runtime/Plugins/** --make-meta.py--> .meta files
    git tag upm/vX.Y.Z --make-asset-store.py--> <out>/Ansekai (+ PDF manual via typst)
```

The assembly `Ansekai.Editor` (`Editor/Ansekai.Editor.asmdef`) is Editor-only and references `Ansekai.Runtime`. `WorldFile` and `WorldUpload` have no Unity types, on purpose: tests compile them without Unity.

## 2. Main data flows

Export (one click):

```
 export()
   save url, game, name -> EditorPrefs, deploy key -> SessionState (trimmed)
   gather(skipped):  for each loaded scene -> each active Collider
        skip: disabled, trigger, CharacterController, WheelCollider, under AnsekaiIgnore
        AnsekaiSync in parents?
            yes: authority Server + same GameObject + first Collider -> Moving{key,kinematic,mass}
                 else skip (silent)
            no : attached Rigidbody -> skip (silent) ; else still body
        add(): Box/Sphere/Capsule/Mesh/Terrain -> WorldFile.box|sphere|capsule|convex|mesh|heightfield
               ArgumentException -> text in skipped
   no bodies and no objects -> status text, stop
   to_bytes(source) -> "AWLD" | 1u | json length | json | pad to 4 | data
   WorldUpload.send -> answer {version, world{...}} -> status text
```

The file: JSON holds `bodies`, `source`, and `objects` (only if there is one); big arrays (vertices, indices, samples, convex points) live in the data block and the JSON stores `{offset,count}` relative to the start of the data block. Coordinates: z changes sign, rotation x and y change sign, triangles are wound the other way (`WorldFile.add`, `vectors`, `mesh`, `heightfield`).

Upload: ticket request to main, read `ticket["url"]` (the home, or the first URL if empty; only an `http` or `https` address, and `https` when the first URL is), upload to home with the ticket. A same name is the next version; no world of that name makes a new locked world.

Release:

```
 assemble.py <folder> [--require-all] [--check native.json] -> copy 5 libraries -> run make-meta.py
 pin-native.py <tag> -> native.json: the release of Ansekai-Native and the SHA-256 of its libraries
 make-meta.py -> guid = md5(path) -> write only missing .meta (plugin importers per platform)
 make-asset-store.py <ref> <out> -> git archive | tar -x -> copy KEPT + .meta, Samples~ -> Samples,
                                    typst manual -> Documentation/Ansekai Manual.pdf, check every file has .meta
```

## 3. State and where it lives

| State | Where | Notes |
|---|---|---|
| Window fields `url_`, `game_id_`, `deploy_key_`, `name_`, `status_`, `sending_` | memory of the window object | lost when the window closes, except what is in EditorPrefs and SessionState |
| Saved fields | EditorPrefs, key `ansekai.export.` + hex hash of `Application.dataPath` + `.` + name | per machine, per project; not in the project, so not in git |
| Deploy key | SessionState, the memory of the editor | until the editor closes; `ANSEKAI_DEPLOY_KEY` of the environment fills it in |
| Scene keys `key_` of `AnsekaiSync` | the scene file (written by `unique_key`, scene marked dirty) | changes your scene during export |
| Built world | `WorldFile` memory (`bodies_`, `objects_`, `MemoryStream data_`) | one `WorldFile` per export |
| Worlds and versions | server database (outside this module) | |
| Android permission | project PlayerSettings (`forceInternetPermission`) | stays set after the build |
| Guids, libraries | `.meta` files and `Runtime/Plugins/**` in the repo/release | libraries are not in git, a release assembles them |

## 4. Threads and locks

No locks anywhere in this module. `SceneExport` runs on Unity's main thread; `export` is `async void` and awaits `WorldUpload.send`. The `sending_` flag only disables the button, it is not a lock. The static `HttpClient` `http_` is shared (5 minute timeout). Which thread continues after the `await` is (unclear: not set in the code; Unity's editor context is assumed but not checked). The Python tools are single-threaded scripts.

## 5. How it fails and recovers

- `WorldUploadException` (status, error): 401 shows "The deploy key isn't one of this game that writes."; other refusals show "The server refused it: ..."; other exceptions show "It couldn't be sent: ...". `finally` clears `sending_`. Nothing is retried; the user presses Export again. The server keeps nothing of a refused world (test comment: "nothing of it stays").
- An `ArgumentException` for one collider is recorded in `skipped` and the export goes on ("Left out: ...").
- Failures outside the `try` of `export` (for example in `gather`, or a renamed `key_` field giving a null from `FindProperty`) are not shown in the window; they go to Unity's log and `sending_` is not touched.
- A bad index in `WorldFile.mesh` throws after part of the data was written; the `WorldFile` is then not clean (not seen in practice).
- `assemble.py` copies are not undone if `make-meta.py` fails afterwards. `make-asset-store.py` deletes `<out>/Ansekai` first, so a failed run leaves a partial folder; rerun it.
- `make-meta.py` never overwrites a `.meta`; to change one, delete it first.

## 6. Security boundaries

- Trusts: the Unity scene (any collider data), the user's typed URL, game id and deploy key. The deploy key is sent only as `Authorization: Bearer` to the URL typed in the window (`/api/worlds/ticket`); the upload to the home carries the ticket header instead.
- Checks: collider kinds and flags in `gather`; convex at most 256 points; mesh index count multiple of 3 and no negative index; heightfield array size; moving object needs a non-empty key; terrain cannot move. The real validation of the file is on the server (it answers `invalid_world`).
- The deploy key is only in the memory of the editor.
- The libraries of a release are the ones `tools~/native.json` names, byte for byte. The job of the workflow that may write runs nothing of the package.
- The name goes into the query with `Uri.EscapeDataString`.

## 7. Performance limits

- Terrain: side at most `kMaxHeightfield` (2049); finer ones are halved (`every` doubles) until they fit. `GetHeights` builds the full grid in memory first.
- Convex: 256 points. Mesh: whole vertex and index lists are copied.
- Timeout: 5 minutes per request. There is no size limit in this module (unclear: the server limit is not in these files).
- `gather` uses `GetComponentsInChildren` for each root and `GetComponentInParent` per collider; large scenes cost editor time, not game time.

## 8. How it is tested

- `Tests~/Core.Tests/WorldTests.cs` (xunit, net8.0; its csproj compiles `Editor/World/WorldFile.cs` and `WorldUpload.cs`):
  - `places_turn_from_the_axes_of_unity_to_those_of_the_server` (axis flip, surface, winding),
  - `a_terrain_starts_at_its_far_edge_with_its_rows_turned_around`,
  - `an_object_that_moves_goes_with_its_key_apart_from_the_still_bodies`,
  - `a_convex_has_at_most_256_points`,
  - `a_deploy_key_that_writes_exports_a_world_and_a_new_export_is_its_next_version` (needs `ANSEKAI_URL`, `ANSEKAI_GAME_ID`, `ANSEKAI_DEPLOY_KEY`, skipped otherwise; checks versions 1 then 2, `invalid_world`, status 401).
- `Tests~/Sample.Check` compiles `Editor/**/*.cs` against `UnityStubs.cs` (build only, with `UNITY_ANDROID` defined in the legacy input run), so `SceneExport` and `AndroidInternet` are checked to compile, not to run.
- `.github/workflows/ci.yml` job `meta` runs `make-meta.py` and fails if `git status` shows a change.
- No tests exist for `gather`, `add_terrain`, `unique_key`, `assemble.py` or `make-asset-store.py` (unclear: none found by grep).

## 9. How to add / change

1. New collider type: add a `case` in `SceneExport.add`; if the server needs a new shape, add a method in `WorldFile` next to `box` that calls `add` with a new `"type"`, and write big data via `vectors` or a new `{offset,count}` part. The server must accept it. Add a test in `WorldTests.cs`.
2. Export or skip more objects: change the top condition of the inner loop in `gather`; add a note to `skipped` for things dropped on purpose.
3. New saved field: field, load in `OnEnable` with `key("...")`, draw in `OnGUI`, save at the start of `export`, pass to `WorldUpload.send` if needed.
4. New platform library: add to `LIBRARIES` in `assemble.py`, to `PLUGINS` in `make-meta.py`, and the check in `make-asset-store.py` if needed (today `Runtime/Plugins/iOS`).
5. Change the file format: bump `1u` in `to_bytes`, update `docs/worlds.md` and the server reader together, update `read` in `WorldTests.cs`.
6. Any new `.cs` or asset file: run `python3 tools~/make-meta.py` from the repo root and commit the `.meta`.
