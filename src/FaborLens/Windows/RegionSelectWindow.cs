using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace FaborLens;

/// <summary>
/// A dimmed full-screen window on which the user drags out the region to translate. Given an
/// existing region, it instead lets that region be moved or resized.
/// </summary>
internal sealed class RegionSelectWindow : Window
{
    private const int MinSide = 20;
    private const int GripPx = 10;

    private enum DragMode { None, New, Move, Resize }

    private readonly Canvas _canvas = new Canvas();
    private readonly System.Windows.Shapes.Rectangle _band;
    private readonly System.Drawing.Rectangle _screen;
    private readonly bool _adjusting;

    private System.Drawing.Rectangle _current;     // physical screen pixels
    private System.Drawing.Rectangle _grabbedRect; // _current when the drag began
    private Native.POINT _grab;
    private DragMode _mode = DragMode.None;
    private bool _left, _top, _right, _bottom;      // edges being resized

    /// <summary>The chosen region in physical screen pixels, or null if cancelled.</summary>
    public System.Drawing.Rectangle? Result { get; private set; }

    public RegionSelectWindow(System.Drawing.Rectangle? existing = null)
    {
        _screen = System.Windows.Forms.SystemInformation.VirtualScreen;
        _adjusting = existing != null;
        _current = existing ?? System.Drawing.Rectangle.Empty;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(80, 0, 0, 0));
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Cursor = Cursors.Cross;
        Title = AppInfo.Name + ": select area";

        _band = new System.Windows.Shapes.Rectangle
        {
            Stroke = Brushes.DodgerBlue,
            StrokeThickness = 2,
            Fill = new SolidColorBrush(Color.FromArgb(40, 30, 144, 255)),
            Visibility = Visibility.Collapsed
        };
        _canvas.Children.Add(_band);

        var hint = new TextBlock
        {
            Text = _adjusting
                ? "Drag an edge to resize, the middle to move, or outside to draw a new area. Enter to confirm, Esc to cancel."
                : "Drag to select the area to translate. Esc to cancel.",
            Foreground = Brushes.White,
            FontSize = 18,
            Background = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)),
            Padding = new Thickness(10, 6, 10, 6)
        };
        Canvas.SetLeft(hint, 24);
        Canvas.SetTop(hint, 24);
        _canvas.Children.Add(hint);
        Content = _canvas;

        SourceInitialized += (_, _) => CoverAllScreens();
        Loaded += (_, _) =>
        {
            CoverAllScreens();
            if (_adjusting) ShowBand();
            Activate();
            Focus();
        };
    }

    private void CoverAllScreens()
    {
        // Cover every monitor. Positions are set in physical pixels to avoid DPI rounding.
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, _screen.Left, _screen.Top, _screen.Width, _screen.Height, 0);
    }

    private double Scale
    {
        get
        {
            double s = VisualTreeHelper.GetDpi(this).DpiScaleX;
            return s > 0 ? s : 1;
        }
    }

    private static bool BigEnough(System.Drawing.Rectangle rect) => rect.Width >= MinSide && rect.Height >= MinSide;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Result = null;
            Close();
        }
        else if (e.Key == Key.Enter && _adjusting && BigEnough(_current))
        {
            Result = _current;
            Close();
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Native.GetCursorPos(out _grab);
        _grabbedRect = _current;
        _mode = DragMode.New;

        _mode = HitTest(_grab, out _left, out _top, out _right, out _bottom);

        CaptureMouse();
        UpdateDrag();
        base.OnMouseLeftButtonDown(e);
    }

    /// <summary>What a press at this point would do: resize by an edge or corner, move, or draw a new area.</summary>
    private DragMode HitTest(Native.POINT point, out bool left, out bool top, out bool right, out bool bottom)
    {
        left = top = right = bottom = false;
        if (!_adjusting || !BigEnough(_current)) return DragMode.New;
        if (!System.Drawing.Rectangle.Inflate(_current, GripPx, GripPx).Contains(point.X, point.Y)) return DragMode.New;

        left = Math.Abs(point.X - _current.Left) <= GripPx;
        right = !left && Math.Abs(point.X - _current.Right) <= GripPx;
        top = Math.Abs(point.Y - _current.Top) <= GripPx;
        bottom = !top && Math.Abs(point.Y - _current.Bottom) <= GripPx;
        return left || right || top || bottom ? DragMode.Resize : DragMode.Move;
    }

    /// <summary>Shows what a press here would do: resize arrows on an edge or corner, a move cursor inside.</summary>
    private void ShowCursorFor(Native.POINT point)
    {
        DragMode mode = HitTest(point, out bool left, out bool top, out bool right, out bool bottom);
        if (mode == DragMode.Move) Cursor = Cursors.SizeAll;
        else if (mode != DragMode.Resize) Cursor = Cursors.Cross;
        else if ((left && top) || (right && bottom)) Cursor = Cursors.SizeNWSE;
        else if ((right && top) || (left && bottom)) Cursor = Cursors.SizeNESW;
        else if (left || right) Cursor = Cursors.SizeWE;
        else Cursor = Cursors.SizeNS;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_mode == DragMode.None && _adjusting && Native.GetCursorPos(out Native.POINT hover)) ShowCursorFor(hover);
        if (_mode != DragMode.None) UpdateDrag();
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_mode != DragMode.None)
        {
            UpdateDrag();
            DragMode finished = _mode;
            _mode = DragMode.None;
            ReleaseMouseCapture();

            if (!_adjusting)
            {
                // A first selection is finished as soon as the mouse is released.
                Result = BigEnough(_current) ? _current : null;
                Close();
            }
            else if (!BigEnough(_current))
            {
                // Too small to be meant: put back what was there.
                _current = _grabbedRect;
                ShowBand();
            }
            else if (finished == DragMode.New)
            {
                ShowBand();
            }
        }
        base.OnMouseLeftButtonUp(e);
    }

    /// <summary>Works out the rectangle for the mouse's current position and shows it.</summary>
    private void UpdateDrag()
    {
        Native.GetCursorPos(out Native.POINT now);
        int dx = now.X - _grab.X, dy = now.Y - _grab.Y;
        System.Drawing.Rectangle start = _grabbedRect;

        switch (_mode)
        {
            case DragMode.New:
                _current = System.Drawing.Rectangle.FromLTRB(
                    Math.Min(_grab.X, now.X), Math.Min(_grab.Y, now.Y), Math.Max(_grab.X, now.X), Math.Max(_grab.Y, now.Y));
                break;
            case DragMode.Move:
                _current = new System.Drawing.Rectangle(start.Left + dx, start.Top + dy, start.Width, start.Height);
                break;
            case DragMode.Resize:
                int left = _left ? Math.Min(start.Left + dx, start.Right - MinSide) : start.Left;
                int top = _top ? Math.Min(start.Top + dy, start.Bottom - MinSide) : start.Top;
                int right = _right ? Math.Max(start.Right + dx, start.Left + MinSide) : start.Right;
                int bottom = _bottom ? Math.Max(start.Bottom + dy, start.Top + MinSide) : start.Bottom;
                _current = System.Drawing.Rectangle.FromLTRB(left, top, right, bottom);
                break;
        }
        ShowBand();
    }

    private void ShowBand()
    {
        double s = Scale;
        Canvas.SetLeft(_band, (_current.Left - _screen.Left) / s);
        Canvas.SetTop(_band, (_current.Top - _screen.Top) / s);
        _band.Width = Math.Max(0, _current.Width / s);
        _band.Height = Math.Max(0, _current.Height / s);
        _band.Visibility = Visibility.Visible;
    }
}
