using EpubVerticalConverter.Core.Mobi;
using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class BatchConverterTests
{
    private static readonly Progress<string> NoProgress = new(_ => { });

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
}
