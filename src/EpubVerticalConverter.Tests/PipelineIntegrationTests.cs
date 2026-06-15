using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Tests.TestData;
using System.IO.Compression;
using Xunit;

public class PipelineIntegrationTests
{
    private static Toolset Tools()
    {
        var bin = AppContext.BaseDirectory;
        var root = Path.GetFullPath(Path.Combine(bin, "..", "..", "..", "..", ".."));
        return new Toolset(
            OpenCcConfigPath: Path.Combine(bin, "opencc-data", "s2twp_jieba.json"),
            HbSubsetExePath:  Path.Combine(bin, "assets", "hb-subset", "hb-subset.exe"),
            KindleGenExePath: Path.Combine(root, "kindlegen.exe"),
            SerifFontPath:    Path.Combine(bin, "assets", "fonts", "NotoSerifCJKtc-Regular.otf"),
            SansFontPath:     Path.Combine(bin, "assets", "fonts", "NotoSansCJKtc-Regular.otf"));
    }

    [Fact]
    public void Full_pipeline_produces_vertical_epub()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir, "<p>他说“简体软件”2024年。</p>");
        var outEpub = Path.Combine(dir, "out.epub");

        var opts = new ConversionOptions { OutputEpub = true, OutputMobi = false };
        new ConversionPipeline(Tools()).Run(epub, outEpub, opts, new Progress<string>(_ => { }));

        using var zip = ZipFile.OpenRead(outEpub);
        Assert.Equal("mimetype", zip.Entries[0].FullName);
        Assert.Contains(zip.Entries, e => e.FullName.EndsWith("vertical.css"));
        Assert.Contains(zip.Entries, e => e.FullName.EndsWith("embedded.otf"));

        var ch1 = zip.Entries.First(e => e.FullName.EndsWith("ch1.xhtml"));
        using var r = new StreamReader(ch1.Open());
        var html = r.ReadToEnd();
        Assert.Contains("簡體軟體", html);
        Assert.Contains("「", html);
        Assert.Contains("class=\"tcy\">2024", html);
    }

    [Fact]
    public void Converts_ncx_navigation_labels_to_traditional()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir, "<p>简体</p>");   // MinimalEpub 的 toc.ncx 含「简体目录」
        var outEpub = Path.Combine(dir, "out.epub");
        new ConversionPipeline(Tools()).Run(epub, outEpub,
            new ConversionOptions { OutputEpub = true, OutputMobi = false },
            new Progress<string>(_ => { }));

        using var zip = ZipFile.OpenRead(outEpub);
        var ncx = zip.Entries.First(e => e.FullName.EndsWith("toc.ncx"));
        using var r = new StreamReader(ncx.Open());
        var xml = r.ReadToEnd();
        Assert.Contains("簡體目錄", xml);          // 已轉繁體
        Assert.DoesNotContain("简体目录", xml);     // 不再是簡體
    }

    [Fact]
    public void Converts_opf_metadata_to_traditional()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir, "<p>简体</p>");   // metadata 含「简体书名」「简体作者」
        var outEpub = Path.Combine(dir, "out.epub");
        new ConversionPipeline(Tools()).Run(epub, outEpub,
            new ConversionOptions { OutputEpub = true, OutputMobi = false },
            new Progress<string>(_ => { }));

        using var zip = ZipFile.OpenRead(outEpub);
        var opf = zip.Entries.First(e => e.FullName.EndsWith("content.opf"));
        using var r = new StreamReader(opf.Open());
        var xml = r.ReadToEnd();
        Assert.Contains("簡體書名", xml);
        Assert.Contains("簡體作者", xml);
        Assert.DoesNotContain("简体书名", xml);
    }

    [Fact]
    public void Pipeline_with_mobi_only_produces_mobi_and_removes_epub()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir, "<p>简体2024</p>");
        var outEpub = Path.Combine(dir, "out.epub");
        new ConversionPipeline(Tools()).Run(epub, outEpub,
            new ConversionOptions { OutputMobi = true, OutputEpub = false },
            new Progress<string>(_ => { }));
        Assert.True(File.Exists(Path.Combine(dir, "out.mobi")));
        Assert.False(File.Exists(outEpub));   // 中繼 EPUB 已刪除
    }
}
