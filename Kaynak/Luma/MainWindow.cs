using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using static Luma.Ui;

namespace Luma;

internal sealed partial class MainWindow : Window
{
    private readonly Grid root=Layout(), stage=Layout();
    private readonly ImageView canvas=new();
    private readonly TextBlock fileName=Txt("Luma",14.5,Bright,FontWeight.SemiBold),
        count=Txt("",12.5,Muted,FontWeight.Medium),extension=Txt("",11.5,Ink("#DDE2D7"),FontWeight.SemiBold),
        dimension=Txt("",12.5,Muted),length=Txt("",12.5,Muted),zoomValue=Txt("100 %",13.5,null,FontWeight.Medium),
        loadingText=Txt("Yükleniyor…",13,Bright),errorTitle=Txt("Dosya açılamadı",17,Bright,FontWeight.SemiBold),
        infoHeading=Txt("Resim bilgileri",15.5,Bright,FontWeight.SemiBold),
        errorText=Txt("",13.5,Muted),fullName=Txt("",13,Bright,FontWeight.Medium);
    private readonly StackPanel thumbs=Row(6),infoBody=Col(14);
    private readonly List<Button> requirePhoto=[];
    private Border top=null!, bar=null!,strip=null!,infoPanel=null!,toast=null!,busy=null!,
        dropLayer=null!,fullTitle=null!,fullTools=null!,alert=null!;
    private Button openArrow=null!,more=null!,favorite=null!,info=null!,next=null!,previous=null!,play=null!,
        playFull=null!,stripToggle=null!,motionToggle=null!,fit=null!,real=null!,zoomButton=null!,mirror=null!,
        filterBadge=null!,backPage=null!,forwardPage=null!,rotateLeft=null!,slideOptions=null!;
    private Control brand=null!,brandLine=null!,statsSize=null!,statsType=null!,slideLabel=null!,viewSeparator=null!;
    private readonly Symbol movieIcon=new("film",17,false,1.8,Accent){IsVisible=false};
    private Grid? help;
    private readonly DispatcherTimer toastTimer=new(), fullIdle=new(), loaderTimer=new();
    private bool infoOpen, stripOpen=true, immersive, compact, closed;
    private WindowState oldState;
    private int previewSlots;
    private readonly Cursor noCursor=new(StandardCursorType.None);

