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

// The window, tray icon, hotkeys, theme and update check.
internal sealed partial class Controller
{
    // ----- Window, tray icon and hotkeys -----

    private static Icon LoadAppIcon()
    {
        try
        {
            string? path = Environment.ProcessPath;
            if (path != null)
            {
                Icon? icon = Icon.ExtractAssociatedIcon(path);
                if (icon != null) return icon;
            }
        }
        catch (Exception ex) when (ex is ArgumentException || ex is IOException)
        {
            // Fall back to the stock icon.
        }
        return SystemIcons.Application;
    }

    /// <summary>The translator that did the most recent work, for the status line.</summary>
    private string TranslatorName => _translator.Name;

    public void ShowWindow()
    {
        if (_window == null) return;
        _window.Show();
        if (_window.WindowState == System.Windows.WindowState.Minimized)
            _window.WindowState = System.Windows.WindowState.Normal;
        _window.Activate();
    }

    /// <summary>Called when the window is closed to the tray. Says so once, so the app does not seem to have quit.</summary>
    public void WindowHiddenToTray()
    {
        if (_saidStillRunning) return;
        _saidStillRunning = true;
        Notify("Still running in the tray. Right-click the icon for the menu, or to exit.");
    }

    public void Exit()
    {
        _window?.AllowClose();
        _panel?.AllowClose();
        _app.Shutdown();
    }

    private OverlayState CurrentState() =>
        _busy ? OverlayState.Working : _live ? OverlayState.Live : OverlayState.Idle;

    /// <summary>Pushes the current state to the overlay frame, the window and the tray tooltip.</summary>
    private void UpdateState(string? detail = null)
    {
        OverlayState state = CurrentState();
        if (detail != null) _lastDetail = detail;
        string status = _region == null ? "No area selected" : state switch
        {
            OverlayState.Working => "Translating...",
            OverlayState.Live => "Live",
            _ => "Ready"
        };
        string area = "";
        if (_region is Rectangle r)
        {
            area = r.Width + " × " + r.Height + " px";
            if (_followWindow != IntPtr.Zero) area += ", following its window";
        }
        _overlay?.SetState(state);
        _window?.SetStatus(state, _live, _region != null, status, area, _lastDetail);
        if (_tray != null) _tray.Text = AppInfo.Name + " - " + status;
    }

    private void CreateTrayIcon(Icon icon)
    {
        var menu = new WF.ContextMenuStrip();
        menu.Items.Add(new WF.ToolStripMenuItem(AppInfo.Name + " " + AppInfo.Version) { Enabled = false });
        menu.Items.Add("Open window", null, (_, _) => ShowWindow());
        menu.Items.Add(new WF.ToolStripSeparator());
        menu.Items.Add("Select area", null, (_, _) => SelectRegion());
        menu.Items.Add("Translate now", null, (_, _) => TranslateNow());
        _liveItem = new WF.ToolStripMenuItem("Live mode", null, (_, _) => ToggleLive());
        menu.Items.Add(_liveItem);
        menu.Items.Add("Adjust area", null, (_, _) => AdjustArea());
        menu.Items.Add("Clear area", null, (_, _) => ClearSelection());
        menu.Items.Add(new WF.ToolStripSeparator());
        menu.Items.Add("Copy area as image", null, (_, _) => CopyImage());
        menu.Items.Add("Save area as image...", null, (_, _) => SaveImage());
        menu.Items.Add(new WF.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Exit());

        _tray = new WF.NotifyIcon
        {
            Icon = icon,
            Text = AppInfo.Name,
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.DoubleClick += (_, _) => ShowWindow();
    }

    private void CreateHotkeyWindow()
    {
        var parameters = new HwndSourceParameters("FaborLensHotkeys")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _hotkeyWindow = new HwndSource(parameters);
        _hotkeyWindow.AddHook(HotkeyHook);
    }

    /// <summary>Registers the hotkeys from the settings, replacing any registered before.</summary>
    private void RegisterHotkeys()
    {
        if (_hotkeyWindow == null) return;
        IntPtr handle = _hotkeyWindow.Handle;
        UnregisterHotkeys();

        var failed = new List<string>();
        foreach ((int Id, Func<Settings, string> Keys, Action Run) hotkey in _hotkeys)
        {
            string keys = hotkey.Keys(_settings);
            if (string.IsNullOrWhiteSpace(keys)) continue; // left blank on purpose
            if (!Hotkey.TryParse(keys, out uint modifiers, out uint key)
                || !Native.RegisterHotKey(handle, hotkey.Id, modifiers | Native.MOD_NOREPEAT, key))
            {
                failed.Add(keys);
            }
            else if (hotkey.Id == PeekHotkeyId)
            {
                _peekKey = key; // watched while held, to know when to stop peeking
            }
        }
        if (failed.Count > 0)
            Notify("Could not register: " + string.Join(", ", failed) + ". Another app may be using them.");
    }

    private void UnregisterHotkeys()
    {
        if (_hotkeyWindow == null) return;
        foreach ((int Id, Func<Settings, string> Keys, Action Run) hotkey in _hotkeys)
            Native.UnregisterHotKey(_hotkeyWindow.Handle, hotkey.Id);
    }

    private IntPtr HotkeyHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            foreach ((int Id, Func<Settings, string> Keys, Action Run) hotkey in _hotkeys)
            {
                if (hotkey.Id != id) continue;
                // Run after this window message returns; SelectRegion opens a modal window.
                _app.Dispatcher.BeginInvoke(hotkey.Run);
                break;
            }
            handled = true;
        }
        return IntPtr.Zero;
    }

    // ----- Theme, updates and the welcome page -----

    private void ApplyTheme()
    {
        bool dark = Theme.IsDark(_settings.Theme);
        if (_window != null) Theme.Apply(_window, dark);
        if (_panel != null) Theme.Apply(_panel, dark);
    }

    private void OnSystemPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        // Windows switched between light and dark; follow it when set to "system".
        if (e.Category == Microsoft.Win32.UserPreferenceCategory.General && _settings.Theme == "system")
            _app.Dispatcher.BeginInvoke(new Action(ApplyTheme));
    }

    private async void CheckForUpdate()
    {
        string? version = await Updates.NewerVersionAsync();
        if (version == null) return;
        _window?.ShowUpdate(version);
        Notify("Version " + version + " of " + AppInfo.Name + " is available.");
    }

    /// <summary>Finishes the first-run welcome page with the language the user chose.</summary>
    public void CompleteWelcome(string targetCode)
    {
        Settings next = _settings.Clone();
        next.TargetLang = targetCode;
        next.WelcomeShown = true;
        ApplySettings(next);
    }
}
