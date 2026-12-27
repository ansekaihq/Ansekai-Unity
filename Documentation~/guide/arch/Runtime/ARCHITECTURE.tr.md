# Mimari: unity-runtime (Ansekai-Unity'nin Runtime klasörü)

İndeks: [README](../../tr/unity-runtime/README.md). Ayrıntılar: [bölüm 1](../../tr/unity-runtime/part-1.md), [bölüm 2](../../tr/unity-runtime/part-2.md). İngilizce: [ARCHITECTURE.md](ARCHITECTURE.md).

Klasör, Unity SDK reposunda (Ansekai-Unity) `Ansekai/SDKs/unity/Runtime`'dır. Kelimeler: **Ansekai** = oyun backend'i; **main** = merkezi sunucu; **node** = ek bölgesel sunucu; **home** = bir odanın çalıştığı node; **room (oda)** = çalışan tek bir maç; **plugin** = client'ın çağırabildiği sunucu tarafı script; **Kumi** = **Luau** yazan görsel script; **Tsunagi** = io_uring ağ motoru; **Kura** = nesne deposu; **world (dünya)** = sunucunun hareketleri kontrol ettiği aktarılmış fizik sahnesi; **sync** = AnsekaiSync; **poll** = callback'leri çalıştıran, her karede çağrılan fonksiyon.

## 1. Parçalar ve nasıl konuşurlar

```
 oyun kodu
    |
    v
 AnsekaiBehaviour  (Unity bileşeni, Runtime/)           AnsekaiSync  <---->  SyncRoom (Runtime/)
    | kurar (tembel) | Update: poll()                       |  LateUpdate           ^ rooms.on_join += SyncRoom.attach
    v                v                                      v                       |
 AnsekaiClient (Core) ---- modüller: auth data realtime cache content plugins storage rooms
    |                         |  JsonValue parametreleri kurar
    |                         v
    |                   Calls.send<T> (Reply.cs) / AsyncCalls (Task ikizleri)
    v
 IBackend.call(method, json, done) -> istek id'si
    |
    +-- NativeBackend (WebGL dışı) --P/Invoke (Native.cs)--> libansekai (C) --> ağ, kendi thread'leri
    |
    +-- WebGLBackend (WebGL oyuncu) --IWebBridge/JsBridge--> JavaScript --> Web SDK --> ağ
```

Katmanlar:
1. **Unity katmanı** (`Runtime/*.cs`): `AnsekaiBehaviour`, `AnsekaiIgnore`, `AnsekaiSync`, `AnsekaiUnityExtensions`, `SyncRoom`. `UnityEngine`'i yalnızca bunlar kullanır.
2. **Core** (`Runtime/Core`): düz C#, Unity'ye bağlı değil. Client, modüller, JSON, veri tipleri.
3. **Yollar** (`IBackend` ve iki uygulaması). Modül kodu hangi yolu kullandığını bilmez. `AnsekaiClient.make_backend` derleme zamanında seçer: `#if UNITY_WEBGL && !UNITY_EDITOR` ise `WebGLBackend(new JsBridge(), options)`, değilse `NativeBackend(options, SdkInfo.kName)`.
4. **Native/Web SDK** (bu klasörün dışında): ağı, TLS'i ve protokolleri yapar.

Kim kimi çağırır (kodda kontrol edildi):
- `AnsekaiBehaviour.make_client` -> `new AnsekaiClient(options)` ve `rooms.on_join += SyncRoom.attach` aboneliği.
- `AnsekaiClient` kurucusu -> `make_backend`, 8 modülü kurar, `backend_.set_session_listener(auth.raise)` çağırır.
- Modüller -> `Calls.send(backend_, "module.method", params, read, done)`.
- `SyncRoom` -> `AnsekaiBehaviour.player_id`, `AnsekaiBehaviour.find_prefab`, `AnsekaiSync.placed`, `AnsekaiSync.become_copy`.

## 2. Ana veri akışları

### 2.1 Normal bir çağrı, örneğin `data.set`

