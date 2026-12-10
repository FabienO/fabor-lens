using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace FaborLens.Tests;

public class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Alt+S", Native.MOD_CONTROL | Native.MOD_ALT, (uint)'S')]
    [InlineData("ctrl + shift + f5", Native.MOD_CONTROL | Native.MOD_SHIFT, 0x74u)]
    [InlineData("Win+1", Native.MOD_WIN, (uint)'1')]
    public void Parses_valid_combinations(string text, uint modifiers, uint key)
    {
        Assert.True(Hotkey.TryParse(text, out uint m, out uint k));
        Assert.Equal(modifiers, m);
        Assert.Equal(key, k);
    }

    [Theory]
    [InlineData("")]
    [InlineData("S")]          // no modifier would swallow ordinary typing
    [InlineData("Ctrl+Alt")]   // no key
    [InlineData("Ctrl+Home")]  // not a supported key
    public void Rejects_unusable_combinations(string text)
    {
        Assert.False(Hotkey.TryParse(text, out _, out _));
    }
}

public class LanguageCodeTests
{
    [Theory]
    [InlineData("ja", "ja")]
    [InlineData("en-US", "en")]
    [InlineData("zh-Hans-CN", "zh-CN")]
    [InlineData("zh-Hant-TW", "zh-TW")]
    [InlineData("auto", "auto")]
    public void Converts_windows_tags_for_google(string tag, string expected) =>
        Assert.Equal(expected, LanguageCodes.Google(tag));

    [Fact]
    public void Maps_targets_for_each_service()
    {
        Assert.Equal("EN-US", LanguageCodes.DeepLTarget("en"));
        Assert.Equal("ZH-HANS", LanguageCodes.DeepLTarget("zh-CN"));
        Assert.Equal("zh-Hant", LanguageCodes.Microsoft("zh-TW"));
        Assert.Null(LanguageCodes.MicrosoftSource("auto"));
        Assert.Equal("zh-Hans", LanguageCodes.MicrosoftSource("zh-Hans-CN"));
    }

    [Fact]
    public void Knows_when_no_translation_is_needed()
    {
        Assert.True(LanguageCodes.SameLanguage("en-GB", "en"));
        Assert.False(LanguageCodes.SameLanguage("ja", "en"));
        Assert.False(LanguageCodes.SameLanguage("auto", "en"));
    }
}

public class SettingsTests
{
    [Fact]
    public void Normalise_corrects_values_read_from_a_hand_edited_file()
    {
        var settings = new Settings
        {
            Provider = "something-else",
            Theme = "purple",
            TargetLang = "xx",
            SourceLang = "ja; rm -rf",
            FontFamily = @"\\server\share\#evil",
            DeepLKey = "abc def",              // a space cannot go in a header
            ClaudeKey = "  sk-valid-123  ",
            LivePollMs = 1,
            LiveSettleMs = 999999,
            ClaudeModel = "bad model name!"
        };
        settings.AppAreas.Add(new AppArea { Process = "chrome", X = 0.1, Y = 0.1, Width = 0.5, Height = 0.5 });
        settings.AppAreas.Add(new AppArea { Process = "broken", X = 5, Y = 0, Width = 1, Height = 1 });

        settings.Normalise();

        Assert.Equal("google", settings.Provider);
        Assert.Equal("system", settings.Theme);
        Assert.Equal("en", settings.TargetLang);
        Assert.Equal("auto", settings.SourceLang);
        Assert.Equal("Segoe UI", settings.FontFamily);
        Assert.Equal("", settings.DeepLKey);
        Assert.Equal("sk-valid-123", settings.ClaudeKey);
        Assert.Equal(50, settings.LivePollMs);
        Assert.Equal(5000, settings.LiveSettleMs);
        Assert.Equal(Settings.DefaultClaudeModel, settings.ClaudeModel);
        Assert.Single(settings.AppAreas);
    }

