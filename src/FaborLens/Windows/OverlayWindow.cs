using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace FaborLens;

internal enum OverlayState { Idle, Working, Live }

/// <summary>
/// A transparent, always-on-top, click-through window that sits over the selected
/// region and paints each translation on top of the text it replaces.
/// </summary>
internal sealed class OverlayWindow : Window
{
    // The window is slightly larger than the region so the frame sits outside it.
    private const int PadPx = 3;
    private const double FrameDip = 2;

    private readonly Border _frame;
    private readonly Canvas _canvas;
    private readonly Border _badge;
    private System.Drawing.Size _regionPx; // the area's size in pixels, to know how far a block may grow
    private readonly Border _notice;
    private readonly TextBlock _noticeText;
    private readonly DispatcherTimer _noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
    private Border? _bubble;
    private TextBlockInfo? _bubbleFor;
    private readonly IntPtr _hwnd;
    private FontFamily _font = new FontFamily("Segoe UI");

    /// <summary>True when Windows agreed to leave this window out of screen captures.</summary>
    public bool ExcludedFromCapture { get; private set; }

    public OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "Fabor Lens overlay";

        _canvas = new Canvas();

        // A small "Translating" pill in the top-right corner, shown while work is in progress.
        var badgeContent = new StackPanel { Orientation = Orientation.Horizontal };
        badgeContent.Children.Add(new ProgressBar
        {
            IsIndeterminate = true,
            Width = 46,
            Height = 6,
            Margin = new Thickness(0, 1, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brushes.Orange,
            Background = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
            BorderThickness = new Thickness(0)
        });
        badgeContent.Children.Add(new TextBlock
        {
            Text = "Translating",
            Foreground = Brushes.White,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        _badge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(225, 30, 30, 30)),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(10, 4, 12, 4),
            Margin = new Thickness(0, 6, 6, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed,
            Child = badgeContent
        };

        // A note in the same corner for problems, such as a failed translation.
        _noticeText = new TextBlock
        {
            Foreground = Brushes.White,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        };
        _notice = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(235, 150, 32, 32)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(6, 6, 6, 0),
            MaxWidth = 380,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed,
            Child = _noticeText
        };
        _noticeTimer.Tick += (_, _) => ShowNotice(null);

        var layers = new Grid();
        layers.Children.Add(_canvas);
        layers.Children.Add(_badge);
        layers.Children.Add(_notice);

        _frame = new Border
        {
            BorderThickness = new Thickness(FrameDip),
            BorderBrush = Brushes.DodgerBlue,
            Child = layers
        };
        Content = _frame;

        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        int style = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE,
            style | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        ExcludedFromCapture = Native.SetWindowDisplayAffinity(_hwnd, Native.WDA_EXCLUDEFROMCAPTURE);
    }

    public void SetFont(string family)
    {
        try { _font = new FontFamily(family); } catch { _font = new FontFamily("Segoe UI"); }
    }

