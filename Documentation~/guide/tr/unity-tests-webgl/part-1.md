# unity-tests-webgl — bölüm 1: Cube Party örneği ve Core.Tests test paketi

## Bu bölüm ne anlatıyor

Bu bölüm, Unity SDK deposunda (Ansekai-Unity) bulunan iki şeyi kapsar.

Birincisi **Cube Party örneği** (`Samples~/CubeParty`). Ansekai, oyunlar için bir backend'dir (arka uç): oyunu Unity'de yaparsınız, Ansekai de hesapları, kayıtlı verileri, dosyaları, odaları ve benzerlerini sağlar. **Oda** (room), sunucuda çalışan ve oyuncuların buluştuğu tek bir maçtır. **Plugin**, sunucuda çalışan bir betiktir. **Kumi**, Ansekai'nin görsel betik aracıdır: panelde (yönetim web sitesi) bir graf çizersiniz ve Kumi bundan **Luau** kodu üretir (Luau küçük ve güvenli bir betik dilidir). Cube Party küçük bir çok oyunculu oyundur: her oyuncu aynı arenada bir küptür, oda parlayan mücevherler (gem) bırakır ve bir mücevhere ilk dokunan küp bir puan alır. Tek bir C# betiğinden (`CubeParty.cs`) ve Kumi'nin yazdığı sunucu betiğinden (`cubes.luau`) oluşur. C# betiği tüm sahneyi çalışma anında kurar, bu yüzden kullanıcının onu boş bir nesneye koyması yeterlidir.

