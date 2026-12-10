using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FaborLens;

internal interface ITranslator
{
    /// <summary>The service's name as shown to the user, such as "DeepL".</summary>
    string Name { get; }

    /// <summary>Names the cache file. Stays the same even when a fallback service did the work.</summary>
    string CacheName => Name;

    /// <param name="sourceTag">The language being read, as a Windows language tag, or "auto".</param>
    Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, string sourceTag, CancellationToken ct);

    /// <summary>The most texts, and the most characters, to send in one request.</summary>
    int MaxBatchItems => 25;
    int MaxBatchChars => 1200;
}

internal static class TranslatorFactory
{
    // When the chosen service is unavailable the others are tried in this order: the largest
    // free allowance first, and the one that always costs money last.
    // The on-device translator is only used when chosen, because its first use downloads a model.
    private static readonly string[] FallbackOrder = { "microsoft", "deepl", "google", "claude" };

    public static ITranslator Create(Settings settings)
    {
        var order = new List<string> { settings.Provider };
        foreach (string provider in FallbackOrder)
        {
            if (!order.Contains(provider)) order.Add(provider);
        }

        var usable = new List<ITranslator>();
        foreach (string provider in order)
        {
            ITranslator? translator = Make(provider, settings);
            if (translator != null) usable.Add(translator);
        }

        // Google needs no key, so the list is never empty.
        return settings.UseFallback && usable.Count > 1 ? new FallbackTranslator(usable) : usable[0];
    }

    /// <summary>Returns null when the service's key has not been entered.</summary>
    private static ITranslator? Make(string provider, Settings settings)
    {
        ITranslator? translator = MakeBare(provider, settings);
        return translator == null ? null : new MeteredTranslator(translator, settings.StopAtFreeAllowance);
    }

    private static ITranslator? MakeBare(string provider, Settings settings)
    {
        switch (provider)
        {
            case "microsoft":
                return settings.MicrosoftKey.Length > 0
                    ? new MicrosoftTranslator(settings.MicrosoftKey, settings.MicrosoftRegion, settings.TargetLang)
                    : null;
            case "deepl":
                return settings.DeepLKey.Length > 0 ? new DeepLTranslator(settings.DeepLKey, settings.TargetLang) : null;
            case "claude":
                return settings.ClaudeKey.Length > 0
                    ? new ClaudeTranslator(settings.ClaudeKey, settings.ClaudeModel, settings.TargetLang)
                    : null;
            case "google":
                return new GoogleFreeTranslator(settings.TargetLang);
            case "ondevice":
                return new OnDeviceTranslator(settings.TargetLang);
            default:
                return null;
        }
    }
}

/// <summary>
/// Counts what a translator is sent (see Usage) and, if asked, refuses once its free monthly
/// allowance has been used, so a fallback takes over instead of a bill arriving.
/// </summary>
internal sealed class MeteredTranslator : ITranslator
{
    private readonly ITranslator _inner;
    private readonly bool _stopAtAllowance;

    public MeteredTranslator(ITranslator inner, bool stopAtAllowance)
    {
        _inner = inner;
        _stopAtAllowance = stopAtAllowance;
    }

    public string Name => _inner.Name;
    public int MaxBatchItems => _inner.MaxBatchItems;
    public int MaxBatchChars => _inner.MaxBatchChars;

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, string sourceTag, CancellationToken ct)
    {
        long characters = texts.Sum(t => (long)t.Length);
        long allowance = Usage.Allowance(Name);
        if (_stopAtAllowance && allowance > 0 && Usage.Used(Name) + characters > allowance)
            throw new RateLimitedException(Name + "'s free allowance for this month has been used. Choose another translator, or turn off the limit under Settings.");

        IReadOnlyList<string> results = await _inner.TranslateAsync(texts, sourceTag, ct).ConfigureAwait(false);
        Usage.Add(Name, characters);
        return results;
    }
}

/// <summary>
/// Tries the chosen translator first and moves on to the next when one fails or is rate
/// limited. A translator that failed is rested for a minute, so it is not hammered while it
/// recovers.
/// </summary>
internal sealed class FallbackTranslator : ITranslator
{
    private static readonly TimeSpan Rest = TimeSpan.FromSeconds(60);

    private readonly IReadOnlyList<ITranslator> _translators;
    private readonly long[] _restUntilTicks;
    private volatile string _lastUsed;

    public FallbackTranslator(IReadOnlyList<ITranslator> translators)
    {
        _translators = translators;
        _restUntilTicks = new long[translators.Count];
        _lastUsed = translators[0].Name;
    }