```
oyun        Data.set          Calls.send         NativeBackend            libansekai        sunucu
 |  set(k,v,done)  |               |                  |                      |               |
 |---------------->| JsonValue     |                  |                      |               |
 |                 |-------------->| backend.call --> begin():               |               |
 |                 |               |                  | kilit; token=++next; |               |
 |                 |               |                  | pending_[token]=done |               |
 |                 |               |                  | ansekai_data_set(.., token)--------> |-- istek ---->
 |<--- istek id'si (ulong) --------|<-----------------|                      |               |
 ... kareler geçer, hiçbir şey bloklanmaz ...                                 |<-- cevap -----|
 |  Update -> client.poll -> ansekai_poll(client_) ---------------------------> on_result(token, result) çalışır
 |                                   on_result: kilit, pending_[token]'ı sil, metin/byte'ları kopyala
 |                                   run(done, AnsekaiResult)   (istisnalar yakalanır, AnsekaiLog.on_error)
 |<-- done(Reply<T>)  (Calls.send gövdeyi çözdü, read() değeri üretti) -----------------------|
```

Çağrı başlayamazsa (native fonksiyon istek 0 döner), `begin` token'ı siler ve `done`'ı `not_started_` listesine koyar. Sonraki `poll` onu durum 0 ve `cannot_start` ile çalıştırır.

### 2.2 Oturum olayları

`AnsekaiClient`, `auth.raise`'ı oturum dinleyicisi olarak kaydeder. Native kütüphane `SignedIn`, `SignedOut`, `SessionEnded` (sunucu bitirdi: `not_signed_in` ya da `token_expired`) ve `Upgraded` (misafir e-posta ya da Google aldı, ya da oyuncu e-postasını doğruladı veya değiştirdi, ve aynı oyuncu kaldı) olaylarını bildirir; `SessionReason` 1 ile 4, numaralar native SDK ile aynı olmalı. `NativeBackend.on_session` dinleyiciyi token ile bulur ve `poll` içinde çağırır; `Auth.on_session` tetiklenir; `Auth.player` güncellenir.

### 2.3 Bir oda

```
Rooms.join(id, binary) --NativeBackend.join--> handle (sayı) hemen
   |  Room kurulur, rooms.on_join tetiklenir --> SyncRoom.attach(room)  (ilk olaydan önce)
   v
poll -> on_room_event(token, event) -> Room.raise -> joined/ended günceller -> on_event
                                                         |-> SyncRoom.heard (spawn, despawn, durum, world...)
Room.leave: hemen ended işaretler; NativeBackend.room_leave dinleyiciyi hemen siler
```

`Rooms.match` ve `on_assigned` eşleştirme servisini kullanır: dinleyici varken `Rooms.on_assigned` yaklaşık 2 saniyede bir yeniden sorar.

### 2.4 Senkron bir nesne (AnsekaiSync)

```
Kendi oyuncu nesnesi (Authority.Player)               Diğer client
 LateUpdate: spawn(room) bir kez (hata olursa 5 sn sonra)  SyncRoom.heard(spawn olayı)
  -> room.sync_spawn(options()) ----- sunucu ----->        make(): Synced Prefabs -> Instantiate
 her kare: room.sync_move(poz, hız) -------------->        AnsekaiSync.become_copy
                                                           LateUpdate: draw() <- snapshot'ların Timeline harmanı,
 sunucu hareketi kontrol eder (duvar, hız, basamak)        delay_ = oda saatinden 0.1 sn geride
   kötüyse -> düzeltme olayı -> AnsekaiSync.correct -> on_corrected

Server yetkili nesne (sahnede durur, key_): world gelir -> SyncRoom anahtarla bulur (placed)
  dokunulunca tutulur: send_held() Unity fizik hareketlerini yollar; sunucu yine kontrol eder
```

Ağdaki tüm konumlar sunucu eksenindedir (z ters). `to_server_axes` / `from_server_axes` ile çevir.

## 3. Durum ve nerede durduğu

