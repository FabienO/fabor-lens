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

// Capture, read, translate, draw; and the translation cache.
internal sealed partial class Controller
{
    // ----- Translation cache (kept on disk so repeat visits are instant) -----
    //
    // The cache holds text read from the screen, which can be private, so the file is encrypted
    // for the signed-in Windows user (see Protection).

    private string CachePath
    {
        get
        {
            string name = "cache-" + _translator.CacheName.ToLowerInvariant() + "-" + _settings.TargetLang + ".bin";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return Path.Combine(Settings.DataFolder, name);
        }
    }

    private void LoadCache()
    {
        _cache.Clear();
        _unsavedCacheEntries = 0;
        try
        {
            var file = new FileInfo(CachePath);
            if (!file.Exists || file.Length > MaxCacheFileBytes) return;
            byte[] json = Protection.Unprotect(File.ReadAllBytes(file.FullName));
            var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (loaded == null) return;
            foreach (KeyValuePair<string, string> pair in loaded)
            {
                if (pair.Value != null) _cache[pair.Key] = pair.Value;
            }
        }
        catch (Exception ex) when (Protection.IsStorageError(ex))
        {
            // An unreadable cache only costs speed: start empty and translate again.
            _cache.Clear();
        }
    }

    private void SaveCache()
    {
        if (_unsavedCacheEntries == 0) return;
        try
        {
            if (_cache.Count > MaxCacheEntries) _cache.Clear();
            AtomicFile.Write(CachePath, Protection.Protect(JsonSerializer.SerializeToUtf8Bytes(_cache)));
            _unsavedCacheEntries = 0;
        }
        catch (Exception ex) when (Protection.IsStorageError(ex))
        {
            // Try again at the next save.
        }
    }

    // ----- Pipeline -----

    private void CancelPipeline() => _cts?.Cancel();

    /// <summary>
    /// The languages auto-detect chooses between. The target language is left out: text already
    /// in it needs no translation, and on a page that is mostly in the target language (for
    /// example one the browser translated) it would otherwise win and hide the rest.
    /// </summary>
    private IReadOnlyList<OcrService> DetectCandidates()
    {
        List<OcrService> others = _autoCandidates
            .Where(c => !LanguageCodes.SameLanguage(c.Tag, _settings.TargetLang)).ToList();
        return others.Count > 0 ? others : _autoCandidates;
    }

    private List<TextBlockInfo> BuildBlocks(OcrService engine, List<OcrLineInfo> lines) =>
        Grouper.Group(lines, engine.JoinWithoutSpaces).Where(b => engine.HasOwnScript(b.Source)).ToList();

    /// <summary>Reads the frame with the chosen reader and returns the blocks, the source language tag and its display name.</summary>
    private async Task<(List<TextBlockInfo> Blocks, string SourceTag, string SourceName)> ReadAsync(Bitmap frame, CancellationToken ct)
    {
        if (_vision != null)
        {
            (List<TextBlockInfo> found, string language) = await _vision.ReadAsync(frame, _settings.SourceLang, _settings.TargetLang, ct);
            string name = language == "auto" ? "Detected language" : LanguageCodes.TargetName(LanguageCodes.Google(language));
            // Paragraphs can be in different languages, so let the translator detect each one.
            return (found, "auto", name);
        }

        if (_fixedEngine == null && _autoCandidates.Count == 0)
            throw new InvalidOperationException("No language to read with is installed. Add one under Settings.");

        OcrService engine;
        List<OcrLineInfo> lines;
        bool detectedNow = false;
        if (_fixedEngine != null)
        {
            engine = _fixedEngine;
            lines = await engine.RecognizeAsync(frame);
        }
        else if (_regionEngine != null)
        {
            engine = _regionEngine;
            lines = await engine.RecognizeAsync(frame);
        }
        else
        {
            (engine, lines) = await OcrService.RecognizeBestAsync(frame, DetectCandidates());
            _regionEngine = engine;
            detectedNow = true;
        }
        List<TextBlockInfo> blocks = BuildBlocks(engine, lines);

        // Nothing found with the remembered language: the page may have changed language.
        if (blocks.Count == 0 && _fixedEngine == null && !detectedNow && _autoCandidates.Count > 1)
        {
            (engine, lines) = await OcrService.RecognizeBestAsync(frame, DetectCandidates());
            _regionEngine = engine;
            blocks = BuildBlocks(engine, lines);
        }

        if (LanguageCodes.SameLanguage(engine.Tag, _settings.TargetLang)) blocks.Clear();
        return (blocks, engine.Tag, engine.DisplayName);
    }