    /// <summary>The translator that handled the most recent request.</summary>
    public string Name => _lastUsed;
    public string CacheName => _translators[0].Name;

    // A batch must be acceptable to whichever translator ends up taking it.
    public int MaxBatchItems => _translators.Min(t => t.MaxBatchItems);
    public int MaxBatchChars => _translators.Min(t => t.MaxBatchChars);

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, string sourceTag, CancellationToken ct)
    {
        // Rested translators go to the back of the queue; they are only tried if all else fails.
        long now = DateTime.UtcNow.Ticks;
        var order = new List<int>();
        for (int i = 0; i < _translators.Count; i++)
        {
            if (now >= Interlocked.Read(ref _restUntilTicks[i])) order.Add(i);
        }
        for (int i = 0; i < _translators.Count; i++)
        {
            if (!order.Contains(i)) order.Add(i);
        }

        Exception? first = null;
        foreach (int index in order)
        {
            ITranslator translator = _translators[index];
            try
            {
                IReadOnlyList<string> results = await translator.TranslateAsync(texts, sourceTag, ct).ConfigureAwait(false);
                _lastUsed = translator.Name;
                return results;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw; // the caller gave up; this is not a failure of the service
            }
            catch (Exception ex)
            {
                // Whatever went wrong (rate limit, network, bad key), the next service may still work.
                first ??= ex;
                Interlocked.Exchange(ref _restUntilTicks[index], (DateTime.UtcNow + Rest).Ticks);
            }
        }
        throw new InvalidOperationException(first?.Message ?? "No translator is available.", first);
    }
}

/// <summary>The languages offered as translation targets, and the codes each service expects.</summary>
internal static class LanguageCodes
{
    public static readonly (string Code, string Name)[] Targets =
    {
        ("en", "English"), ("ja", "Japanese"), ("zh-CN", "Chinese (Simplified)"), ("zh-TW", "Chinese (Traditional)"),
        ("ko", "Korean"), ("fr", "French"), ("de", "German"), ("es", "Spanish"), ("it", "Italian"),
        ("pt", "Portuguese"), ("nl", "Dutch"), ("pl", "Polish"), ("ru", "Russian"), ("uk", "Ukrainian"),
        ("tr", "Turkish"), ("id", "Indonesian"), ("vi", "Vietnamese"), ("th", "Thai")
    };

    public static string TargetName(string code)
    {
        foreach ((string Code, string Name) target in Targets)
            if (string.Equals(target.Code, code, StringComparison.OrdinalIgnoreCase)) return target.Name;
        return code;
    }

    /// <summary>Converts a Windows language tag such as "zh-Hans-CN" or "en-US" to Google's code.</summary>
    public static string Google(string tag)
    {
        if (string.IsNullOrEmpty(tag) || tag == "auto") return "auto";
        string lower = tag.ToLowerInvariant();
        string language = lower.Split('-')[0];
        if (language == "zh")
            return lower.Contains("hant") || lower.EndsWith("-tw") || lower.EndsWith("-hk") || lower.EndsWith("-mo") ? "zh-TW" : "zh-CN";
        if (language == "nb" || language == "nn") return "no";
        if (language == "fil") return "tl";
        return language;
    }

    /// <summary>DeepL's source language code, or null to let DeepL detect it.</summary>
    public static string? DeepLSource(string tag)
    {
        if (string.IsNullOrEmpty(tag) || tag == "auto") return null;
        string language = tag.ToLowerInvariant().Split('-')[0];
        if (language == "nn") language = "nb";
        return language.ToUpperInvariant();
    }

    public static string DeepLTarget(string code)
    {
        switch (code.ToLowerInvariant())
        {
            case "en": return "EN-US";
            case "pt": return "PT-PT";
            case "zh-cn": return "ZH-HANS";
            case "zh-tw": return "ZH-HANT";
            default: return code.ToUpperInvariant();
        }
    }

    /// <summary>Microsoft Translator's code for one of the Targets, or for a code returned by Google().</summary>
    public static string Microsoft(string code)
    {
        switch (code.ToLowerInvariant())
        {
            case "zh-cn": return "zh-Hans";
            case "zh-tw": return "zh-Hant";
            case "pt": return "pt-pt";
            case "no": return "nb";
            case "tl": return "fil";
            default: return code;
        }
    }

