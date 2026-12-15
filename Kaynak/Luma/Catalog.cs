using System.Globalization;
using Avalonia.Platform;
using ImageMagick;

namespace Luma;

internal enum Order { Name, Modified, Size }

internal sealed record Photo(string Location, string Name, long Length, DateTime? Date, bool Sample = false)
{
    public static readonly Dictionary<string, MagickFormat> Supported = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = MagickFormat.Jpeg, [".jpeg"] = MagickFormat.Jpeg, [".jfif"] = MagickFormat.Jpeg,
        [".jpe"] = MagickFormat.Jpeg, [".png"] = MagickFormat.Png, [".webp"] = MagickFormat.WebP,
        [".gif"] = MagickFormat.Gif, [".bmp"] = MagickFormat.Bmp, [".ico"] = MagickFormat.Ico,
        [".tif"] = MagickFormat.Tiff, [".tiff"] = MagickFormat.Tiff, [".avif"] = MagickFormat.Avif,
        [".heif"] = MagickFormat.Heif, [".heic"] = MagickFormat.Heic, [".jxl"] = MagickFormat.Jxl,
        [".tga"] = MagickFormat.Tga, [".psd"] = MagickFormat.Psd, [".jp2"] = MagickFormat.Jp2,
        [".qoi"] = MagickFormat.Qoi
    };
    public static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".qt", ".mkv", ".webm", ".avi", ".wmv", ".asf", ".flv",
        ".mpeg", ".mpg", ".mpe", ".ts", ".mts", ".m2ts", ".vob", ".ogv", ".3gp", ".3g2"
    };
    public static bool Supports(string ext) => Supported.ContainsKey(ext) || Videos.Contains(ext);
    public bool IsVideo => Videos.Contains(Extension);
    // Tek dosya yayınının geçici ayıklama dizini sürümden sürüme değişir.
    public string FavoriteKey => Sample && IsVideo ? "avares://luma/Media/sunset.mp4" : Location;
    public string Extension => Path.GetExtension(Name).ToLowerInvariant();
    public MagickFormat Format => Supported[Extension];
    public string TypeName => Extension[1..].ToUpperInvariant();
    public string SizeText => Length switch
    {
        <1024 => $"{Length} B", <1048576 => $"{Length / 1024d:0.#} KB",
        <1073741824 => $"{Length / 1048576d:0.##} MB", _ => $"{Length / 1073741824d:0.##} GB"
    };
    public byte[] Read()
    {
        if (IsVideo) throw new InvalidOperationException("Video, resim çözücüsüyle açılamaz.");
        using Stream stream = Sample ? AssetLoader.Open(new Uri(Location))
            : new FileStream(Location, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);
        if (stream.Length > 384L * 1024 * 1024) throw new InvalidDataException("Dosya boyutu 384 MB sınırını aşıyor.");
        if (stream.Length == 0) throw new InvalidDataException("Dosya boş.");
        var buffer = new byte[(int)stream.Length];
        stream.ReadExactly(buffer);
        return buffer;
    }
}

internal static class Catalog
{
    public static readonly StringComparer Paths = FavoriteStore.Comparer;
    private static readonly StringComparer NaturalNames = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"),
        CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    public static List<Photo> Samples()
    {
        static Photo Demo(string leaf, string name)
        {
            var uri = new Uri("avares://Luma/Assets/Demo/" + leaf);
            using var s = AssetLoader.Open(uri);
            return new Photo(uri.ToString(), name, s.Length, null, true);
        }
        List<Photo> items = [Demo("alpler.jpg", "Dağ Gölü.jpg"), Demo("cicek.png", "Çiçek.png"), Demo("kutup.webp", "Kuzey Işıkları.webp"),
                Demo("kapadokya.jpg", "Kapadokya.jpg"), Demo("ege.jpg", "Ege.jpg"), Demo("tilki.jpg", "Kızıl Tilki.jpg"),
                Demo("saturn.gif", "Satürn.gif")];
        var video = new FileInfo(Path.Combine(AppContext.BaseDirectory,"Media","sunset.mp4"));
        if (video.Exists) items.Insert(4, new Photo(video.FullName, "Gün Batımı.mp4", video.Length, null, true));
        return items;
    }

    public static List<Photo> Favorites(HashSet<string> saved, Order order, CancellationToken token)
    {
        var items = new List<Photo>();
        if (saved.Any(s => s.StartsWith("avares://", StringComparison.OrdinalIgnoreCase)))
            items.AddRange(Samples().Where(f => saved.Contains(f.FavoriteKey)));
        foreach (string path in saved)
        {
            token.ThrowIfCancellationRequested();
            // Metin dosyasındaki dizinleri, URL'leri ve desteklenmeyen türleri açmayın.
            if (!Path.IsPathFullyQualified(path) || !Photo.Supports(Path.GetExtension(path))) continue;
            try
            {
                var file = new FileInfo(path);
                if (file.Exists) items.Add(new Photo(file.FullName, file.Name, file.Length, file.LastWriteTime));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        }
        Sort(items, order);
        return items;
    }

    public static void Sort(List<Photo> items, Order order)
    {
        items.Sort((a,b) =>
        {
            int n = order switch
            {
                Order.Size => b.Length.CompareTo(a.Length),
                Order.Modified => Nullable.Compare(b.Date, a.Date),
                _ => 0
            };
            if (n == 0) n = NaturalNames.Compare(a.Name, b.Name);
            return n == 0 ? Paths.Compare(a.Location, b.Location) : n;
        });
    }

    // Yalnızca tek dosya açıldıysa aynı dizindeki komşulara da geçilebilir.
    // Birden çok yol seçildiyse albüm kullanıcının seçimiyle sınırlı kalır.
    public static (List<Photo> Items, int Start) Collect(string[] input, Order order, CancellationToken token)
    {
        var seen = new HashSet<string>(Paths);
        var files = new List<Photo>();
        string? selected = null;
        void Add(FileInfo file, bool explicitPath = false)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (!Photo.Supports(file.Extension) || !file.Exists) return;
                if (!explicitPath && (file.Name.StartsWith('.') ||
                    (file.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0)) return;
                if (seen.Add(file.FullName)) files.Add(new Photo(file.FullName, file.Name, file.Length, file.LastWriteTime));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        void Folder(DirectoryInfo dir)
        {
            try { foreach (var file in dir.EnumerateFiles()) Add(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        foreach (var item in input)
        {
            token.ThrowIfCancellationRequested();
            if (Directory.Exists(item)) Folder(new DirectoryInfo(item));
            else
            {
                var file = new FileInfo(item);
                Add(file, true);
                if (input.Length == 1 && files.Count != 0 && file.Directory is { } dir)
                {
                    selected = file.FullName;
                    Folder(dir);
                }
            }
        }
        Sort(files, order);
        return (files, selected == null ? 0 : Math.Max(0, files.FindIndex(f => Paths.Equals(f.Location, selected))));
    }
}
