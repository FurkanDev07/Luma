using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using LibVLCSharp.Shared;

namespace Luma;

// Kaynak çözünürlüğü ile gösterim boyutunu ayrı tut. Bazı kamera dosyalarında
// yön etiketi bulunur; MPEG-TS gibi kapsayıcılarda boyut ilk karede belli olur.
internal record VideoInfo(int Width, int Height, double PixelRatio, double Fps, string Codec,
    bool HasSound, string AudioCodec, uint Channels, uint Hz, long Duration)
{
    private static string CodecName(MediaTrack track)
    {
        string name = Encoding.ASCII.GetString(BitConverter.GetBytes(track.Codec)).Trim(' ', '\0').ToUpperInvariant();
        return name switch
        {
            "H264" or "AVC1" => "H.264 / AVC", "HEVC" or "HVC1" or "HEV1" => "H.265 / HEVC",
            "VP80" => "VP8", "VP90" => "VP9", "AV01" => "AV1", "MP4V" => "MPEG-4",
            "MPGV" => "MPEG Video", "MP2V" => "MPEG-2", "MPGA" => "MPEG Audio",
            "MP4A" => "AAC", "A52" => "AC-3", "EAC3" => "E-AC-3",
            "VORB" => "Vorbis", "OPUS" => "Opus", "THEO" => "Theora",
            _ => name.Length > 0 && name.All(c => c is >= ' ' and <= '~') ? name : "—"
        };
    }

    public static VideoInfo Read(Media media)
    {
        var tracks = media.Tracks;
        var video = tracks.FirstOrDefault(t => t.TrackType == TrackType.Video);
        var audio = tracks.FirstOrDefault(t => t.TrackType == TrackType.Audio);
        if (video.TrackType != TrackType.Video)
            throw new InvalidDataException("Oynatılabilir bir video kanalı bulunamadı. Dosya bozuk veya biçimi desteklenmiyor olabilir.");
        var v = video.Data.Video;
        var a = audio.Data.Audio;
        if (v.Width > 65535 || v.Height > 65535 || (long)v.Width * v.Height > 80_000_000)
            throw new InvalidDataException("Bu videonun kare boyutu çok büyük.");
        int width = (int)v.Width, height = (int)v.Height;
        double ratio = v.SarNum > 0 && v.SarDen > 0 ? (double)v.SarNum/v.SarDen : 1;
        if (ratio is < .1 or > 10 || Math.Abs(ratio-1)<.002) ratio=1;
        if (v.Orientation is VideoOrientation.LeftTop or VideoOrientation.LeftBottom or
            VideoOrientation.RightTop or VideoOrientation.RightBottom)
        {
            (width,height) = (height,width);
            ratio = 1 / ratio;
        }
        return new VideoInfo(width, height, ratio, v.FrameRateDen==0 ? 0 : (double)v.FrameRateNum/v.FrameRateDen,
            CodecName(video), tracks.Any(t => t.TrackType==TrackType.Audio), CodecName(audio),
            a.Channels, a.Rate, Math.Max(0,media.Duration));
    }

    public PixelSize FrameSize(uint codedWidth, uint codedHeight, bool preview)
    {
        double w = Width > 0 ? Width : codedWidth, h = Height > 0 ? Height : codedHeight;
        if (w <= 0 || h <= 0) throw new InvalidDataException();
        w *= PixelRatio;
        // Arayüze aktarılan kare en fazla 4K büyüklüğündedir. Tüm dosya asla belleğe alınmaz.
        double maxEdge = preview ? 224 : 4096;
        double maxPixels = preview ? 224*224 : 3840*2160;
        double scale = Math.Min(1,Math.Min(maxEdge / Math.Max(w,h),Math.Sqrt(maxPixels/(w*h))));
        static int Even(double n) => Math.Max(2,(int)Math.Round(n/2)*2);
        return new PixelSize(Even(w*scale),Even(h*scale));
    }
}

// LibVLC'nin vmem çıkışı ile Avalonia arasında iki adet 32 bayta hizalı tampon.
// Çözücü hiçbir zaman arayüzü çağırmaz; ekranda bekleyen eski kareler kuyruk oluşturmaz.
internal sealed class FrameStore(VideoInfo info, bool preview) : IDisposable
{
    private readonly object sync = new();
    private readonly ManualResetEventSlim first = new();
    private nint memory, front, back;
    private int pitch, lines;
    private volatile bool fresh;
    public bool Fresh => fresh;
    public PixelSize Size { get; private set; }
    public bool WaitForFrame(CancellationToken token) => first.Wait(2800,token);

