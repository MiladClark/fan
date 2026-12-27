using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace FanCore.App.Services;

/// <summary>
/// Manages dynamic Light/Dark resource dictionaries and native Windows 11 DWM chrome
/// (rounded corners, immersive dark title bar attribute, optional Mica backdrop).
/// </summary>
public static class ThemeManager
{
    public const string DarkThemeKey = "dark";
    public const string LightThemeKey = "light";

    private static readonly Uri DarkUri = new("Themes/DarkPalette.xaml", UriKind.Relative);
    private static readonly Uri LightUri = new("Themes/LightPalette.xaml", UriKind.Relative);

    public static event EventHandler? ThemeChanged;

    public static bool IsDark { get; private set; } = true;

    public static void ApplyTheme(string themeName, Window? window = null)
    {
        bool useDark = !string.Equals(themeName, LightThemeKey, StringComparison.OrdinalIgnoreCase);
        IsDark = useDark;

        var app = Application.Current;
        if (app is not null)
        {
            var merged = app.Resources.MergedDictionaries;
            var existing = merged.FirstOrDefault(d =>
                d.Source is not null &&
                (d.Source.OriginalString.Contains("DarkPalette.xaml", StringComparison.OrdinalIgnoreCase) ||
                 d.Source.OriginalString.Contains("LightPalette.xaml", StringComparison.OrdinalIgnoreCase)));

            var nextDict = new ResourceDictionary { Source = useDark ? DarkUri : LightUri };

            if (existing is not null)
            {
                var idx = merged.IndexOf(existing);
                merged[idx] = nextDict;
            }
            else
            {
                merged.Insert(0, nextDict);
            }
        }

        if (window is not null)
            ApplyWindowChrome(window, useDark);

        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    public static void ApplyWindowChrome(Window window, bool useDark)
    {
        try
        {
            var helper = new WindowInteropHelper(window);
            if (helper.Handle == IntPtr.Zero) return;

            // Immersive dark mode for DWM frame (Windows 10 20H1+ / Windows 11)
            int darkValue = useDark ? 1 : 0;
            DwmSetWindowAttribute(helper.Handle, DwmwaUseImmersiveDarkMode, ref darkValue, sizeof(int));

            // Rounded window corners (Windows 11)
            int cornerPref = DwmwcpRound;
            DwmSetWindowAttribute(helper.Handle, DwmwaWindowCornerPreference, ref cornerPref, sizeof(int));

            // Match border color subtly on Windows 11
            int borderColor = useDark ? 0x002D2621 : 0x00E6E0DC; // BGR format
            DwmSetWindowAttribute(helper.Handle, DwmwaBorderColor, ref borderColor, sizeof(int));
        }
        catch
        {
            // Older Windows versions ignore DWM attributes gracefully.
        }
    }

    public static Brush GetBrush(string resourceKey, Color fallback)
    {
        if (Application.Current?.TryFindResource(resourceKey) is Brush b)
            return b;
        var fb = new SolidColorBrush(fallback);
        fb.Freeze();
        return fb;
    }

    public static Color GetColor(string resourceKey, Color fallback)
    {
        if (Application.Current?.TryFindResource(resourceKey) is SolidColorBrush b)
            return b.Color;
        if (Application.Current?.TryFindResource(resourceKey) is Color c)
            return c;
        return fallback;
    }

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwcpRound = 2;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
