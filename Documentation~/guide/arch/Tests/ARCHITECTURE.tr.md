# Mimari: unity-tests-webgl (Ansekai-Unity içindeki Tests~, WebGL~, Samples~)

Dizin: [README](../../tr/unity-tests-webgl/README.md). Ayrıntılar: [bölüm 1](../../tr/unity-tests-webgl/part-1.md), [bölüm 2](../../tr/unity-tests-webgl/part-2.md). İngilizce: [ARCHITECTURE.md](ARCHITECTURE.md).

Bunların hepsi Unity SDK deposundadır (Ansekai-Unity, klasör `Ansekai/SDKs/unity`). Adı `~` ile biten klasörleri Unity atlar; bu yüzden hiçbiri oyun derlemesine girmez. Sözcükler: **Ansekai** = oyun backend'i; **main** = merkezi sunucu; **home** = odanın çalıştığı sunucu; **room** (oda) = çalışan tek bir maç; **plugin** = sunucu tarafı betik; **Kumi** = **Luau** yazan görsel betik aracı; **Tsunagi** = io_uring ağ motoru; **Kura** = nesne deposu; **world** = sunucunun hamleleri denetlemek için kullandığı seviye; **sync** = AnsekaiSync.

## 1. Parçalar ve birbirleriyle konuşmaları

```
 Samples~/CubeParty          Tests~/Core.Tests (net8.0, xunit)        Tests~/Sample.Check (netstandard2.1)
 CubeParty.cs + cubes.luau    *Tests.cs, WebHost.cs, NativeLibrary.cs   Core + AnsekaiBehaviour + extensions
        |  (derleyen: Sample.Check)  |            |                      + AnsekaiSync + örnek + Editor/**
        +--------------------------> |            |                      dosyalarını UnityStubs.cs'e karşı derler
                                     |            |
                        Compile Include "Runtime/Core/**" + Editor/World/WorldFile.cs + WorldUpload.cs
                                     |
              +----------------------+------------------------+
              | native yol                                    | WebGL yolu
              v                                               v
   libansekai (C, [DllImport("ansekai")],            WebGLBackend -> HostBridge (WebHost.cs)
   TestLibrary / ANSEKAI_LIB bulur)                       | stdin/stdout üzerinde bir JSON satırı
              |                                           v
              |                                  node WebGL~/test/host.mjs
              |                                           v
              |                                  createBridge (WebGL~/bridge.mjs)
              |                                           v
              |                                  @ansekai/web 1.3.2 (Web SDK)
              +----------------------+--------------------+
                                     v
                  gerçek Ansekai test sunucusu (ANSEKAI_URL, ANSEKAI_KEY)

 Tests~/Core.WebGL (netstandard2.1, UNITY_WEBGL tanımlı): Core'u WebGL'in gördüğü gibi sadece derler
 WebGL~/build.mjs: esbuild, entry.mjs'i (+ köprü + Web SDK) Runtime/Plugins/WebGL/ansekai.jslib içine paketler
 WebGL~/test/jslib.test.mjs: o jslib'i node:vm içinde sahte Emscripten heap'iyle çalıştırır
```

Üç .NET test projesi kaynağı kopyalamaz, paylaşır: Core dosyalarını göreli yolla `Compile Include` eder. `Core.Tests` net8.0 hedefler (libansekai gerekir); `Core.WebGL` ve `Sample.Check` netstandard2.1 hedefler ve sadece derlenir.

## 2. Ana veri akışları

### 2.1 Bir native test çağrısı

```
test thread'i                       libansekai thread'leri           sunucu
 client.data.get(..., cb) ------->  isteği başlatır, numara döner
 (numara 0 = başlayamadı)             ... ağ ...                  <-> cevap
 döngü { client.poll(); 5 ms uyu }
   poll() cb'yi BU thread'de çalıştırır <- cevap kütüphane içinde kuyruğa girmişti
 Reply üzerinde assert (ok, error, status)
```

