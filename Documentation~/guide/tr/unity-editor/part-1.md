# unity-editor — bölüm 1: Editor betikleri (Android izni, sahne dışa aktarma, dünya dosyası, yükleme) ve paketleme araçları

## Bu bölüm nedir

Bu bölüm, Unity paketinde (repo Ansekai-Unity, klasör `SDKs/unity`) bir oyunun içinde çalışmayan her şeydir. İki gruptan oluşur.

İlk grup `Editor` klasörüdür. `Editor` içindeki kod yalnızca Unity Editor'ün içinde çalışır (oyunu yaparken kullanılan program). Oyuncunun oyunuyla birlikte dağıtılmaz. Üç işi vardır: (1) Android derlemelerinin Internet iznini istemesini sağlamak, (2) açık sahnelerin sabit collider'larını okuyup Ansekai'ye bir "dünya" (world) olarak gönderen **Ansekai > Export Scene...** menüsünü eklemek ve (3) bunun için iki yardımcı sınıf: `WorldFile` (ikili dosyayı yazar) ve `WorldUpload` (dosyayı HTTP ile gönderir).

Önce bazı terimler. **Ansekai** oyun backend'idir (sunucu tarafı: hesaplar, odalar, eklentiler, depolama, fizik). **World** (dünya), bir seviyenin kaydedilmiş sabit çarpışma şeklidir (kutular, küreler, mesh'ler, arazi); sunucu bunu fizik ve hile önleme (anti-cheat) için kullanır ve panelde (yönetici web sayfası) **Worlds** sekmesinde görünür. **Collider**, Unity'nin görünmez fizik şeklidir. **Room** (oda), sunucuda çalışan tek bir maçtır. **Main**, hesapları ve API'yi elinde tutan merkezi Ansekai sunucusudur; bir oyunun **home**'u (ana sunucusu), o oyunun yaşadığı sunucudur (node); yükleme önce main'e gidip bir bilet (ticket) alır, sonra home'a gider. **Deploy key** (yayın anahtarı), bir oyunun yazma izni olan gizli anahtarıdır (panelde Settings > Deploy keys bölümünde üretilir). **AnsekaiSync**, bir GameObject'in konumunu ağ üzerinden eşleyen bileşendir; **authority** (yetki) alanı onu kimin hareket ettirdiğini söyler (oyuncu veya sunucu). **AnsekaiIgnore** bir işaret bileşenidir: bir nesneye konunca o nesne dışa aktarmanın dışında kalır. **Native libraries** (yerel kütüphaneler), Unity paketinin çalışma anında yüklediği derlenmiş C++ SDK çekirdeğidir (Ansekai-Native reposundan).

İkinci grup `tools~` klasörüdür: paketi yayınlayan kişilerin (oyun geliştiricilerin değil) kullandığı dört Python betiği. Unity adı `~` ile biten klasörleri atlar, bu yüzden bu betikler asla varlık (asset) olarak içe aktarılmaz. Betikler native kütüphaneleri pakete koyar (`assemble.py`), onların geldiği Ansekai-Native sürümünü yazar (`pin-native.py`), Unity'nin ihtiyaç duyduğu `.meta` dosyalarını yazar (`make-meta.py`) ve Unity Asset Store için klasörü hazırlar (`make-asset-store.py`).

## Baştan sona nasıl çalışır

Bir sahnenin dışa aktarılması:

```
You: Ansekai > Export Scene...            (SceneExport.open)
  -> window opens, fields load from EditorPrefs, the deploy key from SessionState (OnEnable)
  -> you press Export                       (OnGUI -> export)
       -> gather()  walks every loaded scene, every Collider
            -> unique_key()  gives each server-moved object a key
            -> add()  picks box/sphere/capsule/mesh/terrain
                 -> WorldFile.box/sphere/capsule/convex/mesh/heightfield
                      -> WorldFile.add  (axis flip z, JSON entry)
       -> world.to_bytes(source)   builds the "AWLD" file
       -> WorldUpload.send(...)
            1) POST {url}/api/worlds/ticket       (Bearer deploy key, body {"gameId"})
            2) POST {home}/api/worlds/upload?name=..&engine=unity
                   header X-Ansekai-Ticket, body = the file bytes
       -> status text in the window: "name vN: X bodies, Y that move, Z triangles"
```

Paketin yayınlanması (yayınlayan kişiler):

```
CI builds libraries in Ansekai-Native
  -> assemble.py <folder>   copies them to Runtime/Plugins/..., then runs make-meta.py
  -> make-meta.py           writes missing .meta files (md5 guids)
  -> commit/tag upm/vX.Y.Z
  -> make-asset-store.py <tag> <out>   lays the package under Assets/Ansekai, adds Samples and the PDF manual
```

## Dosyalar

### `Editor/AndroidInternet.cs` — Android derlemelerinde Internet iznini zorlar

Dosyanın tamamı `#if UNITY_ANDROID` içindedir, yani yalnızca Editor'ün etkin platformu Android iken vardır. Unity, Android `INTERNET` iznini kendiliğinden yalnızca bir betik Unity'nin kendi ağ katmanını kullandığında ekler. Bu SDK native kütüphanesinden bağlandığı için Unity bunu bilmez ve her çağrı `network_error` ile biter. Bu sınıf, her derlemeden önce bunu düzeltir. Namespace: `ansekai.editor`.

#### `AndroidInternet` (sealed class, `IPreprocessBuildWithReport` uygular)
Unity, bu arayüzü uygulayan her sınıfı bulur ve bir derleme başlamadan önce çağırır. Kodda kimse bunu çağırmaz (grep: çağıran yok, Unity yapıyor). Alanı yoktur.

