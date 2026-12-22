# Ansekai-Unity rehberi

İngilizce: [README.md](README.md).

Bu, Ansekai-Unity için okuma rehberidir: Ansekai'nin Unity paketi: native kitaplık üzerinde C# çekirdek, Web SDK üzerinde WebGL köprüsü ve Export Scene gibi düzenleyici araçları. Native kitaplıklar yalnızca sürüm etiketlerinin içindedir. Her modülün bir klasörü, bir dizin sayfası (`README.md`) ve her sembolü sade sözlerle anlatan parça dosyaları vardır; İngilizce (`en/`) ve Türkçe (`tr/`). Her modülün sistem düzeyindeki görünümü kendi `ARCHITECTURE.tr.md` dosyasındadır.

## Modüller

### Modules

| Modül | İngilizce | Türkçe | Mimari | Ne olduğu |
|---|---|---|---|---|
| `unity-runtime` | [en](en/unity-runtime/README.md) | [tr](tr/unity-runtime/README.md) | [EN](arch/Runtime/ARCHITECTURE.md) / [TR](arch/Runtime/ARCHITECTURE.tr.md) | Native kütüphaneyi saran çalışma zamanı ve çekirdek. |
| `unity-editor` | [en](en/unity-editor/README.md) | [tr](tr/unity-editor/README.md) | [EN](arch/Editor/ARCHITECTURE.md) / [TR](arch/Editor/ARCHITECTURE.tr.md) | Export Scene, dünya dosyası ve düzenleyici araçları. |
| `unity-tests-webgl` | [en](en/unity-tests-webgl/README.md) | [tr](tr/unity-tests-webgl/README.md) | [EN](arch/Tests/ARCHITECTURE.md) / [TR](arch/Tests/ARCHITECTURE.tr.md) | Testler, WebGL köprüsü ve örnek denetimleri. |

## Okuma sırası

1. `unity-runtime`: buradan başla.
2. `unity-editor`.
3. `unity-tests-webgl`.
Sonra ilk değişiklikten önce kök README ve `CONTRIBUTING.tr.md` oku.

## Katkı

Bir şeyi değiştirmeden önce [CONTRIBUTING.tr.md](../../CONTRIBUTING.tr.md) oku; bu rehberin nasıl güncel tutulacağını da anlatır.
