using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace FaborLens;

internal enum Script { Latin, Japanese, Han, Hangul, Cyrillic, Greek, Arabic, Hebrew, Thai, Devanagari }

/// <summary>Wraps the OCR engine built into Windows for one language.</summary>
internal sealed class OcrService
{
    private readonly OcrEngine _engine;

    public string Tag { get; }
    public string DisplayName { get; }
    public Script Script { get; }

    /// <summary>Japanese and Chinese are written without spaces, so lines are joined directly.</summary>
    public bool JoinWithoutSpaces => Script == Script.Japanese || Script == Script.Han;

    private OcrService(OcrEngine engine, Language language)
    {
        _engine = engine;
        Tag = language.LanguageTag;
        DisplayName = language.DisplayName;
        Script = ScriptOf(language.LanguageTag);
    }

    /// <summary>The OCR languages installed in Windows, as (tag, display name).</summary>
    public static List<(string Tag, string Name)> InstalledLanguages()
    {
        var list = new List<(string Tag, string Name)>();
        try
        {
            foreach (Language language in OcrEngine.AvailableRecognizerLanguages)
                list.Add((language.LanguageTag, language.DisplayName));
        }
        catch { }
        return list;
    }

    /// <summary>Returns null when the OCR pack for the language is not installed.</summary>
    public static OcrService? TryCreate(string languageTag)
    {
        try
        {
            var language = new Language(languageTag);
            if (!OcrEngine.IsLanguageSupported(language)) return null;
            OcrEngine? engine = OcrEngine.TryCreateFromLanguage(language);
            return engine == null ? null : new OcrService(engine, language);
        }
        catch
        {
            return null;
        }
    }

    public async Task<List<OcrLineInfo>> RecognizeAsync(Bitmap source)
    {
        (SoftwareBitmap bitmap, double scale) = await PrepareAsync(source);
        using (bitmap)
        {
            return await RecognizePreparedAsync(bitmap, scale);
        }
    }

    /// <summary>
    /// Reads the image with each candidate language and returns the one whose result looks
    /// most like real text in its own script. Used for auto-detect.
    /// </summary>
    public static async Task<(OcrService Engine, List<OcrLineInfo> Lines)> RecognizeBestAsync(
        Bitmap source, IReadOnlyList<OcrService> candidates)
    {
        (SoftwareBitmap bitmap, double scale) = await PrepareAsync(source);
        using (bitmap)
        {
            OcrService best = candidates[0];
            List<OcrLineInfo> bestLines = new List<OcrLineInfo>();
            double bestScore = -1;
            foreach (OcrService candidate in candidates)
            {
                List<OcrLineInfo> lines = await candidate.RecognizePreparedAsync(bitmap, scale);
                double score = candidate.Score(lines);
                if (score > bestScore)
                {
                    best = candidate;
                    bestLines = lines;
                    bestScore = score;
                }
            }
            return (best, bestLines);
        }
    }