#### `callbackOrder` (property, `0` döndürür)
Unity ön işleme adımlarını bu sayıya göre, en küçük önce olacak şekilde çalıştırır. `0` varsayılandır ve kodda belirtilmiş bir sıralama ihtiyacı yoktur.

#### `OnPreprocessBuild(BuildReport report)`
`PlayerSettings.Android.forceInternetPermission = true` yapar. Yan etki: yalnızca o derlemeyi değil, bir proje ayarını (projenin player ayarlarında saklanır) değiştirir ve bunu bu paketin bulunduğu her oyunun her Android derlemesinde yapar. `report` argümanı kullanılmaz. Burada kodun ele aldığı, başarısız olabilecek bir şey yoktur.

### `Editor/World/SceneExport.cs` — "Export to Ansekai" penceresi

Bir `EditorWindow` (Editor içinde bir pencere). Yorumu kuralları söyler: açık sahnelerin sabit çarpışması, oyunun Worlds bölümüne kilitli bir dünya olarak gider; aynı dünya adıyla yapılan yeni bir dışa aktarma onun sonraki sürümüdür. Trigger olmayan ve Rigidbody'si olmayan, etkin her collider sabit gövde (still body) olarak girer; `AnsekaiIgnore` altındaki dışarıda kalır; yetkisi Server olan `AnsekaiSync`'li bir nesne, anahtarıyla birlikte "hareket eden nesne" olarak girer; yetkisi oyuncu olan dışarıda kalır. Namespace `ansekai.editor`. Paketin runtime kısmından `JsonValue`, `AnsekaiSync`, `AnsekaiIgnore`, `to_vec3`, `to_quat` kullanır.

#### `kPrefix` (const string, `"ansekai.export."`)
Her EditorPrefs ve SessionState anahtarının başlangıcı. Deploy key bir sırdır: editör kapanana kadar onun belleğinde (`SessionState`) kalır, asla projede ya da tercihlerde durmaz.

#### `kMaxHeightfield` (const int, `2049`)
Sunucunun kabul ettiği en büyük arazi ızgara kenarı (kenar başına örnek sayısı). `add_terrain`, daha ince araziler sığana kadar yarıya indirir.

#### `url_`, `game_id_`, `deploy_key_`, `name_`, `status_`, `sending_` alanları
Metin kutuları, düğmenin altında gösterilen mesaj (boş string ile başlar) ve bir yükleme sürerken true olan bayrak (düğmeyi devre dışı bırakır).

#### `open()` (static, menü öğesi `Ansekai/Export Scene...`)
Pencereyi "Export to Ansekai" başlığıyla, yüzen bir yardımcı pencere olarak açar (veya öne getirir) (`GetWindow<SceneExport>(true, ...)`). Menüye tıklayınca Unity çağırır.

#### `key(string name)` (static, string döndürür)
Bir EditorPrefs anahtarı üretir: `kPrefix` + `Application.dataPath` değerinin onaltılık (hex) karması + `"."` + name. Neden: aynı makinedeki iki farklı proje ayarlarını ayrı tutsun diye. Sınır durumu: bir string'in `GetHashCode` değeri bazı .NET çalışma zamanlarında çalıştırmadan çalıştırmaya değişebilir (belirsiz: Unity'nin Mono'sunun kararlı bir değer verip vermediği denetlenmedi; vermiyorsa kaydedilen değerler bir daha bulunamaz).

#### `OnEnable()`
Pencere açılınca Unity çağırır. `url_` ve `game_id_` değerlerini EditorPrefs'ten yükler (yoksa boş). `deploy_key_`, `SessionState`'ten ya da CLI'daki gibi ortamın `ANSEKAI_DEPLOY_KEY` değişkeninden gelir; önceki bir sürümün EditorPrefs'te bıraktığı anahtar ilk seferde oradan taşınır. `name_`, etkin sahne adını içeren bir anahtardan yüklenir; kayıtlı bir şey yoksa dünya adı varsayılan olarak etkin sahnenin adı olur.

#### `OnGUI()`
Pencereyi her karede çizer: bir yardım kutusu, Server, Game id, Deploy key (parola alanı, yani gizli), World metin alanları; Export düğmesi; ve `status_` boş değilse durum kutusu. Gönderim sürerken veya dört değerden biri boşken düğme devre dışıdır (`DisabledScope`). `sending_` true iken etiket "Sending..." olur. Tıklamak `export()` çağırır.

#### `export()` (async void)
Ana eylem. Adımlar sırasıyla:
1. Url'yi, game id'yi ve adı (kırpılmış) EditorPrefs'e, deploy key'i editör kapanınca silinen `SessionState`'e kaydeder.
2. `gather(skipped)` çağırır. `skipped`, dışa aktarılamayan collider'lar için metin notlarından oluşan bir listedir.
3. `world.bodies == 0 && world.objects == 0` ise durumu "The open scenes have no still collider." yapar ve döner.
4. Bir `source` JSON nesnesi oluşturur: engine `"unity"`, Unity sürümü, etkin sahne adı. Bilgi amacıyla dosyanın içine girer.
5. `sending_` değerini ayarlar, "Sending N bodies..." gösterir, yeniden çizer.
6. `world.to_bytes(source)` ile `WorldUpload.send(...)` çağrısını bekler (await). Başarıda durum; adı, sürümü (`answer["version"]`), sunucunun cevabındaki gövde ve üçgen sayısını, yerel dosyadan hareket eden nesne sayısını ve varsa atlananlar listesiyle "Left out: ..." metnini gösterir.
7. Hatalar: 401 durumlu `WorldUploadException`, "The deploy key isn't one of this game that writes." gösterir; sunucunun diğer ret cevapları "The server refused it: " + mesaj gösterir; 0 durumu (`invalid_url`) ve diğer her istisna "It couldn't be sent: " + mesaj gösterir. `finally` bloğu her zaman `sending_` değerini temizler ve yeniden çizer.

