# Ansekai for Unity

The Ansekai SDK for Unity 2021.3 and newer. It wraps the native SDK ([Ansekai-Native](https://github.com/ansekaihq/Ansekai-Native)) so a game talks to the server over the fastest road its platform has, and WebGL builds use the Web SDK through a bridge.

**This package is being built, one module at a time.** Nothing here is ready to use yet.

| Stage | Module | State |
| --- | --- | --- |
| 0 | Package and test setup | done |
| 1 | Client, calls and the driver component | done |
| 2 | Auth, guests and the session | done |
| 3 | Data, Realtime Database, Cache and Plugins | done |
| 4 | Storage | done |
| 5 | Rooms and Timeline | done |
| 6 | Native libraries for every platform | package side done, waits for the libraries of Ansekai-Native |
| 7 | WebGL | done |
| 8 | Async calls, sample, docs and the first release | |

## Install

A release of this package carries the native library of every platform (Windows x86_64, macOS universal, Linux x86_64, Android arm64 and iOS arm64) and a tag for Unity's Package Manager:

```
Package Manager > Add package from git URL
https://github.com/ansekaihq/Ansekai-Unity.git#upm/v1.0.0
```

`main` has no libraries in it, they are put in by `tools~/assemble.py` when a release is made from the files of a release of [Ansekai-Native](https://github.com/ansekaihq/Ansekai-Native). iOS links the library into the app, every other platform loads it. WebGL uses the Web SDK instead of the native one.

## WebGL

A browser can't load a native library, so a WebGL build runs the [Web SDK](https://github.com/ansekaihq/Ansekai-Web) behind a bridge of JavaScript (`Runtime/Plugins/WebGL/ansekai.jslib`, made by `WebGL~/build.mjs`). The C# you write is the same. What differs:

- `upload_file` and `download_file` have no disk to use and end with `unsupported_on_webgl`, upload and download bytes instead.
- `storage.progress` counts a download in pieces of a megabyte. An upload is one request in the browser: its total is known and its count stays 0 until it ends.
- The session stays in `localStorage` of the page, `storage_path` is ignored.
- Rooms take the connection a browser has, a WebSocket, or WebTransport where the browser has it, never TCP and UDP.
- No switch of the SDK page stops a WebGL build: the Web SDK names no SDK in its calls, so Unity off or every SDK off still lets it in. Only the game key does, like for any browser.

## Layout

- `Runtime/Core` has no reference to `UnityEngine`, so it builds and is tested outside the editor with `dotnet test Tests~/Core.Tests`.
- `Runtime` holds the parts that need Unity: the component that drives the client every frame, the importers and the WebGL bridge.
- `tools~/make-meta.py` writes the `.meta` files, Unity ignores a file of a package from git that has none.
