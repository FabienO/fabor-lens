using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FaborLens;

internal sealed class Settings
{
    public const string DefaultClaudeModel = "claude-haiku-5-5";
    private const string DefaultFont = "Segoe UI";
    private const int MaxSavedAreas = 50;
    private const int MaxAppAreas = 50;

    /// <summary>Translator: "google" (no key), "ondevice" (no key, runs on this PC), "microsoft", "deepl" or "claude".</summary>
    public string Provider { get; set; } = "google";
    public string ClaudeModel { get; set; } = DefaultClaudeModel;

    /// <summary>Text reader: "windows" (built in) or "googlevision" (needs GoogleVisionKey).</summary>
    public string OcrEngine { get; set; } = "windows";

    // API keys are held in memory as plain text and written to the file encrypted (see Protection).
    [JsonIgnore] public string DeepLKey { get; set; } = "";
    [JsonIgnore] public string ClaudeKey { get; set; } = "";
    [JsonIgnore] public string GoogleVisionKey { get; set; } = "";
    [JsonIgnore] public string MicrosoftKey { get; set; } = "";

    public string DeepLKeyProtected
    {
        get => Protection.ProtectText(DeepLKey);
        set => DeepLKey = Protection.UnprotectText(value);
    }

    public string ClaudeKeyProtected
    {
        get => Protection.ProtectText(ClaudeKey);
        set => ClaudeKey = Protection.UnprotectText(value);
    }

    public string GoogleVisionKeyProtected
    {
        get => Protection.ProtectText(GoogleVisionKey);
        set => GoogleVisionKey = Protection.UnprotectText(value);
    }

    public string MicrosoftKeyProtected
    {
        get => Protection.ProtectText(MicrosoftKey);
        set => MicrosoftKey = Protection.UnprotectText(value);
    }

    /// <summary>The Azure region of the Microsoft Translator resource, such as "japaneast". Empty for a Global one.</summary>
    public string MicrosoftRegion { get; set; } = "";

    /// <summary>When the chosen translator fails or is rate limited, use another that is set up.</summary>
    public bool UseFallback { get; set; } = true;

    /// <summary>"auto", or the Windows language tag of an installed OCR language, e.g. "ja".</summary>
    public string SourceLang { get; set; } = "auto";
    /// <summary>Target language code, e.g. "en". See LanguageCodes.Targets.</summary>
    public string TargetLang { get; set; } = "en";

    /// <summary>How often the area is checked for changes.</summary>
    public int LivePollMs { get; set; } = 150;
    /// <summary>Live mode: how long the area must be still before it is translated.</summary>
    public int LiveSettleMs { get; set; } = 300;
    /// <summary>Live mode: the shortest time between two translations, so scrolling cannot flood the translator.</summary>
    public int LiveMinGapMs { get; set; } = 1500;
    public string FontFamily { get; set; } = DefaultFont;

    /// <summary>"system" (follow Windows), "light" or "dark".</summary>
    public string Theme { get; set; } = "system";
    /// <summary>Where translations are shown: "overlay" (over the text) or "panel" (a list beside the area).</summary>
    public string ViewMode { get; set; } = "overlay";
    /// <summary>Stop using a translator once its free monthly allowance has been used on this PC.</summary>
    public bool StopAtFreeAllowance { get; set; } = true;
    /// <summary>Look for a newer release on GitHub at start-up. Off unless the user asks for it.</summary>
    public bool CheckForUpdates { get; set; }
    /// <summary>Remember where the area was in each app and put it back when Translate or Live is used there.</summary>
    public bool RememberAppAreas { get; set; } = true;
    /// <summary>False until the first-run welcome page has been completed.</summary>
    public bool WelcomeShown { get; set; }

    /// <summary>Keep the area attached to the window it was drawn on when that window moves.</summary>
    public bool FollowWindow { get; set; } = true;
    /// <summary>Live mode: do not wait for parts that never stop moving, such as video.</summary>
    public bool IgnoreMovingParts { get; set; } = true;

    public string HotkeySelect { get; set; } = "Ctrl+Alt+S";
    public string HotkeyTranslate { get; set; } = "Ctrl+Alt+T";
    public string HotkeyLive { get; set; } = "Ctrl+Alt+L";
    public string HotkeyClear { get; set; } = "Ctrl+Alt+H";
    public string HotkeyCopy { get; set; } = "Ctrl+Alt+C";
    public string HotkeyCopyImage { get; set; } = "Ctrl+Alt+I";
    /// <summary>Held down to hide the translations and see the original.</summary>
    public string HotkeyPeek { get; set; } = "Ctrl+Alt+O";

