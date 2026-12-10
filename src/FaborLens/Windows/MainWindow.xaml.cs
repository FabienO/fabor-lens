using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FaborLens;

/// <summary>
/// The app's window. It has three pages shown one at a time: the main page with the commands,
/// the settings page (four tabs), and a welcome page on first run.
/// </summary>
internal partial class MainWindow : Window
{
    private readonly Controller _controller;
    private readonly List<string> _sourceTags = new List<string>();
    private readonly List<string> _packTags = new List<string>();
    private bool _loading;
    private bool _exiting;

    public MainWindow(Controller controller, ImageSource? icon)
    {
        InitializeComponent();
        _controller = controller;
        if (icon != null) Icon = icon;
        FooterText.Text = "Version " + AppInfo.Version + ". Closing this window keeps the app in the tray.";

        // The title bar can only be themed once the window has a handle.
        SourceInitialized += (_, _) => Theme.Apply(this, Theme.IsDark(_controller.CurrentSettings.Theme));

        _loading = true;
        foreach ((string Code, string Name) target in LanguageCodes.Targets)
        {
            TargetCombo.Items.Add(target.Name);
            WelcomeTargetCombo.Items.Add(target.Name);
        }
        foreach ((string Tag, string Name) pack in LanguagePacks.Known) WelcomePackCombo.Items.Add(pack.Name);
        WelcomePackCombo.SelectedIndex = 0;
        FillLanguageLists();
        LoadSettings(controller.CurrentSettings);
        RefreshSavedAreas();
        _loading = false;

        WireCommands();
        WireSettings();
        WireWelcome();
    }

    // ----- Pages -----

