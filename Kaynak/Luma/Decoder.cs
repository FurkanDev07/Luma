using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using ImageMagick;
using SkiaSharp;

namespace Luma;

internal sealed class Picture(Bitmap pixels, bool alpha, Dictionary<string,string> tags, Motion? motion = null) : IDisposable
{
    public readonly Bitmap Pixels = pixels;
    public readonly bool Alpha = alpha;
    public readonly Dictionary<string,string> Tags = tags;
    public readonly Motion? Motion = motion;
    public long VideoDuration { get; init; }
    public int Width => Pixels.PixelSize.Width;
    public int Height => Pixels.PixelSize.Height;
    public void Dispose() { Motion?.Dispose(); Pixels.Dispose(); }
}

// GIF ve hareketli WebP için karelerin tamamını belleğe açmak yerine tek bir
// tamponu günceller. Önceki kareyi geri yükleme işlemini gerektiren GIF'leri de işler.
internal sealed class Motion(SKCodec codec, WriteableBitmap image) : IDisposable
{
    private readonly SKCodecFrameInfo[] frames = codec.FrameInfo;
    private readonly SKImageInfo info = new(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
    public int Index { get; private set; } = -1;
    public int Count => frames.Length;
    public int Delay => frames[Index].Duration < 11 ? 90 : Math.Clamp(frames[Index].Duration, 16, 60000);

    public bool Advance()
    {
        int next = (Index + 1) % frames.Length;
        int prior = next > 0 && frames[next].RequiredFrame >= 0 &&
            frames[Index].DisposalMethod != SKCodecAnimationDisposalMethod.RestorePrevious ? Index : -1;
        using var output = image.Lock();
        var result = codec.GetPixels(info, output.Address, output.RowBytes, new SKCodecOptions(next, prior));
        if (result != SKCodecResult.Success && prior != -1)
            result = codec.GetPixels(info, output.Address, output.RowBytes, new SKCodecOptions(next));
        if (result != SKCodecResult.Success) return false;
        Index = next;
        return true;
    }
    public void Dispose() => codec.Dispose();
}

internal static class Decoder
{
    private static readonly Vector Dpi = new(96,96);
    private static readonly SemaphoreSlim LargeWork = new(1);
    private static readonly SemaphoreSlim ThumbWork = new(2);
    static Decoder()
    {
        ResourceLimits.Thread = 2;
        ResourceLimits.Memory = 512UL << 20;
        ResourceLimits.Disk = 384UL << 20;
        ResourceLimits.Width = ResourceLimits.Height = 65535;
        ResourceLimits.MaxProfileSize = 32UL << 20;
        ResourceLimits.ListLength = 4096;
    }

    public static async Task<Picture> LoadAsync(Photo file, bool thumb, CancellationToken token)
    {
        var gate = thumb ? ThumbWork : LargeWork;
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Decode(file, thumb, token), token).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    private static Picture Decode(Photo file, bool thumb, CancellationToken token)
    {
        if (thumb && file.Length > 96L * 1024 * 1024) throw new InvalidDataException();
        var data = file.Read();
        token.ThrowIfCancellationRequested();
        // Sabit biçim ve bayt dizisi: resim çözücüye yol, URL ya da komut iletilmez.
        var options = new MagickReadSettings { Format = file.Format, FrameIndex = 0, FrameCount = 1 };
        if (thumb && file.Format == MagickFormat.Jpeg) options.SetDefine(MagickFormat.Jpeg, "size", "256x200");
        var header = new MagickImageInfo(data, options);
        long area = (long)header.Width * header.Height;
        if (area == 0 || area > 80_000_000) throw new InvalidDataException("Görüntü 80 megapiksel sınırını aşıyor veya boyutu geçersiz.");
        if (thumb && area > 35_000_000) throw new InvalidDataException();
        token.ThrowIfCancellationRequested();
        if (!thumb && area <= 16_000_000 && file.Format is MagickFormat.Gif or MagickFormat.WebP)
        {
            var codec = SKCodec.Create(new MemoryStream(data, false));
            if (codec != null)
            {
                WriteableBitmap? frame = null;
                try
                {
                    if (codec.FrameCount > 1 && (long)codec.Info.Width * codec.Info.Height <= 16_000_000)
                    {
                        frame = NewFrame(codec.Info.Width, codec.Info.Height);
                        var motion = new Motion(codec, frame);
                        if (motion.Count > 1 && motion.Advance())
                            return new Picture(frame, codec.Info.AlphaType != SKAlphaType.Opaque, new(), motion);
                    }
                }
                catch (Exception) { /* Animasyon okunamıyorsa durağan ilk kareyi dene. */ }
                frame?.Dispose();
                codec.Dispose();
            }
        }
        if (file.Format == MagickFormat.Ico) options.FrameIndex = BestIcon(data);
        using var src = new MagickImage(data, options);
        token.ThrowIfCancellationRequested();
        var tags = thumb ? new Dictionary<string,string>() : GetTags(src);
        src.AutoOrient();
        if (thumb && Math.Max(src.Width, src.Height) > 244) src.Thumbnail(244, 200);
        try
        {
            if (src.HasProfile("icc")) src.TransformColorSpace(ColorProfiles.SRGB);
        }
        catch (MagickException) { }
        if (src.ColorSpace is not (ColorSpace.sRGB or ColorSpace.Gray)) src.ColorSpace = ColorSpace.sRGB;
        bool alpha = src.HasAlpha;
        using var pixels = src.GetPixels();
        var raw = pixels.ToByteArray(PixelMapping.BGRA) ?? throw new InvalidDataException("Pikseller okunamadı.");
        token.ThrowIfCancellationRequested();
        if (alpha) Premultiply(raw);
        int width = (int)src.Width, height = (int)src.Height;
        var output = NewFrame(width, height);
        using (var dest = output.Lock())
        {
            if (dest.RowBytes == width*4) Marshal.Copy(raw,0,dest.Address,raw.Length);
            else for(int y=0;y<height;y++) Marshal.Copy(raw,y*width*4,dest.Address + y*dest.RowBytes,width*4);
        }
        return new Picture(output,alpha,tags);
    }