Başlayamayan çağrı yine de sonraki `poll()` içinde callback ile `cannot_start` cevabı verir. Ölü adres `network_error` ve status 0 verir. `Dispose()` bekleyenleri atar ve bekleyen Task'leri iptal eder.

### 2.2 Host süreci üzerinden bir WebGL test çağrısı

```
WebGLTests -> WebGLBackend -> HostBridge.command(name, args_json)
   kilit; node stdin'ine {"op":"command","name":..,"args":..}\n yaz; stdout'tan bir satır oku
host.mjs  -> bridge.command(name,args)  -> run(token, work): pending[token]=AbortController
   hemen döner ({} ya da {handle}...). İş node içinde sürer.
sonra: client.poll() -> command("poll") -> {events:[{t:"result", token, ...}]} -> C# çağrıyı bitirir
bayt:  upload'tan ÖNCE put(token,b64);  download'tan SONRA take_size(token) sonra take(token)
```

### 2.3 Gerçek derleme (test değil)

C# -> `ansekai.jslib` (Emscripten işaretçileri ve metinleri) -> `createBridge` -> Web SDK -> HTTP/WebSocket -> sunucu. Test yolu jslib yerine stdin/stdout kullanır ama aynı köprü kodunu çalıştırır; yani sınanan mantık aynıdır.

### 2.4 Cube Party

`Start()` arenayı kurar, `AnsekaiClient` oluşturur, giriş yapar (`auth.me_async`, yoksa `guest_async`), `cubes` şablonlu bir odayı listeler ya da oluşturur ve katılır. Her karede: `client_.poll()`, diğer küpleri `render_time()` anında `sync_sample` ile çizer, kendi küpünü yerelde oynatır ve `sync_move` gönderir. Sunucuda `cubes.luau`, `ansekai.room.sync.position` okur, mücevher puanı verir, `gems/<n>` ve `players/<id>` durumunu yazar ve `pick` yayınlar.

### 2.5 World yükleme testi

