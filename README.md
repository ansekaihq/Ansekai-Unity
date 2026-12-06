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
| 6 | Native libraries for every platform | |
| 7 | WebGL | |
| 8 | Async calls, sample, docs and the first release | |

## Layout

- `Runtime/Core` has no reference to `UnityEngine`, so it builds and is tested outside the editor with `dotnet test Tests~/Core.Tests`.
- `Runtime` holds the parts that need Unity: the component that drives the client every frame, the importers and the WebGL bridge.
- `tools~/make-meta.py` writes the `.meta` files, Unity ignores a file of a package from git that has none.
