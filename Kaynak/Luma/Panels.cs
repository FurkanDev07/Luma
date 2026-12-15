using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using static Luma.Ui;

namespace Luma;

internal sealed partial class MainWindow
{
    private ScrollViewer infoScroll=null!;
    private Border Information()
    {
        var panel=Layout("*","Auto,*");
        var title=panel.Place(Layout("*,Auto"));title.Margin=new Thickness(19,13,12,11);
        title.Place(infoHeading);
        title.Place(IconButton("x","Bilgileri kapat",ToggleInfo,17,30),1);
        infoBody.Margin=new Thickness(19,3,19,22);
        infoScroll=panel.Place(new ScrollViewer {Content=infoBody,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},0,1);
        return new Border{Child=panel,Background=PanelBg,BorderBrush=Line,BorderThickness=new Thickness(1,0,0,0),Width=287};
    }
    private void PopulateInfo()
    {
        infoScroll.Offset=default;
        var parts=infoBody.Children;parts.Clear();
        if(Target is not { } file)return;
        TextBlock Wrap(string text,IBrush color,double size)
        {
            var l=Txt(text,size,color);l.TextWrapping=TextWrapping.Wrap;return l;
        }
        void Field(string name,string value)
        {
            var g=Layout("Auto,*");g.Place(Txt(name,12.5,Muted));
            var v=g.Place(Wrap(value,Bright,12.5),1);v.TextAlignment=TextAlignment.Right;v.Margin=new Thickness(12,0,0,0);parts.Add(g);
        }
        void Group(string s){parts.Add(Divider());parts.Add(Txt(s,13.5,Bright,FontWeight.SemiBold));}
        parts.Add(Divider());
        var name=Wrap(file.Name,Bright,14.5);name.FontWeight=FontWeight.Medium;parts.Add(name);
        Field("Biçim",file.TypeName);
        if(file.IsVideo)
        {
            if(clip is { } movie)
            {
                var details=movie.Info;
                int w=details.Width>0 ? details.Width : movie.Frames.Size.Width;
                int h=details.Height>0 ? details.Height : movie.Frames.Size.Height;
                if(w>0 && h>0)Field("Çözünürlük",$"{w} × {h} px");
                if(videoLength>0) Field("Süre",Clock(videoLength));
                if(details.Fps>0)Field("Kare hızı",$"{details.Fps:0.##} fps");
                Field("Video",details.Codec);
                Field("Ses",details.HasSound ? details.AudioCodec:"Ses kanalı yok");
                if(details.HasSound && details.Channels>0)
                {
                    string layout=details.Channels switch {1=>"Mono",2=>"Stereo",_=>$"{details.Channels} kanal"};
                    if(details.Hz>0)layout+=$"  ·  {details.Hz/1000d:0.##} kHz";
                    Field("Ses düzeni",layout);
                }
            }
            else if(loading)parts.Add(Txt("Video bilgileri okunuyor…",12.5,Muted));
        }
        else if(Current is { } image)
        {
            Field("Boyutlar",$"{image.Width} × {image.Height} px");
            Field("Çözünürlük",$"{image.Width*(double)image.Height/1000000:0.##} MP");
            int w=image.Width,h=image.Height;while(h>0)(w,h)=(h,w%h);
            if(image.Width/w<60 && image.Height/w<60) Field("En boy oranı",$"{image.Width/w} : {image.Height/w}");
            if(image.Motion!=null)Field("Animasyon",$"{image.Motion.Count} kare");
        }
        Field("Dosya boyutu",file.SizeText);
        if(file.Date is { } date) Field("Değiştirme",date.ToString("dd.MM.yyyy HH:mm"));
        if(!file.IsVideo && Current is { } pic)
        {
            if(pic.Tags.Count>0)
            {
                Group("Çekim bilgileri");
                foreach(var entry in pic.Tags)Field(entry.Key,entry.Value);
            }
            var palette=PixelTools.Palette(pic.Pixels);
            if(palette.Length>0)
            {
                Group("Renk paleti");
                var colors=new UniformGrid {Columns=palette.Length,Rows=1,Height=35};
                foreach(string hex in palette)
                {
                    var b=Btn(new Border {Background=Ink(hex),CornerRadius=new CornerRadius(5),BorderThickness=new Thickness(1),BorderBrush=Ink("#20FFFFFF")},
                            "Rengi kopyala  ·  "+hex,()=>_=CopyTextAsync(hex),double.NaN,34);
                    b.HorizontalAlignment=HorizontalAlignment.Stretch;b.Margin=new Thickness(0,0,5,0);
                    b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.VerticalContentAlignment=VerticalAlignment.Stretch;
                    colors.Children.Add(b);
                }
                parts.Add(colors);parts.Add(Txt("Kopyalamak için bir renge tıklayın.",11.5,Muted));
            }
        }
        Group("Konum");
        if(file.Sample) parts.Add(Txt("Luma  /  Örnek koleksiyon",12.5,Muted));
        else
        {
            parts.Add(Wrap(Path.GetDirectoryName(file.Location) ?? "",Muted,12));
            var reveal=Btn(Row(9,new Symbol("folder-open",16),Txt("Klasörde göster",12.5)),"Klasörde göster  ·  Ctrl+E",Reveal,161,35,"surface");
            var copy=IconButton("copy","Dosya yolunu kopyala",()=>_=CopyTextAsync(file.Location),16,35,"surface");
            parts.Add(Row(8,reveal,copy));
        }
    }
    private async Task CopyTextAsync(string text)
    {
        try
        {
            if(Clipboard==null)throw new InvalidOperationException();
            await Clipboard.SetTextAsync(text);Notify(text.StartsWith('#') ? text+" panoya kopyalandı.":"Dosya yolu kopyalandı.");
        }
        catch {Notify("Panoya erişilemedi.",true);}
    }
    private void ShowHelp()
    {
        if(help!=null){HideHelp();return;}
        StopSlideshow();
        var overlay=Layout();overlay.Background=Ink("#B0080907");
        var title=Layout("*,Auto");title.Place(Txt("Klavye kısayolları",18,Bright,FontWeight.SemiBold));
        title.Place(IconButton("x","Kapat",HideHelp,18,32),1);
        var rows=Layout("*,28,*");var left=rows.Place(Col(9));var right=rows.Place(Col(9),2);
        static void Add(StackPanel target,string action,string hotkey)
        {
            var g=Layout("*,Auto");g.Place(Txt(action,12.5,Ink("#C9CCC4")));
            g.Place(new Border{Background=Ink("#2B2B2B"),BorderBrush=Ink("#454640"),BorderThickness=new Thickness(1),Padding=new Thickness(8,4),CornerRadius=new CornerRadius(5),
                Child=Txt(hotkey,11.5,Bright,FontWeight.SemiBold)},1);target.Children.Add(g);
        }
        void Title(StackPanel side,string s)=>side.Children.Add(Txt(s,13.5,Accent,FontWeight.SemiBold));
        Title(left,"Genel");
        Add(left,"Resim veya video aç","Ctrl + O");Add(left,"Klasör aç","Ctrl + Shift + O");Add(left,"Önceki / sonraki dosya","←  →");
        Add(left,"İlk / son dosya","Home  End");Add(left,"Kopyala / kaydet","Ctrl + C / S");
        Add(left,"Favori / filtrele","H / Ctrl + H");Add(left,"Dosya bilgileri","I");Add(left,"Dosya şeridi","T");
        Add(left,"Arka planı değiştir","B");Add(left,"Slayt gösterisi","F5");Add(left,"Tam ekran / çıkış","F11  /  Esc");
        Add(left,"Tüm favorileri aç","Ctrl + Shift + H");Add(left,"Ayarlar","Ctrl + ,");
        Title(right,"Video");
        Add(right,"Oynat / duraklat","Boşluk / K");Add(right,"5 sn geri / ileri","J / L");
        Add(right,"Sesi aç / kapat","M");Add(right,"Ses düzeyi","↑  ↓");Add(right,"Yüzdeye git","0 – 9");
        Title(right,"Resim");
        Add(right,"Yakınlaştır / uzaklaştır","+  −");Add(right,"Sığdır / gerçek boyut","0 / 1");
        Add(right,"Sağa / sola döndür","R  /  Shift + R");Add(right,"Yatay yansıt","M");Add(right,"Animasyonu duraklat","Boşluk");
        var tip=Txt(OnVideo ? "Videoya tek tıklayarak duraklatın, çift tıklayarak tam ekrana geçin. Fare tekerleği sesi değiştirir. Ctrl+C ve Ctrl+S yalnızca geçerli kareyi alır." :
            "Fare tekerleğiyle yakınlaştırın. Büyütülmüş resmi sürükleyin. Çift tıklama, gerçek boyut ile pencereye sığdırma arasında geçiş yapar.",12.5,Muted);tip.TextWrapping=TextWrapping.Wrap;
        var pane=overlay.Place(new Border{ Width=628,MaxHeight=Math.Min(645,Bounds.Height-40),Background=Ink("#252525"),CornerRadius=new CornerRadius(15),BorderBrush=Ink("#40413E"),BorderThickness=new Thickness(1),Padding=new Thickness(22,16,22,20),
            VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,
            Child=new ScrollViewer{Content=Col(16,title,Divider(),rows,Divider(),tip),HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled}});
        overlay.PointerPressed+=(_,e)=>{if(!pane.Bounds.Contains(e.GetPosition(overlay)))HideHelp();};
        root.Place(overlay);help=overlay;
    }
    private void HideHelp(){ if(help!=null)root.Children.Remove(help);help=null;canvas.Focus(); }
}
