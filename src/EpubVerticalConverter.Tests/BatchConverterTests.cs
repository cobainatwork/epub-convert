using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class BatchConverterTests
{
    private static Toolset Tools()
    {
        var bin = AppContext.BaseDirectory;
        var root = Path.GetFullPath(Path.Combine(bin, "..", "..", "..", "..", ".."));
        return new Toolset(
            OpenCcConfigPath: Path.Combine(bin, "opencc-data", "s2twp_jieba.json"),
            HbSubsetExePath:  Path.Combine(bin, "assets", "hb-subset", "hb-subset.exe"),
            KindleGenExePath: Path.Combine(root, "kindlegen.exe"),
            SerifFontPath:    Path.Combine(bin, "assets", "fonts", "NotoSerifCJKtc-Regular.ttf"),
            SansFontPath:     Path.Combine(bin, "assets", "fonts", "NotoSansCJKtc-Regular.ttf"));
    }

    [Fact]
    public void Converts_all_inputs_and_reports_results()
    {
        var e1 = MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName, "<p>简体</p>");
        var e2 = MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName, "<p>软件</p>");

        var results = new BatchConverter(Tools()).Run(
            new[] { e1, e2 },
            new ConversionOptions { OutputEpub = true, OutputMobi = false, Vertical = true },
            new Progress<string>(_ => { }));

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.True(r.Success, r.Error));
        Assert.All(results, r => Assert.True(File.Exists(r.OutputEpub!)));
    }

    [Fact]
    public void Outputs_to_specified_directory_when_provided()
    {
        var inDir  = Directory.CreateTempSubdirectory().FullName;
        var outDir = Directory.CreateTempSubdirectory().FullName;
        var e1 = MinimalEpub.Create(inDir, "<p>简体</p>");

        var results = new BatchConverter(Tools()).Run(
            new[] { e1 },
            new ConversionOptions { OutputEpub = true, Vertical = true },
            new Progress<string>(_ => { }), logFilePath: null, outputDir: outDir);

        Assert.True(results[0].Success, results[0].Error);
        Assert.Equal(outDir, Path.GetDirectoryName(results[0].OutputEpub!));
        Assert.True(File.Exists(results[0].OutputEpub!));
    }

    [Fact]
    public void Defaults_output_beside_each_input_when_no_directory()
    {
        var inDir = Directory.CreateTempSubdirectory().FullName;
        var e1 = MinimalEpub.Create(inDir, "<p>简体</p>");

        var results = new BatchConverter(Tools()).Run(
            new[] { e1 },
            new ConversionOptions { OutputEpub = true, Vertical = true },
            new Progress<string>(_ => { }));

        Assert.True(results[0].Success, results[0].Error);
        Assert.Equal(inDir, Path.GetDirectoryName(results[0].OutputEpub!));
    }

    [Fact]
    public void Continues_after_failure_and_writes_log_file()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var ok = MinimalEpub.Create(dir, "<p>简体</p>");
        var bad = Path.Combine(dir, "does-not-exist.epub");
        var log = Path.Combine(dir, "batch.log");

        var results = new BatchConverter(Tools()).Run(
            new[] { ok, bad },
            new ConversionOptions { OutputEpub = true, Vertical = true },
            new Progress<string>(_ => { }), log);

        Assert.Equal(2, results.Count);
        Assert.True(results[0].Success);
        Assert.False(results[1].Success);
        Assert.True(File.Exists(log));
        Assert.Contains("批次完成", File.ReadAllText(log));
    }
}
