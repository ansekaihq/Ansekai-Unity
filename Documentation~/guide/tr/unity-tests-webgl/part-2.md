# unity-tests-webgl — bölüm 2: host süreci, world testleri, Unity stub'ları ve WebGL köprüsü

## Bu bölüm nedir

Ansekai bir oyun backend'idir (oyunlara hesap, oda, dosya, veri gibi şeyler sağlayan bir sunucu). Bu klasör onun Unity SDK'sıdır: bir Unity oyununun Ansekai ile konuşmak için kullandığı pakettir. Bu modülün 2. bölümü dört konuyu kapsar:

1. **C# ile yazılmış bir test yardımcısı** (`Tests~/Core.Tests/WebHost.cs`). WebGL köprüsünü bir node süreci olarak başlatır; böylece C# testleri paketin WebGL yolunu tarayıcı ya da Unity olmadan kullanabilir.
2. **World dosyası testleri** (`Tests~/Core.Tests/WorldTests.cs`). "World" (dünya), Unity editörünün bir sahnenin şekilleriyle (kutular, küreler, mesh'ler, arazi) dışa aktardığı bir dosyadır; Ansekai sunucusu aynı seviyede fizik ("sync", eşzamanlama) çalıştırabilsin diye vardır. Testler dosya biçimini ve yüklemeyi denetler.
3. **Unity stub'ları** (`Tests~/Sample.Check/UnityStubs.cs`). Unity API şekillerinin sahte kopyalarıdır; böylece örnek kod Unity olmadan, düz .NET ile derlenebilir.
4. **WebGL köprüsü** (`WebGL~/bridge.mjs`, `entry.mjs`, `test/host.mjs`, `test/jslib.test.mjs`). Unity'nin WebGL derlemesi tarayıcıda çalışır. Orada C# soketleri normal yolla açamaz; bu yüzden paket Web SDK'yı (`@ansekai/web`, JavaScript SDK) yeniden kullanır. Köprü, C# ile Web SDK arasındaki JavaScript yapıştırıcı koddur.

Bu parçada ayrıca MSBuild'in ürettiği (assembly bilgisi) dört otomatik `obj/` dosyası da vardır. Bölümün sonunda listelenmişlerdir; kimse bunları elle düzenlemez.

Burada kullanılan sözcükler: **main** = ana Ansekai sunucusu; **room** (oda) = bir sunucudaki canlı oyun oturumu; **plugin/Kumi** = sunucu tarafı betikler (Luau ya da görsel); **Tsunagi** = sunucunun altındaki io_uring ağ motoru; **Kura** = dosyaların arkasındaki nesne deposu (object store); **poll** = C#'ın geri çağrılmak yerine her karede "ne oldu?" diye sormasıdır. **jslib** = Unity'nin derlemeye yapıştırdığı JavaScript'i tutan bir Unity WebGL dosyasıdır (`ansekai.jslib`).

## Baştan sona nasıl çalışır

Gerçek bir derlemede WebGL yolu:

```
C# game code
   |  command(name, json)   put(token, bytes)   take_size / take
   v
ansekai.jslib  (pointers and strings of Emscripten; has bridge + Web SDK bundled by build.mjs from entry.mjs)
   v
createBridge(web, options)   <- bridge.mjs, pure logic
   v
Web SDK (Ansekai client) -> HTTP / WebSocket -> server
   ^
   +-- events queue  -> C# calls command("poll") each frame
```

Aynı yol testlerde (tarayıcı yok, Unity yok):

```
xunit test (WebGLTests.cs)
   |  HostBridge.send(): one JSON line on stdin
   v
node WebGL~/test/host.mjs  -> createBridge(real @ansekai/web)
   |  one JSON line on stdout
   v
HostBridge returns the answer to C#
```

Protokol kuralları:
- Hiçbir çağrı bloklamaz. `call` hemen döner; çağrının sonu, aynı `token` ile (C#'ın seçtiği bir sayı) bir `result` olayı olarak sonraki `poll` içinde gelir.
- `poll`, `{ events: [...] }` döndürür ve kuyruğu boşaltır; hiçbir şey yoksa `null` döndürür.
- Baytlar (yüklemeler ve indirmeler) JSON'dan ayrı geçer: `upload`'dan önce `put(token, bytes)`, `download`'dan sonra `take_size` ve ardından `take`.

World testlerinin akışı: bellekte bir `WorldFile` kurulur, `to_bytes(source)` çağrılır, test baytları geri okur (`AWLD` başlığı, JSON, ikili veri) ve sayıları denetler. Ek bir test, dosyayı bir deploy key ile gerçek bir sunucuya yükler.

## Dosyalar

### `Tests~/Core.Tests/WebHost.cs` — C# testleri için node köprüsünü süreç olarak çalıştırır

Tek sınıflı üst düzey bir dosya: `HostBridge`. `IWebBridge`'i (SDK'nın köprüye ulaşmak için kullandığı, `Runtime/Core/WebBridge.cs` içindeki C# arayüzü: `command`, `put`, `take_size`, `take`) ve `IDisposable`'ı uygular. `Tests~/Core.Tests/WebGLTests.cs` tarafından kullanılır (grep başka kullanıcı bulmadı). Onu kullanan testler, node ya da npm paketleri yoksa atlanır.

#### `class HostBridge : IWebBridge, IDisposable`
`process_` alanında bir `System.Diagnostics.Process` (node süreci) ve bir `lock_` nesnesi sarar. Protokol "bir satır içeri, bir satır dışarı" olduğu için aynı anda yalnızca bir istek geçer.

#### `HostBridge(Process process)` (private constructor)
Süreci saklar. Yalnızca `start` bir tane üretir.

#### `static string folder`
`WebGL~` klasörünü bulur. `AppContext.BaseDirectory`'den (test çıktı klasörü, `Tests~/Core.Tests/bin/Debug/<framework>`) başlar ve alt öğesi `WebGL~` olan bir klasör bulana kadar üst klasörlere çıkar. Yolu döndürür, bulamazsa `null` döndürür. Yan etkisi yoktur.

#### `static bool available`
Yalnızca üçü de doğruysa true olur: klasör bulunmuştur, `WebGL~/node_modules/@ansekai` vardır (yani `npm install` çalıştırılmıştır) ve `node()` bir node ikilisi (binary) bulur. Testler atlayıp atlamayacaklarına buna bakarak karar verir.

#### `static string node()` (private)
Node'u bulur. Env `ANSEKAI_NODE` ayarlıysa ve boş değilse, dosya varsa o kullanılır, yoksa sonuç `null` olur (bu durumda PATH'e geri dönmez). Ayarlı değilse `PATH` içindeki her dizinde `node` adlı bir dosya arar. Hiçbir şey bulunamazsa `null` döndürür. (Uç durum: Windows'ta dosyanın adı `node.exe`'dir; bu kod yalnızca `node` arar, bu yüzden orada `ANSEKAI_NODE` olmadan bulamaz.)

#### `static HostBridge start(string storage_file = null)`
`node WebGL~/test/host.mjs` komutunu, çalışma dizini `WebGL~` olacak şekilde, stdin ve stdout yönlendirilmiş ve shell kullanmadan başlatır. `storage_file` verilirse env `ANSEKAI_STORAGE_FILE` olarak aktarılır; bu, host'un kaydedilmiş oturumu o dosyada tutmasını sağlar (tarayıcıdaki localStorage gibi), böylece bir test "oyunu yeniden başlatıp" yine de oturum açmış kalabilir. Önce `available` çağrılmalıdır: node yoksa `node()` null döndürür ve `ProcessStartInfo` başarısız olur.

#### `JsonValue send(JsonValue request)` (private)
Kilit altında: `request.to_json()` ve bir satır sonunu stdin'e yazar, flush eder, stdout'tan bir satır okur. Satır `null` ise `InvalidOperationException("the bridge process ended")` fırlatır. Satırı ayrıştırır; cevapta `error` anahtarı varsa o metinle `InvalidOperationException` fırlatır. Aksi halde ayrıştırılmış cevabı döndürür. Node cevap verene kadar bloklar (zaman aşımı yoktur: takılan bir host testi de takar). Host'un stdout'a yazdığı JSON satırı olmayan herhangi bir şey bunu bozar.

#### `string command(string name, string args_json)`
`{"op":"command","name":..., "args":...}` gönderir (args varsayılanı `{}`). Cevabın `result` değerini JSON metni olarak döndürür; sonuç JSON null ise `null` döndürür. `IWebBridge`'in parçasıdır.

#### `void put(int token, byte[] data)`
`{"op":"put","token":..., "b64": <base64>}` gönderir. Satır protokolü metin olduğu için baytlar base64 olarak taşınır.

#### `int take_size(int token)`
`op: "take_size"` gönderir; `result` içindeki sayıyı döndürür (`-1` bayt yok demektir).

#### `byte[] take(int token)`
`op: "take"` gönderir; `b64`'ü base64'ten çözer, null ise `null` döndürür. Host baytları sonra unutur.

#### `void Dispose()`
stdin'i kapatır (host'un readline döngüsü durduğu için bu host'u bitirir), 3000 ms'ye kadar bekler, süreç hâlâ yaşıyorsa öldürür, `InvalidOperationException`'ı (zaten çıkmış) yok sayar ve süreç nesnesini dispose eder.

### `Tests~/Core.Tests/WorldTests.cs` — Unity dışa aktarıcısının yazdığı world dosyasının testleri

`WorldTests` sınıfı (xunit). `WorldFile` ve `WorldUpload`'u (`Editor/World/` içinde, namespace `ansekai.editor`) test eder; bunlar Ansekai'nin `docs/worlds.md` dosyasında anlatılır. Dosya biçimi, `read` yardımcısının gösterdiği gibi: 4 ASCII bayt `AWLD`, bir uint32 sürüm (`1`), bir uint32 JSON boyutu, JSON baytları, sonra 4'ün katına tamamlayan dolgu (padding), sonra ikili veri. JSON içindeki şekiller `offset` değerleriyle ikili kısma işaret eder.

Test edilen ana fikir: Unity sol elli (z ileri), sunucu sağ elli; bu yüzden z işaret değiştirir, kuaterniyon x ve y işaret değiştirir ve üçgenlerin sarım yönü (winding) ters çevrilir.

#### `static (JsonValue json, byte[] data) read(byte[] file)` (private yardımcı)
`AWLD` sihirli sayısını (magic) ve `1` sürümünü doğrular, JSON boyutunu okur, verinin nerede başladığını `(12 + size + 3) / 4 * 4` olarak hesaplar (JSON 4 bayta dolgulanmış), JSON'u ayrıştırır ve kalan baytlarla birlikte döndürür. İlk üç test tarafından kullanılır.

#### `static float number(byte[] data, int offset)` (private yardımcı)
`offset` konumundaki little-endian bir float okur.

#### `static JsonValue source` (private özellik)
`to_bytes`'ın dosyanın nereden geldiğini anlatmak için aldığı yeni bir JSON nesnesi: `{engine:"unity", version:"6000.0.32f1", scene:"Arena"}`.

#### `places_turn_from_the_axes_of_unity_to_those_of_the_server`
Dönüşlü ve `Surface { friction, restitution }` içeren bir kutu ile 3 köşeli ve 1 üçgenli bir mesh ekler. Denetler: `world.bodies == 2`, `world.triangles == 1`, source engine `unity`, kutu konumu z `3 -> -3`, `(0.1, 0.2, 0.3)` dönüşü x `-0.1`, y `-0.2`, z `0.3` olur, sürtünme `0.2` yazılır, mesh gövdesinde `friction` anahtarı yoktur (yüzey verilmemiş), köşe z'si tersine döner (`1 -> -1`) ve indeksler `0,1,2` `0,2,1` olur.

#### `a_terrain_starts_at_its_far_edge_with_its_rows_turned_around`
İki sıfırdan farklı örneği olan 4x4 bir yükseklik ızgarası; `heightfield("Hills", position, 4, 2, 3, heights)`. (4, 2, 3 sayısal argümanlarının anlamı bu dosyadan belli değil; doğrulamalar 4'ün çözünürlük, 2'nin bir eksendeki ölçek ve 3'ün `shape.scale[2]` içinde görünen ölçek olduğunu düşündürüyor.) Denetler: arazi Unity'de z 20..29 arasını kaplar, bu yüzden gövde konumu z `-29` olur; örnekler satırlar ters çevrilmiş olarak saklanır (`heights[3,2]=7` verinin başında, `heights[0,1]=1` son satırda görünür); `scale[2]` `3`'tür.

#### `an_object_that_moves_goes_with_its_key_apart_from_the_still_bodies`
Duran bir kutu, `Moving { key = "ball", mass = 2 }` ile dinamik bir küre ve `Moving { key = "door", kinematic = true }` ile kinematik bir kutu ekler. Denetler: `bodies == 1`, `objects == 2`, `json.bodies` 1 öğe içerir, `objects[0]` anahtarı `ball`, hareketi `dynamic`, kütlesi `2`, z'si ters çevrilmiştir; `objects[1]` hareketi `kinematic`'tir. Anahtarsız bir `Moving`, `sphere`'in `ArgumentException` fırlatmasına yol açar.

#### `a_convex_has_at_most_256_points`
257 noktalı `convex`, `ArgumentException` fırlatır. Sınır 256'dır.

#### `a_world_only_goes_to_an_address_that_counts`, `a_world_whose_server_names_another_kind_of_address_stays_here`
İyi ve kötü adreslerle `WorldUpload.server_of`, ve `ftp` bir home söyleyen `FakeServer`'a bir yükleme: `invalid_url`, yalnızca bilet istenmiştir.

#### `a_deploy_key_that_writes_exports_a_world_and_a_new_export_is_its_next_version` (SkippableFact, async)
Canlı bir test. Env `ANSEKAI_URL`, `ANSEKAI_GAME_ID`, `ANSEKAI_DEPLOY_KEY` değerlerini okur ve biri boşsa atlanır (`Skip.If`). Zemin kutusu, kapsül, küre, dışbükey rampa (6 nokta), heightfield ve hareketli bir top içeren bir world kurar, `WorldUpload.send(url, game, key, "Unity Arena", bytes)` ile yükler. Beklenen: `version 1`, `world.bodies 5`, engine `unity`, `world.locked` true. Bir sandık ekler ve tekrar yükler: `version 2` ve aynı `world.id`. Sonra yarıçapı NaN olan bir küreli world reddedilir; `WorldUploadException` fırlatılır ve `error` değeri `invalid_world`'dür. Son olarak yanlış bir anahtar `ansekai_dk_wrong` durum `401` verir. Yan etkiler: env değişkenlerinin gösterdiği sunucuya gerçekten bir world yazar (aynı ada sahip mevcut bir world'ün "sonraki sürümü" olur).

### `Tests~/Core.Tests/obj/Debug/net8.0/.NETCoreApp,Version=v8.0.AssemblyAttributes.cs` — üretilmiş

MSBuild çıktısı. `TargetFrameworkAttribute` assembly özniteliğini `.NETCoreApp,Version=v8.0` olarak ayarlar (".NET 8.0"). Düzenlemeyin; her derlemede yeniden üretilir.

### `Tests~/Core.Tests/obj/Debug/net8.0/Core.Tests.AssemblyInfo.cs` — üretilmiş

MSBuild çıktısı. Company/product/title `Core.Tests`, configuration `Debug`, sürüm `1.0.0.0`, bilgi amaçlı sürüm `1.0.0+<commit hash>` olarak ayarlar. Düzenlemeyin.

### `Tests~/Core.WebGL/obj/Debug/netstandard2.1/.NETStandard,Version=v2.1.AssemblyAttributes.cs` — üretilmiş

`Core.WebGL` projesi için aynı türden dosya: hedef framework `.NETStandard,Version=v2.1` (bu dosya planda listelenir; içeriği standart özniteliktir). Düzenlemeyin.

### `Tests~/Core.WebGL/obj/Debug/netstandard2.1/Core.WebGL.AssemblyInfo.cs` — üretilmiş

`Core.WebGL` için assembly bilgisi: ad `Core.WebGL`, `Debug`, `1.0.0.0`, bilgi amaçlı sürüm `1.0.0+<hash>`. Düzenlemeyin.

### `Tests~/Sample.Check/UnityStubs.cs` — örneğin Unity olmadan derlenmesi için sahte Unity API'si

CI (`.github/workflows/ci.yml`), örnek kodun hâlâ derlendiğini denetlemek için `dotnet build Tests~/Sample.Check` komutunu (ayrıca `-p:Input=new` ile) çalıştırır. Buradaki her şey yalnızca bir şekildir: "burada hiçbir şey çalışmaz". Çoğu metot varsayılan değer (`null`, `0`, `default`) döndürür ya da hiçbir şey yapmaz. Örnek, stub'lanmamış bir Unity üyesini kullanmaya başlarsa bu derleme başarısız olur ve üye buraya eklenir. Her tür kaynak sırasıyla listelenir; aksi belirtilmedikçe hepsi `namespace UnityEngine` içindedir.

#### Öznitelikler (Attributes)
`SerializeFieldAttribute`, `DisallowMultipleComponentAttribute`, `TooltipAttribute(string text)`, `RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType)` ve `enum RuntimeInitializeLoadType { SubsystemRegistration }`. `[SerializeField]` vb. derlensin diye boş özniteliklerdir.

#### `class Object`
`name`, static `Destroy`, `DontDestroyOnLoad`, `Instantiate<T>(original, position, rotation)` (orijinali döndürür) ve `==`, `!=`, `Equals`, `GetHashCode`. `==`'nin her zaman `true`, `!=`'nin `false` döndürdüğüne dikkat edin (stub, Unity'nin "yok edilmiş nesne null'a eşittir" davranışını modellemez).

#### `static class Debug`
`LogError`, `LogWarning`, `LogException`: hiçbir şey yapmaz (no-op).

#### `class Component : Object`
`transform`, `gameObject` (null), `GetComponent<T>`, `GetComponentInParent<T>` (iki overload), `TryGetComponent<T>(out T)` (false döndürür).

#### `class Behaviour : Component`
`enabled` özelliği.

#### `class PhysicsMaterial : Object`
`dynamicFriction`, `bounciness`.

#### Collider'lar
`Collider : Component` (`enabled`, `isTrigger`, `attachedRigidbody`, `sharedMaterial`), `BoxCollider` (`center`, `size`), `SphereCollider` (`center`, `radius`), `CapsuleCollider` (`center`, `radius`, `height`, `direction`), `CharacterController : Collider` (`center`, `radius`, `height`), `WheelCollider` (boş), `Mesh : Object` (`vertices`, `triangles`), `MeshCollider` (`sharedMesh`, `convex`), `TerrainData : Object` (`heightmapResolution`, `size`, `GetHeights(x, y, width, height)`), `TerrainCollider` (`terrainData`). Bunlar world dışa aktarıcısının ve sync örneğinin okuduğu üyelerdir.

#### `class Rigidbody : Component`
`isKinematic`, `mass`, `velocity`, `position`, `rotation`.

#### `class MonoBehaviour : Behaviour`
Betikler için boş temel sınıf.

#### `class GameObject : Object`
Constructor `GameObject(string name, params Type[] components)`, `transform`, `tag`, `scene`, `GetComponent<T>`, `GetComponentsInChildren<T>(bool)`, `AddComponent<T>()`, static `CreatePrimitive(PrimitiveType)`. Enum `PrimitiveType { Sphere, Cube, Plane }`.

#### `class Transform : Component`
`position`, `rotation`, `localScale`, `lossyScale`, `LookAt`, `SetPositionAndRotation`, `TransformPoint` ve `TransformVector` (ikisi de girdiyi döndürür).

#### Rendering (görüntüleme)
`Renderer` (`material`, `sharedMaterial`), `Shader.Find`, `Material` (iki constructor, `color`), `enum LightType { Directional }`, `Light : Behaviour` (`type`), `static RenderSettings.sun` ve `UnityEngine.Rendering` içinde: `RenderPipelineAsset` (`defaultMaterial` virtual) ve static `GraphicsSettings.currentRenderPipeline`.

#### Matematik struct'ları
`Vector2` (`x`, `y`, constructor, `zero`), `Vector3` (alanlar, constructor, `one`, `zero`, `normalized`, indexer, `Scale`, operatörler `+ - * /` `== !=`, `Equals`, `GetHashCode`), `Quaternion` (alanlar, constructor, `identity`, `Euler`, iki kuaterniyon için ve kuaterniyon çarpı vektör için `*`, `Inverse`), `Color` (constructor, `yellow`, `HSVToRGB`), `Rect` (constructor), static `Mathf` (`Rad2Deg = 57.29578f`, `Clamp`, `Max`, `Abs`). Operatörler sol operandı döndürür: gerçek matematik yoktur.

#### `class Camera : Behaviour`
Static `main` (null).

#### Girdi, rastgele, zaman, GUI
Static `Input.GetAxisRaw`, `Random.Range` (min döndürür), `Time.deltaTime` ve `unscaledTime` (0), `GUI.Label(Rect, string)`; dosyanın ilerisinde `GUIContent(string, string)` ve `GUILayout.Button(string)` (false).

#### `enum SystemLanguage`
Unity'nin dil adlarının tam listesi, `Afrikaans`'tan `Unknown`'a kadar; böylece dil kodu derlenir.

#### `static class Application`
`persistentDataPath` ve `dataPath` (boş metin), `runInBackground` (get/set), `systemLanguage` (English), `unityVersion` (boş).

#### `namespace UnityEngine.InputSystem`
`KeyControl` (`isPressed`), `Keyboard` (static `current`, sekiz tuş alanı: W, A, S, D ve dört ok).

#### `namespace UnityEditor`
`PlayerSettings.Android.forceInternetPermission`; `SerializedProperty.stringValue`; `SerializedObject` (constructor, `FindProperty`, `ApplyModifiedProperties`); `MenuItem` özniteliği; `enum MessageType { None, Info }`; `EditorWindow : ScriptableObject` (`GetWindow<T>(bool, string)`, `Show`, `Repaint`); `EditorPrefs.GetString/SetString/DeleteKey`; `SessionState.GetString/SetString`; `EditorGUILayout` (`HelpBox`, `TextField`, `PasswordField`); `EditorGUI.DisabledScope` (bir `IDisposable`).

#### `namespace UnityEditor.Build` ve `UnityEditor.Build.Reporting`
`BuildReport`, `IOrderedCallback` (`callbackOrder`), `IPreprocessBuildWithReport` (`OnPreprocessBuild(BuildReport)`). Android internet iznini ekleyen derleme adımında kullanılır (belirsiz: bunu kullanan tam sınıf bu parçada gösterilmiyor).

#### `namespace UnityEngine.SceneManagement`
`Scene` struct'ı (`name`, `isLoaded`, `GetRootGameObjects`), static `SceneManager` (`sceneCount`, `GetActiveScene`, `GetSceneAt`).

#### `ScriptableObject` ve `UnityEditor.SceneManagement.EditorSceneManager`
`ScriptableObject : Object` (boş); `EditorSceneManager.MarkSceneDirty(Scene)` true döndürür.

### `Tests~/Sample.Check/obj/Debug/netstandard2.1/.NETStandard,Version=v2.1.AssemblyAttributes.cs` — üretilmiş

Hedef framework özniteliği `.NETStandard,Version=v2.1`. Düzenlemeyin.

### `Tests~/Sample.Check/obj/Debug/netstandard2.1/Sample.Check.AssemblyInfo.cs` — üretilmiş

`Sample.Check` için assembly bilgisi, `Debug`, `1.0.0.0`, `1.0.0+<hash>`. Düzenlemeyin.

### `WebGL~/bridge.mjs` — C# ile Web SDK arasındaki saf mantık

Burada işaretçi (pointer) ve Unity yoktur, bu yüzden node ile test edilebilir. Tek bir fonksiyon dışa aktarır: `createBridge(web, options)`. `web`, `@ansekai/web` modülüdür (testler ve bundle farklı olabilsin diye dışarıdan verilir); `options` `version`, `storage`, `fetch` tutabilir. `command`, `put`, `size`, `take` içeren bir nesne döndürür.

Modül düzeyindeki sabitler:
- `kSession = { signedIn: 1, signedOut: 2, ended: 3, upgraded: 4 }` — bir `session` olayındaki neden numaraları.
- `kChunk = 1024 * 1024` — Web SDK kendi başına ilerleme bildirmediği için bir indirme 1 MB'lık parçalar halinde ilerler; her parça bir ilerleme adımıdır.
- `kRoomEvent = { joined: 1, message: 2, state: 3, closed: 4, kicked: 5, lost: 6, failed: 7, syncSpawned: 8, syncDespawned: 9, syncCorrected: 10, syncAuthority: 11 }` — bir `room` olayının tür numaraları. C# tarafı aynı numaraları kullanmalıdır.

#### `function triple(value)`
Vector3 benzeri bir `{x,y,z}` değerini `[x,y,z]` yapar; değer yoksa `[0,0,0]`. Yerel (native) SDK vektörleri üç sayı olarak verir, C# çekirdeği de onları aynı şekilde okur.

#### `function synced(object)`
Eşzamanlanan (synced) bir nesne mesajını kopyalar ve `position`'ı bir triple ile, `velocity`'yi ise yalnızca varsa bir triple ile değiştirir. Sync olayları ve `sync_sample` için kullanılır.

#### `createBridge(web, options = {})`
İçeride `web`'den `Ansekai`, `AnsekaiError`, `Vector3`'ü alır. Durum (hepsi köprüye özel):
- `events` — sonraki poll'u bekleyenlerin dizisi.
- `pending` — `Map` token -> bitmemiş bir çağrının `AbortController`'ı.
- `bytes` — `Map` token -> baytlar (başlamadan önce bir yükleme, bittikten sonra bir indirme).
- `moving` — `Map` token -> süren aktarımlar için `{done, total}`.
- `rooms` — `Map` handle -> `{room, stops}`.
- `subscriptions` — `Map` id -> bir gerçek zamanlı aboneliği durduran fonksiyon.
- `client`, `counter` (abonelik id'leri ve oda tutamaçları için ortak sayaç), `known` (en son söylenen oyuncu), `leaving` (oyunun yoldaki çıkışları), `keeping` (yoldaki yükseltmeler ve mail kodları), `ended` (sunucunun bitirdiği oturumun olayı, onu duyan çağrı nedenini söyleyene kadar), `unwatch` (oturumu dinlemeyi durdurur).

İç fonksiyonlar:

##### `toWire(value)`
Dizileri ve nesneleri dolaşır. Bir `{"$v": [x,y,z]}` nesnesi (sunucunun JSON'unun bir vektörü yazma biçimi) `Vector3` olur, çünkü Web SDK'nın ikili biçiminde bunun için bir sınıf vardır. Diğer değerleri olduğu gibi döndürür.

##### `fromWire(value)`
Tersi: bir `Vector3` `{ $v: [x,y,z] }` olur; diziler ve nesneler dolaşılır. C#'a geri giden her şey için kullanılır.

##### `failure(error)`
Hatayı bir sonucun parçası yapar. Bir `AnsekaiError` `{error: code, status, retryAfter}` verir; başka her şey `{error: "network_error", status: 0, retryAfter: 0}` verir.

##### `settle(token, controller, outcome)`
Bir çağrıyı bitirir. `pending`, token için başka bir controller tutuyorsa ya da hiç tutmuyorsa hiçbir şey yapmaz: çağrı çoktan bitmiştir ya da kapanmış bir client'a aittir. Böylece bir çağrı asla iki kez bildirilmez ve geç gelen bir cevap başka bir çağrıya ulaşmaz. Aksi halde token'ı `pending` ve `moving`'den çıkarır ve `{t:"result", token, status:200, retryAfter:0, error:null, body:"null", protocol:"", ...outcome}` ekler.

##### `run(token, work)`
Asenkron bir çağrı başlatır. Bir `AbortController` yapar, `pending`'e koyar, `work(signal, running)` çağırır; `running()` çağrının hâlâ sayılıp sayılmadığını söyler, böylece durdurulan bir indirme bayt tutmaz. Başarıda `body`'yi JSON olarak yerleştirir (undefined için `null`). Hatada: `not_signed_in` ya da `token_expired`, `ended` içindeki olaya yazılır, sonra `failure(error)` ile biter.

##### `stop(token, controller)`
Bir çağrıyı durdurur ve `aborted` ile bitirir, `cancel` ve `cancel_match` için.

##### `player_of(player)`
`{id, email, verified}` ya da `null`; sunucu söylemiyorsa `verified` false olur.

##### `keep(work)`
`auth.upgrade` ya da `auth.confirm` çağrısını çalıştırır ve `{player}` verir. Çağrı sürerken `keeping` onu sayar: böyle bir çağrı hesabı değiştirir, oyuncu ve oturum aynı kalır.

##### `watch_session()`
`client.auth.onChange`'i kaydeder. Web SDK kimin girdiğini söyler, neden değiştiğini değil; köprü nedeni önceki oyuncu `known`'dan çıkarır: `before` undefined ise bu ilk çağrıdır (kayıtlı oturum), yok sayılır; biri = aynı oyuncuysa ve bir yükseltme ya da mail kodu yoldaysa (`keeping`) `upgraded`, değilse `signedIn`, zaten oturum açmış bir oyuncunun üstüne de; biri varken kimse = oyunun bir çıkışı yoldaysa (`leaving`) `signedOut`, değilse `ended`. `{t:"session", reason, player, error}` ekler. `ended`'in hatası, bitişi duyan çağrı hangisi olduğunu söyleyene kadar `not_signed_in`'dir, bu bir sonraki poll'dan önce olur.

#### `commands` tablosu
Her komut tek bir nesne alır. `command(name, args)` ile çağrılır.

##### `start({url, gameKey, timeoutMs, memoryOnly})`
`Ansekai` istemcisini oluşturur. `fetch`'i sarar; böylece her istek `X-Ansekai-SDK: unity-webgl/<version>` başlığını taşır (`options.version` yoksa sürüm `dev`). Bu, oyun sahibinin WebGL derlemelerini Web SDK'dan ve diğer Unity platformlarından ayrı olarak kapatabilmesini sağlar. Verilmişse `options.storage` ve `options.fetch`'i geçirir; `memoryOnly` ile client onun yerine `memoryStorage()` alır ve önceki bir çalıştırmanın sayfada bıraktığı oturum silinir. `known = undefined` yapar, `watch_session`'ı başlatır. `{version}` döndürür. `client` kullanan diğer her komuttan önce çağrılmalıdır; başka bir komut önce çağrılırsa bir JS TypeError fırlatır (host bunu bir `error` satırına çevirir). `start`'ı iki kez çağırmak, birincisini kapatmadan ikinci bir istemci oluşturur (belirsiz: bu fonksiyonda hiçbir temizlik yapılmıyor).

##### `call({token, method, params})`
Herhangi bir metodu adıyla `run` üzerinden çalıştırır. Özel durumlar: `auth.register`, `auth.login`, `auth.guest`, `auth.google` (`idToken` ile), `auth.upgrade` (`idToken` verilmişse Google, yoksa e-posta ve parola), `auth.confirm` (oturuma yeni oyuncusunu verir; onu bilmeyen bir Web SDK `unknown_method` ile biter, mail ile gelen diğer kodlar da öyle), `auth.logout`, `auth.me`; oda rotaları `rooms.create` (template, isteğe bağlı region ve data), `rooms.list` (isteğe bağlı template ve region), `rooms.current`, `rooms.regions`. Diğer hepsi `client.auth.call(method, toWire(input), false)` çağrısına gider; `false`, bir oyuncuya ihtiyaç olup olmadığına sunucunun karar vermesi demektir (yerel SDK gibi).

##### `cancel({token})`
O token'ın controller'ını abort eder ve hemen `status 0`, error `aborted` ile settle eder. Beklemeler ve aktarımlar gerçekten durur. Bilinmeyen ya da bitmiş token: hiçbir şey olmaz.

##### `protocol({module})`
`{value: client.protocolOf(module)}` döndürür: bir modülün protokol sürüm metni (test bunun bir string olduğunu denetler).

##### `player()`
Geçerli oyuncunun `{player}` değerini döndürür.

##### `subscribe({token, path})`
Gerçek zamanlı bir yola abone olur. Her değişiklik `{t:"change", token, subscription, path, value (JSON text), deleted, revision}` iter. `{id}` döndürür.

##### `unsubscribe({id})`
Durdurma fonksiyonunu çağırır ve kaldırır.

##### `content({token, language})`
İçerik paketini (metinler ve uzak yapılandırma, cihaza kaydedilir) yükler. `client.content.load` falsy döndürürse `no_content` (404) ile başarısız olur. Sonuç: `{version, language, texts, config}`.

##### `match({token, template, region})`
Eşleştirme (matchmaking): abort sinyaliyle `client.rooms.match(...)` çalıştırır ve controller'ı `matching = true` olarak işaretler; böylece `cancel_match` onu bulur.

##### `cancel_match()`
`matching` işaretli her bekleyen çağrıyı abort eder ve `aborted` ile settle eder, sonra sunucuya `client.rooms.cancel()` sorar (hatalar yok sayılır).

##### `assigned({token, on})`
"Bana bir oda atandı" dinleyicisini (`client.rooms.onAssigned`) açar ya da kapatır; dinleyici `{t:"assigned", token, room}` iter. Önce eski dinleyiciyi durdurur; o `commands.assigned.stop` olarak saklanır.

##### `join({token, roomId, binary})`
Bir odaya katılır. Hemen `{handle}` döndürür. Katılım bitince `message`, `state`, `closed`, `kicked`, `lost`, `syncSpawned`, `syncDespawned`, `syncCorrected`, `syncAuthority` olaylarını dinler ve `kRoomEvent` numaralarını kullanarak `{t:"room", token, handle, type, data, error}` biçiminde `room` olayları iter; sonra `{info, players}` ile `joined` iter. Başarısız bir katılım hata koduyla `failed` iter. Biçim `binary` ya da `json`'dur.
Katılırken oyunun bıraktığı bir oda gelir gelmez terk edilir ve ondan hiçbir şey söylenmez.

##### `room_send({token, handle, message})`
`run` ile bir mesaj gönderir. Oda henüz katılınmamışsa `aborted` ile başarısız olur.

##### `room_input({handle, message})`
Eşzamanlı olarak (ateşle ve unut) bir girdi gönderir; `{ok}` döndürür; böyle bir oda yoksa `ok:false`.

##### `sync_spawn({token, handle, options})`
Eşzamanlanan (fizikli) bir nesne doğurur (spawn). Sayı dizileri `Vector3` olur: şekil `size` (varsayılan `[1,1,1]`), şekil `center`, `position`. Oda yoksa `room_not_found` ile başarısız olur. `{object}` döndürür.

##### `sync_despawn({token, handle, object})`
Eşzamanlanan bir nesneyi kaldırır; oda yoksa `room_not_found`.

##### `sync_move({handle, object, position, rotation, velocity})`
Bir hareket gönderir; `room.syncMove`'dan `{ok}` döndürür (oda yoksa false).

##### `sync_sample({handle, object, time})`
Nesnenin o sunucu zamanında nerede olduğunu okur: `{pose}` ya da `{pose: null}`.

##### `room_leave({handle})`
Oda kaydını kaldırır, her durdurma fonksiyonunu çalıştırır, hataları yok sayarak `room.leave()` çağırır.

##### `room_protocol`, `room_time`, `room_ping`, `room_render_time`, `room_state`
`{value}` döndüren küçük okuyucular: odanın protokolü (ya da null), `serverTime()` (yoksa 0), `ping` (yoksa `-1`), `renderTime(delay)` (`delay` > 0 ise `delay`, değilse `0.1`; yoksa 0) ve odanın state map'inden yapılmış bir nesne olarak `{state}`.

##### `upload({token, options})`
O token için `put` ile kaydedilmiş baytları alır (yoksa boş), siler, `moving {done:0,total}` kaydeder. `options.id` ayarlıysa o dosyanın yerine yazar; değilse ad, içerik türü (content type), erişim, klasör ile yeni bir dosya yükler. Tek istektir: ilerleme boyutu gösterir ve yalnızca sonda ilerler. Sonuç `{file}`.

##### `download({token, id, offset, length})`
Dosya bilgisini alır (yoksa `file_not_found` 404), aralığı hesaplar (dosya boyutuna kırpılır, `length > 0` onu sınırlar), sonra `kChunk` parçalarıyla okur ve her turda `signal.aborted`'ı denetler. Boş bir parça `storage_failed` ile başarısız olur. Baytlar `take` için `bytes` içinde saklanır; sonuç gövdesi `null`'dır. İlerleme `moving` içindedir.
Durdurulan bir indirmenin baytları atılır.

##### `progress({token})`
`{running, done, total}` döndürür. `running` yalnızca çağrı bekleyen (pending) durumdayken true'dur.

##### `unsupported({token})`
Her zaman `unsupported_on_webgl` ile başarısız olur (disk gerektiren özellikler için).

##### `close()`
Bütün odalardan ayrılır, yoldaki her çağrıyı durdurur, abonelikleri durdurur, `assigned`'ı kapatır, oturumu izlemeyi bırakır, client'ı kapatır ve `null` yapar. Sonra `events`, `pending`, `bytes` ve `moving`'i boşaltır: köprü sayfanın her client'ına hizmet eder ve biri için sorulan diğerine bir şey söylemez.

##### `poll()`
Tüm olayları alır (`splice`) ve `{events}` döndürür; boşsa `null` döndürür.

#### Dönen nesne
- `command(name, args = {})` — işleyiciyi (handler) arar; bilinmeyen ad `Error("unknown command <name>")` fırlatır; işleyicinin sonucunu ya da `null` döndürür.
- `put(token, data)` — yükleme baytlarını saklar.
- `size(token)` — bayt sayısı ya da `-1`.
- `take(token)` — baytları döndürür ve siler, ya da `null`.

### `WebGL~/entry.mjs` — jslib'in paketlediği şey

`@ansekai/web` ve `createBridge`'i içe aktarır. `createBridge(web, { version: __WEB_VERSION__, ...options })` döndüren `make(options)` fonksiyonunu dışa aktarır. `__WEB_VERSION__`, esbuild'in derleme zamanında değiştirdiği bir sabittir (`build.mjs` ile, bu parçanın bir parçası değil); yani Web SDK sürümünü adlandırır (bağımlılık `package.json` içinde `@ansekai/web` 1.3.2'dir). jslib, tek bir istemci için `make()` çağırır.

### `WebGL~/test/host.mjs` — stdin/stdout süreci olarak köprü

Yukarıdaki `HostBridge` tarafından kullanılır. Gerçek `@ansekai/web` ve `createBridge`'i içe aktarır.

#### `fileStorage(path)`
Bir JSON map'ini bir dosyada tutan (her çağrıda okunur) `{get, set, remove}` storage nesnesi döndürür. `get`, yoksa `null` döndürür. Env `ANSEKAI_STORAGE_FILE` ayarlıyken kullanılır.

#### Ana döngü
Köprüyü `version: "test"` ile oluşturur. stdin'den satır okur. Her satır `op` içeren bir JSON'dur: `command` (cevap `{result}`), `put` (base64 çözülür; cevap `{result:null}`), `take_size` (`{result}`), `take` (`{b64}` ya da `{b64:null}`), başka her şey `{error:"unknown op"}` verir. Fırlatılan her hata `{error: String(error)}` olur. Her cevap stdout'ta bir JSON satırıdır. stdin kapanınca biter. stdout'a hata ayıklama metni yazmayın.

### `WebGL~/test/jslib.test.mjs` — üretilmiş jslib'i sahte bir Emscripten içinde denetler

`WebGL~` içinde `npm test` ile çalıştırılır (`node --test test/*.test.mjs`). `Runtime/Plugins/WebGL/ansekai.jslib` dosyasını (`build.mjs` üretir) okur ve `node:vm` içinde çalıştırır.

#### `load()`
Sahteyi kurar: 1 MB'lık bir `HEAPU8`, `_malloc` (hiç serbest bırakmayan bir bump allocator), `_free` (işaretçileri `freed` içine kaydeder), `lengthBytesUTF8`, `stringToUTF8`, `UTF8ToString`, `mergeInto` (kütüphaneyi yakalar), `autoAddDeps`, `LibraryManager`, ayrıca Web SDK'nın ihtiyaç duyduğu tarayıcı global'leri. jslib'i çalıştırır ve `$AnsekaiBundle` ile `$AnsekaiHost`'u global olarak açığa çıkarır (Emscripten `$` adları için bunu yapar). `load({full})`, `full()` true iken `_malloc`'a 0 verdirir, yeri kalmamış bir heap gibi. `{library, heap, freed, text, read}` döndürür; `text` bir string'i heap'e yazar ve işaretçisini döndürür.

#### Test "the file is the one build.mjs makes, with the Web SDK inside"
jslib `ansekai_web_command` ve `ansekai_web_take_size`'ı içerir, `//__BUNDLE__` yer tutucusu gitmiştir ve dosya 20000 karakterden uzundur.

#### Test "a command goes in as JSON and comes back as JSON in the heap"
`start`, `1.2.3` gibi bir sürüm metni döndürür; hiçbir şey yokken `poll` `0` işaretçisini döndürür; `http://127.0.0.1:1` adresine `data.get` için bir `call`, `token` değeri 7 ve `error` değeri `network_error` olan bir `result` olayıyla kendiliğinden biter.

#### Test "an error of a command shows in the console and never reaches C#, a full heap gives no answer and stays as it is"
Bilinmeyen bir komut ve bozuk JSON 0 döndürür ve `console.error`'a yazar; dolu bir heap ile `protocol` 0 döndürür ve heap'in hiçbir baytı değişmez.

#### Test "text with letters outside ASCII crosses the heap whole"
`çğış` oyun anahtarı geçer ve `protocol` hâlâ bir string döndürür.

#### Test "bytes cross by token"
300 bayt işaretçiyle `put` edilir, heap silinir, `take_size` hâlâ 300 der (köprü onları kopyalamıştır), bilinmeyen bir token `-1` der, `take` onları başka bir işaretçiye yazar, ondan sonra `take_size` `-1` olur ve `ansekai_web_free(1234)` `_free(1234)` çağırır.

Burada test edilen jslib dışa aktarımları: `ansekai_web_command`, `ansekai_web_put`, `ansekai_web_take_size`, `ansekai_web_take`, `ansekai_web_free`.

### `WebGL~/test/bridge.test.mjs` — geç gelen cevaplar

Bunu da `npm test` çalıştırır. `page()`, cevaplarını testin teker teker bıraktığı (`next(path)`) bir fetch ile gerçek Web SDK üzerinde bir köprü yapar, `guest` birini içeri alır.

- Kapanan bir client'ın cevabı, ikisi de aynı token'ı kullansa bile ondan sonrakine ulaşmaz ve baytları gider.
- Durdurulan bir indirme bayt ve ilerleme bırakmaz.
- Sunucunun bitirdiği oturum hatasıyla `ended`, oyunun çıkış yaptığı `signedOut` olarak gelir.
- Oturum açmış bir oyuncunun üstüne giriş, aynı oyuncu için de `signedIn` olarak gelir; yalnızca yükseltme `upgraded` olur.
- Doğru olan bir mail kodu, doğrulanan ve değişen e-posta için yeni oyuncuyla `upgraded` olarak gelir. Bunları bilmeyen bir Web SDK ile atlanır.
- Mail ile gelen kodlardan önceki bir Web SDK başlar ve böyle bir çağrıyı `unknown_method` ile bitirir.
- Katılırken oyunun bıraktığı bir oda terk edilir.

## Ayarlar, sabitler ve sınırlar

| Ad | Değer | Anlamı |
|---|---|---|
| `ANSEKAI_NODE` | env, yol | `HostBridge` için node ikilisi (ayarlıysa ve dosya yoksa testler atlanır) |
| `ANSEKAI_STORAGE_FILE` | env, yol | `host.mjs`'in oturumu bir dosyada tutmasını sağlar |
| `ANSEKAI_URL`, `ANSEKAI_GAME_ID`, `ANSEKAI_DEPLOY_KEY` | env | Canlı world yükleme testi; boşsa atlanır |
| Çıkışta host bekleme süresi | 3000 ms | `Dispose` bekler, sonra node'u öldürür |
| `AWLD` / sürüm `1` | dosya başlığı | Bir world dosyasının sihirli sayısı ve sürümü |
| Dışbükey (convex) nokta sınırı | 256 | `convex` bunun üstünde fırlatır |
| `kSession` | 1 ile 4 | signedIn, signedOut, ended, upgraded |
| `kRoomEvent` | 1 ile 11 | joined ... syncAuthority |
| `kChunk` | 1048576 bayt | İndirme parça boyutu ve ilerleme adımı |
| Başlık `X-Ansekai-SDK` | `unity-webgl/<version>` | Her HTTP çağrısında SDK'yı adlandırır |
| Oda render gecikmesi varsayılanı | 0.1 | `delay` 0'dan büyük değilse kullanılır |
| `Mathf.Rad2Deg` | 57.29578f | Stub sabiti |
| Web SDK sürümü | 1.3.2 (`package.json`) | jslib içine paketlenir |
| jslib boyut denetimi | 20000 karakterden fazla | Sağlık denetimi (sanity check) |
| Sahte heap | 1 MB (`1 << 20`) | `jslib.test.mjs` içindeki heap |

## Dikkat edilecek tuzaklar

- `HostBridge.send`'in zaman aşımı yoktur ve bir kilitle sıraya sokulur. Hiç cevap vermeyen bir köprü testi takar.
- `host.mjs` protokol için stdout kullanır. Orada asla `console.log` kullanmayın.
- `ANSEKAI_NODE` ayarlıyken `HostBridge.node()` asla PATH'e geri dönmez.
- Aynı token için `put`, `upload` komutundan önce gelmelidir; `download` baytları, sonuç geldikten sonra `take` ile alınmalıdır ve `take` onları siler.
- Token'ları C# seçer. Çalışan bir çağrının token'ını yeniden kullanmak, onların `pending`/`bytes` kayıtlarını birbirine karıştırır.
- `cancel` hemen `aborted` ile bitirir; geç gelen gerçek sonuç, `settle` `pending` içindeki controller'ı karşılaştırdığı için atılır.
- Katılımı henüz bitmemiş bir odada `room_send` `aborted` ile başarısız olur; `sync_*` `room_not_found` ile başarısız olur.
- `kRoomEvent`, `kSession` numaraları C# tarafıyla eşleşmelidir (C# dosyaları başka bir parçadadır).
- `__WEB_VERSION__` yalnızca bundle içinde vardır; `entry.mjs`'i doğrudan node'da çalıştırmak başarısız olur.
- `jslib.test.mjs` derlenmiş bir `ansekai.jslib` ister; önce derlemeyi çalıştırın.
- Stub `==` operatörleri sabit değerler döndürür; mantığı test etmek için onlara güvenmeyin.
- World yükleme testi gerçek bir sunucuya gerçek bir yeni sürüm yazar.
- `obj/` dosyaları üretilmiştir; düzenlemeler kaybolur.
- Windows: `node()` `node.exe` değil, `node` arar.

## Nasıl değiştirilir

1. **Yeni bir köprü komutu eklemek** (örneğin `room_kick`): `WebGL~/bridge.mjs` içindeki `commands` tablosuna bir fonksiyon ekleyin; asenkronsa `run(token, ...)` kullanın, anlıksa bir nesne döndürün. Runtime çekirdeğine (`Runtime/Core`, başka parça) C# çağırıcısını ve `Tests~/Core.Tests/WebGLTests.cs` içine `HostBridge.command` kullanan bir test ekleyin. `host.mjs` değişiklik istemez. `WebGL~` içinde `npm run build` ile jslib'i yeniden derleyin.
2. **Yeni bir oda olay türü eklemek:** `kRoomEvent`'e bir numara ekleyin, `join` içine bir `room.on(...)` satırı ekleyin ve C# okuyucusuna aynı numarayı ekleyin.
3. **`call`'a yeni bir metot eklemek:** `call`'ın `switch`'ine bir `case` ekleyin; aksi halde varsayılan olarak `client.auth.call`'a gider.
4. **Örneğin yeni bir Unity API'siyle derlenmesini sağlamak:** üyeyi `Tests~/Sample.Check/UnityStubs.cs` içine doğru namespace'te ekleyin ve `dotnet build Tests~/Sample.Check` çalıştırın.
5. **Bir world testi eklemek:** `WorldTests.cs` içine bir `[Fact]` ekleyin, `read(world.to_bytes(source))` kullanın; z'nin işaret değiştirdiğini ve sarım yönünün (winding) değiştiğini unutmayın.
