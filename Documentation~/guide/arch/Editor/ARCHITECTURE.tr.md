# Mimari: unity-editor (Ansekai-Unity'nin Editor/ ve tools~/ klasörleri)

İndeks: [README](../../tr/unity-editor/README.md). Ayrıntılar: [part-1](../../tr/unity-editor/part-1.md). İngilizce: [ARCHITECTURE.md](ARCHITECTURE.md).

Klasör: Ansekai-Unity reposunun `Ansekai/SDKs/unity` klasörü. Terimler: **Ansekai** = oyun backend'i; **main** = merkezi sunucu (hesaplar, API); **home** = bir oyunun yaşadığı sunucu (node); **world** = bir seviyenin sabit çarpışması, sunucu fizik ve hile önleme için kullanır; **deploy key** = bir oyuna ait, yazma izni olan gizli anahtar; **sync** = `AnsekaiSync`, bir GameObject'i eşleyen bileşen; **Tsunagi** = io_uring ağ motoru ve **Kura** = nesne deposu (ikisi de sunucu tarafında, burada kullanılmaz).

## 1. Parçalar ve birbirleriyle konuşmaları

```
  Unity Editor (Mono, ana thread)                                       Ansekai sunucuları
 +-------------------------------------------------------+
 | menü "Ansekai/Export Scene..."                        |
 |    SceneExport (EditorWindow)                         |
 |      OnEnable/OnGUI --EditorPrefs--> makine ayarları  |
 |      export() -> gather() -> add()/add_mesh()/        |
 |                  add_terrain()/unique_key()           |
 |                     |  sahneleri, Collider'ları,      |
 |                     |  AnsekaiSync, AnsekaiIgnore okur|
 |                     v                                 |
 |                  WorldFile (düz C#, Unity yok)        |
 |                     | to_bytes(source) -> byte[] AWLD |
 |                     v                                 |
 |                  WorldUpload.send (HttpClient) -------+--> main  POST /api/worlds/ticket
 |                                                       |            (Bearer deploy key)
 |                                                       +--> home  POST /api/worlds/upload
 |                                                       |            (X-Ansekai-Ticket)
 | derleme başlar -> AndroidInternet.OnPreprocessBuild   |
 +-------------------------------------------------------+

  Yayın makinesi / CI (Python 3, repo kökünden çalışır)
    release dosyaları --assemble.py--> Runtime/Plugins/** --make-meta.py--> .meta dosyaları
    git etiketi upm/vX.Y.Z --make-asset-store.py--> <out>/Ansekai (+ typst ile PDF kılavuz)
```

`Ansekai.Editor` assembly'si (`Editor/Ansekai.Editor.asmdef`) yalnızca Editor içindir ve `Ansekai.Runtime`'a başvurur. `WorldFile` ve `WorldUpload` bilerek Unity tipi içermez: testler onları Unity olmadan derler.

## 2. Ana veri akışları

Dışa aktarma (tek tık):

```
 export()
   url, game, ad -> EditorPrefs, deploy key -> SessionState (kırpılmış)
   gather(skipped):  yüklü her sahne -> her aktif Collider
        atla: kapalı, trigger, CharacterController, WheelCollider, AnsekaiIgnore altında
        üstlerde AnsekaiSync var mı?
            evet: yetki Server + aynı GameObject + ilk Collider -> Moving{key,kinematic,mass}
                  değilse atla (sessizce)
            hayır: bağlı Rigidbody -> atla (sessizce) ; yoksa sabit gövde
        add(): Box/Sphere/Capsule/Mesh/Terrain -> WorldFile.box|sphere|capsule|convex|mesh|heightfield
               ArgumentException -> skipped içine metin
   gövde ve nesne yok -> durum metni, dur
   to_bytes(source) -> "AWLD" | 1u | json uzunluğu | json | 4'e doldurma | veri
   WorldUpload.send -> cevap {version, world{...}} -> durum metni
```

Dosya: JSON `bodies`, `source` ve `objects` (yalnızca varsa) içerir; büyük diziler (köşeler, indeksler, örnekler, convex noktalar) veri bloğundadır ve JSON `{offset,count}` tutar (offset veri bloğunun başına göredir). Koordinatlar: z'nin işareti değişir, rotasyonun x ve y'si değişir, üçgenler ters sarılır (`WorldFile.add`, `vectors`, `mesh`, `heightfield`).

Yükleme: main'e bilet isteği, `ticket["url"]` okunur (home; boşsa ilk URL; yalnızca `http` ya da `https` bir adres, ilk URL `https` ise `https`), bilet ile home'a yükleme. Aynı ad sonraki sürüm olur; o adda world yoksa yeni kilitli world açılır.

