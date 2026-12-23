# Contributing to Ansekai-Unity

Turkish: [CONTRIBUTING.tr.md](CONTRIBUTING.tr.md). Thank you for helping.

This repo is the Unity package of Ansekai: C# core over the native library, a WebGL bridge over the Web SDK, and editor tools like Export Scene. Natives are only inside release tags.

Sign the CLA of Ansekai in your first pull request, see [CLA.md](https://github.com/ansekaihq/Ansekai/blob/main/CLA.md).

## Setup

The .NET 8 SDK (the repo uses `~/.dotnet`), CMake and Ninja to build a native library from Ansekai-Native, Node 24 and Python 3. Unity itself is the real check for the editor code, CI compiles it against stubs.

## Build

```sh
cmake -S ../native -B ../native/build -DCMAKE_BUILD_TYPE=Release && cmake --build ../native/build
(cd WebGL~ && npm ci --ignore-scripts && npm run build)   # rebuilds Runtime/Plugins/WebGL/ansekai.jslib
python3 tools~/make-meta.py                   # after adding any file: Unity needs a .meta next to it
```

## Test

```sh
ANSEKAI_LIB=$PWD/../native/build/libansekai.so dotnet test Tests~/Core.Tests
dotnet build Tests~/Core.WebGL
dotnet build Tests~/Sample.Check
(cd WebGL~ && npm test)
```
The tests that need a server read `ANSEKAI_URL` and `ANSEKAI_KEY`; the end to end tests of the main Ansekai repo run them. CI (`.github/workflows/ci.yml`) fails when `ansekai.jslib` is not the one the source makes. A release takes the release of Ansekai-Native in `tools~/native.json`: after a new one, the maintainer runs `python3 tools~/pin-native.py <tag>` and tries the package with it.

## Code style

C# with `snake_case` methods and variables (like the C++ of the project), `PascalCase` types. `Runtime/Core` has no reference to `UnityEngine` so it is tested outside the editor. Documentation lives in `Documentation~` and this guide stays under `Documentation~/guide`, because Unity creates `.meta` files for everything else. Every other file of the package needs its `.meta`.

## How to add a feature

Put engine independent code in `Runtime/Core` with a test in `Tests~/Core.Tests`, Unity code in `Runtime` or `Editor`, and a WebGL path in `WebGL~` if the call must work in a browser. Run `tools~/make-meta.py` for the new files and rebuild the jslib.

## Commit messages

`type: what was done`, past tense, lower case, like the other Ansekai repos. Example: `feat: a webgl build has synced objects through the web sdk`. Write the message in English. Commit your change in small steps, one idea in each commit.

## Pull request checklist

- [ ] It builds and the tests above pass (add a test for new behavior or a fix).
- [ ] The style rules above are followed, headers and files include only what they need.
- [ ] A line is added under `Unreleased` in the changelog.
- [ ] The guide page of the module you changed is updated (see below).
- [ ] No version number changed, no tag made.
- [ ] Security impact was thought through, see the [THREAT_MODEL.md](https://github.com/ansekaihq/Ansekai/blob/main/THREAT_MODEL.md) (in the Ansekai repo; when this repo sits in `SDKs/`, it is `../../THREAT_MODEL.md`).
- [ ] The commit messages follow the style above.

## Changelog

Every change adds one line under `## Unreleased` at the top of `CHANGELOG.md` (create that heading above the newest version if it is missing). Write it for a user: what changed and what they do about it, like `- Sync: a ball glued to the feet on the floor goes back to the server.` Start with the area (`Security:`, `Sync:`, `Docs:`...).

**Never bump a version or make a tag yourself.** Versions are raised by the maintainer, who merges the Unreleased lines into a new version section. Do not edit version numbers in `package.json`, `CMakeLists.txt` or similar files.

## The guide and how to update it

The reading guide of this repo is in `Documentation~/guide/`: an entry page ([Documentation~/guide/README.md](Documentation~/guide/README.md)), one folder per module under `Documentation~/guide/en/<module>/` with a Turkish twin under `Documentation~/guide/tr/<module>/`, and an `ARCHITECTURE.md` / `ARCHITECTURE.tr.md` next to the source of each module. When you change a module, change its guide page and its architecture file in the same pull request, in both languages if you can (say so in the pull request if you write only one). Keep the plain style: what it is, who uses it, where to look, what bites. Check that every relative link still points at a file.

## Security

The threat model is in [THREAT_MODEL.md](https://github.com/ansekaihq/Ansekai/blob/main/THREAT_MODEL.md) (in the Ansekai repo; when this repo sits in `SDKs/`, it is `../../THREAT_MODEL.md`). Report a security problem privately to the email in `SECURITY.md` of the Ansekai repo, not in a public issue.
