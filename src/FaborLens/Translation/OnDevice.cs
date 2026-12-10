using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace FaborLens;

/// <summary>
/// Translates on this PC with a small open model (OPUS-MT), so it needs no key, has no limits
/// and sends the text nowhere. The model for a language pair is downloaded once, on first use.
/// </summary>
internal sealed class OnDeviceTranslator : ITranslator
{
    private readonly string _target;

    public OnDeviceTranslator(string targetCode)
    {
        _target = LanguageCodes.Google(targetCode);
    }

    public string Name => "On-device";
    public int MaxBatchItems => 16;
    public int MaxBatchChars => 2000;

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, string sourceTag, CancellationToken ct)
    {
        if (texts.Count == 0) return Array.Empty<string>();
        string source = LanguageCodes.Google(sourceTag);
        string repository = ModelStore.RepositoryFor(source, _target)
            ?? throw new InvalidOperationException(source == "auto"
                ? "The on-device translator needs to know the language. Choose it under From."
                : "The on-device translator has no model for " + source + " to " + _target + " yet.");

        MarianModel model = await ModelStore.LoadAsync(repository).ConfigureAwait(false);

        // Each text is independent, so they are translated side by side on a few cores.
        int workers = Math.Clamp(Environment.ProcessorCount / 2, 1, 6);
        return await Task.Run(() =>
        {
            var results = new string[texts.Count];
            Parallel.For(0, texts.Count, new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = ct },
                i => results[i] = model.Translate(texts[i]));
            return (IReadOnlyList<string>)results;
        }, ct).ConfigureAwait(false);
    }
}

/// <summary>Finds, downloads and keeps the on-device models.</summary>
internal static class ModelStore
{
    private const string Host = "https://huggingface.co/";
    private const long MaxFileBytes = 400L * 1024 * 1024;

