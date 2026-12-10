using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FaborLens;

/// <summary>
/// A developer tool: saves a picture of every page of the window, in both themes. The build
/// runs it (FaborLens.exe --render-screens folder) so layout changes can be checked without
/// starting the app by hand. It is not used in normal running.
/// </summary>
internal static class Screenshots
{
    public static readonly string[] Screens =
    {
        "main", "settings-translate", "settings-read", "settings-behaviour", "settings-hotkeys", "welcome"
    };

    public static void Render(MainWindow window, PanelWindow panel, string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (bool dark in new[] { true, false })
        {
            string theme = dark ? "dark" : "light";
            Theme.Apply(window, dark);
            foreach (string screen in Screens)
            {
                window.ShowScreen(screen);
                Settle();
                Save(window, Path.Combine(folder, theme + "-" + screen + ".png"));
            }

            Theme.Apply(panel, dark);
            panel.ShowBlocks(new List<TextBlockInfo>
            {
                new TextBlockInfo { Source = "期間限定キャンペーン", Translation = "Limited-time campaign", Rect = new System.Drawing.Rectangle(0, 0, 200, 20) },
                new TextBlockInfo { Source = "全品送料無料", Translation = "Free shipping on everything", Rect = new System.Drawing.Rectangle(0, 40, 200, 20) },
                new TextBlockInfo { Source = "12月25日まで", Translation = "Until December 25. Register as a member for 500 more points.", Rect = new System.Drawing.Rectangle(0, 80, 200, 20) }
            });
            panel.Place(new System.Drawing.Rectangle(100, 100, 300, 300));
            Settle();
            Save(panel, Path.Combine(folder, theme + "-side-panel.png"));
        }
    }

    /// <summary>Lets layout and rendering finish before the picture is taken.</summary>
    private static void Settle()
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static void Save(Window window, string path)
    {
        if (window.Content is not FrameworkElement content) return;
        int width = Math.Max(1, (int)Math.Ceiling(content.ActualWidth));
        int height = Math.Max(1, (int)Math.Ceiling(content.ActualHeight));

        // Paint the window's background first; the content on its own is transparent.
        var visual = new DrawingVisual();
        using (DrawingContext context = visual.RenderOpen())
        {
            context.DrawRectangle(window.Background, null, new Rect(0, 0, width, height));
            context.DrawRectangle(new VisualBrush(content)
                {
                    // Show the whole element, margins included, not just the part that has ink on it.
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = new Rect(0, 0, width, height),
                    Stretch = Stretch.None
                },
                null, new Rect(0, 0, width, height));
        }

        const double scale = 2; // sharp enough to read small text
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream file = File.Create(path);
        encoder.Save(file);
    }
}