    [Fact]
    public void A_clone_is_equal_until_something_changes()
    {
        var settings = new Settings();
        settings.Normalise();
        Settings copy = settings.Clone();
        Assert.False(copy.DiffersFrom(settings));

        copy.TargetLang = "ja";
        Assert.True(copy.DiffersFrom(settings));
        Assert.True(copy.ReadsDifferentlyFrom(settings));

        copy = settings.Clone();
        copy.Theme = "dark";
        Assert.True(copy.DiffersFrom(settings));
        Assert.False(copy.ReadsDifferentlyFrom(settings)); // a theme change must not re-translate
    }

    [Fact]
    public void Keys_survive_being_protected_and_read_back()
    {
        string stored = Protection.ProtectText("my-secret-key");
        Assert.DoesNotContain("my-secret-key", stored);
        Assert.Equal("my-secret-key", Protection.UnprotectText(stored));
        Assert.Equal("", Protection.UnprotectText("not-valid-base64!"));
    }
}

public class ScriptFilterTests
{
    [Theory]
    [InlineData("期間限定キャンペーン", true)]
    [InlineData("12月25日まで", true)]
    [InlineData("iPhone 15 Pro 用ケース", true)]                    // a mixed label still counts
    [InlineData("Customer-Centric Business Operations の", false)]  // English with one stray character
    [InlineData("Help & Support", false)]
    public void Only_text_mostly_in_the_source_script_is_translated(string text, bool expected) =>
        Assert.Equal(expected, OcrService.HasScript(Script.Japanese, text));
}

public class ChunkingTests
{
    [Fact]
    public void Splits_by_item_count_and_by_length()
    {
        var texts = Enumerable.Repeat("12345", 7).ToList();
        Assert.Equal(new[] { 3, 3, 1 }, Controller.SplitIntoChunks(texts, 3, 1000).Select(c => c.Count));
        Assert.Equal(new[] { 2, 2, 2, 1 }, Controller.SplitIntoChunks(texts, 100, 10).Select(c => c.Count));
        Assert.Empty(Controller.SplitIntoChunks(new List<string>(), 3, 10));
    }
}

public class FallbackTests
{
    private sealed class Fake : ITranslator
    {
        private readonly bool _fails;
        public int Calls;

        public Fake(string name, bool fails)
        {
            Name = name;
            _fails = fails;
        }

        public string Name { get; }

        public Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, string sourceTag, CancellationToken ct)
        {
            Calls++;
            if (_fails) throw new RateLimitedException(Name + " is busy");
            return Task.FromResult<IReadOnlyList<string>>(texts.Select(t => Name + ":" + t).ToArray());
        }
    }

    [Fact]
    public async Task Moves_on_when_the_first_translator_fails_and_then_rests_it()
    {
        var first = new Fake("First", fails: true);
        var second = new Fake("Second", fails: false);
        var fallback = new FallbackTranslator(new ITranslator[] { first, second });

        IReadOnlyList<string> result = await fallback.TranslateAsync(new[] { "a" }, "ja", CancellationToken.None);
        Assert.Equal("Second:a", result[0]);
        Assert.Equal("Second", fallback.Name);
        Assert.Equal("First", fallback.CacheName);

        await fallback.TranslateAsync(new[] { "b" }, "ja", CancellationToken.None);
        Assert.Equal(1, first.Calls); // resting, so not tried again straight away
        Assert.Equal(2, second.Calls);
    }

    [Fact]
    public async Task Reports_the_first_failure_when_none_work()
    {
        var fallback = new FallbackTranslator(new ITranslator[] { new Fake("A", true), new Fake("B", true) });
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => fallback.TranslateAsync(new[] { "a" }, "ja", CancellationToken.None));
        Assert.Equal("A is busy", error.Message);
    }

    [Fact]
    public async Task Stops_at_the_free_allowance_when_asked_to()
    {
        // More than DeepL's whole monthly allowance in one go.
        var huge = new[] { new string('x', 600_000) };
        var inner = new Fake("DeepL", fails: false);

        await Assert.ThrowsAsync<RateLimitedException>(
            () => new MeteredTranslator(inner, stopAtAllowance: true).TranslateAsync(huge, "ja", CancellationToken.None));
        Assert.Equal(0, inner.Calls);
    }
}

