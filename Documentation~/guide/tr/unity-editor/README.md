# unity-editor: Unity SDK'nın Editor betikleri ve paketleme araçları

Repo: Ansekai-Unity (klasör `SDKs/unity`). Ayrıntılar: [part-1.md](part-1.md). Mimari: [ARCHITECTURE.tr.md](../../arch/Editor/ARCHITECTURE.tr.md). İngilizce: [README](../../en/unity-editor/README.md).

## Bu modül nedir

Unity paketinde, oyuncunun oyunu içinde çalışmayan her şey. İki grup var.

1. `Editor/` yalnızca Unity Editor'ün içinde çalışır (oyunu yaptığın program). **Ansekai > Export Scene...** menüsünü ekler. Bu menü açık sahnelerinin sabit collider'larını (Unity'nin görünmez fizik şekilleri) okur ve Ansekai'ye bir **world** (dünya) olarak gönderir. World, bir seviyenin kaydedilmiş sabit çarpışma şeklidir. Sunucu onu fizik ve hile önleme için kullanır, panelde Worlds sekmesinde görünür. Ayrıca Android derlemelerinde Internet iznini zorlar.
2. `tools~/` paketi yayınlayanlar için üç Python betiği içerir. Unity adı `~` ile biten klasörleri atlar, bu yüzden bunlar asla varlık olarak içe aktarılmaz.

Terimler: **Ansekai** = oyun backend'i. **main** = merkezi sunucu (hesaplar, API). **home** = bir oyunun yaşadığı sunucu (node). **deploy key** = bir oyuna ait, yazma izni olan gizli anahtar (panel, Settings > Deploy keys). **AnsekaiSync** / **AnsekaiIgnore** = paketin runtime kısmındaki bileşenler (bir GameObject'i eşler; bir nesneyi dışa aktarmanın dışında tutan işaret). **Native libraries** = Ansekai-Native reposundan gelen derlenmiş SDK çekirdeği.

## Sistemde nerede durur

```
 oyun geliştirici --menü--> SceneExport --> WorldFile --> bayt --> WorldUpload --HTTP--> main (bilet) -> home (world saklanır)
                              |  Runtime'dan okur: AnsekaiSync, AnsekaiIgnore, JsonValue, Vec3, Quat
 Unity (derleme)  --geri çağrı--> AndroidInternet
 yayıncılar / CI --> assemble.py --> make-meta.py ;  make-asset-store.py
```

Kim çağırır: Unity (menü öğesi, derleme geri çağrısı), geliştirici (tıklar), CI (`.github/workflows/release.yml` `assemble.py --require-all --check` çalıştırır; `ci.yml` `make-meta.py` çalıştırır ve hiçbir şeyin değişmediğini denetler). Neyi çağırır: Ansekai HTTP rotaları `POST /api/worlds/ticket` ve `POST /api/worlds/upload`, Unity Editor API'leri, `git`, `tar`, `typst` Python modülü.

## Dosyalar

| Dosya | Ne içerir | Nerede |
|---|---|---|
| `Editor/AndroidInternet.cs` | `forceInternetPermission` ayarlayan derleme adımı | [part-1](part-1.md#editorandroidinternetcs--android-derlemelerinde-internet-iznini-zorlar) |
| `Editor/World/SceneExport.cs` | dışa aktarma penceresi, `gather`, `add`, `add_mesh`, `add_terrain`, `unique_key` | [part-1](part-1.md#editorworldsceneexportcs--export-to-ansekai-penceresi) |
| `Editor/World/WorldFile.cs` | `WorldFile`, `Surface`, `Moving`: ikili "AWLD" dosyasını yazar, eksenleri çevirir | [part-1](part-1.md#editorworldworldfilecs--ikili-dünya-dosyasını-awld-yazar) |
| `Editor/World/WorldUpload.cs` | `WorldUpload.send`, `WorldUploadException`: iki HTTP çağrısı | [part-1](part-1.md#editorworldworlduploadcs--dosyayı-sunucuya-gönderir) |
| `Editor/Ansekai.Editor.asmdef` | assembly tanımı: ad `Ansekai.Editor`, yalnız Editor platformu, `Ansekai.Runtime`'a başvurur | (yalnız bu dosya, part'ta girişi yok) |
| `tools~/assemble.py` | `LIBRARIES`, `main`: native kütüphaneleri `Runtime/Plugins` içine kopyalar | [part-1](part-1.md#toolsassemblepy--native-kütüphaneleri-pakete-koyar) |
| `tools~/pin-native.py` | `main`: paketin native sürümünü özetleriyle `tools~/native.json`'a yazar | [part-1](part-1.md#toolspin-nativepy--paketin-native-sürümünü-yazar) |
| `tools~/make-asset-store.py` | `KEPT`, `PLAIN_IMPORTER`, `meta`, `main`: Asset Store klasörü | [part-1](part-1.md#toolsmake-asset-storepy--asset-store-klasörünü-oluşturur) |
| `tools~/make-meta.py` | `ROOTS`, `PLUGINS`, `LIBRARIES`, `plugin_importer`, `write`: eksik `.meta` dosyaları | [part-1](part-1.md#toolsmake-metapy--eksik-meta-dosyalarını-yazar) |

part-1'in diğer bölümleri: "Baştan sona nasıl çalışır", "Ayarlar, sabitler ve sınırlar", "Dikkat edilmesi gerekenler", "Nasıl değiştirilir".

## Temel kavramlar

- World: bir seviyenin sabit çarpışması, kilitli world olarak yüklenir; aynı ad tekrar gelirse sonraki sürüm olur.
- Sabit gövde ile hareket eden nesne: yalnızca yetkisi Server olan `AnsekaiSync` hareket eden nesne olur (bir anahtarla).
- Eksen çevirme: Unity sol elli, sunucu z'yi çevirir. Bunu yalnızca `WorldFile` yapar.
- Bilet (ticket): main kısa bir izin ve home'un adresini verir; dosya home'a gider.
- `.meta` guid'i: yolun md5'i, yani dosya taşınana kadar sabittir.

## Yeni gelen için okuma sırası

1. Bu README, sonra [part-1](part-1.md) içindeki "Bu bölüm nedir" ve ilk şema.
2. `WorldFile` (küçük, Unity kodu yok, testleri var).
3. `SceneExport`: önce `gather`, sonra `add`.
4. `WorldUpload`.
5. part-1'deki "Dikkat edilmesi gerekenler".
6. Akışlar, hatalar ve tarifler için [ARCHITECTURE.tr.md](../../arch/Editor/ARCHITECTURE.tr.md).
7. `tools~` betiklerine yalnızca paketi yayınlıyorsan bak.