`WorldFile` baytları bellekte kurar (`AWLD`, sürüm 1, JSON boyutu, 4'e hizalı JSON, ikili veri). `WorldUpload.send(url, game, key, name, bytes)` bunu bir deploy anahtarıyla gönderir; sunucu sürüm numarası döner; ikinci yükleme aynı world'ün 2. sürümüdür; geçersiz world `invalid_world`, yanlış anahtar 401 verir.

## 3. Durum ve nerede durduğu

| Durum | Nerede | Ömrü |
|---|---|---|
| Sunucu verisi (hesaplar, odalar, dosyalar, world'ler, cache) | test sunucusu, veritabanı ve Kura | koşudan uzun yaşar; testler `unique(...)` adlar kullanır ve yaptıklarını siler |
| Oyuncu oturumu | bellek, ya da `storage_path` / `ANSEKAI_STORAGE_FILE` verilmişse JSON dosyası | geçici dosya, `finally` içinde silinir |
| İndirme devam durumu | hedefin yanında `<target>.part` ve `<target>.part.etag` | indirme bitene kadar |
| Köprü durumu (`events`, `pending`, `bytes`, `moving`, `rooms`, `subscriptions`, `client`, `counter`, `known`, `leaving`, `keeping`, `ended`) | node sürecinin (ya da tarayıcının) belleği | köprü başına; `close()` ya da süreç sonunda gider |
| `HostBridge` | bir `Process` + `lock_` | `WebClient` başına; `Dispose` bitirir |
| `ansekai.jslib` | üretilmiş dosya `Runtime/Plugins/WebGL/ansekai.jslib` | `npm run build` ile yeniden yapılır |
| `obj/`, `bin/` | MSBuild çıktısı | yeniden üretilir, elle düzenlenmez |
| Örnek durumu | MonoBehaviour içinde `Player`, `Other`, `players_`, `others_`, `gems_`; `cubes.luau` içinde `players`, `gems` tabloları | oyun oturumu / oda ömrü |

Bu modül veritabanına kendisi dokunmaz; sadece veritabanı olan bir sunucuyla konuşur. `new_player_each_run_` kapalıyken `CubeParty`, `Application.persistentDataPath` altına `cube-party.json` yazar.

## 4. Thread'ler ve kilitler

- SDK kuralı: **tüm callback'ler ve Task tamamlanmaları `poll()` çağıran thread'de çalışır**. `ClientTests` bunu managed thread numaralarını karşılaştırarak kanıtlar. Unity'de bu ana thread'dir (`Update`); `async void Start()` bu yüzden bir `await` sonrasında sahneye dokunabilir.
- `HostBridge.send` `lock_` alır: bir satır çıkar, bir satır girer, aynı anda tek istek. Zaman aşımı yoktur: takılan node testi de takar.
- node içinde köprü tek thread'lidir (JS olay döngüsü). `poll` kuyruğu `splice` ile alır.
- Testlerde sonucu beklemek her zaman "poll et, 5 ms uyu" ve süre sınırıdır (15, 20, 30 ya da 60 sn); takılan test beklemek yerine başarısız olur. İstisna yukarıdaki `HostBridge.send`'dir.
- Depolama testleri `AnsekaiOptions.threads` ayarlar (3, kuyruk testinde 1): SDK içinde aynı anda kaç aktarım çalışacağı.
- xunit test sınıflarını paralel çalıştırabilir. Tüm testler tek sunucudaki tek oyunu paylaşır; yalıtım kilitle değil `unique(...)` adlarla sağlanır. (unclear: projenin paralelliği ayarlayıp ayarlamadığı; bir xunit yapılandırma dosyası görülmedi.)

## 5. Nasıl bozulur ve nasıl toparlanır

| Hata | Ne olur |
|---|---|
| Ortam değişkeni yok, node yok, `node_modules/@ansekai` yok | testler atlanır (`Skip.IfNot`, `HostBridge.available`) |
| Sunucuya ulaşılamıyor | `network_error`, status 0 (testler `http://127.0.0.1:1` kullanır) |
| Çağrı başlayamıyor | numara 0, sonraki `poll` içinde `cannot_start` |
| Çağrı iptal edildi | `aborted`; köprüde `cancel` hemen sonuçlandırır, geç gelen gerçek sonucu `settle` atar |
| İstemci dispose edildi | bekleyen callback'ler atılır, bekleyen Task'ler iptal edilir; `close_all()` Unity'de domain reload olmadan Play durumunu karşılar |
| Callback exception atar | yakalanır, `AnsekaiLog.on_error` ile günlüğe yazılır, sonraki callback'ler çalışır |
| node süreci ölür | `HostBridge.send` `InvalidOperationException("the bridge process ended")` atar |
| Köprü komutu başarısız | host `{error: ...}` cevaplar; `HostBridge` exception atar |
| İndirme yarıda kesildi | `.part` + `.part.etag` kalır; sonraki `download_file` devam eder |
| WebGL disk ister | `unsupported_on_webgl` |
| Sunucuda oturum düştü | oyunun yolda bir çıkışı yoktur, bu yüzden oturum olayı, onu duyan çağrının hatasıyla `signedOut` değil `ended` der |

Bu modülde kendiliğinden toparlanacak bir şey yoktur: başarısız koşu yeniden koşulur. Çöken bir testten kalan sunucu verisi zararsızdır, çünkü adlar benzersizdir.

## 6. Güvenlik sınırları

- **Neye güvenir**: ortam değişkenlerinin gösterdiği test sunucusuna, node dosyasına (`ANSEKAI_NODE` ya da `PATH` içindeki ilk `node`) ve `WebGL~/node_modules` klasörüne. Test sunucusunun kendi sertifikası vardır; bu yüzden async testler `insecure_tls = true` ayarlar. `RoomTests` ise sunucu PEM'ini `ANSEKAI_TLS_CA` içinden `ca_pem` alanına yükler. İkisi de yalnız test içindir.
- **Neyi denetler**: JSON parametrelerinin doğru kaçışlandığını (`escapes_what_a_game_puts_in_a_call`), bozuk JSON'un reddedildiğini (`refuses_text_that_isnt_json`, `refuses_text_that_nests_too_deep`), her sunucu ve oyunun kendi oturum dosyası olduğunu ve yalnızca bellekte tutmanın dosya yazmadığını (`SessionTests`), bir dünyanın yalnızca sayılan bir adrese gittiğini (`WorldTests`), odanın hızlı hamleleri ve duvardan geçişi reddettiğini (`SyncTests`, `max_speed`), kapatılmış SDK'nın reddedildiğini (`kSdkOff`, başlık `X-Ansekai-SDK: unity-webgl/<version>`, WebGL için ayrı anahtar), NaN içeren world'ün reddedildiğini (`invalid_world`), yanlış deploy anahtarının 401 aldığını, convex şeklin en çok 256 nokta taşıdığını.
- **Gizliler**: oyun anahtarı, deploy anahtarı ve `ANSEKAI_GAME_ID` yalnız ortam değişkenlerinden gelir; bu modüldeki hiçbir dosyada durmaz. `Samples~/CubeParty` anahtar alanı varsayılan olarak boştur.
- **Köprü girdisi**: C# tarafına güvenilir; bu yüzden `command`, "bilinmeyen komut hata atar" dışında doğrulama yapmaz. Host stdin'i yalnız üst sürecinden okur.
- **Yan etki uyarısı**: world yükleme testi gerçek bir sunucuda gerçek bir yeni world sürümü yazar.

## 7. Başarım sınırları

- Köprüdeki indirme 1 MiB'lik parçalarla ilerler (`kChunk`); ilerleme adımı da budur. Web SDK ile yükleme tek istektir; bu yüzden ilerleme yalnız sonda değişir.
- Depolama testleri 3 MB (dosya), 12 MB (köprü) ve 40 MB (kuyruk, devam) veri taşır; yavaş ağlarda 60 sn sınırına takılabilir.
- Örnek: küp `max_speed` 11 (Ansekai 1.18'e kadarki sunucular için), saniyede 16 tick, 6 mücevher, toplama mesafesi 1.1 m, her karede `sync_move`.
- Testlerde Core timeline'ı ayarlandığı yerde yaklaşık 1 saniyelik anlık görüntü tutar (`new Timeline(1, 1.0)`).
- `jslib.test.mjs` 1 MB'lik sahte heap kullanır ve jslib'in 20000 karakterden uzun olması beklenir.
- stdin/stdout üzerindeki her köprü çağrısı bir süreç gidiş-dönüşü kadar tutar; test için yeterli, hız için tasarlanmadı.

## 8. Nasıl sınanır (test dosyaları)

| Dosya | Gereken |
|---|---|
| `SdkInfoTests.cs`, `JsonTests.cs` | hiçbir şey |
| `TimelineTests.cs` | native karşılaştırma için `ANSEKAI_LIB` |
| `ClientTests.cs` (tek başına çalışan `CloseAllTests` ile), `AsyncTests.cs` | `ANSEKAI_LIB`; bazıları ayrıca `ANSEKAI_URL`, `ANSEKAI_KEY`, `ANSEKAI_KEY_OFF` |
| `AuthTests.cs`, `ModuleTests.cs`, `StorageTests.cs` | kütüphane + sunucu + anahtar |
| `CodeTests.cs` | sunucu istemez: native yol için `ANSEKAI_LIB`, diğeri için node ve `WebGL~/node_modules` |
| `RoomTests.cs` | ayrıca sunucuda `unity_duel*`, `unity_pair` şablonları ve `ANSEKAI_TLS_URL`, `ANSEKAI_TLS_CA` |
| `SyncTests.cs` | `ANSEKAI_SYNC_TEMPLATE`, `ANSEKAI_SYNC_OBJECTS_TEMPLATE` |
| `WebGLTests.cs` | node, `WebGL~/node_modules`, sunucu, anahtar, `ANSEKAI_KEY_OFF/_NONE/_ONLY_WEBGL` |
| `WorldTests.cs` | dört test hiçbir şey istemez; canlı test `ANSEKAI_URL`, `ANSEKAI_GAME_ID`, `ANSEKAI_DEPLOY_KEY` ister |
| `WebGL~/test/jslib.test.mjs` | üretilmiş bir `ansekai.jslib` |

Komutlar (CI iş akışı dosyalarından): `dotnet test Tests~/Core.Tests`; `WebGL~` içinde `npm ci --ignore-scripts` ve `npm test`; `dotnet build Tests~/Core.WebGL`; `dotnet build Tests~/Sample.Check` ve bir de `-p:Input=new` ile. Release iş akışı paketi yapar, native kütüphanelerini `tools~/native.json` ile denetler, `dotnet test Tests~/Core.Tests` çalıştırır ve `Tests~`, `WebGL~` klasörlerini paket tar dosyasının dışında bırakır; o dosyayı ayrı bir iş yayımlar.

## 9. Nasıl eklenir / değiştirilir

1. **Yeni native çağrı testi**: modülünün sınıfına bir `[SkippableFact]` ekleyin, `using var client = signed_in();`, `finish<T>` ile çağırın, `ok` ya da tam `ErrorCodes` metnini assert edin, `unique("name")` kullanın.
2. **Aynı test WebGL için**: `WebGLTests` içine, o sınıfın `signed_in()` yardımcısıyla ekleyin; disk isteyen özellikte `unsupported_on_webgl` assert edin.
3. **Task ikizi**: `AsyncTests` içine ekleyin ve `pump(client, task)` ile sarın.
4. **Yeni ortam değişkeni**: testte okuyun, `Skip.IfNot(...)` içine koyun, [bölüm 1](../../tr/unity-tests-webgl/part-1.md) içinde ve test sunucusunu başlatan betikte (bu modülün dışında) belgeleyin.
5. **Yeni köprü komutu**: `WebGL~/bridge.mjs` içindeki `commands` tablosuna bir fonksiyon ekleyin (async ise `run(token, ...)`, anlıksa düz nesne); C# çağıranını `Runtime/Core` içine ekleyin; `WebGLTests` içine test ekleyin; `host.mjs` değişmez; `WebGL~` içinde `npm run build` çalıştırın.
6. **Yeni oda olayı türü**: `kRoomEvent` içine bir numara, `join` içine bir `room.on(...)` satırı ve C# okuyucusuna aynı numarayı ekleyin.
7. **Örnek yeni bir Unity API kullanıyor**: üyeyi `Tests~/Sample.Check/UnityStubs.cs` içine ekleyin ve `dotnet build Tests~/Sample.Check` çalıştırın (bir de `-p:Input=new`).
8. **World testi**: `WorldTests.cs` içine bir `[Fact]` ekleyin, `read(world.to_bytes(source))` kullanın; z'nin ters döndüğünü ve üçgen sarımının değiştiğini unutmayın.
9. **Cube Party'yi değiştirmek**: Kumi grafiğini (`cubes.kumi.json`) düzenleyin ve `cubes.luau`'yu yeniden üretin (elle düzenlemeyin); `kCube`'u Godot prefab adıyla, arenayı da panelde tanımlı world ile aynı tutun.
10. **Web SDK'yı yükseltmek**: `WebGL~/package.json` içindeki `@ansekai/web`'i değiştirin, `npm install`, `npm run build`, iki test takımını da çalıştırın.
