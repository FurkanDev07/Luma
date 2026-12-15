using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.Platform;
using static Luma.Ui;

namespace Luma;

internal sealed partial class MainWindow
{
    private List<Photo> source=[], visible=[];
    private readonly Dictionary<Photo,Picture> previews=new();
    private readonly DispatcherTimer motionTimer=new(), slideshowTimer=new();
    private CancellationTokenSource catalogJob=new(), pictureJob=new(), thumbJob=new();
    private bool starOnly, loading, animating, slideshow;
    private int index=-1, seconds=4;
    private Order order=Order.Name;
    private Photo? Target => index>=0 && index<visible.Count ? visible[index] : null;
    private Picture? Current => loading ? null : canvas.Item;

    private static CancellationToken Begin(ref CancellationTokenSource job)
    {
        job.Cancel();job.Dispose();job=new CancellationTokenSource();return job.Token;
    }
    private void OpenSamples()
    {
        Begin(ref catalogJob);Install(Catalog.Samples(),3);
    }
    private void OpenSampleVideo()
    {
        var samples=Catalog.Samples();int pos=samples.FindIndex(f=>f.IsVideo);
        if(pos<0){Notify("Örnek video bulunamadı.",true);return;}
        Begin(ref catalogJob);Install(samples,pos);
    }
    private async Task OpenPathsAsync(string[] paths,bool startup=false)
    {
        if (closed || paths.Length==0) return;
        StopSlideshow();
        var token=Begin(ref catalogJob);
        try
        {
            var listOrder=order;
            var result=await Task.Run(()=>Catalog.Collect(paths,listOrder,token),token);
            if(token.IsCancellationRequested || closed) return;
            if(result.Items.Count==0)
            {
                if(startup || source.Count==0) OpenSamples();
                Notify("Desteklenen bir resim veya video bulunamadı. Başka bir dosya veya klasör seçin.",true);return;
            }
            Install(result.Items,result.Start);
        }
        catch(OperationCanceledException) { }
        catch(Exception)
        {
            if(closed || token.IsCancellationRequested) return;
            if(source.Count==0) OpenSamples();
            Notify("Dosya listesi okunamadı. Klasöre erişimi kontrol edin.",true);
        }
    }
    private void Install(List<Photo> album,int selected,bool favoritesAlbum=false)
    {
        StopSlideshow();
        Begin(ref thumbJob);thumbs.Children.Clear();
        foreach(var thumb in previews.Values) thumb.Dispose();previews.Clear();
        if (!favoritesAlbum) returnAlbum = null;
        source=album;visible=source;starOnly=favoritesAlbum;
        ShowAt(selected);
    }
    private void Step(int amount)
    {
        if(visible.Count<2) return;
        ShowAt(((index+amount)%visible.Count+visible.Count)%visible.Count);
    }
    private void Jump(int direction) => ShowAt(Math.Clamp(index+direction*previewSlots,0,Math.Max(0,visible.Count-1)));

