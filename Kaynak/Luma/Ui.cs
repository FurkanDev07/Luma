using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace Luma;

internal sealed class Symbol : Control
{
    private static readonly Dictionary<string,StreamGeometry> Shapes = new();
    private readonly StreamGeometry path;
    private readonly bool fill;
    private readonly double weight;
    private readonly IBrush? color;
    public Symbol(string icon, double size=19, bool solid=false, double stroke=1.85, IBrush? ink=null)
    {
        IsHitTestVisible=false;Width=Height=size;VerticalAlignment=VerticalAlignment.Center;
        HorizontalAlignment=HorizontalAlignment.Center;
        if(!Shapes.TryGetValue(icon,out var geo)) Shapes[icon]=geo=StreamGeometry.Parse(Glyphs.Paths[icon]);
        path=geo;fill=solid;weight=stroke;color=ink;
    }
    public override void Render(DrawingContext context)
    {
        var ink=color ?? TextElement.GetForeground(this) ?? Brushes.White;
        using var scale=context.PushTransform(Matrix.CreateScale(Bounds.Width/24,Bounds.Height/24));
        context.DrawGeometry(fill?ink:null,new Pen(ink,weight,null,PenLineCap.Round,PenLineJoin.Round),path);
    }
}

internal static class Ui
{
    public static IBrush Ink(string hex) => Brush.Parse(hex);
    public static readonly IBrush Header=Ink("#202020"), Line=Ink("#393B36"), Muted=Ink("#B5BCAE"),
        Bright=Ink("#FDFFFB"), Quiet=Ink("#999F91"), Accent=Ink("#8CD24E"), PanelBg=Ink("#1D1D1D");
    public static TextBlock Txt(string text,double size=13, IBrush? color=null, FontWeight? weight=null)
    {
        var t=new TextBlock {Text=text,VerticalAlignment=VerticalAlignment.Center,FontSize=size};
        if(color!=null)t.Foreground=color;
        if(weight.HasValue)t.FontWeight=weight.Value;
        return t;
    }
    public static StackPanel Row(double gap,params Control[] items)
    {
        var s=new StackPanel {Orientation=Orientation.Horizontal,Spacing=gap,VerticalAlignment=VerticalAlignment.Center};
        s.Children.AddRange(items);return s;
    }
    public static StackPanel Col(double gap,params Control[] items)
    {
        var s=new StackPanel {Spacing=gap};s.Children.AddRange(items);return s;
    }
    public static Grid Layout(string cols="*",string rows="*") => new() {ColumnDefinitions=new ColumnDefinitions(cols),RowDefinitions=new RowDefinitions(rows)};
    public static T Place<T>(this Grid grid,T element,int col=0,int row=0) where T:Control
    {
        Grid.SetColumn(element,col);Grid.SetRow(element,row);grid.Children.Add(element);return element;
    }
    public static Border Rule(double height=22,double margin=7) => new() {Background=Ink("#40413E"),Width=1,Height=height,Margin=new Thickness(margin,0),VerticalAlignment=VerticalAlignment.Center};
    public static Border Divider() => new() {Height=1,Background=Line};
    public static Button Btn(Control content,string hint,Action? call, double w=36,double h=36,string? extra=null)
    {
        var b = new Button { Content=content,Height=h,Width=w };
        b.Classes.Add("luma");if(extra!=null)b.Classes.Add(extra);
        Tip(b,hint); if(call!=null)b.Click+=(_,_)=>call();return b;
    }
    public static Button IconButton(string key,string title,Action? act,double size=19,double box=36,string? extra=null)=>
        Btn(new Symbol(key,size),title,act,box,box,extra);
    public static void Tip(Control b,string hint)
    {
        AutomationProperties.SetName(b,hint);ToolTip.SetTip(b,hint);ToolTip.SetShowDelay(b,480);
    }
    public static void Highlight(Button button,bool selected,string style="on")
    {
        button.Classes.Set(style,selected);
        if(button.Content is Symbol symbol) symbol.InvalidateVisual();
    }
}
