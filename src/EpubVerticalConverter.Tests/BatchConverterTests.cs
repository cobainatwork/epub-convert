using EpubVerticalConverter.Core.Mobi;
using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class BatchConverterTests : IDisposable
{
    private static readonly Progress<string> NoProgress = new(_ => { });

    // 只有 TXT 來源功能新增的測試改用它；較早的測試照舊
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private static string NewBook(string bodyHtml = "<p>简体</p>") =>
        MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName, bodyHtml);

    [Fact]
    public void Reports_every_file_actually_produced()
    {
        var book = NewBook();

        var result = Assert.Single(new BatchConverter(TestEnv.Tools()).Run(
            [book], new ConversionOptions { OutputEpub = true, OutputMobi = true }, NoProgress));

        Assert.True(result.Success, result.Error);
        Assert.Equal([".epub", ".mobi"], result.Outputs.Select(Path.GetExtension));
        Assert.All(result.Outputs, file => Assert.True(File.Exists(file)));
    }

    [Fact]
    public void Keeps_and_reports_the_epub_when_only_the_mobi_step_fails()
    {
        var result = Assert.Single(new BatchConverter(TestEnv.ToolsWithKindlegenThatProducesNothing()).Run(
            [NewBook()], new ConversionOptions { OutputEpub = true, OutputMobi = true }, NoProgress));

        Assert.False(result.Success);
        var epub = Assert.Single(result.Outputs);
        Assert.EndsWith(".vertical.epub", epub);
        Assert.True(File.Exists(epub));
        Assert.Contains("已產出的檔案仍保留", result.Error);
    }

    [Theory]
    [InlineData(true)]    // 勾了 EPUB 與 MOBI
    [InlineData(false)]   // 只勾 MOBI
    public void Without_kindlegen_still_produces_epub_and_says_mobi_was_skipped(bool outputEpub)
    {
        var books = new[] { NewBook(), NewBook("<p>软件</p>") };
        var log = Path.Combine(Directory.CreateTempSubdirectory().FullName, "batch.log");
        var toolsWithoutKindlegen = TestEnv.Tools() with { KindleGenExePath = Path.Combine(Path.GetTempPath(), "not-installed.exe") };

        var results = new BatchConverter(toolsWithoutKindlegen).Run(
            books, new ConversionOptions { OutputEpub = outputEpub, OutputMobi = true }, NoProgress, log);

        Assert.All(results, result =>
        {
            Assert.True(result.Success, result.Error);
            var epub = Assert.Single(result.Outputs);
            Assert.EndsWith(".vertical.epub", epub);
            Assert.True(File.Exists(epub));
        });

        AssertMobiSkipNoticeGivenOnceUpFrontAndOnceInSummary(log, "找不到 kindlegen.exe");
    }

    [Fact]
    public void Kindlegen_that_is_not_the_known_version_is_not_run_and_epub_is_produced_instead()
    {
        var log = Path.Combine(Directory.CreateTempSubdirectory().FullName, "batch.log");
        var toolsWithUnknownKindlegen = TestEnv.Tools() with { KindleGenExePath = TestEnv.NotKindlegenExePath };

        var results = new BatchConverter(toolsWithUnknownKindlegen).Run(
            [NewBook(), NewBook()], new ConversionOptions { OutputEpub = true, OutputMobi = true }, NoProgress, log);

        Assert.All(results, result =>
        {
            Assert.True(result.Success, result.Error);
            Assert.EndsWith(".vertical.epub", Assert.Single(result.Outputs));
        });
        AssertMobiSkipNoticeGivenOnceUpFrontAndOnceInSummary(log, MobiExporter.KnownKindleGenSha256);
    }

    /// <summary>提示在開跑前講一次（含原因）、結尾彙總再提一次，不逐本重複。</summary>
    private static void AssertMobiSkipNoticeGivenOnceUpFrontAndOnceInSummary(string logPath, string reasonFragment)
    {
        var logLines = File.ReadAllLines(logPath);
        var mobiLines = logLines.Where(line => line.Contains("MOBI")).ToList();

        Assert.Equal(2, mobiLines.Count);
        Assert.True(Array.IndexOf(logLines, mobiLines[0]) < Array.FindIndex(logLines, line => line.Contains("[1/")));
        Assert.Contains(reasonFragment, mobiLines[0]);
        Assert.Contains("改為輸出 EPUB", mobiLines[0]);
        Assert.Contains("批次完成", mobiLines[1]);
        Assert.Contains("未產生 MOBI", mobiLines[1]);
    }

    [Fact]
    public void Converts_all_inputs_and_reports_results()
    {
        var e1 = MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName, "<p>简体</p>");
        var e2 = MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName, "<p>软件</p>");

        var results = new BatchConverter(TestEnv.Tools()).Run(
            new[] { e1, e2 },
            new ConversionOptions { OutputEpub = true, OutputMobi = false, Vertical = true },
            NoProgress);

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.True(r.Success, r.Error));
        Assert.All(results, r => Assert.True(File.Exists(Assert.Single(r.Outputs))));
    }

    [Fact]
    public void Outputs_to_specified_directory_when_provided()
    {
        var inDir  = Directory.CreateTempSubdirectory().FullName;
        var outDir = Directory.CreateTempSubdirectory().FullName;
        var e1 = MinimalEpub.Create(inDir, "<p>简体</p>");

        var results = new BatchConverter(TestEnv.Tools()).Run(
            new[] { e1 },
            new ConversionOptions { OutputEpub = true, Vertical = true },
            NoProgress, logFilePath: null, outputDir: outDir);

        Assert.True(results[0].Success, results[0].Error);
        var output = Assert.Single(results[0].Outputs);
        Assert.Equal(outDir, Path.GetDirectoryName(output));
        Assert.True(File.Exists(output));
    }

    [Fact]
    public void Defaults_output_beside_each_input_when_no_directory()
    {
        var inDir = Directory.CreateTempSubdirectory().FullName;
        var e1 = MinimalEpub.Create(inDir, "<p>简体</p>");

        var results = new BatchConverter(TestEnv.Tools()).Run(
            new[] { e1 },
            new ConversionOptions { OutputEpub = true, Vertical = true },
            NoProgress);

        Assert.True(results[0].Success, results[0].Error);
        Assert.Equal(inDir, Path.GetDirectoryName(Assert.Single(results[0].Outputs)));
    }

    [Fact]
    public void Continues_after_failure_and_writes_log_file()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var ok = MinimalEpub.Create(dir, "<p>简体</p>");
        var bad = Path.Combine(dir, "does-not-exist.epub");
        var log = Path.Combine(dir, "batch.log");

        var results = new BatchConverter(TestEnv.Tools()).Run(
            new[] { ok, bad },
            new ConversionOptions { OutputEpub = true, Vertical = true },
            NoProgress, log);

        Assert.Equal(2, results.Count);
        Assert.True(results[0].Success);
        Assert.False(results[1].Success);
        Assert.Empty(results[1].Outputs);
        Assert.True(File.Exists(log));
        Assert.Contains("批次完成", File.ReadAllText(log));
    }

    /// <summary>來源檔都叫 sample，輸出同一個資料夾：sample.epub、Sample.txt、另一個資料夾的 sample.epub。</summary>
    private string[] ThreeSourcesNamedSample()
    {
        var dir = _temp.New();
        var txt = Path.Combine(dir, "Sample.txt");
        File.WriteAllText(txt, "第1章 起\n內文");
        return [MinimalEpub.Create(dir), txt, MinimalEpub.Create(_temp.New())];
    }

    [Fact]
    public void Later_sources_in_the_same_batch_with_the_same_output_name_are_numbered_and_the_rename_is_logged()
    {
        var outDir = _temp.New();
        var log = Path.Combine(outDir, "batch.log");

        var results = new BatchConverter(TestEnv.Tools()).Run(
            ThreeSourcesNamedSample(), new ConversionOptions { OutputEpub = true, OutputMobi = true }, NoProgress, log, outDir);

        Assert.All(results, r => Assert.True(r.Success, r.Error));
        Assert.Equal(
            [["sample.vertical.epub", "sample.vertical.mobi"],
             ["Sample (2).vertical.epub", "Sample (2).vertical.mobi"],
             ["sample (3).vertical.epub", "sample (3).vertical.mobi"]],
            results.Select(r => r.Outputs.Select(Path.GetFileName).ToArray()));
        Assert.All(results.SelectMany(r => r.Outputs), file => Assert.True(File.Exists(file)));
        Assert.Contains("同一批已有同名的輸出檔，這本改存為「Sample (2).vertical.epub」", File.ReadAllText(log));
    }

    [Theory]
    [InlineData("软件开发记", "s2twp_jieba.json", "軟體開發記.vertical.epub")]
    [InlineData("软件开发记", null, "软件开发记.vertical.epub")]   // 選了不轉換：檔名也不動
    [InlineData("請公子斬妖", "s2twp_jieba.json", "請公子斬妖.vertical.epub")]   // 已是繁體的檔名不被改動
    [InlineData("超神機械師", "s2twp_jieba.json", "超神機械師.vertical.epub")]
    public void A_simplified_source_file_name_is_converted_with_the_selected_rule(string sourceName, string? openCcConfig, string expected)
    {
        var dir = _temp.New();
        var source = Path.Combine(dir, sourceName + ".epub");
        File.Move(MinimalEpub.Create(dir), source);

        var result = Assert.Single(new BatchConverter(TestEnv.Tools()).Run(
            [source], new ConversionOptions { OutputEpub = true, OutputMobi = false, OpenCcConfig = openCcConfig }, NoProgress));

        Assert.True(result.Success, result.Error);
        Assert.Equal(expected, Path.GetFileName(Assert.Single(result.Outputs)));
    }

    [Fact]
    public void A_book_that_failed_without_output_does_not_force_the_next_one_to_be_renamed()
    {
        var dir = _temp.New();
        var broken = Path.Combine(dir, "sample.txt");
        File.WriteAllBytes(broken, [0x00, 0x01, 0x02, 0x03]);   // 判斷不出編碼，轉換失敗

        var results = new BatchConverter(TestEnv.Tools()).Run(
            [broken, MinimalEpub.Create(dir)], new ConversionOptions { OutputEpub = true, OutputMobi = false }, NoProgress);

        Assert.False(results[0].Success);
        Assert.Equal("sample.vertical.epub", Path.GetFileName(Assert.Single(results[1].Outputs)));
    }

    [Fact]
    public void An_output_left_by_an_earlier_batch_is_still_overwritten_not_renamed()
    {
        var outDir = _temp.New();
        var old = Path.Combine(outDir, "sample.vertical.epub");
        File.WriteAllText(old, "上一次的舊檔");

        var result = Assert.Single(new BatchConverter(TestEnv.Tools()).Run(
            [MinimalEpub.Create(_temp.New())],
            new ConversionOptions { OutputEpub = true, OutputMobi = false }, NoProgress, outputDir: outDir));

        Assert.Equal(old, Assert.Single(result.Outputs));
        Assert.NotEqual("上一次的舊檔", File.ReadAllText(old));
        Assert.Single(Directory.GetFiles(outDir));
    }

    /// <summary>同步收集記錄區訊息（Progress&lt;T&gt; 是非同步回呼，測試讀不到）。</summary>
    private sealed class Messages : IProgress<string>
    {
        public List<string> Lines { get; } = [];
        public void Report(string value) => Lines.Add(value);
    }

    [Fact]
    public void A_missing_source_file_is_explained_in_plain_words_and_the_raw_error_goes_only_to_the_log_file()
    {
        var dir = _temp.New();
        var log = Path.Combine(dir, "batch.log");
        var shown = new Messages();

        new BatchConverter(TestEnv.Tools()).Run(
            [Path.Combine(dir, "已刪除.epub")], new ConversionOptions { OutputEpub = true }, shown, log);

        Assert.Contains("  ✗ 失敗：找不到這個檔案，可能已被移動或刪除。", shown.Lines);
        Assert.DoesNotContain(shown.Lines, line => line.Contains("Could not find"));
        Assert.Contains("Could not find", File.ReadAllText(log));
    }

    [Fact]
    public void A_file_that_is_not_really_an_epub_is_explained_in_plain_words()
    {
        var dir = _temp.New();
        var fake = Path.Combine(dir, "其實是圖片.epub");
        File.WriteAllBytes(fake, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var shown = new Messages();

        new BatchConverter(TestEnv.Tools()).Run([fake], new ConversionOptions { OutputEpub = true }, shown);

        Assert.Contains("  ✗ 失敗：檔案內容無法解讀，可能已損壞，或不是 EPUB／TXT。詳細原因寫在日誌檔。", shown.Lines);
    }

    [Fact]
    public void When_only_the_mobi_step_fails_the_shown_line_still_says_which_files_were_kept()
    {
        var shown = new Messages();

        new BatchConverter(TestEnv.ToolsWithKindlegenThatProducesNothing()).Run(
            [NewBook()], new ConversionOptions { OutputEpub = true, OutputMobi = true }, shown);

        var failure = Assert.Single(shown.Lines, line => line.StartsWith("  ✗ 失敗："));
        Assert.Contains("已產出的檔案仍保留：", failure);
        Assert.Contains(".vertical.epub", failure);
        Assert.DoesNotContain('\n', failure);
    }
}
