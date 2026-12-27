# unity-tests-webgl: modül dizini

Depo: Ansekai-Unity (Unity SDK, klasör `Ansekai/SDKs/unity`). Ayrıntılı notlar: [bölüm 1](part-1.md), [bölüm 2](part-2.md). Mimari: [ARCHITECTURE.tr.md](../../arch/Tests/ARCHITECTURE.tr.md). İngilizce: [README (en)](../../en/unity-tests-webgl/README.md).

## Bu modül nedir, sade anlatım

**Ansekai** oyunlar için bir backend'dir (arka uç): hesaplar, kayıtlı veriler, dosyalar, odalar ve benzerleri. Bu klasör onun **Unity SDK**'sıdır, yani bir Unity oyununun Ansekai ile konuşmak için kullandığı pakettir. Bu modül SDK'nın kendisi değildir. SDK'nın **çalıştığını kanıtlayan** ve **nasıl kullanılacağını gösteren** her şeydir:

1. **`Samples~/CubeParty`**: küçük bir çok oyunculu demo (her oyuncu bir küp, mücevherler düşer, ilk dokunan puan alır). Bir C# betiği ve bir sunucu betiği (`cubes.luau`). Bunu **Kumi** yazar. Kumi, Ansekai'nin görsel betik aracıdır ve **Luau** üretir (Luau küçük, güvenli bir betik dilidir).
2. **`Tests~/Core.Tests`**: SDK "Core"unun xunit testleri (xunit yaygın .NET test kütüphanesidir). Core, `UnityEngine` referansı olmayan kısımdır; bu yüzden düz `dotnet test` onu Unity editörü olmadan çalıştırır. Testlerin çoğu gerçek bir Ansekai test sunucusuyla konuşur.
3. **`Tests~/Sample.Check`** (içinde `UnityStubs.cs`) ve **`Tests~/Core.WebGL`**: sadece **derlenmesi** gereken iki proje. Biri örneği ve editör kodunu sahte Unity tiplerine karşı derler. Diğeri Core'u bir WebGL derlemesinin yaptığı gibi derler.
4. **`WebGL~`**: JavaScript **köprüsü**. Unity WebGL derlemesi tarayıcıda çalışır ve native C kütüphanesini kullanamaz; bu yüzden `bridge.mjs` aracılığıyla Web SDK'yı (`@ansekai/web`) yeniden kullanır. Klasör ayrıca `ansekai.jslib` dosyasını üretir (`build.mjs` ile) ve node testleri içerir.

Adı `~` ile biten klasörleri Unity içe aktarmaz; bu yüzden bunların hiçbiri oyun derlemesine girmez.

## Sistemde nerede durur

Sözcükler: **main** = merkezi Ansekai sunucusu. **home** = bir odanın çalıştığı sunucu. **room** (oda) = çalışan tek bir maç. **plugin** = sunucuda çalışan betik. **Tsunagi** = sunucuların altındaki io_uring ağ motoru. **Kura** = dosyaların arkasındaki nesne deposu. **world** = sunucunun hamleleri denetlemek için kullandığı seviye (zemin, duvar). **sync** = AnsekaiSync; nesneleri oyuncular arasında eş tutar, hamleleri sunucu denetler. **Self packet**, **link**, **loop**, **module**: bu modülün doğrudan dokunmadığı sunucu iç parçaları.

```
CI (.github/workflows/ci.yml, release.yml)      geliştirici (dotnet test, npm test)
        |                                                |
        v                                                v
  bu modül (Tests~, WebGL~, Samples~)  -------------------------------+
        |  çağırır                                                     |
        +--> Runtime/Core (SDK Core, başka modül: unity-runtime)       |
        +--> Editor/World/WorldFile.cs, WorldUpload.cs (unity-editor)  |
        +--> libansekai (native SDK, C, ANSEKAI_LIB ile yüklenir)      |
        +--> @ansekai/web 1.3.2 (Web SDK, node) bridge.mjs üzerinden   |
        +--> gerçek bir Ansekai test sunucusu (ANSEKAI_URL + ANSEKAI_KEY) <--+
```

Üründe bu modülü kimse çağırmaz. Çağıranlar CI, release iş akışı ve geliştiricidir. Modül ise SDK Core'u, native kütüphaneyi, Web SDK'yı ve canlı bir test sunucusunu çağırır. Kullanıcının gördüğü tek parça Cube Party örneğidir; Unity paketinin örneği olarak dağıtılır.

## Dosyalar ve nerede okunur

