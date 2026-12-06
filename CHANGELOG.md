# Changelog

## 1.0.0

The first release.

- Accounts and guests, with the session kept on the device and `on_session` for every change of it.
- Player Data, the Cache, Plugins and the Realtime Database with subscriptions.
- Files: bytes or files of the disk, ranges, replace, progress, cancel and downloads that go on where they stopped.
- Rooms in binary and JSON, on every connection a room can take, with state, vectors, the clock of the room and a `Timeline`.
- Every call has a `Task` twin, named with `_async`, and takes a `CancellationToken`.
- WebGL builds run the Web SDK behind a bridge, with the same C# API.
- `AnsekaiBehaviour` polls the client every frame, and the sample Cube Party.
- Native libraries for Windows, macOS, Linux, Android and iOS from Ansekai-Native 1.0.3.
