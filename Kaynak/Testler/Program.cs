using System.Text;
using Luma;

// Geçici klasör dışında hiçbir dosyaya erişmez. Kişisel Favoriler.txt kullanılmaz.
string root = Directory.CreateTempSubdirectory("luma-test-").FullName;
int tests = 0;
void Check(bool ok, string label)
{
    if (!ok) throw new Exception("Başarısız: " + label);
    Console.WriteLine($"{++tests}. Geçti: {label}");
}
try
{
    string dir = Path.Combine(root, "Türkçe çığ öşü");
    var windowA = new FavoriteStore(dir);
    var windowB = new FavoriteStore(dir);
    string a = Path.Combine(root, "İç Anadolu", "gün batımı 🌅.jpg");
    string b = Path.Combine(root, "Diğer", "gün batımı 🌅.jpg");
    string file = windowA.FileName;
    Check(windowA.Load().Count == 0 && !File.Exists(file), "İlk açılışta boş liste");
    windowA.Set(a, true);
    Check(Path.GetFileName(file) == "Favoriler.txt" && File.ReadAllLines(file, Encoding.UTF8).SequenceEqual([a]),
        "Tam yol, Türkçe karakterler, boşluk ve UTF-8");
    Check(new FavoriteStore(dir).Load().SetEquals([a]), "Yeni uygulama örneğinde geri yükleme");
    windowB.Set(b, true);
    windowA.Set(a, true);
    Check(windowB.Load().SetEquals([a, b]), "Farklı klasörler, aynı ad ve yinelenen favori");
    if (OperatingSystem.IsWindows())
        Check(windowA.Set(a.ToUpperInvariant(), true).Count == 2, "Windows'ta büyük/küçük harf");
    windowA.Set(a, false);
    Check(new FavoriteStore(dir).Load().SetEquals([b]), "Kaldırma diğer pencerenin favorisini etkilemez");
    Check(File.ReadAllText(file).Contains(b), "Çevrimdışı bir konumdaki kayıt silinmez");
    windowB.Set(b, false);
    Check(File.ReadAllLines(file).Length == 0 && windowA.Load().Count == 0, "Son favoriyi kaldırma");
    const string sample = "avares://luma/Assets/Demo/cicek.png";
    windowA.Set(sample, true);
    Check(windowB.Load().Contains(sample), "Örnek koleksiyonun sabit kimliği");
    File.WriteAllLines(file, ["", a, "  ", "geçersiz", a, b], new UTF8Encoding(true));
    Check(windowA.Load().SetEquals([a,b]), "BOM, boş, göreli ve yinelenen satırlar");
    bool rejected = false;
    try { windowA.Set(a + "\n" + b, true); } catch (ArgumentException) { rejected = true; }
    Check(rejected && windowB.Load().SetEquals([a,b]), "Tek kayıt iki satıra dönüşemez");
    byte[] invalid = [0xFF, 0xFF, 0xFE, 0x81];
    File.WriteAllBytes(file, invalid);
    rejected = false;
    try { windowB.Set(b, true); } catch (DecoderFallbackException) { rejected = true; }
    Check(rejected && File.ReadAllBytes(file).SequenceEqual(invalid), "Okunamayan liste ezilmez");
    File.Delete(file);
    var names = Enumerable.Range(0,12).Select(n => Path.Combine(root, $"Fotoğraf {n}.jpg")).ToArray();
    Parallel.ForEach(names, new ParallelOptions { MaxDegreeOfParallelism=3 }, p => new FavoriteStore(dir).Set(p, true));
    Check(windowA.Load().SetEquals(names), "Eşzamanlı güncellemelerde kayıt kaybı yok");
    Check(Directory.GetFiles(dir).SequenceEqual([file]), "Yarım veya geçici dosya kalmadı");
    Console.WriteLine($"Başarılı: {tests} denetim");
}
finally { Directory.Delete(root, recursive: true); }
