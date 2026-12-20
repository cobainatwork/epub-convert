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
        // 拿一支收到這些參數會立刻報錯結束的系統程式頂替 kindlegen：有執行、沒產出
        var brokenKindlegen = TestEnv.Tools() with { KindleGenExePath = Path.Combine(Environment.SystemDirectory, "hostname.exe") };

        var result = Assert.Single(new BatchConverter(brokenKindlegen).Run(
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

        // 提示在開跑前講一次、結尾彙總再講一次，不逐本重複
        var logLines = File.ReadAllLines(log);
        var mentions = logLines.Select((line, index) => (line, index)).Where(l => l.line.Contains("找不到 kindlegen.exe")).ToList();
        Assert.Equal(2, mentions.Count);
        Assert.True(mentions[0].index < Array.FindIndex(logLines, l => l.Contains("[1/2]")));
        Assert.Contains("批次完成", mentions[1].line);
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
