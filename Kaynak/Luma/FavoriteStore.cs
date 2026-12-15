using System.Text;

namespace Luma;

/// <summary>
/// Her satır bir tam dosya yolu (örnek koleksiyonda sabit bir kaynak kimliği).
/// Başlangıçta yalnız liste okunur: çıkarılabilir ve ağ sürücülerine gidilmez.
/// </summary>
internal sealed class FavoriteStore
{
    internal static readonly StringComparer Comparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly string? directory;
    internal FavoriteStore(string? directory = null) => this.directory = directory;

    internal string Folder
    {
        get
        {
            if (directory != null) return Path.GetFullPath(directory);
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.DoNotVerify);
            if (!Path.IsPathFullyQualified(root)) throw new IOException("Kullanıcı klasörü bulunamadı.");
            return Path.Combine(root, "Luma");
        }
    }
    internal string FileName => Path.Combine(Folder, "Favoriler.txt");

    private static bool Valid(string key) => !string.IsNullOrWhiteSpace(key) &&
        key.IndexOfAny(['\r', '\n', '\0']) < 0 &&
        (Path.IsPathFullyQualified(key) || key.StartsWith("avares://luma/Assets/Demo/", StringComparison.OrdinalIgnoreCase)
            || key.Equals("avares://luma/Media/sunset.mp4", StringComparison.OrdinalIgnoreCase));

    internal HashSet<string> Load()
    {
        var items = new HashSet<string>(Comparer);
        try
        {
            using var stream = new FileStream(FileName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(stream, Utf8, detectEncodingFromByteOrderMarks: true);
            while (reader.ReadLine() is { } line)
                if (Valid(line)) items.Add(line);
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        return items;
    }

    // Aynı anda iki Luma penceresi açıksa eski bir kopya yeni kaydı ezmesin.
    // Yazma başarısız olduğunda ne geçerli dosya ne de arayüz güncellenir.
    internal HashSet<string> Set(string key, bool favorite)
    {
        if (!Valid(key)) throw new ArgumentException("Geçersiz favori yolu.", nameof(key));
        using var gate = new Mutex(false, "Luma.FavoriteStore.v1");
        try
        {
            if (!gate.WaitOne(800)) throw new IOException("Favori listesi başka bir pencerede kullanılıyor.");
        }
        catch (AbandonedMutexException) { /* Kilidin sahipliği bu iş parçacığına geçti. */ }
        try
        {
            Directory.CreateDirectory(Folder);
            var items = Load();
            if (favorite) items.Add(key); else items.Remove(key);
            string temporary = Path.Combine(Folder, $".favoriler-{Guid.NewGuid():N}.tmp");
            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    using (var writer = new StreamWriter(file, Utf8, 4096, leaveOpen: true))
                        foreach (string item in items.OrderBy(x => x, Comparer)) writer.WriteLine(item);
                    file.Flush(flushToDisk: true);
                }
                File.Move(temporary, FileName, overwrite: true);
                return items;
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        finally { gate.ReleaseMutex(); }
    }
}