public class UpdateTests
{
    [Theory]
    [InlineData("v1.2.0", "1.1.0", true)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("v0.9.0", "1.0.0", false)]
    [InlineData("nonsense", "1.0.0", false)]
    [InlineData(null, "1.0.0", false)]
    public void Compares_release_tags(string? tag, string current, bool expected) =>
        Assert.Equal(expected, Updates.IsNewer(tag, current));
}

public class GroupingTests
{
    [Fact]
    public void Lines_of_one_paragraph_become_one_block_and_separate_text_stays_separate()
    {
        var lines = new List<OcrLineInfo>
        {
            new OcrLineInfo("first line", new Rectangle(10, 10, 200, 20)),
            new OcrLineInfo("second line", new Rectangle(10, 34, 180, 20)),
            new OcrLineInfo("far away", new Rectangle(10, 300, 100, 20))
        };

        List<TextBlockInfo> blocks = Grouper.Group(lines, joinWithoutSpaces: false);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("first line second line", blocks[0].Source);
        Assert.Equal(new Rectangle(10, 10, 200, 44), blocks[0].Rect);
        Assert.Equal("far away", blocks[1].Source);
    }

    [Fact]
    public void A_short_last_line_of_small_characters_stays_with_its_paragraph()
    {
        // "ださい。" has no tall characters, so its box is much lower than the lines above.
        var lines = new List<OcrLineInfo>
        {
            new OcrLineInfo("山あいの静かな宿で、源泉かけ流しの湯", new Rectangle(30, 100, 270, 15)),
            new OcrLineInfo("と地元の食材を使った夕食をお楽しみく", new Rectangle(30, 124, 270, 15)),
            new OcrLineInfo("ださい。", new Rectangle(30, 153, 52, 10))
        };
        TextBlockInfo block = Grouper.Group(lines, joinWithoutSpaces: true).Single();
        Assert.EndsWith("お楽しみください。", block.Source);
    }

    [Fact]
    public void A_small_caption_under_a_heading_is_not_swallowed_by_it()
    {
        var lines = new List<OcrLineInfo>
        {
            new OcrLineInfo("温泉と", new Rectangle(38, 545, 92, 30)),
            new OcrLineInfo("季節の料理", new Rectangle(38, 586, 156, 30)),
            new OcrLineInfo("一泊二食付き", new Rectangle(38, 650, 112, 19)),   // smaller text, a little further down
            new OcrLineInfo("温泉と季節の料理", new Rectangle(33, 722, 160, 20)),  // the card's own title
            new OcrLineInfo("山あいの静かな宿で、源泉かけ流しの湯", new Rectangle(33, 762, 270, 17))
        };
        List<TextBlockInfo> blocks = Grouper.Group(lines, joinWithoutSpaces: true);
        Assert.Equal(new[] { "温泉と季節の料理", "一泊二食付き", "温泉と季節の料理", "山あいの静かな宿で、源泉かけ流しの湯" },
            blocks.Select(b => b.Source));
    }

    [Fact]
    public void Japanese_lines_are_joined_without_spaces()
    {
        var lines = new List<OcrLineInfo>
        {
            new OcrLineInfo("期間限定", new Rectangle(10, 10, 100, 20)),
            new OcrLineInfo("キャンペーン", new Rectangle(10, 34, 100, 20))
        };
        Assert.Equal("期間限定キャンペーン", Grouper.Group(lines, joinWithoutSpaces: true).Single().Source);
    }
}

