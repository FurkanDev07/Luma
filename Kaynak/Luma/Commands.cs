using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using SkiaSharp;

namespace Luma;

internal sealed partial class MainWindow
{
    private Bitmap? clipboardImage;
    private bool dialogOpen;
    private static readonly FilePickerFileType Pictures = new("Resimler") { Patterns=Photo.Supported.Keys.Select(ext=>"*"+ext).ToArray() };

    private static readonly FilePickerFileType Videos = new("Videolar") { Patterns=Photo.Videos.Select(e=>"*"+e).ToArray() };
    private static readonly FilePickerFileType MediaFiles = new("Resimler ve videolar")
        { Patterns=Photo.Supported.Keys.Concat(Photo.Videos).Select(e=>"*"+e).ToArray() };

    private async Task ChooseFilesAsync(bool videoOnly=false)
    {
        if(dialogOpen)return;
        dialogOpen=true;StopSlideshow();
        try
        {
            var picked=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title=videoOnly?"Video aç":"Resim veya video aç",AllowMultiple=true,
                FileTypeFilter=videoOnly ? [Videos,MediaFiles,FilePickerFileTypes.All] : [MediaFiles,Pictures,Videos,FilePickerFileTypes.All]
            });
            string[] paths=LocalPaths(picked);
            foreach(var f in picked)f.Dispose();
            if(paths.Length>0) await OpenPathsAsync(paths);
        }
        catch(Exception){Notify("Dosya seçici açılamadı. Dosyayı pencereye sürükleyebilirsiniz.",true);}
        finally {dialogOpen=false;}
    }
    private async Task ChooseFolderAsync()
    {
        if(dialogOpen)return;
        dialogOpen=true;StopSlideshow();
        try
        {
            var picked=await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {Title="Resim veya video klasörünü seçin",AllowMultiple=false});
            string[] paths=LocalPaths(picked);
            foreach(var f in picked)f.Dispose();
            if(paths.Length>0) await OpenPathsAsync(paths);
        }
        catch(Exception){Notify("Klasör seçici açılamadı. Klasörü pencereye sürükleyebilirsiniz.",true);}
        finally {dialogOpen=false;}
    }
    private static string[] LocalPaths(IEnumerable<IStorageItem> files) => files.Select(f=>f.TryGetLocalPath())
        .OfType<string>().Where(x=>!string.IsNullOrWhiteSpace(x)).ToArray();
    private void DragOver(object? sender,DragEventArgs e)
    {
        bool allowed=!dialogOpen && e.DataTransfer.Formats.Contains(DataFormat.File);
        e.DragEffects=allowed?DragDropEffects.Copy:DragDropEffects.None;
        dropLayer.IsVisible=allowed;e.Handled=true;
    }
    private async void Dropped(object? sender,DragEventArgs e)
    {
        dropLayer.IsVisible=false;e.Handled=true;
        if(dialogOpen)return;
        try
        {
            var files=e.DataTransfer.TryGetFiles();
            if(files==null || files.Length==0)return;
            HideHelp();await OpenPathsAsync(LocalPaths(files));
        }
        catch(Exception){Notify("Bu öğeler açılamadı. Yerel bir resim, video veya klasör seçin.",true);}
    }
    private void Reveal()
    {
        if(Target is not {Sample:false} file)return;
        try
        {
            if(OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo("explorer.exe", "/select,\""+file.Location+"\""){UseShellExecute=false});
            else Process.Start(new ProcessStartInfo(Path.GetDirectoryName(file.Location)!){UseShellExecute=true});
        }
        catch{Notify("Klasör açılamadı.",true);}
    }
    private async Task CopyAsync()
    {
        if(Current==null || Clipboard==null)return;
        try
        {
            using var capture=PixelTools.Capture(canvas,false);
            var fresh=PixelTools.ToBitmap(capture);
            try { await Clipboard.SetBitmapAsync(fresh); }
            catch {fresh.Dispose();throw;}
            clipboardImage?.Dispose();clipboardImage=fresh;Notify(OnVideo ? "Video karesi panoya kopyalandı.":"Resim panoya kopyalandı.");
        }
        catch {Notify("Resim panoya kopyalanamadı.",true);}
    }
    private async Task SaveAsAsync()
    {
        if(dialogOpen || Current is not { } pic || Target is not { } file)return;
        dialogOpen=true;StopSlideshow();
        bool moving=animating,resume=VideoPlaying;
        if(moving) SetAnimating(false);
        if(resume) ToggleVideo();
        try
        {
            // İletişim kutusundayken zaman çizelgesi değişse bile istenen kare korunur.
            using var frozen=OnVideo ? PixelTools.Capture(canvas,false) : null;
            var options=new FilePickerSaveOptions
            {
                Title=OnVideo || pic.Motion!=null ? "Geçerli kareyi kaydet" : "Kopyasını kaydet",
                SuggestedFileName=Path.GetFileNameWithoutExtension(file.Name)+(OnVideo?"-kare-"+Clock(videoPosition).Replace(':','-'):"-kopya"),DefaultExtension="png",ShowOverwritePrompt=true,
                FileTypeChoices=[new FilePickerFileType("PNG resmi"){Patterns=["*.png"]},
                    new FilePickerFileType("JPEG resmi"){Patterns=["*.jpg","*.jpeg"]},new FilePickerFileType("WebP resmi"){Patterns=["*.webp"]}]
            };
            using var picked=await StorageProvider.SaveFilePickerAsync(options);
            if(picked?.TryGetLocalPath() is not { } where || closed || pic!=Current)return;
            if(!file.Sample && Catalog.Paths.Equals(Path.GetFullPath(where),file.Location))
                {Notify("Özgün dosyayı korumak için farklı bir ad seçin.",true);return;}
            SKEncodedImageFormat? type=Path.GetExtension(where).ToLowerInvariant() switch
            {
                ".png"=>SKEncodedImageFormat.Png,".jpg" or ".jpeg"=>SKEncodedImageFormat.Jpeg,".webp"=>SKEncodedImageFormat.Webp,_=>null
            };
            if(type==null){Notify("Dosya adında .png, .jpg veya .webp uzantısı kullanın.",true);return;}
            using var capture=frozen==null ? PixelTools.Capture(canvas,type==SKEncodedImageFormat.Jpeg) : null;
            await Task.Run(()=>PixelTools.Save(frozen ?? capture!,where,type.Value));
            Notify("Kaydedildi: "+Path.GetFileName(where));
        }
        catch(Exception){Notify("Resim kaydedilemedi. Klasörü ve dosya izinlerini kontrol edin.",true);}
        finally
        {
            dialogOpen=false;
            if(moving && !closed && Current==pic)SetAnimating(true);
            if(resume && !closed && Current==pic && videoPaused)ToggleVideo();
        }
    }
    private static MenuItem Menu(string text,string icon,Action act,string? key=null,bool enabled=true)
    {
        var item=new MenuItem{Header=text,Icon=new Symbol(icon,16),IsEnabled=enabled};
        if(key!=null)item.InputGesture=key switch
        {
            "Ctrl+0" => new KeyGesture(Key.D0,KeyModifiers.Control),
            "Ctrl+," => new KeyGesture(Key.OemComma,KeyModifiers.Control),
            _ => KeyGesture.Parse(key)
        };
        item.Click+=(_,_)=>act();return item;
    }
    private static void Popup(Control anchor,PlacementMode where,params Control[] items)
    {
        var menu=new ContextMenu {Placement=where,PlacementTarget=anchor,MinWidth=222,VerticalOffset=where==PlacementMode.Top? -5:5};
        foreach(var row in items)menu.Items.Add(row);
        menu.Open(anchor);
    }
    private void OpenMenu() => Popup(openArrow,PlacementMode.BottomEdgeAlignedLeft,
        Menu("Resim veya video aç…","images",()=>_=ChooseFilesAsync(),"Ctrl+O"),
        Menu("Video aç…","film",()=>_=ChooseFilesAsync(true)),
        Menu("Klasör aç…","folder-open",()=>_=ChooseFolderAsync(),"Ctrl+Shift+O"),new Separator(),
        Menu("Örnek koleksiyon","images",OpenSamples),
        Menu("Örnek videoyu oynat","play",OpenSampleVideo));
    private void MainMenu()
    {
        var sort=new MenuItem{Header="Sırala",Icon=new Symbol("list-ordered",16)};
        foreach(var (mode,label) in new[]{(Order.Name,"Ada göre"),(Order.Modified,"En yeni önce"),(Order.Size,"En büyük önce")})
            sort.Items.Add(Menu(label,mode==order?"check":"arrow-up-down",()=>SortBy(mode)));
        Popup(more,PlacementMode.BottomEdgeAlignedRight,
            Menu("Klasör aç…","folder-open",()=>_=ChooseFolderAsync(),"Ctrl+Shift+O"),
            Menu("Klasörde göster","folder",Reveal,"Ctrl+E",Target?.Sample==false),new Separator(),
            Menu(OnVideo || Current?.Motion!=null?"Kareyi kaydet…":"Kopyasını kaydet…","save",()=>_=SaveAsAsync(),"Ctrl+S",Current!=null),
            Menu(OnVideo?"Kareyi kopyala":"Resmi kopyala","copy",()=>_=CopyAsync(),"Ctrl+C",Current!=null),
            OnVideo ? Menu(repeatVideo?"Yinelemeyi kapat":"Videoyu yinele","repeat",ToggleRepeat,null,clip!=null) :
                Menu("Görünümü sıfırla","rotate-ccw",canvas.Reset,"Ctrl+0",Current!=null),new Separator(),
            Menu("Tüm favorileri aç","folder-heart",()=>_=OpenFavoritesAsync(),"Ctrl+Shift+H"),
            Menu(starOnly?"Albüme dön":"Yalnızca favoriler","heart",ToggleFilter,"Ctrl+H"),sort,
            Menu("Arka planı değiştir","contrast",CycleBackdrop,"B"),new Separator(),
            Menu("Slayt gösterisi","projector",ToggleSlideshow,"F5",visible.Count>1),
            Menu("Örnek koleksiyon","images",OpenSamples), new Separator(),
            Menu("Ayarlar","settings",ShowSettings,"Ctrl+,"), Menu("Klavye kısayolları","keyboard",ShowHelp,"F1"));
    }
    private void ShowVideoMenu() => Popup(canvas,PlacementMode.Pointer,
        Menu(videoEnded?"Yeniden oynat":VideoPlaying?"Duraklat":"Oynat",VideoPlaying?"pause":"play",ToggleVideo,"Space",clip!=null),
        Menu("5 saniye geri","rewind",()=>SkipVideo(-5),"J",seekBar.IsEnabled),
        Menu("5 saniye ileri","fast-forward",()=>SkipVideo(5),"L",seekBar.IsEnabled),
        Menu(OutputLevel==0?"Sesi aç":"Sesi kapat",OutputLevel==0?"volume-2":"volume-x",ToggleMute,"M",HasSound),
        Menu(repeatVideo?"Yinelemeyi kapat":"Videoyu yinele","repeat",ToggleRepeat,null,clip!=null),new Separator(),
        Menu("Kareyi kopyala","copy",()=>_=CopyAsync(),"Ctrl+C",Current!=null),
        Menu("Kareyi kaydet…","camera",()=>_=SaveAsAsync(),"Ctrl+S",Current!=null),
        Menu("Klasörde göster","folder",Reveal,"Ctrl+E",Target?.Sample==false),new Separator(),
        Menu("Video bilgileri","info",ToggleInfo,"I"),
        Menu(immersive?"Tam ekrandan çık":"Tam ekran",immersive?"minimize":"maximize",ToggleFull,"F11"));
    private void ShowPhotoMenu() => Popup(canvas,PlacementMode.Pointer,
        Menu("Resmi kopyala","copy",()=>_=CopyAsync(),"Ctrl+C",Current!=null),
        Menu(Current?.Motion!=null?"Kareyi kaydet…":"Kopyasını kaydet…","download",()=>_=SaveAsAsync(),"Ctrl+S",Current!=null),
        Menu("Klasörde göster","folder",Reveal,"Ctrl+E",Target?.Sample==false),new Separator(),
        Menu("Gerçek boyut","scan",()=>canvas.SetZoom(1)), Menu("Pencereye sığdır","expand",canvas.Fit),
        Menu("Görünümü sıfırla","rotate-ccw",canvas.Reset,"Ctrl+0"), Menu("Resim bilgileri","info",ToggleInfo,"I"));
    private void ZoomMenu()
    {
        List<Control> items=[Menu("Pencereye sığdır","scan",canvas.Fit),new Separator()];
        foreach(int percent in new[]{25,50,75,100,150,200,400})
            items.Add(Menu("%"+percent,Math.Abs(canvas.Zoom*100-percent)<.05?"check":"zoom-in",()=>canvas.SetZoom(percent/100d)));
        Popup(zoomButton,PlacementMode.Top,items.ToArray());
    }
    private void SlideMenu() => Popup(slideOptions,PlacementMode.TopEdgeAlignedRight,
        new[]{2,3,4,5,8,10,15}.Select(s=>(Control)Menu($"{s} saniye",s==seconds?"check":"timer",()=>{seconds=s;ScheduleSlide();})).ToArray());
    private void CycleBackdrop()
    {
        canvas.SetBackdrop((canvas.Backdrop+1)%3);
        Notify(canvas.Backdrop switch{1=>"Siyah arka plan",2=>"Beyaz arka plan",_=>"Koyu arka plan · Saydamlık ızgarası"});
    }
    private void OnShortcut(object? sender,KeyEventArgs e)
    {
        bool preferencesKey = e.KeyModifiers==KeyModifiers.Control &&
            (e.Key==Key.OemComma || e.KeySymbol=="," || e.PhysicalKey==PhysicalKey.Comma);
        if (settingsPanel!=null)
        {
            if (e.Key==Key.Escape || preferencesKey)
            { HideSettings(); e.Handled=true; }
            return;
        }
        if(dialogOpen || e.KeyModifiers.HasFlag(KeyModifiers.Alt)) return;
        bool ctrl=e.KeyModifiers.HasFlag(KeyModifiers.Control), shift=e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if(help!=null)
        {
            if(e.Key is Key.Escape or Key.F1)HideHelp();
            e.Handled=true;return;
        }
        if(preferencesKey) { ShowSettings();e.Handled=true;return; }
        if(ctrl)
        {
            switch(e.Key)
            {
                case Key.O: if(shift)_=ChooseFolderAsync();else _=ChooseFilesAsync();break;
                case Key.S: _=SaveAsAsync();break;
                case Key.C: _=CopyAsync();break;
                case Key.H: if(shift)_=OpenFavoritesAsync();else ToggleFilter();break;
                case Key.E: Reveal();break;
                case Key.D0: case Key.NumPad0: canvas.Reset();break;
                case Key.OemPlus: case Key.Add:canvas.Magnify(1.25);break;
                case Key.OemMinus: case Key.Subtract: canvas.Magnify(.8);break;
                default:return;
            }
            e.Handled=true;return;
        }
        if(OnVideo)
        {
            bool handled=true;
            switch(e.Key)
            {
                case Key.Space:case Key.K: ToggleVideo(); break;
                case Key.J: case Key.Left when shift: SkipVideo(-5);break;
                case Key.L: case Key.Right when shift: SkipVideo(5);break;
                case Key.M: ToggleMute();break;
                case Key.Up: VideoWheel(1);break;
                case Key.Down: VideoWheel(-1);break;
                case >=Key.D0 and <=Key.D9: SeekVideo(videoLength*(e.Key-Key.D0)/10);VideoKeyFocus();break;
                case >=Key.NumPad0 and <=Key.NumPad9: SeekVideo(videoLength*(e.Key-Key.NumPad0)/10);VideoKeyFocus();break;
                default:handled=false;break;
            }
            if(handled){e.Handled=true;return;}
        }
        switch(e.Key)
        {
            case Key.Escape:
                if(immersive)ToggleFull();else if(infoOpen)ToggleInfo();else if(starOnly)ToggleFilter();else canvas.Fit();break;
            case Key.O:_=ChooseFilesAsync();break;
            case Key.Left:Step(-1);break;
            case Key.Right:Step(1);break;
            case Key.PageUp:Jump(-1);break;
            case Key.PageDown:Jump(1);break;
            case Key.Home:ShowAt(0);break;
            case Key.End:ShowAt(visible.Count-1);break;
            case Key.OemPlus:case Key.Add:case Key.Up:canvas.Magnify(1.25);break;
            case Key.OemMinus:case Key.Subtract:case Key.Down:canvas.Magnify(.8);break;
            case Key.D0:case Key.NumPad0:canvas.Fit();break;
            case Key.D1:case Key.NumPad1:canvas.SetZoom(1);break;
            case Key.R:canvas.Rotate(shift?-1:1);break;
            case Key.M:canvas.Mirror();break;
            case Key.I:ToggleInfo();break;
            case Key.T:ToggleStrip();break;
            case Key.B:CycleBackdrop();break;
            case Key.H:ToggleFavorite();break;
            case Key.F11:case Key.F:ToggleFull();break;
            case Key.F1:ShowHelp();break;
            case Key.F5:ToggleSlideshow();break;
            case Key.Space: if(!slideshow && Current?.Motion!=null)ToggleMotion();else ToggleSlideshow();break;
            default:return;
        }
        e.Handled=true;
    }
}