    private async Task RunPipelineAsync()
    {
        if (_overlay == null || _region is not Rectangle region) return;
        if (_exporting)
        {
            // The overlay is visible to screen capture during an export, so reading now would
            // read our own translations. Live mode picks it up again afterwards.
            if (_live) MarkDirty();
            return;
        }
        if (!_overlay.IsVisible) _overlay.SetRegion(region);

        CancelPipeline();
        _overlay.ShowNotice(null); // a new attempt replaces any earlier failure note
        var cts = new CancellationTokenSource();
        _cts = cts;
        CancellationToken ct = cts.Token;
        _busy = true;
        UpdateState();
        string? detail = null;
        var clock = Stopwatch.StartNew();

        try
        {
            if (!_overlay.ExcludedFromCapture)
            {
                // Older Windows: the overlay would be captured too, so clear it first.
                _overlay.ClearBlocks();
                await Task.Delay(60, ct);
            }

            using Bitmap frame = Capture(region);
            (List<TextBlockInfo> blocks, string sourceTag, string sourceName) = await ReadAsync(frame, ct);
            long readMs = clock.ElapsedMilliseconds;
            ct.ThrowIfCancellationRequested();

            // In live mode, skip text sitting on a part of the area that never stops moving.
            if (_live && _settings.IgnoreMovingParts)
            {
                blocks = blocks.Where(b => !IsAnimated(TileAt(b.Rect, region.Size))).ToList();
            }

            foreach (TextBlockInfo block in blocks) Appearance.Apply(frame, block);

            // Show everything already known straight away, then fill in the rest as it arrives.
            List<string> missing = blocks.Select(b => b.Source).Where(s => !_cache.ContainsKey(s)).Distinct().ToList();
            ApplyCache(blocks);
            ShowResults(blocks);
            _shownBlocks = blocks;
            _hasBlocks = true;
            _lastSignature = Signature(frame);

            if (missing.Count > 0)
            {
                var pending = new List<Task<(List<string> Sources, IReadOnlyList<string> Results)>>();
                foreach (List<string> chunk in SplitIntoChunks(missing, _translator.MaxBatchItems, _translator.MaxBatchChars))
                    pending.Add(TranslateChunkAsync(chunk, sourceTag, ct));

                while (pending.Count > 0)
                {
                    Task<(List<string> Sources, IReadOnlyList<string> Results)> finished = await Task.WhenAny(pending);
                    pending.Remove(finished);
                    (List<string> sources, IReadOnlyList<string> results) = await finished;
                    ct.ThrowIfCancellationRequested();

                    for (int i = 0; i < sources.Count && i < results.Count; i++)
                    {
                        _cache[sources[i]] = results[i] ?? "";
                        _unsavedCacheEntries++;
                    }
                    ApplyCache(blocks);
                    ShowResults(blocks);
                }
            }

            // Named here, after translating, because a fallback translator may have done the work.
            string languages = sourceName + " to " + LanguageCodes.TargetName(_settings.TargetLang) + " with " + TranslatorName;
            long totalMs = clock.ElapsedMilliseconds;
            detail = blocks.Count == 0
                ? languages + ". Nothing to translate in this area."
                : languages + ". " + blocks.Count + " text blocks in " + totalMs + " ms (reading " + readMs
                  + " ms, translating " + (totalMs - readMs) + " ms). Hold Shift over a block to see the original.";
            if (_unsavedCacheEntries >= 40) SaveCache();
        }
        catch (OperationCanceledException)
        {
            // A newer capture replaced this one.
        }
        catch (Exception ex)
        {
            detail = "Translation failed: " + ex.Message;
            _overlay.ShowNotice(detail);
            // In live mode the same failure can repeat; say it once, not on every attempt.
            if ((DateTime.UtcNow - _lastFailureNotice).TotalSeconds >= 30)
            {
                _lastFailureNotice = DateTime.UtcNow;
                Notify(detail);
            }
        }
        finally
        {
            if (ReferenceEquals(_cts, cts))
            {
                _cts = null; // never keep a reference to a disposed source
                _busy = false;
                UpdateState(detail);
            }
            cts.Dispose();
        }
    }

    private static int TileAt(Rectangle rect, Size area)
    {
        int cx = rect.Left + rect.Width / 2, cy = rect.Top + rect.Height / 2;
        int tx = Math.Max(0, Math.Min(TilesPerSide - 1, cx * TilesPerSide / Math.Max(1, area.Width)));
        int ty = Math.Max(0, Math.Min(TilesPerSide - 1, cy * TilesPerSide / Math.Max(1, area.Height)));
        return ty * TilesPerSide + tx;
    }

    /// <summary>Fills in known translations. A translation identical to its source is left blank so nothing is drawn.</summary>
    private void ApplyCache(List<TextBlockInfo> blocks)
    {
        foreach (TextBlockInfo block in blocks)
        {
            string translation = _cache.TryGetValue(block.Source, out string? t) ? (t ?? "") : "";
            if (string.Equals(translation.Trim(), block.Source.Trim(), StringComparison.OrdinalIgnoreCase)) translation = "";
            block.Translation = translation;
        }
    }

    private async Task<(List<string> Sources, IReadOnlyList<string> Results)> TranslateChunkAsync(
        List<string> chunk, string sourceTag, CancellationToken ct)
    {
        IReadOnlyList<string> results = await _translator.TranslateAsync(chunk, sourceTag, ct);
        return (chunk, results);
    }

    /// <summary>Groups texts into requests of modest size; the requests then run side by side.</summary>
    internal static List<List<string>> SplitIntoChunks(List<string> texts, int maxItems, int maxChars)
    {
        var chunks = new List<List<string>>();
        var current = new List<string>();
        int chars = 0;
        foreach (string text in texts)
        {
            if (current.Count > 0 && (current.Count >= maxItems || chars + text.Length > maxChars))
            {
                chunks.Add(current);
                current = new List<string>();
                chars = 0;
            }
            current.Add(text);
            chars += text.Length;
        }
        if (current.Count > 0) chunks.Add(current);
        return chunks;
    }
}