    public MainWindow(string[] args)
    {
        Title="Luma — Resim ve Video Görüntüleyici";
        using var icon=AssetLoader.Open(new Uri("avares://Luma/Assets/Luma.png"));
        using var iconBitmap=new Bitmap(icon);
        Icon=new WindowIcon(iconBitmap);
        Width=1330;Height=852;MinWidth=680;MinHeight=466;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        if (Screens.Primary is { } monitor)
        {
            var work=monitor.WorkingArea;
            double w=work.Width/monitor.Scaling,h=work.Height/monitor.Scaling;
            if(w<1360 || h<910) {Width=Math.Min(Width,w*.90);Height=Math.Min(Height,h*.87);WindowState=WindowState.Maximized;}
        }
        Background=Ink("#191919");Foreground=Bright;FontSize=13;
        var shell=Layout("*","Auto,*,Auto,Auto");
        root.Place(shell);
        top=shell.Place(HeaderBar());
        var workspace=shell.Place(Layout("*,Auto"),0,1);
        workspace.Place(stage);ComposeStage();
        infoPanel=workspace.Place(Information(),1);infoPanel.IsVisible=false;
        bar=shell.Place(ActionBar(),0,2);
        strip=shell.Place(Filmstrip(),0,3);
        playbackBar=shell.Place(PlaybackBar(),0,2);
        dropLayer=root.Place(DropLayer());dropLayer.IsVisible=false;
        Content=root;
        toastTimer.Interval=TimeSpan.FromMilliseconds(2300);
        toastTimer.Tick+=(_,_)=>{toastTimer.Stop();toast.IsVisible=false;};
        fullIdle.Interval=TimeSpan.FromMilliseconds(2400);
        fullIdle.Tick+=(_,_)=>{fullIdle.Stop();if (immersive && !fullTools.IsPointerOver && !playbackBar.IsPointerOver && !seekBar.Dragging && !volumeBar.Dragging && help==null && settingsPanel==null) FullControls(false);};
        loaderTimer.Interval=TimeSpan.FromMilliseconds(260);
        loaderTimer.Tick+=(_,_)=>{loaderTimer.Stop();busy.IsVisible=true;};
        motionTimer.Tick+=(_,_)=>NextFrame();
        slideshowTimer.Tick+=(_,_)=>{slideshowTimer.Stop();if(slideshow) Step(1);};
        canvas.Changed=SyncZoom;
        SizeChanged+=(_,_)=>Adapt();
        ScalingChanged+=(_,_)=>canvas.Refresh();
        AddHandler(KeyDownEvent,OnShortcut,RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent,(_,_)=>{if(immersive) FullControls(true);},RoutingStrategies.Tunnel,true);
        canvas.PointerPressed+=OnCanvasClick;
        canvas.PointerWheelChanged+=(_,e)=>{if(OnVideo){VideoWheel(e.Delta.Y);e.Handled=true;}};
        DragDrop.SetAllowDrop(this,true);
        AddHandler(DragDrop.DragOverEvent,DragOver);
        AddHandler(DragDrop.DragLeaveEvent,(_,_)=>dropLayer.IsVisible=false);
        AddHandler(DragDrop.DropEvent,Dropped);
        Opened+=async (_,_)=>
        {
            Adapt();
            bool loaded = RefreshFavorites();
            if (args.Length==0) OpenSamples();
            else await OpenPathsAsync(args,true);
            if (!loaded) Notify("Favoriler.txt okunamadı. Dosya izinlerini ve UTF-8 kodlamasını kontrol edin.",true);
        };
        Activated+=(_,_)=>
        {
            if (closed || source.Count==0) return;
            if (settingsPanel!=null) refreshDefaults?.Invoke();
            else if (!dialogOpen) RefreshFavorites();
        };
        Closed+=(_,_)=>ReleaseAll();
    }

    private Border HeaderBar()
    {
        using var icon=AssetLoader.Open(new Uri("avares://Luma/Assets/Luma.png"));
        var logo=new Image { Source=new Bitmap(icon),Width=33,Height=33 };
        RenderOptions.SetBitmapInterpolationMode(logo,BitmapInterpolationMode.HighQuality);
        brand=Row(9,logo,Txt("Luma",22,Bright,FontWeight.Bold));
        brandLine=Rule(23,18);
        var open=Btn(Row(9,new Symbol("folder-open",18),Txt("Dosya aç",13.5,null,FontWeight.SemiBold)),
            "Resim veya video aç  ·  Ctrl+O",()=>_=ChooseFilesAsync(),111,36,"main");
        open.CornerRadius=new CornerRadius(8,0,0,8);
        openArrow=Btn(new Symbol("chevron-down",15),"Klasör aç ve diğer seçenekler",OpenMenu,32,36,"main");
        openArrow.CornerRadius=new CornerRadius(0,8,8,0);
        var buttons=Row(0,open,new Border{Width=1,Height=36,Background=Ink("#60952F")},openArrow);
        var head=Layout("*,Auto,*");
        var left=head.Place(Row(0,brand,brandLine,buttons));left.HorizontalAlignment=HorizontalAlignment.Left;
        fileName.TextTrimming=TextTrimming.CharacterEllipsis;
        var number=new Border {Child=count,Background=Ink("#2B2B2B"),Padding=new Thickness(9,4),CornerRadius=new CornerRadius(6),VerticalAlignment=VerticalAlignment.Center};
        head.Place(Row(12,movieIcon,fileName,number),1);
        favorite=IconButton("heart","Favorilere ekle  ·  H",ToggleFavorite,20,37);
        info=IconButton("info","Dosya bilgileri  ·  I",ToggleInfo,20,37);
        var full=IconButton("maximize","Tam ekran  ·  F11",ToggleFull,19,37);
        more=IconButton("ellipsis","Diğer seçenekler",MainMenu,21,36);
        filterBadge=Btn(Row(5,new Symbol("heart",13,true),Txt("Favoriler",12),new Symbol("x",13)),"Tümünü göster",ToggleFilter,101,32);
        filterBadge.IsVisible=false;Highlight(filterBadge,true);
        var preferences=IconButton("settings","Ayarlar  ·  Ctrl+,",ShowSettings,19,36);
        var right=head.Place(Row(5,filterBadge,favorite,info,Rule(20,6),full,preferences,more),2);
        right.HorizontalAlignment=HorizontalAlignment.Right;
        return new Border {Height=64,Padding=new Thickness(21,0,18,0),Background=Header,BorderBrush=Line,BorderThickness=new Thickness(0,0,0,1),Child=head};
    }