`async void` olduğu için try'ın dışında fırlatılan bir istisna (örneğin `gather` içinde) pencere tarafından yakalanmaz ve Unity'nin loguna gider. `export` komutunu hızlıca iki kez çağırmayı yalnızca devre dışı düğme engeller. "Sending" mesajındaki `bodies` sayısının yalnızca sabit gövdeler olduğuna dikkat edin. Yalnızca `OnGUI` içinden çağrılır.

#### `gather(List<string> skipped)` (static, `WorldFile` döndürür)
`SceneManager` içindeki her sahneyi dolaşır, yüklenmemiş sahneleri atlar ve her kök nesne için çocuklardaki her `Collider`'a bakar (`GetComponentsInChildren<Collider>(false)`, buradaki `false` etkin olmayan nesnelerin dahil edilmediği anlamına gelir). Bir collider şu durumlarda atlanır: devre dışıysa, trigger ise, `CharacterController` ise, `WheelCollider` ise veya kendisinde (ya da bir üst nesnesinde) `AnsekaiIgnore` varsa (`GetComponentInParent<AnsekaiIgnore>(true)` ile denetlenir).

Sonra:
- Üst zincirinde bir `AnsekaiSync` varsa: yalnızca `authority == Server` ise, sync collider ile aynı GameObject üzerindeyse ve collider onun üzerindeki ilk (`GetComponent<Collider>()`) collider ise hareket eden nesne olarak dışa aktarılır. Hareket bilgisi: `unique_key`'den `key`, Rigidbody yoksa veya kinematic ise `kinematic` true, `mass` Rigidbody'den veya 1. Sync'li diğer her durum (oyuncu yetkisi veya çocuk collider) sessizce atlanır.
- Aksi halde, bağlı bir Rigidbody varsa atlanır (oyunda hareket eder, yani sabit değildir).
- Aksi halde sabit gövde olarak dışa aktarılır.
`add` çağrılarının ikisi de `ArgumentException` yakalayan bir try içindedir ve nedeni `skipped` listesine "name (reason)" olarak yazar. Doldurulmuş `WorldFile` döndürür. `export` tarafından çağrılır.

Not: `HashSet<string> keys`, sahne başına döngünün içinde oluşturulur; yani anahtar benzersizliği tüm açık sahnelerde değil, sahne başına denetlenir.

#### `unique_key(AnsekaiSync sync, HashSet<string> keys)` (static, string döndürür)
Her sunucu nesnesine kendi anahtarını verir. Sync'in `key` değeri boşsa veya `keys` içinde daha önce görülmüşse, bir GUID'den (ilk 12 hex karakter) yeni bir anahtar üretilir ve `SerializedObject` / `ApplyModifiedProperties` ile bileşenin özel `key_` alanına geri yazılır, sahne de kirli (dirty) işaretlenir (böylece Unity kaydetmenizi ister). Neden: Editor'de bir nesneyi kopyalamak anahtarını da kopyalar. Anahtar `keys` içine eklenir ve döndürülür. Yan etki: bu, dışa aktarma sırasında sahnenizi değiştirir. `"key_"` adı `AnsekaiSync` içindeki alanla eşleşmelidir; yeniden adlandırılırsa `FindProperty` null döndürür ve bu bir NullReferenceException fırlatır (burada ele alınmaz). `gather` tarafından çağrılır.

#### `add(WorldFile world, Collider collider, List<string> skipped, Moving moving = null)` (static)
Bir collider'ı gövdeye çevirir. Mutlak ölçeği hesaplar (`Mathf.Abs` ile `lossyScale`) ve collider'ın bir `sharedMaterial`'ı varsa `dynamicFriction` ve `bounciness` ile bir `Surface` oluşturur. Sonra türe göre:
- `BoxCollider`: merkez dünya uzayında, dönüş, yarı boyutlar (half extents) = kutu boyutu çarpı ölçek bölü 2.
- `SphereCollider`: yarıçap çarpı en büyük ölçek ekseni.
- `CapsuleCollider`: Unity'nin kapsülü x, y veya z boyunca yatabilir (`direction` 0, 1, 2); sunucunun kapsülü y boyunca durur. Bu yüzden yarıçap diğer iki eksenin en büyüğünü kullanır, düz kısmın yarı yüksekliği `height * scale[axis] / 2 - radius` olur (0'ın altına inmez) ve dönüş, x için (`Euler(0,0,90)`) veya z için (`Euler(90,0,0)`) 90 derecelik bir dönüşle çarpılır. Düz kısım 0.001'den kısaysa küreye dönüşür.
- `MeshCollider`: `add_mesh`.
- `TerrainCollider`: `moving` ayarlıysa `ArgumentException("a terrain can't move")` fırlatır; yoksa `add_terrain`.
- diğer her şey (örneğin bir 2D veya özel tür): `skipped` listesine "name (TypeName)" ekler.
`gather` tarafından çağrılır.