    /// <summary>Moves the overlay over a screen region given in physical pixels and shows it.</summary>
    public void SetRegion(System.Drawing.Rectangle region)
    {
        _regionPx = region.Size;
        ClearBlocks();
        if (!IsVisible) Show();
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST,
            region.Left - PadPx, region.Top - PadPx,
            region.Width + 2 * PadPx, region.Height + 2 * PadPx,
            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    public void SetState(OverlayState state)
    {
        _frame.BorderBrush = state switch
        {
            OverlayState.Working => Brushes.Orange,
            OverlayState.Live => Brushes.LimeGreen,
            _ => Brushes.DodgerBlue
        };
        // The badge is only safe to show when the overlay is hidden from screen capture;
        // otherwise the OCR would read it.
        _badge.Visibility = state == OverlayState.Working && ExcludedFromCapture
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <summary>
    /// Shows a note in the corner of the area for ten seconds, or hides it when null. Like the
    /// badge, it is only shown when the overlay is hidden from screen capture, so it is never read back.
    /// </summary>
    public void ShowNotice(string? message)
    {
        _noticeTimer.Stop();
        if (string.IsNullOrEmpty(message) || !ExcludedFromCapture)
        {
            _notice.Visibility = Visibility.Collapsed;
            return;
        }
        _noticeText.Text = message;
        _notice.Visibility = Visibility.Visible;
        _noticeTimer.Start();
    }

    /// <summary>
    /// Makes the overlay visible to screen capture for a moment, so the area can be copied or
    /// saved with its translations. The frame and badge are hidden while this is on.
    /// </summary>
    public void SetExportMode(bool on)
    {
        if (on)
        {
            ShowOriginal(null);
            ShowNotice(null);
            _frame.BorderBrush = Brushes.Transparent;
            _badge.Visibility = Visibility.Collapsed;
        }
        if (ExcludedFromCapture)
            Native.SetWindowDisplayAffinity(_hwnd, on ? 0u : Native.WDA_EXCLUDEFROMCAPTURE);
    }

    /// <summary>Hides the translations (but not the frame) so the original shows through, or brings them back.</summary>
    public void SetPeek(bool on)
    {
        _canvas.Visibility = on ? Visibility.Hidden : Visibility.Visible;
    }

    public void ClearBlocks()
    {
        _canvas.Children.Clear();
        _bubble = null;
        _bubbleFor = null;
    }

    /// <summary>Shows the original text of a block in a small bubble beside it, or hides the bubble when null.</summary>
    public void ShowOriginal(TextBlockInfo? block)
    {
        if (ReferenceEquals(block, _bubbleFor)) return;
        if (_bubble != null) _canvas.Children.Remove(_bubble);
        _bubble = null;
        _bubbleFor = block;
        if (block == null) return;

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale <= 0) scale = 1;
        double offset = PadPx / scale - FrameDip;

        _bubble = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(240, 24, 26, 32)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 79, 140, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 6, 9, 6),
            MaxWidth = 460,
            Child = new TextBlock
            {
                Text = block.Source,
                Foreground = Brushes.White,
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap
            }
        };
        _bubble.Measure(new Size(460, double.PositiveInfinity));
        double x = Math.Max(0, block.Rect.X / scale + offset);
        double above = block.Rect.Y / scale + offset - _bubble.DesiredSize.Height - 6;
        double below = block.Rect.Bottom / scale + offset + 6;
        Canvas.SetLeft(_bubble, x);
        Canvas.SetTop(_bubble, above >= 0 ? above : below);
        Panel.SetZIndex(_bubble, 1000);
        _canvas.Children.Add(_bubble);
    }

    public void HideOverlay()
    {
        ShowNotice(null);
        ClearBlocks();
        Hide();
    }

    public void ShowBlocks(IReadOnlyList<TextBlockInfo> blocks)
    {
        ClearBlocks();
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale <= 0) scale = 1;
        // Canvas origin is inside the frame; the region starts PadPx pixels into the window.
        double offset = PadPx / scale - FrameDip;
        const double pad = 2;

        // The line height in the middle of the range: what ordinary body text looks like here.
        List<double> heights = blocks.Select(b => b.LineHeight).OrderBy(h => h).ToList();
        double typicalLine = heights.Count > 0 ? heights[heights.Count / 2] : 0;

        foreach (TextBlockInfo block in blocks)
        {
            if (string.IsNullOrWhiteSpace(block.Translation)) continue;

            double x = block.Rect.X / scale + offset - pad;
            double y = block.Rect.Y / scale + offset - pad;
            double width = block.Rect.Width / scale + 2 * pad;
            double height = block.Rect.Height / scale + 2 * pad;

            // A translation is usually longer than the original. A single line (a menu item, a
            // heading) may widen into the empty space to its right before its text is made
            // smaller, but never over another block. Paragraphs keep their width: the space
            // beside them is often a border or a picture, not empty.
            bool singleLine = block.Rect.Height < block.LineHeight * 1.6;
            double room = Math.Max(width, FreeWidthPx(block, blocks) / scale + 2 * pad);
            double minWidth = Math.Min(block.LineHeight / scale * 6, 220);
            width = Math.Min(Math.Max(width, minWidth), room);
            double maxWidth = singleLine && !block.Centered ? Math.Min(room, width * 3.0) : width;

            // Text clearly larger than the rest of the area is a heading, so it stays bold.
            FontWeight weight = block.LineHeight >= typicalLine * 1.15 ? FontWeights.SemiBold : FontWeights.Normal;
            // A single line is kept close to its original size; if it then needs two lines, it
            // spreads evenly above and below where the original was.
            double fontSize = FitFontSize(block.Translation, ref width, maxWidth, height, block.LineHeight / scale * 0.85,
                singleLine ? 0.8 : 0.66, weight, scale, out double textHeight);
            if (singleLine && textHeight > height) y -= (textHeight - height) / 2;

            var text = new TextBlock
            {
                Text = block.Translation,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = block.Centered ? TextAlignment.Center : TextAlignment.Left,
                FontFamily = _font,
                FontSize = fontSize,
                FontWeight = weight,
                Foreground = new SolidColorBrush(ToMedia(block.Foreground)),
                VerticalAlignment = VerticalAlignment.Center
            };
            Brush background = block.Gradient
                ? new LinearGradientBrush(ToMedia(block.Background), ToMedia(block.Background2),
                    new Point(0, 0), block.GradientHorizontal ? new Point(1, 0) : new Point(0, 1))
                : new SolidColorBrush(ToMedia(block.Background));
            var box = new Border
            {
                Background = background,
                Width = width,
                MinHeight = height,
                Padding = new Thickness(2, 0, 2, 0),
                CornerRadius = new CornerRadius(2),
                SnapsToDevicePixels = true,
                Child = text
            };
            Canvas.SetLeft(box, x);
            Canvas.SetTop(box, y);
            _canvas.Children.Add(box);
        }
    }

    /// <summary>
    /// How wide a block could become, in pixels, before it reaches the next block on the same
    /// rows or the edge of the area.
    /// </summary>
    private int FreeWidthPx(TextBlockInfo block, IReadOnlyList<TextBlockInfo> blocks)
    {
        const int gap = 8;
        int limit = _regionPx.Width > 0 ? _regionPx.Width : block.Rect.Right;
        foreach (TextBlockInfo other in blocks)
        {
            if (ReferenceEquals(other, block) || other.Rect.Left < block.Rect.Right) continue;
            bool sameRows = other.Rect.Top < block.Rect.Bottom && block.Rect.Top < other.Rect.Bottom;
            if (sameRows) limit = Math.Min(limit, other.Rect.Left - gap);
        }
        return Math.Max(block.Rect.Width, limit - block.Rect.Left);
    }

    /// <summary>
    /// Finds the largest font size at which the text fits the box, widening the box up to
    /// maxWidth first. Text is never made smaller than the given share of the original's
    /// size: slightly overflowing is better than being too small to read.
    /// </summary>
    private double FitFontSize(string text, ref double width, double maxWidth, double height, double startSize,
        double smallest, FontWeight weight, double pixelsPerDip, out double textHeight)
    {
        var typeface = new Typeface(_font, FontStyles.Normal, weight, FontStretches.Normal);
        double start = Math.Max(9, Math.Min(startSize, 40));
        double minimum = Math.Max(9, start * smallest);
        const double inner = 4; // the box's own padding

        for (double size = start; ; size -= 0.5)
        {
            var oneLine = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                typeface, size, Brushes.Black, pixelsPerDip);
            // As wide as the text wants, within what is allowed.
            double candidate = Math.Max(width, Math.Min(maxWidth, oneLine.WidthIncludingTrailingWhitespace + inner + 2));

            var wrapped = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                typeface, size, Brushes.Black, pixelsPerDip)
            {
                MaxTextWidth = Math.Max(1, candidate - inner)
            };
            if (wrapped.Height <= height || size <= minimum)
            {
                textHeight = wrapped.Height;
                width = candidate;
                return size;
            }
        }
    }

    private static Color ToMedia(System.Drawing.Color c) => Color.FromRgb(c.R, c.G, c.B);
}