    private void ShowPage(FrameworkElement page)
    {
        MainPage.Visibility = page == MainPage ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = page == SettingsPage ? Visibility.Visible : Visibility.Collapsed;
        WelcomePage.Visibility = page == WelcomePage ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowTab()
    {
        PanelTranslate.Visibility = TabTranslate.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelRead.Visibility = TabRead.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelBehaviour.Visibility = TabBehaviour.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelHotkeys.Visibility = TabHotkeys.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Shows the first-run welcome page.</summary>
    public void ShowWelcome()
    {
        RefreshWelcome();
        ShowPage(WelcomePage);
    }

    /// <summary>Called by the controller when a newer release has been found.</summary>
    public void ShowUpdate(string version)
    {
        UpdateButton.Content = "Get " + version;
        UpdateButton.ToolTip = "Opens the download page";
        UpdateButton.Visibility = Visibility.Visible;
    }

    /// <summary>Shows one named page or settings tab. Used by the developer screenshot tool.</summary>
    internal void ShowScreen(string name)
    {
        _loading = true; // nothing chosen here should be saved
        if (name == "welcome")
        {
            ShowWelcome();
        }
        else if (name.StartsWith("settings-", StringComparison.Ordinal))
        {
            TabTranslate.IsChecked = name == "settings-translate";
            TabRead.IsChecked = name == "settings-read";
            TabBehaviour.IsChecked = name == "settings-behaviour";
            TabHotkeys.IsChecked = name == "settings-hotkeys";
            ProviderOnDevice.IsChecked = true; // so the models panel is in the picture
            ShowKeyPanels();
            ShowTab();
            ShowStatusTags();
            ShowPage(SettingsPage);
        }
        else
        {
            ShowPage(MainPage);
        }
        _loading = false;
    }

    // ----- Wiring -----

    private void WireCommands()
    {
        SelectButton.Click += (_, _) => _controller.SelectRegion();
        TranslateButton.Click += (_, _) => _controller.TranslateNow();
        LiveToggle.Click += (_, _) => _controller.ToggleLive();
        AdjustButton.Click += (_, _) => _controller.AdjustArea();
        ClearButton.Click += (_, _) => _controller.ClearSelection();
        CopyImageButton.Click += (_, _) => _controller.CopyImage();
        SaveImageButton.Click += (_, _) => _controller.SaveImage();
        ExitButton.Click += (_, _) => _controller.Exit();
        UpdateButton.Click += (_, _) => OpenInBrowser(Updates.ReleasesPage);

        SettingsButton.Click += (_, _) =>
        {
            ShowStatusTags();
            ShowPage(SettingsPage);
        };
        BackButton.Click += (_, _) => ShowPage(MainPage);

        SaveAreaButton.Click += (_, _) =>
        {
            _controller.SaveCurrentArea();
            RefreshSavedAreas();
        };
        RemoveAreaButton.Click += (_, _) =>
        {
            _controller.RemoveSavedArea(AreasCombo.SelectedIndex - 1);
            RefreshSavedAreas();
        };
        AreasCombo.SelectionChanged += (_, _) =>
        {
            if (_loading || AreasCombo.SelectedIndex <= 0) return;
            _controller.UseSavedArea(AreasCombo.SelectedIndex - 1);
        };

        SourceCombo.SelectionChanged += (_, _) => Apply();
        TargetCombo.SelectionChanged += (_, _) => Apply();
    }

    /// <summary>Settings apply as soon as they change; there is no Save button.</summary>
    private void WireSettings()
    {
        foreach (RadioButton tab in new[] { TabTranslate, TabRead, TabBehaviour, TabHotkeys })
            tab.Checked += (_, _) => ShowTab();

        foreach (RadioButton choice in new[] { ProviderGoogle, ProviderOnDevice, ProviderMicrosoft, ProviderDeepL, ProviderClaude, ReaderWindows, ReaderVision })
        {
            choice.Click += (_, _) =>
            {
                ShowKeyPanels();
                Apply();
            };
        }
        foreach (RadioButton choice in new[] { ThemeSystem, ThemeLight, ThemeDark, ViewOverlay, ViewPanel })
            choice.Click += (_, _) => Apply();

        foreach (PasswordBox box in new[] { MicrosoftKeyBox, DeepLKeyBox, ClaudeKeyBox, VisionKeyBox })
            box.LostFocus += (_, _) => Apply();
        MicrosoftRegionBox.LostFocus += (_, _) => Apply();

        foreach (CheckBox check in new[] { FallbackCheck, CapCheck, FollowCheck, RememberCheck, UpdateCheck, MovingCheck })
            check.Click += (_, _) => Apply();
        StartupCheck.Click += (_, _) =>
        {
            StartupRegistration.Set(StartupCheck.IsChecked == true);
            StartupCheck.IsChecked = StartupRegistration.IsEnabled; // show what actually happened
        };

        SettleSlider.ValueChanged += (_, _) => SettleLabel.Text = ((int)SettleSlider.Value) + " ms";
        SettleSlider.LostMouseCapture += (_, _) => Apply();
        SettleSlider.KeyUp += (_, _) => Apply();

        foreach (TextBox box in HotkeyBoxes()) box.PreviewKeyDown += OnHotkeyBoxKeyDown;

        // On-device language models
        ModelCombo.SelectionChanged += (_, _) => ShowModelButtons();
        ModelDownloadButton.Click += async (_, _) =>
        {
            int index = ModelCombo.SelectedIndex;
            if (index < 0) return;
            ModelDownloadButton.IsEnabled = false;
            ModelRemoveButton.IsEnabled = false;
            ModelProgress.Value = 0;
            ModelProgress.Visibility = Visibility.Visible;
            ModelNote.Text = "Starting the download...";
            try
            {
                await ModelStore.LoadAsync(ModelStore.Available[index].Repository);
                ModelProgress.Visibility = Visibility.Collapsed;
                FillModels(index, "Downloaded and checked. " + ModelStore.Available[index].Name + " is ready to use.");
            }
            catch (Exception ex)
            {
                // Whatever went wrong (no connection, disk full, bad checksum), say so and let them retry.
                ModelProgress.Visibility = Visibility.Collapsed;
                FillModels(index, "The download failed: " + ex.Message);
            }
        };
        ModelRemoveButton.Click += (_, _) =>
        {
            int index = ModelCombo.SelectedIndex;
            if (index < 0) return;
            try
            {
                ModelStore.Remove(ModelStore.Available[index].Repository);
                FillModels(index, null);
            }
            catch (Exception ex) when (Protection.IsStorageError(ex))
            {
                FillModels(index, "Could not remove it: " + ex.Message);
            }
        };
        ModelStore.Progress += (message, fraction) => Dispatcher.BeginInvoke(new Action(() =>
        {
            ModelNote.Text = message;
            ModelProgress.Value = fraction * 100;
        }));

        InstallPackButton.Click += async (_, _) =>
        {
            int index = PackCombo.SelectedIndex;
            if (index < 0 || index >= _packTags.Count) return;
            await InstallPackAsync(_packTags[index], InstallPackButton, PackProgress, PackNote);
        };
    }

    private void WireWelcome()
    {
        WelcomePackCombo.SelectionChanged += (_, _) => RefreshWelcome();
        WelcomeInstallButton.Click += async (_, _) =>
        {
            int index = WelcomePackCombo.SelectedIndex;
            if (index < 0 || index >= LanguagePacks.Known.Length) return;
            await InstallPackAsync(LanguagePacks.Known[index].Tag, WelcomeInstallButton, WelcomeProgress, WelcomePackNote);
        };
        WelcomeDoneButton.Click += (_, _) =>
        {
            int target = Math.Max(0, WelcomeTargetCombo.SelectedIndex);
            _controller.CompleteWelcome(LanguageCodes.Targets[target].Code);
            _loading = true;
            LoadSettings(_controller.CurrentSettings);
            _loading = false;
            ShowPage(MainPage);
        };
    }

    private TextBox[] HotkeyBoxes() => new[]
    {
        HotkeySelectBox, HotkeyTranslateBox, HotkeyLiveBox, HotkeyClearBox, HotkeyCopyBox, HotkeyCopyImageBox, HotkeyPeekBox
    };

    /// <summary>
    /// Installs a language, showing a moving bar while Windows works (it gives no percentage)
    /// and a sentence saying how it went when it finishes.
    /// </summary>
    private async System.Threading.Tasks.Task InstallPackAsync(string tag, Button button, ProgressBar bar, TextBlock note)
    {
        button.IsEnabled = false;
        bar.Visibility = Visibility.Visible;
        note.Text = "Installing. Approve the Windows prompt, then wait while Windows downloads the language. This can take a few minutes.";
        string outcome = "";
        try
        {
            outcome = await _controller.InstallLanguagePackAsync(tag);
        }
        finally
        {
            bar.Visibility = Visibility.Collapsed;
            button.IsEnabled = true;
            RefreshWelcome(); // may change which buttons are enabled, and resets the welcome note
            note.Text = outcome;
        }
    }

    private static void OpenInBrowser(string address)
    {
        try
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
        {
            // No browser to open it with; nothing useful to do.
        }
    }

    // ----- Filling the controls -----

    /// <summary>Fills the "From" list with the installed languages, and the list of ones that can be added.</summary>
    private void FillLanguageLists()
    {
        SourceCombo.Items.Clear();
        _sourceTags.Clear();
        SourceCombo.Items.Add("Auto-detect");
        _sourceTags.Add("auto");
        foreach ((string Tag, string Name) language in _controller.InstalledLanguages)
        {
            SourceCombo.Items.Add(language.Name);
            _sourceTags.Add(language.Tag);
        }

        InstalledList.Children.Clear();
        foreach ((string Tag, string Name) language in _controller.InstalledLanguages)
            InstalledList.Children.Add(InstalledRow(language.Tag, language.Name));
        if (_controller.InstalledLanguages.Count == 0)
            InstalledList.Children.Add(new TextBlock { Text = "None yet. Add one below.", Margin = new Thickness(2, 0, 0, 0) });

        PackCombo.Items.Clear();
        _packTags.Clear();
        foreach ((string Tag, string Name) pack in _controller.MissingLanguagePacks)
        {
            PackCombo.Items.Add(pack.Name);
            _packTags.Add(pack.Tag);
        }
        PackCombo.SelectedIndex = _packTags.Count > 0 ? 0 : -1;
        InstallPackButton.IsEnabled = _packTags.Count > 0;
    }

    /// <summary>One installed language with its Uninstall button.</summary>
    private FrameworkElement InstalledRow(string tag, string name)
    {
        var button = new Button
        {
            Content = "Uninstall",
            Style = (Style)FindResource("QuietButton"),
            IsEnabled = LanguagePacks.CapabilityTagFor(tag) != null
        };
        button.Click += async (_, _) => await UninstallPackAsync(tag, name);
        DockPanel.SetDock(button, Dock.Right);

        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        row.Children.Add(button);
        row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0) });
        return row;
    }

    private async System.Threading.Tasks.Task UninstallPackAsync(string tag, string name)
    {
        // This changes Windows itself, so make sure that is understood before going any further.
        MessageBoxResult answer = MessageBox.Show(this,
            "Uninstall " + name + " from Windows?\n\n"
            + "This removes the language's text reader from this PC, not only from " + AppInfo.Name + ". "
            + "Other apps that read text from the screen, such as Snipping Tool, will lose it too.\n\n"
            + "You can install it again later.",
            "Uninstall a Windows language", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        InstalledList.IsEnabled = false;
        PackProgress.Visibility = Visibility.Visible;
        PackNote.Text = "Removing " + name + " from Windows. Approve the Windows prompt, then wait.";
        string outcome = "";
        try
        {
            outcome = await _controller.UninstallLanguagePackAsync(tag);
        }
        finally
        {
            PackProgress.Visibility = Visibility.Collapsed;
            InstalledList.IsEnabled = true;
            PackNote.Text = outcome;
        }
    }

    /// <summary>Called by the controller after a language has been installed or removed.</summary>
    public void RefreshLanguages()
    {
        bool wasLoading = _loading;
        _loading = true;
        FillLanguageLists();
        SelectSource(_controller.CurrentSettings.SourceLang);
        RefreshWelcome();
        _loading = wasLoading;
    }

    private void SelectSource(string tag)
    {
        int source = _sourceTags.FindIndex(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
        SourceCombo.SelectedIndex = source < 0 ? 0 : source;
    }

    private void RefreshWelcome()
    {
        int index = Math.Max(0, WelcomePackCombo.SelectedIndex);
        bool installed = _controller.IsLanguageInstalled(LanguagePacks.Known[index].Tag);
        WelcomeInstallButton.IsEnabled = !installed;
        WelcomePackNote.Text = installed
            ? "Windows can already read this language."
            : "Windows needs a language pack to read this. Install asks for administrator permission and takes a few minutes.";
        WelcomeTryText.Text = "Press " + _controller.CurrentSettings.HotkeySelect
            + " and drag a box over some text. Turn on Live to keep translating as you scroll.";
    }

    private void LoadSettings(Settings settings)
    {
        SelectSource(settings.SourceLang);
        int target = Array.FindIndex(LanguageCodes.Targets,
            t => string.Equals(t.Code, settings.TargetLang, StringComparison.OrdinalIgnoreCase));
        TargetCombo.SelectedIndex = target < 0 ? 0 : target;
        WelcomeTargetCombo.SelectedIndex = TargetCombo.SelectedIndex;

        ProviderGoogle.IsChecked = settings.Provider == "google";
        ProviderOnDevice.IsChecked = settings.Provider == "ondevice";
        ProviderMicrosoft.IsChecked = settings.Provider == "microsoft";
        ProviderDeepL.IsChecked = settings.Provider == "deepl";
        ProviderClaude.IsChecked = settings.Provider == "claude";
        MicrosoftKeyBox.Password = settings.MicrosoftKey;
        MicrosoftRegionBox.Text = settings.MicrosoftRegion;
        DeepLKeyBox.Password = settings.DeepLKey;
        ClaudeKeyBox.Password = settings.ClaudeKey;
        FallbackCheck.IsChecked = settings.UseFallback;
        CapCheck.IsChecked = settings.StopAtFreeAllowance;

        ReaderVision.IsChecked = settings.OcrEngine == "googlevision";
        ReaderWindows.IsChecked = settings.OcrEngine != "googlevision";
        VisionKeyBox.Password = settings.GoogleVisionKey;
        ShowKeyPanels();

        ThemeSystem.IsChecked = settings.Theme == "system";
        ThemeLight.IsChecked = settings.Theme == "light";
        ThemeDark.IsChecked = settings.Theme == "dark";
        ViewPanel.IsChecked = settings.ViewMode == "panel";
        ViewOverlay.IsChecked = settings.ViewMode != "panel";
        FollowCheck.IsChecked = settings.FollowWindow;
        RememberCheck.IsChecked = settings.RememberAppAreas;
        StartupCheck.IsChecked = StartupRegistration.IsEnabled;
        UpdateCheck.IsChecked = settings.CheckForUpdates;
        MovingCheck.IsChecked = settings.IgnoreMovingParts;

        SettleSlider.Value = Math.Max(SettleSlider.Minimum, Math.Min(SettleSlider.Maximum, settings.LiveSettleMs));
        SettleLabel.Text = ((int)SettleSlider.Value) + " ms";

        HotkeySelectBox.Text = settings.HotkeySelect;
        HotkeyTranslateBox.Text = settings.HotkeyTranslate;
        HotkeyLiveBox.Text = settings.HotkeyLive;
        HotkeyClearBox.Text = settings.HotkeyClear;
        HotkeyCopyBox.Text = settings.HotkeyCopy;
        HotkeyCopyImageBox.Text = settings.HotkeyCopyImage;
        HotkeyPeekBox.Text = settings.HotkeyPeek;
        ShowHotkeyHints(settings);
        ShowStatusTags();
    }

    /// <summary>Lists the on-device models, showing which are on this PC and how much space they use.</summary>
    private void FillModels(int select, string? note)
    {
        ModelCombo.Items.Clear();
        long total = 0;
        foreach ((string Repository, string Name) model in ModelStore.Available)
        {
            long size = ModelStore.SizeOnDisk(model.Repository);
            total += size;
            ModelCombo.Items.Add(size > 0 ? model.Name + " (downloaded, " + Megabytes(size) + ")" : model.Name);
        }
        ModelCombo.SelectedIndex = Math.Clamp(select, 0, ModelStore.Available.Length - 1);
        ModelNote.Text = note ?? (total > 0
            ? "Using " + Megabytes(total) + " in all. A model is also downloaded by itself the first time it is needed."
            : "None downloaded yet. A model is downloaded by itself the first time it is needed, or get one ready here.");
        ShowModelButtons();
    }

    private void ShowModelButtons()
    {
        int index = ModelCombo.SelectedIndex;
        bool downloaded = index >= 0 && ModelStore.IsDownloaded(ModelStore.Available[index].Repository);
        ModelDownloadButton.IsEnabled = index >= 0 && !downloaded;
        ModelRemoveButton.IsEnabled = downloaded;
    }

    private static string Megabytes(long bytes) => Math.Max(1, bytes / (1024 * 1024)) + " MB";

    /// <summary>The key boxes are only shown under the choice that is selected.</summary>
    private void ShowKeyPanels()
    {
        OnDevicePanel.Visibility = ProviderOnDevice.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        MicrosoftPanel.Visibility = ProviderMicrosoft.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        DeepLPanel.Visibility = ProviderDeepL.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ClaudePanel.Visibility = ProviderClaude.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        VisionPanel.Visibility = ReaderVision.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Shows which services are ready to use and how much each has been used this month.</summary>
    private void ShowStatusTags()
    {
        static string Status(bool ready) => ready ? "Ready" : "Add key";
        ProviderGoogleTag.Text = Status(true);
        ProviderOnDeviceTag.Text = "Into English only";
        FillModels(Math.Max(0, ModelCombo.SelectedIndex), null);
        ProviderMicrosoftTag.Text = Status(MicrosoftKeyBox.Password.Trim().Length > 0);
        ProviderDeepLTag.Text = Status(DeepLKeyBox.Password.Trim().Length > 0);
        ProviderClaudeTag.Text = Status(ClaudeKeyBox.Password.Trim().Length > 0);
        ReaderWindowsTag.Text = _controller.InstalledLanguages.Count > 0 ? "Ready" : "Add a language";
        ReaderVisionTag.Text = Status(VisionKeyBox.Password.Trim().Length > 0);

        ProviderGoogleUsage.Text = Usage.Describe("Google");
        ProviderMicrosoftUsage.Text = Usage.Describe("Microsoft");
        ProviderDeepLUsage.Text = Usage.Describe("DeepL");
        ProviderClaudeUsage.Text = Usage.Describe("Claude");
    }

    private void ShowHotkeyHints(Settings settings)
    {
        SelectHint.Text = settings.HotkeySelect;
        TranslateButton.ToolTip = settings.HotkeyTranslate;
        LiveToggle.ToolTip = settings.HotkeyLive;
        ClearButton.ToolTip = settings.HotkeyClear;
        CopyImageButton.ToolTip = settings.HotkeyCopyImage;
    }

    private void RefreshSavedAreas()
    {
        bool wasLoading = _loading;
        _loading = true;
        AreasCombo.Items.Clear();
        AreasCombo.Items.Add("Saved areas");
        foreach (SavedArea area in _controller.CurrentSettings.SavedAreas) AreasCombo.Items.Add(area.Name);
        AreasCombo.SelectedIndex = 0;
        _loading = wasLoading;
    }

    // ----- Reading the controls -----

    /// <summary>Records the key combination pressed in a hotkey box.</summary>
    private void OnHotkeyBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box) return;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab) return; // let Tab move between boxes
        e.Handled = true;

        if (key == Key.Back || key == Key.Delete)
        {
            box.Text = "";
            Apply();
            return;
        }

        string? name = null;
        if (key >= Key.A && key <= Key.Z) name = key.ToString();
        else if (key >= Key.D0 && key <= Key.D9) name = ((int)(key - Key.D0)).ToString();
        else if (key >= Key.F1 && key <= Key.F12) name = key.ToString();
        if (name == null) return; // a modifier on its own, or a key that is not supported

        ModifierKeys modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None) return; // a bare key would swallow ordinary typing

        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(name);
        box.Text = string.Join("+", parts);
        Apply();
    }

    /// <summary>Builds settings from the controls and applies them if anything changed.</summary>
    private void Apply()
    {
        if (_loading) return;
        Settings current = _controller.CurrentSettings;
        Settings next = current.Clone();

        next.SourceLang = _sourceTags[Math.Max(0, SourceCombo.SelectedIndex)];
        next.TargetLang = LanguageCodes.Targets[Math.Max(0, TargetCombo.SelectedIndex)].Code;

        next.MicrosoftKey = MicrosoftKeyBox.Password.Trim();
        next.MicrosoftRegion = MicrosoftRegionBox.Text.Trim();
        next.DeepLKey = DeepLKeyBox.Password.Trim();
        next.ClaudeKey = ClaudeKeyBox.Password.Trim();
        next.GoogleVisionKey = VisionKeyBox.Password.Trim();

        // A translator or reader that needs a key is only switched on once the key is entered.
        next.Provider = ProviderOnDevice.IsChecked == true ? "ondevice"
                      : ProviderMicrosoft.IsChecked == true && next.MicrosoftKey.Length > 0 ? "microsoft"
                      : ProviderDeepL.IsChecked == true && next.DeepLKey.Length > 0 ? "deepl"
                      : ProviderClaude.IsChecked == true && next.ClaudeKey.Length > 0 ? "claude"
                      : "google";
        next.OcrEngine = ReaderVision.IsChecked == true && next.GoogleVisionKey.Length > 0 ? "googlevision" : "windows";
        next.UseFallback = FallbackCheck.IsChecked == true;
        next.StopAtFreeAllowance = CapCheck.IsChecked == true;

        next.Theme = ThemeLight.IsChecked == true ? "light" : ThemeDark.IsChecked == true ? "dark" : "system";
        next.ViewMode = ViewPanel.IsChecked == true ? "panel" : "overlay";
        next.FollowWindow = FollowCheck.IsChecked == true;
        next.RememberAppAreas = RememberCheck.IsChecked == true;
        next.CheckForUpdates = UpdateCheck.IsChecked == true;
        next.IgnoreMovingParts = MovingCheck.IsChecked == true;
        next.LiveSettleMs = (int)SettleSlider.Value;

        next.HotkeySelect = HotkeySelectBox.Text;
        next.HotkeyTranslate = HotkeyTranslateBox.Text;
        next.HotkeyLive = HotkeyLiveBox.Text;
        next.HotkeyClear = HotkeyClearBox.Text;
        next.HotkeyCopy = HotkeyCopyBox.Text;
        next.HotkeyCopyImage = HotkeyCopyImageBox.Text;
        next.HotkeyPeek = HotkeyPeekBox.Text;

        next.Normalise();
        ShowStatusTags();
        if (!next.DiffersFrom(current)) return;

        _controller.ApplySettings(next);
        ShowHotkeyHints(next);
    }

    // ----- Status -----

    /// <summary>Called by the controller whenever the state changes.</summary>
    public void SetStatus(OverlayState state, bool live, bool hasArea, string status, string area, string detail)
    {
        StatusText.Text = status;
        AreaText.Text = hasArea ? "Area " + area : "Nothing selected";
        if (detail.Length > 0) DetailText.Text = detail;

        Color dot = !hasArea ? Color.FromRgb(0x5B, 0x62, 0x72)
            : state == OverlayState.Working ? Color.FromRgb(0xFB, 0xBF, 0x24)
            : state == OverlayState.Live ? Color.FromRgb(0x34, 0xD3, 0x99)
            : Color.FromRgb(0x4F, 0x8C, 0xFF);
        StatusDot.Fill = new SolidColorBrush(dot);

        Progress.Visibility = state == OverlayState.Working ? Visibility.Visible : Visibility.Hidden;
        LiveToggle.IsChecked = live;
        AdjustButton.IsEnabled = hasArea;
        ClearButton.IsEnabled = hasArea;
        SaveAreaButton.IsEnabled = hasArea;
        CopyImageButton.IsEnabled = hasArea;
        SaveImageButton.IsEnabled = hasArea;
    }

    public void AllowClose() => _exiting = true;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting)
        {
            // Keep running in the tray.
            e.Cancel = true;
            Hide();
            _controller.WindowHiddenToTray();
        }
        base.OnClosing(e);
    }
}
