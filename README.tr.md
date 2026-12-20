# Canlı Duvar

[English](README.md)

Windows 11 için küçük bir canlı duvar kâğıdı uygulaması. Video, web sayfası ve shader'ları masaüstü ikonlarının
arkasında oynatır. Tam ekran oyundayken ya da bir pencere masaüstünü kapatınca kendiliğinden durur.

> **Beta.** Şimdiye kadar tek bir bilgisayarda denendi (Windows 11, tek 1080p monitör). Arayüz sadece Türkçe.

## İndirme

1. [Releases](https://github.com/mcanvural/CanliDuvar/releases) sayfasından `CanliDuvar-<sürüm>-win-x64.zip` dosyasını indir.
2. Kalıcı bir klasöre çıkar, örneğin Belgeler'in içine.
3. `app\CanliDuvar.exe` dosyasını çalıştır. .NET zip'in içinde, ayrıca kurman gerekmez.

Uygulama imzalı olmadığı için Windows SmartScreen ilk açılışta uyarabilir.

## Başlatma

- Masaüstündeki ya da Başlat menüsündeki **Canlı Duvar** kısayoluna tıkla. Ana pencere açılır:
  - **Kütüphane:** Duvar kâğıtları önizlemeli kartlar halinde. Tıkla, uygulansın. Arama ve tür filtresi var.
    Kartın "⋯" menüsünden klasörde gösterebilir ya da silebilirsin (silinenler geri dönüşüm kutusuna gider).
  - **Ayarlar:** Otomatik duraklatma, değiştirme modu, FPS sınırı, kalite, görünüm, video sesi, Windows açılışında başlatma.
  - Sol alttaki durum satırı ne oynadığını ya da neden durduğunu gösterir.
- Pencereyi kapatınca uygulama tepside çalışmaya devam eder. Tepsi ikonuna **sol tık** pencereyi, **sağ tık** hızlı
  menüyü açar.
- İlk açılışta kısayollar ve **Ayarlar > Uygulamalar** kaydı sadece senin kullanıcın için oluşturulur. Yönetici izni istemez.

## Kendi duvar kâğıdını eklemek

Desteklenenler: **mp4, webm, mov, m4v** videolar, **.html** sayfalar, Shadertoy biçiminde **.glsl / .frag** shader'lar
ve `index.html` içeren klasörler.

Dosyayı **pencerenin üstüne sürükleyip bırak** ya da Kütüphane'deki **Ekle** düğmesini kullan. Masaüstündeki kısayolun
üstüne bırakmak ya da `Wallpapers` klasörüne kopyalamak da olur. Önizleme resmi ilk oynatıldığında kendiliğinden oluşur.

## Özellikler

- **Döngü:** 5 dakika ile 3 saat arası seçtiğin aralıkla, sırayla ya da karışık değişir. Sadece bazılarının dönmesi için
  kartın ⋯ menüsünden "Döngü listesine ekle" de.
- **Gece / Gündüz:** Gündüz ve gece için ayrı duvar kâğıdı ve başlangıç saati.
- **Müziğe tepki:** "Müzik Dalgası" bilgisayarda çalan sese göre hareket eder.
- **Karartma ve hız:** Karartma, masaüstü ikonlarını daha okunur yapar.
- **Kısayol tuşu:** Ayarlardan açılırsa <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>P</kbd> duraklatır ve devam ettirir.

## Performans

- **Oyundayken:** Tam ekran uygulama öndeyken duvar kâğıdı durur, 6 saniye sonra tamamen askıya alınır. Alt-tab yapınca
  ya da oyundan çıkınca devam eder.
- **Bir pencere masaüstünü kapatınca:** Duvar kâğıdı zaten görünmediği için durur.
- Bu iki kural Ayarlar'dan ayrı ayrı kapatılabilir. Pil ve boşta kalma seçenekleri de oradadır. Kilit ekranında ve
  monitör kapalıyken her zaman durur.
- **Büyük videolar:** Ekranından büyük bir video (ör. 1080p monitörde 4K) seçince arka planda, bir kereliğine ekran
  boyutunda bir kopyası çıkarılır ve o oynatılır. Orijinal dosya değişmez. Tam ekran oyun açıkken kopya çıkarılmaz.
  Ayarlar > Performans'tan kapatılabilir.
- **Ekran kartı belleği:** Askıya alınan video, çözücüsünü ve ekran kartı belleğinin çoğunu bırakır.
- Animasyonlar varsayılan olarak 30 FPS ile sınırlıdır. Bütün süreçler "normalin altı" öncelikte çalışır.

## Nasıl çalışıyor

Uygulama kendi penceresini masaüstü ikonları ile sabit duvar kâğıdının arasına yerleştirir ve WebView2 ile çizer. Kernel
sürücüsü kullanmaz, klavye ya da fare hook'u kurmaz, başka programlara enjeksiyon yapmaz. Ne zaman duracağına karar
vermek için açık pencerelerin konumunu ve başlığını okur.

Bu, tasarımın açıklamasıdır; belirli bir hile koruması hakkında garanti değildir.

## Gizlilik

- Telemetri ya da hesap yoktur, uygulamanın kendisi internete bağlanmaz. WebView2 Microsoft'un bileşenidir ve kendi
  davranışı vardır. Eklediğin bir web duvar kâğıdı da yazarı ne koyduysa onu yükleyebilir, sadece güvendiklerini ekle.
- Ses sadece müziğe tepki veren bir duvar kâğıdı oynarken okunur. Kaydedilmez, mikrofon kullanılmaz.
- `logs\canliduvar.log` bilgisayarında kalır ama duraklatmaya yol açan pencerelerin başlıklarını içerir.
  Hata bildirimine eklemeden önce içine bak.

## Kaynaktan derleme

Windows 11 (64 bit), WebView2 Runtime (Windows 11'de normalde hazır gelir) ve
[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) gerekir.

```powershell
dotnet publish src\CanliDuvar -c Release -o app
.\app\CanliDuvar.exe
```

.NET kurulumu gerektirmeyen taşınabilir zip için `tools\paket.ps1` çalıştır, zip `dist\` klasörüne yazılır.

## Kaldırma

**Ayarlar > Uygulamalar > Canlı Duvar > Kaldır.** Açılışta başlatmayı, kısayolları, uygulama kaydını ve WebView önbelleğini
siler. Duvar kâğıtların silinmez. Her şeyi silmek için ardından uygulamanın klasörünü sil.

## Lisans

[MIT](LICENSE). Kullanılan diğer bileşenler: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
