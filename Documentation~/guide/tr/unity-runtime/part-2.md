# unity-runtime — bölüm 2: backend'ler, modül sınıfları, odalar ve senkronize nesneler

## Bu bölüm ne anlatıyor

Bu bölüm, Unity SDK çalışma zamanının (runtime) ikinci yarısını anlatır (Ansekai-Unity paketinin `ansekai` C# ad alanı, namespace). Önce birkaç kelime. **Ansekai**, oyun backend platformudur: oyuna hesaplar, ortak bir veritabanı, dosyalar, plugin'ler ve odalar sağlar. Bir **oyun**, **main** adlı bir sunucuyla (merkezi sunucu) ya da bir **node** ile (ek bölgesel sunucu) konuşur. **Oda** (room), sunucudaki kodun bir oyuncu grubu için çalıştırdığı küçük bir canlı maç, lobi ya da dünyadır. **Plugin**, oyuncuların değiştiremediği sunucu kodudur (Luau betiği). **Realtime Database**, paylaşılan JSON değerlerinden oluşan bir ağaçtır. **Poll**, oyunun her karede bir kez çağırdığı fonksiyondur; SDK bununla biten işlerin callback'lerini çalıştırır. **Sync** (AnsekaiSync), hareket eden nesneleri oyuncular arasında kopyalayan özelliktir. **Tsunagi** sunucunun io_uring ağ motorudur, **Kura** ise nesne deposudur (object store); istemci bunlarla doğrudan konuşmaz, yalnızca sunucuyla konuşur.

Buradaki dosyalar üç türdendir. (1) İki "backend": `NativeBackend.cs` (WebGL dışındaki her platform için native C++ SDK'yı P/Invoke ile kullanır) ve `WebGLBackend.cs` (tarayıcıda Web SDK'yı bir JavaScript köprüsü üzerinden kullanır). İkisi de dahili `IBackend` arayüzünü (1. bölümde listelenmiştir) uygular ve oyuna aynı davranışı verir: bir çağrı hemen başlar, callback'i ise daha sonra, `poll` içinde, poll yapan thread üzerinde çalışır. (2) Oyunun kullandığı "modül" sınıfları: `Player`, `Plugins`, `Realtime`, `Reply`/`Calls`, `Room`, `Rooms`, `Storage` ve küçük veri tipleri (`RoomTypes`, `SessionChange`, `Sync`, `Vec3`, `Timeline`, `Utf8`, `SdkInfo`, `WebBridge`). (3) `SyncRoom.cs`, buradaki Unity'ye bağımlı tek dosya: bir odanın senkronize nesnelerini tutar ve diğer oyuncuların nesnelerinin kopyalarını üretir.

`Core` klasöründe `UnityEngine` referansı yoktur (`Vec3.cs` içindeki yorum bunu söyler). Unity tiplerini yalnızca `Runtime/` içindeki `SyncRoom.cs` kullanır.

## Baştan sona nasıl çalışır

```
game code
  |  client.realtime.get(...)            client.rooms.join(...)
  v                                           v
Realtime / Storage / Plugins / Rooms      Rooms.join -> Room
  |  Calls.send(backend, "method", json)      |
  v                                           v
IBackend  ---- NativeBackend (native lib, P/Invoke, tokens)
          \--- WebGLBackend (JS bridge, JSON commands)
  |
  v   (later, every frame)
poll() -> callback runs -> Reply<T> / RoomEvent / RealtimeChange / SessionChange
```

`realtime.get` gibi normal bir çağrının adım adım akışı:

1. Modül (örneğin `Realtime.get`) parametrelerden bir JSON nesnesi kurar ve `Calls.send(backend, "realtime.get", params, read, done)` çağırır.
2. `Calls.send`, `done` değerinin null olmadığını kontrol eder ve `backend.call(method, json, ...)` çağırır. Backend çağrıya bir numara (token) verir, çağrıyı başlatır ve bir istek kimliği (request id) döndürür (0, başlatılamadı demektir).
3. Daha sonra oyun `poll` çağırır. Backend biten callback'leri çalıştırır. `Calls.send`'in iç callback'i gövdeyi (body) ayrıştırır, JSON'u tipli değere çeviren `read` fonksiyonunu çalıştırır (yalnızca çağrı başarılıysa) ve `done(new Reply<T>(answer, value))` çağırır.

Bir oda için: `Rooms.join` backend'den katılmasını ister, hemen bir handle (sayı) alır, bir `Room` kurar, sonra `on_join` olayını çağırır; böylece `AnsekaiBehaviour` ilk olaydan önce bir `SyncRoom` bağlayabilir. Sonraki olaylar `poll` ile `Room.raise` içine gelir; bu fonksiyon `joined` ve `ended` değerlerini günceller ve `on_event` olayını tetikler. `SyncRoom.heard`, `on_event` dinleyicilerinden biridir.

Neden token kullanılır (NativeBackend): native kod hiçbir zaman yönetilen (managed) bir C# nesnesi tutmamalıdır, çünkü çöp toplayıcı (garbage collector) onu taşıyabilir ya da serbest bırakabilir. Bu yüzden C# callback'i bir sözlükte (dictionary) tutar ve native koda yalnızca bir sayı verir. Native taraf callback içinde bu sayıyı geri verir ve C# callback'i sözlükten bulur.

## Dosyalar

### `Runtime/Core/NativeBackend.cs` — native SDK'ya giden yol (WebGL dışındaki her şey)

Dosyanın tamamı `#if !(UNITY_WEBGL && !UNITY_EDITOR)` içindedir: WebGL derlemesi bu dosyayı derlemez. `NativeBackend` sınıfı `internal sealed`'dır ve `IBackend` uygular. Native kütüphanenin her callback'i `poll` üzerinden, poll yapan thread'de gelir. Statik alanlar tüm istemciler tarafından paylaşılır: `pending_` (token -> `Pending`), `lock_` (tüm sözlükler için tek kilit), `next_token_` (kilit altında `++` ile artan sayaç), `session_listeners_`, `change_listeners_`, `room_listeners_`, `assigned_listeners_` (token -> oyun callback'i) ve `open_` (açık olan her istemci). Statik delegate alanları `callback_`, `session_callback_`, `change_callback_`, `room_callback_`, `assigned_callback_`, native kütüphanenin çağırdığı delegate'leri tutar. Native kod işaretçiyi (pointer) hâlâ tutarken çöp toplayıcı bunları serbest bırakmasın diye alanlarda saklanırlar. Örnek (instance) alanları: `tokens_` (bu istemcinin bekleyen çağrılarının token'ları), `subscriptions_` ve `rooms_` (native id -> token), `assigned_token_`, `session_token_`, `not_started_` (başlatılamayan çağrıların callback'leri), `client_` (native istemci işaretçisi; kapandıktan sonra `IntPtr.Zero`).

#### `NativeBackend(AnsekaiOptions options, string sdk)` (kurucu, constructor)
Native istemciyi oluşturur. Bir `Native.Options` struct'ını doldurur (`ansekai_options_init` varsayılanları ayarladıktan sonra): `timeout_ms`, `threads`, `insecure_tls` (1 ya da 0 olarak) ve `Utf8.alloc` ile UTF-8'e çevrilen `url`, `game_key`, `storage_path`, `ca_pem`, `sdk` metinleri (`memory_only` ile `storage_path` verilmez). `ansekai_create` çağırır ve tüm metinleri bir `finally` içinde serbest bırakır (native SDK tuttuğu şeyleri kopyalar). Sonuç sıfırsa `ArgumentException("the url and the game key are needed")` fırlatır. Başarılı olursa kilit altında kendini `open_` listesine ekler. `AnsekaiClient.make_backend` tarafından `SdkInfo.kName` ("unity") ile çağrılır.

#### `close_all()` (internal static)
`open_` listesini kilit altında kopyalar, sonra her istemciyi dispose eder. Neden: domain reload olmadan Play Mode'a girmek statik veriyi korur; bu yüzden önceki çalıştırmanın açık bıraktığı bir istemci hâlâ thread'leri ve callback'leri tutuyor olurdu. Başlangıçta `AnsekaiBehaviour` tarafından çağrılır (bkz. bölüm 1).

#### `native_version()` (public static) ve `version()`
Native kütüphanenin sürüm metnini `ansekai_version` ile `Utf8.read` üzerinden okur. `version()`, aynısını döndüren `IBackend` metodudur.

#### `Pending` (private sealed class)
Bir çağrının beklediği şey: `done` (oyunun callback'i) ve `bytes` (cevap, bütün olarak bir byte dizisine kopyalanması gereken bir dosya gövdesiyse true).

#### `begin(done, bytes, start)` (private)
Her çağrının kalbi. Kilit altında yeni bir token üretir, `pending_` içine bir `Pending` koyar ve token'ı `tokens_` listesine ekler. Sonra `start((IntPtr)token)` çalıştırır; bu native çağrıdır. Bu 0 döndürürse (başlatılamadı) token'ı kaldırır ve `done` değerini `not_started_` içine koyar; `poll` onu `cannot_start` ile çalıştırır. Native istek kimliğini döndürür (başarısızlıkta 0).

#### `call(method, params_json, done)`
Genel bir çağrı başlatır: metod adı ve parametre JSON'u ile `ansekai_call`. `Calls.send` ve dolayısıyla her modül tarafından kullanılır.

#### `upload(data, options_json, done)`, `upload_file(path, options_json, done)`
`ansekai_upload` (bellekteki byte'lar) ve `ansekai_upload_file` (native tarafın parça parça okuduğu bir dosya yolu) başlatır. `Storage.upload`, `Storage.replace`, `Storage.upload_file` tarafından çağrılır.

#### `download(file_id, offset, length, done)`, `download_file(file_id, path, done)`
`ansekai_download` (burada `bytes` bayrağı true'dur, yani sonuç byte taşır) ve `ansekai_download_file` (diske yazılır) başlatır. `Storage.download` ve `Storage.download_file` tarafından çağrılır.

#### `transfer_progress(request, out done, out total)`
`ansekai_transfer_progress` çağırır; aktarım sürerken true döndürür.

#### `cancel_transfer(request)`
`ansekai_cancel_transfer` çağırır. Callback'i bundan sonra "aborted" ile çalışır (`Storage.cancel` yorumunun dediği gibi).

#### `with_text(first, second, start)` (private static)
En fazla iki C# metnini native UTF-8 işaretçilerine çevirir, `start` çalıştırır ve ikisini de bir `finally` içinde serbest bırakır. Null bir metin null işaretçi olur. Yukarıdaki metodların neredeyse hepsi bunu kullanır.

#### `cancel(request)`
`ansekai_cancel` çağırır.

#### `poll()`
Önce `not_started_` içindeki callback'leri kilit altında alır ve her birini `AnsekaiResult(0, 0, "cannot_start", 0, "null", "")` ile çalıştırır. Sonra `ansekai_poll(client_)` çağırır (bütün native callback'leri çalıştırır). Her callback client'ı kapatabilir: orada durur. Native poll çalışırken `polling_` yukarıdadır; onun içinde kapatılan client `ending_`'de bekler ve poll bitince yok edilir. Çalışan callback sayısını döndürür.

#### `protocol(module)`
Native tarafın bir modül için şu an kullandığı bağlantıyı ("https", "websocket" vb.) döndürür; işaretçi null ise boş metin (belirsiz: kesin değerler native taraftadır).

#### `content(language, done)`
`ansekai_content` başlatır: bir dilin metinleri ve uzak ayarı (remote config).

#### `match(template_name, region, done)` ve `cancel_match()`
`ansekai_match` bir oda için sırada bekler; `ansekai_cancel_match` bu istemcinin tüm beklemelerini sonlandırır.

#### `set_assigned_listener(listener)`
"Atanan" (assigned) dinleyiciyi değiştirir (sunucunun bu oyuncuyu yönlendirdiği oda). Kilit altında eski token'ı kaldırır ve `listener` null değilse yeni bir token üretir; sonra statik callback ile (durdurmak için null ile) `ansekai_on_assigned` çağırır. `Rooms.on_assigned` tarafından çağrılır.

#### `join(room_id, binary, listener)`
Oda dinleyicisi için bir token üretir; id, binary için 1 ya da 0 ve `room_callback_` ile `ansekai_join` çağırır. Handle 0 ise dinleyici kaldırılır; değilse `rooms_[handle] = token` olur. Handle'ı döndürür (0, başlatılamadı demektir).

#### `room_send(room, message_json, done)` ve `room_input(room, message_json)`
`room_send`, sonuçlu normal bir çağrıdır. `room_input`, kabul edildiyse true döndüren ateşle-ve-unut (fire-and-forget) bir girdidir (native dönüş değeri bool'a çevrilir).

#### `room_leave(room)`
Dinleyiciyi kilit altında kaldırır, sonra `ansekai_room_leave` çağırır.

#### `room_protocol(room)`, `room_time(room)`, `room_ping(room)`, `room_render_time(room, delay)`
Aynı adlı native fonksiyonların ince sarmalayıcılarıdır (wrapper). `Room.ping` negatif değeri null'a çevirir.

#### `room_state_json(room)`
İki adımlı bir okuma: native taraftan gereken boyutu null buffer ile ister; 0 ise null döndürür; değilse `Marshal.AllocCoTaskMem` ile o kadar byte ayırır, doldurmak için tekrar sorar, UTF-8 metni okur ve `finally` içinde serbest bırakır.

#### `sync_spawn(room, options, done)`
`SyncOptions`'ın her alanını bir `Native.SyncOptions` struct'ına kopyalar (şekil int olarak, yarıçap, yükseklik, kutu, merkez, azami hız, basamak, skin, konum, dönüş). Prefab adı ve `data` JSON'u (`options.data?.to_json()`) `with_text` ile metin olarak geçirilir. `ansekai_sync_spawn` çağırır. `Room.sync_spawn` tarafından çağrılır.

#### `sync_despawn(room, sync_object, done)`
`ansekai_sync_despawn` çağırır.

#### `position_`, `rotation_`, `velocity_` (private diziler)
Her karedeki hareket çöp (garbage) üretmesin diye örnekte tutulurlar. `sync_move` ve `sync_sample` bunları paylaşır; bu yalnızca `poll` ile bunlar tek thread'de çalıştığı için güvenlidir.

#### `sync_move(room, sync_object, in pose)`
Pose'u dizilere kopyalar ve `ansekai_sync_move` çağırır. Çağıranın olmayan bir nesne için false döndürür.

#### `sync_sample(room, sync_object, time, out pose)`
Dizileri dolduran `ansekai_sync_sample` çağırır; bunlardan bir `SyncPose` kurar. İlk anlık görüntüden (snapshot) önce false (ve varsayılan bir pose) döndürür.

#### `subscribe(path, listener)` ve `unsubscribe(subscription)`
`subscribe`, bir değişiklik dinleyicisini bir token altına kaydeder, `ansekai_subscribe` çağırır ve `subscriptions_[id] = token` olarak saklar (id 0 ise dinleyiciyi kaldırır). `unsubscribe`, token'ı kilit altında bırakır ve `ansekai_unsubscribe` çağırır.

#### `set_session_listener(listener)`
Atanan dinleyici gibi: aynı anda tek dinleyici, null onu durdurur. `AnsekaiClient` kurucusu tarafından `auth.raise` ile çağrılır.

#### `player_json()`
`ansekai_player` ile aynı iki adımlı boyut okuması; kimse giriş yapmamışsa null döndürür.

#### `closed` olayı, `is_closed()`
`closed`, `Dispose` sonunda bir kez tetiklenir. `is_closed()`, `client_` sıfır olduğunda true'dur.

#### `Dispose()`
Zaten kapalıysa bir şey yapmaz. Değilse `ansekai_destroy` çağırır (bekleyen çağrılar callback'leri ÇALIŞMADAN bırakılır), `client_` değerini sıfırlar ve kilit altında bu istemciyi `open_` içinden, tüm token'larını da sözlüklerden (çağrılar, oturum, abonelikler, odalar, atanan) kaldırır. Sonra `closed` olayını tetikler. `Calls.wait` bu olayı Task'leri iptal etmek için kullanır.
Kendi poll'unun bir callback'i içinde native client ancak o poll bitince yok edilir, arada bu client'ın hiçbir şeyi çağrılmaz.

#### `run(done, result)` (private static)
Bir callback'i try/catch içinde çalıştırır ve istisnayı (exception) `AnsekaiLog.on_error` ile günlüğe yazar. Koddaki yorumun kuralı: bir istisna hiçbir zaman native kodun çerçevelerinden (frame) geçmemelidir.

#### `on_room_event`, `on_assigned`, `on_change`, `on_session`, `on_result` (private static, `[MonoPInvokeCallback]`)
Native kodun çağırdığı fonksiyonlar. `[MonoPInvokeCallback]` (`MonoPInvokeCallbackAttribute.cs` içinden) IL2CPP için gereklidir. Her biri dinleyiciyi token ile kilit altında bulur (token yoksa, örneğin unsubscribe sonrası, sessizce döner), sonra native struct'ı `Marshal.PtrToStructure` ile okur, C# olay nesnesini (`RoomEvent`, `RealtimeChange`, `SessionChange`) kurar ve dinleyiciyi try/catch içinde çağırır. Ayrıştırılamayan JSON değerleri `JsonValue.kNull` olur. `on_result` önce pending kaydını kaldırır (böylece bir sonuç bir kez çalışır), `pending.bytes` true ise gövde byte'larını kopyalar (metinler ve byte'lar yalnızca callback dönene kadar geçerlidir; 2 GB'tan büyük ya da cihazın belleğine sığmayan bir cevap, native kodda bir istisna yerine `out_of_memory` ile biter) ve istek kimliği, durum, hata, retry-after, gövde (ya da "null"), protokol ve byte'larla bir `AnsekaiResult` kurar.

### `Runtime/Core/Player.cs` — giriş yapmış oyuncu

#### `Player` (class)
`Player(id, email, verified = false)` kurucusu bunları saklar. Alanlar: `id`, `email` (misafir için null) ve oyuncu e-postasını bir kodla doğruladığında true olan `verified`; 1.21'den önceki bir sunucu bunu söylemez, false kalır. `email` null ise `is_guest` true'dur; bir misafir daha sonra id'sini koruyarak yükseltilebilir. `Player.from_json(json)`, json null ise, nesne değilse ya da metin tipinde `id` yoksa null döndürür; aksi hâlde yeni bir `Player`. Çağıranlar: `NativeBackend.on_session`, `WebGLBackend.dispatch`, Auth modülü (bölüm 1).

### `Runtime/Core/Plugins.cs` — Plugins modülü

#### `Plugins` (partial class), kurucu, `call(name, parameters, done)`
`call`, `plugins.call` metodunu `{"name", "params"}` ile gönderir (params varsayılan olarak boş nesnedir) ve cevap değeri `json["result"]`'tır; yani `Reply<JsonValue>.value`, plugin fonksiyonunun döndürdüğü şeydir. İstek kimliğini döndürür.

### `Runtime/Core/Realtime.cs` — Realtime Database modülü

#### `RealtimeNode`
Bir düğüm (node) için değer tipi: `path`, `value`, `version` (her yazmada artar), `updated_at`, `access` ("public", "players", "shared" ya da "server"). JSON bir nesne değilse `from_json` null döndürür.

#### `RealtimePage`
`entries` ve `next` (sonraki sayfanın başladığı yer; son sayfada null).

#### `RealtimeChange`
Bir değişiklik olayı: `subscription` (`subscribe`'ın döndürdüğü id), `path`, `value` (silmede null JSON), `deleted`, `revision`.

#### `Realtime` (partial class) ve metodları
- `get(path, done)`, `realtime.get` çağırır, `json["node"]` okur. Olmayan bir yol `not_found` verir.
- `list(path, done, after, limit)`, `realtime.list` çağırır; `limit` yalnızca 0'dan büyükse gönderilir (0 = sunucunun seçimi). Bir `RealtimePage` kurar.
- `set(path, value, done, version)`, `realtime.set` çağırır; bir istemciden yalnızca "shared" yol bunu kabul eder. `Data.with_version` (bölüm 1) sürümü ekler; sürüm 0, "mevcut olmamalı" demektir.
- `delete(path, done, version)`, `realtime.delete` çağırır; cevap değeri `true`'dur; yoksa not_found.
- `subscribe(path, listener)`, null dinleyici için `ArgumentNullException` fırlatır; null yol "" olur (oyunun tamamı). `backend_.subscribe` çağrısına gider; id'yi ya da 0'ı döndürür. Değişiklikler `poll` ile gelir; istemci yeniden bağlanır ve kendiliğinden yetişir.
- `unsubscribe(subscription)` aboneliği durdurur; hâlâ bekleyen bir değişiklik teslim edilmez.

### `Runtime/Core/Reply.cs` — cevap tipi ve ortak çağrı yardımcıları

#### `Reply<T>`
`Reply(result, value)` kurucusu ikisini de saklar. `result` (ham `AnsekaiResult`) ve `value` (tipli, başarısızsa `default`) alanlarını tutar. `ok` ve `error` sonuçtan okunur. `not_found`, `ErrorCodes.kKeyNotFound`, `kPathNotFound`, `kFileNotFound` hata kodları için true'dur: olmayan bir şeyi istemek çağrının başarısızlığı sayılmaz.

#### `Calls.send<T>(backend, method, parameters, read, done)`
Null `done` için `ArgumentNullException` fırlatır. `backend.call`'ı `parameters?.to_json()` ile çağırır. Callback içinde: cevap ok ise gövdeyi ayrıştırır (`JsonValue.try_parse`) ve `read` çalıştırır; ayrıştırılamayan gövde `default` verir ve fırlatmaz (sunucu hatası sayılır). Sonra `done(new Reply<T>(...))`. Her modül bunu kullanır.

#### `Calls.wait<T>(backend, start, cancel)`
Bir callback çağrısını `Task<T>`'ye çevirir (`AsyncCalls.cs` tarafından kullanılır, bölüm 1). Adımlar: token zaten iptal edilmişse fırlatır; backend kapalıysa Task hemen iptal edilir (kapalı istemci poll edilmez, bu yüzden "cannot_start" hiç gelmezdi); istemci kapanırsa Task'i iptal etmek için `backend.closed` olayına abone olur; çağrıyı başlatır; iptalde `backend.cancel(request)` çağırır ki sonuç "aborted" desin; bir `ContinueWith`, Task bitince işleyicileri (handler) kaldırır. Tuzak: poll yapan thread'de `Wait` ya da `Result` ile asla bloklamayın.

### `Runtime/Core/Room.cs` — katılınmış tek bir oda

#### `Room` (partial class)
Yalnızca `Rooms.join` tarafından üretilir (internal kurucu). Özellikler: `id`, `handle` (SDK'nın kullandığı sayı; olaylar bunu taşır), `joined` (Joined'dan sona ya da ayrılmaya kadar true), `ended` (kapandığında, atıldığında, kaybedildiğinde, başarısız olduğunda ya da ayrılındığında true), `protocol` ("websocket", "webtransport", "tcp" ya da "udp"; gitmiş bir oda için null), `time` (oda saati, 1970'ten beri saniye; gitmiş bir oda için 0), `ping` (saniye; ölçülmediği sürece null, çünkü backend negatif değer döndürür), `state` (oda kodunun `ansekai.room.state` ile yazdığı JSON nesnesi; yoksa boş nesne) ve `on_event` olayı.

Metodlar:
- `send(message, done)`: oda koduna JSON gönderir (`ansekai.on("message")`). `done` varsayılanı boş bir fonksiyondur. İçindeki `JsonValue.of(new Vec3(...))`, ikili (binary) formatta bir vektör olarak gider.
- `input(message)`: beklemeden gönderir, her kare gönderilen girdiler için; oda gitmişse false.
- `leave()`: `joined=false`, `ended=true` yapar ve backend'i çağırır. Oda kodu "leave" olayını duyar.
- `render_time(delay = 0.1)`: oda saatinin biraz geçmişteki hâli, böylece diğerleri akıcı çizilir. Delay 0 ya da daha küçükse backend 0.1 kullanır. Bir `Timeline` ile birlikte kullanın.
- `sync_spawn(options, done)`: bu oyuncunun hareket ettirdiği bir nesne üretir (yalnızca ikili formatlı odalarda). Null options ya da done için `ArgumentNullException` fırlatır. Cevap değeri, `body["object"]`'ten okunan nesne numarasıdır (başarısızsa 0).
- `sync_despawn(sync_object, done)`: nesnelerinden birini kaldırır; diğerleri SyncDespawned alır.
- `sync_move(sync_object, position, rotation, velocity)`: nesnenin şu an nerede olduğunu gönderir (her kare, durağan olsa bile); kendisine ait olmayan nesne için false. Bir SyncCorrected olayından sonra nesneyi olayın söylediği yere koyun; önceki hareketler atılır.
- `sync_sample(sync_object, time, out pose)`: başka bir oyuncunun nesnesinin bir oda zamanındaki pose'u, harmanlanmış (blended). İlk snapshot'tan önce false.
- `raise(change)` (internal): `Rooms.join`'in dinleyicisi tarafından çağrılır. Joined, `joined` değerini ayarlar; Closed, Kicked, Lost ve Failed `joined=false, ended=true` yapar. Sonra `on_event` tetiklenir.

### `Runtime/Core/RoomTypes.cs` — odalar için veri tipleri

#### `RoomConnection`
JSON'dan `mode`, `delivery`, `encryption`, `key_exchange` (JSON anahtarı `keyExchange`) okur. Mode "websocket", "webtransport", "tcp" ya da "udp"dir.

#### `RoomInfo`
Alanlar: `id`, `template`, `region`, `tick_rate`, `players`, `max_players`, `closes_in` (kalan ömür, saniye), `url` (odanın çalıştığı sunucu; oyunun ana sunucusuysa boş), `connection`, `json` (orijinal). Kurucu private'tır. `RoomInfo.from_json(json)`: null için null; JSON'da `"room"` altında bir nesne varsa onu, yoksa JSON'un kendisini kullanır (eşleştirme ve dinleyiciler odayı doğrudan verir). Odanın metin tipinde bir `id`'si yoksa null döndürür.

#### `RoomRegion`, `RoomRegions`
`RoomRegion`, `name` ve `probe` alanlarına sahiptir (o bölgenin ping atılacak sunucusu; boş, oyunun ana sunucusu demektir; null, ping atılamaz demektir). `RoomRegions`, `regions` listesini ve `default` değerini (oyuncu hiçbirini seçmediğinde kullanılan bölge) okur.

#### `RoomEventType` (enum)
Joined=1 (veri `{info, players}`), Message=2, State=3 (veri `{set, removed, full, time}`; `Room.state` zaten güncellenmiştir), Closed=4 (`{reason, result}`), Kicked=5 (tekrar katılabilir), Lost=6 (bağlantı koptu, oda bitmedi), Failed=7 (katılma başarısız, `error` nedenini söyler), SyncSpawned=8, SyncDespawned=9, SyncCorrected=10, SyncAuthority=11 (veride `owner` var, sunucu için null). Sayısal değerler native SDK ile eşleşmelidir, çünkü backend'ler sayıyı bu enum'a çevirir.

#### `RoomEvent`
`room` (handle), `type`, `data`, `error` (yalnızca Failed ile).

### `Runtime/Core/Rooms.cs` — Rooms modülü

#### `Rooms` (partial class)
- `match(template, done, region)`: sırada bekler; eşleştirme bir oda açtığında cevap gelir, sonra o odaya katılın. Bölge verilmezse en hızlı cevap veren bölge kullanılır. Bir bekleme, istemcinin bir thread'ini tutar. Null `done` için fırlatır. Değer `RoomInfo.from_json(body)` ya da null'dır.
- `cancel_match()`: sıradan ayrılır; istemcinin her beklemesi "aborted" ile biter.
- `on_assigned(listener)`: oyun kodu (örneğin bu oyuncuyla `ansekai.rooms.create` çağıran bir plugin) oyuncuyu bir odaya gönderdiğinde duyar. Bir dinleyici ayarlıyken istemci her 2 saniyede bir sorar (kod yorumunun dediği gibi). Null durdurur.
- `current(done)`: oyuncunun yönlendirildiği en yeni açık oda; yoksa değer null (`rooms.current` çağrısı).
- `create(template, done, region, data)`: oyuncuların açmasına izin veren bir şablonun odasını açar (`rooms.create`); `data` oda koduna gider.
- `list(done, template, region)`: açık odalar (`rooms.list`).
- `regions(done)`: oyunun bölgeleri (`rooms.regions`).
- `on_join` olayı: bu istemcinin katıldığı her oda için, ilk olayından önce çalışır. `AnsekaiBehaviour`, `SyncRoom.attach`'i buna bağlar.
- `join(room_id, listener, binary = true)`: backend'den katılmasını ister, bir handle alır, bir `Room` kurar, dinleyiciyi ekler, `on_join` tetikler ve odayı döndürür. Handle 0 ise (örneğin boş id) null döndürür. Binary true ise vektörlü, daha küçük ikili formatı konuşur; false ise JSON. Not: backend callback'i `room?.raise` kullanır, yani oda oluşmadan gelen bir olay yok sayılır; ama olaylar yalnızca poll ile geldiği için oda önce var olur.

### `Runtime/Core/SdkInfo.cs`
#### `SdkInfo.kName` = "unity"
Sunucuya bu SDK'nın adı olarak gönderilir; oyun sahibi bir SDK'yı bu adla kapatabilir.

### `Runtime/Core/SessionChange.cs`
#### `SessionReason` (enum)
SignedIn=1, SignedOut=2, SessionEnded=3 (error "not_signed_in" ya da "token_expired"), Upgraded=4 (misafir bir e-posta ya da Google aldı, ya da oyuncu e-postasını doğruladı veya değiştirdi, aynı oyuncu).
#### `SessionChange`
`reason`, `player` (kimse giriş yapmamışsa null), `error` (yalnızca SessionEnded için). `Auth.raise` ile tetiklenir.

### `Runtime/Core/Storage.cs` — Storage modülü (giriş yapmış oyuncunun dosyaları)

#### `StoredFile`
`id` (byte'lar değiştirilse bile asla değişmez), `name`, `content_type`, `size`, `etag` (byte'ların SHA-256'sı), `access` ("private", "players" ya da "public"), `folder`, `owner_id` (panelin ya da bir plugin'in dosyası için null), `created_at`, `updated_at`. Nesne değilse `from_json` null döndürür.
#### `StoredFolder`
`name`, `path`, `files` ve `bytes` (her derinlikte sayılır).
#### `FilePage`
`files`, `folders` (yalnızca ilk sayfada), `next` (`after` olarak verilir; son sayfada null).
#### `UploadOptions`
`name`, `content_type`, `access`, `folder`; boş bırakılan bir alan sunucunun seçimini alır. `to_json(replace_id)` (internal) `{name, contentType, access, folder, id}` üretir.
#### `DownloadedFile`
`path`, `size`.
#### `TransferProgress` (struct)
`running`, `done`, `total` (bilinmiyorken 0). `fraction`, `done/total` değeridir, 1 ile sınırlıdır ve total 0 ise 0'dır.
#### `Storage` (partial class)
- `upload(data, options, done)`: byte'lar, dönmeden önce kopyalanır. Argümanları `check` ile kontrol eder (`ArgumentNullException` fırlatır).
- `upload_file(path, options, done)`: bir seferde bir parça okunur. Options null olabilir (varsayılan kullanılır). İsim yoksa diskteki dosya adı kullanılır.
- `replace(id, data, options, done)`: aynı id altında yeni byte'lar; bağlantılar çalışmaya devam eder. Id'yi options içinde taşıyarak aynı backend `upload`'ını kullanır. Burada `options` null olabilir (varsayılan kullanılır); `data` ve `done` olamaz.
- `download(id, done, offset, length)`: byte'lar belleğe; length 0 ise sona kadar okur. Çağrı başarılıysa değer `body_bytes`'tır (native taraf hiç vermediyse boş dizi), başarısızsa null.
- `download_file(id, path, done)`: bir seferde bir parça yazılır; yarıda kalan bir indirme `path.part` dosyasını korur ve aynı yola yapılan sonraki indirme kaldığı yerden devam eder.
- `progress(request)`: bir ilerleme çubuğu için her kare sorun.
- `cancel(request)`: callback "aborted" ile çalışır.
- `info(id, done)`: `storage.info`; yoksa ya da görünür değilse not_found.
- `list(done, folder, player_id, after, limit)`: `storage.list`, en yeni önce; `folder` "" kök demektir, null her klasörü sayar; `player_id` başka bir oyuncuyu okur (yalnızca public dosyalar cevap verir).
- `update(id, done, name, access, folder)`: `storage.update`; null alanlar aynı kalır.
- `move(id, folder, done)`: klasörle bir güncelleme (null, "" olur).
- `delete(id, done)`: `storage.delete`; id bir daha geri gelmez.
- `url(id, done, expires_in)`: süresi dolana kadar anahtarsız çalışan bir bağlantı; 0 sunucunun seçimini alır.
- `check(data, options, done)` ve `finish(answer, done)`: private yardımcılar (null kontrolleri; cevabı bir `Reply<StoredFile>`'a çevirir).

### `Runtime/Core/Sync.cs` — senkronize nesnelerin veri tipleri
#### `SyncShape` (enum): Capsule=0, Sphere=1, Box=2 (sunucunun hareketleri kontrol ederken kullandığı şekil).
#### `Quat` (struct): x, y, z, w; `identity`; `ToString`.
#### `SyncOptions`
Varsayılanlar: şekil Capsule, radius 0.4, height 1, box (1,1,1), center sıfır, max_speed 0 (hız kontrolü yok), step 0.3 (bu yükseklikteki basamaklar duvar sayılmaz), skin 0.08, position sıfır, rotation identity. `prefab`, diğer istemcilerin bunun için ürettiği şeydir; `data` en fazla 1 KB'lık JSON'dur. Tüm konumlar sunucu eksenlerindedir (y yukarı, sağ elli, metre); AnsekaiSync Unity'nin eksenlerini dönüştürür. Şekil, max_speed, step ve skin yalnızca Ansekai 1.18'e kadarki sunucularda sayılır, yenilerinde bir prefab'ın nasıl kontrol edildiğini panelde odanın şablonu söyler.
#### `SyncPose` (struct)
`position`, `rotation`, `velocity`. `from_json`, `{position, rotation, velocity}` okur; konum `{"$v":[x,y,z]}` ya da düz bir dizi olabilir; dizi olmayan bir rotation identity olur; w varsayılan olarak 1'dir.

### `Runtime/Core/Timeline.cs` — snapshot'ların akıcı harmanlanması
#### `Timeline`
Düz C#. Kurucu `Timeline(count, kept_seconds = 1)`: count <= 0 için fırlatır; kept_seconds <= 0, 1 olur. `push(time, values)`: values null ya da çok kısaysa fırlatır; zamanı sonlu bir sayı olmayan snapshot'ı atar; değerleri kopyalar; zaman sırasına göre ekler (daha eski olan yerine gider); `newest - kept_seconds` değerinden eski snapshot'ları atar ama en yeni ikisini her zaman tutar. `sample(time, output, angles = 0)`: boşsa false; ilk snapshot'tan önce ya da son snapshot'tan sonra o snapshot'ı döndürür, sayı olmayan bir zaman sonuncuyu verir; aksi hâlde zamanın etrafındaki ikisini harmanlar. `angles` değerinin i. biti, i numaralı sayıyı radyan cinsinden bir açı olarak işaretler ve kısa yoldan döner (`Math.IEEERemainder`); yalnızca ilk 32 sayı işaretlenebilir. `clear()` boşaltır. Salt okunur `count` özelliği, her snapshot'taki değer sayısıdır. `sample`, `output` null ya da `count`'tan kısaysa `ArgumentException` da fırlatır. Private `Snapshot` struct'ı zamanı ve değerleri tutar.

### `Runtime/Core/Utf8.cs`
`Utf8.alloc(text)` (null, sıfır işaretçi verir; değilse `StringToCoTaskMemUTF8`), `Utf8.free(pointer)` (sıfırı yok sayar), `Utf8.read(pointer, size = -1)` (sıfır null verir; size -1 kapanış sıfırına kadar okur). Kim ayırırsa o serbest bırakmalıdır.

### `Runtime/Core/Vec3.cs`
`Vec3`, float x, y, z içeren bir struct'tır. JSON bunu `{"$v":[x,y,z]}` olarak yazar ve oda kodu bir vektör görür. `AnsekaiUnityExtensions` (başka bir dosya) bunu `Vector3`'e çevirir; core Unity'yi bilmez.

### `Runtime/Core/WebBridge.cs`
#### `IWebBridge` (internal interface)
Tarayıcının JavaScript'inin C#'a verdiği şey: `command(name, args_json)` (JSON ya da null döndürür), `put(token, data)` (bir yüklemenin byte'ları, komuttan önce gönderilir), `take_size(token)` (bekleyen byte'lar, yoksa -1), `take(token)` (bir indirmenin byte'ları; sonra köprüden gider). Derlemede `JsBridge`, testlerde bir node host süreci tarafından uygulanır.

### `Runtime/Core/WebGLBackend.cs` — WebGL derlemeleri için yol

Tarayıcıda native kütüphane çalışmaz, bu yüzden işi Web SDK yapar. Komutlar JSON olarak çıkar, olaylar `poll` ile geri gelir. Kilitleme yoktur: tarayıcı derlemesinde tek thread vardır. Token'lar `int`'tir.

#### `WebGLBackend(bridge, options)`
Url ya da oyun anahtarı boşsa `ArgumentException` fırlatır. "start" komutunu `url`, `gameKey`, `timeoutMs`, `memoryOnly` ile gönderir ve `version` okur (varsayılan "web"). Not: `storage_path`, `ca_pem`, `threads`, `insecure_tls` gönderilmez (tarayıcının bunların hiçbirine ihtiyacı yok).

#### `version()`, `ask(name, args)`
`ask`, bir komut gönderir ve cevabı ayrıştırır (null cevap `JsonValue.kNull` verir). Aşağıdakilerin hepsi bunu kullanır.

#### `begin(done, bytes)`
Bir token üretir ve bir `Pending` saklar.
Sayaç statiktir: sayfada tek köprü vardır, böylece bir başkasından sonra gelen client, köprünün hâlâ cevabını tutabileceği bir numarayı asla kullanmaz.

#### `call`
`params_json` bir JSON nesnesi değilse çağrı başlatılamaz: `done`, `not_started_` içine gider ve 0 döndürülür (sonraki poll'da `ErrorCodes.kCannotStart` ile çalışır). Aksi hâlde token, method, params ile "call" komutu.

#### `cancel`, `poll`
`cancel` "cancel" gönderir. `poll` başlamamış callback'leri çalıştırır, sonra "poll" sorar ve `events` içindeki her olayı dağıtır. Bir callback client'ı kapatabilir, arkasında bekleyen atılır, bir oturum değişikliği de. Kaç tanesinin çalıştığını döndürür.

#### `dispatch(item)`
`item["t"]` değerine göre: "result", `finish`'e gider; "session" bir `SessionChange` kurar; "change" dinleyiciyi token ile bulur ve `RealtimeChange` kurar (değer metin olarak gelir ve ayrıştırılır); "room" bir `RoomEvent` kurar; "assigned" dinleyiciyi oda JSON metniyle çağırır. Dinleyicisi olmayan olaylar yok sayılır.

#### `finish(item)`
Token'ı arar (bilinmeyeni yok sayar), kaldırır ve hatasız bir bytes çağrısı için byte'ları köprüden alır (`take`; yoksa boş dizi). `AnsekaiResult` kurar ve callback'i çalıştırır.

#### `run(action)`
`AnsekaiLog.on_error` ile try/catch; böylece başarısız bir callback aynı poll'daki diğerlerini durdurmaz.

#### Basit metodlar
`protocol`, `set_session_listener` (yalnızca dinleyiciyi saklar, komut göndermez), `player_json` (`player` JSON null ise null), `subscribe` / `unsubscribe` (token ve id haritaları), `upload` (byte'lar önce `bridge_.put` ile geçer, sonra komut onları token ile adlandırır), `download`, `transfer_progress` (bir indirme megabaytlık parçaları sayar, bir yükleme tek istektir ve yalnızca bittiğinde ilerler), `cancel_transfer` (cancel ile aynı), `content`, `match`, `cancel_match`, `set_assigned_listener` (dinleyiciyi saklar ve `on` true ya da false ile "assigned" komutunu gönderir), `join` (boş id için 0 döndürür), `room_send`, `room_input`, `room_leave`, `room_protocol`, `room_time`, `room_ping` (varsayılan -1), `room_render_time`, `room_state_json`.

#### `upload_file`, `download_file`, `unsupported`
Tarayıcıda disk yoktur, bu yüzden bunlar bir token ile "unsupported" komutunu gönderir; sonuç bir hata taşır (belirsiz: kesin kod JavaScript tarafından gelir).

#### `numbers(params float[])`, `sync_spawn`, `sync_despawn`, `sync_move`, `sync_sample`
`numbers`, float'lardan bir JSON dizisi üretir. `sync_spawn`, seçenekleri şekil `{kind: "sphere"|"box"|"capsule", radius, height, size, center}` olarak, ayrıca prefab, max speed, step, skin, position, rotation ve varsa data ile gönderir. `sync_move`, cevabın `ok` değerini döndürür. `sync_sample` yalnızca bir pose nesnesi geri geldiyse true döndürür.

#### `closed`, `is_closed()`, `Dispose()`
`is_closed()`, `closed_` bayrağını döndürür. `Dispose`, zaten kapalıysa bir şey yapmaz; değilse `closed_` ayarlar, "close" gönderir, tüm sözlükleri temizler ve `closed` tetikler. Bekleyen callback'ler bırakılır.

### `Runtime/SyncRoom.cs` — bir odanın senkronize nesneleri (Unity tarafı)

#### `SyncRoom` (internal sealed class)
`room`'u, `objects_` haritasını (nesne numarası -> `AnsekaiSync`; null değer, prefab'ın bulunamadığı ve hiçbir şeyin onu çizmediği anlamına gelir) ve `missing_` listesini (hakkında zaten uyarılan adlar; her uyarı bir kez görünür) tutar. Statik bir `rooms_` listesi, bağlanmış tüm odaları tutar.

#### `attach(room)` (static)
Bir `SyncRoom` kurar, `rooms_` içine ekler, `heard`'ı `room.on_event`'e abone eder. `AnsekaiBehaviour` içinde kurulan `Rooms.on_join` üzerinden çağrılır.

#### `current` (statik özellik)
`joined` olan en yeni odayı döndürür. Ondan önce, `Room.ended` değeri true olan her odayı sonlandırır (olay almadan bırakılmış odaları kapatır). `AnsekaiSync` tarafından, yeni bir kendi nesnesinin nereye gideceğini bilmek için kullanılır. Yoksa null.

#### `forget_all()` (static)
`rooms_` listesini temizler; domain reload olmadan Play Mode için. `AnsekaiBehaviour` tarafından çağrılır.

#### `add(sync_object, owner)`, `remove(sync_object)`
Bir nesneyi haritaya kaydeder ya da kaldırır.

#### `heard(change)` (private)
`data["object"]` okur, sonra olay tipine göre dallanır:
- SyncSpawned: `make`.
- SyncDespawned: nesneyi kaldırır ve oyuncunun kendisine ait değilse (`is_mine`) GameObject'i yok eder.
- SyncAuthority: yalnızca `Authority.Server` olan nesneler için; `authority_changed(owner == this player id, pose)` çağırır.
- SyncCorrected: yalnızca kendi nesneleri için; `correct(pose)` çağırır.
- Closed, Kicked, Lost, Failed: `end()`.

#### `make(sync_object, data)` (private)
Zaten bilinen nesneleri yok sayar. `data["authority"]` "server" ise nesne zaten sahnededir: onu `AnsekaiSync.placed(key)` ile bulur, yoksa bir kez uyarır ("export the scene again"), `bind_world` çağırır ve saklar (eksikse null). Değilse prefab'ı `AnsekaiBehaviour.find_prefab` ile ada göre bulur (yalnızca Synced Prefabs'tan). Prefab'ı olmayan bir ad ya da kökünde `AnsekaiSync` olmayan bir prefab üretilmez: nasıl ekleneceğini söyleyen bir uyarı yazar ve null saklar. Aksi hâlde prefab'ı pose konumunda (`from_server_axes` ile dönüştürülmüş) örnekler (instantiate), ve `AnsekaiSync`'inde `become_copy` çağırır. Uyarılar `warn(name, message)` üzerinden gider: her ad için bir kez ve bir odada 16 ad için (`kMaxMissing`), çünkü adları diğer oyuncular seçer.

#### `end()` (private)
Odanın aboneliğini bırakır, kendini `rooms_` içinden kaldırır, her canlı nesne üzerinde `room_ended()` çağırır (listenin bir kopyası üzerinde), haritayı temizler.

## Ayarlar, sabitler ve sınırlar

| Ad | Değer | Anlam |
|---|---|---|
| `SdkInfo.kName` | "unity" | Sunucuya gönderilen SDK adı |
| `ErrorCodes.kCannotStart` | "cannot_start" | bir çağrı başlatılamadığında sonuç hatası |
| `ErrorCodes.kKeyNotFound` / `kPathNotFound` / `kFileNotFound` | "key_not_found", "path_not_found", "file_not_found" | `Reply.not_found` bunları kontrol eder |
| `SyncOptions.radius` | 0.4 | varsayılan kapsül/küre yarıçapı |
| `SyncOptions.height` | 1 | kapsülün düz kısmı |
| `SyncOptions.box` | (1,1,1) | varsayılan kutu boyutu |
| `SyncOptions.step` | 0.3 | bu yükseklikteki basamaklar duvar sayılmaz |
| `SyncOptions.skin` | 0.08 | bir duvara bu kadar yakın temas çarpma sayılmaz |
| `SyncOptions.max_speed` | 0 | 0, hız kontrolü yok demektir; yalnızca Ansekai 1.18'e kadarki sunucularda sayılır |
| `SyncOptions.data` | en fazla 1 KB JSON | spawn ile diğer istemcilere gönderilir |
| `Room.render_time` delay | 0.1 s | varsayılan; delay <= 0 olduğunda kullanılır |
| `Timeline` kept_seconds | 1 | varsayılan; <= 0, 1 olur; en yeni ikisi her zaman kalır |
| `Rooms.on_assigned` poll | her 2 s | dinleyici ayarlıyken istemcinin ne sıklıkla sorduğu |
| `RoomEventType` | 1 ile 11 | native/Web SDK sayılarıyla eşleşmelidir |
| `SessionReason` | 1 ile 4 | native/Web SDK sayılarıyla eşleşmelidir |
| WebGL indirme parçası | 1 MB | `transfer_progress`'in saydığı şey |

## Dikkat edilmesi gerekenler

- Her şey `poll` çağıran thread'de çalışır. Kimse poll etmezse hiçbir callback çalışmaz (Task yardımcısı `Calls.wait` de bunu bekler). O thread'de bir Task üzerinde `Wait` ya da `Result` ile asla bloklamayın.
- `NativeBackend.Dispose`, bekleyen çağrıları callback'lerini çalıştırmadan bırakır. Task yardımcısı bu yüzden Task'i `closed` olayı ile iptal eder.
- Başlatılamayan bir çağrı istek kimliği 0 döndürür ve callback'i hemen değil, SONRAKİ poll'da `cannot_start` ile çalışır.
- Fırlatan callback'ler yakalanır ve günlüğe yazılır (`AnsekaiLog.on_error`); diğer callback'leri durdurmaz. İstisnalar native çerçevelerden asla geçmemelidir.
- Native delegate'ler statik alanlarda kalmalıdır; yerel değişken yaparsanız çöp toplayıcı onları serbest bırakır ve uygulama çöker. Her native callback, IL2CPP için `[MonoPInvokeCallback]` gerektirir.
- Bir callback içindeki native metinler ve byte'lar yalnızca callback dönene kadar geçerlidir. Onları callback içinde kopyalayın (`on_result`'ın yaptığı gibi).
- `NativeBackend` içindeki `position_`, `rotation_`, `velocity_` dizileri `sync_move` ve `sync_sample` tarafından paylaşılır; başka bir thread'den çağırmayın.
- `Room.leave` odayı hemen bitmiş işaretler, ama backend zaten bekleyen bir olayı yine de teslim edebilir. `NativeBackend.room_leave` dinleyiciyi hemen kaldırır, bu yüzden `on_room_event` böyle bir olayı sessizce bırakır (token gitmiştir).
- Enum sayıları (`RoomEventType`, `SessionReason`, `SyncShape`) native sayılardan çevrilir. Bunları değiştirmek native SDK ile Web SDK eşleşmesini bozar.
- Bir tarayıcı (WebGL) `upload_file` ya da `download_file` kullanamaz.
- `Rooms.join` boş id için null döndürür; kontrol edin.
- `SyncRoom` içinde `objects_` içindeki null değer kasıtlıdır (eksik prefab ya da eksik yerleştirilmiş nesne); kullanmadan önce null kontrolü yapın.
- `SyncOptions` ve `SyncPose` içindeki konumlar Unity eksenlerinde değil, sunucu eksenlerindedir; `from_server_axes` ile dönüştürün (Unity uzantılarının bir parçası, başka bir dosya).

## Nasıl değiştirilir

1. **Bir modüle yeni bir sunucu çağrısı eklemek** (örneğin yeni bir Storage metodu): `Storage.cs` içine bir `JsonValue` nesnesi kuran, `Calls.send(backend_, "storage.newname", parameters, read, done)` çağıran ve tipli bir sonuç veren bir metod ekleyin. Backend değişikliği gerekmez, çünkü `call` geneldir. `CHANGELOG.md` içinde Unreleased altına bir satır ekleyin.
2. **Backend'lere yeni bir native fonksiyon eklemek**: `IBackend`'e (`Core/IBackend.cs`) ekleyin, `NativeBackend` içinde uygulayın (`Core/Native.cs` içinde bir P/Invoke bildirimi ve `with_text` ile `begin` ya da düz bir çağrı kullanan bir metod) VE `WebGLBackend` içinde uygulayın (`ask` ile yeni bir komut ve `WebGL~` altındaki JavaScript köprüsünde bir işleyici). Testler bir test backend'i kullanıyorsa orada da (belirsiz: nerede olduğu).
3. **Yeni bir oda olayı tipi eklemek**: değeri, native SDK ile aynı sayıyla `RoomTypes.cs` içindeki `RoomEventType`'a ekleyin, `joined`/`ended` değerini değiştiriyorsa `Room.raise` içinde işleyin ve senkronize nesnelerle ilgiliyse `SyncRoom.heard` içine bir case ekleyin.
4. **Yeni bir senkronize nesne ayarı eklemek**: `Sync.cs` içindeki `SyncOptions`'a bir alan ekleyin, `NativeBackend.sync_spawn` içinde kopyalayın (ve `Native.cs` içindeki `Native.SyncOptions`'a ekleyin) ve `WebGLBackend.sync_spawn`'ın JSON'una ekleyin. `AnsekaiSync` içinde okuyun (bkz. bölüm 1).
5. **Yeni bir oturum ya da realtime olayı alanı eklemek**: alanı veri sınıfına (`SessionChange` ya da `RealtimeChange`) ekleyin, `NativeBackend`'in ilgili `on_session`/`on_change` fonksiyonunda ve `WebGLBackend.dispatch` içinde okuyun.