    private static async Task<(SoftwareBitmap Bitmap, double Scale)> PrepareAsync(Bitmap source)
    {
        // Windows OCR reads small UI text much better when it is enlarged first, but the
        // time it takes grows with the pixel count, so large areas are enlarged less.
        int max = (int)OcrEngine.MaxImageDimension;
        double pixels = (double)source.Width * source.Height;
        double scale = pixels <= 900_000 ? 2.0 : pixels <= 2_200_000 ? 1.5 : 1.0;
        if (source.Width * scale > max || source.Height * scale > max)
            scale = Math.Min((double)max / source.Width, (double)max / source.Height);

        // Resize and copy the pixels on a worker thread so the UI stays responsive.
        int width = 0, height = 0;
        byte[] pixelBytes = await Task.Run(() =>
        {
            using Bitmap scaled = Resize(source, scale);
            width = scaled.Width;
            height = scaled.Height;
            return GetBgraBytes(scaled);
        });

        SoftwareBitmap bitmap = SoftwareBitmap.CreateCopyFromBuffer(
            pixelBytes.AsBuffer(), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
        return (bitmap, scale);
    }

    private async Task<List<OcrLineInfo>> RecognizePreparedAsync(SoftwareBitmap bitmap, double scale)
    {
        OcrResult result = await _engine.RecognizeAsync(bitmap);

        var lines = new List<OcrLineInfo>();
        foreach (OcrLine line in result.Lines)
        {
            if (line.Words.Count == 0) continue;
            double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
            foreach (OcrWord word in line.Words)
            {
                var r = word.BoundingRect;
                left = Math.Min(left, r.X);
                top = Math.Min(top, r.Y);
                right = Math.Max(right, r.X + r.Width);
                bottom = Math.Max(bottom, r.Y + r.Height);
            }

            string text = JoinWithoutSpaces
                ? string.Concat(line.Words.Select(w => w.Text))
                : line.Text;
            text = text.Trim();
            if (text.Length == 0) continue;

            var rect = Rectangle.FromLTRB(
                (int)Math.Floor(left / scale),
                (int)Math.Floor(top / scale),
                (int)Math.Ceiling(right / scale),
                (int)Math.Ceiling(bottom / scale));
            if (rect.Width < 2 || rect.Height < 2) continue;
            lines.Add(new OcrLineInfo(text, rect));
        }
        return lines;
    }

    // ----- Script helpers -----

    private static Script ScriptOf(string tag)
    {
        string lower = tag.ToLowerInvariant();
        string language = lower.Split('-')[0];
        if (lower.Contains("-latn")) return Script.Latin;
        switch (language)
        {
            case "ja": return Script.Japanese;
            case "zh": return Script.Han;
            case "ko": return Script.Hangul;
            case "ru": case "uk": case "bg": case "sr": case "mk": case "be": case "kk": case "mn": return Script.Cyrillic;
            case "el": return Script.Greek;
            case "ar": case "fa": case "ur": return Script.Arabic;
            case "he": return Script.Hebrew;
            case "th": return Script.Thai;
            case "hi": case "mr": case "ne": return Script.Devanagari;
            default: return Script.Latin;
        }
    }

    private static bool IsKana(char c) => (c >= '぀' && c <= 'ヿ') || (c >= 'ｦ' && c <= 'ﾟ');
    private static bool IsHan(char c) => (c >= '㐀' && c <= '䶿') || (c >= '一' && c <= '鿿');
    private static bool IsHangul(char c) => (c >= '가' && c <= '힯') || (c >= 'ᄀ' && c <= 'ᇿ');
    private static bool IsLatinLetter(char c) => char.IsLetter(c) && c < 'ɐ';

    private static bool InScript(Script script, char c)
    {
        switch (script)
        {
            case Script.Japanese: return IsKana(c) || IsHan(c);
            case Script.Han: return IsHan(c);
            case Script.Hangul: return IsHangul(c);
            case Script.Cyrillic: return c >= 'Ѐ' && c <= 'ӿ';
            case Script.Greek: return c >= 'Ͱ' && c <= 'Ͽ';
            case Script.Arabic: return c >= '؀' && c <= 'ۿ';
            case Script.Hebrew: return c >= '֐' && c <= '׿';
            case Script.Thai: return c >= '฀' && c <= '๿';
            case Script.Devanagari: return c >= 'ऀ' && c <= 'ॿ';
            default: return IsLatinLetter(c);
        }
    }

    /// <summary>
    /// True when enough of the text is in this language's script to be worth translating. A
    /// reader pointed at text in another language (say, a page the browser already translated)
    /// produces mostly foreign letters with the odd stray character; that is left alone.
    /// </summary>
    public bool HasOwnScript(string text) => HasScript(Script, text);

    internal static bool HasScript(Script script, string text)
    {
        int own = 0, total = 0;
        foreach (char c in text)
        {
            if (!char.IsLetterOrDigit(c)) continue;
            total++;
            if (InScript(script, c)) own++;
        }
        if (script == Script.Latin) return own >= 2;
        // At least a fifth, which still lets through mixed text such as a product name with a Japanese label.
        return own >= 1 && own * 5 >= total;
    }

    /// <summary>How convincingly the lines read as text in this language. Higher is better.</summary>
    private double Score(List<OcrLineInfo> lines)
    {
        double score = 0;
        foreach (OcrLineInfo line in lines)
        {
            if (Script == Script.Latin)
            {
                // Only count letters inside word-like runs. A Latin engine pointed at another
                // script produces short fragments, which this ignores.
                int run = 0;
                bool vowel = false;
                foreach (char c in line.Text + " ")
                {
                    if (IsLatinLetter(c))
                    {
                        run++;
                        if ("aeiouyAEIOUY".IndexOf(c) >= 0 || c > '\u007F') vowel = true;
                    }
                    else
                    {
                        if (run >= 3 && vowel) score += run;
                        run = 0;
                        vowel = false;
                    }
                }
            }
            else if (Script == Script.Japanese)
            {
                foreach (char c in line.Text)
                {
                    if (IsKana(c)) score += 2.0;
                    else if (IsHan(c)) score += 1.5;
                }
            }
            else
            {
                foreach (char c in line.Text)
                {
                    if (InScript(Script, c)) score += 1.5;
                }
            }
        }
        return score;
    }

    // ----- Image helpers -----

    private static byte[] GetBgraBytes(Bitmap bitmap)
    {
        var area = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        BitmapData data = bitmap.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int rowBytes = bitmap.Width * 4;
            var bytes = new byte[rowBytes * bitmap.Height];
            for (int y = 0; y < bitmap.Height; y++)
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), bytes, y * rowBytes, rowBytes);
            // Screen captures can carry an empty alpha channel; make every pixel opaque.
            for (int i = 3; i < bytes.Length; i += 4) bytes[i] = 255;
            return bytes;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static Bitmap Resize(Bitmap source, double scale)
    {
        int width = Math.Max(1, (int)Math.Round(source.Width * scale));
        int height = Math.Max(1, (int)Math.Round(source.Height * scale));
        var result = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(result))
        {
            g.InterpolationMode = scale == 1.0 ? InterpolationMode.NearestNeighbor : InterpolationMode.Bicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(source, new Rectangle(0, 0, width, height));
        }
        return result;
    }
}

