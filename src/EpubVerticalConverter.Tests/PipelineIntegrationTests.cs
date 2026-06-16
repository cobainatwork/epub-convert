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
            SerifFontPath:    Path.Combine(bin, "assets", "fonts", "NotoSerifCJKtc-Regular.ttf"),
            SansFontPath:     Path.Combine(bin, "assets", "fonts", "NotoSansCJKtc-Regular.ttf"));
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
        Assert.Contains(zip.Entries, e => e.FullName.EndsWith("embedded.ttf"));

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
    public void Sets_language_zh_tw_and_converts_file_as()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir, "<p>简体</p>");
        var outEpub = Path.Combine(dir, "out.epub");
        new ConversionPipeline(Tools()).Run(epub, outEpub,
            new ConversionOptions { OutputEpub = true, OutputMobi = false },
            new Progress<string>(_ => { }));

        using var zip = ZipFile.OpenRead(outEpub);
        var opf = zip.Entries.First(e => e.FullName.EndsWith("content.opf"));
        using var r = new StreamReader(opf.Open());
        var xml = r.ReadToEnd();
        Assert.Contains("zh-TW", xml);
        Assert.DoesNotContain("zh-Hans", xml);
        Assert.Contains("簡體作者排序", xml);        // file-as 排序鍵已轉繁
        Assert.DoesNotContain("简体作者排序", xml);
    }

    [Fact]
    public void Converts_chinese_in_css_files()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir, "<p>简体</p>");   // MinimalEpub 含 style.css「简体注释」
        var outEpub = Path.Combine(dir, "out.epub");
        new ConversionPipeline(Tools()).Run(epub, outEpub,
            new ConversionOptions { OutputEpub = true, OutputMobi = false },
            new Progress<string>(_ => { }));

        using var zip = ZipFile.OpenRead(outEpub);
        var css = zip.Entries.First(e => e.FullName.EndsWith("style.css"));
        using var r = new StreamReader(css.Open());
        var text = r.ReadToEnd();
        Assert.Contains("簡體註釋", text);
        Assert.DoesNotContain("简体注释", text);
    }

    [Fact]
    public void Horizontal_mode_skips_vertical_layout_but_still_converts_to_traditional()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir, "<p>简体2024</p>");
        var outEpub = Path.Combine(dir, "out.epub");
        new ConversionPipeline(Tools()).Run(epub, outEpub,
            new ConversionOptions { Vertical = false, OutputEpub = true, OutputMobi = false },
            new Progress<string>(_ => { }));

        using var zip = ZipFile.OpenRead(outEpub);
        // 橫排：不注入直排 CSS、不嵌入字型
        Assert.DoesNotContain(zip.Entries, e => e.FullName.EndsWith("vertical.css"));
        Assert.DoesNotContain(zip.Entries, e => e.FullName.EndsWith("embedded.ttf"));

        var opf = zip.Entries.First(e => e.FullName.EndsWith("content.opf"));
        using (var r = new StreamReader(opf.Open()))
        {
            var opfXml = r.ReadToEnd();
            Assert.DoesNotContain("primary-writing-mode", opfXml);   // 不設直排
            Assert.DoesNotContain("page-progression-direction", opfXml);
        }

        var ch1 = zip.Entries.First(e => e.FullName.EndsWith("ch1.xhtml"));
        using (var r2 = new StreamReader(ch1.Open()))
        {
            var html = r2.ReadToEnd();
            Assert.Contains("簡體", html);              // 仍轉繁
            Assert.DoesNotContain("class=\"tcy\"", html); // 橫排不做縱中橫
        }
    }

    [Fact]
    public void Uses_selected_opencc_config()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir, "<p>软件</p>");
        var outEpub = Path.Combine(dir, "out.epub");
        new ConversionPipeline(Tools()).Run(epub, outEpub,
            new ConversionOptions { OutputEpub = true, Vertical = true, OpenCcConfig = "s2tw.json" },
            new Progress<string>(_ => { }));

        using var zip = ZipFile.OpenRead(outEpub);
        var ch1 = zip.Entries.First(e => e.FullName.EndsWith("ch1.xhtml"));
        using var r = new StreamReader(ch1.Open());
        var html = r.ReadToEnd();
        Assert.Contains("軟件", html);       // s2tw：僅字形（软→軟）
        Assert.DoesNotContain("軟體", html); // 非 s2twp 的慣用詞轉換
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