    public void Attach(MediaPlayer player)
    {
        player.SetVideoCallbacks(Lock,null,Display);
        player.SetVideoFormatCallbacks(Format,null);
    }
    private uint Format(ref nint opaque,nint chroma,ref uint w,ref uint h,ref uint pitches,ref uint rowCount)
    {
        try
        {
            lock (sync)
            {
                // Sabit çıktı alanı: yeniden başlatmada veya akış biçimi değişince de geçerli.
                if (memory == 0)
                {
                    Size = info.FrameSize(w,h,preview);
                    pitch = (Size.Width*4+31) & ~31;
                    lines = (Size.Height+31) & ~31;
                    int bytes = checked(pitch*lines);
                    memory = Marshal.AllocHGlobal(checked(2*bytes+31));
                    front = (memory+31) & ~(nint)31;
                    back = front+bytes;
                }
                Marshal.WriteInt32(chroma,0x32335652); // RV32, little-endian B G R X
                w=(uint)Size.Width;h=(uint)Size.Height;pitches=(uint)pitch;rowCount=(uint)lines;
                return 1;
            }
        }
        catch { return 0; } // Yerel geri çağrının dışına yönetilen istisna geçmez.
    }
    private nint Lock(nint opaque, nint planes)
    {
        lock (sync)
        {
            Marshal.WriteIntPtr(planes,back);
            return back;
        }
    }
    private void Display(nint opaque,nint frame)
    {
        lock (sync)
        {
            if (frame!=back) return;
            (front,back) = (back,front);
            fresh = true;
            if (!first.IsSet) first.Set();
        }
    }
    public WriteableBitmap CreateBitmap() => new(Size,new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Opaque);
    public unsafe void CopyTo(WriteableBitmap image)
    {
        using var target=image.Lock();
        lock (sync)
        {
            if (memory==0 || !fresh) return;
            if (target.Size!=Size || target.RowBytes<Size.Width*4) throw new InvalidDataException();
            int width=Size.Width*4;
            if (pitch==target.RowBytes && pitch==width)
                Buffer.MemoryCopy((void*)front,(void*)target.Address,pitch*Size.Height,pitch*Size.Height);
            else for (int y=0;y<Size.Height;y++)
                Buffer.MemoryCopy((void*)(front+y*pitch),(void*)(target.Address+y*target.RowBytes),target.RowBytes,width);
            fresh=false;
        }
    }
    public void Dispose()
    {
        // Yalnızca Stop ve MediaPlayer.Dispose döndükten sonra.
        lock (sync)
        {
            if (memory!=0) Marshal.FreeHGlobal(memory);
            memory=front=back=0;fresh=false;
            first.Dispose();
        }
    }
}

internal sealed class VideoClip : IDisposable
{
    public VideoInfo Info { get; }
    public FrameStore Frames { get; }
    public MediaPlayer Player { get; }
    private readonly Action release;
    private int disposed;
    internal VideoClip(Media media,bool preview,Action done)
    {
        Info=VideoInfo.Read(media);
        release=done;
        if (preview)
        {
            media.AddOption(":no-audio");
            if (Info.Width>0 && Info.Duration>1700)
                media.AddOption(":start-time="+Math.Min(3,Info.Duration/12000d).ToString("0.###",CultureInfo.InvariantCulture));
        }
        Frames=new FrameStore(Info,preview);
        Player=new MediaPlayer(media){ EnableHardwareDecoding=false };
        try { Frames.Attach(Player); }
        catch { Player.Dispose();Frames.Dispose();throw; }
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed,1)!=0) return;
        try { Player.Stop(); }
        finally { Player.Dispose();Frames.Dispose();release(); }
    }
}

// Görüntüleyici ilk video açılana kadar LibVLC'ye ihtiyaç duymaz. Önizleme
// kuyruğu ayrı ve tek işliktir. Yeni bir seçim önceki sesi ve kareleri devralmaz.
internal sealed class VideoEngine : IDisposable
{
    private readonly Lazy<LibVLC> runtime = new(Initialize,LazyThreadSafetyMode.ExecutionAndPublication);
    private readonly SemaphoreSlim mainWork=new(1,1), thumbWork=new(1,1);
    private readonly object lifetime=new();
    private int users;
    private bool closing;

