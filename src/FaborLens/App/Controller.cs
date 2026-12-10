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

/// <summary>
/// The hub of the app. This file holds its state, start-up and the commands; the other
/// Controller.*.cs files hold one concern each (reading, areas, watching, pipeline and so on).
/// </summary>
internal sealed partial class Controller : IDisposable
{
    private const double ChangeThreshold = 1.5;
    private const int MinAreaSide = 20;
    private const int PeekHotkeyId = 7;
    private const int MaxCacheEntries = 20000;
    private const long MaxCacheFileBytes = 32 * 1024 * 1024;

    // The change watcher compares a 48 x 48 thumbnail, split into a 6 x 6 grid of tiles.
    private const int SignatureSize = 48;
    private const int TilesPerSide = 6;
    private const int TileCount = TilesPerSide * TilesPerSide;

    private readonly System.Windows.Application _app;
    private readonly Dictionary<string, string> _cache = new Dictionary<string, string>();
    private readonly Dictionary<string, OcrService?> _engines = new Dictionary<string, OcrService?>(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _timer = new DispatcherTimer();
    private readonly double[] _tileActivity = new double[TileCount];

    // Every hotkey in one place: its id, where its keys are stored, and what it runs.
    private readonly (int Id, Func<Settings, string> Keys, Action Run)[] _hotkeys;

    private Settings _settings = new Settings();
    private List<(string Tag, string Name)> _installed = new List<(string Tag, string Name)>();
    private List<OcrService> _autoCandidates = new List<OcrService>();
    private OcrService? _fixedEngine;   // set when the user picked a source language
    private OcrService? _regionEngine;  // the language detected for the current area
    private CloudVisionOcr? _vision;    // set when Google Cloud Vision is the chosen reader
    private ITranslator _translator = new GoogleFreeTranslator("en");
    private OverlayWindow? _overlay;
    private MainWindow? _window;
    private WF.NotifyIcon? _tray;
    private WF.ToolStripMenuItem? _liveItem;
    private HwndSource? _hotkeyWindow;

    private Rectangle? _region;
    private IntPtr _followWindow = IntPtr.Zero;
    private Point _followOffset;      // the area's corner within the followed window, when attached
    private Size _followAreaSize;     // the area's size when attached
    private Size _followWindowSize;   // the window's size when attached
    private PanelWindow? _panel;
    private bool _peeking;
    private uint _peekKey;
    private bool _hiddenWithWindow;
    private bool _live;
    private bool _busy;
    private bool _dirty;
    private bool _selecting;
    private bool _hasBlocks;
    private bool _exporting;
    private bool _saidStillRunning;
    private List<TextBlockInfo> _shownBlocks = new List<TextBlockInfo>();
    private byte[]? _lastSignature;
    private DateTime _lastChange = DateTime.MinValue;
    private DateTime _lastLiveRun = DateTime.MinValue;
    private DateTime _lastFailureNotice = DateTime.MinValue;
    private CancellationTokenSource? _cts;
    private string _lastDetail = "Select an area to begin.";
    private int _unsavedCacheEntries;

    public Controller(System.Windows.Application app)
    {
        _app = app;
        _hotkeys = new (int Id, Func<Settings, string> Keys, Action Run)[]
        {
            (1, s => s.HotkeySelect, SelectRegion),
            (2, s => s.HotkeyTranslate, TranslateNow),
            (3, s => s.HotkeyLive, ToggleLive),
            (4, s => s.HotkeyClear, ClearSelection),
            (5, s => s.HotkeyCopy, CopyOriginal),
            (6, s => s.HotkeyCopyImage, CopyImage),
            (PeekHotkeyId, s => s.HotkeyPeek, StartPeek)
        };
    }

    public Settings CurrentSettings => _settings;

    /// <summary>The OCR languages installed in Windows, for the source language list.</summary>
    public IReadOnlyList<(string Tag, string Name)> InstalledLanguages => _installed;

    /// <summary>Returns false when the app cannot run (no OCR language is installed at all).</summary>
    public bool Start(bool minimised)
    {
        _settings = Settings.Load();
        _installed = OcrService.InstalledLanguages();
        if (_installed.Count == 0)
            _lastDetail = "Windows has no language to read with yet. Open Settings and add one.";

        ConfigureOcr();
        _translator = TranslatorFactory.Create(_settings);
        LoadCache();

        _overlay = new OverlayWindow();
        _overlay.SetFont(_settings.FontFamily);

        Icon appIcon = LoadAppIcon();
        CreateTrayIcon(appIcon);
        CreateHotkeyWindow();
        RegisterHotkeys();

        System.Windows.Media.ImageSource? windowIcon = null;
        try
        {
            windowIcon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                appIcon.Handle, System.Windows.Int32Rect.Empty,
                System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        }
        catch (Exception ex) when (ex is ArgumentException || ex is ExternalException)
        {
            // The window simply keeps the default icon.
        }
        _window = new MainWindow(this, windowIcon);
        ApplyTheme();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
        // A model download reports its progress from another thread.
        ModelStore.Progress += (message, _) => _app.Dispatcher.BeginInvoke(new Action(() => UpdateState(message)));
        if (!minimised)
        {
            _window.Show();
            if (!_settings.WelcomeShown) _window.ShowWelcome();
        }
        if (_settings.CheckForUpdates) CheckForUpdate();

        _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(50, _settings.LivePollMs));
        _timer.Tick += (_, _) => OnWatchTick();
        UpdateState();
        return true;
    }

