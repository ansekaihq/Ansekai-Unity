# unity-runtime (Ansekai-Unity'nin Runtime klasörü)

Klasör: `Ansekai/SDKs/unity/Runtime` (repo Ansekai-Unity). Ayrıntılar: [bölüm 1](part-1.md), [bölüm 2](part-2.md). Mimari: [ARCHITECTURE.tr.md](../../arch/Runtime/ARCHITECTURE.tr.md). İngilizce: [README.md](../../en/unity-runtime/README.md).

## Bu modül nedir

**Ansekai** bir oyun backend'idir (arka uç): oyunun için kiraladığın bir sunucu. Hesap, kayıt, dosya, ortak veri, sunucu kodu ve oda verir. **Tsunagi**, sunucunun altındaki io_uring ağ motorudur. **Kura** onun nesne deposudur. **Kumi**, **Luau** yazan görsel scripttir (Luau, sunucu kodunun çalıştığı küçük dildir).

Bu modül **Unity SDK runtime**'dır: Unity oyununun Ansekai ile konuşmak için kullandığı C# kodu. Basitçe: sahneye tek bir bileşen (`AnsekaiBehaviour`) koyarsın, sonra `client.data.set(...)`, `client.rooms.join(...)` gibi şeyler yazarsın. Modül bu çağrıları JSON'a çevirir, sunucuya giden bir yola verir ve sonra callback'lerini çalıştırır.

Karşılaşacağın proje kelimeleri:
- **main**: merkezi Ansekai sunucusu. **node**: ek bölgesel sunucu. **home**: bir odanın çalıştığı node.
- **room (oda)**: bir oyuncu grubu için sunucu kodunun çalıştırdığı bir maç ya da lobi.
- **plugin**: oyunun, client'ın adıyla çağırabildiği sunucu kodu.
- **loop**: zamanlayıcıyla çalışan sunucu kodu (client yalnızca etkisini görür).
- **world (dünya)**: bir odanın fizik sahnesi; Unity'den aktarılır, sunucu hareketleri kontrol etmek için kullanır.
- **sync**: AnsekaiSync; bir Unity nesnesini odanın her client'ında aynı nesne yapan, isteğe bağlı özellik.
- **Self packet**: native taşımanın mühürlü paketi; Unity kodu bunu hiç kurmaz, native kütüphane kurar.
- **poll**: her karede çağrılan tek fonksiyon. Biten çağrıların callback'leri yalnızca onun içinde çalışır.
- **backend** (`IBackend`): sunucuya giden bir yol. İki tane var: `NativeBackend` ve `WebGLBackend`.

## Sistemde nerede durur

```
 oyun kodun ----> AnsekaiBehaviour / AnsekaiClient   (bu modül)
                           |
          +----------------+------------------+
          v                                   v
   NativeBackend                        WebGLBackend + JsBridge
   P/Invoke -> libansekai (C/C++)       JS köprüsü -> Web SDK (@ansekai/web)
          |                                   |
          +----------------+------------------+
                           v
                  Ansekai main / node (ağ, TLS, protokoller)
```

- **Kim çağırır:** oyun kodun; Unity Editor dünya araçları (`Editor/World`) bazı dosyaları paylaşır; testler (bkz. [Tests~ dokümanı](../../arch/Tests/ARCHITECTURE.tr.md)) `Runtime/Core/**` dosyalarını doğrudan derler.
- **Ne çağırır:** native kütüphane `libansekai` (`Native.cs` ile) ya da tarayıcıda JavaScript köprüsü. Ağla kendisi konuşmaz. `Runtime/Core` klasörü `UnityEngine`'e bağlı değildir; yalnızca doğrudan `Runtime/` altındaki dosyalar bağlıdır.

## Dosya tablosu

