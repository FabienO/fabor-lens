using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FaborLens;

/// <summary>
/// Reads text with Google Cloud Vision. It is far better than the Windows reader on stylised
/// fonts, text over photos and vertical text, and it detects the language itself. It needs an
/// API key and each read counts against the Google Cloud quota.
/// </summary>
internal sealed class CloudVisionOcr
{
    private const string Endpoint = "https://vision.googleapis.com/v1/images:annotate";
    private static readonly HttpClient Http = Net.CreateClient(TimeSpan.FromSeconds(25));
    private readonly string _key;

    public CloudVisionOcr(string key)
    {
        _key = key;
    }

    /// <summary>Returns the text blocks found and the main language of the area (a code such as "ja", or "auto").</summary>
    public async Task<(List<TextBlockInfo> Blocks, string Language)> ReadAsync(
        Bitmap frame, string sourceHint, string targetCode, CancellationToken ct)
    {
        // Encoding a large area takes a moment, so do it off the UI thread. Nothing else
        // touches the frame while this is awaited.
        string base64 = await Task.Run(() =>
        {
            using var stream = new MemoryStream();
            frame.Save(stream, ImageFormat.Png);
            return Convert.ToBase64String(stream.ToArray());
        }, ct);

        var request = new Dictionary<string, object>
        {
            ["image"] = new Dictionary<string, object> { ["content"] = base64 },
            ["features"] = new object[] { new Dictionary<string, object> { ["type"] = "DOCUMENT_TEXT_DETECTION" } }
        };
        if (sourceHint != "auto")
        {
            request["imageContext"] = new Dictionary<string, object>
            {
                ["languageHints"] = new[] { LanguageCodes.Google(sourceHint) }
            };
        }
        string body = JsonSerializer.Serialize(new Dictionary<string, object> { ["requests"] = new object[] { request } });

        // The key goes in a header, not the address, so it never ends up in a proxy or server log.
        using var message = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        message.Headers.TryAddWithoutValidation("X-Goog-Api-Key", _key);
        message.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await Http.SendAsync(message, ct);
        string json = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("Google Vision returned " + (int)response.StatusCode + ". Check the key and that the Vision API is enabled.");

        var blocks = new List<TextBlockInfo>();
        string pageLanguage = "auto";

        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("responses", out JsonElement responses) || responses.GetArrayLength() == 0)
            return (blocks, pageLanguage);
        JsonElement first = responses[0];
        if (first.TryGetProperty("error", out JsonElement error))
            throw new InvalidOperationException("Google Vision: " + ErrorText(error));
        if (!first.TryGetProperty("fullTextAnnotation", out JsonElement full) || !full.TryGetProperty("pages", out JsonElement pages))
            return (blocks, pageLanguage);

        foreach (JsonElement page in pages.EnumerateArray())
        {
            string? detected = TopLanguage(page);
            if (detected != null && pageLanguage == "auto") pageLanguage = detected;
            if (!page.TryGetProperty("blocks", out JsonElement pageBlocks)) continue;

            foreach (JsonElement pageBlock in pageBlocks.EnumerateArray())
            {
                if (!pageBlock.TryGetProperty("paragraphs", out JsonElement paragraphs)) continue;
                foreach (JsonElement paragraph in paragraphs.EnumerateArray())
                {
                    string language = TopLanguage(paragraph) ?? detected ?? "auto";
                    // Text already in the target language needs no translation.
                    if (LanguageCodes.SameLanguage(language, targetCode)) continue;

                    bool noSpaces = language.StartsWith("ja", StringComparison.OrdinalIgnoreCase)
                                 || language.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
                    (string text, int lines) = ParagraphText(paragraph, noSpaces);
                    text = text.Trim();
                    if (text.Length == 0 || !HasLetters(text)) continue;
                    if (!paragraph.TryGetProperty("boundingBox", out JsonElement box)) continue;
                    Rectangle rect = ToRectangle(box);
                    rect.Intersect(new Rectangle(0, 0, frame.Width, frame.Height));
                    if (rect.Width < 4 || rect.Height < 4) continue;

                    blocks.Add(new TextBlockInfo
                    {
                        Rect = rect,
                        Source = text,
                        LineHeight = Math.Max(8, (double)rect.Height / Math.Max(1, lines))
                    });
                }
            }
        }
        return (blocks, pageLanguage);
    }

    /// <summary>The service's own error message, cut short because it is shown in a notification.</summary>
    private static string ErrorText(JsonElement error)
    {
        string text = error.TryGetProperty("message", out JsonElement message) && message.ValueKind == JsonValueKind.String
            ? message.GetString() ?? "error"
            : "error";
        return text.Length > 200 ? text.Substring(0, 200) : text;
    }

    private static string? TopLanguage(JsonElement element)
    {
        if (element.TryGetProperty("property", out JsonElement property)
            && property.TryGetProperty("detectedLanguages", out JsonElement languages)
            && languages.ValueKind == JsonValueKind.Array && languages.GetArrayLength() > 0
            && languages[0].TryGetProperty("languageCode", out JsonElement code))
        {
            return code.GetString();
        }
        return null;
    }

    /// <summary>Joins a paragraph's symbols into text, honouring the spaces and line breaks Vision reports.</summary>
    private static (string Text, int Lines) ParagraphText(JsonElement paragraph, bool noSpaces)
    {
        var sb = new StringBuilder();
        int lines = 1;
        if (!paragraph.TryGetProperty("words", out JsonElement words)) return ("", 1);
        foreach (JsonElement word in words.EnumerateArray())
        {
            if (!word.TryGetProperty("symbols", out JsonElement symbols)) continue;
            foreach (JsonElement symbol in symbols.EnumerateArray())
            {
                if (symbol.TryGetProperty("text", out JsonElement text)) sb.Append(text.GetString());
                if (symbol.TryGetProperty("property", out JsonElement property)
                    && property.TryGetProperty("detectedBreak", out JsonElement detectedBreak)
                    && detectedBreak.TryGetProperty("type", out JsonElement type))
                {
                    switch (type.GetString())
                    {
                        case "SPACE":
                        case "SURE_SPACE":
                            sb.Append(' ');
                            break;
                        case "EOL_SURE_SPACE":
                        case "LINE_BREAK":
                            lines++;
                            if (!noSpaces) sb.Append(' ');
                            break;
                    }
                }
            }
        }
        // The last symbol of a paragraph always carries a line break, which is not an extra line.
        return (sb.ToString(), Math.Max(1, lines - 1));
    }

    private static Rectangle ToRectangle(JsonElement box)
    {
        int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
        if (box.TryGetProperty("vertices", out JsonElement vertices))
        {
            foreach (JsonElement vertex in vertices.EnumerateArray())
            {
                // Vision leaves out coordinates that are zero.
                int x = vertex.TryGetProperty("x", out JsonElement vx) ? vx.GetInt32() : 0;
                int y = vertex.TryGetProperty("y", out JsonElement vy) ? vy.GetInt32() : 0;
                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x);
                bottom = Math.Max(bottom, y);
            }
        }
        if (left == int.MaxValue) return Rectangle.Empty;
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    private static bool HasLetters(string text)
    {
        foreach (char c in text)
        {
            if (char.IsLetter(c)) return true;
        }
        return false;
    }
}
