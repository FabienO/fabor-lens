using System;
using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace FaborLens;

/// <summary>The light and dark colours, and how to apply them to a window.</summary>
internal static class Theme
{
    // Each key is a brush the windows refer to with DynamicResource.
    private static readonly (string Key, string Dark, string Light)[] Palette =
    {
        ("Bg", "#14161B", "#F6F7F9"),
        ("Card", "#1D2027", "#FFFFFF"),
        ("Line", "#2B303B", "#DFE2E8"),
        ("Field", "#252932", "#F1F2F5"),
        ("FieldHover", "#2E333E", "#E4E7EC"),
        ("Muted", "#9AA1B2", "#687083"),
        ("Text", "#E8EAF0", "#1C1F26"),
        ("Track", "#3A404D", "#C9CDD6"),
        ("OnFill", "#1B2F2A", "#DFF5EC"),
        ("Selected", "#8FB4FF", "#2F6BE0")
    };

    /// <param name="setting">"system", "light" or "dark".</param>
    public static bool IsDark(string setting) =>
        setting == "dark" || (setting != "light" && SystemIsDark());

    /// <summary>Whether Windows is set to dark mode for apps. Dark when it cannot be read.</summary>
    public static bool SystemIsDark()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false);
            return !(key?.GetValue("AppsUseLightTheme") is int light) || light == 0;
        }
        catch (Exception ex) when (ex is SecurityException || ex is UnauthorizedAccessException || ex is IOException)
        {
            return true;
        }
    }

    public static void Apply(Window window, bool dark)
    {
        foreach ((string Key, string Dark, string Light) entry in Palette)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? entry.Dark : entry.Light));
            brush.Freeze();
            window.Resources[entry.Key] = brush;
        }

        // Match the title bar (Windows 10 2004+ and Windows 11). Harmless before the window has a handle.
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        try
        {
            int on = dark ? 1 : 0;
            Native.DwmSetWindowAttribute(handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
        }
        catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
        {
            // Older Windows: the title bar keeps the system colour.
        }
    }
}