#### `add_mesh(world, collider, surface, skipped, moving)` (static)
Mesh yoksa `skipped` listesine "(no mesh)" ekler ve döner. Aksi halde köşeleri (vertices) nesnenin ölçeğiyle ölçekleyerek (`Vector3.Scale`) kopyalar. Collider `convex` ise ve en fazla `WorldFile.kMaxConvexPoints` (256) köşesi varsa, nesne konumunda bir dışbükey gövde (convex hull) olarak gönderilir. Aksi halde, hareket etmesi gerekiyorsa `ArgumentException` fırlatır ("a mesh that moves must be convex, of 256 points at most"). Aksi halde bir üçgen mesh'tir: `mesh.triangles` okunur ve ölçek çarpımı `x*y*z` negatifse (ayna) sargıyı (winding; bir üçgenin hangi yüzünün ön yüz olduğunu söyleyen sıra) düzeltmek için her üçgenin 2. ve 3. indeksini yer değiştirir. Sonra `world.mesh` çağırır. `WorldFile.mesh` kendi yorumunun dediği gibi eksen değişimi için sargıyı bir kez daha çevirir.

#### `add_terrain(world, collider, surface)` (static)
`terrainData` okur (null ise döner). Tüm yükseklik ızgarasını `GetHeights` ile okur (yükseklikler arazi yüksekliğinin 0 ile 1 arası oranıdır). Kenar `kMaxHeightfield` değerinden büyük olduğu sürece `every` değerini iki katına çıkarır, yani her 2., 4., ... örneği tutar. Daha küçük bir ızgara oluşturur ve metre elde etmek için yükseklikleri `data.size.y` ile çarpar. `world.heightfield` fonksiyonunu arazi konumuyla (Unity arazisi asla döndürülmez veya ölçeklenmez), `size.x/(kept-1)` ve `size.z/(kept-1)` adım boyutlarıyla çağırır. Sınır durumu: büyük bir arazi bellekte büyük bir dizi oluşturur; yükseklik haritası çözünürlüğü 1 olan bir arazi `kept - 1 = 0` verir, bu durumda float adım boyutları sonsuz olur (kodda korunmaz; Unity'nin en düşük çözünürlüğü daha büyüktür).

### `Editor/World/WorldFile.cs` — ikili dünya dosyasını ("AWLD") yazar

Düz C#, Unity'ye başvurusu yok, bu yüzden editörün dışında test edilebilir (yorumu böyle der). Biçim Ansekai'nin `docs/worlds.md` dosyasında anlatılır: 4 harf `AWLD`, biçim numarası, JSON'un boyutu, JSON, 4 baytın katına kadar sıfır dolgusu (padding), ardından ikili bir veri bloğu. Unity'nin eksenlerinden sunucunun eksenlerine çevirir: z işaret değiştirir; bir dönüşün x ve y'si işaret değiştirir; üçgenler ters yönde sarılır. Namespace `ansekai.editor`. Runtime'dan `JsonValue`, `Vec3`, `Quat` kullanır.

#### `Surface` (sealed class)
Sabit bir gövdenin kendisine dokunana nasıl hissettirdiği. Alanlar: `friction` (varsayılan 0.6) ve `restitution` (sekme, varsayılan 0). Yorum, hiçbiri verilmediğinde sunucunun 0.6 ve 0 kullandığını söyler. `SceneExport.add` tarafından oluşturulur.

#### `Moving` (sealed class)
Bir gövdeyi dünyanın hareket eden nesnesi olarak işaretler (sunucuda fizik, veya kapı ya da asansör gibi oda koduyla hareket ettirilir). Alanlar: `key` (editörünün ona verdiği kimlik; bir istemci nesnesini onunla bulur), `kinematic` (yalnızca kod hareket ettirir), `mass` (varsayılan 1). `SceneExport.gather` içinde oluşturulur.

#### `WorldFile` (sealed class) ve `kMaxConvexPoints` (const int `256`)
Oluşturucu (builder). Özel alanlar: `bodies_` (sabit gövdelerin JSON dizisi), `objects_` (hareket eden nesnelerin JSON dizisi), `data_` (ikili veri için bir `MemoryStream`) ve `writer_` (üzerinde, her zaman little endian bir `BinaryWriter`). `WorldFile()` yapıcısı writer'ı oluşturur. Özel set'li özellikler: `bodies` (sabit gövde sayısı), `triangles` (toplam üçgen, `long`), `objects` (hareket eden nesne sayısı). `SceneExport` bu üçünü okur.

#### `box(name, position, rotation, half_extents, surface = null, moving = null)`
`{"type":"box","halfExtents":[x,y,z]}` şeklini ekler. `add` çağırır. Konumlar Unity eksenlerindedir; `add` içinde çevrilir. Yarı boyutlar çevrilmez (boyutların işareti yoktur).

#### `sphere(name, position, rotation, radius, surface = null, moving = null)`
`{"type":"sphere","radius":r}` ekler.

#### `capsule(name, position, rotation, radius, half_height, surface = null, moving = null)`
`{"type":"capsule","radius","halfHeight"}` ekler. y boyunca durur; `half_height` düz kısmın yarısıdır.

#### `convex(name, position, rotation, points, surface = null, moving = null)`
`{"type":"convex","points":{offset,count}}` ekler ve noktaları `vectors` ile veri bloğuna yazar. 256'dan fazla nokta varsa `ArgumentException` fırlatır. Noktalar zaten ölçeklenmiş ve gövdeye göreli olmalıdır.

#### `mesh(name, position, rotation, vertices, indices, surface = null)`
Bir üçgen mesh. İndeks sayısı 3'ün katı değilse veya herhangi bir indeks 0'ın altındaysa fırlatır. Önce köşeleri yazar (`vectors` ile), indeks verisinin nerede başladığını kaydeder (`offset` = mevcut veri uzunluğu, `count` = indeks sayısı) ve her üçgeni birinci, üçüncü, ikinci sırayla (sargı çevirme) üç `uint` değeri olarak yazar. `triangles` değerine `indices.Count / 3` ekler. Moving parametresi yok: bir mesh hareket edemez. Sınır durumu: indeks denetimi yazarken yapılır, bu yüzden kötü bir indeks, köşeler ve indekslerin bir kısmı `data_` içine yazıldıktan sonra fırlatır ve nesne bozuk durumda kalır (bir istisnadan sonra yeniden kullanmayın; `SceneExport` onu yalnızca tek bir dışa aktarma için kullanır, ama `gather`'ın atlanan bir collider'dan sonra aynı `WorldFile` ile devam ettiğine dikkat edin, yani negatif indeksli bir mesh başıboş baytlar bırakabilir. Unity'nin kendi mesh'leri negatif indeks vermez, bu yüzden pratikte bu çıkmaz).

#### `heightfield(name, corner, size, step_x, step_z, heights, surface = null)`
Bir arazi ızgarası. `heights`, `size x size` değilse fırlatır. Örnekleri 32 bit float olarak yazar; satırlar sondan başa doğru (ters çevrilmiş, çünkü sunucu kendi +z yönünde öbür uçtan gider), her satır soldan sağa. `{"offset","count":size*size}` kaydeder. Gövde konumu uzak kenardır (`corner.z + (size-1)*step_z`), `add`'in yaptığı çevirmeden önce Unity eksenlerinde verilir. Şekil: `{"type":"heightfield","size","scale":[step_x,1,step_z],"samples":{...}}`. Hareket ettirilemez.

#### `to_bytes(JsonValue source)` (`byte[]` döndürür)
Son dosyayı oluşturur. JSON belgesinde `bodies`, `source` ve yalnızca en az bir hareket eden nesne varsa `objects` bulunur. Yazar: ASCII `AWLD`, `1u` (biçim sürümü 1), `uint` olarak JSON uzunluğu, UTF-8 JSON, uzunluk 4'ün katı olana kadar sıfır baytlar, sonra `data_` bütünüyle. Birden çok kez çağrılabilir; hiçbir şeyi temizlemez. `SceneExport.export` tarafından çağrılır.

#### `add(name, position, rotation, surface, shape, moving = null)` (özel)
Gövde JSON'unu üretir: `name` (null ise boş string), `[x, y, -z]` olarak `position`, `[-x, -y, z, w]` olarak `rotation` ve `shape`. Bir surface verilmişse `friction` ve `restitution` ekler. `moving` verilmişse: anahtarı boşsa `ArgumentException` fırlatır; değilse gövdeye `key`, `motion` (`"kinematic"` veya `"dynamic"`), `mass` ekler, onu `objects_` içine koyar, `objects` değerini artırır ve döner. Aksi halde `bodies_` içine girer ve `bodies` artar. Her şekil metodu tarafından çağrılır.

#### `vectors(points)` (özel, `JsonValue` döndürür)
Her noktayı üç float `x, y, -z` olarak veri bloğuna yazar ve `{"offset": <başlangıç>, "count": <nokta sayısı>}` döndürür. Offset yazmadan önce okunur.

#### `numbers(params float[] values)` (özel static)
Float'lardan bir sayı JSON dizisi oluşturur.

### `Editor/World/WorldUpload.cs` — dosyayı sunucuya gönderir

`System.Net.Http` kullanır. Namespace `ansekai.editor`. Public'tir, bu yüzden farklı bir dışa aktarıcı (örneğin bir komut satırı aracı) kullanabilir.

#### `WorldUploadException` (public sealed class, `Exception`'ı genişletir)
Sunucu reddettiğinde fırlatılır. Alanlar: `status` (HTTP durumu) ve `error` (sunucunun `invalid_world` veya `too_many_worlds` gibi nedeni). Mesaj `error` veya `error: message` olur. `SceneExport.export` içinde yakalanır.

#### `WorldUpload` (public static class) ve `http_`
5 dakikalık zaman aşımı olan (`TimeSpan.FromMinutes(5)`) tek, paylaşılan bir `HttpClient`. Bağlantılar yeniden kullanılsın diye paylaşılır.

#### `send(url, game_id, deploy_key, name, file, cancel = default)` (public static async, `Task<JsonValue>` döndürür)
Parametreler: sunucu temel URL'si, oyun kimliği, deploy key, dünya adı, dosya baytları, isteğe bağlı iptal belirteci (cancellation token). Sunucunun JSON cevabını döndürür: `{"version", "world": {"id","name","bodies","triangles","size",...}}`. Adımlar:
1. URL'nin sonundaki `/` kaldırılır; `https://` ya da `http://` olmayan bir URL `invalid_url` fırlatır.
2. `{url}/api/worlds/ticket` adresine, JSON `{"gameId": ...}` ve `Authorization: Bearer <deploy key>` başlığıyla `POST`. Bu, main sunucudan bir bilet (ticket; yüklemek için kısa süreli bir izin) ister.
3. `ticket["url"]` okunur (oyunun home'u). Boşsa özgün URL kullanılır. `server_of`'un kabul etmediği bir adres `invalid_url` fırlatır ve dünya hiçbir yere gitmez.
4. `{home}/api/worlds/upload?name=<escaped>&engine=unity` adresine, dosya `application/octet-stream` olarak ve `X-Ansekai-Ticket: <ticket>` başlığıyla `POST`.
5. Cevap döndürülür.
O adda bir dünya varsa dosya onun sonraki sürümü olur; yoksa yeni bir kilitli dünya oluşturulur. Hatalar: bir ret `WorldUploadException` fırlatır; ağ hataları ve zaman aşımları olağan .NET istisnalarını fırlatır. Ad `Uri.EscapeDataString` ile URL'ye uygun hale getirilir (escape). Cevapta `"ticket"` alanı yoksa boş bir bilet gönderilir ve sunucu onu reddeder (belirsiz: tam sunucu hatası bu dosyada yok).

#### `server_of(url, named)` (internal static)
Sunucunun home için söylediği adres, sorgusu olmadan: içinde kullanıcı olmayan bir `http` ya da `https` adresi değilse, ve pencerenin url'si `https` iken o da `https` değilse null.

#### `answer(request, cancel)` (özel static async)
`http_` ile bir istek gönderir, isteği ve cevabı serbest bırakır (dispose), gövdeyi metin olarak okur ve `JsonValue.try_parse` ile ayrıştırır (JSON değilse boş bir nesne). Durum başarılı değilse `WorldUploadException(status, json["error"] veya "http_<status>", json["message"])` fırlatır. Aksi halde JSON'u döndürür.

### `tools~/assemble.py` — native kütüphaneleri pakete koyar

Kullanım: `python3 tools~/assemble.py <folder> [--require-all] [--check]`, repo kökünden çalıştırılır. Klasör, Ansekai-Native'in bir sürümünün dosyalarını varlık adlarıyla tutar. Kütüphaneler git'te tutulmaz; bir sürüm onları bir araya getirir (assemble). README ve yayın iş akışı (`.github/workflows/release.yml`, `--require-all --check` ile) tarafından başvurulur; CI iş akışı `make-meta.py` dosyasını doğrudan çalıştırır.

#### `LIBRARIES` (dict)
Yayın varlık adından paket yoluna: `ansekai-windows-x86_64.dll` için `Runtime/Plugins/Windows/x86_64/ansekai.dll`; `libansekai-macos.dylib` için `Runtime/Plugins/macOS/libansekai.dylib`; `libansekai-linux-x86_64.so` için `Runtime/Plugins/Linux/x86_64/libansekai.so`; `libansekai-android-arm64.so` için `Runtime/Plugins/Android/arm64-v8a/libansekai.so`; `libansekai-ios-arm64.a` için `Runtime/Plugins/iOS/libansekai.a`.

#### `main()`
`--` ile başlamayan argümanları alır; tam olarak bir tane olmalı ve bir klasör olmalıdır, aksi halde modülün docstring'ini (kullanım) yazdırıp çıkar. Her kütüphane için dosyayı kopyalar (klasörleri oluşturarak) ve `placed <target>` yazdırır; eksik olanlar toplanır ve `missing: ...` olarak yazdırılır. `--check` ile `check(folder)` önce her kütüphanenin SHA-256'sını `tools~/native.json` ile karşılaştırır ve farklı olanda durur. `--require-all` ile herhangi bir eksik dosya "a release of the package needs every library" mesajıyla durdurur. Sonunda `make-meta.py` dosyasını (yanında duran) aynı Python ile, `check=True` ile çalıştırır. Sonradan başarısız olursa kopyalamanın geri alınmadığına dikkat edin. Hedefler göreli yollardır, bu yüzden geçerli klasör repo kökü olmalıdır. `main()` en altta koşulsuz çağrılır (`if __name__` koruması yok), yani dosyayı içe aktarmak onu çalıştırır.

### `tools~/pin-native.py` — paketin native sürümünü yazar

Kullanım: `python3 tools~/pin-native.py <tag>`, repo kökünden çalıştırılır, `gh` ister. Ansekai-Native'in o sürümünün kütüphanelerini indirir ve `tools~/native.json` dosyasını yazar: `{"tag", "sha256": {varlık: özet}}`. Yayın iş akışı tam olarak o sürümü alır, kütüphaneleri `assemble.py --check` ile denetler ve daha yeni bir native sürüm varsa bir tag'de durur; böylece yeni sürüm unutulmaz.

### `tools~/make-asset-store.py` — Asset Store klasörünü oluşturur

Kullanım: `python3 tools~/make-asset-store.py <git ref> <output folder>`. Asset Store bir paket değil, bir Assets klasörü ister. Ref, paketin bir yayın etiketi (tag) olmalıdır (`upm/v1.0.3` gibi), çünkü yalnızca onlarda native kütüphaneler vardır. `Documentation~/manual.typ` dosyasından PDF kılavuzu üretmek için `typst` (Python modülü), `git` ve `tar` gerekir. Repo kökünden çalıştırılır.

#### `KEPT` (list)
Kullanıcılara giden şeyler: `Runtime`, `Editor`, `README.md`, `LICENSE`, `CHANGELOG.md`. Testler, köprü (bridge) kaynağı ve araçlar yalnızca git'te kalır.

#### `PLAIN_IMPORTER` (string)
Klasörler ve PDF için kullanılan, düz bir Unity `DefaultImporter` meta metni.

#### `meta(path, guid_path, body)`
`<path>.meta` dosyasını `fileFormatVersion: 2` ile, `guid_path` değerinin md5 hex'i olan bir guid ile ve verilen gövdeyle yazar. Aynı guid_path her zaman aynı guid'i verir.

#### `main()`
1. Tam olarak iki argüman gerekir, aksi halde kullanımı yazdırır ve çıkar.
2. `<output>/Ansekai` varsa siler, yeniden oluşturur.
3. Geçici bir klasörde: `git archive <ref>` çıktısı `tar -x`'e aktarılır. `package.json` içinden `version` okunur. `Runtime/Plugins/iOS` yoksa "has no native libraries, use a release tag like upm/v<version>" ile çıkar.
4. Her `KEPT` öğesini ve onun `.meta` dosyasını kopyalar (`.meta` bulunmalı, yoksa kopyalama başarısız olur).
5. `Samples~` klasörünü `Samples` olarak kopyalar ve `Samples` klasörünün meta dosyasını yazar. Örnekler, sahnelerin betiklerini bulması için `make-meta.py` tarafından `Samples/` yeri için verilen guid'leri korur.
6. `Documentation` klasörünü oluşturur, kılavuzu `typst.compile(..., sys_inputs={"version": version})` ile `Ansekai Manual.pdf` olarak derler, meta dosyalarını yazar.
7. `Ansekai` klasörünün metasını yazar (package.json kopyalanmaz; sürüm kılavuzda ve changelog'da kalır).
8. Her dosyanın bir `.meta` dosyası olduğunu denetler, yoksa "no .meta for <path>" ile çıkar. `made <root> for <version>` yazdırır.
Burada `if __name__ == "__main__"` koruması vardır.

### `tools~/make-meta.py` — eksik `.meta` dosyalarını yazar

Git'ten gelen bir pakette Unity, `.meta` dosyası olmayan dosyayı yok sayar, bu yüzden meta dosyaları commit edilir. Bir guid yolun md5'idir, bu yüzden yeniden çalıştırmak hiçbir şeyi değiştirmez ve taşınan bir dosya yeni bir guid alır. Repo kökünden çalıştırılır. İçe aktarma sırasında çalışır (`main` fonksiyonu yok, koruma yok); `assemble.py` onu bir alt süreç olarak çalıştırır.

#### `ROOTS` (list)
`Runtime`, `Editor`, `Tests`, `Samples`. (`Samples~` de dolaşılır, en alttaki döngüye bakın.)

#### `PLUGINS` (dict)
`Runtime/Plugins` altındaki her platform klasörü için: Windows (editor Windows x86_64, standalone Win64 x86_64), macOS (OSX AnyCPU, OSXUniversal AnyCPU), Linux (Linux x86_64, Linux64 x86_64), Android (telefon: Android, ARM64), iOS (telefon: iPhone/iOS, ARM64), WebGL (WebGL, AnyCPU).

#### `LIBRARIES` (uzantı demeti, tuple)
`.so .dll .dylib .a .jslib`.

#### `plugin_importer(path)`
Yolda `Plugins` sonrasındaki platform klasörünü bulur; `PLUGINS` içinde değilse (veya dosya doğrudan `Plugins` içindeyse) "a library of a platform that isn't known" ile çıkar. Bir `PluginImporter` metası oluşturur: Any platform için kapalı, listelenen hedefler için açık (masaüstlerinde Editor ve Standalone; aksi halde telefon veya WebGL hedefi), CPU ile birlikte. iOS için `AddToEmbeddedBinaries: false` ekler, çünkü statik bir kütüphane uygulamaya bağlanır (link) ve hiçbir şey gömülmez. YAML metnini döndürür.

#### `PLAIN_IMPORTER` ve `IMPORTERS`
Meta gövdeleri. `IMPORTERS`, `.cs` (MonoImporter), `.asmdef` (AssemblyDefinitionImporter), `.md`, `.json`, `.txt` (TextScriptImporter) eşler. Diğer uzantılar `PLAIN_IMPORTER` kullanır.

#### `write(path, folder)`
`<path>.meta` varsa hiçbir şey yapmaz (mevcut meta dosyaları asla değiştirilmez). Aksi halde guid'i, `\` karakterleri `/` ve `Samples~/` karakterleri `Samples/` yapılmış yolun md5'i olarak hesaplar (böylece bir örnek, paketin içinde ve Asset Store klasöründe aynı guid'e sahip olur), sonra bir klasör metası, bir plugin metası (bir `Plugins` klasörü altındaki kütüphane dosyası) veya uzantıya uygun importer'ı yazar. `wrote <meta>` yazdırır.

#### En alttaki döngü
`package.json`, `README.md`, `LICENSE`, `CHANGELOG.md` varsa onlar için meta yazar. Sonra `ROOTS + ["Samples~"]` içinde bir klasör olan her kök için: kök klasör metasını yazar (`~` ile biten kökler için değil) ve onu dolaşır; `.` ile başlayan veya `~` ile biten klasörleri yok sayar, her klasör için ve `.meta` olmayan ve `.` ile başlamayan her dosya için meta yazar.

## Ayarlar, sabitler ve sınırlar

| Ad | Değer | Anlamı |
|---|---|---|
| `kPrefix` (SceneExport) | `"ansekai.export."` | EditorPrefs ve SessionState anahtarlarının başlangıcı |
| EditorPrefs anahtarları | `url`, `game`, `name.<scene>`; `deploy_key` SessionState'tedir | proje başına kaydedilir (`Application.dataPath` karması) |
| `kMaxHeightfield` | 2049 | gönderilen en büyük arazi kenarı; daha ince olan yarıya indirilir |
| `WorldFile.kMaxConvexPoints` | 256 | dışbükey gövdenin en fazla nokta sayısı; bunun üstünde mesh üçgen olarak gönderilir |
| `Surface.friction` varsayılanı | 0.6 | hiçbiri verilmediğinde sürtünme |
| `Surface.restitution` varsayılanı | 0 | hiçbiri verilmediğinde sekme |
| `Moving.mass` varsayılanı | 1 | Rigidbody yokken kütle |
| Dosya sihirli sözcüğü (magic) ve sürüm | `AWLD`, 1 | dünya dosyasının başlangıcı |
| `http_.Timeout` | 5 dakika | her istek için |
| Bilet rotası | `POST /api/worlds/ticket` | Bearer deploy key, gövde `{"gameId"}` |
| Yükleme rotası | `POST /api/worlds/upload?name=&engine=unity` | başlık `X-Ansekai-Ticket` |
| `callbackOrder` | 0 | Android ön işleme adımının sırası |
| `--require-all` | bayrak | bir kütüphane eksikse assemble.py başarısız olur |
| `--check` | bayrak | bir kütüphane `tools~/native.json`'daki değilse assemble.py başarısız olur |
| `LIBRARIES` (assemble) | 5 yayın varlığı | windows, macos, linux, android arm64, ios arm64 |
| Yeni anahtar uzunluğu | 12 hex karakter | `unique_key` içinde bir GUID'den |
| Kapsül düz kısım sınırı | 0.001 | bunun altında kapsül küre olarak gönderilir |

## Dikkat edilmesi gerekenler

- Editör kapandıktan sonra deploy key yeniden sorulur; ortamında `ANSEKAI_DEPLOY_KEY` varsa sorulmaz.
- Paketin bir sürümü `tools~/native.json`'daki Ansekai-Native sürümünü alır: native SDK'nın her sürümünden sonra `tools~/pin-native.py` çalıştırın.
- `unique_key`, dışa aktarma sırasında sahnenizi değiştirir (`key_` yazar ve sahneyi kirli işaretler). Sonrasında sahneyi kaydedin, yoksa anahtarlar bir sonraki seferde yine değişir.
- Anahtar kümesi sahne başınadır, sahneler arası değildir; bu yüzden birlikte açık iki sahne aynı anahtarı taşıyabilir (bkz. `gather`).
- Yalnızca yetkisi Server olan, sync ile collider'ı aynı GameObject üzerinde olan ve onun ilk collider'ı olan `AnsekaiSync`, hareket eden nesne olarak dışa aktarılır. Oyuncu yetkili bir sync veya collider'ın üst nesnesindeki bir sync, mesaj verilmeden atlanır.
- Hareket eden bir mesh dışbükey olmalı ve en fazla 256 köşesi olmalıdır; bir arazi hareket edemez. Bunlar istisna fırlatır ve "Left out: name (reason)" olarak görünür.
- Rigidbody'li collider'lar (`AnsekaiSync` olmadan), trigger'lar, CharacterController, WheelCollider, devre dışı collider'lar, etkin olmayan nesneler ve `AnsekaiIgnore` altındaki her şey sessizce dışa aktarılmaz.
- Eksenler: Unity sol elli (left handed) bir sistemdir, sunucu z'yi çevirir. Her zaman `WorldFile` metodlarından geçin; koordinatları veriye asla kendiniz yazmayın. Sargı `WorldFile.mesh` içinde ve aynalı ölçek için ayrıca `add_mesh` içinde değiştirilir.
- Küre veya kapsül üzerindeki düzgün olmayan (non-uniform) bir ölçek en büyük eksene çevrilir (bir küre ezilemez). Kutu ve mesh ölçeği tam olarak korur.
- Dosya biçimi sırası sabittir: sihirli sözcük, sürüm, JSON uzunluğu, JSON, 4 bayta dolgu, veri. JSON içindeki offset'ler veri bloğunun başlangıcına göredir (bu yüzden `to_bytes` verinin önündeki dolguyu korumalıdır).
- `export` bir `async void`'dur; try bloğu dışındaki hatalar yalnızca Unity tarafından loglanır.
- `AndroidInternet`, projenin player ayarını kalıcı olarak değiştirir ve yalnızca etkin derleme hedefi Android iken vardır (`#if UNITY_ANDROID`).
- `tools~` betikleri göreli yollar kullanır: repo kökünden çalıştırın. `assemble.py` ve `make-meta.py` içe aktarıldığında çalışır.
- `make-meta.py` mevcut bir `.meta` dosyasının üzerine asla yazmaz; bir metayı değiştirmek için önce silin. Guid'lerin sabit kalmasını istiyorsanız bir sürümü yayınladıktan sonra dosyaları taşımayın: taşınan dosya yeni bir guid alır.
- `make-asset-store.py` için native kütüphaneli bir yayın etiketi, `typst` Python modülü ve her dosya için bir `.meta` gerekir, aksi halde durur.

## Nasıl değiştirilir

1. Dışa aktarmada yeni bir collider türünü desteklemek: `SceneExport.add` içinde Unity türü için bir `case` ekleyin; sunucu yeni bir şekil istiyorsa `WorldFile` içinde `box`/`sphere` yanına, yeni bir `"type"` şekil JSON'uyla `add` çağıran bir metot ekleyin (ve ikili veriyi `vectors` ile veya `offset` ve `count` içeren yeni bir parça ile yazın). Sunucu tarafı yeni türü kabul etmelidir (bu bölümün dışında).
2. Daha fazla nesneyi atlamak veya dahil etmek: `SceneExport.gather` içindeki iç döngünün başındaki koşulu değiştirin (örneğin yok sayılacak başka bir bileşen). Bilerek bırakılan şeyler için `skipped` listesine not eklemeyi sürdürün.
3. Kaydedilen pencere ayarlarına yeni bir alan eklemek: bir alan ekleyin, `OnEnable` içinde `EditorPrefs` ve `key("...")` ile yükleyin, `OnGUI` içinde çizin, `export` başında kaydedin ve sunucu ihtiyaç duyuyorsa `WorldUpload.send` fonksiyonuna iletin.
4. Yeni bir platform kütüphanesi eklemek: varlığı `assemble.py` içindeki `LIBRARIES` listesine ekleyin, platformu `make-meta.py` içindeki `PLUGINS` listesine ekleyin (editor/standalone veya telefon kuralıyla) ve `make-asset-store.py` onu test etsin istiyorsanız klasör denetimini ekleyin (bugün `Runtime/Plugins/iOS` denetlenir).
5. Dünya dosyası biçimini değiştirmek: `to_bytes` içinde yazılan sürüm numarasını (`1u`) artırın ve `docs/worlds.md` ile sunucu okuyucusunu birlikte güncelleyin; editör ile sunucu anlaşmalıdır.
