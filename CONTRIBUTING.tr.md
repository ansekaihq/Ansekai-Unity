# Ansekai-Unity deposuna katkı

İngilizce: [CONTRIBUTING.md](CONTRIBUTING.md). Yardımın için teşekkürler.

Bu depo Ansekai'nin Unity paketi: native kitaplık üzerinde C# çekirdek, Web SDK üzerinde WebGL köprüsü ve Export Scene gibi düzenleyici araçları. Native kitaplıklar yalnızca sürüm etiketlerinin içindedir.

İlk pull request'inde Ansekai'nin CLA'sını imzala, bkz. [CLA.md](https://github.com/ansekaihq/Ansekai/blob/main/CLA.md).

## Kurulum

.NET 8 SDK, Ansekai-Native'den native kitaplık derlemek için CMake ve Ninja, Node 24 ve Python 3. Düzenleyici kodunun asıl denetimi Unity'nin kendisidir, CI onu taslaklara karşı derler.

## Derleme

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
The tests that need a server read `ANSEKAI_URL` and `ANSEKAI_KEY`; the end to end tests of the main Ansekai repo run them. CI (`.github/workflows/ci.yml`) fails when `ansekai.jslib` is not the one the source makes. Bir sürüm, `tools~/native.json`'daki Ansekai-Native sürümünü alır: yenisi çıkınca bakımcı `python3 tools~/pin-native.py <tag>` çalıştırır ve paketi onunla dener.

## Kod stili

`snake_case` metot ve değişkenli C# (projenin C++'ı gibi), `PascalCase` tipler. `Runtime/Core` `UnityEngine`'e başvurmaz, böylece düzenleyici dışında test edilir. Belgeler `Documentation~` içindedir ve bu rehber `Documentation~/guide` altında kalır, çünkü Unity diğer her şey için `.meta` dosyası üretir. Paketin her diğer dosyasının yanında `.meta` olmalıdır.

## Yeni özellik nasıl eklenir

Motordan bağımsız kodu `Runtime/Core` içine `Tests~/Core.Tests` testiyle koy, Unity kodunu `Runtime` veya `Editor` içine, çağrı tarayıcıda da çalışmalıysa WebGL yolunu `WebGL~` içine ekle. Yeni dosyalar için `tools~/make-meta.py` çalıştır ve jslib'i yeniden derle.

## Commit mesajları

`tür: yapılan iş`, geçmiş zaman, küçük harf; diğer Ansekai depolarıyla aynı. Örnek: `feat: a webgl build has synced objects through the web sdk`. Mesajı İngilizce yaz. Değişikliğini küçük adımlarla commit et, her commit'te tek fikir olsun.

## Pull request kontrol listesi

- [ ] Derleniyor ve yukarıdaki testler geçiyor (yeni davranış veya düzeltme için test ekle).
- [ ] Yukarıdaki stil kurallarına uyuldu, başlıklar ve dosyalar yalnızca gerekeni include ediyor.
- [ ] Changelog'da `Unreleased` altına bir satır eklendi.
- [ ] Değiştirdiğin modülün rehber sayfası güncellendi (aşağıya bak).
- [ ] Hiçbir sürüm numarası değişmedi, etiket atılmadı.
- [ ] Güvenlik etkisi düşünüldü, bkz. [THREAT_MODEL.md](https://github.com/ansekaihq/Ansekai/blob/main/THREAT_MODEL.md) (Ansekai deposunda; bu depo `SDKs/` içindeyken `../../THREAT_MODEL.md`).
- [ ] Commit mesajları yukarıdaki stile uyuyor.

## Changelog

Her değişiklik `CHANGELOG.md` en üstündeki `## Unreleased` altına bir satır ekler (başlık yoksa en yeni sürümün üstüne oluştur). Kullanıcı için yaz: ne değişti ve ne yapması gerekir, örneğin `- Sync: a ball glued to the feet on the floor goes back to the server.` Satır alanla başlar (`Security:`, `Sync:`, `Docs:`...). Satırlar İngilizce yazılır.

**Kendi başına sürüm yükseltme veya etiket atma.** Sürümleri bakımcı yükseltir ve Unreleased satırlarını yeni bir sürüm bölümünde birleştirir. `package.json`, `CMakeLists.txt` ve benzeri dosyalardaki sürüm numaralarına dokunma.

## Rehber ve nasıl güncellenir

Bu deponun okuma rehberi `Documentation~/guide/` altındadır: bir giriş sayfası ([Documentation~/guide/README.tr.md](Documentation~/guide/README.tr.md)), `Documentation~/guide/en/<modül>/` altında modül başına bir klasör ve `Documentation~/guide/tr/<modül>/` altında Türkçe ikizi, ayrıca her modülün kaynağının yanında `ARCHITECTURE.md` / `ARCHITECTURE.tr.md`. Bir modülü değiştirirsen rehber sayfasını ve mimari dosyasını aynı pull request içinde güncelle, elinden geliyorsa iki dilde (yalnızca birini yazarsan pull request'te belirt). Sade stili koru: nedir, kim kullanır, nereye bakılır, nerede ısırır. Her göreli bağlantının hâlâ bir dosyayı gösterdiğini kontrol et.

## Güvenlik

Tehdit modeli [THREAT_MODEL.md](https://github.com/ansekaihq/Ansekai/blob/main/THREAT_MODEL.md) (Ansekai deposunda; bu depo `SDKs/` içindeyken `../../THREAT_MODEL.md`) içindedir. Güvenlik sorununu herkese açık issue'da değil, Ansekai deposundaki `SECURITY.md` içindeki e-postaya özel olarak bildir.
