# Changelog

## Unreleased

- Auth: `register`, `login`, `guest`, `upgrade`, `logout` and `me`, the signed in `player`, `on_session` for every change of it, and the session kept on the device.
- `JsonValue`, a small JSON type for answers and parameters, and the error codes in `ErrorCodes`.
- The client: `AnsekaiClient` with `call`, `cancel`, `poll` and `protocol`, the native road behind an `IBackend`, and `AnsekaiBehaviour` that polls it every frame.

## 0.1.0

- Package skeleton: assembly definitions, the core tests project and the `.meta` tool.
