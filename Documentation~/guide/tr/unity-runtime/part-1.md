# unity-runtime — bölüm 1: bileşenler, client, JSON, Auth/Data/Cache/Content, native köprü

## Bu bölüm nedir

Bu bölüm, Unity SDK çalışma zamanının (runtime) ilk yarısıdır (`Ansekai/SDKs/unity/Runtime`, repo Ansekai-Unity). **Ansekai** bir oyun backend'idir (arka uç): oyunun için kiraladığın bir sunucudur (hesaplar, kayıtlar, dosyalar, odalar, sunucu kodu). **Tsunagi** onun altındaki io_uring ağ motorudur, **Kura** ise nesne deposudur (object store). **Unity SDK**, bir Unity oyununun Ansekai ile konuşmasını sağlayan C# paketidir. **main** sunucu, merkezi Ansekai sunucusudur; **node**, bir bölgede (region) odaları barındıran başka bir sunucudur; **room** (oda), bir node üzerinde çalışan tek bir maç ya da lobidir; **plugin**, oyunun istemcinin çağırabildiği sunucu kodudur; **world** (dünya), bir odanın dışa aktarılmış fizik sahnesidir; **sync** (AnsekaiSync), bir Unity nesnesini odadaki bütün istemcilerde aynı nesne yapan, isteğe bağlı (opt-in) özelliktir.

Buradaki dosyalar üç gruba ayrılır. (1) Unity bileşenleri ve yardımcılar: `AnsekaiBehaviour` (bir nesneye koyarsın, client'ı oluşturur ve poll eder), `AnsekaiSync` (bir nesneyi senkronlar), `AnsekaiIgnore` (sahne dışa aktarıcısı için işaret), `AnsekaiUnityExtensions` (Vector3/Quaternion/dil dönüşümleri). (2) Unity'ye hiç referansı olmayan çekirdek (core): `AnsekaiClient` (giriş noktası), `AnsekaiOptions`, `AnsekaiResult`, `AnsekaiLog`, `ErrorCodes`, `JsonValue` (küçük bir JSON kütüphanesi) ve `Auth`, `Data`, `Cache`, `Content` modülleri; ayrıca her çağrıya `Task` sürümleri ekleyen `AsyncCalls.cs`. (3) Sunucuya giden yol: `IBackend` (arayüz), `Native.cs` (native C kütüphanesi `libansekai` içine P/Invoke), `JsBridge` (WebGL yolu) ve IL2CPP için küçük bir attribute dosyası.

Modülün diğer yarısı (chunk 1: Realtime, Plugins, Storage, Rooms, Room gibi diğer modüller, `NativeBackend`, `SyncRoom`, `Reply`, `Calls`, `Vec3`, `Quat`, `SyncOptions`, `Player`, `SessionChange`) bölüm 2'de anlatılır. Bu bölüm o tiplerin adını yalnızca kullandığı yerde anar.

## Baştan sona nasıl çalışır

```
Unity scene
  AnsekaiBehaviour (Awake: log hook, DontDestroyOnLoad)
        |  client  (first use) -> make_client()
        v
  AnsekaiClient(options) -> make_backend()
        |                      NativeBackend  (all platforms except WebGL)
        |                      WebGLBackend + JsBridge (WebGL build)
        v
  modules: auth data realtime cache content plugins storage rooms
        |  each call = JSON params string  -> backend_.call("data.set", json, done)
        v
  libansekai (C) does the network on its own threads, finishes a call
        v
  Update() -> client.poll() -> backend_.poll() -> your callbacks run (main thread)
```

1. Bir GameObject'e `AnsekaiBehaviour` eklersin ve url ile game key'i doldurursun. Awake, `AnsekaiLog.on_error`'ı `Debug.LogError`'a yönlendirir, kendini en yeni örnek olarak hatırlar ve (varsayılan olarak) `DontDestroyOnLoad` çağırır.
2. Kodun `behaviour.client`'ı okuyunca client bir kez oluşturulur (`make_client`): oturum, `Application.persistentDataPath` altında bu sunucu ve oyunun kendi dosyasına gider (`SessionFile.path`), `keep_session_` kapalıysa bellekte kalır; `rooms.on_join` olayı `SyncRoom.attach`'e bağlanır, böylece katılınan her odada senkronlu nesneler izlenir.
3. `client.data.set(...)` gibi bir çağrı bir JSON metni kurar, `IBackend.call`'ı çağırır ve bir istek kimliği (request id) döndürür. Hiçbir şey bloke olmaz. Native kütüphane kendi thread'lerinde çalışır.
4. Her karede `Update`, `client.poll()` çağırır. Callback'ler yalnızca `poll` içinde, ana thread'de çalışır. Bu yüzden callback'lerin içinde sahnelere dokunabilirsin.
5. Task ikizleri (`*_async`), aynı callback'li çağrıyı `poll` içinde tamamlanan bir `Task` içine sarar.
6. `AnsekaiSync` nesneleri `LateUpdate` içinde `SyncRoom` (bölüm 2) kullanır: nesnenin pozunu odaya gönderir ya da anlık görüntülerden (snapshot) kopyalar çizer.

## Dosyalar

### `Runtime/AnsekaiBehaviour.cs` — client'a sahip olan Unity bileşeni

`ansekai` ad alanında (namespace) bir `MonoBehaviour` (`[DisallowMultipleComponent]`, sealed). Tek bir nesneye koy. Client'ı oluşturur, her karede poll eder ve yok edilirken dispose eder. Ayrıca `AnsekaiSync`'in diğer oyuncular için nesne üretirken kullandığı prefab listesini tutar.

#### `AnsekaiBehaviour` (sınıf) ve serileştirilmiş alanlar
Inspector'da görünen alanlar: `url_` (sunucu adresi), `game_key_` (panelin SDK sayfasından), `keep_between_scenes_` (varsayılan true), `insecure_tls_` (sertifika kontrolünü atla, yalnızca localhost / 127.x için çalışır, bkz. `AnsekaiOptions.insecure_tls`), `keep_session_` (varsayılan true; kapalıysa token yalnızca bellekte kalır ve saklanmış oturum silinir), `synced_prefabs_` (isme göre prefab dizisi: AnsekaiSync'in diğer oyuncuların senkronlu nesneleri için ürettiği tek prefab'lar, her birinin kökünde `AnsekaiSync` olmalı).
Özel statik/örnek alanlar: `current_` (en yeni örnek, statik), `client_`.

#### `client` (property)
`client_`'ı döndürür, ilk kullanımda `make_client()` ile oluşturur (`??=`). Thread güvenli değildir; ana thread'den kullan. Çağıranlar: oyun kodun, `Update`, `OnDestroy`, `player_id`.

#### `close_last_run()` (statik, `[RuntimeInitializeOnLoadMethod(SubsystemRegistration)]`)
Play Mode başlarken bir kez çalışır. Sebep: "Enter Play Mode without domain reload" ile statikler hayatta kalır, bu yüzden önceki çalıştırmanın açık bıraktığı şeyler kapatılmalıdır. `AnsekaiLog.on_error`'ı `Debug.LogError`'a ayarlar, `SyncRoom.forget_all()` çağırır ve WebGL-player dışındaki her platformda `NativeBackend.close_all()` çağırır. Yan etki: native client'ları kapatır.

#### `Awake()`
`AnsekaiLog.on_error`'ı ayarlar, `current_ = this` yapar ve `keep_between_scenes_` ise `DontDestroyOnLoad(gameObject)` çağırır. Sınır durum: farklı sahnelerde iki örnek varsa `current_`'ı en yeni kazanır (`DisallowMultipleComponent` yalnızca aynı nesne üzerinde ikisini engeller).

#### `Update()`
`client_?.poll()`. Henüz kimse `client`'ı istemediyse hiçbir şey olmaz (client tembeldir, yani poll etme ilk kullanımdan sonra başlar).

#### `OnDestroy()`
Client'ı dispose eder ve null yapar. Bu, backend'i kapatır; bekleyen callback'ler düşürülür (bkz. `IBackend.closed`). Not: `current_`'ı temizlemez, ama `player_id`, Unity'nin yok edilmiş nesne `==` karşılaştırmasıyla null kontrolü yapar.

#### `player_id()` (internal statik)
En yeni behaviour'un oturum açmış oyuncusunun kimliğini döndürür (`current_.client_.auth.player?.id`); behaviour yoksa, client yoksa ya da kimse oturum açmamışsa null döner. `SyncRoom` bir nesnenin sahibinin "ben" olup olmadığına karar vermek için çağırır.

#### `find_prefab(string name)` (internal statik)
Başka bir oyuncunun senkronlu nesnesi için prefab bulur: en yeni behaviour'un `synced_prefabs_` listesinde `prefab.name`'i bu olan, yoksa null. İsim başka bir oyuncudan gelir, bu yüzden oyunun listesi dışında hiçbir şey üretilmez. `SyncRoom`, bir spawn olayı geldiğinde çağırır.

#### `make_client()` (özel)
`AnsekaiOptions`'ı (url, game key, `session_file()`'ın verdiği depolama yolu, `memory_only`, insecure_tls) ve yeni bir `AnsekaiClient` kurar, `made.rooms.on_join += SyncRoom.attach` aboneliğini yapar, client'ı döndürür. Zaman aşımları ve thread sayısı seçeneklerin varsayılanında kalır.