| Durum | Nerede | Ömrü |
|---|---|---|
| Client, `AnsekaiBehaviour.client_` | Bellek, her behaviour için bir tane | İlk kullanımdan `OnDestroy`'a |
| `current_` (en yeni behaviour), `placed_` (anahtarla server nesneleri) | Statik bellek | Domain reload'a kadar; `close_last_run` Play başında SyncRoom tarafını temizler |
| `NativeBackend` statikleri: `pending_`, dinleyici sözlükleri, `next_token_`, `open_`, `lock_` | Statik bellek | İşlemdeki tüm native client'lar ortak kullanır |
| Backend başına: `tokens_`, `subscriptions_`, `rooms_`, `not_started_`, `client_` işaretçisi | Bellek | `Dispose`'a kadar |
| Oturum (giriş) | Her sunucu ve oyun için bir dosya: `Application.persistentDataPath/ansekai-<16 hex>.json` (`SessionFile`, `AnsekaiOptions.storage_path`), native kütüphane yalnızca makinenin kullanıcısı için yazar; WebGL derlemesinde sayfanın `localStorage`'ı; `memory_only` ile bellek | Çalıştırmalar arası |
| Player Data, Realtime, Cache, Storage, odalar | Sunucuda (main/node), bu modülde asla | Sunucu tarafı |
| Oda saati, snapshot'lar | `Room` / native kütüphane / `Timeline` (1 sn snapshot) | Oda yaşadıkça |
| Veritabanı | Burada yok | - |

## 4. Thread'ler ve kilitler

- Oyun thread'i (`poll` çağıran), tüm callback'leri çalıştırır. Native kütüphane ağı kendi thread'lerinde yapar (`AnsekaiOptions.threads`, varsayılan 3) ve yalnızca kuyruğunu doldurur; callback'ler o thread'lerde çalışmaz (`ansekai_poll` içinde çalışır).
- `NativeBackend.lock_` tek bir statik kilittir. `pending_`, dinleyici sözlükleri, `tokens_`, `open_`, `not_started_`, `next_token_` onunla korunur. Oyunun callback'leri kilidin DIŞINDA çalışır (`on_result` kaydı kilit altında siler, sonra `run` çağırır). Böylece yeni çağrı yapan bir callback kilitlenmez.
- Native delegate'ler statik readonly alanlarda tutulur (`callback_`, `session_callback_`, ...); çöp toplayıcı onları asla boşaltmaz; her native callback IL2CPP için `[MonoPInvokeCallback]` taşır.
- `NativeBackend` içindeki `position_`, `rotation_`, `velocity_` dizileri `sync_move`/`sync_sample` tarafından paylaşılır: yalnızca ana thread.
- `AnsekaiBehaviour.client` ve Unity kodunun tamamı: yalnızca ana thread. `WebGLBackend`'de kilit yok: tarayıcı derlemesi tek thread'lidir.
- Task ikizleri `poll` içinde tamamlanır; poll eden thread'de `Wait`/`Result` ile beklemek kilitlenir.

## 5. Nasıl bozulur ve nasıl toparlanır

| Hata | Ne olur |
|---|---|
| url ya da oyun anahtarı boş | `NativeBackend` / `WebGLBackend` kurucusu `ArgumentException` fırlatır ("the url and the game key are needed") |
| Çağrı başlayamaz | İstek id'si 0; callback sonraki poll'da `cannot_start` ile |
| Ağ yok / cevap yok | Durum 0 olan `AnsekaiResult`: hiçbir sunucu çağrıyı çalıştırmadıysa `network_error`, gittiyse ve cevaptan önce bağlantı koptuysa `connection_lost`, çalışmış olabilir; ayrıca `timeout_ms` (varsayılan 10000) sonra `timeout`, `certificate_error`, `tls_error` |
| İptal | `cancel(request)` -> callback `aborted` ile; Task için: token çağrıyı iptal eder; `closed` olayı bekleyen Task'ları iptal eder |
| Callback istisna fırlatır | `run` içinde yakalanır, `AnsekaiLog.on_error`'a gider (Unity'de Debug.LogError); diğer callback'ler devam eder |
| Hız sınırı | `rate_limited`, `AnsekaiResult` içinde `retry_after` saniye |
| Token bitti | `token_expired`, `SessionEnded` değişikliği olarak gelir (oyuncu null olur); native kütüphanenin önce token yenileyip yenilemediği: (belirsiz: bu klasörde yok) |
| `Dispose` / `OnDestroy` | `ansekai_destroy`, bekleyen callback'ler ÇALIŞTIRILMADAN atılır; token'lar silinir; `closed` tetiklenir. Bir callback içinde native client poll bitince gider |
| Editor'de domain reload'suz Play | `close_last_run` açık her native client'ı kapatır (`NativeBackend.close_all`) ve `SyncRoom`'u temizler |
| Senkron spawn başarısız | Uyarı yazılır, 5 sn sonra yeniden denenir; `sync_needs_binary` odanın binary olmadan girildiği anlamına gelir |
| Sunucu hareketi reddeder | Düzeltme olayı: `AnsekaiSync.correct` nesneyi geri koyar, `on_corrected` tetiklenir |
| Odadan çıkıldı | `Room.leave` ended işaretler; geç gelen olaylar sessizce atılır (token yok) |
| Aktarım durdu | Durdurulan indirme kaldığı yerden devam eder (`StorageTests`) |
| Oda/bağlantı yeniden bağlanması | (belirsiz: native/Web SDK içinde yapılır, bu klasörde değil) |