public class AreaScalingTests
{
    [Fact]
    public void The_area_moves_with_its_window_and_is_not_nudged_at_the_same_size()
    {
        Rectangle moved = Controller.ScaleArea(new Point(37, 113), new Size(301, 207), new Size(1280, 720),
            new Rectangle(500, 400, 1280, 720));
        Assert.Equal(new Rectangle(537, 513, 301, 207), moved);
    }

    [Fact]
    public void The_area_scales_when_its_window_is_resized()
    {
        Rectangle moved = Controller.ScaleArea(new Point(100, 50), new Size(400, 200), new Size(1000, 500),
            new Rectangle(0, 0, 2000, 1000));
        Assert.Equal(new Rectangle(200, 100, 800, 400), moved);
    }
}

public class GoogleReplyTests
{
    [Fact]
    public void Joins_the_translated_segments_of_a_reply()
    {
        const string reply = "[[[\"Hello \",\"こんにちは\",null,null,10],[\"world\",\"世界\",null,null,10]],null,\"ja\"]";
        Assert.Equal("Hello world", GoogleFreeTranslator.Parse(reply));
    }

    [Fact]
    public void An_unexpected_reply_gives_nothing_rather_than_an_error()
    {
        Assert.Equal("", GoogleFreeTranslator.Parse("{\"error\":true}"));
    }
}

/// <summary>Downloads a real model (about 100 MB, once per machine) and checks a real translation.</summary>
public class OnDeviceTests
{
    private readonly ITestOutputHelper _output;

    public OnDeviceTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task Translates_japanese_to_english_on_this_machine()
    {
        var translator = new OnDeviceTranslator("en");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        IReadOnlyList<string> first = await translator.TranslateAsync(new[] { "今日は天気がいいですね。" }, "ja", CancellationToken.None);
        _output.WriteLine("ONDEVICE first (with download and load) " + clock.ElapsedMilliseconds + " ms: " + first[0]);

        string[] texts = { "今日は天気がいいですね。", "全品送料無料", "お客様の声から学びました", "期間限定キャンペーン", "私は猫が好きです。" };
        clock.Restart();
        IReadOnlyList<string> results = await translator.TranslateAsync(texts, "ja", CancellationToken.None);
        _output.WriteLine("ONDEVICE batch of " + texts.Length + " in " + clock.ElapsedMilliseconds + " ms");
        for (int i = 0; i < texts.Length; i++) _output.WriteLine("ONDEVICE " + texts[i] + " => " + results[i]);

        MarianModel model = await ModelStore.LoadAsync(ModelStore.RepositoryFor("ja", "en")!);
        _output.WriteLine("ONDEVICE pieces: " + string.Join(" | ", model.Tokenise("今日は天気がいいですね。")));

        Assert.Contains("today", results[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("cat", results[4], StringComparison.OrdinalIgnoreCase);

        // The model can be measured and removed again.
        string repository = ModelStore.RepositoryFor("ja", "en")!;
        Assert.True(ModelStore.SizeOnDisk(repository) > 10_000_000);
        ModelStore.Remove(repository);
        Assert.False(ModelStore.IsDownloaded(repository));
        Assert.Equal(0, ModelStore.SizeOnDisk(repository));
    }
}

public class LanguagePackTests
{
    [Theory]
    [InlineData("ja", "ja-JP")]
    [InlineData("en-US", "en-US")]
    [InlineData("en-GB", "en-GB")]
    [InlineData("zh-Hans-CN", "zh-CN")]
    [InlineData("ko", "ko-KR")]
    public void Finds_the_windows_pack_for_an_installed_language(string installed, string expected) =>
        Assert.Equal(expected, LanguagePacks.CapabilityTagFor(installed));

    [Theory]
    [InlineData("xx")]
    [InlineData("ja'; Remove-Item C:\\ -Recurse; '")]
    public void Refuses_anything_it_cannot_name_safely(string installed) =>
        Assert.Null(LanguagePacks.CapabilityTagFor(installed));
}
