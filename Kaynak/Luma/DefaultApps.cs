using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace Desktop;

// Yalnızca uygulama tarafından derlenen sabitler kullanılır. Web arayüzünden
// kayıt anahtarı, URI, komut, uygulama adı veya dosya uzantısı alınmaz.
internal sealed class DefaultApps
{
    internal sealed record State(string[] Types, string[] Selected, string? Message = null, bool Error = false);
    private readonly string name, description;
    private readonly string[] types;
    private const string Page = "ms-settings:defaultapps";
    private readonly SemaphoreSlim gate = new(1, 1);

    internal DefaultApps(string name, string description, IEnumerable<string> types)
    {
        this.name = name;
        this.description = description;
        this.types = types.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (!Valid(name) || this.types.Length == 0 ||
            this.types.Any(x => !x.StartsWith('.') || !Valid(x[1..])))
            throw new ArgumentException("Uygulama adı veya uzantısı geçersiz.");
        static bool Valid(string value) => value.Length is > 0 and <= 32 && value.All(char.IsAsciiLetterOrDigit);
    }

    // Listeyi okumak hiçbir ayarı değiştirmez. Yalnızca açık kullanıcı işlemi
    // (configure = true) bu kopyayı kaydeder ve Windows ayarlarını çağırır.
    internal async Task<State> QueryAsync(bool configure = false)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(() => Query(configure)).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    private State Query(bool configure)
    {
        if (!OperatingSystem.IsWindows()) return new(types, [], "Bu seçenek Windows sürümünde kullanılabilir.", true);
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || !Path.IsPathFullyQualified(exe) ||
            !Path.GetExtension(exe).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            return new(types, [], $"Bu işlem için {name}.exe dosyasını çalıştırın.", true);

        string? message = null;
        bool error = false;
        if (configure)
        {
            try { Register(exe); }
            catch (Exception)
            {
                return new(types, [], $"{name} Windows’a kaydedilemedi. Kullanıcı izinlerini kontrol edin.", true);
            }
            bool launched = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) &&
                Launch(Page + "?registeredAppUser=" + Uri.EscapeDataString(name));
            if (!launched) launched = Launch(Page);
            error = !launched;
            message = launched ? $"{name} bu kullanıcı için kaydedildi. Son seçimi Windows’ta onaylayın."
                : $"Ayarlar açılamadı. Windows Ayarları → Uygulamalar → Varsayılan uygulamalar bölümünde {name} uygulamasını seçin.";
        }
        try { return new(types, types.Where(ext => IsCurrent(ext, exe)).ToArray(), message, error); }
        catch (Exception)
        {
            return new(types, [], message ?? "Geçerli seçimler okunamadı. Windows ayarlarından kontrol edin.", true);
        }
    }

    private static bool Launch(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception) { return false; }
    }

    [SupportedOSPlatform("windows")]
    private void Register(string exe)
    {
        const string classes = @"Software\Classes\";
        string icon = $"\"{exe}\",0", command = $"\"{exe}\" \"%1\"";
        string path = $@"Software\{name}\Capabilities";
        var user = Registry.CurrentUser;
        using var caps = user.CreateSubKey(path);
        caps.SetValue("ApplicationName", name);
        caps.SetValue("ApplicationIcon", icon);
        caps.SetValue("ApplicationDescription", description);
        using var formats = caps.CreateSubKey("FileAssociations");
        foreach (string ext in types)
        {
            string progId = name + ".File" + ext;
            using var type = user.CreateSubKey(classes + progId);
            type.SetValue(null, $"{name} • {ext[1..].ToUpperInvariant()} dosyası");
            using var app = type.CreateSubKey("Application");
            app.SetValue("ApplicationName", name);
            app.SetValue("ApplicationIcon", icon);
            app.SetValue("ApplicationDescription", description);
            using var fileIcon = type.CreateSubKey("DefaultIcon");
            fileIcon.SetValue(null, icon);
            using var open = type.CreateSubKey(@"shell\open\command");
            open.SetValue(null, command);
            formats.SetValue(ext, progId);
            // Yalnızca “Birlikte aç” adayı: uzantının varsayılan değeri ve
            // Windows'un koruduğu UserChoice anahtarları değiştirilmez.
            using var options = user.CreateSubKey(classes + ext + @"\OpenWithProgids");
            options.SetValue(progId, Array.Empty<byte>(), RegistryValueKind.None);
        }
        using var registered = user.CreateSubKey(@"Software\RegisteredApplications");
        registered.SetValue(name, path);
        SHChangeNotify(0x08000000, 0, 0, 0); // SHCNE_ASSOCCHANGED
    }

    // Aday olmak varsayılan olmak değildir. Geçerli açma komutunu Windows
    // Kabuğu'na sor; başka dizindeki eski bir kopyayı eşleşme sayma.
    private static bool IsCurrent(string ext, string exe)
    {
        var buffer = new StringBuilder(512);
        uint length = (uint)buffer.Capacity;
        int result = AssocQueryStringW(0, 2, ext, null, buffer, ref length); // ASSOCSTR_EXECUTABLE
        if (result == 1 && length is > 512 and <= 32768)
        {
            buffer = new StringBuilder((int)length);
            result = AssocQueryStringW(0, 2, ext, null, buffer, ref length);
        }
        return result == 0 && string.Equals(buffer.ToString().Trim('"'), exe, StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("shlwapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int AssocQueryStringW(uint flags, uint query, string association, string? verb,
        [Out] StringBuilder output, ref uint length);
    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);
}