    private static uint BestIcon(byte[] data)
    {
        if (data.Length < 22) return 0;
        int count = Math.Min((int)BitConverter.ToUInt16(data,4), (data.Length-6)/16);
        uint index = 0; int best = 0;
        for(int i=0;i<count;i++)
        {
            int pos=6+i*16;
            int w = data[pos] == 0 ? 256 : data[pos], h = data[pos+1] == 0 ? 256 : data[pos+1];
            if (w*h>best) { best=w*h; index=(uint)i; }
        }
        return index;
    }
    private static void Premultiply(byte[] raw)
    {
        for(int i=0;i<raw.Length;i+=4)
        {
            int a=raw[i+3];
            if(a==255) continue;
            raw[i]=(byte)((raw[i]*a+127)/255);
            raw[i+1]=(byte)((raw[i+1]*a+127)/255);
            raw[i+2]=(byte)((raw[i+2]*a+127)/255);
        }
    }
    private static WriteableBitmap NewFrame(int width,int height) =>
        new(new PixelSize(width,height), Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);

    private static Dictionary<string,string> GetTags(MagickImage img)
    {
        Dictionary<string,string> result = new();
        try
        {
            if (!img.HasProfile("exif")) return result;
            string Ex(string key) => (img.GetAttribute("exif:"+key) ?? "").Trim().TrimEnd('\0');
            void Set(string k,string v) { if(!string.IsNullOrWhiteSpace(v) && v.Length<140) result[k]=v; }
            double Number(string key)
            {
                string[] parts=Ex(key).Split('/');
                if(!double.TryParse(parts[0],System.Globalization.CultureInfo.InvariantCulture,out double n)) return 0;
                if(parts.Length>1 && double.TryParse(parts[1],System.Globalization.CultureInfo.InvariantCulture,out double d) && d>0) n/=d;
                return double.IsFinite(n) && n>0 ? n : 0;
            }
            string Value(string key, string suffix="")
            {
                double n=Number(key);
                return n>0 ? $"{n:0.##}{suffix}" : "";
            }
            var make=Ex("Make");var model=Ex("Model");
            Set("Kamera",model.StartsWith(make,StringComparison.OrdinalIgnoreCase) ? model : (make+" "+model).Trim());
            Set("Lens",Ex("LensModel"));
            var date=Ex("DateTimeOriginal");
            Set("Çekim",DateTime.TryParseExact(date,"yyyy:MM:dd HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,out var when) ? when.ToString("dd.MM.yyyy HH:mm") : date);
            Set("Odak uzaklığı",Value("FocalLength"," mm"));Set("ISO",Ex("PhotographicSensitivity") is {Length:>0} iso ? iso : Ex("ISOSpeedRatings"));
            var f=Value("FNumber");if(f!="")Set("Diyafram","ƒ/"+f);
            var exp=Number("ExposureTime");
            if(exp>0)Set("Pozlama",exp<.5?$"1/{Math.Round(1/exp):0} sn":$"{exp:0.###} sn");
        }
        catch(MagickException) { }
        return result;
    }
}