Yayın:

```
 assemble.py <klasör> [--require-all] [--check native.json] -> 5 kütüphaneyi kopyala -> make-meta.py çalıştır
 pin-native.py <tag> -> native.json: Ansekai-Native sürümü ve kütüphanelerinin SHA-256'sı
 make-meta.py -> guid = md5(yol) -> yalnızca eksik .meta yaz (platforma göre plugin importer)
 make-asset-store.py <ref> <out> -> git archive | tar -x -> KEPT + .meta kopyala, Samples~ -> Samples,
                                    typst kılavuz -> Documentation/Ansekai Manual.pdf, her dosyada .meta var mı denetle
```

## 3. Durum ve nerede durduğu

| Durum | Nerede | Not |
|---|---|---|
| Pencere alanları `url_`, `game_id_`, `deploy_key_`, `name_`, `status_`, `sending_` | pencere nesnesinin belleği | pencere kapanınca kaybolur, EditorPrefs ve SessionState'tekiler hariç |
| Kayıtlı alanlar | EditorPrefs, anahtar `ansekai.export.` + `Application.dataPath` hash'inin hex'i + `.` + ad | makineye ve projeye özel; projede değil, yani git'te değil |
| Deploy key | SessionState, editörün belleği | editör kapanana kadar; ortamın `ANSEKAI_DEPLOY_KEY` değişkeni doldurur |
| `AnsekaiSync`'in sahne anahtarları `key_` | sahne dosyası (`unique_key` yazar, sahne kirli işaretlenir) | dışa aktarma sırasında sahneni değiştirir |
| Kurulan world | `WorldFile` belleği (`bodies_`, `objects_`, `MemoryStream data_`) | her dışa aktarmada bir `WorldFile` |
| World'ler ve sürümleri | sunucu veritabanı (bu modülün dışı) | |
| Android izni | proje PlayerSettings (`forceInternetPermission`) | derlemeden sonra da açık kalır |
| Guid'ler, kütüphaneler | repoda/release'te `.meta` dosyaları ve `Runtime/Plugins/**` | kütüphaneler git'te değildir, bir release onları toplar |

## 4. Thread'ler ve kilitler

Bu modülde hiç kilit yok. `SceneExport` Unity'nin ana thread'inde çalışır; `export` `async void`'dir ve `WorldUpload.send`'i bekler. `sending_` bayrağı yalnızca düğmeyi kapatır, kilit değildir. Statik `HttpClient` `http_` paylaşılır (5 dakika zaman aşımı). `await` sonrası hangi thread'in devam ettiği (unclear: kodda belirtilmemiş; Unity editor bağlamı varsayılıyor ama denetlenmedi). Python araçları tek thread'li betiklerdir.

## 5. Nasıl bozulur, nasıl toparlanır

- `WorldUploadException` (status, error): 401 "The deploy key isn't one of this game that writes." gösterir; diğer redler "The server refused it: ..." gösterir; diğer istisnalar "It couldn't be sent: ..." gösterir. `finally` `sending_`'i temizler. Hiçbir şey yeniden denenmez; kullanıcı Export'a yeniden basar. Reddedilen world'den sunucuda hiçbir şey kalmaz (test yorumu: "nothing of it stays").
- Tek bir collider için `ArgumentException`, `skipped` içine yazılır ve dışa aktarma sürer ("Left out: ...").
- `export`'un `try` dışındaki hatalar (örneğin `gather` içinde, ya da adı değişmiş `key_` alanının `FindProperty`'den null vermesi) pencerede görünmez; Unity günlüğüne gider ve `sending_`'e dokunulmaz.
- `WorldFile.mesh` içinde kötü bir indeks, verinin bir kısmı yazıldıktan sonra hata verir; `WorldFile` artık temiz değildir (pratikte görülmez).
- `assemble.py`'nin kopyaları, sonradan `make-meta.py` başarısız olursa geri alınmaz. `make-asset-store.py` önce `<out>/Ansekai`'yi siler, bu yüzden başarısız bir çalıştırma yarım klasör bırakır; yeniden çalıştır.
- `make-meta.py` bir `.meta`'nın üstüne asla yazmaz; birini değiştirmek için önce sil.

## 6. Güvenlik sınırları

