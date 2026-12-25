using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;

namespace KeepTomorrow.App;

/// <summary>
/// The website's look: its colours, and its fonts from the fonts folder next to the exe. A contrast theme
/// keeps Windows' own colours, as on the website.
/// </summary>
internal static class Theme
{
    public static readonly bool Colored = !SystemInformation.HighContrast;
    public static readonly Color Sky = Color.FromArgb(0x2b, 0x6a, 0x5c);
    public static readonly Color Morning = Color.FromArgb(0xff, 0xe9, 0xb0);
    public static readonly Color Ink = Color.FromArgb(0x14, 0x3b, 0x33);
    public static readonly Color Paper = Color.FromArgb(0xff, 0xf6, 0xde);
    public static readonly Color Error = Colored ? Color.FromArgb(0xa3, 0x36, 0x2b) : SystemColors.WindowText;

    // Bundled Young Serif and Atkinson Hyperlegible Next only cover Western Latin scripts (no Cyrillic).
    private static readonly HashSet<string> BundledFontLanguages = new(StringComparer.OrdinalIgnoreCase)
    {
        "en", "de", "da", "nl", "fr", "es", "it", "pt", "sv", "nb", "nn", "fi", "is", "iv",
    };

    private static readonly PrivateFontCollection Files = Load();
    private static readonly FontFamily Serif = Family("Young Serif", "Georgia");
    private static readonly FontFamily Sans = Family("Atkinson Hyperlegible Next", "Segoe UI");
    public static readonly Font Body = new(Sans, 11f);
    public static readonly Font Bold = new(Sans, 11f, FontStyle.Bold);
    public static readonly Font Small = new(Sans, 9.5f);
    public static readonly Font SmallBold = new(Sans, 9.5f, FontStyle.Bold);
    public static readonly Font Title = new(Serif, 20f);
    public static readonly Font Heading = new(Serif, 13.5f);
    public static readonly Font Name = new(Serif, 17f);
    public static readonly Font Code = new("Consolas", 18f);

    /// <summary>On Windows 11, a title bar in the sky's colour and without its name, which the band below shows.</summary>
    public static void StyleTitleBar(IntPtr window)
    {
        var sky = ColorTranslator.ToWin32(Sky);
        if (!Colored || DwmSetWindowAttribute(window, DwmCaptionColor, ref sky, sizeof(int)) != 0) return;
        DwmSetWindowAttribute(window, DwmBorderColor, ref sky, sizeof(int));
        var dark = 1; // Light window buttons.
        DwmSetWindowAttribute(window, DwmDarkMode, ref dark, sizeof(int));
        var hide = new TitleBarOptions { Flags = NoCaption | NoIcon, Mask = NoCaption | NoIcon };
        SetWindowThemeAttribute(window, NonClient, ref hide, Marshal.SizeOf<TitleBarOptions>());
    }

    private static PrivateFontCollection Load()
    {
        var fonts = new PrivateFontCollection();
        var folder = Path.Combine(AppContext.BaseDirectory, "fonts");
        foreach (var file in Directory.Exists(folder) ? Directory.GetFiles(folder, "*.ttf") : [])
        {
            fonts.AddFontFile(file); // For the fonts we make (GDI+)...
            AddFontResourceEx(file, FrPrivate, IntPtr.Zero); // ...and for drawing them (GDI), in this app only.
        }
        return fonts;
    }

    internal static bool UsesBundledFonts(CultureInfo culture) =>
        BundledFontLanguages.Contains(culture.TwoLetterISOLanguageName);

    private static FontFamily Family(string name, string fallback) =>
        UsesBundledFonts(CultureInfo.CurrentUICulture)
            ? Files.Families.FirstOrDefault(family => family.Name == name) ?? new FontFamily(fallback)
            : new FontFamily(fallback);

    private const int DwmDarkMode = 20, DwmBorderColor = 34, DwmCaptionColor = 35;
    private const int NonClient = 1;
    private const uint NoCaption = 1, NoIcon = 2;
    private const uint FrPrivate = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct TitleBarOptions
    {
        public uint Flags;
        public uint Mask;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll")]
    private static extern int SetWindowThemeAttribute(IntPtr window, int type, ref TitleBarOptions options, int size);

    [DllImport("gdi32.dll", EntryPoint = "AddFontResourceExW", CharSet = CharSet.Unicode)]
    private static extern int AddFontResourceEx(string file, uint flags, IntPtr reserved);
}