### `Runtime/AnsekaiIgnore.cs` — işaret bileşeni

#### `AnsekaiIgnore` (sınıf)
Boş, sealed bir `MonoBehaviour`. "Ansekai > Export Scene" editör menüsü (`Editor/World/SceneExport.cs`) bu nesneyi ve bütün çocuklarını dışa aktarılan dünyanın dışında bırakır. Yalnızca kameranın ya da client'ın tetiklemesi gereken collider'lar için kullan. Çalışma zamanı davranışı yoktur.

### `Runtime/AnsekaiSync.cs` — bir nesneyi odanın her client'ında aynı yapar

Bir nesneye `AnsekaiSync` koy. İki yetki (authority) türü vardır: **Player** (oyun çalışırken bir oyuncu onu üretir, bir karakter gibi; her karede pozunu gönderir, diğer client'lar aynı isimli bir prefab'dan kopya üretir ve küçük bir gecikmeyle akıcı çizer) ve **Server** (sahneye yerleştirilir, top ya da kapı gibi; Export Scene onu dünyayla birlikte gönderir ve sunucu onu fizikle hareket ettirir; ona dokunan bir oyuncu onu tutup Unity fiziğiyle hareket ettirebilir, sunucu yine de bu hareketleri kontrol eder). Şablonunda dünya (world) olan bir odada sunucu her hareketi kontrol eder (duvarlar, hız, zıplamalar) ve nesneyi geri koyabilir ("düzeltme", correct). Binary modlu bir oda gerekir (hata `sync_needs_binary`).

#### `Authority` (enum)
`Player` ve `Server`, yukarıda açıklandı.

#### Alanlar
Inspector: `authority_`, `key_` (editörün server nesnesine verdiği kimlik, her build'de aynı, client'ın nesneyi bulma yolu), `prefab_` (diğer client'ların ürettiği prefab'ın adı; boşsa nesnenin kendi adı), `max_speed_` (m/s, 0 = hız kontrolü yok), `step_` (varsayılan 0.3) ve `skin_` (varsayılan 0.08); bunlar yalnızca Ansekai 1.18'e kadarki sunucularda sayılır, yenilerinde her prefab'ın nasıl kontrol edildiğini panelde odanın şablonu söyler, `delay_` (varsayılan 0.1 sn, oda kopyalarının ne kadar geriden çizildiği), `only_mine_` (kopyalarda kapatılan Behaviour'lar: girdi script'leri, kamera, audio listener).
Özel durum: `room_` (`SyncRoom`), `object_` (odanın verdiği numara, öncesinde 0), `copy_` (başkasının nesnesinin kopyasında true), `spawning_` (bir spawn çağrısı yolda), `held_` (bu oyuncu şu an bir server nesnesini tutuyor), `was_kinematic_` (oda devralmadan önceki Rigidbody durumu), `retry_at_` (spawn'ı yeniden denemek için en erken zaman), `last_position_` (hız için).
Statik: `placed_` sözlüğü, açık sahnelerdeki server nesneleri için key -> AnsekaiSync.

#### Property'ler ve olay
`authority`, `key`, `is_held`, `sync_object` (odanın numarası, öncesinde 0), `is_mine` (`!copy_`), `owner` (kopyada oyuncu kimliği, kendi client'ında null), `data` (kopyaların aldığı, en fazla 1 KB'lık JsonValue; nesne odaya ulaşmadan önce ayarla), `on_corrected` olayı (oda bir hareketi geri aldı ve nesneyi oraya koydu).

#### `OnValidate()` (yalnızca editör)
Authority Server ise ve `key_` boşsa, yeni bir GUID'den 12 karakterlik bir key üretir. Key sahneyle birlikte kalır. Export Scene, bir nesnenin kopyalarına kendi key'lerini verir.

#### `OnEnable()` / `OnDisable()`
Key'i olan server nesneleri `placed_` içine kaydolur / ayrılır (yalnızca kayıtlı olan bu nesneyse ayrılır).

#### `placed(string key)` (internal statik)
Bir server nesnesini key ile arar; null key, eksik ya da yok edilmiş nesne için null döner. Dünya geldiğinde `SyncRoom` çağırır.

#### `LateUpdate()`
Ana döngü, bu karede her şey hareket ettikten sonra.
- Server authority: henüz oda yoksa hiçbir şey yapma (sahne kendi başına oynar). Tutuluyorsa `send_held()`; değilse `draw()`.
- Kopya: `draw()`.
- Kendi oyuncu nesnesi: odası güncel oda değilse `room_ended()`. Güncel oda yoksa dön. `object_ == 0` ise, spawn sürmüyorsa ve zaman `retry_at_`'e geldiyse `spawn(current)`. Aksi halde konum değişiminden hızı hesapla ve `room.sync_move`'u sunucu eksenlerindeki değerlerle çağır (nesne dururken bile, çünkü kaybolan bir düzeltme yalnızca hareketler gelirken yeniden gelir).
`SyncRoom.current` kullanır.

#### `spawn(SyncRoom room)`
`room.room.sync_spawn(options(), callback)` çağırır. Callback içinde: `spawning_`'i temizle; bileşen yok edilmişse ya da oda bu arada bitmişse, cevap ok ise ve oda bitmemişse, yeni nesneyi despawn et ve dön. Cevap başarısızsa bir uyarı logla (`sync_needs_binary` için "join the room with binary on" ekler) ve `retry_at_`'i 5 saniye sonrasına koy. Başarıda odayı, nesne numarasını, son konumu sakla ve `room.add(object_, this)` çağır.

#### `options()`
`SyncOptions` kurar: prefab (`prefab_` boşsa "(Clone)" olmadan kendi adı), data, max_speed, step, skin, sunucu eksenlerinde konum ve rotasyon. Şekil, bulunan ilk CharacterController, CapsuleCollider, SphereCollider, BoxCollider'dan alınır ve `lossyScale` ile ölçeklenir (genişlik = |x| ve |z|'nin büyüğü, boy = |y|). Merkez, nesnenin transform'uyla dönüştürülür ve sunucu eksenlerine çevrilir. Collider yoksa şekil ayarlanmaz. Ansekai 1.18'e kadarki sunucular bu şekille kontrol eder, yenilerinde odanın şablonu karar verir.

