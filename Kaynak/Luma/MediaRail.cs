using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using static Luma.Ui;

namespace Luma;

// Tek tıklama ve sürüklemeyi destekleyen kesintisiz zaman/ses çubuğu.
// Programatik ilerleme kullanıcı girdisi oluşturmaz.
internal sealed class MediaRail : Control
{
    private const double Pad=8;
    private static readonly IBrush Track=Ink("#464841"), Fill=Ink("#8CD24E"), Hover=Ink("#747C6C"),
        Pale=Ink("#DCE0D7"), Halo=Ink("#358CD24E");
    private readonly bool audio;
    private double value, hover=-1;
    private IPointer? active;
    public Action<double,bool>? Edit { get; set; }
    public Func<double,string>? Describe { get; set; }
    public bool Dragging => active!=null;
    public double Value
    {
        get => value;
        set
        {
            double next=Math.Clamp(value,0,1);
            if(Math.Abs(this.value-next)<.000001)return;
            this.value=next;InvalidateVisual();
        }
    }
    public MediaRail(bool sound)
    {
        audio=sound;Height=34;MinWidth=40;VerticalAlignment=VerticalAlignment.Center;
        Cursor=new Cursor(StandardCursorType.Hand);
        AutomationProperties.SetName(this,sound ? "Ses düzeyi" : "Video zaman çizelgesi");
        ToolTip.SetShowDelay(this,250);
        PointerExited+=(_,_)=>{hover=-1;InvalidateVisual();};
    }
    public override void Render(DrawingContext ctx)
    {
        var area=new Rect(Bounds.Size);
        ctx.FillRectangle(Brushes.Transparent,area);
        double w=Math.Max(1,area.Width-Pad*2), cy=area.Height/2, x=Pad+w*value;
        bool lit=IsEnabled && (hover>=0 || Dragging);
        double h=audio ? 4 : lit ? 6 : 5;
        ctx.FillRectangle(Track,new Rect(Pad,cy-h/2,w,h),4);
        if(lit && hover>value)ctx.FillRectangle(Hover,new Rect(Pad,cy-h/2,w*hover,h),4);
        if(value>0)ctx.FillRectangle(audio ? Pale:Fill,new Rect(Pad,cy-h/2,w*value,h),4);
        if(!IsEnabled)return;
        double radius=(audio?5:6)+(lit?1:0);
        if(lit)ctx.DrawEllipse(Halo,null,new Point(x,cy),radius+5,radius+5);
        ctx.DrawEllipse(Brushes.White,null,new Point(x,cy),radius,radius);
    }
    private double Under(PointerEventArgs e) => Math.Clamp((e.GetPosition(this).X-Pad)/Math.Max(1,Bounds.Width-Pad*2),0,1);
    private void Preview(double amount)
    {
        hover=amount;
        if(Describe!=null)ToolTip.SetTip(this,Describe(amount));
        InvalidateVisual();
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || active!=null)return;
        active=e.Pointer;active.Capture(this);Value=Under(e);Preview(Value);
        Edit?.Invoke(Value,false);e.Handled=true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var amount=Under(e);Preview(amount);
        if(active!=e.Pointer)return;
        Value=amount;Edit?.Invoke(Value,false);e.Handled=true;
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if(active!=e.Pointer)return;
        Value=Under(e);active=null;e.Pointer.Capture(null);
        Edit?.Invoke(Value,true);e.Handled=true;InvalidateVisual();
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        active=null;hover=-1;InvalidateVisual();base.OnPointerCaptureLost(e);
    }
    public void CancelDrag()
    {
        var old=active;active=null;hover=-1;
        if(old?.Captured==this)old.Capture(null);
        InvalidateVisual();
    }
}