| Dosya | İçinde ne var | Nerede |
|---|---|---|
| `Samples~/CubeParty/CubeParty.cs` | Cube Party oyununun tamamı, tek bir MonoBehaviour | [bölüm 1](part-1.md#samplescubepartycubepartycs--tüm-cube-party-oyunu-tek-bir-monobehaviour-olarak) |
| `Samples~/CubeParty/cubes.luau` | Odanın sunucu kodu (Kumi yazdı): mücevherler, puanlar, toplama | [bölüm 1](part-1.md#samplescubepartycubesluau--odanın-sunucu-kodu-kumi-tarafından-yazıldı) |
| `Tests~/Core.Tests/NativeLibrary.cs` | `TestLibrary`: testler için `libansekai`'yi bulur | [bölüm 1](part-1.md#testscoretestsnativelibrarycs--testler-libansekaiyi-nasıl-bulur) |
| `Tests~/Core.Tests/SdkInfoTests.cs` | Tek test: SDK kendine `unity` der | [bölüm 1](part-1.md#testscoretestssdkinfotestscs--tek-küçük-bir-test) |
| `Tests~/Core.Tests/JsonTests.cs` | SDK'nın kendi `JsonValue` sınıfının testleri | [bölüm 1](part-1.md#testscoretestsjsontestscs--sdknın-küçük-json-kütüphanesi) |
| `Tests~/Core.Tests/TimelineTests.cs` | Akıcı hareket `Timeline`, managed ve native karşılaştırması | [bölüm 1](part-1.md#testscoreteststimelinetestscs--akıcı-hareket-tamponu) |
| `Tests~/Core.Tests/ClientTests.cs` | İstemci, `poll()`, hatalar, dispose, iptal | [bölüm 1](part-1.md#testscoretestsclienttestscs--istemci-ve-çağrı-mekanizması) |
| `Tests~/Core.Tests/AsyncTests.cs` | Her çağrının `Task` ikizleri | [bölüm 1](part-1.md#testscoretestsasynctestscs--her-çağrının-task-ikizleri) |
| `Tests~/Core.Tests/AuthTests.cs` | Kayıt, giriş, misafir, yükseltme, kayıtlı oturum | [bölüm 1](part-1.md#testscoretestsauthtestscs--oturum-açma-akışları) |
| `Tests~/Core.Tests/CodeTests.cs` | Unutulan parola, doğrulanan ve değişen e-posta | [bölüm 1](part-1.md#testscoretestscodetestscs-mail-ile-gelen-kodlar) |
| `Tests~/Core.Tests/SessionTests.cs` | Bir oturumun dosyası, yalnızca bellekteki oturumlar | [bölüm 1](part-1.md#testscoretestssessiontestscs--oturumun-durduğu-yer) |
| `Tests~/Core.Tests/FakeServer.cs` | Bir test için küçük bir HTTP sunucusu | [bölüm 1](part-1.md#testscoretestsfakeservercs--bir-testin-sunucusu) |
| `Tests~/Core.Tests/ModuleTests.cs` | Content, Data, Cache, Plugins, Realtime | [bölüm 1](part-1.md#testscoretestsmoduletestscs--content-data-cache-plugins-realtime) |
| `Tests~/Core.Tests/RoomTests.cs` | Odalar: websocket, TCP, UDP, WebTransport, TLS | [bölüm 1](part-1.md#testscoretestsroomtestscs--her-bağlantı-üzerinden-odalar) |
| `Tests~/Core.Tests/StorageTests.cs` | Dosya yükleme, indirme, devam, ilerleme, iptal | [bölüm 1](part-1.md#testscoretestsstoragetestscs--dosyalar) |
| `Tests~/Core.Tests/SyncTests.cs` | Eşzamanlı nesneler ve hile engeli | [bölüm 1](part-1.md#testscoretestssynctestscs--eşzamanlı-nesneler-ve-hile-önleme) |
| `Tests~/Core.Tests/WebGLTests.cs` | Aynı SDK, WebGL köprüsü üzerinden | [bölüm 1](part-1.md#testscoretestswebgltestscs--webgl-köprüsü-üzerinden-aynı-sdk) |
| `Tests~/Core.Tests/WebHost.cs` | `HostBridge`: node köprüsünü süreç olarak çalıştırır | [bölüm 2](part-2.md#testscoretestswebhostcs--c-testleri-için-node-köprüsünü-süreç-olarak-çalıştırır) |
| `Tests~/Core.Tests/WorldTests.cs` | World dosyası (`AWLD`) biçimi ve yükleme testleri | [bölüm 2](part-2.md#testscoretestsworldtestscs--unity-dışa-aktarıcısının-yazdığı-world-dosyasının-testleri) |
| `Tests~/Core.Tests/obj/Debug/net8.0/.NETCoreApp,Version=v8.0.AssemblyAttributes.cs` | Üretilmiş (hedef framework) | [bölüm 2](part-2.md#testscoretestsobjdebugnet80netcoreappversionv80assemblyattributescs--üretilmiş) |
| `Tests~/Core.Tests/obj/Debug/net8.0/Core.Tests.AssemblyInfo.cs` | Üretilmiş (assembly bilgisi) | [bölüm 2](part-2.md#testscoretestsobjdebugnet80coretestsassemblyinfocs--üretilmiş) |
| `Tests~/Core.WebGL/obj/Debug/netstandard2.1/.NETStandard,Version=v2.1.AssemblyAttributes.cs` | Üretilmiş (hedef framework) | [bölüm 2](part-2.md#testscorewebglobjdebugnetstandard21netstandardversionv21assemblyattributescs--üretilmiş) |
| `Tests~/Core.WebGL/obj/Debug/netstandard2.1/Core.WebGL.AssemblyInfo.cs` | Üretilmiş (assembly bilgisi) | [bölüm 2](part-2.md#testscorewebglobjdebugnetstandard21corewebglassemblyinfocs--üretilmiş) |
| `Tests~/Sample.Check/UnityStubs.cs` | Örnek Unity olmadan derlensin diye sahte Unity API'si | [bölüm 2](part-2.md#testssamplecheckunitystubscs--örneğin-unity-olmadan-derlenmesi-için-sahte-unity-apisi) |
| `Tests~/Sample.Check/obj/Debug/netstandard2.1/.NETStandard,Version=v2.1.AssemblyAttributes.cs` | Üretilmiş (hedef framework) | [bölüm 2](part-2.md#testssamplecheckobjdebugnetstandard21netstandardversionv21assemblyattributescs--üretilmiş) |
| `Tests~/Sample.Check/obj/Debug/netstandard2.1/Sample.Check.AssemblyInfo.cs` | Üretilmiş (assembly bilgisi) | [bölüm 2](part-2.md#testssamplecheckobjdebugnetstandard21samplecheckassemblyinfocs--üretilmiş) |
| `WebGL~/bridge.mjs` | `createBridge`: C# ile Web SDK arasındaki saf mantık | [bölüm 2](part-2.md#webglbridgemjs--c-ile-web-sdk-arasındaki-saf-mantık) |
| `WebGL~/entry.mjs` | jslib'in paketlediği giriş: `make(options)` | [bölüm 2](part-2.md#webglentrymjs--jslibin-paketlediği-şey) |
| `WebGL~/test/host.mjs` | Köprü, stdin/stdout süreci olarak | [bölüm 2](part-2.md#webgltesthostmjs--stdinstdout-süreci-olarak-köprü) |
| `WebGL~/test/jslib.test.mjs` | Üretilen jslib'i sahte Emscripten'de dener | [bölüm 2](part-2.md#webgltestjslibtestmjs--üretilmiş-jslibi-sahte-bir-emscripten-içinde-denetler) |
| `WebGL~/test/bridge.test.mjs` | Geç gelen cevaplar, doğrudan köprüye karşı | [bölüm 2](part-2.md#webgltestbridgetestmjs--geç-gelen-cevaplar) |

## Temel kavramlar

- **`poll()`**: oyun `client.poll()` çağırmadıkça hiçbir şey tamamlanmaz. Tüm callback'leri çalıştırır ve tüm Task'leri çağıran thread'de bitirir. Test, bunu süre sınırıyla bir döngüde çağırır.
- **Backend**: bir çağrının izlediği yol. *Native* = P/Invoke ile `libansekai`. *WebGL* = `WebGLBackend`, `HostBridge` ile node'a ve Web SDK'ya.
- **Atla, başarısız olma**: ortam değişkeni (`ANSEKAI_LIB`, `ANSEKAI_URL`, `ANSEKAI_KEY`, ...) olmayan test atlanır. Her şeyin atlandığı yeşil bir koşu hiçbir şey kanıtlamaz; atlama sayısına bakın.
- **Sonuçlar değerdir**: başarısız çağrı `ok == false` ve bir `error` kod metni (`ErrorCodes`) verir. Başlayamayan çağrı istek numarası 0 döner ve yine de sonraki poll'da `cannot_start` ile cevap verir.
- **Köprü protokolü**: `command(name, json)`, bayt için `put/take_size/take`, ve `poll` ile toplanan olaylar. Çağrılar hiç bloklamaz; bitiş, çağıranın `token`'ıyla bir `result` olayı olarak gelir.
- **World dosyası `AWLD`**: Unity sol elli, sunucu sağ elli; bu yüzden z işareti değişir.
- **Stub'lar**: sahte Unity API şekilleri. Sadece derlenmeleri gerekir; mantık çalıştırmazlar.

## Yeni biri için okuma sırası

1. Bu dosya, sonra [ARCHITECTURE.tr.md](../../arch/Tests/ARCHITECTURE.tr.md) dosyasının ilk iki bölümü.
2. [bölüm 1](part-1.md), "Baştan sona nasıl çalışır" ve `CubeParty` girdileri. Oyun SDK'nın nasıl kullanıldığını gösterir.
3. [bölüm 1](part-1.md): önce `ClientTests`, sonra `AsyncTests` (`poll()` kuralı), sonra `AuthTests`, `ModuleTests`.
4. [bölüm 1](part-1.md): `RoomTests`, `SyncTests`, `StorageTests`.
5. [bölüm 2](part-2.md): "Baştan sona nasıl çalışır", sonra `bridge.mjs`, `host.mjs`, `WebHost.cs`, ardından bölüm 1'deki `WebGLTests`.
6. [bölüm 2](part-2.md): `WorldTests`, `UnityStubs.cs`, `jslib.test.mjs`.
7. Bir şeyi değiştirmeden önce her bölümün sonundaki "Dikkat edilecek tuzaklar" ve "Nasıl değiştirilir" kısımlarını okuyun.
