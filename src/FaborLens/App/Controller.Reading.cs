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

// Choosing and setting up the text reader.
internal sealed partial class Controller
{
    // ----- Text readers -----

    private OcrService? GetEngine(string tag)
    {
        if (!_engines.TryGetValue(tag, out OcrService? engine))
        {
            engine = OcrService.TryCreate(tag);
            _engines[tag] = engine;
        }
        return engine;
    }

    /// <summary>Sets up the chosen reader: Google Vision, one Windows language, or the list tried by auto-detect.</summary>
    private void ConfigureOcr()
    {
        _regionEngine = null;
        _fixedEngine = null;
        _vision = string.Equals(_settings.OcrEngine, "googlevision", StringComparison.OrdinalIgnoreCase)
                  && !string.IsNullOrWhiteSpace(_settings.GoogleVisionKey)
            ? new CloudVisionOcr(_settings.GoogleVisionKey.Trim())
            : null;

        if (!string.Equals(_settings.SourceLang, "auto", StringComparison.OrdinalIgnoreCase))
        {
            _fixedEngine = GetEngine(_settings.SourceLang);
            if (_fixedEngine == null) _settings.SourceLang = "auto"; // that language is not installed
        }

        // Auto-detect tries one engine per language family. Japanese goes first so that it wins
        // a tie on text made only of kanji.
        _autoCandidates = new List<OcrService>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<(string Tag, string Name)> ordered = _installed
            .OrderBy(l => l.Tag.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ? 0 : 1);
        foreach ((string Tag, string Name) language in ordered)
        {
            string family = LanguageCodes.Google(language.Tag);
            if (!seen.Add(family)) continue;
            OcrService? engine = GetEngine(language.Tag);
            if (engine != null) _autoCandidates.Add(engine);
            if (_autoCandidates.Count >= 5) break;
        }
    }

    /// <summary>Languages Windows can read that are not installed yet.</summary>
    public IReadOnlyList<(string Tag, string Name)> MissingLanguagePacks =>
        LanguagePacks.Known.Where(pack => !IsInstalled(pack.Tag)).ToList();

    public bool IsLanguageInstalled(string tag) => IsInstalled(tag);

    private bool IsInstalled(string tag) =>
        _installed.Any(i => string.Equals(LanguageCodes.Google(i.Tag), LanguageCodes.Google(tag), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Removes a language's reader from Windows (for every app, not only this one), then stops
    /// using it. Returns a sentence saying how it went.
    /// </summary>
    public async Task<string> UninstallLanguagePackAsync(string installedTag)
    {
        string? capability = LanguagePacks.CapabilityTagFor(installedTag);
        if (capability == null) return "This language cannot be removed from here. Use Windows Settings, Time and language.";

        UpdateState("Removing a language from Windows.");
        PackInstallResult result = await LanguagePacks.UninstallAsync(capability);
        string outcome;
        if (result == PackInstallResult.Cancelled)
        {
            outcome = "Nothing was removed.";
        }
        else if (result == PackInstallResult.Failed)
        {
            outcome = "Windows could not remove that language.";
        }
        else
        {
            _installed = OcrService.InstalledLanguages();
            _engines.Clear();
            ConfigureOcr(); // falls back to auto-detect if the chosen language has gone
            _window?.RefreshLanguages();
            outcome = _installed.Any(i => string.Equals(i.Tag, installedTag, StringComparison.OrdinalIgnoreCase))
                ? "Removed. Restart " + AppInfo.Name + " to update this list."
                : "Removed from Windows.";
        }
        UpdateState(outcome);
        return outcome;
    }

    /// <summary>
    /// Asks Windows to install the reader for a language, then starts using it. Returns a
    /// sentence saying how it went, for the page that asked.
    /// </summary>
    public async Task<string> InstallLanguagePackAsync(string tag)
    {
        UpdateState("Installing a language. Windows asks for permission, then downloads it; this can take a few minutes.");
        PackInstallResult result = await LanguagePacks.InstallAsync(tag);
        string outcome;
        if (result == PackInstallResult.Cancelled)
        {
            outcome = "The installation was cancelled.";
        }
        else if (result == PackInstallResult.Failed)
        {
            outcome = "Windows could not install that language. Check the internet connection and Windows Update, then try again.";
        }
        else
        {
            _installed = OcrService.InstalledLanguages();
            _engines.Clear();
            ConfigureOcr();
            _window?.RefreshLanguages();
            outcome = IsInstalled(tag) ? "Installed. It is ready to use." : "Installed. Restart " + AppInfo.Name + " to use it.";
        }
        UpdateState(outcome);
        return outcome;
    }
}