    /// <summary>Microsoft's source language code, or null to let the service detect it.</summary>
    public static string? MicrosoftSource(string tag)
    {
        string code = Google(tag);
        return code == "auto" ? null : Microsoft(code);
    }

    /// <summary>True when the two codes name the same language, so no translation is needed.</summary>
    public static bool SameLanguage(string sourceTag, string targetCode)
    {
        if (sourceTag == "auto") return false;
        return string.Equals(Google(sourceTag), Google(targetCode), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Uses Google Translate's keyless web endpoint. It is unofficial and can be rate limited,
/// so switch to DeepL or Claude in the settings for heavy use.
/// </summary>
internal sealed class GoogleFreeTranslator : ITranslator
{
    public string Name => "Google";

    // This endpoint expects a browser-like user agent, and carries no key, so redirects are safe to follow.
    // It drops HTTP/2 streams when several requests share one connection, so it is used over HTTP/1.1.
    private static readonly HttpClient Http = Net.CreateClient(TimeSpan.FromSeconds(15), followRedirects: true,
        userAgent: "Mozilla/5.0 (Windows NT 10.0; Win64; x64) FaborLens/" + AppInfo.Version, http2: false);
    // The endpoint blocks an address that sends bursts, so at most two requests run at once,
    // and after a "too many requests" reply nothing more is sent for a while.
    private static readonly SemaphoreSlim Gate = new SemaphoreSlim(2);
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(60);
    private static long _pausedUntilTicks;

    private readonly string _target;

    public GoogleFreeTranslator(string target)
    {
        _target = target;
    }

    private string BaseUrl(string sourceTag) =>
        "https://translate.googleapis.com/translate_a/single?client=gtx&dt=t"
        + "&sl=" + Uri.EscapeDataString(LanguageCodes.Google(sourceTag))
        + "&tl=" + Uri.EscapeDataString(_target);

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, string sourceTag, CancellationToken ct)
    {
        if (texts.Count == 0) return Array.Empty<string>();
        if (texts.Count == 1) return new[] { (await RequestAsync(texts[0], sourceTag, ct).ConfigureAwait(false)).Trim() };

        // Send every text in one request, one per line. This is far quicker than one request each.
        string joined = string.Join("\n", texts.Select(t => t.Replace('\r', ' ').Replace('\n', ' ')));
        try
        {
            string all = await RequestAsync(joined, sourceTag, ct).ConfigureAwait(false);
            string[] parts = all.Split('\n');
            if (parts.Length == texts.Count)
                return parts.Select(p => p.Trim()).ToArray();
        }
        catch (OperationCanceledException) { throw; }
        catch (RateLimitedException) { throw; } // more requests would only make it worse
        catch
        {
            // Fall through to one request per text.
        }

        // The service merged or split lines, so the count no longer matches. Translate one by one.
        var results = new string[texts.Count];
        using var gate = new SemaphoreSlim(2);
        var tasks = new List<Task>();
        for (int i = 0; i < texts.Count; i++)
        {
            int index = i;
            tasks.Add(Task.Run(async () =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try { results[index] = (await RequestAsync(texts[index], sourceTag, ct).ConfigureAwait(false)).Trim(); }
                finally { gate.Release(); }
            }, ct));
        }
        await Task.WhenAll(tasks).ConfigureAwait(false);
        return results;
    }

    /// <summary>Sends one request, trying once more if the connection drops part-way.</summary>
    private async Task<string> RequestAsync(string text, string sourceTag, CancellationToken ct)
    {
        if (DateTime.UtcNow.Ticks < Interlocked.Read(ref _pausedUntilTicks)) throw new RateLimitedException();

        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            try
            {
                return await RequestOnceAsync(text, sourceTag, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is System.IO.IOException)
            {
                return await RequestOnceAsync(text, sourceTag, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    private static void ThrowIfRateLimited(HttpResponseMessage response)
    {
        if (response.StatusCode != System.Net.HttpStatusCode.TooManyRequests) return;
        Interlocked.Exchange(ref _pausedUntilTicks, (DateTime.UtcNow + Pause).Ticks);
        throw new RateLimitedException();
    }

    private async Task<string> RequestOnceAsync(string text, string sourceTag, CancellationToken ct)
    {
        string json;
        string baseUrl = BaseUrl(sourceTag);
        using (var content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("q", text) }))
        using (HttpResponseMessage response = await Http.PostAsync(baseUrl, content, ct).ConfigureAwait(false))
        {
            ThrowIfRateLimited(response);
            if (response.IsSuccessStatusCode)
            {
                json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                return Parse(json);
            }
        }

        // Some networks reject the POST form; retry as a plain GET.
        using (HttpResponseMessage response = await Http.GetAsync(baseUrl + "&q=" + Uri.EscapeDataString(text), ct).ConfigureAwait(false))
        {
            ThrowIfRateLimited(response);
            response.EnsureSuccessStatusCode();
            json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return Parse(json);
        }
    }

    internal static string Parse(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        var sb = new StringBuilder();
        JsonElement root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0 && root[0].ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement segment in root[0].EnumerateArray())
            {
                if (segment.ValueKind == JsonValueKind.Array && segment.GetArrayLength() > 0
                    && segment[0].ValueKind == JsonValueKind.String)
                {
                    sb.Append(segment[0].GetString());
                }
            }
        }
        return sb.ToString();
    }
}

/// <summary>A service refused the request because its rate limit or allowance has been reached.</summary>
internal sealed class RateLimitedException : Exception
{
    public RateLimitedException()
        : this("Google is limiting requests from this PC. Wait a few minutes, or choose another translator under Settings.")
    {
    }