İkincisi **Core.Tests** projesi (`Tests~/Core.Tests`), ve bunun ilk yarısı (kalanı bölüm 2'de). Bunlar Unity SDK'nın "Core" kısmı için yazılmış xunit testleridir (xunit, yaygın .NET test kütüphanesidir). Core, `UnityEngine` referansı olmayan kısımdır; bu yüzden Unity editörü dışında, düz `dotnet test` ile derlenir ve çalışır. Core'un iki **backend**'i vardır (backend, bir çağrının sunucuya giderken izlediği yoldur): **native** yol, yani `libansekai` adlı bir C kütüphanesi (Unity dışında derlenen native SDK, P/Invoke ile yüklenir; P/Invoke, C#'ın C'yi çağırma yoludur) ve **WebGL** yolu, yani `node` içinde çalıştırılan bir "köprü" (bridge) arkasındaki Web SDK (JavaScript). Testlerin çoğu gerçek bir Ansekai sunucusu ve gerçek bir test oyunuyla konuşur. Ortam değişkenleri gerekir; olmazsa testler atlanır (başarısız sayılmaz).

Karşınıza çıkacak sözcükler: **main** = merkezi Ansekai sunucusu; **home** = bir odanın çalıştığı sunucu; **Tsunagi** = Ansekai'nin üzerine kurulduğu io_uring ağ motoru; **Kura** = dosyalar için kullanılan nesne deposu (object store); **world** (dünya) = sunucunun hamleleri denetlemek için kullandığı, zemin ve duvarlardan oluşan bir seviye; **sync** = AnsekaiSync, nesnelerin (örneğin bir kahramanın) oyuncular arasında eşzamanlı tutulmasını sağlayan ve hamleleri sunucunun denetlediği özellik.

## Baştan sona nasıl çalışır

### Örnek

```
press Play
  Start()                      -> make_arena(), build AnsekaiClient
    auth.me_async / guest_async  -> sign in (guest if nobody is signed in)
    rooms.list_async("cubes")    -> find an open arena, or rooms.create_async
    rooms.join(id, on_event)     -> Room
  on_event(Joined)             -> send "hello", spawn_cube() -> room_.sync_spawn
  every frame: Update()
    client_.poll()               -> SDK callbacks run HERE, on the main thread
    draw other cubes (sync_sample), move_ball, move my cube, sync_move
  room events: State / SyncSpawned / SyncDespawned / SyncCorrected / SyncAuthority
```

Sunucuda `cubes.luau`, mücevherleri ve skorları tutar. Her tick'te (sunucu döngüsü adımı) her oyuncunun küpünün konumunu okur (`ansekai.room.sync.position`); küp bir mücevhere yakınsa bir puan ekler, mücevheri yeni bir yere taşır, durumu yazar ve bir "pick" mesajı yayınlar (broadcast).

### Testler

Her test sınıfında aynı küçük yardımcılar bulunur:

```
connect()/signed_in()   read ANSEKAI_URL + ANSEKAI_KEY, Skip if missing
start a call            client.something(..., callback)  -> returns a request id (0 = could not start)
until()/finish()/pump() loop: client.poll(); Thread.Sleep(5);  until the callback or Task is done
assert                  on the Reply / AnsekaiResult
```

Ana fikir şudur: **oyun `client.poll()` çağırana kadar hiçbir şey tamamlanmaz**. `poll()`, callback'leri (geri çağırma) onu çağıran thread üzerinde çalıştıran şeydir. Bir oyunda kare başına bir kez çağrılır. Bir testte bunu küçük bir döngü yapar; döngünün bir zaman sınırı vardır, böylece takılan bir test sonsuza dek asılı kalmak yerine başarısız olur.

Native testler `ANSEKAI_LIB` ister (`libansekai` yolu). `NativeLibrary.cs`, `[DllImport("ansekai")]` ifadesinin o dosyayı bulması için bir çözümleyici (resolver) kaydeder. WebGL testleri bunun yerine `node` ve `WebGL~/node_modules` klasörünü ister.

Bu bölümde kullanılan ortam değişkenleri (hepsi `Environment.GetEnvironmentVariable` ile okunur):

| Değişken | Kullanan | Anlamı |
|---|---|---|
| `ANSEKAI_LIB` | `TestLibrary` | native `libansekai` dosyasının yolu |
| `ANSEKAI_URL` | çoğu test | test sunucusunun URL'si |
| `ANSEKAI_KEY` | çoğu test | test oyununun oyun anahtarı |
| `ANSEKAI_KEY_OFF` | `ClientTests`, `WebGLTests` | Unity'nin (ve WebGL derlemelerinin) kapatıldığı bir oyunun anahtarı |
| `ANSEKAI_KEY_NONE` | `WebGLTests` | tüm SDK'ların kapatıldığı bir oyunun anahtarı |
| `ANSEKAI_KEY_ONLY_WEBGL` | `WebGLTests` | yalnızca Unity WebGL'in açık olduğu bir oyunun anahtarı |
| `ANSEKAI_TLS_URL` | `RoomTests` | test sunucusunun TLS üzerinden URL'si |
| `ANSEKAI_TLS_CA` | `RoomTests` | güvenilecek test sunucusu PEM sertifikasının yolu |
| `ANSEKAI_SYNC_TEMPLATE` | `SyncTests`, `WebGLTests` | dünyasında y 0'da bir zemin ve yakın yüzü x 4.5'te olan bir duvar bulunan oda şablonu |
| `ANSEKAI_SYNC_OBJECTS_TEMPLATE` | `SyncTests` | dünyasında y 0'da bir zemin ve x 0'da anahtarı "ball" olan bir top bulunan oda şablonu |

## Dosyalar

### `Samples~/CubeParty/CubeParty.cs` — tüm Cube Party oyunu tek bir MonoBehaviour olarak

`MonoBehaviour`, Unity'nin bir nesneye bağladığı ve çağırdığı (`Start`, `Update`, `OnGUI`, `OnDestroy`) bir betiktir. Bu betik `ansekai.samples` ad alanında (namespace) yaşar. Ayrıca `Sample.Check` projesi tarafından (bkz. bölüm 2) Unity taslaklarına (stub) karşı derlenir; böylece örnek editör olmadan da derlenmeye devam eder. Dosya, Godot demosuyla buluşması için yazılmıştır: küpler aynı prefab adını kullanır, bu yüzden bir Unity oyuncusu ve bir Godot oyuncusu aynı arenada bulunur.

#### `class CubeParty : MonoBehaviour`
Oyunun kendisi. Boş bir sahnedeki boş bir nesneye koyun, URL'yi ve oyun anahtarını doldurun, play'e basın.

Serileştirilmiş alanlar (Unity inspector'ında görünür):
- `url_` (varsayılan `https://ansekai.dev`): sunucu.
- `game_key_` (varsayılan boş): oyun anahtarı. Boşsa `Start` ekrana bir mesaj yazar ve durur.
- `template_` (varsayılan `"cubes"`): oda şablonunun adı. Panelde var olmalıdır (örnek README'ye bakın: `cubes` adlı bir şablon oluşturun, `cubes.luau` dosyasını yapıştırın, tick hızı 16, "Players can open rooms", "Close when it stays empty").
- `material_`: tüm nesneler için isteğe bağlı malzeme; varsayılan malzemesi ilkellere (primitive) verilmeyen render pipeline'ları için.
- `new_player_each_run_` (varsayılan true): açıkken her çalıştırma yeni bir misafirdir (depolama dosyası yok). Kapalıyken oturum `Application.persistentDataPath` altındaki `cube-party.json` içinde tutulur, böylece editör ve derlemeler tek bir oyuncuyu paylaşır.

#### Sabitler
- `kSpeed = 6f`: bir küpün saniyede metre cinsinden yürüme hızı (aynı zamanda top vurma hızının tabanı: `kSpeed + 1`).
- `kArena = 19.4f`: küp +-19.4 m ile sınırlanır. Duvarlar ortadan 20 m uzaktadır ve bir küp 1 m genişliğindedir.
- `kBallRadius = 0.6f`: topun yarıçapı.
- `kCube = "res://cube.tscn"`: sunucuya gönderilen prefab adı. Bilerek Godot sahnesinin adıdır; böylece iki motor birbirini çizebilir.

#### `class Player` (private, sealed)
Oda durumunun bir oyuncu hakkında söylediği: `name` (varsayılan "Cube"), `score`, `hue` (-1, henüz bilinmiyor demektir). `apply` ile doldurulur.

#### `class Other` (private, sealed)
Başka bir oyuncunun küpü: `body` (GameObject), `owner` (oyuncu id'si), `hue` (uygulanan son renk, başta -1).

#### Alanlar
`client_`, `room_`, `me_` (benim oyuncu id'm), `mine_` (benim küpüm), `mine_object_` (küpümün sync nesne numarası, sunucu yanıtlayana kadar 0), `mine_hue_`, `ball_`, `ball_object_`, `holding_ball_` (bu oyuncunun top üzerinde yetkisi (authority) olduğunda true), `ball_velocity_`, `status_` (ekrandaki metin, "Connecting..." ile başlar) ve üç sözlük: `players_` (id'den `Player`'a), `others_` (sync nesne numarasından `Other`'a), `gems_` (durum anahtarından GameObject'e).

#### `async void Start()`
Unity bunu bir kez çağırır. Adımlar sırayla:
1. `Application.runInBackground = true`; böylece bir makinedeki iki kopya da çalışmaya devam eder (bir çağrı, bir karenin bitmesini bekler).
2. `AnsekaiLog.on_error` ayarlanır; oyun kodunun fırlattığı hatalar da ekrana ve `Debug.LogError`'a gider.
3. `game_key_` boşsa: durum ayarlanır ve çıkılır.
4. `make_arena()`.
5. Bir try bloğunda: `AnsekaiOptions` ile (`url`, `game_key`, `storage_path`: `new_player_each_run_` ise null, değilse dosya yolu) `AnsekaiClient` oluşturulur.
6. `client_.auth.me_async()`; `player` null ise `auth.guest_async()`. Bu `ok` değilse hata ve durum kodu gösterilir ve durulur.
7. `me_ = client_.auth.player.id`.
8. `rooms.list_async(template_)`: ilk açık oda alınır; yoksa `rooms.create_async(template_)` (şablon oyuncuların oda açmasına izin vermiyorsa başarısız olur).
9. `room_ = client_.rooms.join(info.id, on_event)`.
Herhangi bir istisna yakalanır ve gösterilir (istisna türü ve mesajı), ayrıca tam olarak loglanır. Yan etkiler: ağ çağrıları, GameObject oluşturma. `async void`'dır çünkü Unity onu çağırır; `await` sonrası devam main thread'de olur, çünkü SDK Task'leri `poll()` içinde tamamlar.

#### `void on_event(RoomEvent change)`
Oda callback'i, `client_.poll()` tarafından çağrılır. `change.type` üzerinde bir switch:
- `Joined`: durum "In the arena", `room_.send` ile `{kind:"hello", name:"Unity <id'nin ilk 4 karakteri>"}` gönderilir, ardından `spawn_cube()`.
- `State`: `apply(change.data)`.
- `SyncSpawned`: `spawned(data)`. `SyncDespawned`: `despawned(object)`. `SyncCorrected`: `corrected(data)`. `SyncAuthority`: `authority(data)`.
- `Failed`: durum "Could not join: ...".
- `Closed`, `Kicked`, `Lost`: durum "Out of the arena: <type>".

#### `void spawn_cube()`
Benim küpümü yapar. x ve z üzerinde -8..8 arasında rastgele bir başlangıç seçer, zeminin 0.5 m üstünde bir Unity küp ilkeli (primitive) oluşturur ve `SyncOptions` ile `room_.sync_spawn` çağırır: `prefab = kCube`, `shape = SyncShape.Box`, `box = (1,1,1)`, `center = (0,0.5,0)`, `max_speed = 11` (Ansekai 1.18'e kadarki bir sunucuda oda daha hızlı hamleleri reddeder, yenilerinde bunu şablon söyler), `position = start.to_server_axes()`. Callback, `ok` ise `mine_object_` değerini saklar, değilse hatayı gösterir. Uç durum: callback çalışana kadar `mine_object_` 0'dır ve `Update` küpü hareket ettirmez.

#### `void spawned(JsonValue data)`
Oda bir nesnenin var olduğunu söylediğinde çağrılır. Nesnenin `authority` değeri `"server"` ise: `key` değeri `"ball"` ise `ball_object_` saklanır, top küresi bir kez oluşturulur, çapa göre ölçeklenir ve turuncuya boyanır. Diğer sunucu nesneleri yok sayılır. Aksi halde bu bir oyuncunun küpüdür: zaten biliniyorsa dönülür; değilse bir küp ilkeli oluşturulur ve `owner` hatırlanır. Not: benim kendi küpümü de alıyor mu? (belirsiz: SyncTests, spawn eden kişinin kendi `SyncSpawned` olayını duymadığını gösteriyor, yani buraya yalnızca diğer oyuncuların küpleri gelir.)

#### `void despawned(uint number)`
O diğer küpün gövdesini yok eder ve `others_` içinden kaldırır.

#### `void corrected(JsonValue data)`
Oda bir hamleyi geri aldı (hile önleme veya duvara çarpma). `SyncPose.from_json(data)` okunur. Nesne benim küpümse, pozun konumuna yerleştirilir (`from_server_axes()` ile dönüştürülür, ayrıca 0.5 m yukarı, çünkü sunucu konumu ayaklardır). Top ise oraya konur ve hız sıfırlanır.

#### `void authority(JsonValue data)`
Oda topu bir oyuncuya verdi ya da geri aldı. Diğer nesneleri yok sayar. `holding_ball_` değerini `owner == me_` olarak ayarlar. Topu ben tutuyorsam poz konumu ve hızı topa kopyalanır. Neden: topa dokunan oyuncu bundan sonra onu hareket ettirir ve sunucu hamleleri denetler; son dokunuştan bir saniye sonra sunucu onu geri alır.

#### `void apply(JsonValue change)`
Bir oda durumu değişikliğini okur (`set` haritası ve `removed` listesi). `players/` ile başlayan anahtarlar bir `Player` oluşturur veya günceller (name, score, hue). Değeri bir vektör olan (`try_vec3`) `gems/` anahtarları, ilk seferde 0.7 ölçekli sarı bir küre oluşturur ve onu `place.from_server_axes()` konumuna yerleştirir (Unity'de z ters yöne gider). `removed` içindeki `players/` ile başlayan anahtarlar oyuncuyu kaldırır.

#### `void Update()`
Her karede. Önce `client_?.poll()` çağırır (tüm callback'ler burada çalışır). Oda yoksa döner. `room_.render_time()` alınır (biraz geçmişte bir an, böylece diğerleri akıcı görünür). Her diğer küp için: `room_.sync_sample(number, moment, out pose)` onu iki anlık görüntü (snapshot) arasına koyar; sahibin hue değeri değiştiyse `Color.HSVToRGB(hue/360, 0.7, 0.9)` ile boyanır. Sonra `move_ball(moment)`. Benim küpüm hazır değilse (`mine_` null veya `mine_object_ == 0`) döner. Benimkini hue'ya göre boyar. Tuşları `read_move()` ile okur, küpü yerelde hemen hareket ettirir (`kSpeed * Time.deltaTime`, `kArena` ile sınırlı) ve durağan olsa bile her karede `room_.sync_move(mine_object_, feet position, rotation)` çağırır. Son olarak ana kamerayı 12 yukarı ve 9 geriye taşır, küpe bakacak şekilde.

#### `void move_ball(double moment)`
Henüz top yoksa döner. Onu ben tutmuyorsam: pozu odadan örneklenir. Ben tutuyorsam: küpüm hem x hem z üzerinde `0.5 + kBallRadius + 0.1` içindeyse topa `kSpeed + 1` hızla vurulur; konum hızla integre edilir; sürtünme uygulanır (`1 - 1.2*dt`); duvarlardan `20 - kBallRadius` noktasında hızın 0.6'sıyla seker; `y = kBallRadius` korunur; `room_.sync_move(ball_object_, position, identity rotation, velocity)` gönderilir.

#### `static Vector2 read_move()`
WASD ve ok tuşlarını okur. `#if ENABLE_INPUT_SYSTEM` (yeni Input System, Unity 6'da varsayılan) ile `Keyboard.current` kullanır; değilse `#elif ENABLE_LEGACY_INPUT_MANAGER` (`Input.GetAxisRaw`); değilse sıfır. x (sağ eksi sol) ve y (yukarı eksi aşağı) döner.

#### `void tint(GameObject body, Color color)`
Rengi ayarlar. `material_` ayarlıysa onu paylaşılan malzeme olarak kullanır. Sonra `renderer.material.color = color`; bu, o renderer için bir kopya oluşturur, böylece her küpün kendi rengi olur. Neden bir shader'ı ada göre bulmuyor: hiçbir şey ona başvurmuyorsa bir derlemeden ayıklanırdı (stripped).

#### `void OnGUI()`
`status_` değerini sol üste çizer, sonra oyuncu başına bir satır: `name: score`, ben için "(you)" ile.

#### `void OnDestroy()`
`room_?.leave()` sonra `client_?.Dispose()`.

#### `void make_arena()`
40 x 40'lık bir zemin (40,1,40 ölçeklenmiş küp, y -0.5'te) ve etrafında 1.6 m yüksekliğinde dört duvar (+-20.25'te) kurar, renklerle. `Camera.main` yoksa "MainCamera" etiketli bir kamera yapar; `RenderSettings.sun` null ise yönlü bir ışık yapar. Yorum, bunun Godot demosunun `main.tscn` dosyasıyla eşleştiğini ve kullanıcının sahneyi dışa aktarması ya da panelin Worlds bölümünde aynısını kurması gerektiğini söyler; böylece oda duvarları denetler.

### `Samples~/CubeParty/cubes.luau` — odanın sunucu kodu (Kumi tarafından yazıldı)

İlk satır, dosyanın üretildiğini söyler: bu dosyayı değil grafı değiştirin, çünkü her kaydedişte yeniden yazılır. Sunucuda odanın içinde çalışır. İki global vardır: `players` ve `gems` (tablolar).

#### `ansekai.start(function(ctx) ... end)`
Oda başladığında bir kez çalışır. Boş `players` ve `gems` oluşturur, sonra 1..6 için `vector.create(random(-17,17), 0.6, random(-17,17))` konumuna bir mücevher koyar ve `ansekai.room.state.set` ile oda durumuna `"gems/<n>"` anahtarıyla yazar.

#### `ansekai.on("join", function(ctx, player) ...)`
Yeni oyuncu: rastgele hue 0..359, `players[player] = {hue, score = 0, name = "Cube"}`.

#### `ansekai.on("leave", ...)`
Oyuncuyu tablodan kaldırır ve `"players/<id>"` durum anahtarını siler (istemcinin `removed` içinde gördüğü budur).

#### `ansekai.on("message", function(ctx, player, message) ...)`
Oyuncu varsa, mesajda `kind == "hello"` ise ve `name` 16 karakter veya daha azsa, adı saklar. (Daha uzun adlar yok sayılır. C# örneği `"Unity " + 4 karakter` = 10 karakter gönderir.)

#### `ansekai.tick(function(ctx, seconds) ...)`
Her tick'te çalışır (şablon saniyede 16 olarak ayarlanmalıdır). Her oyuncu için: `ansekai.room.sync.position(id)` okunur (küpün sunucu tarafından denetlenen konumu; nil olabilir, o zaman atlanır). Her mücevher için: `abs(dx) < 1.1` ve `abs(dz) < 1.1` ve `y < 1.6` ise: skor +1, mücevher yeni bir rastgele yere taşınır ve durum yazılır, `ansekai.room.broadcast({kind="pick", by, gem, at})` yapılır ve `ansekai.data.increment(player, "gems", 1)` çağrılır (oyuncu başına kayıtlı bir sayaç). Sonra her tick'te `players/<id>` durumu `{hue, score, name}` yazılır. Uç durum: iki küp aynı tick'te bir mücevhere dokunursa, `pairs` sırasındaki ilk oyuncu kazanır, çünkü mücevher hemen taşınır.

### `Tests~/Core.Tests/NativeLibrary.cs` — testler libansekai'yi nasıl bulur

#### `static class TestLibrary`
- `path`: `ANSEKAI_LIB` değeri.
- `available`: `path` ayarlıysa ve dosya varsa true. Her native test `Skip.IfNot(TestLibrary.available, ...)` ile başlar.
- `[ModuleInitializer]` ile `resolve()` (test assembly'si yüklendiğinde bir kez çalışır): `SdkInfo` assembly'si için `NativeLibrary.SetDllImportResolver` çağırır; `"ansekai"` adlı kütüphane istendiğinde ve mevcutsa tam o yolu yükler, değilse `IntPtr.Zero` döner (varsayılan arama; bu ancak bir test gerçekten kullandığında başarısız olur).
Kullanan: tüm native testler ve `TimelineTests` (kendi `DllImport`'ları).

### `Tests~/Core.Tests/SdkInfoTests.cs` — tek küçük bir test

#### `class SdkInfoTests` / `names_itself_unity()`
`[Fact]` (her zaman çalışan bir test). `SdkInfo.kName == "unity"` olduğunu doğrular. Bu ad, hangi SDK'nın çağırdığını bilmesi için sunucuya gönderilir (WebGL derlemeleri kendilerine `unity-webgl` der, bkz. `WebGLTests`).

### `Tests~/Core.Tests/JsonTests.cs` — SDK'nın küçük JSON kütüphanesi

SDK'nın kendi `JsonValue` türü vardır (dış JSON kütüphanesi yok, çünkü Unity paketlerinde olmamalıdır). Bu testler sunucu ya da native kütüphane gerektirmez.

#### `reads_every_kind_of_value`
Sayı, negatif ondalık, dize, bool, null, dizi, iç içe nesne ve `1e3` içeren bir nesneyi ayrıştırır. `as_long`, `as_number`, `as_string`, `as_bool`, `is_null`, `count`, ada ve numaraya göre indekslemeyi ve `1e3 == 1000` olduğunu denetler.

#### `a_missing_path_is_null_and_never_throws`
Var olmayan bir yolda `json["x"]["y"][3]` bir null değerdir, istisna yok. Bir sayı üzerinde `as_string("none")` yedek değeri verir. `has("x")` false, `has("a")` true.

#### `reads_escapes_and_unicode`
`\n`, `\"`, `\\`, `çğ`, bir vekil çifti (surrogate pair; `😀` tek bir emoji olur) ve `\/` doğru çözülür.

#### `writes_what_it_reads`
`parse(text).to_json()` karışık bir belge için aynı metni döndürür (yani yazıcı anahtar sırasını ve kaçışları korur).

#### `escapes_what_a_game_puts_in_a_call`
`make_object().set(...)` zinciriyle bir nesne kurar: bir e-postada tırnak, bir parolada ters eğik çizgi ve `\u0001` kontrol karakteri, bir int ve bir bool. Çıktı bunları kaçışlar ve geri ayrıştırınca özgün e-posta elde edilir. Neden: SDK çağrı parametrelerini böyle kurar ve yanlış bir kaçış bir hata ya da enjeksiyon (injection) olurdu.

#### `a_field_set_twice_is_replaced`
`set("a",1).set("a",2)` `{"a":2}` yazar, tek alan.

#### `refuses_text_that_isnt_json` (Theory, 10 durum)
Boş, `{`, `{"a":}`, `{"a" 1}`, `[1,2`, `"open`, `tru`, `1 2` (iki değer), `"\x"` (kötü kaçış), `"\u12"` (kısa unicode). `parse` `FormatException` fırlatır; `try_parse` null döner.

#### `refuses_text_that_nests_too_deep`
260 seviyelik diziler ya da nesneler okunur, 1000 ve iki milyon seviye reddedilir; yan yana bin dizi derinlik sayılmaz.

#### `a_number_json_has_no_text_for_is_written_as_null`
`NaN` ve sonsuz `null` olarak yazılır.

#### `wrong_kinds_give_the_fallback`
Bir dize üzerinde `as_long(7)` 7 verir; bir dizeden geçen yol null verir; `JsonValue.of(1).set("a",1)` `InvalidOperationException` fırlatır (bir sayıya alan atanamaz).

#### `reads_the_player_of_an_answer`
`Player.from_json` `id`, `email` (misafir için null) ve `guest` okur. `null` ve `{}` null bir `Player` verir.

### `Tests~/Core.Tests/TimelineTests.cs` — akıcı hareket tamponu

`Timeline`, anlık görüntüleri (bir zaman ve N sayı) saklar ve bir zamanın çevresindeki ikisi arasında harmanlanmış bir değer verir. Odalar bunu, diğer oyuncuların nesnelerinin sunucu anlık görüntüleri arasında akıcı hareket etmesi için kullanır. C# `Timeline`, native SDK'dakiyle aynı yanıtları vermelidir.

#### `near(expected, actual)` (yardımcı)
Farkın 1e-9'dan küçük olduğunu doğrular.

#### `blends_between_the_two_snapshots_around_a_time`
`new Timeline(3)`; boş bir hattan örnekleme false döner. Önce 101 sonra 100 zamanı eklenir (sırasız; sıralamalıdır). 100.25'te örnekleme true ile 2.5 ve 1.0 döner (yolun dörtte biri). İlk anlık görüntüden önce ilki döner; sonuncudan sonra sonuncusu.

#### `an_angle_turns_the_short_way_around`
Üçüncü sayı 3'ten -3'e gider. `1u << 2` açı maskesiyle (indeks 2 için bit), 100.5'teki orta değer yaklaşık +-pi'dir (pi üzerinden kısa yol). Maske olmadan düz bir harmanlamadır: 0.
 
#### `old_snapshots_go_and_the_two_newest_stay`
`new Timeline(1, 1.0)` 1 saniye tutar. 100, 101, 103 eklendikten sonra 100'de örnekleme 2 verir (100 anlık görüntüsü atıldı, en yeni ikisi kaldı). `clear()` onu boşaltır; örnekleme false döner.

#### `a_time_that_is_no_number_has_no_place_in_the_line`
`NaN` ya da sonsuzdaki bir anlık görüntü atılır, `NaN`'da örnekleme sonuncuyu verir.

#### `refuses_the_wrong_number_of_numbers`
Yanlış sayıda değerle `push` ve yanlış boyutta çıktıyla `sample`, `ArgumentException` fırlatır; `new Timeline(0)` `ArgumentOutOfRangeException` fırlatır.

#### Native içe aktarımlar
`ansekai_timeline_create(count, kept_seconds)`, `ansekai_timeline_destroy`, `ansekai_timeline_push(timeline, time, values)`, `ansekai_timeline_sample(timeline, time, angles, output)` `[DllImport("ansekai")]` ile bildirilir. `libansekai` içindeki C fonksiyonlarını çağırırlar.

#### `gives_what_the_native_timeline_gives`
`[SkippableFact]`, kütüphane gerekir. 200 adımlık rastgele bir çalışma (seed 7): aynı rastgele anlık görüntüyü yönetilen (managed) ve native timeline'a ekler, ikisini rastgele bir zamanda (bazen geçmişin dışında) 0..15 arası rastgele açı maskeleriyle örnekler ve başarı bayrağını ile her sayıyı 1e-9 içinde karşılaştırır. Native olan `finally` içinde yok edilir. Neden: iki gerçeklemenin uyuştuğunu kanıtlar.

### `Tests~/Core.Tests/ClientTests.cs` — istemci ve çağrı mekanizması

Yalnızca native kütüphane gerekir (testlerin çoğu ölü bir adrese yönelir).

Yardımcılar: `dead_server()`, `timeout_ms = 3000` ile `http://127.0.0.1:1` için seçenekleri döndürür (1 numaralı portu kimse dinlemez). `wait(client, done)` en fazla 15 saniye boyunca her 5 ms'de bir poll yapar.

#### `reports_the_version_of_the_native_sdk`
`client.version`, `^\d+\.\d+\.\d+` ile eşleşir.

#### `a_client_needs_a_url_and_a_key`
Eksik anahtar ya da eksik URL, yapıcıdan (constructor) `ArgumentException` fırlatır.

#### `a_call_to_nobody_ends_with_a_network_error_in_poll`
`client.call("data.get", "{\"key\":\"x\"}", callback)` sıfırdan farklı bir istek id'si döndürür ve sonuç hâlâ null'dır (poll olana kadar hiçbir şey çalışmaz). Poll'dan sonra: `ok` false, `error == "network_error"`, `request` id'ye eşit, `status == 0` (HTTP yanıtı yok).

#### `callbacks_run_on_the_thread_that_polls`
Callback içindeki yönetilen thread id'si test thread'inin id'sine eşittir. Oyun kodunun callback'lerde sahneye dokunabilmesini sağlayan kural budur.

#### `a_call_that_cannot_start_ends_in_the_next_poll`
`"[1]"` parametreleri bir nesne değildir. `call` 0 döndürür (istek yok), sonuç hâlâ null, sonra `poll()` 1 döndürür ve sonuç hatası `"cannot_start"` olur. Yani başarısız bir başlangıç bile callback ile yanıtlanır, asla istisna olmaz.

#### `a_cancelled_call_ends_with_aborted`
`10.255.255.1` adresine yönelir (yanıt vermez). `client.cancel(request)`; sonuç hatası `"aborted"` olur (en geç deneme 2000 ms zaman aşımıyla bittiğinde).

#### `a_callback_that_throws_never_reaches_native_code`
`AnsekaiLog.on_error` ayarlanır, bir callback `InvalidOperationException("boom")` fırlatır ve ikinci bir çağrı bir bayrak ayarlar. İkinci callback yine çalışır ve log "boom" içerir. Neden: bir native çerçeveden geçen istisna oyunu çökertirdi. Eski işleyici `finally` içinde geri konur.

#### `a_real_server_answers_through_the_same_road`
`ANSEKAI_URL`/`ANSEKAI_KEY` gerekir. Oturum açmadan yapılan `data.get`, 401 durumuyla `"not_signed_in"` hatası döndürür ve `client.protocol("data")` null değildir (bir modülün protokol açıklaması).

#### `a_game_that_turned_unity_off_refuses_the_client`
`ANSEKAI_KEY_OFF` kullanılır. Hata `"sdk_off"`, durum 403.

#### `a_disposed_client_drops_what_waits`
Sessiz bir adrese çağrı başlatılır, `Dispose()` yapılır, sonra `poll()` 0 döndürür ve callback hiç çalışmaz.

#### `a_callback_may_close_its_client`
Beş cevap bekler, ilkinin callback'i client'ı kapatır: başkası çalışmaz. Hiç başlamamış üç çağrı için de aynısı.

#### `a_disposed_client_cancels_the_tasks_that_wait`
Bir `call_async` Task'i `Dispose` ile iptal edilir (`IsCanceled`) ve kapanıştan sonra başlatılan bir `call_async` hemen iptal edilir.

#### `a_new_run_closes_the_clients_the_last_one_left_open` (`CloseAllTests` sınıfı)
Kendi sınıfında, `"Every client"` koleksiyonundadır (`EveryClientCollection`, `DisableParallelization = true`), bu yüzden xUnit onu diğer sınıflardan sonra tek başına çalıştırır. `close_all()` yalnızca bu testin değil, süreçteki her istemciyi kapatır: diğer sınıflarla yan yana çalışırken onların istemcilerini de kapatıyordu, bekleyen çağrıları callback olmadan düşüyor ve zaman aşımına uğruyorlardı (bir oda testi yaklaşık 8 koşuda 1). `NativeBackend.close_all()` bekleyen Task'i iptal eder ve onun poll işlemini durdurur; aynı istemcinin sonraki bir `Dispose()` çağrısı sorun çıkarmaz. Bu, Play domain reload olmadan başladığında Unity bileşenini taklit eder (statik durum orada hayatta kalır).

### `Tests~/Core.Tests/AsyncTests.cs` — her çağrının `Task` ikizleri

Her callback çağrısının `Task<...>` döndüren bir `_async` ikizi vardır. Testler bunların çalıştığını ve yalnızca `poll()` içinde tamamlandığını kanıtlar.

#### Yardımcılar
`connect()`, `insecure_tls = true` ile bir `AnsekaiClient` kurar (test sunucusunun kendi sertifikası var) ya da atlar. `pump<T>(client, task, seconds = 20)`, Task tamamlanana kadar poll yapar (zaman sınırıyla) ve sonucunu döndürür.

#### `a_call_completes_in_poll_and_not_before`
`auth.guest_async()` çağrıdan hemen sonra tamamlanmış değildir; `pump` sonrasında `ok`, `is_guest` olur ve id `client.auth.player.id`'ye eşittir.

#### `modules_have_their_twins`
Misafir olarak oturum açıkken şunları çalıştırır: `data.set_async`, `get_async`, `increment_async` (3 sonra +5 yani 8), bulunamayan bir okuma, `delete_async`; `CacheOptions{ttl=30}` ile `cache.set_async` ve `ErrorCodes.kKeyExists` veren `set_if_absent_async`; toplamı 5 veren `plugins.call_async("unity_sum", {a:2,b:3})`; içinde sıfır bulunan 4 baytın `storage.upload_async`, `download_async`, `delete_async` çağrıları; ve `kKeyNotFound` veren ham `call_async("data.get", ...)`.

#### `a_failed_call_is_a_result_and_not_an_exception`
Oturum açmadan `data.get_async`, `kNotSignedIn` ile bir sonuç verir (Task başarısız olmaz). Kötü parametreli bir çağrı sonraki poll'da `kCannotStart` verir.

#### `a_token_stops_a_call_that_runs_and_refuses_one_that_is_over`
`rooms.match_async("unity_pair", cancel: token)` iki oyunculu bir oda için sırada bekler; 300 ms sonra token iptal edilir ve sonuç hatası `kAborted` olur. Zaten iptal edilmiş bir token, `data.get_async`'in hemen `OperationCanceledException` fırlatmasına neden olur.

#### `a_room_is_joined_after_an_await`
`unity_duel` için eşleştirilir (match), `Joined` olayında bir `TaskCompletionSource` tamamlayan bir callback ile katılınır, sonra `room.send_async({hit:10})` ok olur, sonra `room.leave()`.

### `Tests~/Core.Tests/AuthTests.cs` — oturum açma akışları

E-posta ve parolanın ve misafirlerin açık olduğu bir oyun gerekir. Yardımcılar: `connect(storage_path)`, `finish(client, start)` (bir callback verilerek bir çağrı başlatır, yanıt gelene kadar poll yapar, istek id'sinin sıfırdan farklı olduğunu doğrular, 20 sn sınır), `email()` (rastgele bir `unity.<12 hex>@example.com`).

#### `registers_signs_out_and_logs_in_again`
Kayıt, `me`, `logout`, yanlış parolalı `login` başarısız olur ve `auth.player` null kalır, sonra doğru bir `login` aynı oyuncu id'sini döndürür. `on_session` olayı sırasıyla `SignedIn, SignedOut, SignedIn` verdi; birincisi oyuncuyu, ikincisi null oyuncuyu taşır. Kayıt, geride bir misafir bırakmaz.

#### `a_taken_email_is_told_by_its_code`
Aynı e-postayı iki kez kaydetmek `ErrorCodes.kEmailTaken` verir ve oyuncu yoktur.

#### `a_guest_upgrades_and_stays_the_same_player`
`guest`, e-postası null olan bir misafir yapar; `upgrade(email, password)` aynı id'yi korur, e-postayı ayarlar, `is_guest` değerini temizler. Olaylar `SignedIn, Upgraded` idi.

#### `the_session_comes_back_on_the_next_run`
`storage_path` olarak geçici bir JSON dosyası kullanılır. Aynı dosyadaki ikinci bir istemcide `auth.player.id` oluşturulur oluşturulmaz (herhangi bir çağrıdan önce) hazırdır ve `me` bunu doğrular. Dosya `finally` içinde silinir.

#### `a_call_with_nobody_signed_in_is_told_so`
Oturum yokken `auth.me`, SDK'nın kendisi tarafından yanıtlanır (sunucu çağrısı yok): `ok` true ve `player` null.

### `Tests~/Core.Tests/CodeTests.cs`: mail ile gelen kodlar

Her test, bir `FakeServer`'a karşı iki kez çalışır: native yolda ve WebGL yolunda. `Road`, client'ı ve arkasındakini tutar. SDK'sı mail ile gelen kodlardan önceki bir yol `unknown_method` der ve `needs_codes` testi orada atlar; yani bu nedenle atlanan bir test, `ANSEKAI_LIB` içinde eski bir kütüphane ya da `WebGL~/node_modules` içinde eski bir `@ansekai/web` olduğunu gösterir.

#### `a_forgotten_password_is_set_anew_without_a_session`
`forgot_password_async` ticket'ı verir, `reset_password_async` ok ile biter, sonrasında kimse oturum açmış değildir ve sunucu her alanı kendi adıyla almıştır.

#### `a_proven_and_a_changed_email_change_the_player_and_keep_the_session`
Girişten sonra `verify_email_async` ve `confirm_email_async`, `player.verified`'ı true yapar; `current_code` veren `change_email_async` ve iki kodla `confirm_email_async` e-postayı değiştirir. Olaylar, o anki oyuncuyla `SignedIn, Upgraded, Upgraded` olur.

#### `what_goes_wrong_with_a_code_comes_by_its_name`
`mail_off`, `wrong_code` ve `code_expired`; oyuncu olduğu gibi kalır.

#### `a_code_for_nobody_is_refused_and_ends_no_session`
Kimse oturum açmamışken `verify_email_async`, `change_email_async` ve `confirm_email_async` `not_signed_in` ile biter, `on_session` bir şey söylemez.

#### `a_sign_in_over_an_old_session_is_a_sign_in_on_both_roads`
Aynı oyuncu çıkış yapmadan iki kez giriş yapar, mail ile yeni parola aldıktan sonra olduğu gibi: olaylar `SignedIn, SignedIn` olur ve `verified` ikinci cevaptaki değerdir. Eski SDK'larla da çalışır.

#### `a_client_that_closes_while_a_code_is_confirmed_hears_no_more_of_it`
`confirm_email_async`'in cevabı client dispose edilirken gelir: `Task` iptal edilir ve arkasından olay gelmez.

### `Tests~/Core.Tests/SessionTests.cs` — oturumun durduğu yer

Geçici bir klasörde `SessionFile`: başka bir sunucu ya da oyunun dosyası başkadır ve ad hiç değişmez, önceki sürümün `ansekai.json`'ını yalnızca ilk client alır, `forget` hiçbir şey bırakmaz. İki test bir `FakeServer`'a karşı misafir girişi yapar: `a_native_client_writes_no_session_in_memory_only` (kütüphane ister) ve `a_webgl_build_keeps_the_session_in_the_page_unless_it_is_memory_only` (node ister).

### `Tests~/Core.Tests/FakeServer.cs` — bir testin sunucusu

`FakeServer(answer)`, `HttpListener` ile 127.0.0.1'in boş bir portunu dinler. `answer(path)` bir yolun JSON'unu verir, `{"error"` ile başlayan 400, null 404 demektir; `asked` yolları sırayla, `sent` her birinin son gövdesini tutar.

### `Tests~/Core.Tests/ModuleTests.cs` — Content, Data, Cache, Plugins, Realtime

Yardımcılar: `signed_in()` (misafir istemci), `until`, `finish<T>`, `unique(name)` (ad artı 10 rastgele hex, böylece çalıştırmalar asla çakışmaz).

#### `content_gives_texts_and_config`
`content.load("tr_TR", done)` `"tr"` dilini döndürür (bir cihaz dili, yayınlanmış en yakın dile eşlenir). Metinler: `text("menu.play") == "Oyna"`; parametreli bir şablon (`price=50` ile `shop.buy`, "50 altına al" verir); yedek metin; eksik bir anahtar anahtarın kendisini döndürür. Config: `get_int`, `get_double`, `get_bool` ve yanlış türde bir okuma yedek değeri verir. İkinci bir yükleme aynı sürümü alır (sunucu bir şeyin değişmediğini söyledikten sonra cihaz önbelleğinden).

#### `data_keeps_values_and_checks_versions`
Eksik anahtar `not_found`'dur; `set` sürüm 1 döndürür; geri okuma eşittir (UTF-8 korunur); `version: 7` ile `set` reddedilir, `version: 1` ile sürüm 2 olarak geçer, `version: 0` ile reddedilir (anahtar artık var). `increment` 1 sonra 6 verir; `list` anahtarları içerir; `delete` iki kez, ikincisi `not_found`; silmeden sonra `get` `not_found`'dur.

#### `cache_keeps_values_for_a_while`
`tier = "memory"`, `ttl = 60` ile `set`, `"memory"` katmanını (tier) ve null olmayan bir `expires_at` döndürür; `get` çalışır; `set_if_absent` bir kez çalışır, sonra `kKeyExists` verir; `increment` 3 sonra 4; `delete` iki kez ve `not_found`.

#### `a_plugin_runs_on_the_server_and_answers`
`plugins.call("unity_sum", {a:2,b:3})` `total` 5 verir. `unity_nothing` çağrısı ok değildir.

#### `realtime_values_are_shared_and_heard`
`realtime.subscribe(root, callback)` sıfırdan farklı bir id döndürür. `set` yolu ve sürüm 1'i döndürür; `get` 10 okur; abone bunu duyar. `version: 1` ile `set` çalışır, tekrar `version: 1` ile reddedilir (artık sürüm 2). `list` bir kayıt gösterir. `delete`, `deleted` true, null değer ve aynı abonelik id'siyle bir değişiklik olarak duyulur. `unsubscribe` sonrasında yeni bir `set` ok olur ama 10 ms'lik 40 poll hiçbir şey getirmez (duyulan sayı aynı kalır).

### `Tests~/Core.Tests/RoomTests.cs` — her bağlantı üzerinden odalar

Test oyununda şablonlar gerekir: `unity_duel` (oyuncu durumunda `hp` 100 ve `at` (1,2,3) ayarlayan, `hit` kadar `hp` düşüren, `at` değerini geri yansıtan ve `done` söylendiğinde `over` sonucuyla kapanan, iki veya daha fazla oyunculu bir oda), `unity_pair` (iki oyuncu gerekir) ve `unity_duel_tcp`, `_udp`, `_kem`, `_wt` varyantları.

#### Yardımcılar
`signed_in()`, `until(client, cond, seconds = 20)`, `finish<T>`. `enter(client, info, binary)` katılır ve `Joined` bekler (bunun ilk olay olduğunu doğrular). `my_state(room)`, `room.state` içinde `players/<id>` altındaki oyuncu kaydını ya da `JsonValue.kNull` döndürür. `signed_in_over_tls()`, `ANSEKAI_TLS_URL` kullanır ve `ANSEKAI_TLS_CA` içindeki PEM'i `AnsekaiOptions.ca_pem` içine yükler (TCP ve UDP anahtarlarını TLS üzerinden alır, WebTransport da öyle).

#### `a_match_opens_a_room_and_the_player_joins_it_in_binary`
`rooms.on_assigned` dinleyicisi, eşleştirmenin oyuncuyu gönderdiği odayı duyar. `rooms.match("unity_duel")`, şablon, `max_players >= 1`, `tick_rate` 16, `connection.mode == "websocket"` içeren bilgi döndürür. İkili (binary) formatta katılır, `room.id` ve `room.protocol == "websocket"`. Durumda `hp == 100` ve bir `at` vektörü (1,2,3) olur. `room.send({hit:10, at:vec})` ok'tur ve sonra `hp == 90`; bir `Message` olayı vektörle `echo` taşır (sunucuda JSON'dan geçer ve x, y, z olarak geri gelir). `room.input(...)` true döner. `room.ping` bir değer alır, `room.time` UTC saatine yakındır (30 sn içinde), `render_time(0.1) < time`. Sonra `send({done:true})` kodun odayı kapatmasını sağlar: `result.over` true olan bir `Closed` olayı.

#### `signed_in_over_tls` / `a_room_works_over_every_connection` (Theory)
Beş durum: şablon/protokol `unity_duel_tcp`/tcp, `unity_duel_udp`/udp, `unity_duel_kem`/udp, `unity_duel_wt`/webtransport, `unity_duel`/websocket. Her biri için: eşleştir, `connection.mode` denetle, ikili katıl, `room.protocol` eşit, sonra 30 sn sınırıyla aynı durum/send/echo denetimleri, sonra ayrıl. (belirsiz: "kem" udp'nin üstüne ne ekliyor; ad kuantum sonrası (post-quantum) anahtar değişimini düşündürüyor, ama test yalnızca modun `"udp"` olduğunu denetliyor.)

#### `the_json_format_carries_vectors_too`
`join(..., binary: false)` yine de `hp` ve `at` vektörünü alır. `leave()` sonrasında `room.protocol` null olur.

#### `a_player_opens_a_room_and_finds_it`
`rooms.regions` null olmayan bir liste ve null olmayan bir varsayılan döndürür (tek sunuculu bir oyunun tek bölgesi (region) vardır; ad boş olabilir). `rooms.create("unity_duel")` ok; `rooms.list(template: ...)` onu içerir; `rooms.current` aynı odayı döndürür.

#### `a_room_that_is_not_there_fails_to_join`
Tamamı sıfırdan oluşan id ile katılmak bir Room nesnesi döndürür ama boş olmayan bir hatayla bir `Failed` olayı gelir. `rooms.join("", null)` null döndürür (çağrı yapılmaz).

#### `a_wait_in_line_ends_when_the_player_cancels_it`
`rooms.match("unity_pair")` bekler; 300 ms sonra `rooms.cancel_match()` onu `kAborted` ile bitirir.

### `Tests~/Core.Tests/StorageTests.cs` — dosyalar

`signed_in(threads = 3)`, `AnsekaiOptions.threads` değerini ayarlar (aynı anda kaç aktarımın çalıştığı). `until` için 60 sn sınır vardır. `bytes(count)`, `index * 7 % 256` verisi üretir (sıfırlar ve her değer; metin bunları taşıyamazdı).

#### `bytes_go_up_and_come_back_whole`
`storage.upload(data, UploadOptions{name, content_type, folder}, done)`: ad, boyut 5000, klasör ve `access == "private"`. `download(id)` veriye eşittir; `download(id, offset: 100, length: 50)` o parçadır. `replace(id, bytes, null, done)` id'yi korur, yeni boyut. `info`, `list(folder: "saves")`, `update(id, name:, folder:)` yeniden adlandırır ve taşır. `url(id, expires_in: 120)` içinde `/api/storage/file` bulunan bir bağlantı döndürür. `delete`; sonra `info` `not_found`'dur ve `download` başarısız olur.

#### `files_of_the_disk_go_up_and_down_a_piece_at_a_time`
Geçici bir klasörde 3.000.000 baytlık bir dosya. `upload_file(path, null, done)` dosyanın kendi adını korur. `download_file(id, target, done)`, yol ve boyutla `DownloadedFile` döndürür, baytlar eşittir ve hiçbir `.part` dosyası kalmaz. Klasör `finally` içinde silinir.

#### `a_transfer_shows_its_progress_and_a_waiting_one_can_be_cancelled`
Bir thread, iki adet 40 MB yükleme. İkincisi sırada bekler; `storage.cancel(second_request)` onu `kAborted` ile bitirir. Birincisi sürer: `storage.progress(request)` içinde `running`, `done`, `total` vardır; çalışırken `done` asla geri gitmez; en az bir kez çalışır görülür; bittikten sonra `running` false'tur (sayılar bitince sıfırdır).

#### `a_download_that_was_stopped_goes_on_where_it_stopped`
40 MB yükler, `download_file` başlatır, 1.000.000'dan fazla bayt gelene kadar bekler, iptal eder. Sonuç `kAborted`; hedef yoktur (yalnızca her bayt geldiğinde ortaya çıkar), `target.part` ve `target.part.etag` (ait olduğu dosyanın sürüm etiketi) vardır. `.part` uzunluğu 0 ile tam boyut arasında kesinlikle ara bir değerdir. Aynı yola ikinci bir `download_file` devam eder: sayılan ilk ilerleme en az saklanan bayt kadardır, son dosya veriye eşittir ve iki geçici dosya da gitmiştir.

#### `a_file_that_is_not_there_is_not_found`
Sıfır id'nin `info` sonucu `not_found`'dur; `delete` ok değildir.

### `Tests~/Core.Tests/SyncTests.cs` — eşzamanlı nesneler ve hile önleme

Dünyasında bir zemin ve bir duvar bulunan bir oda şablonu kullanır (`ANSEKAI_SYNC_TEMPLATE`). İki oyuncu, alice ve bob. `guest()` bir istemci kurar ve misafir olarak oturum açar. `until(clients[], cond, seconds)` tüm istemcileri poll eder.

#### `a_hero_walks_to_a_wall_is_drawn_by_the_other_player_and_comes_back_from_the_wall`
Alice bir oda oluşturur, ikisi de katılır. Alice bir Hero için `sync_spawn` yapar (`SyncOptions{prefab, data, center = (0,0.9,0), max_speed = 6}`); yanıt nesne numarasını taşır (sıfırdan farklı). Bob aynı numara, `prefab "Hero"` ve `data.name "Alice"` ile `SyncSpawned` duyar; Alice kendi spawn'ını duymaz. Yerel bir `walk(to, speed, ms)` her 33 ms'de bir `sync_move` gönderir (kareler gibi), durağan olsa bile, ve bir düzeltmede erken durur. x = 4'e yürü (4.5'teki duvarın altı): düzeltme yok; bob `sync_sample` ile x'i 3.95..4.05 aralığında örnekler (`render_time(0)` ile). Sonra 6 m/s ile 7'ye yürü (yeterince yavaş ama yol duvarı geçiyor): bir `SyncCorrected` gelir ve pozunun `x < 4.5` olur. `sync_despawn` ok'tur ve bob `SyncDespawned` duyar; ondan sonra `sync_move` false döner ve `sync_sample` false döner.

#### `a_touch_gives_the_player_the_ball_of_the_world_and_the_server_takes_it_back`
Şablon `ANSEKAI_SYNC_OBJECTS_TEMPLATE` değerinden gelir. Top, `key "ball"` ve `authority "server"` ile `SyncSpawned` olarak gelir; onun `sync_move` çağrısı false döner (kimse bir sunucu nesnesini hareket ettiremez). Alice x -3'te bir kahraman spawn eder ve topa doğru yürür; ilk `SyncAuthority` olayında topun numarası ve kendi oyuncu id'sine eşit `owner` vardır ve artık `sync_move(ball, ...)` true döner. Uzaklaşır; ikinci `SyncAuthority` olayında `owner` null'dır (sunucu son dokunuştan yaklaşık bir saniye sonra geri aldı) ve topun `sync_move` çağrısı yine false döner.

#### `a_room_in_json_has_no_synced_objects`
`binary: false` ile katılınca `sync_spawn(new SyncOptions())` ok değildir. (Eşzamanlı nesneler ikili formatı gerektirir.)

### `Tests~/Core.Tests/WebGLTests.cs` — WebGL köprüsü üzerinden aynı SDK

Bir WebGL derlemesi native kütüphane kullanamaz. Bu yüzden Core'un ikinci bir backend'i vardır: `WebGLBackend`, `node` içinde çalışan Web SDK ile bir `HostBridge` (`WebHost.cs` içinde, bölüm 2) üzerinden konuşur. Bu testler native olanları o yol için tekrarlar.

#### `class WebClient : IDisposable` (iç içe)
`HostBridge.start(storage_file)` başlatır ve `timeout_ms = 5000` ile `new AnsekaiClient(new WebGLBackend(bridge, options))` kurar. `Dispose` önce istemciyi, sonra köprüyü (node işlemi) yok eder.

#### Yardımcılar
`connect(storage_file)`, `HostBridge.available` (node ve `WebGL~/node_modules`) ile URL ve anahtar yoksa atlar. `signed_in()` ayrıca misafir olarak oturum açar (`AuthResult` değerini `Reply<Player>` değerine çevirir). `until`, `finish<T>`, `sign` (`AuthResult` için `finish` gibi), `unique`.

#### `synced_objects_work_over_the_bridge`
Native sync testiyle aynı, daha kısa: duvara yürü, bob x'i 4 civarında örnekler, sonra zorlayarak geçmek `x < 4.5` olan bir düzeltme verir.

#### `accounts_and_guests_sign_in_and_tell_every_change`
`client.version == "test"` (host bunu bildirir). Misafir, yükseltme (upgrade), çıkış, yanlış giriş başarısız, doğru giriş id'yi korur, aynı e-postanın kaydı `kEmailTaken`. Oturum nedenleri: `SignedIn, Upgraded, SignedOut, SignedIn`.

#### `the_session_stays_for_the_next_run`
Bir dosyayla native testle aynı; fark: kayıtlı bir oturumun oyuncusu ilk çağrı ona ihtiyaç duyduğunda okunur, bu yüzden test önce `me` çağırır.

#### `failures_come_with_the_same_codes_as_the_native_road`
Oturum yoksa `kNotSignedIn`; `"[1]"` parametreleri 0 ve `poll()` 1 döndürdükten sonra `kCannotStart` verir. `storage.upload_file` ve `download_file` `"unsupported_on_webgl"` döndürür (bir tarayıcının diski yoktur); `storage.progress(1).running` false'tur. Ölü bir adres `kNetworkError` verir.

#### `data_cache_plugins_and_realtime_work_over_the_bridge`
Data set/get/sürüm çakışması/bulunamadı; cache set/get/`kKeyExists`; plugin `unity_sum`; realtime subscribe, set (duyulur), delete (silindi olarak duyulur, son duyulanda abonelik id'si vardır), unsubscribe (40 poll sonrasında başka bir şey yok).

#### `files_go_up_and_down_as_bytes_and_a_wait_can_be_cancelled`
5000 bayt yükle, bütün ve parça olarak indir, replace, list, delete, info bulunamadı, sonra `cancel_match` ile iptal edilen bir `match("unity_pair")` `kAborted` verir.

#### `the_task_twins_work_over_the_bridge_too`
`guest_async`, `data.set_async`/`get_async` ve `WaitingInLine` `kAborted` ile biter. Yerel bir `pump<T>` Task'i poll eder.

#### `WaitingInLine(client)` (statik yardımcı)
`match_async("unity_pair", cancel: token)` başlatır, 300 ms uyur, token'ı iptal eder, Task'i döndürür.

#### `a_download_counts_its_pieces_and_can_be_stopped_between_them`
Yaklaşık 12 MB yükler. `download` sırasında ilerleme asla geri gitmez, `total` boyuta eşittir ve kısmi bir değer görülür (yani çubuk birer megabaytlık parçalar halinde ilerler); bittikten sonra çalışmıyordur. Bir aralık indirmesi (`offset: 5_000_000, length: 2_500_000`) tamdır. Başlangıçtan hemen sonra bir `cancel`, `kAborted` ile biter.

#### `a_room_works_in_binary_and_in_json` (Theory true/false)
`unity_duel` eşleştirilir, katılınır, `room.protocol == "websocket"`, durum `hp` 100 ve vektör, send ve echo, `input`, `ping`, `render_time`, `done` ile kapanış; var olmayan bir odaya katılmak başarısız olur.

#### `the_switch_of_unity_webgl_decides_whether_a_webgl_build_gets_in` (Theory, 3 durum)
Bir WebGL derlemesi her HTTP çağrısında kendine `unity-webgl` der ve oyun sahibinin bunun için ayrı bir anahtarı vardır. `ANSEKAI_KEY_OFF` (Unity ve WebGL kapalı) `kSdkOff` verir; `ANSEKAI_KEY_NONE` (her SDK kapalı) `kSdkOff` verir; `ANSEKAI_KEY_ONLY_WEBGL` (Unity'nin geri kalanı kapalı, WebGL açık) çağrıyı geçirir, yani `kNotSignedIn`.

#### `PageBridge`, `a_callback_may_close_its_client_in_a_browser_too`
Testin, kendisinden ne istendiğini yazan ve tek bir poll'un olaylarını veren `IWebBridge`'i. Üç olayın ilki client'ı kapatır: arkasındaki diğer cevap ve oturum değişikliği atılır, ve bir sonraki client sonuncunun hiçbir numarasını kullanmaz. Ne node ne sunucu ister.

#### `the_codes_by_mail_go_out_by_their_names_and_come_back_in_their_types`
Beş çağrı `PageBridge`'e karşı: köprünün aldığı metot ve parametreler, oyunun vermedikleri olmadan; oyunun geri aldığı ticket, `EmailChange` ya da oyuncu.

## Ayarlar, sabitler ve sınırlar

| Ad | Değer | Anlamı |
|---|---|---|
| `CubeParty.kSpeed` | 6 | küp hızı, m/s |
| `CubeParty.kArena` | 19.4 | küp konumunun x ve z üzerindeki sınırı |
| `CubeParty.kBallRadius` | 0.6 | top yarıçapı, m |
| `CubeParty.kCube` | `res://cube.tscn` | Godot demosuyla paylaşılan prefab adı |
| cube `max_speed` | 11 | Ansekai 1.18'e kadarki bir sunucuda odanın küp için izin verdiği hız |
| cube template | `cubes`, tick 16 | örneğin oda şablonu ve hızı |
| gems | 6, -17..17 arasında doğar | `ansekai.start` içinde yapılır |
| pick distance | x ve z üzerinde 1.1, y < 1.6 | bir küp mücevheri aldığında |
| name limit | 16 karakter | oda kodunun kabul ettiği en uzun ad |
| ball hold | son dokunuştan yaklaşık 1 sn sonra | sonra sunucu onu geri alır (`SyncTests`'ten) |
| `TestLibrary.path` | env `ANSEKAI_LIB` | native kütüphane |
| time limits | 15 sn (`ClientTests`), 20 sn (çoğu), 30 sn (TLS), 60 sn (`StorageTests`) | testler asılı kalmaz, başarısız olur |
| `dead_server` | `http://127.0.0.1:1`, 3000 ms | reddeden bir hedef |
| silent target | `http://10.255.255.1` | asla yanıt vermeyen bir adres |
| error codes seen | `kAborted`, `kCannotStart`, `kKeyExists`, `kKeyNotFound`, `kNotSignedIn`, `kEmailTaken`, `kNetworkError`, `kSdkOff`, `"unsupported_on_webgl"` | `ErrorCodes` içindeki dizeler |

## Isıran şeyler

- `poll()` olmadan hiçbir şey tamamlanmaz. Unutursanız bir callback ya da Task asla bitmez. Tüm callback'ler poll yapan thread üzerinde çalışır.
- Başlayamayan bir çağrı istek id'si 0 döndürür ve yine de sonraki poll'da `cannot_start` ile yanıt verir; 0'ı "yanıt gelmeyecek" diye ele almayın.
- Sonuçlar değerdir, istisna değil: başarısız bir çağrı `ok == false` ve bir `error` dizesi verir. Yalnızca bir Task başlangıcında iptal edilmiş token `OperationCanceledException` fırlatır ve `Dispose` bekleyen Task'leri iptal eder.
- `CubeParty` içinde `mine_object_`, oda `sync_spawn` çağrısını yanıtlayana kadar 0 kalır; küp ondan önce hareket etmez.
- Sunucu konumları ayaklardır ve Z ekseni ters çevrilmiştir: her zaman `to_server_axes()` ve `from_server_axes()` ile dönüştürün ve küp merkezi için 0.5 m ekleyin.
- Eşzamanlı nesneler ikili formatı gerektirir. JSON odalarında `sync_spawn` başarısız olur.
- Sunucu topunu yalnızca yetkiyi elinde tutan hareket ettirir; diğerleri yalnızca onu örnekler.
- `cubes.luau` üretilmiştir: Kumi grafını (`cubes.kumi.json`) düzenleyin, yoksa bir sonraki kayıt onu ezer.
- Bir tick'te bir mücevher üzerindeki iki küp: tablo sırasındaki ilki kazanır.
- Testler tek bir sunucuyu ve oyunu paylaşır; her zaman `unique(...)` adları kullanın ve oluşturulan dosya ve klasörleri `finally` içinde temizleyin.
- Ortam eksikse testler atlanır; her şeyin atlandığı yeşil bir çalıştırma hiçbir şeyi kanıtlamaz. Atlanan test sayısına bakın.
- WebGL diske okuma ya da yazma yapamaz: `upload_file` ve `download_file` `unsupported_on_webgl` döndürür.
- `StorageTests` 40 MB'lık yüklemeler ve zaman sınırları kullanır; yavaş bir ağda zaman aşımına uğrayabilir.
- `ClientTests`, asla yanıt vermeyen bir çağrı için `10.255.255.1` adresine yönelir; onu zaman aşımı yerine hemen reddeden bir ağ hatayı değiştirir.

## Nasıl değiştirilir

1. **Yeni bir native çağrı için test ekleyin.** Modülünün sınıfını seçin (örneğin data benzeri şeyler için `ModuleTests`), oradan bir `[SkippableFact]` kopyalayın, `using var client = signed_in();` ile başlayın, çağrıyı `finish<T>(client, done => client.<module>.<call>(..., done))` ile yapın, `ok` ya da tam `ErrorCodes` dizesini doğrulayın. Anahtarlar için `unique("name")` kullanın.
2. **Aynı testi WebGL yolu için de ekleyin.** `WebGLTests` içine bir `[SkippableFact]` ekleyin, `using var web = signed_in(); var client = web.client;` ile başlayın ve aynı doğrulamaları yeniden kullanın. Çağrı disk gerektiriyorsa, bunun yerine `"unsupported_on_webgl"` doğrulayın.
3. **Bir Task ikizi için test ekleyin.** `AsyncTests` içinde `client.<module>.<call>_async(...)` çağırın ve `pump(client, task)` ile sarın.
4. **Yeni bir test ortam değişkeni ekleyin.** Testte `Environment.GetEnvironmentVariable` ile okuyun, açık bir mesajla `Skip.IfNot(...)` içine koyun ve yukarıdaki tabloya ve test sunucusunu başlatan betiğe (bu bölümün dışında) ekleyin.
5. **Cube Party örneğini değiştirin.** Sunucu davranışı için Kumi grafını (`cubes.kumi.json`) düzenleyin ve `cubes.luau` dosyasını yeniden üretin; istemci için `CubeParty.cs` dosyasını düzenleyin. `kCube` değerini Godot prefab adıyla eşit tutun, arena boyutunu paneldeki dünyayla eşit tutun ve dosyanın `Tests~/Sample.Check` içinde derlenmeye devam etmesini sağlayın (Unity taslaklarını kullanır; yeni bir Unity API'si orada bir taslak gerektirir, bkz. bölüm 2).
