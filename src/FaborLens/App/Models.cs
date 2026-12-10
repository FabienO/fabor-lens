using System.Drawing;

namespace FaborLens;

internal static class AppInfo
{
    public const string Name = "Fabor Lens";
    /// <summary>The version set in the project file (or by the release build), such as "1.0.0".</summary>
    public static string Version { get; } = typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
}

/// <summary>One line of text found by OCR. Rect is in pixels, relative to the captured area.</summary>
internal sealed record OcrLineInfo(string Text, Rectangle Rect);

/// <summary>A group of OCR lines that belong together and are translated as one piece.</summary>
internal sealed class TextBlockInfo
{
    public Rectangle Rect;
    public string Source = "";
    public string Translation = "";
    public double LineHeight;
    /// <summary>True when the original lines were centred, so the translation is centred too.</summary>
    public bool Centered;

    public Color Background = Color.White;
    /// <summary>Second colour when the background is a gradient.</summary>
    public Color Background2 = Color.White;
    public bool Gradient;
    public bool GradientHorizontal;
    public Color Foreground = Color.Black;
}

/// <summary>
/// Where the area was last placed in an app's window, as fractions of the window's size, so it
/// can be put back when that app is used again. Only the program's name is kept.
/// </summary>
internal sealed class AppArea
{
    public string Process { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

/// <summary>A screen area the user saved for reuse. Values are physical screen pixels.</summary>
internal sealed class SavedArea
{
    public string Name { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}