- Güvendikleri: Unity sahnesi (her collider verisi), kullanıcının yazdığı URL, game id ve deploy key. Deploy key yalnızca pencereye yazılan URL'ye (`/api/worlds/ticket`) `Authorization: Bearer` olarak gider; home'a yüklemede bunun yerine bilet başlığı vardır.
- Denetledikleri: `gather` içinde collider türleri ve bayrakları; convex en çok 256 nokta; mesh indeks sayısı 3'ün katı ve negatif indeks yok; heightfield dizi boyutu; hareket eden nesnenin boş olmayan anahtarı olmalı; arazi hareket edemez. Dosyanın asıl doğrulaması sunucudadır (`invalid_world` döner).
- Deploy key yalnızca editörün belleğindedir.
- Bir sürümün kütüphaneleri bayt bayt `tools~/native.json`'un söyledikleridir. İş akışının yazabilen işi paketten hiçbir şey çalıştırmaz.
- Ad, sorguya `Uri.EscapeDataString` ile girer.

## 7. Performans sınırları

- Arazi: kenar en çok `kMaxHeightfield` (2049); daha ince olanlar sığana kadar yarıya indirilir (`every` ikiye katlanır). `GetHeights` önce tüm ızgarayı bellekte kurar.
- Convex: 256 nokta. Mesh: köşe ve indeks listelerinin tamamı kopyalanır.
- Zaman aşımı: istek başına 5 dakika. Bu modülde boyut sınırı yok (unclear: sunucu sınırı bu dosyalarda yok).
- `gather` her kök için `GetComponentsInChildren`, her collider için `GetComponentInParent` kullanır; büyük sahneler oyun süresini değil editor süresini yer.

## 8. Nasıl test edilir

- `Tests~/Core.Tests/WorldTests.cs` (xunit, net8.0; csproj'u `Editor/World/WorldFile.cs` ve `WorldUpload.cs` dosyalarını derler):
  - `places_turn_from_the_axes_of_unity_to_those_of_the_server` (eksen çevirme, yüzey, sarım),
  - `a_terrain_starts_at_its_far_edge_with_its_rows_turned_around`,
  - `an_object_that_moves_goes_with_its_key_apart_from_the_still_bodies`,
  - `a_convex_has_at_most_256_points`,
  - `a_deploy_key_that_writes_exports_a_world_and_a_new_export_is_its_next_version` (`ANSEKAI_URL`, `ANSEKAI_GAME_ID`, `ANSEKAI_DEPLOY_KEY` ister, yoksa atlanır; sürüm 1 sonra 2, `invalid_world`, status 401 denetler).
- `Tests~/Sample.Check`, `Editor/**/*.cs` dosyalarını `UnityStubs.cs` karşısında derler (yalnızca derleme; eski input çalıştırmasında `UNITY_ANDROID` tanımlı), yani `SceneExport` ve `AndroidInternet` derlenir mi diye denetlenir, çalıştırılmaz.
- `.github/workflows/ci.yml` içindeki `meta` işi `make-meta.py` çalıştırır ve `git status` bir değişiklik gösterirse başarısız olur.
- `gather`, `add_terrain`, `unique_key`, `assemble.py` veya `make-asset-store.py` için test yok (unclear: grep ile bulunmadı).

## 9. Nasıl eklenir / değiştirilir

1. Yeni collider türü: `SceneExport.add` içine bir `case` ekle; sunucu yeni şekil istiyorsa `WorldFile` içinde `box`'un yanına yeni bir `"type"` ile `add` çağıran bir metot ekle, büyük veriyi `vectors` ile ya da yeni bir `{offset,count}` parçasıyla yaz. Sunucu bunu kabul etmeli. `WorldTests.cs`'e test ekle.
2. Daha fazla nesne aktar ya da atla: `gather` iç döngüsünün üstteki koşulunu değiştir; bilerek atılanlar için `skipped`'e not ekle.
3. Yeni kayıtlı alan: alan, `OnEnable` içinde `key("...")` ile yükle, `OnGUI` içinde çiz, `export` başında kaydet, gerekirse `WorldUpload.send`'e ver.
4. Yeni platform kütüphanesi: `assemble.py` içinde `LIBRARIES`'e, `make-meta.py` içinde `PLUGINS`'e ekle, gerekirse `make-asset-store.py` içindeki denetimi de (bugün `Runtime/Plugins/iOS`).
5. Dosya biçimini değiştir: `to_bytes` içindeki `1u`'yu artır, `docs/worlds.md` ve sunucu okuyucusunu birlikte güncelle, `WorldTests.cs` içindeki `read`'i güncelle.
6. Yeni `.cs` ya da varlık dosyası: repo kökünden `python3 tools~/make-meta.py` çalıştır ve `.meta`'yı commit et.