    public RateLimitedException(string message) : base(message)
    {
    }
}

/// <summary>
/// Microsoft Translator (Azure AI Translator). Its free tier has the largest monthly allowance
/// of the services here.
/// </summary>
internal sealed class MicrosoftTranslator : ITranslator
{
    private const string Endpoint = "https://api.cognitive.microsofttranslator.com/translate?api-version=3.0";
    private static readonly HttpClient Http = Net.CreateClient(TimeSpan.FromSeconds(20));

    private readonly string _key;
    private readonly string _region;
    private readonly string _target;

    public MicrosoftTranslator(string key, string region, string target)
    {
        _key = key;
        _region = region;
        _target = LanguageCodes.Microsoft(target);
    }

    public string Name => "Microsoft";
    public int MaxBatchItems => 100;
    public int MaxBatchChars => 9000;

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, string sourceTag, CancellationToken ct)
    {
        if (texts.Count == 0) return Array.Empty<string>();

        string url = Endpoint + "&to=" + Uri.EscapeDataString(_target);
        string? source = LanguageCodes.MicrosoftSource(sourceTag);
        if (source != null) url += "&from=" + Uri.EscapeDataString(source);

        var body = new List<Dictionary<string, string>>();
        foreach (string text in texts) body.Add(new Dictionary<string, string> { ["Text"] = text });

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.TryAddWithoutValidation("Ocp-Apim-Subscription-Key", _key);
        // Keys made for a region must say which; a "Global" key must not.
        if (_region.Length > 0) request.Headers.TryAddWithoutValidation("Ocp-Apim-Subscription-Region", _region);
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await Http.SendAsync(request, ct).ConfigureAwait(false);
        int status = (int)response.StatusCode;
        if (status == 429 || status == 403)
            throw new RateLimitedException("Microsoft Translator's limit or monthly allowance has been reached.");
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("Microsoft Translator returned " + status + ". Check the key and the region.");
        string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        var results = new List<string>(texts.Count);
        using JsonDocument doc = JsonDocument.Parse(json);
        foreach (JsonElement item in doc.RootElement.EnumerateArray())
        {
            JsonElement translations = item.GetProperty("translations");
            results.Add(translations.GetArrayLength() > 0 ? translations[0].GetProperty("text").GetString() ?? "" : "");
        }
        if (results.Count != texts.Count)
            throw new InvalidOperationException("Microsoft Translator returned an unexpected number of translations.");
        return results;
    }
}

internal sealed class DeepLTranslator : ITranslator
{
    public string Name => "DeepL";

    private static readonly HttpClient Http = Net.CreateClient(TimeSpan.FromSeconds(20));
    private readonly string _key;
    private readonly string _target;