    // Source and target language to the model that translates between them.
    private static readonly Dictionary<string, string> Repositories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["ja>en"] = "Xenova/opus-mt-ja-en",
        ["zh-CN>en"] = "Xenova/opus-mt-zh-en",
        ["zh-TW>en"] = "Xenova/opus-mt-zh-en",
        ["ko>en"] = "Xenova/opus-mt-ko-en",
        ["fr>en"] = "Xenova/opus-mt-fr-en",
        ["de>en"] = "Xenova/opus-mt-de-en",
        ["es>en"] = "Xenova/opus-mt-es-en",
        ["it>en"] = "Xenova/opus-mt-it-en",
        ["ru>en"] = "Xenova/opus-mt-ru-en"
    };

    /// <summary>
    /// The exact version of each model and a digest of its files. A download that does not
    /// match is thrown away, so a changed or tampered model is never run. Regenerate these
    /// with "FaborLens.exe --model-digests file.txt" when moving to a newer model.
    /// </summary>
    private static readonly Dictionary<string, (string Revision, string Digest)> Pinned =
        new Dictionary<string, (string Revision, string Digest)>
        {
            ["Xenova/opus-mt-de-en"] = ("399dfd68706739fffd503f876093e455ae268a06", "0ae369a58d582b4ba7f5b13bcf8c3f5b04b883773ba8b41053484f24eb3381cf"),
            ["Xenova/opus-mt-es-en"] = ("eadfd7c658a9d8929ac3b8e996b68a68e2c7d480", "02b94b2807e9bc8d14fff1b75290b9497e762c68d32104a0d4fb5b68340129c4"),
            ["Xenova/opus-mt-fr-en"] = ("6b166a182780e118c997879d0ad5be4b53671644", "f95a46e0dc5c4fde86e31cba59d6a1d2621d76d85a5baecbcf3e62a35f5e25b1"),
            ["Xenova/opus-mt-it-en"] = ("fd0b89b9c052adc1f2f64152f555aa17353728be", "fc4c06584af4a00bf6344a2e82dfd8f10967c1c100b8187c12f587b85e164e1d"),
            ["Xenova/opus-mt-ja-en"] = ("1a906cfaaf7c8f4193f67f5885c082aa6dbd9d16", "ed3d8e88f0cc59db292b3ff30cd445cb1f24a23ca1500dc46a7b1558fc8c98cc"),
            ["Xenova/opus-mt-ko-en"] = ("d9fa1ac6008242100fecb4fff9b0a5917a1be81f", "9dd69950e637baf997dd8423ec854daea711971a239566428d92b7e8638005c9"),
            ["Xenova/opus-mt-ru-en"] = ("afe8c6c738ec81b6d033fd8f44f9678a639a7c67", "74a9c204ad826c4a3f8adb97b82ccc99daebb7ad8ca090f49c291830a3831821"),
            ["Xenova/opus-mt-zh-en"] = ("39d480d52a9ea3065a1f117adfe4dbc55de10e6f", "21f0db45f6a942a4340cfabb0a84c7f9f2ea3219e19b35761155c7022fd0a097")
        };

    private static readonly string[] Files =
    {
        "config.json", "vocab.json", "tokenizer.json",
        "onnx/encoder_model_quantized.onnx", "onnx/decoder_model_merged_quantized.onnx"
    };

    // Models are large, so they are streamed to disk, not buffered; this client has no key to protect.
    private static readonly HttpClient Http = Net.CreateClient(TimeSpan.FromMinutes(30), followRedirects: true);
    private static readonly ConcurrentDictionary<string, Lazy<Task<MarianModel>>> Loaded =
        new ConcurrentDictionary<string, Lazy<Task<MarianModel>>>();

    /// <summary>The models that can be used, with a name to show for each.</summary>
    public static readonly (string Repository, string Name)[] Available =
    {
        ("Xenova/opus-mt-ja-en", "Japanese to English"),
        ("Xenova/opus-mt-zh-en", "Chinese to English"),
        ("Xenova/opus-mt-ko-en", "Korean to English"),
        ("Xenova/opus-mt-fr-en", "French to English"),
        ("Xenova/opus-mt-de-en", "German to English"),
        ("Xenova/opus-mt-es-en", "Spanish to English"),
        ("Xenova/opus-mt-it-en", "Italian to English"),
        ("Xenova/opus-mt-ru-en", "Russian to English")
    };

    /// <summary>The space a downloaded model takes, in bytes, or 0 when it is not on this PC.</summary>
    public static long SizeOnDisk(string repository)
    {
        if (!IsDownloaded(repository)) return 0;
        try
        {
            return new DirectoryInfo(FolderFor(repository)).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch (Exception ex) when (Protection.IsStorageError(ex))
        {
            return 0;
        }
    }

    /// <summary>Deletes a downloaded model. It is fetched again if it is needed later.</summary>
    public static void Remove(string repository)
    {
        if (Loaded.TryRemove(repository, out Lazy<Task<MarianModel>>? entry)
            && entry.IsValueCreated && entry.Value.IsCompletedSuccessfully)
        {
            entry.Value.Result.Dispose(); // let go of the files before deleting them
        }
        string folder = FolderFor(repository);
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    /// <summary>
    /// Raised while a model is being downloaded, with a short message and how far it has got
    /// (0 to 1). Raised from a background thread.
    /// </summary>
    public static event Action<string, double>? Progress;

    // Roughly how much of the whole download each file in Files is, so the bar moves evenly.
    private static readonly double[] FileShare = { 0.0, 0.01, 0.05, 0.40, 0.54 };

    public static string Folder => Path.Combine(Settings.DataFolder, "models");

    public static string? RepositoryFor(string source, string target) =>
        Repositories.TryGetValue(source + ">" + target, out string? repository) ? repository : null;

    private static string FolderFor(string repository) => Path.Combine(Folder, repository.Replace('/', '_'));

    public static bool IsDownloaded(string repository) => File.Exists(Path.Combine(FolderFor(repository), "complete"));

    /// <summary>Returns the model, downloading it first if needed. Concurrent callers share one download.</summary>
    public static async Task<MarianModel> LoadAsync(string repository)
    {
        Lazy<Task<MarianModel>> entry = Loaded.GetOrAdd(repository,
            key => new Lazy<Task<MarianModel>>(() => Task.Run(() => DownloadAndLoadAsync(key))));
        try
        {
            return await entry.Value.ConfigureAwait(false);
        }
        catch
        {
            Loaded.TryRemove(repository, out _); // so the next attempt starts afresh
            throw;
        }
    }

    private static async Task<MarianModel> DownloadAndLoadAsync(string repository)
    {
        string folder = FolderFor(repository);
        if (!IsDownloaded(repository))
        {
            if (!Pinned.TryGetValue(repository, out (string Revision, string Digest) pinned))
                throw new InvalidOperationException("The on-device model for this language has not been verified yet.");

            double done = 0;
            for (int i = 0; i < Files.Length; i++)
            {
                double before = done, share = FileShare[i];
                int lastPercent = -1;
                await DownloadAsync(Host + repository + "/resolve/" + pinned.Revision + "/" + Files[i], Path.Combine(folder, Files[i]),
                    (received, total) =>
                    {
                        double fraction = before + share * (total > 0 ? Math.Min(1.0, (double)received / total.Value) : 0);
                        int percent = (int)(fraction * 100);
                        if (percent == lastPercent) return; // one update per percent is plenty
                        lastPercent = percent;
                        Progress?.Invoke("Downloading the language model: " + percent + "%", fraction);
                    }).ConfigureAwait(false);
                done += share;
            }
            Progress?.Invoke("Checking the download...", 1);
            if (!string.Equals(Digest(folder), pinned.Digest, StringComparison.OrdinalIgnoreCase))
            {
                Directory.Delete(folder, true);
                throw new InvalidOperationException("The downloaded on-device model did not match its expected checksum, so it was deleted.");
            }
            File.WriteAllText(Path.Combine(folder, "complete"), DateTime.UtcNow.ToString("o"));
            Progress?.Invoke("The on-device language model is ready.", 1);
        }
        return MarianModel.Load(folder);
    }

    /// <summary>One SHA-256 over the SHA-256 of every model file, in a fixed order.</summary>
    private static string Digest(string folder)
    {
        var lines = new List<string>();
        foreach (string file in Files)
        {
            using FileStream stream = File.OpenRead(Path.Combine(folder, file));
            lines.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant());
        }
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines)))).ToLowerInvariant();
    }

    /// <summary>
    /// Developer tool: downloads the current version of every model and returns the lines to
    /// paste into Pinned. Check the models translate properly before trusting new values.
    /// </summary>
    public static async Task<string> DescribeAllAsync()
    {
        var report = new StringBuilder();
        foreach (string repository in Repositories.Values.Distinct())
        {
            try
            {
                string revision;
                using (JsonDocument info = JsonDocument.Parse(await Http.GetStringAsync(Host + "api/models/" + repository).ConfigureAwait(false)))
                    revision = info.RootElement.GetProperty("sha").GetString() ?? "";

                string folder = Path.Combine(Path.GetTempPath(), "faborlens-digest", repository.Replace('/', '_'));
                foreach (string file in Files)
                    await DownloadAsync(Host + repository + "/resolve/" + revision + "/" + file, Path.Combine(folder, file)).ConfigureAwait(false);
                report.AppendLine("            [\"" + repository + "\"] = (\"" + revision + "\", \"" + Digest(folder) + "\"),");
                Directory.Delete(folder, true);
            }
            catch (Exception ex)
            {
                report.AppendLine("            // " + repository + ": " + ex.Message);
            }
        }
        return report.ToString();
    }

    private static async Task DownloadAsync(string address, string path, Action<long, long?>? onProgress = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string partial = path + ".part";
        using (HttpResponseMessage response = await Http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
        {
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException("Could not download the on-device model (" + (int)response.StatusCode + "). Check the internet connection.");
            if (response.Content.Headers.ContentLength > MaxFileBytes)
                throw new InvalidOperationException("The on-device model is larger than expected, so it was not downloaded.");

            using Stream input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using FileStream output = File.Create(partial);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await input.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                total += read;
                onProgress?.Invoke(total, response.Content.Headers.ContentLength);
                if (total > MaxFileBytes) throw new InvalidOperationException("The on-device model is larger than expected, so it was not downloaded.");
                await output.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
            }
        }
        File.Move(partial, path, true);
    }
}