## 6. Güvenlik sınırları

- Client sonuçlar için sunucuya güvenir, ama sunucu client'a asla güvenmez: sync hareketlerini sunucu kontrol eder (duvar, hız, basamak) ve düzeltir; bu modül yalnızca poz gönderir. Bir prefab'ın kontrol edildiği şekil ve hız odanın şablonundadır, bu modülün onlar için gönderdikleri yalnızca Ansekai 1.18'e kadarki sunucularda sayılır.
- Nesnelerinin prefab adını diğer oyuncular söyler: yalnızca Synced Prefabs'taki, üzerinde `AnsekaiSync` olan bir prefab üretilir ve bir oda en fazla 16 başka ad için uyarır.
- Taşıma güvenliği (TLS, post-kuantum anahtar değişimi, mühürlü Self packet'ler) native/Web SDK'da yaşar. Bu modül `insecure_tls`'i iletir; o yalnızca localhost / 127.x için kontrolleri atlar, uzak sunucuya ulaşamaz. `AnsekaiOptions` içinde `ca_pem` verilebilir.
- Neyi kontrol eder: `url`/`game_key` boş değil; `AnsekaiClient.call` içinde `method` ve `done` null değil; boş id için `Rooms.join` null döner; params JSON nesnesi olmalı, yoksa `cannot_start`.
- Dışarıdan neyi çözer: sunucu gövdelerini `JsonValue.try_parse` ile (JSON olmayan metinde istisna yerine null döner; olmayan yol null okunur; 300 seviyeden derin metin reddedilir). JSON sayıları double olduğu için büyük 64 bit sayılar 2^53 üstünde hassasiyet kaybeder.
- Oyun anahtarı oyunu tanıtır; sahnede (`game_key_`) ve dolayısıyla derlemede durur (gizli mi: belirsiz, herkese açık say).
- Native metin ve byte'lar callback dönmeden kopyalanır; sonrasında hiçbir işaretçi tutulmaz.
- Tarayıcı derlemesi `upload_file`/`download_file` kullanamaz (disk yok).

## 7. Performans sınırları

- Karede bir poll yeter. Her çağrı bir sözlük girdisi ve bir kilit maliyeti taşır.
- `AnsekaiOptions.timeout_ms` 10000, `threads` 3 (aynı anda ağda bekleyen çağrı).
- `AnsekaiSync.data` en fazla 1 KB; hareket duruyorken bile her karede gönderilir (kaybolan düzeltme yeniden gelsin diye).
- `Timeline` 1 sn snapshot tutar (en yeni ikisi her zaman kalır). Çizim gecikmesi 0.1 sn (`delay_`).
- `CacheOptions.ttl` en fazla 30 gün. WebGL indirmesi 1 MB'lık parçalarla sayılır.
- `Rooms.on_assigned` yoklaması: 2 sn'de bir.
- Mesaj ve nesne boyut sınırları: (belirsiz: sunucu belirler, bu klasörde yok).

## 8. Nasıl test edilir

Testler `Ansekai/SDKs/unity/Tests~` içindedir (bkz. [Tests~ mimarisi](../Tests/ARCHITECTURE.tr.md)). `Tests~/Core.Tests`, `Runtime/Core/**` dosyalarını xunit ile derler; testlerin çoğu gerçek bir sunucuya karşı çalışır:
- `JsonTests.cs` (JsonValue), `TimelineTests.cs` (Timeline), `SdkInfoTests.cs` (`SdkInfo.kName`), `WorldTests.cs` (world dosyası, Editor tarafı).
- `ClientTests.cs` (sürüm, url/anahtar şart, poll'da ağ hatası, callback'ler poll thread'inde), `AsyncTests.cs` (Task ikizleri, iptal), `AuthTests.cs`, `ModuleTests.cs` (content, data, cache, plugin), `StorageTests.cs` (byte'lar, dosyalar, ilerleme, devam), `RoomTests.cs`, `SyncTests.cs`.
- `WebGLTests.cs` + `WebHost.cs`: `WebGLBackend`'i Node üzerinden Web SDK'ya karşı çalıştırır; iki yolun uyumunu kontrol eder.
- `Tests~/Sample.Check`, `AnsekaiBehaviour`, `AnsekaiSync`, uzantıları ve `SyncRoom`'u `UnityStubs.cs`'e karşı derler; Unity tarafı dosyalar en azından derlendiği görülür.
- Görebildiğim kadarıyla otomatik testlerin kapsamadığı: `AnsekaiSync`'in gerçek bir sahnedeki Unity'ye özgü davranışı (belirsiz).

## 9. Nasıl eklenir / değiştirilir

1. **Var olan modüle yeni çağrı** (diyelim `Data.rename`): `Core/Data.cs` içine metodu ekle: `JsonValue` nesnesi kur, `Calls.send(backend_, "data.rename", params, read, done)`. `Core/AsyncCalls.cs` içine `rename_async` ekle (aynı partial class). Metot adı sunucuda ve native SDK'da bulunmalı. `ModuleTests.cs`'e test ekle. `CHANGELOG.md`'de Unreleased altına satır ekle.
2. **Yeni modül**: `Core/` içinde, `IBackend` alan internal kurucusu olan bir `partial class` dosyası; `AnsekaiClient`'a bir özellik ve kurulum satırı; `AsyncCalls.cs`'e ikizler.
3. **Yeni native fonksiyon**: `Core/Native.cs`'e `[DllImport]` (struct'lar `ansekai.h` ile aynı kalsın), `IBackend`'e metot, `NativeBackend`'de uygula (`with_text` + `begin`) ve `WebGLBackend`'de (`ask` ile komut, ayrıca `WebGL~` altındaki JavaScript köprüsünde işleyici).
4. **Yeni hata kodu**: `Core/ErrorCodes.cs` içine `const string`, sunucu/SDK'nın tam metniyle.
5. **Yeni oda olayı türü**: `RoomEventType`'a değer (native ile aynı numara), `joined`/`ended`'ı değiştiriyorsa `Room.raise`'da işle, senkron nesnelerle ilgiliyse `SyncRoom.heard`'a case ekle.
6. **Yeni senkron nesne ayarı**: `SyncOptions`'a alan (`Core/Sync.cs`), `NativeBackend.sync_spawn` ve `Native.SyncOptions` içinde kopyala, `WebGLBackend.sync_spawn` JSON'unda da; `AnsekaiSync.options` içinde oku.
7. **Yeni oturum/realtime olay alanı**: `SessionChange` / `RealtimeChange`'e alan; `NativeBackend.on_session` / `on_change` ve `WebGLBackend.dispatch` içinde oku.
8. **Bileşene yeni ayar**: `AnsekaiBehaviour`'a `[SerializeField]`, `make_client`'ta ilet, native ister ise `AnsekaiOptions` ve `Native.Options`/`NativeBackend`'e ekle.
9. **Yeni cihaz dili**: `AnsekaiUnityExtensions.cs` içindeki `kLanguages`'a girdi.
10. Her değişiklikten sonra: Core testlerini ve Sample.Check derlemesini çalıştır; `Core` altına asla Unity tipi ekleme.
