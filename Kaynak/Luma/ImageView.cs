using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Luma;

/// <summary>Görünüm dönüşümleri dosyayı değiştirmez. Yakınlaştırma fiziksel piksel cinsindendir.</summary>
internal sealed class ImageView : Control
{
    private static readonly Cursor Hand = new(StandardCursorType.Hand);
    private static readonly Cursor Drag = new(StandardCursorType.SizeAll);
    private static readonly IBrush Matte = Brush.Parse("#191919");
    private readonly ImageBrush checker;
    private double ratio = 1;
    private double dx,dy;
    private Point? lastDrag;
    private int backdrop;
    private bool immersive;
    public bool HasNeighbors { get; set; }
    public bool VideoMode { get; private set; }
    public Picture? Item { get; private set; }
    public bool Fitting { get; private set; } = true;
    public int Turns { get; private set; }
    public bool Reflected { get; private set; }
    public int Backdrop => backdrop;
    public bool HasChanges => Turns != 0 || Reflected;
    public int SourceWidth => (Turns%2 == 0 ? Item?.Width : Item?.Height) ?? 1;
    public int SourceHeight => (Turns%2 == 0 ? Item?.Height : Item?.Width) ?? 1;
    private double Density => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
    private Point Center => new(Bounds.Width/2,Bounds.Height/2);
    private double FitScale => VideoMode
        ? Math.Min(Bounds.Width/SourceWidth,Bounds.Height/SourceHeight)
        : Math.Min(Math.Max(1,Bounds.Width-(immersive?0:HasNeighbors?144:36))/SourceWidth,
                                        Math.Max(1,Bounds.Height-(immersive?0:36))/SourceHeight);
    private double Scale => VideoMode ? FitScale : Fitting ? Math.Min(FitScale,1/Density) : ratio/Density;
    private bool CanPan => SourceWidth*Scale > Bounds.Width+.2 || SourceHeight*Scale > Bounds.Height+.2;
    public double Zoom => Scale * Density;
    public Action? Changed { get; set; }

    public ImageView()
    {
        ClipToBounds = true;
        Focusable = true;
        using var file = AssetLoader.Open(new Uri("avares://Luma/Assets/Checker.png"));
        checker = new ImageBrush(new Bitmap(file)) { TileMode = TileMode.Tile, Stretch = Stretch.Fill,
            DestinationRect = new RelativeRect(0,0,24,24,RelativeUnit.Absolute) };
        SizeChanged += (_,_) => Refresh();
    }

    public void Set(Picture? next,bool video=false)
    {
        VideoMode=video;Item=next;Turns=0;Reflected=false;lastDrag=null;Fit();
    }
    public void SetBackdrop(int mode) { backdrop=mode; InvalidateVisual(); }
    public void SetImmersive(bool value) { immersive=value; Refresh(); }
    public void Fit() { Fitting=true; dx=dy=0; Refresh(); }
    public void Reset() { Turns=0;Reflected=false;Fit(); }
    public void Rotate(int delta)
    {
        if (Item==null || VideoMode) return;
        Turns=(Turns+(Reflected?-delta:delta)+4)%4;
        (dx,dy)=delta>0 ? (-dy,dx) : (dy,-dx);
        Refresh();
    }
    public void Mirror()
    {
        if (Item==null || VideoMode) return;
        Reflected=!Reflected;dx=-dx;Refresh();
    }
    public void Magnify(double factor) => SetZoom(Zoom*factor);
    public void SetZoom(double amount, Point? anchor=null)
    {
        if(Item==null || VideoMode) return;
        var old = Math.Max(Scale,0.00001);
        var at = anchor ?? Center;
        Fitting=false;
        ratio=Math.Clamp(amount, Math.Min(.025,FitScale*Density*.5), 48);
        var multiplier=Scale/old;
        // Ekranda imlecin altındaki görüntü noktası sabit kalır.
        dx=(at.X-Center.X)*(1-multiplier) + dx*multiplier;
        dy=(at.Y-Center.Y)*(1-multiplier) + dy*multiplier;
        Refresh();
    }
    public void Refresh()
    {
        double hw=Math.Max(0,(SourceWidth*Scale-Bounds.Width)/2);
        double hh=Math.Max(0,(SourceHeight*Scale-Bounds.Height)/2);
        dx=Math.Clamp(dx,-hw,hw);dy=Math.Clamp(dy,-hh,hh);
        Cursor=lastDrag!=null?Drag:CanPan?Hand:null;
        RenderOptions.SetBitmapInterpolationMode(this,VideoMode ? BitmapInterpolationMode.MediumQuality : Zoom>=5 ? BitmapInterpolationMode.None :
            (Zoom<.89 ? BitmapInterpolationMode.HighQuality : BitmapInterpolationMode.MediumQuality));
        InvalidateVisual();Changed?.Invoke();
    }
    public override void Render(DrawingContext ctx)
    {
        var area = new Rect(Bounds.Size);
        var bg=backdrop switch {1=>Brushes.Black,2=>Brushes.White,_=> immersive? Brushes.Black:Matte};
        ctx.FillRectangle(bg,area);
        if(Item==null || area.Width < 1 || area.Height < 1) return;
        double scale=Scale;
        double x=Center.X+dx, y=Center.Y+dy;
        double w=SourceWidth*scale,h=SourceHeight*scale;
        if(Math.Abs(Zoom-Math.Round(Zoom))<0.0001)
        {
            x=Math.Round((x-w/2)*Density)/Density+w/2;
            y=Math.Round((y-h/2)*Density)/Density+h/2;
        }
        if (Item.Alpha && backdrop==0)
            ctx.FillRectangle(checker,new Rect(x-w/2,y-h/2,w,h).Intersect(area));
        var t=Matrix.CreateRotation(Turns*Math.PI/2) * Matrix.CreateScale(Reflected ? -scale:scale,scale) * Matrix.CreateTranslation(x,y);
        using var transform=ctx.PushTransform(t);
        ctx.DrawImage(Item.Pixels,new Rect(-Item.Width/2d,-Item.Height/2d,Item.Width,Item.Height));
    }
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (VideoMode || Math.Abs(e.Delta.Y) < .0001 || Item==null) return;
        SetZoom(Zoom*Math.Pow(1.18, Math.Clamp(e.Delta.Y,-5,5)), e.GetPosition(this));
        e.Handled=true;
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Item==null || VideoMode) return;
        var mouse=e.GetCurrentPoint(this);
        if(!mouse.Properties.IsLeftButtonPressed && !mouse.Properties.IsMiddleButtonPressed) return;
        Focus();
        if(e.ClickCount==2)
        {
            if(Fitting) SetZoom(1,mouse.Position); else Fit();
        }
        else if(CanPan)
        {
            lastDrag=mouse.Position;Cursor=Drag;e.Pointer.Capture(this);
        }
        e.Handled=true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if(lastDrag is not { } last || e.Pointer.Captured != this) return;
        var at=e.GetPosition(this);dx+=at.X-last.X;dy+=at.Y-last.Y;lastDrag=at;
        Refresh();e.Handled=true;
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if(e.Pointer.Captured==this) e.Pointer.Capture(null);
        base.OnPointerReleased(e);
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        lastDrag=null;Cursor=CanPan?Hand:null;base.OnPointerCaptureLost(e);
    }
}
