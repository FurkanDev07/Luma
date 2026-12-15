using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static Luma.Ui;

namespace Luma;

internal sealed partial class MainWindow
{
    private static readonly Desktop.DefaultApps Defaults = new("Luma", "Resim ve video görüntüleyici",
        Photo.Supported.Keys.Concat(Photo.Videos));
    private Grid? settingsPanel;
    private Action? refreshDefaults;

    private void HideSettings()
    {
        if (settingsPanel == null) return;
        root.Children.Remove(settingsPanel);
        settingsPanel = null;
        refreshDefaults = null;
        dialogOpen = false;
        if (!closed) canvas.Focus();
    }

    private void ShowSettings()
    {
        if (dialogOpen || help != null || closed) return;
        StopSlideshow();
        if (immersive) FullControls(true);
        bool readable = RefreshFavorites();
        var overlay = Layout();
        overlay.Background = Ink("#AD090A09");
        KeyboardNavigation.SetTabNavigation(overlay, KeyboardNavigationMode.Cycle);
        var title = Layout("*,Auto,Auto");
        title.Place(Row(10, new Symbol("settings", 20, ink: Accent), Txt("Ayarlar", 17, Bright, FontWeight.SemiBold)));
        title.Place(Txt("Luma 1.2.0", 12, Muted), 1);
        var close = title.Place(IconButton("x", "Kapat  ·  Esc", HideSettings, 18, 32), 2);
        close.Margin = new Thickness(9, 0, 0, 0);
        title.Margin = new Thickness(23, 12, 15, 12);

        static TextBlock Copy(string text, IBrush? color = null)
        {
            var block = Txt(text, 13, color ?? Muted);
            block.TextWrapping = TextWrapping.Wrap;
            block.LineHeight = 19;
            return block;
        }
        static StackPanel Heading(string key, string text) =>
            Row(9, new Symbol(key, 17, ink: Accent), Txt(text, 14.5, Bright, FontWeight.SemiBold));
        static StackPanel Formats(string label, IEnumerable<string> types, string[] current)
        {
            var wrap = new WrapPanel();
            foreach (string type in types)
            {
                bool selected = current.Contains(type, StringComparer.OrdinalIgnoreCase);
                wrap.Children.Add(new Border
                {
                    Background = Ink(selected ? "#283721" : "#191919"),
                    BorderBrush = selected ? Accent : Line, BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(7, 3), CornerRadius = new CornerRadius(6),
                    Child = Txt((selected ? "✓ " : "") + type, 12, selected ? Ink("#AEE377") : Bright)
                });
            }
            return Col(7, Txt(label, 12.5, Muted, FontWeight.SemiBold), wrap);
        }

        var status = Copy("", Accent);
        status.IsVisible = false;
        var details = Col(9);
        details.IsVisible = false;
        var disclosure = Btn(Row(5, Txt("Dosya türleri", 12.5), new Symbol("chevron-down", 14)),
            "Desteklenen dosya türlerini göster veya gizle", null, 121, 34);
        disclosure.Click += (_, _) =>
        {
            details.IsVisible = !details.IsVisible;
            Highlight(disclosure, details.IsVisible);
            disclosure.Content = Row(5, Txt("Dosya türleri", 12.5),
                new Symbol(details.IsVisible ? "chevron-up" : "chevron-down", 14));
        };
        disclosure.HorizontalAlignment = HorizontalAlignment.Right;
        var main = Btn(Row(8, Txt("Windows’ta ayarla", 13, null, FontWeight.SemiBold), new Symbol("monitor", 16)),
            "Luma’yı listeye ekle ve Windows’un Varsayılan uygulamalar ayarını aç", null, 162, 37, "main");
        var reload = IconButton("refresh-cw", "Varsayılanları yeniden kontrol et", null, 16, 34);
        var actions = Layout("Auto,*");
        actions.Place(Row(6, main, reload));
        actions.Place(disclosure, 1);
        var defaults = Col(12,
            Heading("monitor", "Varsayılan uygulama"),
            Copy("Luma’yı Windows’un uygulama listesine ekleyin. Ardından .jpg, .png veya .mp4 gibi dosya türleri için Luma’yı seçin."),
            actions, details, status);
        bool busy = false;
        async Task CheckAsync(bool configure)
        {
            if (busy || settingsPanel != overlay) return;
            busy = true;
            main.IsEnabled = reload.IsEnabled = false;
            try
            {
                var state = await Defaults.QueryAsync(configure);
                if (closed || settingsPanel != overlay) return;
                details.Children.Clear();
                details.Children.Add(Formats("Resimler", Photo.Supported.Keys, state.Selected));
                details.Children.Add(Formats("Videolar", Photo.Videos, state.Selected));
                status.Text = state.Message ?? (state.Selected.Length > 0 ?
                    $"{state.Selected.Length} dosya türü bu Luma kopyasıyla açılıyor." : "");
                status.Foreground = state.Error ? Ink("#FFC58C") : Accent;
                status.IsVisible = !string.IsNullOrEmpty(status.Text);
            }
            catch (Exception)
            {
                status.Text = "Windows’a ulaşılamadı. Ayarlar → Uygulamalar → Varsayılan uygulamalar’ı açın.";
                status.Foreground = Ink("#FFC58C");
                status.IsVisible = true;
            }
            finally
            {
                busy = false;
                main.IsEnabled = reload.IsEnabled = OperatingSystem.IsWindows();
            }
        }
        main.Click += (_, _) => _ = CheckAsync(true);
        reload.Click += (_, _) => _ = CheckAsync(false);
        refreshDefaults = () => _ = CheckAsync(false);

        var favoritePath = Copy(@"%LOCALAPPDATA%\Luma\Favoriler.txt", Ink("#AEE377"));
        var pathBox = new Border
        {
            Background = Ink("#191919"), BorderBrush = Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9), Child = favoritePath
        };
        var all = Btn(Row(7, new Symbol("folder-heart", 16), Txt("Favorileri aç", 13)),
            "Tüm favorileri aç  ·  Ctrl+Shift+H", () => { HideSettings(); _ = OpenFavoritesAsync(); }, 138, 36, "subtle");
        all.IsEnabled = readable && stars.Count > 0;
        var folder = Btn(Row(7, new Symbol("folder-open", 16), Txt("Klasörü göster", 13)),
            "Favoriler.txt dosyasının bulunduğu klasörü aç", () =>
            {
                try
                {
                    Directory.CreateDirectory(favorites.Folder);
                    Process.Start(new ProcessStartInfo(favorites.Folder) { UseShellExecute = true })?.Dispose();
                }
                catch (Exception)
                {
                    favoritePath.Text = "Klasör açılamadı. Kullanıcı izinlerini kontrol edin.";
                    favoritePath.Foreground = Ink("#FFC58C");
                }
            }, 148, 36, "subtle");
        var saved = Col(12,
            Heading("heart", readable ? $"Favoriler  ·  {stars.Count}" : "Favoriler"),
            readable ? Copy("Kalbe tıkladığınızda liste hemen güncellenir. Luma dosya yollarını kaydeder, resimleri ve videoları kopyalamaz.")
                     : Copy("Favoriler.txt okunamadı. Dosya izinlerini ve UTF-8 kodlamasını kontrol edin.", Ink("#FFC58C")),
            pathBox, Row(9, all, folder));

        var sections = Col(20, defaults, Divider(), saved);
        sections.Margin = new Thickness(23, 19, 23, 24);
        var content = Layout("*", "Auto,Auto,*");
        content.Place(title);
        content.Place(Divider(), 0, 1);
        content.Place(new ScrollViewer { Content = sections, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, 0, 2);
        var pane = overlay.Place(new Border
        {
            Width = 516, MaxHeight = 760, Background = Ink("#252525"), CornerRadius = new CornerRadius(15),
            BorderBrush = Ink("#40413E"), BorderThickness = new Thickness(1), Margin = new Thickness(20),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Child = content
        });
        overlay.PointerPressed += (_, e) => { if (!pane.Bounds.Contains(e.GetPosition(overlay))) HideSettings(); };
        settingsPanel = overlay;
        dialogOpen = true;
        root.Place(overlay);
        Dispatcher.UIThread.Post(() => { if (settingsPanel == overlay) close.Focus(); });
        refreshDefaults();
    }
}
