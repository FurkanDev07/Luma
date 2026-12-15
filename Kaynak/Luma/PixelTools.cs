using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace Luma;

internal static class PixelTools
{
    // Ekran ölçeği ve kaydırma kaydedilmez; kopya her zaman gerçek piksel boyutundadır.
    public static SKBitmap Capture(ImageView view, bool flatten)
    {
        var pic=view.Item ?? throw new InvalidOperationException();
        var source=new SKBitmap(pic.Width,pic.Height,SKColorType.Bgra8888,SKAlphaType.Premul);
        try
        {
            pic.Pixels.CopyPixels(new PixelRect(0,0,pic.Width,pic.Height),source.GetPixels(),source.ByteCount,source.RowBytes);
            // RV32 piksellerinin dördüncü baytı saydamlık değildir. Kaydedilen ve
            // panoya alınan kare, dönüştürücüden bağımsız olarak opak olmalıdır.
            if (view.VideoMode)
            {
                var pixels=MemoryMarshal.Cast<byte,uint>(source.GetPixelSpan());
                for (int i=0;i<pixels.Length;i++) pixels[i]|=0xFF000000u;
                return source;
            }
            if (!view.HasChanges && !flatten) return source;
            var result=new SKBitmap(view.SourceWidth,view.SourceHeight,SKColorType.Bgra8888,SKAlphaType.Premul);
            using var canvas=new SKCanvas(result);
            canvas.Clear(flatten ? SKColors.White : SKColors.Transparent);
            canvas.Translate(result.Width/2f,result.Height/2f);
            if(view.Reflected) canvas.Scale(-1f,1f);
            canvas.RotateDegrees(view.Turns*90);
            canvas.DrawBitmap(source,-pic.Width/2f,-pic.Height/2f);
            canvas.Flush();source.Dispose();return result;
        }
        catch {source.Dispose();throw;}
    }
    public static Bitmap VideoPoster(WriteableBitmap pixels,PixelSize size)
    {
        using var frame=pixels.Lock();
        var info=new SKImageInfo(frame.Size.Width,frame.Size.Height,SKColorType.Bgra8888,SKAlphaType.Opaque);
        using var source=new SKPixmap(info,frame.Address,frame.RowBytes);
        using var result=new SKBitmap(size.Width,size.Height,SKColorType.Bgra8888,SKAlphaType.Opaque);
        using var target=result.PeekPixels();
        if (!source.ScalePixels(target,new SKSamplingOptions(SKFilterMode.Linear)))throw new InvalidDataException();
        return new Bitmap(PixelFormat.Bgra8888,AlphaFormat.Opaque,result.GetPixels(),size,new Vector(96,96),result.RowBytes);
    }
    public static Bitmap ToBitmap(SKBitmap pixels) => new(PixelFormat.Bgra8888,AlphaFormat.Premul,
        pixels.GetPixels(),new PixelSize(pixels.Width,pixels.Height),new Vector(96,96),pixels.RowBytes);

    public static void Save(SKBitmap pixels, string path, SKEncodedImageFormat format)
    {
        var temp=Path.Combine(Path.GetDirectoryName(path)!,"."+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            using var image=SKImage.FromBitmap(pixels);
            using var encoded=image.Encode(format,95) ?? throw new IOException("Görüntü kodlanamadı.");
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) encoded.SaveTo(stream);
            File.Move(temp,path,true);
        }
        finally { try {if(File.Exists(temp)) File.Delete(temp);} catch(IOException) { } }
    }

    // Farklı boyutlardaki resimlerden benzer sayıda opak örnek alır.
    public static string[] Palette(Bitmap source)
    {
        if(source is not WriteableBitmap data) return [];
        List<int[]> points = [];
        using(var lease=data.Lock())
        {
            int sx=Math.Max(1,lease.Size.Width/48), sy=Math.Max(1,lease.Size.Height/36);
            for(int y=sy/2;y<lease.Size.Height;y+=sy)
                for(int x=sx/2;x<lease.Size.Width;x+=sx)
                {
                    uint p=(uint)Marshal.ReadInt32(lease.Address, y*lease.RowBytes + x*4);
                    if ((p>>24)<240) continue;
                    points.Add([(byte)(p>>16),(byte)(p>>8),(byte)p]);
                }
        }
        if(points.Count==0) return [];
        static int Distance(int[] a,int[] b) { int r=a[0]-b[0],g=a[1]-b[1],b1=a[2]-b[2];return r*r+g*g+b1*b1; }
        var centers = new List<int[]> { points[points.Count/2] };
        while(centers.Count < 6)
        {
            int best=-1;int[]? choice=null;
            foreach(var p in points)
            {
                int dist=int.MaxValue;foreach(var c in centers) dist=Math.Min(dist,Distance(p,c));
                if(dist>best) {best=dist;choice=p;}
            }
            if(best<170 || choice==null) break;
            centers.Add(choice);
        }
        for(int pass=0;pass<8;pass++)
        {
            int[,] sums=new int[centers.Count,4];
            foreach(var p in points)
            {
                int cost=int.MaxValue,id=0;
                for(int i=0;i<centers.Count;i++) {int di=Distance(centers[i],p);if(di<cost){cost=di;id=i;}}
                for(int col=0;col<3;col++) sums[id,col]+=p[col];sums[id,3]++;
            }
            for(int i=0;i<centers.Count;i++) if(sums[i,3]>0)
                centers[i]=[sums[i,0]/sums[i,3],sums[i,1]/sums[i,3],sums[i,2]/sums[i,3]];
        }
        return centers.OrderBy(p=>p[0]*3+p[1]*6+p[2]).Select(p=>$"#{p[0]:X2}{p[1]:X2}{p[2]:X2}").ToArray();
    }
}