    private void ComposeStage()
    {
        stage.Place(canvas);
        busy=stage.Place(new Border { IsVisible=false,IsHitTestVisible=false,Child=loadingText,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            Background=Ink("#DB252525"),Padding=new Thickness(17,11),CornerRadius=new CornerRadius(10)});
        errorText.TextWrapping=TextWrapping.Wrap;errorText.TextAlignment=TextAlignment.Center;errorText.MaxWidth=295;
        var retry=Btn(Txt("Dosya aç",13),"Başka dosya aç",()=>_=ChooseFilesAsync(),108,35,"main");retry.HorizontalAlignment=HorizontalAlignment.Center;
        errorTitle.HorizontalAlignment=HorizontalAlignment.Center;
        alert=stage.Place(new Border {MaxWidth=350,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            Background=Ink("#ED202020"),CornerRadius=new CornerRadius(15),Padding=new Thickness(18,23),IsVisible=false,
            Child=Col(13,new Symbol("circle-alert",35,false,1.5,Muted),errorTitle,errorText,retry)});
        Button Nav(bool left)
        {
            var b=IconButton(left?"chevron-left":"chevron-right",left?"Önceki dosya  ·  ←":"Sonraki dosya  ·  →",()=>Step(left?-1:1),23,44,"surface");
            b.HorizontalAlignment=left?HorizontalAlignment.Left:HorizontalAlignment.Right;b.Margin=new Thickness(22,0);b.CornerRadius=new CornerRadius(22);return b;
        }
        previous=stage.Place(Nav(true));next=stage.Place(Nav(false));
        replay=stage.Place(Btn(Row(9,new Symbol("refresh-cw",18),Txt("Yeniden oynat",14,null,FontWeight.SemiBold)),
            "Yeniden oynat  ·  Boşluk",ToggleVideo,165,45,"surface"));
        replay.HorizontalAlignment=HorizontalAlignment.Center;replay.CornerRadius=new CornerRadius(23);replay.IsVisible=false;
        motionToggle=stage.Place(Btn(new Symbol("pause"),"Animasyonu duraklat",ToggleMotion,108,36,"surface"));
        motionToggle.HorizontalAlignment=HorizontalAlignment.Left;motionToggle.VerticalAlignment=VerticalAlignment.Bottom;
        motionToggle.Margin=new Thickness(20);motionToggle.CornerRadius=new CornerRadius(10);motionToggle.IsVisible=false;
        fullName.TextTrimming=TextTrimming.CharacterEllipsis;fullName.MaxWidth=390;
        fullTitle=stage.Place(new Border {Child=fullName,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
            Background=Ink("#E3252525"),Margin=new Thickness(16),CornerRadius=new CornerRadius(9),Padding=new Thickness(16,11),IsVisible=false});
        playFull=IconButton("play","Slayt gösterisi",ToggleSlideshow,17,33);
        fullTools=stage.Place(new Border { Child=Row(4,playFull,IconButton("minimize","Tam ekrandan çık  ·  Esc",ToggleFull,18,33)),
            Background=Ink("#E3252525"),Padding=new Thickness(4),Margin=new Thickness(16),CornerRadius=new CornerRadius(10),IsVisible=false,
            HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top});
        toast=stage.Place(new Border { IsVisible=false, IsHitTestVisible=false,VerticalAlignment=VerticalAlignment.Bottom,
            HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,20),Padding=new Thickness(16,11),
            Background=Ink("#F52B2B2B"),CornerRadius=new CornerRadius(10),BorderBrush=Ink("#50534B"),BorderThickness=new Thickness(1)});
    }

    private Border ActionBar()
    {
        var grid=Layout("*,Auto,*");
        statsType=new Border { Child=extension,CornerRadius=new CornerRadius(5),Background=Ink("#2B2B2B"),BorderBrush=Ink("#40413E"),BorderThickness=new Thickness(1),
            VerticalAlignment=VerticalAlignment.Center,Padding=new Thickness(7,3)};
        statsSize=Row(9,Txt("·",15,Quiet),length);
        var stats=grid.Place(Row(10,statsType,dimension,statsSize));stats.HorizontalAlignment=HorizontalAlignment.Left;
        rotateLeft=IconButton("rotate-ccw","Sola döndür  ·  Shift+R",()=>canvas.Rotate(-1));
        var rotateRight=IconButton("rotate-cw","Sağa döndür  ·  R",()=>canvas.Rotate(1));
        mirror=IconButton("flip-horizontal-2","Yatay yansıt  ·  M",canvas.Mirror,20);
        var minus=IconButton("minus","Uzaklaştır  ·  −",()=>canvas.Magnify(.8),19,34);
        var plus=IconButton("plus","Yakınlaştır  ·  +",()=>canvas.Magnify(1.25),19,34);
        zoomButton=Btn(Row(7,zoomValue,new Symbol("chevron-down",14)),"Yakınlaştırma oranı",ZoomMenu,82,34);
        var zoomControl=new Border{Child=Row(1,minus,zoomButton,plus),BorderBrush=Ink("#40413E"),Background=Ink("#2B2B2B"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),VerticalAlignment=VerticalAlignment.Center};
        fit=IconButton("scan","Pencereye sığdır  ·  0",canvas.Fit,19);
        real=Btn(Txt("1:1",14,null,FontWeight.SemiBold),"Gerçek boyut  ·  1",()=>canvas.SetZoom(1),38,36);
        viewSeparator=Rule(20,9);
        grid.Place(Row(3,rotateLeft,rotateRight,mirror,Rule(20,9),zoomControl,viewSeparator,fit,real),1);
        requirePhoto.AddRange([rotateLeft,rotateRight,mirror,minus,plus,zoomButton,fit,real]);
        slideLabel=Txt("Slayt gösterisi",13,null,FontWeight.Medium);
        play=Btn(Row(9,new Symbol("play",16),slideLabel),"Slayt gösterisi başlat  ·  F5",ToggleSlideshow,137,34);
        slideOptions=IconButton("chevron-down","Slayt süresi",SlideMenu,15,26);
        stripToggle=IconButton("gallery-horizontal","Dosya şeridini göster / gizle  ·  T",ToggleStrip,19,35);
        var options=grid.Place(Row(1,play,slideOptions,Rule(20,10),stripToggle),2);options.HorizontalAlignment=HorizontalAlignment.Right;
        return new Border { Height=60,Child=grid,Padding=new Thickness(22,0,20,0),BorderBrush=Line,BorderThickness=new Thickness(0,1,0,0),Background=Header };
    }
    private Border Filmstrip()
    {
        backPage=IconButton("chevrons-left","Önceki grup  ·  PgUp",()=>Jump(-1),18,31);
        forwardPage=IconButton("chevrons-right","Sonraki grup  ·  PgDn",()=>Jump(1),18,31);
        var rail=Row(11,backPage,thumbs,forwardPage);rail.HorizontalAlignment=HorizontalAlignment.Center;
        var host=new Border {Child=rail,Height=98,Background=PanelBg,BorderBrush=Line,BorderThickness=new Thickness(0,1,0,0)};
        host.AddHandler(PointerWheelChangedEvent,(_,e)=>
        {
            double d=Math.Abs(e.Delta.Y)>0?e.Delta.Y:-e.Delta.X;
            if(d!=0) Step(d>0?-1:1);e.Handled=true;
        }, RoutingStrategies.Tunnel,true);
        return host;
    }
    private static Border DropLayer()
    {
        var t=Txt("Resim, video veya klasörü buraya bırakın",19,Bright,FontWeight.SemiBold);t.HorizontalAlignment=HorizontalAlignment.Center;
        var p=Col(16,new Symbol("image-up",46,false,1.65,Accent),t);p.VerticalAlignment=VerticalAlignment.Center;
        return new Border {IsHitTestVisible=false,Background=Ink("#DC191919"),Child=new Border {Margin=new Thickness(14),CornerRadius=new CornerRadius(14),
            BorderBrush=Ink("#8CD24E"),BorderThickness=new Thickness(2),Child=p}};
    }
    private void Adapt()
    {
        var w=Bounds.Width;
        compact=w<951;filterBadge.IsVisible=starOnly && w>1050;
        brand.IsVisible=brandLine.IsVisible=w>850;
        fileName.MaxWidth=Math.Max(56,w-(w>1050?846:w>850?746:628));
        fileName.MaxWidth=Math.Min(fileName.MaxWidth,440);
        statsSize.IsVisible=w>=941;statsType.IsVisible=w>=824;dimension.IsVisible=w>=735;
        slideLabel.IsVisible=w>=963;play.Width=slideLabel.IsVisible?137:34;
        rotateLeft.IsVisible=w>=793;viewSeparator.IsVisible=w>=760;
        infoPanel.Width=compact?248:287;
        strip.Height=Bounds.Height<610?79:98;
        bool wasVisible=strip.IsVisible;
        strip.IsVisible=stripOpen && !immersive && Bounds.Height>=540;
        Highlight(stripToggle,strip.IsVisible);
        LayoutPlaybackBar();
        int slots=Math.Clamp((int)((w-102)/104),3,19);
        if(slots!=previewSlots || (!wasVisible && strip.IsVisible)) {previewSlots=slots;if(visible.Count!=0) RefreshThumbs();}
    }
    private void SyncZoom()
    {
        if(fit==null) return;
        zoomValue.Text=canvas.Item==null?"—":(canvas.Zoom<.1?$"%{canvas.Zoom*100:0.#}":$"%{canvas.Zoom*100:0}");
        Highlight(fit,canvas.Item!=null && canvas.Fitting);
        Highlight(real,canvas.Item!=null && !canvas.Fitting && Math.Abs(canvas.Zoom-1)<.0001);
        Highlight(mirror,canvas.Reflected);
        dimension.Text=canvas.Item==null?"":$"{canvas.SourceWidth} × {canvas.SourceHeight}";
    }
    private void Notify(string text,bool warning=false)
    {
        if (closed) return;
        var msg=Txt(text,13,Bright);msg.MaxWidth=Math.Min(430,Math.Max(185,stage.Bounds.Width-105));msg.TextWrapping=TextWrapping.Wrap;
        toast.Child=Row(10,new Symbol(warning?"circle-alert":"info",17,false,1.9,warning?Ink("#FFC58C"):Accent),msg);
        toastTimer.Stop();toast.IsVisible=true;toastTimer.Start();
    }
}