/// <summary>One OPUS-MT (Marian) model: splits text into pieces, runs the model, and joins the result.</summary>
internal sealed class MarianModel : IDisposable
{
    private const char Space = '▁'; // the "▁" that marks the start of a word
    private const int MaxOutputTokens = 256;
    private const string PastPrefix = "past_key_values.";
    private const string PresentPrefix = "present.";

    private readonly InferenceSession _encoder;
    private readonly InferenceSession _decoder;
    private readonly Dictionary<string, int> _ids;
    private readonly string[] _pieces;
    private readonly Dictionary<string, float> _scores;
    private readonly int _eos, _pad, _unk, _start, _longestPiece, _heads, _headSize;
    private readonly float _unknownScore;

    private MarianModel(InferenceSession encoder, InferenceSession decoder, Dictionary<string, int> ids,
        Dictionary<string, float> scores, int eos, int pad, int start, int heads, int headSize)
    {
        _heads = heads;
        _headSize = headSize;
        _encoder = encoder;
        _decoder = decoder;
        _ids = ids;
        _scores = scores;
        _eos = eos;
        _pad = pad;
        _start = start;
        _unk = ids.TryGetValue("<unk>", out int unk) ? unk : 1;
        _pieces = new string[ids.Values.Max() + 1];
        foreach (KeyValuePair<string, int> pair in ids) _pieces[pair.Value] = pair.Key;
        _longestPiece = Math.Min(32, scores.Keys.Max(k => k.Length));
        _unknownScore = scores.Values.Min() - 10;
    }