#### `capsule(made, radius, height)` (statik)
Capsule şeklini ayarlar; sunucu yalnızca düz kısmı ister, bu yüzden `height = max(height - 2*radius, 0)`.

#### `correct(SyncPose pose)` (internal)
Nesneyi odanın söylediği yere koyar. Server nesneleri için oda collider'ın gövde merkezini kontrol eder, bu yüzden önce `body_of`'tan gelen kayma ve dönüş geri alınır. CharacterController kapatılır, taşınır ve yeniden açılır (yoksa nesneyi geri taşır); kinematic olmayan bir Rigidbody için `position`/`rotation` da ayarlanır; aksi halde düz bir `SetPositionAndRotation`. `last_position_`'ı günceller ve `on_corrected`'i tetikler.

#### `become_copy(room, sync_object, owner, data)` (internal)
Bunu bir kopya olarak işaretler: odayı, numarayı, sahibi, data'yı saklar; her `only_mine_` öğesini kapatır; Rigidbody'yi kinematic yapar ve CharacterController'ı kapatır (bu client'ın fiziği nesneyi çekip götürürdü). Bir prefab örneklendikten sonra `SyncRoom` çağırır.

#### `draw()`
Oda bittiyse `room_ended()`. Değilse `sync_sample(object_, render_time(delay_))` ve gövdeyi poza göre yerleştir (sunucu eksenlerinden dönüştürülerek). Örnekler anlık görüntüler arasında harmanlanır, bu yüzden kopyalar akıcıdır.

#### `body_of(Collider, out offset, out turn)` (public statik)
Collider'ın merkez kaymasını (`lossyScale` ile ölçekli) ve yönü x ya da z olan bir CapsuleCollider için onu dik çeviren rotasyonu verir (sunucu capsule'ü y boyunca durur). Box ve sphere: yalnızca kayma. `correct`, `pose_of_body` ve `place_body` kullanır (grep: başka hiçbir dosya çağırmaz; `public static`, ama yalnızca `AnsekaiSync.cs` kullanır).

#### `pose_of_body(out position, out rotation)` (özel)
Nesnenin pivotu yerine collider merkezinin pozu: konum artı döndürülmüş kayma, rotasyon çarpı dönüş. `send_held` kullanır.

#### `place_body(position, rotation)` (özel)
Yukarıdakinin tersi, server nesneleri için: kaymayı kaldır, böylece nesne gövdesinin etrafında durur, sonra `SetPositionAndRotation`. Player nesneleri doğrudan yerleştirilir.

#### `bind_world(SyncRoom room, uint sync_object)` (internal)
Bir odanın bu server nesnesi var: odayı ve numarayı sakla, tutulmuyor, `was_kinematic_`'i hatırla ve Rigidbody'yi kinematic yap, böylece kendi fiziği bekler.

#### `authority_changed(bool mine, SyncPose pose)` (internal)
Server nesnesini kimin tuttuğu değişti. `held_`'i ayarlar, gövdeyi poza yerleştirir, `last_position_`'ı sıfırlar. Rigidbody için: (mine ve önceden kinematic değildi) hali dışında kinematic; mine ve dinamikse odanın hızını alır.

#### `send_held()`
Tutulurken her karede: gövdenin pozu, son konumdan hız, `sync_move`.

#### `room_ended()` (internal)
Server nesnesi: kinematic bayrağını geri yükle, odayı ve numarayı unut, tutulmuyor. Kopya: `Destroy(gameObject)`. Kendi nesnesi: odayı ve numarayı unut, `spawning_`'i temizle; bir sonraki odada yeniden spawn olur.

#### `OnDestroy()`
Server nesneleri hiçbir şey yapmaz. Aksi halde odası ve numarası varsa: `room_.remove(object_)`, ve kopya değilse ve oda bitmemişse `sync_despawn`.

### `Runtime/AnsekaiUnityExtensions.cs` — Unity tiplerinden çekirdek tiplere ve cihaz dili

Çekirdeğin Unity referansı olmayan kendi `Vec3` ve `Quat` tipleri vardır. Bu statik sınıf dönüştürür. `ansekai` ad alanı.

#### `to_unity(Vec3)` / `to_vec3(Vector3)` / `to_unity(Quat)` / `to_quat(Quaternion)`
Alan alan düz kopyalar, eksen değişimi yok. Oda mesajlarındaki oyun verisi için bunları kullan (Unity eksenlerinde kalır).

#### `to_server_axes(Vector3)` / `from_server_axes(Vec3)`
Senkronlu nesneler ve dünyalar sunucunun sağ elli eksenlerini kullanır (Jolt ve Godot gibi): z işaret değiştirir.

#### `to_server_axes(Quaternion)` / `from_server_axes(Quat)`
Rotasyon: x ve y işaret değiştirir (`-x, -y, z, w`). Her iki yönde aynı formül.

#### `to_json_value(Vector3)`
`JsonValue.of(Vec3)` ile `{"$v":[x,y,z]}` üretir; bir oda mesajına ya da Realtime değerine koymak için. Unity eksenleri, çevirme yok.

#### `kLanguages` (özel statik sözlük)
`SystemLanguage` -> kod ("English" -> "en", "ChineseSimplified" -> "zh-Hans", "ChineseTraditional" -> "zh-Hant", "Chinese" -> "zh", ... 30 girdi, "Turkish" -> "tr", vb.). Tabloda olmayan her dil bilinmeyen sayılır.

#### `device_language()`
`Application.systemLanguage` için kod; bilinmiyorsa boş metin (oyun o zaman varsayılan dilini alır).

#### `load_device_language(Content, done)` / `load_device_language_async(Content, cancel)`
`content.load(device_language(), ...)` / `load_async` çağırır. İstek kimliğini / bir Task döndürür.

### `Runtime/Core/AnsekaiClient.cs` — çekirdeğin giriş noktası

`public sealed partial class AnsekaiClient : IDisposable`. Bir client = bir oyun bağlantısı. Çağrılar asla bloke olmaz; callback'ler `poll` içinde, poll eden thread'de çalışır. Sınıf partial'dır: `AsyncCalls.cs` `call_async`'i ekler.