/// <summary>Merges OCR lines into blocks so that sentences are translated whole.</summary>
internal static class Grouper
{
    public static List<TextBlockInfo> Group(List<OcrLineInfo> lines, bool joinWithoutSpaces)
    {
        var ordered = lines.OrderBy(l => l.Rect.Top).ThenBy(l => l.Rect.Left).ToList();
        var groups = new List<List<OcrLineInfo>>();

        foreach (OcrLineInfo line in ordered)
        {
            List<OcrLineInfo>? target = null;
            foreach (List<OcrLineInfo> group in groups)
            {
                if (BelongsTo(group, line)) { target = group; break; }
            }
            if (target == null) groups.Add(new List<OcrLineInfo> { line });
            else target.Add(line);
        }

        var blocks = new List<TextBlockInfo>();
        foreach (List<OcrLineInfo> group in groups)
        {
            Rectangle rect = group[0].Rect;
            foreach (OcrLineInfo l in group) rect = Rectangle.Union(rect, l.Rect);
            // Several lines whose centres line up but whose left edges do not were centred text.
            bool centred = false;
            if (group.Count >= 2)
            {
                double height = group.Average(l => (double)l.Rect.Height);
                double leftSpread = group.Max(l => l.Rect.Left) - group.Min(l => l.Rect.Left);
                double centreSpread = group.Max(l => l.Rect.Left + l.Rect.Width / 2.0) - group.Min(l => l.Rect.Left + l.Rect.Width / 2.0);
                centred = leftSpread > height * 0.8 && centreSpread < height * 0.8;
            }

            blocks.Add(new TextBlockInfo
            {
                Rect = rect,
                Source = string.Join(joinWithoutSpaces ? "" : " ", group.Select(l => l.Text)),
                LineHeight = group.Average(l => (double)l.Rect.Height),
                Centered = centred
            });
        }
        return blocks;
    }

    private static bool BelongsTo(List<OcrLineInfo> group, OcrLineInfo line)
    {
        OcrLineInfo last = group[group.Count - 1];
        double h = last.Rect.Height;
        double ratio = line.Rect.Height / h;
        if (ratio > 1.4) return false;

        // A line's box only hugs its own characters, so a short last line of small characters
        // (such as "ださい。") is lower than the lines above it without being smaller text.
        // Left on its own, a fragment like that is translated out of context and comes out as
        // nonsense. Text that really is smaller, such as a caption under a heading, is told
        // apart by its spacing below.
        double tallest = group.Max(l => l.Rect.Height);
        bool shortTail = line.Text.Trim().Length <= 8 && line.Rect.Height >= 0.6 * tallest && ratio < 0.9;
        if (shortTail)
        {
            // Bottoms are compared because the bottom of a line is its baseline whatever
            // characters it holds, while the top of a line of small characters sits lower.
            int pitch = line.Rect.Bottom - last.Rect.Bottom;
            if (group.Count >= 2)
            {
                // A paragraph's lines are evenly spaced, so the last one must follow at the
                // same distance as the one before. A caption under a heading sits further off.
                int usual = last.Rect.Bottom - group[group.Count - 2].Rect.Bottom;
                if (pitch < 0.8 * usual || pitch > 1.2 * usual) return false;
            }
            else if (pitch < 0.7 * tallest || pitch > 1.7 * tallest)
            {
                return false;
            }
        }
        else
        {
            if (ratio < 0.7) return false;
            // The new line must sit directly under the previous one.
            int gap = line.Rect.Top - last.Rect.Bottom;
            if (gap < -0.3 * h || gap > 0.8 * h) return false;
        }

        // And line up with it: same left edge, or same centre for centred text.
        bool overlaps = line.Rect.Left < last.Rect.Right && last.Rect.Left < line.Rect.Right;
        if (!overlaps) return false;
        bool leftAligned = Math.Abs(line.Rect.Left - group[0].Rect.Left) < 1.5 * h;
        double centreA = line.Rect.Left + line.Rect.Width / 2.0;
        double centreB = last.Rect.Left + last.Rect.Width / 2.0;
        bool centred = Math.Abs(centreA - centreB) < 1.5 * h;
        return leftAligned || centred;
    }
}