    public List<SavedArea> SavedAreas { get; set; } = new List<SavedArea>();
    public List<AppArea> AppAreas { get; set; } = new List<AppArea>();

    // ----- Where things are kept -----

    /// <summary>Per-user folder for the settings, the translation cache and the crash log.</summary>
    public static string DataFolder
    {
        get
        {
            string folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FaborLens");
            try { Directory.CreateDirectory(folder); }
            catch (Exception ex) when (Protection.IsStorageError(ex)) { }
            return folder;
        }
    }

    public static string FilePath => Path.Combine(DataFolder, "settings.json");

    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    // ----- Loading and saving -----

    public static Settings Load()
    {
        string path = FilePath;
        var settings = new Settings();
        bool save = !File.Exists(path); // first run: write the defaults
        if (!save)
        {
            try
            {
                settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Options) ?? new Settings();
            }
            catch (Exception ex) when (Protection.IsStorageError(ex))
            {
                // A broken file should not stop the app starting. Keep a copy rather than lose it.
                KeepBrokenCopy(path);
                save = true;
            }
        }

        settings.Normalise();
        if (save) settings.Save();
        return settings;
    }

    /// <summary>Returns false when the file could not be written.</summary>
    public bool Save()
    {
        try
        {
            AtomicFile.Write(FilePath, JsonSerializer.SerializeToUtf8Bytes(this, Options));
            return true;
        }
        catch (Exception ex) when (Protection.IsStorageError(ex))
        {
            return false;
        }
    }

    private static void KeepBrokenCopy(string path)
    {
        try { File.Copy(path, Path.Combine(DataFolder, "settings.broken.json"), true); }
        catch (Exception ex) when (Protection.IsStorageError(ex)) { }
    }

    // ----- Validation -----

    /// <summary>
    /// Brings every value into a safe range. The file can be edited by hand, so nothing read
    /// from it is trusted: missing values get defaults and anything out of range is corrected.
    /// </summary>
    public void Normalise()
    {
        Provider = OneOf(Provider, "google", "ondevice", "microsoft", "deepl", "claude");
        OcrEngine = OneOf(OcrEngine, "windows", "googlevision");
        Theme = OneOf(Theme, "system", "light", "dark");
        ViewMode = OneOf(ViewMode, "overlay", "panel");

        DeepLKey = CleanKey(DeepLKey);
        ClaudeKey = CleanKey(ClaudeKey);
        GoogleVisionKey = CleanKey(GoogleVisionKey);
        MicrosoftKey = CleanKey(MicrosoftKey);

        string region = (MicrosoftRegion ?? "").Trim().ToLowerInvariant();
        MicrosoftRegion = region.Length <= 40 && region.All(IsAsciiLetterOrDigit) ? region : "";

        string model = (ClaudeModel ?? "").Trim();
        ClaudeModel = model.Length > 0 && model.Length <= 100 && model.All(c => IsAsciiLetterOrDigit(c) || "-._:".IndexOf(c) >= 0)
            ? model
            : DefaultClaudeModel;

        string source = (SourceLang ?? "").Trim();
        SourceLang = source.Length > 0 && source.Length <= 35 && source.All(c => IsAsciiLetterOrDigit(c) || c == '-')
            ? source
            : "auto";

        string target = (TargetLang ?? "").Trim();
        TargetLang = "en";
        foreach ((string Code, string Name) known in LanguageCodes.Targets)
        {
            if (string.Equals(known.Code, target, StringComparison.OrdinalIgnoreCase)) TargetLang = known.Code;
        }

        LivePollMs = Math.Clamp(LivePollMs, 50, 2000);
        LiveSettleMs = Math.Clamp(LiveSettleMs, 100, 5000);
        LiveMinGapMs = Math.Clamp(LiveMinGapMs, 0, 60000);

        // A font "name" can also be a file or network path, which Windows would go and fetch.
        // Only plain names of installed fonts are accepted.
        string font = (FontFamily ?? "").Trim();
        FontFamily = font.Length > 0 && font.Length <= 100 && font.IndexOfAny(new[] { '/', '\\', '#', ':' }) < 0
            ? font
            : DefaultFont;

        HotkeySelect = (HotkeySelect ?? "").Trim();
        HotkeyTranslate = (HotkeyTranslate ?? "").Trim();
        HotkeyLive = (HotkeyLive ?? "").Trim();
        HotkeyClear = (HotkeyClear ?? "").Trim();
        HotkeyCopy = (HotkeyCopy ?? "").Trim();
        HotkeyCopyImage = (HotkeyCopyImage ?? "").Trim();
        HotkeyPeek = (HotkeyPeek ?? "").Trim();

        // Fractions of a window; anything else in the file is not a usable area.
        AppAreas = (AppAreas ?? new List<AppArea>())
            .Where(a => a != null && !string.IsNullOrWhiteSpace(a.Process) && a.Process.Length <= 100
                        && IsFraction(a.X) && IsFraction(a.Y) && a.Width > 0 && a.Width <= 1 && a.Height > 0 && a.Height <= 1)
            .Take(MaxAppAreas).ToList();

        SavedAreas = (SavedAreas ?? new List<SavedArea>()).Where(a => a != null).Take(MaxSavedAreas).ToList();
        foreach (SavedArea area in SavedAreas)
        {
            string name = (area.Name ?? "").Trim();
            area.Name = name.Length > 80 ? name.Substring(0, 80) : name;
        }
    }

    private static bool IsFraction(double value) => value >= 0 && value <= 1;

    private static string OneOf(string? value, params string[] allowed)
    {
        string wanted = (value ?? "").Trim().ToLowerInvariant();
        return allowed.Contains(wanted) ? wanted : allowed[0];
    }

    /// <summary>A key goes into an HTTP header, so it must be printable ASCII with no spaces or line breaks.</summary>
    private static string CleanKey(string? key)
    {
        string trimmed = (key ?? "").Trim();
        return trimmed.Length <= 400 && trimmed.All(c => c > ' ' && c < '\u007F') ? trimmed : "";
    }

    private static bool IsAsciiLetterOrDigit(char c) =>
        (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');

    // ----- Copying and comparing -----

    /// <summary>An independent copy, so edits can be compared with the current settings before applying.</summary>
    public Settings Clone()
    {
        var copy = (Settings)MemberwiseClone();
        copy.SavedAreas = new List<SavedArea>(SavedAreas);
        copy.AppAreas = new List<AppArea>(AppAreas);
        return copy;
    }

    /// <summary>True when the reader, translator or languages differ, so the current area has to be redone.</summary>
    public bool ReadsDifferentlyFrom(Settings other) =>
        OcrEngine != other.OcrEngine || GoogleVisionKey != other.GoogleVisionKey
        || SourceLang != other.SourceLang || TargetLang != other.TargetLang
        || Provider != other.Provider || DeepLKey != other.DeepLKey
        || ClaudeKey != other.ClaudeKey || ClaudeModel != other.ClaudeModel
        || MicrosoftKey != other.MicrosoftKey || MicrosoftRegion != other.MicrosoftRegion
        || UseFallback != other.UseFallback || StopAtFreeAllowance != other.StopAtFreeAllowance
        || ViewMode != other.ViewMode;

    /// <summary>True when any option differs. Saved areas are not compared; they are saved as they change.</summary>
    public bool DiffersFrom(Settings other) =>
        ReadsDifferentlyFrom(other)
        || LivePollMs != other.LivePollMs || LiveSettleMs != other.LiveSettleMs
        || LiveMinGapMs != other.LiveMinGapMs || FontFamily != other.FontFamily
        || FollowWindow != other.FollowWindow || IgnoreMovingParts != other.IgnoreMovingParts
        || Theme != other.Theme || CheckForUpdates != other.CheckForUpdates
        || RememberAppAreas != other.RememberAppAreas || WelcomeShown != other.WelcomeShown
        || HotkeyPeek != other.HotkeyPeek
        || HotkeySelect != other.HotkeySelect || HotkeyTranslate != other.HotkeyTranslate
        || HotkeyLive != other.HotkeyLive || HotkeyClear != other.HotkeyClear
        || HotkeyCopy != other.HotkeyCopy || HotkeyCopyImage != other.HotkeyCopyImage;
}