    private void ShowAt(int targetIndex)
    {
        if(closed || visible.Count==0) return;
        index=Math.Clamp(targetIndex,0,visible.Count-1);
        var file=visible[index];
        var token=Begin(ref pictureJob);
        StopVideo();
        if(file.IsVideo || canvas.VideoMode)
        {
            var previousItem=canvas.Item;canvas.Set(null,file.IsVideo);previousItem?.Dispose();
        }
        loadingText.Text=file.IsVideo ? "Video açılıyor…":"Resim yükleniyor…";
        errorTitle.Text=file.IsVideo ? "Video açılamadı":"Resim açılamadı";
        motionTimer.Stop();animating=false;slideshowTimer.Stop();
        motionToggle.IsVisible=false;loading=true;
        alert.IsVisible=busy.IsVisible=toast.IsVisible=false;
        foreach(var button in requirePhoto)button.IsEnabled=false;
        loaderTimer.Stop();loaderTimer.Start();
        if(infoOpen) {infoBody.Children.Clear();infoBody.Children.Add(Txt("Okunuyor…",13,Muted));}
        UpdateHeader();RefreshThumbs();
        if(file.IsVideo)_=LoadVideoAsync(file,token);else _=LoadSelected(file,token);
    }
    private async Task LoadSelected(Photo file,CancellationToken token)
    {
        Picture? pic=null;string? error=null;
        try { pic=await Decoder.LoadAsync(file,false,token); }
        catch(OperationCanceledException){return;}
        catch(InvalidDataException ex){error=ex.Message;}
        catch(UnauthorizedAccessException){error="Bu dosyayı okumak için erişim izni yok.";}
        catch(IOException){error="Dosyaya ulaşılamıyor. Taşınmış ya da silinmiş olabilir.";}
        catch(Exception){error=file.Extension is ".heic" or ".heif" ? "Bu HEIF dosyasının sıkıştırma türü desteklenmiyor." : "Dosya eksik, bozuk ya da desteklenmeyen bir biçimde olabilir.";}
        // Gecikmiş bir sonuç daha yeni seçimi veya sahneyi değiştiremez.
        if(token.IsCancellationRequested || closed){pic?.Dispose();return;}
        loading=false;busy.IsVisible=false;loaderTimer.Stop();
        var before=canvas.Item;
        canvas.Set(pic);before?.Dispose();
        foreach(var button in requirePhoto)button.IsEnabled=pic!=null;
        if(pic==null)
        {
            errorText.Text=error ?? "Resim okunamadı.";alert.IsVisible=true;
        }
        if(infoOpen) PopulateInfo();
        if(pic?.Motion!=null) SetAnimating(true);
        ScheduleSlide();
    }
    private void UpdateHeader()
    {
        if(Target is not { } file) return;
        Title=file.Name+" — Luma";
        fileName.Text=file.Name;
        Tip(fileName,file.Sample ? "Örnek  ·  "+file.Name : file.Location);
        movieIcon.IsVisible=file.IsVideo;
        infoHeading.Text=file.IsVideo ? "Video bilgileri":"Resim bilgileri";
        Tip(info,infoHeading.Text+"  ·  I");
        PlaybackVisibility();
        count.Text=$"{index+1} / {visible.Count}";
        fullName.Text=file.Name+"      "+count.Text;
        length.Text=file.SizeText;extension.Text=file.TypeName;
        var starred=stars.Contains(file.FavoriteKey);
        favorite.Content=new Symbol("heart",20,starred,1.85,starred ? Ink("#8CD24E") : null);
        Tip(favorite,starred?"Favorilerden çıkar  ·  H":"Favorilere ekle  ·  H");
        Highlight(favorite,starred,"fav");
        filterBadge.IsVisible=starOnly && Bounds.Width>1050;
        play.IsEnabled=playFull.IsEnabled=slideOptions.IsEnabled=visible.Count>1;
        if(!slideshow)playFull.Content=new Symbol(OnVideo?"projector":"play",17);
        UpdateNavigation();
    }
    private void UpdateNavigation()
    {
        if(canvas.HasNeighbors!=(visible.Count>1)) { canvas.HasNeighbors=visible.Count>1; canvas.Refresh(); }
        previous.IsVisible=next.IsVisible=visible.Count>1 && (!immersive || fullTools.IsVisible);
        motionToggle.IsVisible=Current?.Motion!=null && (!immersive || fullTools.IsVisible);
    }
    private void SortBy(Order value)
    {
        if(Target is not { } file) return;
        order=value;Catalog.Sort(source,order);
        visible=starOnly ? source.Where(f=>stars.Contains(f.FavoriteKey)).ToList():source;
        index=visible.IndexOf(file);UpdateHeader();RefreshThumbs();
    }
    private void ToggleStrip()
    {
        if(immersive) return;
        if(Bounds.Height<540){Notify("Şeridi göstermek için pencereyi biraz büyütün.");return;}
        stripOpen=!stripOpen;Adapt();if(stripOpen) RefreshThumbs();
    }
    private void RefreshThumbs()
    {
        var token=Begin(ref thumbJob);thumbs.Children.Clear();
        if(closed || !strip.IsVisible || visible.Count==0) return;
        int slots=Math.Min(visible.Count,Math.Max(3,previewSlots));
        int start=Math.Clamp(index-slots/2,0,visible.Count-slots);
        backPage.IsVisible=forwardPage.IsVisible=visible.Count>slots;
        backPage.IsEnabled=start>0;forwardPage.IsEnabled=start+slots<visible.Count;
        var current=visible.GetRange(start,slots);
        // Ekran dışında kalan resimlerden yalnızca küçük, sınırlı bir önbellek tut.
        if(previews.Count>52)
        {
            foreach(var key in previews.Keys.Where(k=>!current.Contains(k)).Take(previews.Count-30).ToList())
            {previews[key].Dispose();previews.Remove(key);}
        }
        for(int i=start;i<start+slots;i++)
        {
            var fi=visible[i];int dest=i;
            var img=new Image { Stretch=Stretch.UniformToFill,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch };
            RenderOptions.SetBitmapInterpolationMode(img,BitmapInterpolationMode.HighQuality);
            var place=Layout();var empty=place.Place(new Symbol(fi.IsVideo?"clapperboard":"image",20,false,1.7,Quiet));
            place.Place(img);
            TextBlock? duration=null;
            if(fi.IsVideo)
            {
                duration=Txt(fi.TypeName,10.5,Brushes.White,FontWeight.SemiBold);
                place.Place(new Border {Background=Ink("#D2161616"),CornerRadius=new CornerRadius(4),
                    Child=Row(4,new Symbol("play",9,true,1.7,Brushes.White),duration),
                    Margin=new Thickness(4),Padding=new Thickness(5,2),
                    HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom});
            }
            if(stars.Contains(fi.FavoriteKey))
            {
                var badge=place.Place(new Border {Background=Ink("#D9191919"),CornerRadius=new CornerRadius(10),
                    Child=new Symbol("heart",11,true,1.7,Ink("#AEE377")), Width=19,Height=19,Margin=new Thickness(3)});
                badge.HorizontalAlignment=HorizontalAlignment.Right;badge.VerticalAlignment=VerticalAlignment.Top;
            }
            var tile=new Border{Child=place,ClipToBounds=true,CornerRadius=new CornerRadius(6),Background=Ink("#2B2B2B"),Width=90, Height=58};
            var button=Btn(tile,fi.Name,()=>ShowAt(dest),98,66,"thumb");
            Highlight(button,dest==index,"active");thumbs.Children.Add(button);
            if(previews.TryGetValue(fi,out var thumb))ShowThumbnail(thumb,img,empty,duration);
            else _=GetThumbnail(fi,img,empty,duration,token);
        }
    }
    private static void ShowThumbnail(Picture pic,Image image,Symbol placeholder,TextBlock? duration)
    {
        image.Source=pic.Pixels;placeholder.IsVisible=false;
        if(duration!=null && pic.VideoDuration>0)duration.Text=Clock(pic.VideoDuration);
    }
    private async Task GetThumbnail(Photo item,Image target,Symbol placeholder,TextBlock? duration,CancellationToken token)
    {
        try
        {
            await Task.Delay(45,token);
            Picture thumb;
            if(!item.IsVideo)thumb=await Decoder.LoadAsync(item,true,token);
            else if(item.Sample)
            {
                using var poster=AssetLoader.Open(new Uri("avares://Luma/Assets/Demo/sunset.jpg"));
                thumb=new Picture(new Bitmap(poster),false,new()){VideoDuration=16000};
            }
            else if(item==Target)
            {
                // Seçilen video için ikinci bir oynatıcı başlatma; hazır kareyi küçült.
                while(loading)await Task.Delay(70,token);
                if(item!=Target || Current is not { } pic)return;
                var scale=Math.Min(1,224d/Math.Max(pic.Width,pic.Height));
                var size=new PixelSize(Math.Max(1,(int)(pic.Width*scale)),Math.Max(1,(int)(pic.Height*scale)));
                thumb=new Picture(PixelTools.VideoPoster((WriteableBitmap)pic.Pixels,size),false,new()) {VideoDuration=videoLength};
            }
            else thumb=await videos.PreviewAsync(item,token);
            if(token.IsCancellationRequested || closed){thumb.Dispose();return;}
            previews[item]=thumb;ShowThumbnail(thumb,target,placeholder,duration);
        }
        catch(OperationCanceledException) { }
        catch(Exception) { /* Önizleme başarısızsa dosya simgesi görünür kalır. */ }
    }
    private void ToggleMotion() { if(Current?.Motion!=null)SetAnimating(!animating); }
    private void SetAnimating(bool on)
    {
        motionTimer.Stop();var motion=Current?.Motion;
        animating=on && motion!=null;
        if(motion==null){motionToggle.IsVisible=false;return;}
        motionToggle.Content=Row(8,new Symbol(animating?"pause":"play",14,true),Txt(animating?"Duraklat":"Oynat",12.5));
        Tip(motionToggle,(animating?"Animasyonu duraklat":"Animasyonu oynat")+"  ·  Boşluk");
        UpdateNavigation();
        if(animating){motionTimer.Interval=TimeSpan.FromMilliseconds(motion.Delay);motionTimer.Start();}
    }
    private void NextFrame()
    {
        if(!animating || Current?.Motion is not { } motion || closed || WindowState==WindowState.Minimized)return;
        try
        {
            if(!motion.Advance())throw new InvalidDataException();
            canvas.InvalidateVisual();motionTimer.Interval=TimeSpan.FromMilliseconds(motion.Delay);
        }
        catch {SetAnimating(false);Notify("Animasyonun bu karesi okunamıyor.",true);}
    }
    private void ToggleInfo()
    {
        if(immersive) ToggleFull();
        infoOpen=!infoOpen;infoPanel.IsVisible=infoOpen;Highlight(info,infoOpen);
        if(infoOpen) PopulateInfo();
    }
    private void ToggleFull()
    {
        if(immersive)
        {
            immersive=false;StopSlideshow();WindowState=oldState;
            fullIdle.Stop();fullTitle.IsVisible=fullTools.IsVisible=false;stage.Cursor=null;
            top.IsVisible=true;infoPanel.IsVisible=infoOpen;
            Adapt();RefreshThumbs();UpdateNavigation();
        }
        else
        {
            oldState=WindowState;immersive=true;WindowState=WindowState.FullScreen;
            top.IsVisible=bar.IsVisible=strip.IsVisible=infoPanel.IsVisible=false;
            LayoutPlaybackBar();FullControls(true);
        }
        canvas.SetImmersive(immersive);canvas.Focus();
    }
    private void FullControls(bool show)
    {
        if(!immersive)return;
        fullTitle.IsVisible=fullTools.IsVisible=show;
        stage.Cursor=show ? null:noCursor;
        PlaybackVisibility();UpdateNavigation();fullIdle.Stop();if(show)fullIdle.Start();
    }
    private void ToggleSlideshow()
    {
        if(slideshow){StopSlideshow();FullControls(true);return;}
        if(visible.Count<2) {Notify("Slayt gösterisi için en az iki dosya açın.");return;}
        if(!immersive)ToggleFull();
        slideshow=true;
        if(OnVideo && (videoPaused || videoEnded))ToggleVideo();
        playFull.Content=new Symbol("pause",16,true);Tip(playFull,"Gösteriyi duraklat  ·  F5");
        FullControls(true);ScheduleSlide();
    }
    private void ScheduleSlide()
    {
        slideshowTimer.Stop();
        // Slayttaki bir video süre dolsa da kesilmez; son kareden sonra ilerler.
        if(!slideshow || loading || closed || (OnVideo && clip!=null)) return;
        slideshowTimer.Interval=TimeSpan.FromSeconds(seconds);slideshowTimer.Start();
    }
    private void StopSlideshow()
    {
        slideshowTimer.Stop();slideshow=false;
        playFull.Content=new Symbol(OnVideo?"projector":"play",17);Tip(playFull,"Slayt gösterisini başlat  ·  F5");
    }
    private void ReleaseAll()
    {
        closed=true;
        foreach (var timer in new[]{motionTimer,slideshowTimer,toastTimer,fullIdle,loaderTimer})timer.Stop();
        foreach (var job in new[]{catalogJob,pictureJob,thumbJob}) {job.Cancel();job.Dispose();}
        StopVideo();videos.Dispose();
        canvas.Item?.Dispose();clipboardImage?.Dispose();
        foreach (var thumb in previews.Values)thumb.Dispose();
    }
}