    public static MarianModel Load(string folder)
    {
        using JsonDocument config = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "config.json")));
        int eos = config.RootElement.GetProperty("eos_token_id").GetInt32();
        int pad = config.RootElement.GetProperty("pad_token_id").GetInt32();
        int start = config.RootElement.GetProperty("decoder_start_token_id").GetInt32();
        int heads = config.RootElement.GetProperty("decoder_attention_heads").GetInt32();
        int headSize = config.RootElement.GetProperty("d_model").GetInt32() / heads;

        var ids = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(Path.Combine(folder, "vocab.json")))
                  ?? throw new InvalidDataException("vocab.json is empty.");

        // tokenizer.json holds each piece's score, which decides how text is split.
        var scores = new Dictionary<string, float>();
        using (JsonDocument tokenizer = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "tokenizer.json"))))
        {
            JsonElement model = tokenizer.RootElement.GetProperty("model");
            string type = model.TryGetProperty("type", out JsonElement t) ? t.GetString() ?? "" : "";
            if (type != "Unigram" || !model.TryGetProperty("vocab", out JsonElement vocab) || vocab.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Unsupported tokenizer: type '" + type + "', keys " + string.Join(",", model.EnumerateObject().Select(p => p.Name)));
            foreach (JsonElement entry in vocab.EnumerateArray())
                scores[entry[0].GetString() ?? ""] = (float)entry[1].GetDouble();
        }

        var options = new SessionOptions { IntraOpNumThreads = 1 }; // texts run in parallel instead
        var encoder = new InferenceSession(Path.Combine(folder, "onnx", "encoder_model_quantized.onnx"), options);
        var decoder = new InferenceSession(Path.Combine(folder, "onnx", "decoder_model_merged_quantized.onnx"), options);
        return new MarianModel(encoder, decoder, ids, scores, eos, pad, start, heads, headSize);
    }

    /// <summary>
    /// Splits text into the model's pieces: the split whose pieces have the best total score.
    /// </summary>
    internal List<string> Tokenise(string text)
    {
        string normal = string.Join(Space.ToString(),
            text.Normalize(NormalizationForm.FormKC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (normal.Length == 0) return new List<string>();
        normal = Space + normal;

        int n = normal.Length;
        var best = new float[n + 1];
        var from = new int[n + 1];
        for (int end = 1; end <= n; end++)
        {
            best[end] = float.NegativeInfinity;
            for (int begin = Math.Max(0, end - _longestPiece); begin < end; begin++)
            {
                float score;
                if (_scores.TryGetValue(normal.Substring(begin, end - begin), out float known)) score = known;
                else if (end - begin == 1) score = _unknownScore; // a character the model has never seen
                else continue;
                if (best[begin] + score > best[end])
                {
                    best[end] = best[begin] + score;
                    from[end] = begin;
                }
            }
        }

        var pieces = new List<string>();
        for (int end = n; end > 0; end = from[end]) pieces.Add(normal.Substring(from[end], end - from[end]));
        pieces.Reverse();
        return pieces;
    }

    public string Translate(string text)
    {
        List<string> pieces = Tokenise(text);
        if (pieces.Count == 0) return "";

        int n = pieces.Count + 1;
        var inputIds = new DenseTensor<long>(new[] { 1, n });
        var mask = new DenseTensor<long>(new[] { 1, n });
        for (int i = 0; i < pieces.Count; i++) inputIds[0, i] = _ids.TryGetValue(pieces[i], out int id) ? id : _unk;
        inputIds[0, n - 1] = _eos;
        for (int i = 0; i < n; i++) mask[0, i] = 1;

        using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> encoded = _encoder.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor("input_ids", inputIds),
            NamedOnnxValue.CreateFromTensor("attention_mask", mask)
        });
        DenseTensor<float> hidden = encoded.First().AsTensor<float>().ToDenseTensor();

        // Greedy decoding: repeatedly ask for the most likely next piece until the model says stop.
        // After the first step the model is given only the newest piece plus the state it
        // returned last time, which is far quicker than re-reading the whole sentence so far.
        var output = new List<long> { _start };
        var state = new Dictionary<string, DenseTensor<float>>();
        bool first = true;
        int limit = Math.Min(MaxOutputTokens, n * 3 + 20);
        while (output.Count < limit)
        {
            var inputs = new List<NamedOnnxValue>();
            foreach (string name in _decoder.InputMetadata.Keys)
            {
                if (name == "input_ids")
                    inputs.Add(NamedOnnxValue.CreateFromTensor(name, new DenseTensor<long>(new[] { output[output.Count - 1] }, new[] { 1, 1 })));
                else if (name == "encoder_attention_mask")
                    inputs.Add(NamedOnnxValue.CreateFromTensor(name, mask));
                else if (name == "encoder_hidden_states")
                    inputs.Add(NamedOnnxValue.CreateFromTensor(name, hidden));
                else if (name == "use_cache_branch")
                    inputs.Add(NamedOnnxValue.CreateFromTensor(name, new DenseTensor<bool>(new[] { !first }, new[] { 1 })));
                else if (name.StartsWith(PastPrefix, StringComparison.Ordinal))
                    // Ignored on the first step, but the model still needs something of the right shape.
                    inputs.Add(NamedOnnxValue.CreateFromTensor(name, first
                        ? new DenseTensor<float>(new[] { 1, _heads, 1, _headSize })
                        : state[PresentPrefix + name.Substring(PastPrefix.Length)]));
                else
                    throw new InvalidDataException("Unexpected model input '" + name + "' among " + string.Join(",", _decoder.InputMetadata.Keys));
            }

            int next = _eos;
            using (IDisposableReadOnlyCollection<DisposableNamedOnnxValue> step = _decoder.Run(inputs))
            {
                foreach (DisposableNamedOnnxValue value in step)
                {
                    if (value.Name == "logits")
                    {
                        Tensor<float> logits = value.AsTensor<float>();
                        int vocabulary = logits.Dimensions[2];
                        int offset = (logits.Dimensions[1] - 1) * vocabulary;
                        ReadOnlySpan<float> scores = (logits as DenseTensor<float> ?? logits.ToDenseTensor()).Buffer.Span;
                        float top = float.NegativeInfinity;
                        for (int v = 0; v < vocabulary; v++)
                        {
                            if (v == _pad) continue; // the model is never allowed to produce padding
                            if (scores[offset + v] > top)
                            {
                                top = scores[offset + v];
                                next = v;
                            }
                        }
                    }
                    else if (value.Name.StartsWith(PresentPrefix, StringComparison.Ordinal)
                             && (first || value.Name.Contains(".decoder.", StringComparison.Ordinal)))
                    {
                        // The part about the source sentence never changes, so it is kept from the first step only.
                        state[value.Name] = value.AsTensor<float>().ToDenseTensor();
                    }
                }
            }
            first = false;
            if (next == _eos) break;
            output.Add(next);
        }

        var result = new StringBuilder();
        foreach (long id in output.Skip(1))
        {
            string? piece = id >= 0 && id < _pieces.Length ? _pieces[id] : null;
            if (piece != null && piece != "<unk>" && piece != "<pad>" && piece != "</s>") result.Append(piece);
        }
        return result.ToString().Replace(Space, ' ').Trim();
    }

    public void Dispose()
    {
        _encoder.Dispose();
        _decoder.Dispose();
    }
}
