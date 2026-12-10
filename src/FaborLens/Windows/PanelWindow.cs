using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace FaborLens;

/// <summary>
/// The side panel view: lists the translations beside the selected area instead of drawing them
/// over the text. Useful on dense pages where the overlay gets crowded.
/// </summary>
internal sealed class PanelWindow : Window
{
    private const int WidthPx = 380;
    private const int GapPx = 10;

    private readonly StackPanel _list = new StackPanel { Margin = new Thickness(14, 10, 14, 14) };
    private readonly IntPtr _hwnd;
    private bool _exiting;

    public PanelWindow()
    {
        Title = AppInfo.Name + " translations";
        WindowStyle = WindowStyle.ToolWindow;
        ResizeMode = ResizeMode.CanResize;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontSize = 14;
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "Text");
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list };

        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        // Kept out of screen captures, so it is never read back if it overlaps the area.
        Native.SetWindowDisplayAffinity(_hwnd, Native.WDA_EXCLUDEFROMCAPTURE);
    }

    /// <summary>Puts the panel beside a screen region given in physical pixels: to its right, or its left when there is no room.</summary>
    public void Place(System.Drawing.Rectangle region)
    {
        System.Drawing.Rectangle screen = System.Windows.Forms.SystemInformation.VirtualScreen;
        int left = region.Right + GapPx;
        if (left + WidthPx > screen.Right) left = Math.Max(screen.Left, region.Left - GapPx - WidthPx);
        int height = Math.Max(240, region.Height);
        if (!IsVisible) Show();
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, left, region.Top, WidthPx, height, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    public void ShowBlocks(IReadOnlyList<TextBlockInfo> blocks)
    {
        _list.Children.Clear();
        // Reading order: top to bottom, then left to right.
        foreach (TextBlockInfo block in blocks.OrderBy(b => b.Rect.Top / 12).ThenBy(b => b.Rect.Left))
        {
            if (string.IsNullOrWhiteSpace(block.Translation)) continue;
            _list.Children.Add(new TextBlock
            {
                Text = block.Translation,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10),
                ToolTip = block.Source
            });
        }
        if (_list.Children.Count == 0)
        {
            var empty = new TextBlock { Text = "Nothing to translate in this area.", TextWrapping = TextWrapping.Wrap };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            _list.Children.Add(empty);
        }
    }

    public void AllowClose() => _exiting = true;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting)
        {
            // Closing the panel only hides it; it comes back with the next translation.
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }
}
