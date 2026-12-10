using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace FaborLens;

// Where the area is: saved areas, areas remembered per app, and following a window.
internal sealed partial class Controller
{
    // ----- Remembering the area for each app -----

    /// <summary>The program name behind a window, such as "chrome", or null when it cannot be read.</summary>
    private static string? ProcessNameOf(IntPtr window)
    {
        try
        {
            Native.GetWindowThreadProcessId(window, out uint processId);
            if (processId == 0 || processId == (uint)Environment.ProcessId) return null;
            using Process process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Notes where the area sits in its window, so it can be put back the next time that app is used.</summary>
    private void RememberAreaForApp(Rectangle region)
    {
        if (!_settings.RememberAppAreas || _followWindow == IntPtr.Zero) return;
        if (_followWindowSize.Width <= 0 || _followWindowSize.Height <= 0) return;
        string? name = ProcessNameOf(_followWindow);
        if (name == null) return;

        double w = _followWindowSize.Width, h = _followWindowSize.Height;
        var area = new AppArea
        {
            Process = name,
            X = Math.Clamp(_followOffset.X / w, 0, 1),
            Y = Math.Clamp(_followOffset.Y / h, 0, 1),
            Width = Math.Clamp(region.Width / w, 0.001, 1),
            Height = Math.Clamp(region.Height / h, 0.001, 1)
        };
        _settings.AppAreas.RemoveAll(a => string.Equals(a.Process, name, StringComparison.OrdinalIgnoreCase));
        _settings.AppAreas.Insert(0, area);
        if (_settings.AppAreas.Count > 50) _settings.AppAreas.RemoveRange(50, _settings.AppAreas.Count - 50);
        _settings.Save();
    }

    /// <summary>
    /// Uses the area remembered for the app in front, if there is one. Works from a hotkey;
    /// from this app's own window the app in front is this one, so there is nothing to restore.
    /// </summary>
    private bool TryRestoreAppArea()
    {
        if (!_settings.RememberAppAreas || _overlay == null) return false;
        IntPtr front = Native.GetForegroundWindow();
        if (front == IntPtr.Zero) return false;
        IntPtr root = Native.GetAncestor(front, Native.GA_ROOT);
        if (root == IntPtr.Zero || Native.IsIconic(root)) return false;
        string? name = ProcessNameOf(root);
        if (name == null) return false;
        AppArea? area = _settings.AppAreas.Find(a => string.Equals(a.Process, name, StringComparison.OrdinalIgnoreCase));
        if (area == null || !Native.GetWindowRect(root, out Native.RECT rect)) return false;

        int w = rect.Right - rect.Left, h = rect.Bottom - rect.Top;
        var wanted = new Rectangle(
            rect.Left + (int)Math.Round(area.X * w), rect.Top + (int)Math.Round(area.Y * h),
            (int)Math.Round(area.Width * w), (int)Math.Round(area.Height * h));
        Rectangle visible = Rectangle.Intersect(wanted, WF.SystemInformation.VirtualScreen);
        if (visible.Width < MinAreaSide || visible.Height < MinAreaSide) return false;

        CancelPipeline();
        UseRegion(visible, rememberForApp: false);
        return true;
    }

    // ----- Saved areas -----

    public void SaveCurrentArea()
    {
        if (_region is not Rectangle r) return;
        int number = _settings.SavedAreas.Count + 1;
        _settings.SavedAreas.Add(new SavedArea
        {
            Name = "Area " + number + " (" + r.Width + " × " + r.Height + ")",
            X = r.X,
            Y = r.Y,
            Width = r.Width,
            Height = r.Height
        });
        _settings.Save();
    }

    public void UseSavedArea(int index)
    {
        if (index < 0 || index >= _settings.SavedAreas.Count) return;
        SavedArea area = _settings.SavedAreas[index];

        // The values come from a file, and the monitors may have changed since the area was
        // saved, so keep only the part that is on screen. This also bounds the capture size.
        var saved = new Rectangle(area.X, area.Y, Math.Max(0, area.Width), Math.Max(0, area.Height));
        Rectangle visible = Rectangle.Intersect(saved, WF.SystemInformation.VirtualScreen);
        if (visible.Width < MinAreaSide || visible.Height < MinAreaSide)
        {
            Notify("That saved area is no longer on screen.");
            return;
        }
        CancelPipeline();
        UseRegion(visible);
    }

    public void RemoveSavedArea(int index)
    {
        if (index < 0 || index >= _settings.SavedAreas.Count) return;
        _settings.SavedAreas.RemoveAt(index);
        _settings.Save();
    }

    // ----- Following a window -----

    /// <summary>Remembers which window the area was drawn on, so the area can move with it.</summary>
    private void AttachToWindowUnder(Rectangle region)
    {
        _followWindow = IntPtr.Zero;
        if (!_settings.FollowWindow) return;
        try
        {
            var centre = new Native.POINT { X = region.Left + region.Width / 2, Y = region.Top + region.Height / 2 };
            IntPtr hit = Native.WindowFromPoint(centre);
            if (hit == IntPtr.Zero) return;
            IntPtr root = Native.GetAncestor(hit, Native.GA_ROOT);
            if (root == IntPtr.Zero) return;

            // Never attach to this app's own windows.
            Native.GetWindowThreadProcessId(root, out uint processId);
            if (processId == (uint)Environment.ProcessId) return;

            if (!Native.GetWindowRect(root, out Native.RECT rect)) return;
            _followWindow = root;
            _followOffset = new Point(region.Left - rect.Left, region.Top - rect.Top);
            _followAreaSize = region.Size;
            _followWindowSize = new Size(rect.Right - rect.Left, rect.Bottom - rect.Top);
        }
        catch
        {
            _followWindow = IntPtr.Zero;
        }
    }

    /// <summary>
    /// Where the area belongs now that its window is at a new place or size: the same spot in
    /// proportion. The offset and sizes are as they were when the area was attached.
    /// </summary>
    internal static Rectangle ScaleArea(Point offset, Size areaSize, Size windowSizeThen, Rectangle windowNow)
    {
        double sx = (double)windowNow.Width / windowSizeThen.Width, sy = (double)windowNow.Height / windowSizeThen.Height;
        return new Rectangle(
            windowNow.Left + (int)Math.Round(offset.X * sx),
            windowNow.Top + (int)Math.Round(offset.Y * sy),
            Math.Max(MinAreaSide, (int)Math.Round(areaSize.Width * sx)),
            Math.Max(MinAreaSide, (int)Math.Round(areaSize.Height * sy)));
    }

    /// <summary>Moves the area with its window. Returns false when this tick should do nothing more.</summary>
    private bool FollowWindowStep()
    {
        if (_followWindow == IntPtr.Zero || _overlay == null || _region is not Rectangle region) return true;

        if (!Native.IsWindow(_followWindow))
        {
            // The window was closed; keep the area where it is.
            _followWindow = IntPtr.Zero;
            UpdateState();
            return true;
        }

        if (Native.IsIconic(_followWindow))
        {
            if (!_hiddenWithWindow)
            {
                _hiddenWithWindow = true;
                CancelPipeline();
                _overlay.HideOverlay();
                _hasBlocks = false;
            }
            return false;
        }

        if (!Native.GetWindowRect(_followWindow, out Native.RECT rect)) return true;
        int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
        if (width <= 0 || height <= 0 || _followWindowSize.Width <= 0 || _followWindowSize.Height <= 0) return true;

        // When the window is resized the area keeps its place in proportion. At the original
        // size both ratios are exactly 1, so the area is not nudged by rounding.
        Rectangle moved = ScaleArea(_followOffset, _followAreaSize, _followWindowSize,
            Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom));
        if (_hiddenWithWindow || moved != region)
        {
            _hiddenWithWindow = false;
            _region = moved;
            CancelPipeline();
            _overlay.SetRegion(moved);
            if (PanelView) EnsurePanel().Place(moved);
            _hasBlocks = false;
            _lastSignature = null;
            if (_live) MarkDirty();
            return false;
        }
        return true;
    }
}