    private static LibVLC Initialize()
    {
        if (OperatingSystem.IsWindows())
        {
            string root=Path.Combine(AppContext.BaseDirectory,"libvlc","win-x64");
            if (!File.Exists(Path.Combine(root,"libvlc.dll")) ||
                !File.Exists(Path.Combine(root,"plugins","video_output","libvmem_plugin.dll")))
                throw new DllNotFoundException();
            Environment.SetEnvironmentVariable("VLC_PLUGIN_PATH",null);
            Core.Initialize(root);
        }
        else Core.Initialize();
        return new LibVLC("--ignore-config","--no-video-title-show","--no-osd","--no-spu",
            "--no-sub-autodetect-file","--no-snapshot-preview","--no-plugins-cache","--avcodec-hw=none","--quiet");
    }

    private VideoClip Prepare(Photo file,bool preview,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!file.IsVideo || !File.Exists(file.Location)) throw new FileNotFoundException();
        if (file.Length==0) throw new InvalidDataException("Bu video dosyası boş.");
        lock (lifetime)
        {
            if (closing) throw new OperationCanceledException();
            users++;
        }
        try
        {
            // FromPath, # / % ve Türkçe karakterleri olan yerel yolları da doğru işler.
            using var media=new Media(runtime.Value,file.Location,FromType.FromPath);
            // Parse sonucu yerel bir iş parçacığından gelebilir. Orada oynatma/durdurma
            // yapmamak için kısa, sınırlı beklemeyi yalnızca arka plan işçisi yapar.
            int timeout=preview ? 1800 : 5000;
            media.Parse(MediaParseOptions.ParseLocal,timeout,token).GetAwaiter().GetResult();
            token.ThrowIfCancellationRequested();
            // Bazı MPEG/VOB/TS dosyalarında birincil demuxer başlıkta boyut ya da
            // kanal bilgisi vermez. Bu durumda LibVLC'nin ikinci yerel okuyucusunu dene.
            static bool HasSize(Media part)=>part.Tracks.Any(t=>t.TrackType==TrackType.Video &&
                t.Data.Video.Width!=0 && t.Data.Video.Height!=0);
            if(file.Length>1024 && !HasSize(media))
            {
                using var other=new Media(runtime.Value,file.Location,FromType.FromPath);
                other.AddOption(":demux=avformat");
                other.Parse(MediaParseOptions.ParseLocal,timeout,token).GetAwaiter().GetResult();
                token.ThrowIfCancellationRequested();
                if(HasSize(other)) return new VideoClip(other,preview,Release);
            }
            return new VideoClip(media,preview,Release);
        }
        catch { Release();throw; }
    }
    public async Task<VideoClip> OpenAsync(Photo file,CancellationToken token)
    {
        await mainWork.WaitAsync(token).ConfigureAwait(false);
        try { return await Task.Run(()=>Prepare(file,false,token),token).ConfigureAwait(false); }
        finally {mainWork.Release();}
    }
    public async Task<Picture> PreviewAsync(Photo file,CancellationToken token)
    {
        await thumbWork.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(()=>
            {
                using var clip=Prepare(file,true,token);
                token.ThrowIfCancellationRequested();
                if(!clip.Player.Play() || !clip.Frames.WaitForFrame(token)) throw new InvalidDataException();
                token.ThrowIfCancellationRequested();
                var bitmap=clip.Frames.CreateBitmap();
                try { clip.Frames.CopyTo(bitmap);return new Picture(bitmap,false,new()){VideoDuration=clip.Info.Duration}; }
                catch { bitmap.Dispose();throw; }
            },token).ConfigureAwait(false);
        }
        finally { thumbWork.Release(); }
    }
    private void Release()
    {
        lock(lifetime)
        {
            users--;
            if(closing && users==0 && runtime.IsValueCreated) runtime.Value.Dispose();
        }
    }
    public void Dispose()
    {
        lock(lifetime)
        {
            if(closing)return;
            closing=true;
            if(users==0 && runtime.IsValueCreated)runtime.Value.Dispose();
        }
    }
}
