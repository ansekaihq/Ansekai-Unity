# Ansekai-Unity guide

Turkish: [README.tr.md](README.tr.md).

This is the reading guide of Ansekai-Unity: the Unity package of Ansekai: C# core over the native library, a WebGL bridge over the Web SDK, and editor tools like Export Scene. Natives are only inside release tags. Each module has a folder with an index page (`README.md`) and part files that explain every symbol in plain words, in English (`en/`) and in Turkish (`tr/`). The system-level view of each module is in its `ARCHITECTURE.md` file.

## Modules

### Modules

| Module | English | Türkçe | Architecture | What it is |
|---|---|---|---|---|
| `unity-runtime` | [en](en/unity-runtime/README.md) | [tr](tr/unity-runtime/README.md) | [EN](arch/Runtime/ARCHITECTURE.md) / [TR](arch/Runtime/ARCHITECTURE.tr.md) | The runtime and the core that wraps the native library. |
| `unity-editor` | [en](en/unity-editor/README.md) | [tr](tr/unity-editor/README.md) | [EN](arch/Editor/ARCHITECTURE.md) / [TR](arch/Editor/ARCHITECTURE.tr.md) | Export Scene, the world file and editor tools. |
| `unity-tests-webgl` | [en](en/unity-tests-webgl/README.md) | [tr](tr/unity-tests-webgl/README.md) | [EN](arch/Tests/ARCHITECTURE.md) / [TR](arch/Tests/ARCHITECTURE.tr.md) | The tests, the WebGL bridge and the sample checks. |

## Reading order

1. `unity-runtime`: start here.
2. `unity-editor`.
3. `unity-tests-webgl`.
Then read the root README and `CONTRIBUTING.md` before the first change.

## Contributing

To change something, read [CONTRIBUTING.md](../../CONTRIBUTING.md) first; it also says how to keep this guide up to date.