#### Yapıcılar (constructor)
`AnsekaiClient(AnsekaiOptions)`, `make_backend` ile bir backend kurar. Internal `AnsekaiClient(IBackend)`, testlerin kendi yollarını vermesine izin verir. İkisi de `auth`, `data`, `realtime`, `cache`, `content`, `plugins`, `storage`, `rooms` modüllerini oluşturur ve `backend_.set_session_listener(auth.raise)` kaydını yapar, böylece oturum değişiklikleri `Auth.on_session`'a ulaşır.

#### `make_backend(options)` (statik)
Null options için `ArgumentNullException` fırlatır. WebGL player'da `WebGLBackend(new JsBridge(), options)` döndürür; aksi halde `NativeBackend(options, SdkInfo.kName)`. Tarayıcıda native kütüphane yoktur, bu yüzden orada bir JS köprüsünün arkasındaki Web SDK çalışır.

#### Modül property'leri
`auth` (hesaplar ve misafirler), `data` (oturum açmış oyuncunun kayıtları), `realtime` (bütün oyunun paylaştığı, değişim olayları olan değerler), `cache` (kaybolan değerler: sayaçlar, kilitler), `content` (metinler ve uzak yapılandırma, remote config), `plugins` (sunucudaki oyun kodu), `storage` (oyuncu dosyaları), `rooms` (maçlar, lobiler, dünyalar).

#### `version`
Backend'den gelen SDK sürüm metni, örneğin "1.0.2".