    public DeepLTranslator(string key, string target)
    {
        _key = key;
        _target = LanguageCodes.DeepLTarget(target);
    }

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, string sourceTag, CancellationToken ct)
    {
        string? source = LanguageCodes.DeepLSource(sourceTag);
        // Free-plan keys end in ":fx" and use a different host.
        string host = _key.EndsWith(":fx", StringComparison.Ordinal) ? "api-free.deepl.com" : "api.deepl.com";
        var results = new List<string>(texts.Count);

        // DeepL accepts up to 50 texts per request.
        for (int offset = 0; offset < texts.Count; offset += 50)
        {
            var fields = new List<KeyValuePair<string, string>>();
            foreach (string text in texts.Skip(offset).Take(50))
                fields.Add(new KeyValuePair<string, string>("text", text));
            if (source != null) fields.Add(new KeyValuePair<string, string>("source_lang", source));
            fields.Add(new KeyValuePair<string, string>("target_lang", _target));

            using var request = new HttpRequestMessage(HttpMethod.Post, "https://" + host + "/v2/translate");
            request.Headers.TryAddWithoutValidation("Authorization", "DeepL-Auth-Key " + _key);
            request.Content = new FormUrlEncodedContent(fields);

            using HttpResponseMessage response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            int status = (int)response.StatusCode;
            if (status == 429 || status == 456)
                throw new RateLimitedException("DeepL's limit or monthly allowance has been reached.");
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException("DeepL returned " + (int)response.StatusCode + ". Check the key, and that DeepL supports this language.");
            string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            using JsonDocument doc = JsonDocument.Parse(json);
            foreach (JsonElement item in doc.RootElement.GetProperty("translations").EnumerateArray())
                results.Add(item.GetProperty("text").GetString() ?? "");
        }

        if (results.Count != texts.Count)
            throw new InvalidOperationException("DeepL returned an unexpected number of translations.");
        return results;
    }
}

/// <summary>
/// Translates with Claude through the Anthropic API. All the text from the area goes in one
/// request, so the model can use the surrounding labels to pick the right meaning.
/// </summary>
internal sealed class ClaudeTranslator : ITranslator
{
    public string Name => "Claude";

    private static readonly HttpClient Http = Net.CreateClient(TimeSpan.FromSeconds(45));
    private static readonly JsonSerializerOptions Relaxed = new JsonSerializerOptions
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _key;
    private readonly string _model;
    private readonly string _targetName;

    public ClaudeTranslator(string key, string model, string targetCode)
    {
        _key = key;
        _model = string.IsNullOrWhiteSpace(model) ? Settings.DefaultClaudeModel : model.Trim();
        _targetName = LanguageCodes.TargetName(targetCode);
    }

    public int MaxBatchItems => 80;
    public int MaxBatchChars => 6000;

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, string sourceTag, CancellationToken ct)
    {
        if (texts.Count == 0) return Array.Empty<string>();

        string system =
            "You translate on-screen text into " + _targetName + ". The user sends a JSON array of strings taken from one "
            + "screen: menu items, buttons, headings and sentences. Translate each string into natural " + _targetName
            + ", using the other strings as context to choose the right meaning. Keep each translation about as short as "
            + "its original where you can, because it has to fit in the same space. Leave strings that are already in "
            + _targetName + ", and plain numbers or codes, unchanged. Reply with only a JSON array of strings, the same "
            + "length and in the same order as the input, with no other text.";

        var payload = new Dictionary<string, object>
        {
            ["model"] = _model,
            ["max_tokens"] = 8000,
            ["system"] = system,
            ["messages"] = new object[]
            {
                new Dictionary<string, object>
                {
                    ["role"] = "user",
                    ["content"] = JsonSerializer.Serialize(texts, Relaxed)
                }
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
        request.Headers.TryAddWithoutValidation("x-api-key", _key);
        request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        request.Content = new StringContent(JsonSerializer.Serialize(payload, Relaxed), Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await Http.SendAsync(request, ct).ConfigureAwait(false);
        string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if ((int)response.StatusCode == 429)
            throw new RateLimitedException("Claude is limiting requests for this key. Wait a moment.");
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("Claude returned " + (int)response.StatusCode + ". Check the key, and the ClaudeModel name in settings.json.");

        var reply = new StringBuilder();
        using (JsonDocument doc = JsonDocument.Parse(json))
        {
            if (doc.RootElement.TryGetProperty("content", out JsonElement content))
            {
                foreach (JsonElement part in content.EnumerateArray())
                {
                    if (part.TryGetProperty("text", out JsonElement text)) reply.Append(text.GetString());
                }
            }
        }

        // Take the JSON array out of the reply, in case the model added anything around it.
        string all = reply.ToString();
        int start = all.IndexOf('[');
        int end = all.LastIndexOf(']');
        if (start < 0 || end <= start) throw new InvalidOperationException("Claude's reply was not in the expected format.");
        List<string>? results = JsonSerializer.Deserialize<List<string>>(all.Substring(start, end - start + 1));
        if (results == null || results.Count != texts.Count)
            throw new InvalidOperationException("Claude returned a different number of translations than texts.");
        return results;
    }
}