| Dosya | Ne tutar | Nereden okunur |
|---|---|---|
| `Runtime/AnsekaiBehaviour.cs` | Unity bileşeni: client'ı oluşturur, her karede poll eder, yok eder; prefab listesini tutar | [bölüm 1](part-1.md#runtimeansekaibehaviourcs--clienta-sahip-olan-unity-bileşeni) |
| `Runtime/AnsekaiIgnore.cs` | Boş işaret; sahne aktarıcı bu nesneyi atlar | [bölüm 1](part-1.md#runtimeansekaiignorecs--işaret-bileşeni) |
| `Runtime/AnsekaiSync.cs` | Bir nesneyi odanın her client'ında aynı yapan bileşen (Player veya Server yetkisi) | [bölüm 1](part-1.md#runtimeansekaisynccs--bir-nesneyi-odanın-her-clientında-aynı-yapar) |
| `Runtime/AnsekaiUnityExtensions.cs` | Vector3/Quaternion ile çekirdek tipleri arası dönüşüm, sunucu eksenleri, cihaz dili | [bölüm 1](part-1.md#runtimeansekaiunityextensionscs--unity-tiplerinden-çekirdek-tiplere-ve-cihaz-dili) |
| `Runtime/Core/AnsekaiClient.cs` | Giriş noktası: backend'i ve sekiz modülü kurar; call, cancel, poll, protocol, Dispose | [bölüm 1](part-1.md#runtimecoreansekaiclientcs--çekirdeğin-giriş-noktası) |
| `Runtime/Core/AnsekaiLog.cs` | SDK hatalarının gittiği tek kanca (on_error) | [bölüm 1](part-1.md#runtimecoreansekailogcs--sdk-hatalarının-gittiği-yer) |
| `Runtime/Core/AnsekaiOptions.cs` | Bir client'ın başlangıç ayarları (url, oyun anahtarı, zaman aşımı, thread, TLS, depolama yolu) | [bölüm 1](part-1.md#runtimecoreansekaioptionscs--bir-clientın-başlangıç-ayarları) |
| `Runtime/Core/AnsekaiResult.cs` | Ham bir çağrının sonucu: durum, hata, gövde, protokol, byte'lar | [bölüm 1](part-1.md#runtimecoreansekairesultcs--ham-bir-çağrının-nasıl-bittiği) |
| `Runtime/Core/SessionFile.cs` | Oturumun durduğu dosya, her sunucu ve oyun için ayrı | [bölüm 1](part-1.md#runtimecoresessionfilecs--oturumun-durduğu-dosya) |
| `Runtime/Core/ErrorCodes.cs` | Hata kodu metinleri | [bölüm 1](part-1.md#runtimecoreerrorcodescs--hata-kodu-metinleri) |
| `Runtime/Core/JsonValue.cs` | Küçük JSON ağacı, okuyucu ve yazıcı | [bölüm 1](part-1.md#runtimecorejsonvaluecs--küçük-bir-json-kütüphanesi) |
| `Runtime/Core/Auth.cs` | Hesaplar, misafirler, Google, mail ile gelen kodlar, oturum olayları, giriş yapmış oyuncu | [bölüm 1](part-1.md#runtimecoreauthcs--hesaplar-ve-misafirler) |
| `Runtime/Core/Cache.cs` | Kaybolan değerler: sayaçlar, kilitler, kısa ömürlü ortak değerler | [bölüm 1](part-1.md#runtimecorecachecs--kaybolan-değerler) |
| `Runtime/Core/Content.cs` | Dile göre metinler ve uzak yapılandırma | [bölüm 1](part-1.md#runtimecorecontentcs--metinler-ve-uzak-yapılandırma) |
| `Runtime/Core/Data.cs` | Player Data: giriş yapmış oyuncunun kayıtları | [bölüm 1](part-1.md#runtimecoredatacs--player-data) |
| `Runtime/Core/AsyncCalls.cs` | Her çağrının Task ikizleri (`*_async`) | [bölüm 1](part-1.md#runtimecoreasynccallscs--her-çağrının-task-sürümleri) |
| `Runtime/Core/IBackend.cs` | Sunucuya giden her yolun uygulaması gereken arayüz | [bölüm 1](part-1.md#runtimecoreibackendcs--sunucuya-giden-bir-yolun-yapması-gerekenler) |
| `Runtime/Core/JsBridge.cs` | JavaScript'e WebGL yolu (tarayıcı tarafının DllImport'u) | [bölüm 1](part-1.md#runtimecorejsbridgecs--javascripte-webgl-yolu) |
| `Runtime/Core/MonoPInvokeCallbackAttribute.cs` | IL2CPP yardımcı özniteliği | [bölüm 1](part-1.md#runtimecoremonopinvokecallbackattributecs--il2cpp-yardımcısı) |
| `Runtime/Core/Native.cs` | libansekai için P/Invoke bildirimleri, struct'lar ve delegate'ler | [bölüm 1](part-1.md#runtimecorenativecs--libansekai-içine-pinvoke) |
| `Runtime/Core/NativeBackend.cs` | Native SDK'ya giden yol: token'lar, kilit, dinleyiciler, odalar, sync, aktarımlar | [bölüm 2](part-2.md#runtimecorenativebackendcs--native-sdkya-giden-yol-webgl-dışındaki-her-şey) |
| `Runtime/Core/Player.cs` | Giriş yapmış oyuncu | [bölüm 2](part-2.md#runtimecoreplayercs--giriş-yapmış-oyuncu) |
| `Runtime/Core/Plugins.cs` | Plugins modülü: sunucu kodunu adıyla çağırır | [bölüm 2](part-2.md#runtimecorepluginscs--plugins-modülü) |
| `Runtime/Core/Realtime.cs` | Realtime Database modülü ve tipleri | [bölüm 2](part-2.md#runtimecorerealtimecs--realtime-database-modülü) |
| `Runtime/Core/Reply.cs` | Reply<T> ve ortak yardımcılar Calls.send / Calls.wait | [bölüm 2](part-2.md#runtimecorereplycs--cevap-tipi-ve-ortak-çağrı-yardımcıları) |
| `Runtime/Core/Room.cs` | Katılınmış tek bir oda: send, input, leave, zaman, durum | [bölüm 2](part-2.md#runtimecoreroomcs--katılınmış-tek-bir-oda) |
| `Runtime/Core/RoomTypes.cs` | Odalar için veri tipleri (bağlantı, bilgi, bölgeler, olaylar) | [bölüm 2](part-2.md#runtimecoreroomtypescs--odalar-için-veri-tipleri) |
| `Runtime/Core/Rooms.cs` | Rooms modülü: eşleştir, oluştur, bul, katıl, atama dinleyicisi | [bölüm 2](part-2.md#runtimecoreroomscs--rooms-modülü) |
| `Runtime/Core/SdkInfo.cs` | SDK adı "unity" | [bölüm 2](part-2.md#runtimecoresdkinfocs) |
| `Runtime/Core/SessionChange.cs` | Oturum değişikliği olayı ve nedenleri | [bölüm 2](part-2.md#runtimecoresessionchangecs) |
| `Runtime/Core/Storage.cs` | Storage modülü: oyuncunun dosyaları ve klasörleri, yükleme ve indirme | [bölüm 2](part-2.md#runtimecorestoragecs--storage-modülü-giriş-yapmış-oyuncunun-dosyaları) |
| `Runtime/Core/Sync.cs` | Senkron nesnelerin veri tipleri (şekil, Quat, ayarlar, poz) | [bölüm 2](part-2.md#runtimecoresynccs--senkronize-nesnelerin-veri-tipleri) |
| `Runtime/Core/Timeline.cs` | Başkalarını çizmek için snapshot'ları akıcı harmanlar | [bölüm 2](part-2.md#runtimecoretimelinecs--snapshotların-akıcı-harmanlanması) |
| `Runtime/Core/Utf8.cs` | Native bellekle UTF-8 metin alışverişi | [bölüm 2](part-2.md#runtimecoreutf8cs) |
| `Runtime/Core/Vec3.cs` | Unity'ye bağlı olmayan düz 3B vektör | [bölüm 2](part-2.md#runtimecorevec3cs) |
| `Runtime/Core/WebBridge.cs` | IWebBridge: WebGLBackend'in altındaki arayüz | [bölüm 2](part-2.md#runtimecorewebbridgecs) |
| `Runtime/Core/WebGLBackend.cs` | WebGL derlemelerinin yolu: Web SDK'ya JSON komutları | [bölüm 2](part-2.md#runtimecorewebglbackendcs--webgl-derlemeleri-için-yol) |
| `Runtime/SyncRoom.cs` | Bir odanın senkron nesneleri (Unity tarafı) | [bölüm 2](part-2.md#runtimesyncroomcs--bir-odanın-senkronize-nesneleri-unity-tarafı) |

## Ana kavramlar

1. **Çağrılar bloklamaz.** Çağrı hemen bir istek id'si döner; callback sonra, poll eden thread'de `poll` içinde çalışır. Id 0, çağrının başlayamadığı anlamına gelir; callback sonraki poll'da `cannot_start` ile çalışır.
2. **Tek genel çağrı.** Her modül metodu bir JSON metni kurar ve `IBackend.call("data.set", json, done)` çağırır. Yeni bir sunucu metodu için genelde backend değişmez.
3. **Nesne değil token.** Native kod hiçbir C# nesnesini tutmaz. `NativeBackend` callback'leri bir sözlükte saklar, native koda bir sayı (token) verir.
4. **İki yol, tek davranış.** `NativeBackend` (WebGL dışı her platform) ve `WebGLBackend` aynı sonuçları ve aynı hata kodlarını verir.
5. **Sunucu eksenleri.** Senkron nesneler ve world sunucunun eksenlerini kullanır (z ters). Oda mesajları Unity eksenlerinde kalır.
6. **Task ikizleri.** `AsyncCalls.cs` `*_async` sürümleri ekler. Poll eden thread'de asla `Wait()` ya da `.Result` kullanma.
7. **Tembel client.** `AnsekaiBehaviour.client` ilk kullanımda oluşur; `Update` yalnızca var olan client'ı poll eder.

## Yeni gelen için okuma sırası

1. Bölüm 1, "Bu bölüm nedir" ve "Baştan sona nasıl çalışır".
2. `AnsekaiBehaviour.cs`, `AnsekaiClient.cs`, `AnsekaiOptions.cs`, `AnsekaiResult.cs`, `ErrorCodes.cs` (bölüm 1).
3. `JsonValue.cs`, sonra basit bir modül: `Data.cs` ve `Auth.cs` (bölüm 1).
4. `IBackend.cs`, sonra bölüm 2'den `Reply.cs` (`Calls.send`).
5. `Native.cs` ve `NativeBackend.cs`: token'lar, kilit, `poll` (bölüm 1 ve 2). Sonra `WebGLBackend.cs`'e göz at.
6. `Rooms.cs`, `Room.cs`, `RoomTypes.cs` (bölüm 2).
7. En son `AnsekaiSync.cs`, `SyncRoom.cs`, `Sync.cs`, `Timeline.cs`: en zor olanlar bunlar.
8. Sonra iki bölümdeki "Isıran şeyler" ve "Nasıl değiştirilir" kısımları ve [ARCHITECTURE.tr.md](../../arch/Runtime/ARCHITECTURE.tr.md).