#### `call(method, params_json, done)`
Herhangi bir modül metodunun ham çağrısı (`{"key":"level","value":3}` ile "data.set"). Null method ya da done hata fırlatır. İstek kimliğini döndürür, başlatılamıyorsa 0 (o zaman `done` bir sonraki poll'da `cannot_start` ile çalışır).

#### `cancel(ulong request)`
Bir çağrıyı durdurur; callback'i `aborted` ile çalışır.

#### `poll()`
Biten işlerin callback'lerini çalıştırır, kaç tane olduğunu döndürür. Karede bir kez yeterlidir. `AnsekaiBehaviour.Update` çağırır; client'ı kendin oluşturursan çağırmak zorundasın.
Her callback client'ı `Dispose` edebilir: arkasındaki callback'ler o zaman atılır.

#### `protocol(module)`
Bir modülün şu an kullandığı bağlantı: "http", "websocket", "webtransport", "tcp" ya da "udp".

#### `Dispose()`
Backend'i kapatır. Bir callback içinde de olur, başka bir sahne yükleyen biri gibi.

### `Runtime/Core/AnsekaiLog.cs` — SDK hatalarının gittiği yer

#### `AnsekaiLog.on_error` (statik Action<string>)
Varsayılan olarak `Console.Error`'a yazar. `AnsekaiBehaviour` onu `Debug.LogError` ile değiştirir. SDK'nın çalıştırdığı oyun kodundaki hatalar için kullanılır (hata fırlatan callback'ler), böylece tek bir kötü callback poll'u öldürmez (çağıranlar bölüm 2'deki backend'lerdedir).

### `Runtime/Core/AnsekaiOptions.cs` — bir client'ın başlangıç ayarları

#### `AnsekaiOptions` (sınıf) alanları
Alanlar native SDK seçeneklerini yansıtır. `url` (sunucu adresi, örn. https://ansekai.dev), `game_key`, `storage_path` (oturum ve oyun evi için bir dosya; null = bellekte; WebGL derlemesi onun yerine sayfanın deposunu kullanır), `memory_only` (varsayılan false; token her platformda bellekte kalır ve sayfada saklanmış oturum silinir), `timeout_ms` (varsayılan 10000, çağrı başına), `threads` (varsayılan 3, aynı anda ağ bekleyen çağrılar), `ca_pem` (PEM biçiminde ek güvenilen kökler), `insecure_tls` (sertifika kontrolünü yalnızca localhost ve 127.x için atlar; diğer hostlar her zaman kontrol edilir).

### `Runtime/Core/AnsekaiResult.cs` — ham bir çağrının nasıl bittiği

#### `AnsekaiResult` (sınıf)
Salt okunur alanlar: `request` (kimlik, hiç başlamadıysa 0), `status` (HTTP durumu, 0 = cevap yok), `error` (`not_signed_in`, `network_error`, `timeout` gibi kod; başarıda null), `retry_after` (saniye, `rate_limited` ile), `body` (JSON cevap, yoksa "null"), `protocol` (modülün istediği bağlantı, bu doğruysa boş), `body_bytes` (yalnızca belleğe indirme için). `ok` property'si = `error == null`. Yapıcı hepsini alır (body_bytes isteğe bağlı).

### `Runtime/Core/SessionFile.cs` — oturumun durduğu dosya

#### `path(folder, url, game_key)` (internal static)
`<folder>/ansekai-<16 hex>.json`; 16 hex basamak, adresin ve anahtarın FNV-1a'sıdır, yani aynı ürünün başka sunucu ya da oyun kullanan iki derlemesi birbirinin oturumunu asla okumaz. Url'nin sonundaki eğik çizgi bir şey değiştirmez; başka bir url ya da anahtar başka bir dosyadır, bu yüzden onları değiştiren bir oyun `storage_path`'i kendisi vermezse oyuncularının oturumu kapanır. Önceki sürümler her oturumu `ansekai.json` içinde tutardı: kendi dosyası henüz yoksa o dosya buraya taşınır, böylece oyuncu güncellemeden sonra oturumda kalır ve onu yalnızca ilk başlayan client alır.

#### `forget(folder, url, game_key)` (internal static)
O dosyayı siler, `keep_session_`'ı kapatan bir oyun için.

### `Runtime/Core/ErrorCodes.cs` — hata kodu metinleri

#### `ErrorCodes` (statik sınıf) sabitleri
Aşağıdaki sabitler tablosunda listelidir. `AnsekaiResult.error` içindeki kodlardır: bazıları sunucudan gelir, bazılarını SDK status 0 ile yapar (`network_error`, `connection_lost`, `timeout`, `certificate_error`, `tls_error`, `aborted`, `cannot_start`). `network_error`'dan sonra hiçbir sunucu çağrıyı çalıştırmamıştır, `connection_lost` ve `timeout`'tan sonra çalıştırmış olabilir: bir yazma yeniden gitmeden önce orada olanı okuyun. Bu parçada yalnızca `kNoContent` kullanılır (`Content.load` içinde).

### `Runtime/Core/JsonValue.cs` — küçük bir JSON kütüphanesi

Paket başka paket gerektirmesin diye elle yazılmış bir JSON değeri. Değişmez (immutable) türler, değiştirilebilir object/array kurucuları.

#### `JsonKind` (enum)
`Null, Bool, Number, String, Array, Object`.

#### `JsonValue` (sınıf), durum ve yapıcılar
Özel alanlar `text_`, `number_`, `flag_`, `items_`, `fields_` (sıralı anahtar/değer çiftleri listesi, böylece alan sırası korunur). Her tür için özel yapıcılar. `kind`, `is_null` property'leri. Statik `kNull` paylaşılan null değeri.

#### `of(string)`, `of(double)`, `of(bool)`
Değer üretir. `of(null string)`, `kNull` verir.

#### `of(Vec3)`
`{"$v":[x,y,z]}` üretir, sunucunun bir vektörü okuma biçimi.

#### `make_array()` / `make_object()`
Boş dizi / nesne.

#### `set(key, value)` ve aşırı yüklemeler `set(key, string)`, `set(key, double)`, `set(key, bool)`
Bir nesnenin alanını ekler ya da değiştirir (nesne değilse `InvalidOperationException` fırlatır); null değer `kNull` olur. Kendini döndürür, böylece zincirleyebilirsin. **Null string** ile string aşırı yüklemesi **alanı dışarıda bırakır** (ayarlanmamış isteğe bağlı parametreler böyle düşürülür); gerçek bir null yazmak için `set(key, JsonValue.kNull)` kullan.

#### `add(value)`
Bir diziye ekler (dizi değilse fırlatır); null `kNull` olur; zincirlenebilir.

#### `get(string)`, `get(int)`, indexer'lar `this[string]`, `this[int]`
Bir alanı/öğeyi okur. Eksik olan ya da yanlış türde olan `kNull` verir, böylece `a["b"]["c"]` asla hata fırlatmaz.

#### `has(key)`, `count`, `keys()`, `items()`
Nesnede key var mı; dizi/nesnenin öğe sayısı (diğerleri için 0); key'leri sırala; dizi öğelerini sırala.

#### `as_string`, `as_number`, `as_long`, `as_bool`
Tür farklıysa yedek (fallback) değerle okur (istisna yok). `as_long` bir double'ı keser.

#### `try_vec3(out Vec3)`
Değer `{"$v":[x,y,z]}` (3 öğe) ya da sayılardan oluşan `{"x","y","z"}` ise true, oda mesajlarının getirdiği gibi.

#### `parse(string)`
Oldukça katı bir ayrıştırıcı. Null `ArgumentNullException` fırlatır; kötü JSON `FormatException("bad JSON at <index>: why")` fırlatır; değerden sonraki metin hatadır.

#### `try_parse(string)`
Null girdi ya da `FormatException` için null. Cevapları okumak için her yerde kullanılır.

#### `to_json()` / `ToString()`
Sıkıştırılmış (compact) JSON metni.

#### `write(StringBuilder)` (özel)
Türe göre yazar. 1e15'in altındaki tam sayılar tam sayı olarak basılır; diğerleri invariant culture ile gidiş-dönüş "R" biçimini kullanır.

#### `write_text` (özel statik)
`"`, `\`, satır sonu, CR, tab karakterlerini kaçırır (escape); 0x20 altındaki diğer karakterler `\uXXXX` olur.

#### `Reader` (özel sınıf)
Metotlar: `at_end`, `fail(why)` (FormatException'ı kurar), `skip_space`, `read_value` (ilk karaktere göre dağıtır), `expect(word)` (true/false/null), `nested(read)` (seviyeleri sayar: `kMaxDepth` 300'den derin metin reddedilir, sunucu 256 okur), `read_object`, `read_array`, `read_text` (`\uXXXX` dahil kaçışları işler; bir surrogate çifti iki karakter olur, .NET string'leri için sorun değil), `read_number` (`+-0123456789.eE` karakterlerini alır, sonra invariant culture ile `double.TryParse`). Sınır durumlar: bir nesnedeki yinelenen key'ler listede tutulur (get ilkini döndürür); sayıların hepsi double olur, bu yüzden 2^53 üzerindeki 64 bitlik bir tam sayı hassasiyet kaybeder.

### `Runtime/Core/Auth.cs` — hesaplar ve misafirler

#### `AuthResult` (sınıf)
`AnsekaiResult result` ve `Player player` değerlerini sarar (ok ise cevabın "player" alanından, değilse null). `ok`, `error` property'leri.

#### `Auth` (sınıf, partial)
Bir oyunun oyuncuları: e-postalı hesaplar ya da e-postasız misafirler. Oturum çalıştırmalar arasında cihazda kalır. `AnsekaiClient` tarafından içeride oluşturulur.

#### `on_session` (olay)
Oturum açmış oyuncudaki her değişiklik (örn. sunucu oturumu bitirdi), böylece girişi gösterebilirsin. Poll içinde çalışır. Internal `raise` ile tetiklenir.

#### `player`
Bu cihazın oturum açmış oyuncusu, sunucuya sormadan (`backend_.player_json()`), kimse yoksa null.

#### `register(email, password, done)`, `login(...)`, `upgrade(...)`
Özel `account` aracılığıyla `{"email","password"}` ile `auth.register`, `auth.login`, `auth.upgrade` metotları. `upgrade`, bu cihazın misafirine bir e-posta ve parola verir.

#### `guest(done)`
`auth.guest`: hesapsız başla; oyunda misafirler açık olmalı.

#### `google(id_token, done)` / `upgrade_google(id_token, done)`
`{"idToken"}` ile `auth.google` / `auth.upgrade`. Oyunda Google açık olmalı ve client ID panelde ayarlanmış olmalı. Yeni bir Google hesabı oyuncu olur; e-postasını kaydetmiş bir oyuncu onu alır. `upgrade_google`, misafirin kimliğini ve kayıtlarını korur.

#### `EmailChange` (sınıf)
`change_email` çağrısının cevabı: `ticket` ve `current_code`; hesabın şu anki adresine de ayrı bir kod gittiyse `current_code` true olur. `from_json`, JSON bir nesne değilse null döndürür.

#### `forgot_password(email, done, language = null)` / `reset_password(ticket, code, password, done)`
`{"email","locale"}` ile `auth.forgot` mail ile bir kod gönderir, `Reply<string>`'in değeri ticket'tır. Kimsede olmayan bir e-posta için de gelir, böylece kimin oynadığı öğrenilemez. `{"ticket","code","password"}` ile `auth.reset` yeni parolayı koyar; kimseye oturum açmaz ve oyuncunun bütün oturumlarını bitirir. İkisi de oturum açmış bir oyuncu istemez.

#### `verify_email(done, language = null)` / `change_email(email, password, done, language = null)` / `confirm_email(ticket, code, done, current_code = null)`
`auth.verify`, oturum açmış oyuncuya mail ile bir kod gönderir ve ticket verir. `{"email","password","locale"}` ile `auth.email` başka bir e-posta ister; yeni adrese bir kod gider, oyuncu eskisini doğruladıysa ona da bir kod gider. `{"ticket","code","currentCode"}` ile `auth.confirm` ikisinden birini bitirir: cevap oyuncuyu `verified` true olarak verir, oturum sürer ve `on_session` `Upgraded` der. Bir değişiklikten sonra oyuncunun diğer bütün oturumları biter. Yalnızca Google ile giren oyuncunun parolası yoktur: doğrulanmış bir e-posta yeter, `verify_first` önce doğrulamayı ister. Misafirin e-postası yoktur ve `no_email` alır, yanlış parola `invalid_credentials`, başka bir oyuncunun adresi `email_taken` olur.

#### `logout(done)`
`auth.logout`. Sunucuya ulaşılamasa bile oyuncu bu cihazdan gider.

#### `me(done)`
`auth.me`: sunucuya kimin oturum açtığını sorar.

#### `raise(SessionChange)` (internal), `account(...)`, `mail_code(...)`, `send(...)` (özel)
`send`, null `done` için hata fırlatır, parametreleri serileştirir (null olabilir) ve `backend_.call` çağırır, sonucu `AuthResult` içine sarar. `mail_code` dili ekler ve cevabın ticket'ını okur. Her public metot istek kimliğini döndürür (0 = başlatılamadı).

### `Runtime/Core/Cache.cs` — kaybolan değerler

#### `CacheEntry`
Salt okunur: `key`, `value`, `tier` ("memory" ya da "disk"), `expires_at` (cache'in yer ihtiyacı olana kadar kalıyorsa null). `from_json`, JSON bir nesne değilse null döndürür (`key`, `value`, `tier`, `expiresAt` anahtarlarını okur).

#### `CacheOptions`
`tier` ("memory" en hızlısıdır; "disk" daha çok tutar ve bulut kayıtlarından (cloud saves) sayılır), `ttl` (saniye, en fazla 30 gün, 0 onu dışarıda bırakır; "30 gün" sınırını sunucu uygular, burada belirsiz). Internal `into(parameters)`, tier'ı (null ise atlanır) ve ttl'i (yalnızca > 0 ise) ekler.

#### `Cache` (sınıf)
Hiçbir şey sunucu yeniden başlatmasından sağ çıkmaz; önemli olanı Player Data'da tut.
- `get(key, done, shared=false)` -> `cache.get`; `shared` bütün oyunun bir key'ini okur (bunları sunucu kodu yazar). Eksik ya da süresi dolmuş: `not_found` (belirsiz: tam metin; sabitler listesinde `key_not_found` var).
- `set(key, value, done, options)` -> `cache.set`.
- `set_if_absent(...)` -> `onlyIfAbsent:true` ile `cache.set`; biri önce davrandıysa `key_exists` ile biter.
- `delete(key, done)` -> `cache.delete`; `Reply<bool>`, başarıda true.
- `increment(key, by, done, options)` -> `cache.increment`; eksik key sıfırdan başlar; seçenekler yalnızca yeni bir key için geçerlidir.
- `entry` (özel) `json["entry"]`'yi okur; `with` (özel statik) seçenekleri birleştirir.

### `Runtime/Core/Content.cs` — metinler ve uzak yapılandırma

Birçok dilde metinler ve panelin yayınladığı uzak yapılandırma (remote config). Cihaz son sürümü tutar: yeni bir şey olmadan başlama tek küçük bir istektir; çevrimdışı başlama tutulan sürümü alır. Durum: `texts_`, `config_` (JSON nesneleri).

#### `language`, `version`
Yüklenen metinlerin dili (ilk yüklemeden önce boş) ve canlı sürüm (öncesinde 0).

#### `load(language, done)`
Metinleri ve yapılandırmayı alır; null language = oyunun varsayılanı. `backend_.content` çağırır. Body bir JSON nesnesiyse tutulur (`keep`); hata `no_content` ise (oyun hiçbir şey yayınlamamış) boş nesneler tutulur. `done`, `Reply<bool>` alır; değer yalnızca bir nesne geldiyse true'dur. Null `done` için fırlatır. Not: `no_content` sonrasında değer false'tur, bu yüzden kendi metinlerini göster.

#### `text(key, parameters=null, fallback=null)`
Metni döndürür; eksikse `fallback`'i, o da yoksa key'in kendisini. `{name}` yer tutucuları (placeholder) invariant culture ile `parameters`'tan doldurulur. Örnek: "Hello {name}" metni ve `{ "name": "Ann" }` ile "Hello Ann" olur.

#### `has(key)`
Yüklenen sürümde bu metin var mı.

#### `get_bool`, `get_long`, `get_int`, `get_double`, `get_float`, `get_string`, `get_json`
Eksik ya da başka türdeyse yedek değerli uzak yapılandırma değerleri. `get_json` değeri olduğu gibi ya da JSON null olarak döndürür. `get_int`'in bir long'u int'e çevirdiğine dikkat (taşabilir).

#### `keep(json)` (özel)
Bir cevaptan `texts`, `config`, `language`, `version` değerlerini saklar.

### `Runtime/Core/Data.cs` — Player Data

#### `DataEntry`
`key`, `value`, `version` (her yazmayla artar), `updated_at`, `access` ("private", "public" ya da "server"). `from_json` nesne olmayanlar için null.

#### `Data` (sınıf)
Her çağrı oturum açmış oyuncuya aittir.
- `get(key, done, player_id=null)` -> `data.get`; başka bir oyuncununkinde yalnızca public key'ler cevap verir; eksik: not found.
- `list(done, player_id=null)` -> `data.list`; görünen her key'i okur, `Reply<IReadOnlyList<DataEntry>>`.
- `set(key, value, done, version=null)` -> `data.set`; `version` ile, key o günden beri değiştiyse yazma reddedilir; 0 key'in var olmaması gerektiği anlamına gelir.
- `delete(key, done, version=null)` -> `data.delete`; `Reply<bool>`.
- `increment(key, by, done)` -> `data.increment` atomik olarak; eksik key sıfırdan başlar.
- `entry` (özel), `with_version` (internal statik; bölüm 2'de Realtime da kullanır).

### `Runtime/Core/AsyncCalls.cs` — her çağrının Task sürümleri

Bir başlık yorumu kuralları verir: callback'li her çağrının `Task` döndüren bir `*_async` ikizi vardır. Task, poll eden thread'de (Unity ana thread'i) `poll` içinde tamamlanır, bu yüzden `await` sonrasındaki kod sahneye dokunabilir. Task ikizleri `Auth`, `Data`, `Cache`, `Content`, `Plugins`, `Realtime`, `Storage`, `Rooms`, `Room` ve `AnsekaiClient` `partial` sınıflarında yaşar; `Calls` (internal, `Runtime/Core/Reply.cs` içinde, bölüm 2) `send<T>` ve `wait<T>`'yi tutar. Bir `CancellationToken` çağrıyı iptal eder ve sonuç `aborted` der. **`Wait` ya da `Result` ile asla bloke etme**: Task'ın tamamlanması için poll çalışmalı, yani kilitlenirsin (deadlock). Hepsi `Calls.wait<T>(backend_, done => original(...), cancel)` üzerinde tek satırlıktır.

Girdiler (isimler; parametreler, eklenmiş isteğe bağlı `cancel` ile callback metodunun parametreleridir):
- `AnsekaiClient.call_async(method, params_json=null)`.
- `Auth`: `register_async`, `login_async`, `guest_async`, `upgrade_async`, `google_async`, `upgrade_google_async`, `forgot_password_async`, `reset_password_async`, `verify_email_async`, `change_email_async`, `confirm_email_async`, `logout_async`, `me_async`.
- `Data`: `get_async`, `list_async`, `set_async`, `delete_async`, `increment_async`.
- `Cache`: `get_async`, `set_async`, `set_if_absent_async`, `delete_async`, `increment_async`.
- `Content`: `load_async`.
- `Plugins`: `call_async(name, parameters)`.
- `Realtime`: `get_async`, `list_async(path, after, limit)`, `set_async`, `delete_async`.
- `Storage`: `upload_async`, `upload_file_async`, `replace_async`, `download_async`, `download_file_async`, `info_async`, `list_async`, `update_async`, `move_async`, `delete_async`, `url_async`.
- `Rooms`: `match_async` (sıradan çıkmak için token'ı iptal et), `current_async`, `create_async`, `list_async`, `regions_async`.
- `Room`: `send_async`.
Parametre sırasının callback metotlarından farklı olduğuna dikkat: Task ikizlerinde isteğe bağlı `version`/`player_id` vb. `cancel`'dan önce gelir ve `done` düşer.

### `Runtime/Core/IBackend.cs` — sunucuya giden bir yolun yapması gerekenler

`internal interface IBackend : IDisposable`. İki gerçekleştirme: `NativeBackend` (libansekai) ve `WebGLBackend` (`IWebBridge` üzerinden Web SDK), ayrıca bir test gerçekleştirmesi. Üyeler: `version()`; `call`, `cancel`; `closed` olayı (backend kapandığında bir kez, bekleyen callback'ler düşürüldükten sonra); `is_closed()`; `poll()`; `protocol(module)`; `set_session_listener`; `player_json()`; storage `upload`, `upload_file`, `download`, `download_file`, `transfer_progress`, `cancel_transfer` (bir yüklemenin baytları dönmeden önce kopyalanır; bellek içi indirme `body_bytes` verir); `content(language, done)`; rooms `match`, `cancel_match`, `set_assigned_listener`, `join(room_id, binary, listener)`, `room_send`, `room_input`, `room_leave`, `room_protocol`, `room_time`, `room_ping`, `room_render_time(room, delay)`, `room_state_json`; sync `sync_spawn`, `sync_despawn`, `sync_move(room, object, in SyncPose)`, `sync_sample(..., out SyncPose)` (yapamadıklarında false, orada olmayan bir nesne gibi); Realtime Database için `subscribe(path, listener)` / `unsubscribe` (kimlik ya da 0 döndürür).

### `Runtime/Core/JsBridge.cs` — JavaScript'e WebGL yolu

Yalnızca bir WebGL player'da derlenir (`UNITY_WEBGL && !UNITY_EDITOR`). jslib `Runtime/Plugins/WebGL/ansekai.jslib` dosyasıdır, `WebGL~/build.mjs` tarafından üretilir.

#### `JsBridge : IWebBridge`
Import'lar (`__Internal`): `ansekai_web_command`, `ansekai_web_free`, `ansekai_web_put`, `ansekai_web_take_size`, `ansekai_web_take`.
- `command(name, args_json)`: ikisi için UTF-8 metin ayırır, JS'i çağırır, cevap metnini okur (işaretçi sıfırsa null), cevabı ve iki geçici metni serbest bırakır (her zaman, `finally` ile).
- `put(token, data)`: baytları bir token altında JS'e iter (yüklemeler için kullanılır).
- `take_size(token)`: token için bekleyen baytların boyutu.
- `take(token)`: onları dışarı kopyalar; boyut negatifse null.
`Utf8` yardımcısı bölüm 2'dedir (belirsiz: burada okunmadı).

### `Runtime/Core/MonoPInvokeCallbackAttribute.cs` — IL2CPP yardımcısı

Yalnızca `!UNITY_5_3_OR_NEWER` iken derlenir (birim testleri gibi Unity dışında). `AOT.MonoPInvokeCallbackAttribute(Type)` tanımlar, böylece native callback'lerde kullanılan aynı attribute adı orada derlenir. Unity içinde gerçeği kullanılır. IL2CPP'nin, native kodun geri çağırdığı metotları bulması için attribute'a ihtiyacı vardır.

### `Runtime/Core/Native.cs` — libansekai içine P/Invoke

WebGL player dışında derlenir. `internal static class Native`.

#### `kLibrary`
iOS player'da `"__Internal"` (native SDK uygulamaya bağlanır), diğerlerinde `"ansekai"`.

#### Struct'lar (`StructLayout.Sequential`, C başlığı `ansekai.h` ile eşleşmeli)
`Options` (size, url, game_key, storage_path, timeout_ms, threads, ca_pem, insecure_tls, sdk), `Result` (request, status, error, retry_after, body, protocol, body_size), `SessionChange` (reason, player, error), `Change` (subscription, path, value, deleted, revision), `RoomEventData` (room, type, data, error), `SyncOptions` (size, prefab, data, shape, radius, height, box_x/y/z, center_x/y/z, max_speed, step, skin, position_x/y/z, rotation_x/y/z/w; diziler alanlara bölünmüştür, böylece blittable kalır). Metinler `IntPtr`'dır (çağıranın ayırdığı UTF-8). Bir alanın sırasını ya da tipini değiştirmek kütüphaneyi sessizce bozar: `ansekai.h` ile uyumlu tut.

#### Delegate'ler (cdecl)
`RoomCallback`, `AssignedCallback`, `ChangeCallback`, `ResultCallback`, `SessionCallback`: hepsi `(IntPtr user, IntPtr data)`. Arkalarındaki yönetilen (managed) metotlar statik olmalı ve IL2CPP için `[MonoPInvokeCallback]` taşımalıdır (`NativeBackend` içinde yaşarlar, bölüm 2).

#### Fonksiyonlar (her C fonksiyonu için bir DllImport)
`ansekai_version`, `ansekai_options_init`, `ansekai_create`, `ansekai_destroy`, `ansekai_poll`, `ansekai_call`, `ansekai_cancel`, `ansekai_protocol`, `ansekai_on_session`, `ansekai_player`, `ansekai_subscribe`, `ansekai_unsubscribe`, `ansekai_upload`, `ansekai_upload_file`, `ansekai_download`, `ansekai_download_file`, `ansekai_transfer_progress`, `ansekai_cancel_transfer`, `ansekai_content`, `ansekai_match`, `ansekai_cancel_match`, `ansekai_on_assigned`, `ansekai_join`, `ansekai_room_send`, `ansekai_room_input`, `ansekai_room_leave`, `ansekai_room_protocol`, `ansekai_room_time`, `ansekai_room_ping`, `ansekai_room_render_time`, `ansekai_room_state`, `ansekai_sync_options_init`, `ansekai_sync_spawn`, `ansekai_sync_despawn`, `ansekai_sync_move`, `ansekai_sync_sample`. İşaretçi döndürenler (`IntPtr`) kütüphanenin sahip olduğu metinlerdir; yönetilen taraf onları kopyalar. `ansekai_player` ve `ansekai_room_state`, çağıranın tamponunu doldurur ve gereken boyutu döndürür. Hepsi `NativeBackend`'den çağrılır (bölüm 2).

## Ayarlar, sabitler ve sınırlar

| Ad | Değer | Anlamı |
|---|---|---|
| `AnsekaiOptions.timeout_ms` | 10000 | Tek bir çağrının zaman aşımı |
| `AnsekaiOptions.threads` | 3 | Aynı anda ağ bekleyen çağrılar |
| `AnsekaiOptions.insecure_tls` | false | Yalnızca localhost / 127.x için kontrolleri atlar |
| session file | `persistentDataPath/ansekai-<16 hex>.json` | Unity bileşeninin oturumu tuttuğu yer |
| `AnsekaiBehaviour.keep_between_scenes_` | true | DontDestroyOnLoad |
| `AnsekaiSync.step_` | 0.3 | Duvar sayılmayan basamak yüksekliği |
| `AnsekaiSync.skin_` | 0.08 | Çarpma sayılmayan duvar temas mesafesi |
| `AnsekaiSync.delay_` | 0.1 s | Kopyaların çizim gecikmesi |
| `AnsekaiSync.max_speed_` | 0 | Hız kontrolü yok, yalnızca Ansekai 1.18'e kadarki sunucularda sayılır |
| `AnsekaiSync` spawn retry | 5 s | Başarısız bir spawn sonrası bekleme |
| `AnsekaiSync.data` | up to 1 KB | Kopyaların aldığı JSON |
| `CacheOptions.ttl` | 0 = unset; max 30 days | Yaşam süresi, saniye |
| `Native.kLibrary` | "ansekai" / "__Internal" (iOS) | Kütüphane adı |
| `ErrorCodes.kNotSignedIn` | not_signed_in | Oturum açmış oyuncu yok |
| `kTokenExpired` | token_expired | Oturum token'ının süresi doldu |
| `kKeyNotFound` | key_not_found | Key eksik |
| `kEmailTaken` | email_taken | E-posta zaten kayıtlı |
| `kMailOff` | mail_off | Oyunun panelde bir mail hesabı yok, kod gönderilemez |
| `kWrongCode` | wrong_code | Kod, maildeki kod değil |
| `kCodeExpired` | code_expired | Beş yanlış kod, süresi dolmuş ya da kullanılmış bir ticket: yeni bir kod iste |
| `kAlreadyVerified` | already_verified | E-posta zaten doğrulanmış |
| `kVerifyFirst` | verify_first | Parolası olmayan oyuncu, e-postayı değiştirmeden önce doğrular |
| `kPathNotFound` | path_not_found | Realtime yolu eksik |
| `kNoContent` | no_content | Oyun metin/yapılandırma yayınlamadı |
| `kKeyExists` | key_exists | `set_if_absent` kaybetti |
| `kFileNotFound` | file_not_found | Storage dosyası eksik |
| `kSdkOff` | sdk_off | (belirsiz: oyun için SDK erişimi kapalı, sunucudan gelir) |
| `kRateLimited` | rate_limited | `retry_after` saniye bekle |
| `kServerError` | server_error | Sunucu başarısız oldu |
| `kNetworkError` | network_error | Hiçbir sunucu çağrıyı çalıştırmadı, status 0 |
| `kConnectionLost` | connection_lost | Gitti, cevaptan önce bağlantı koptu: çalışmış olabilir |
| `kTimeout` | timeout | Çağrı çok uzun sürdü |
| `kCertificateError` | certificate_error | Sertifika kontrolü başarısız |
| `kTlsError` | tls_error | TLS başarısız |
| `kUnknownMethod` | unknown_method | Metot adı bilinmiyor |
| `kAborted` | aborted | İptal edildi |
| `kOutOfMemory` | out_of_memory | Cevap cihazın belleğine sığmıyor; büyük bir dosyayı `download_file` diske yazar |
| `kCannotStart` | cannot_start | Çağrı hiç başlamadı (örn. parametreler bir JSON nesnesi değil) |

## Isıran şeyler

- Callback'ler yalnızca `poll` içinde çalışır. Hiçbir şey poll etmiyorsa (`AnsekaiBehaviour.Update` yok ya da client'a hiç dokunulmadığı için `client_` null), hiçbir şey tamamlanmaz.
- `*_async` Task'ları üzerinde asla `.Wait()` / `.Result` kullanma: kilitlenir, çünkü Task `poll` içinde tamamlanır.
- Mail ile gelen kodların çağrıları, `Auth`'un her çağrısı gibi `ansekai_call`'ın metotlarıdır; `Native.cs` içinde kendi fonksiyonları yoktur. Onlardan önceki bir native kütüphane ya da Web SDK böyle bir çağrıyı `unknown_method` ile bitirir, client her zamanki gibi başlar ve geri kalanını yapar.
- `Auth.player`, bu cihazdaki son girişin ya da `Upgraded`'ın oyuncusudur. Başka bir cihazda doğrulanan e-posta `me` ile görünür, `verify_email` ise `already_verified` der.
- `AnsekaiBehaviour.client` tembeldir; `Update` yalnızca var olan bir client'ı poll eder.
- `OnDestroy` client'ı dispose eder; bekleyen callback'ler düşürülür, `aborted` ile çalışmazlar.
- `JsonValue.set(key, string)` içindeki null bir string alanı dışarıda bırakır; bu isteğe bağlı parametreler için bilerek yapılmıştır. Gerçek bir null için `kNull` kullan.
- JSON'daki sayılar double'dır; büyük 64 bitlik kimlikler 2^53 üzerinde hassasiyet kaybeder.
- İki eksen sistemi: senkronlu nesneler ve dünyalar sunucu eksenlerini kullanır (z çevrilmiş); oda mesajı vektörleri Unity eksenlerinde kalır. `to_vec3` ile `to_server_axes`'i karıştırma.
- `AnsekaiSync`: `data` nesne odaya ulaşmadan önce ayarlanmalıdır. Odalara binary açık olarak katılınmalıdır, yoksa spawn `sync_needs_binary` ile başarısız olur ve her 5 sn'de yeniden dener. CharacterController ve kinematic olmayan Rigidbody, `correct` içindeki özel yolla taşınmalıdır, yoksa nesneyi geri taşırlar.
- Yalnızca en yeni `AnsekaiBehaviour` `current_` olur; prefab'lar ve `player_id` ondan gelir.
- `Native` struct düzenleri `ansekai.h` ile tam eşleşmelidir; C#'a geri çağrılar IL2CPP'de `[MonoPInvokeCallback]` ister.
- `insecure_tls` uzak bir hosta ulaşmak için kullanılamaz; yalnızca yerel olanları etkiler.

## Nasıl değiştirilir

1. **Var olan bir modüle yeni bir çağrı ekle** (diyelim `Data.rename`): metodu `Runtime/Core/Data.cs` içine ekle, bir `JsonValue` nesnesi kurup `Calls.send(backend_, "data.rename", params, read_fn, done)` kullan; `rename_async` ikizini `Runtime/Core/AsyncCalls.cs` içinde `partial class Data` altına ekle. Metot adı metni sunucuda ve native SDK'da var olmalıdır.
2. **Yeni bir modül ekle**: `Runtime/Core/` içinde, `IBackend` alan internal bir yapıcısı olan bir `partial class` dosyası yap; `AnsekaiClient` içine (yapıcıda) bir property ve kurulum satırı ekle; `*_async` ikizlerini `AsyncCalls.cs` içine ekle.
3. **Yeni bir native fonksiyon ekle**: `Runtime/Core/Native.cs` içine bir `[DllImport]` satırı ekle (ve struct'ları `ansekai.h` ile uyumlu tut), metodu `IBackend`'e ekle, `NativeBackend` ve `WebGLBackend` (bölüm 2) ile test backend'inde gerçekleştir.
4. **Yeni bir hata kodu ekle**: `Runtime/Core/ErrorCodes.cs` içine bir `const string` ekle; değer, sunucunun ya da SDK'nın `AnsekaiResult.error` içine koyduğu tam metin olmalıdır.
5. **Yeni bir cihaz dilini destekle**: `Runtime/AnsekaiUnityExtensions.cs` içindeki `kLanguages`'e bir `[SystemLanguage.X] = "code"` girdisi ekle.
6. **Bileşene bir ayar ekle**: `AnsekaiBehaviour` içine bir `[SerializeField]` ekle, `make_client` içinde geçir ve native taraf ihtiyaç duyuyorsa alanı `AnsekaiOptions`'a ve `Native.Options` / `NativeBackend`'e ekle.
