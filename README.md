<img src="docs/simge.png" align="right" width="68" height="68" alt="">

# Luma 1.2.0

**Windows 10/11 x64 · Türkçe · resim ve video görüntüleyici**

Resim ve videoları aynı albümde gezin. Görüntüyü yakınlaştırın, dosya bilgilerini inceleyin, video karesi kaydedin veya seçtiklerinizi favorilere ekleyin.

**[Windows paketini indir](releases/v1.2.0/Luma-v1.2.0-Windows-x64.zip)** · [SHA-256](releases/v1.2.0/SHA256SUMS.txt) · [Kullanım ve kısayollar](BENI%20OKU.txt) · [Derleme](Kaynak/DERLEME.txt)

![Luma arayüzü](docs/gorunum.webp)

## Başlatma

1. `releases/v1.2.0/Luma-v1.2.0-Windows-x64.zip` dosyasını kalıcı bir klasöre **tümüyle ayıklayın**.
2. **.NET 10 dahildir.** Ayrıca .NET veya bir geliştirme ortamı kurmanız gerekmez.
3. Gerekli görüntü ve LibVLC bileşenleri pakette bulunur. Ayrıca VLC kurmanız gerekmez.
4. `Luma.exe` dosyasını çalıştırın. Kod imzası yoktur.

## Varsayılan uygulama

1. Sağ üstteki dişliye tıklayın veya **… → Ayarlar** yolunu izleyin. Kısayol: `Ctrl+,`.
2. **Varsayılan uygulama → Windows’ta ayarla** düğmesine basın. Luma, yalnızca bu kullanıcının listesine eklenir.
3. Açılan Windows ekranında istediğiniz dosya türünü ve **Luma** uygulamasını seçip onaylayın. Uygulama **19 resim ve 20 video uzantısı (.jpg, .png, .webp, .mp4, .mkv vb.)** için aday olabilir.

Windows genel sayfayı açarsa **Ayarlar → Uygulamalar → Varsayılan uygulamalar** bölümünde uygulama adını veya bir uzantıyı arayın. Eski Windows 10 sürümlerinde dosya türüne göre seçin. Yenile düğmesi bu EXE ile açılan türleri denetler. EXE’yi taşıdıysanız yeni konumdan kaydı yenileyin. Önceki uygulamaya dönmek için Windows’tan onu seçin.

<details>
<summary>Ayarlar ekranını göster</summary>

![Luma ayarları](docs/ayarlar.png)

</details>

### Favorileri saklama

| İşlem | Kısayol veya konum |
|---|---|
| Ekle / çıkar | Kalp veya `H` |
| Açık albümü filtrele / albüme dön | `Ctrl+H` |
| Tüm klasörlerdeki favorileri göster | `Ctrl+Shift+H` veya **Ayarlar → Favorileri aç** |
| Kaydın bulunduğu klasörü aç | **Ayarlar → Klasörü göster** |

Kayıt: **`%LOCALAPPDATA%\Luma\Favoriler.txt`**. İlk işaretlemede oluşturulur. Her değişiklik hemen yazılır ve açılışta okunur. UTF-8 düz metinde her satır bir tam dosya yolu veya yerleşik örneğin sabit `avares://` kimliğidir. Resimler ve videolar kopyalanmaz, değiştirilmez veya silinmez.

Bir sürücü bağlı değilse o dosyalar atlanır, kayıtları korunur. Açık albümde favori yoksa `Ctrl+H` de kayıtlı listeyi açar. Dosyayı taşıdıysanız Luma pencerelerini kapatıp listedeki yolu düzeltebilirsiniz. Yedeklemek için bu metin dosyasını kopyalayın. Kişisel yollar içerdiği için dosyayı proje deposuna eklemeyin.

## Geliştirme

[Çözüm](Kaynak/Luma.sln) ve [derleme notları](Kaynak/DERLEME.txt) `Kaynak/` altındadır. Tek EXE için .NET SDK 10.0.405 yeterlidir. ZIP hazırlama betiği Python 3.10+ standart kitaplığını kullanır. Proje kökünde:

```powershell
python tools/release.py --verify  # Ekli yayın ZIP’ini ve dosyalarını doğrula
python tools/release.py           # .NET dahil; Yayin/tam
python tools/release.py --shared  # Ortak .NET; Yayin/ortak
```

Favorilerin UTF-8 kaydı, yeniden yüklenmesi, birden çok pencere, silme ve bozuk veri durumları için geçici klasördeki testleri çalıştırın. Bu işlem kendi `Favoriler.txt` dosyanızı kullanmaz.

```powershell
dotnet run --project Kaynak/Testler/FavoriTestleri.csproj -c Release
```

Bu klasör bir depo kökü olarak kullanıldığında [Windows iş akışı](.github/workflows/windows.yml) elle tetiklenebilir. İş akışı derlenmiş paketi iş çıktısı olarak verir; otomatik sürüm yayımlamaz.

## Lisanslar

Dağıtırken [Lisanslar](Lisanslar/) klasörünü ve bildirimlerini koruyun. Bileşenlerin kendi lisansları geçerlidir. Bu güncelleme ana projeye yeni bir lisans atamaz.