    /// <summary>Developer tool: saves pictures of every page to a folder (see Screenshots).</summary>
    public void RenderScreens(string folder)
    {
        if (_window == null) return;
        _window.Show();
        Screenshots.Render(_window, EnsurePanel(), folder);
    }

    // ----- Commands -----

    public void SelectRegion() => SelectRegionCore(null);

    /// <summary>Lets the current area be moved or resized, or a new one drawn.</summary>
    public void AdjustArea() => SelectRegionCore(_region);

    private void SelectRegionCore(Rectangle? existing)
    {
        if (_selecting || _exporting || _overlay == null) return;
        _selecting = true;
        try
        {
            CancelPipeline();
            _overlay.HideOverlay();
            _hasBlocks = false;

            var selector = new RegionSelectWindow(existing);
            selector.ShowDialog();
            if (selector.Result is Rectangle chosen)
            {
                UseRegion(chosen);
            }
            else if (_region is Rectangle previous)
            {
                _overlay.SetRegion(previous);
            }
        }
        finally
        {
            _selecting = false;
        }
    }

    /// <summary>Makes a rectangle (in screen pixels) the active area and translates it.</summary>
    private void UseRegion(Rectangle region, bool rememberForApp = true)
    {
        if (_overlay == null) return;
        _region = region;
        _regionEngine = null;
        _lastSignature = null;
        _hiddenWithWindow = false;
        Array.Clear(_tileActivity, 0, _tileActivity.Length);
        AttachToWindowUnder(region);
        if (rememberForApp) RememberAreaForApp(region);
        _overlay.SetRegion(region);
        if (PanelView) EnsurePanel().Place(region);
        if (_overlay.ExcludedFromCapture) _timer.Start();
        UpdateState();
        if (_live) MarkDirty();
        else _ = RunPipelineAsync();
    }

    public void TranslateNow()
    {
        if (_region == null)
        {
            // Using the area remembered for this app starts a translation itself.
            if (!TryRestoreAppArea()) SelectRegion();
            return;
        }
        _ = RunPipelineAsync();
    }

    public void ToggleLive()
    {
        if (_overlay == null) return;
        if (!_live && !_overlay.ExcludedFromCapture)
        {
            Notify("Live mode needs Windows 10 version 2004 or later. Translate on demand instead.");
            UpdateState();
            return;
        }

        if (!_live && _region == null)
        {
            if (!TryRestoreAppArea()) SelectRegion();
            if (_region == null) { UpdateState(); return; }
        }

        _live = !_live;
        if (_liveItem != null) _liveItem.Checked = _live;
        if (_live)
        {
            _lastSignature = null;
            MarkDirty();
        }
        UpdateState();
    }

    /// <summary>Removes the selected area completely, so nothing is selected or watched.</summary>
    public void ClearSelection()
    {
        _timer.Stop();
        CancelPipeline();
        _live = false;
        if (_liveItem != null) _liveItem.Checked = false;
        _dirty = false;
        _hasBlocks = false;
        _shownBlocks = new List<TextBlockInfo>();
        _region = null;
        _regionEngine = null;
        _followWindow = IntPtr.Zero;
        _lastSignature = null;
        _overlay?.HideOverlay();
        _panel?.Hide();
        UpdateState("Select an area to begin.");
    }

    /// <summary>Copies the original text under the mouse, or all of it when the mouse is elsewhere.</summary>
    public void CopyOriginal()
    {
        if (_shownBlocks.Count == 0) { Notify("Nothing to copy yet. Translate an area first."); return; }
        TextBlockInfo? under = BlockUnderCursor();
        string text = under != null ? under.Source : string.Join(Environment.NewLine, _shownBlocks.Select(b => b.Source));
        try
        {
            System.Windows.Clipboard.SetText(text);
            Notify(under != null ? "Copied the original text of that block." : "Copied all the original text in the area.");
        }
        catch (ExternalException)
        {
            Notify("The clipboard is busy. Try again.");
        }
    }

    // ----- Settings -----

    /// <summary>Saves the settings chosen in the window and applies them straight away.</summary>
    public void ApplySettings(Settings settings)
    {
        settings.Normalise();
        bool readingChanged = settings.ReadsDifferentlyFrom(_settings);
        // Stop work in flight first, so results from the old translator cannot land in the new cache.
        if (readingChanged) CancelPipeline();
        SaveCache();
        bool themeChanged = settings.Theme != _settings.Theme;
        _settings = settings;
        ConfigureOcr();
        if (!_settings.Save()) Notify("Could not save the settings. They apply until the app closes.");
        _translator = TranslatorFactory.Create(_settings);
        _overlay?.SetFont(_settings.FontFamily);
        _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(50, _settings.LivePollMs));
        LoadCache();
        RegisterHotkeys();
        if (!_settings.FollowWindow) _followWindow = IntPtr.Zero;
        if (themeChanged) ApplyTheme();
        if (!PanelView) _panel?.Hide();

        // Redo the current area when the languages, reader or translator changed.
        if (readingChanged && _region != null)
        {
            _overlay?.ClearBlocks();
            _hasBlocks = false;
            if (_live) MarkDirty();
            else _ = RunPipelineAsync();
        }
        UpdateState();
    }

    // ----- Misc -----

    private void Notify(string message)
    {
        try
        {
            _tray?.ShowBalloonTip(4000, AppInfo.Name, message, WF.ToolTipIcon.Info);
        }
        catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is ExternalException)
        {
            // A notification is a courtesy; failing to show one must not break the command.
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        CancelPipeline();
        SaveCache();
        Usage.Save();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
        UnregisterHotkeys();
        _hotkeyWindow?.Dispose();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
    }
}
