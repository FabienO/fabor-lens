using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace FaborLens;

/// <summary>
/// Counts the characters sent to each translator this month, so the window can show how much
/// of a free allowance is left. It only knows about this PC: use of the same key elsewhere, and
/// any difference in how a service counts, are not included.
/// </summary>
internal static class Usage
{
    private sealed class Data
    {
        public string Month { get; set; } = "";
        public Dictionary<string, long> Characters { get; set; } = new Dictionary<string, long>();
    }

    private static readonly object Gate = new object();
    private static Data _data = new Data();
    private static bool _loaded;
    private static int _unsaved;

    private static string FilePath => Path.Combine(Settings.DataFolder, "usage.json");
    private static string ThisMonth => DateTime.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>The free characters a translator gives each month, or 0 when it has no fixed allowance.</summary>
    public static long Allowance(string translator)
    {
        switch (translator)
        {
            case "Microsoft": return 2_000_000;
            case "DeepL": return 500_000;
            default: return 0;
        }
    }

    public static long Used(string translator)
    {
        lock (Gate)
        {
            EnsureCurrent();
            return _data.Characters.TryGetValue(translator, out long used) ? used : 0;
        }
    }

    public static void Add(string translator, long characters)
    {
        if (characters <= 0) return;
        lock (Gate)
        {
            EnsureCurrent();
            _data.Characters[translator] = (_data.Characters.TryGetValue(translator, out long used) ? used : 0) + characters;
            if (++_unsaved >= 10) SaveLocked();
        }
    }

    public static void Save()
    {
        lock (Gate)
        {
            if (_unsaved > 0) SaveLocked();
        }
    }

    /// <summary>A line for the settings page, such as "12,345 of 2,000,000 characters used this month".</summary>
    public static string Describe(string translator)
    {
        long used = Used(translator);
        long allowance = Allowance(translator);
        string usedText = used.ToString("N0", CultureInfo.CurrentCulture);
        return allowance > 0
            ? usedText + " of " + allowance.ToString("N0", CultureInfo.CurrentCulture) + " free characters used this month"
            : usedText + " characters sent this month";
    }

    /// <summary>Loads the saved counts once, and starts again from zero when the month changes.</summary>
    private static void EnsureCurrent()
    {
        if (!_loaded)
        {
            _loaded = true;
            try
            {
                if (File.Exists(FilePath))
                    _data = JsonSerializer.Deserialize<Data>(File.ReadAllText(FilePath)) ?? new Data();
            }
            catch (Exception ex) when (Protection.IsStorageError(ex))
            {
                _data = new Data();
            }
            _data.Characters ??= new Dictionary<string, long>();
        }
        if (_data.Month != ThisMonth)
        {
            _data = new Data { Month = ThisMonth };
        }
    }

    private static void SaveLocked()
    {
        try
        {
            AtomicFile.Write(FilePath, JsonSerializer.SerializeToUtf8Bytes(_data));
            _unsaved = 0;
        }
        catch (Exception ex) when (Protection.IsStorageError(ex))
        {
            // Tried again at the next save.
        }
    }
}
