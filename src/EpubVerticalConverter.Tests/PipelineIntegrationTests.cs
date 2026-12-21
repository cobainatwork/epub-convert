using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Tests.TestData;
using System.IO.Compression;
using Xunit;
using static EpubVerticalConverter.Tests.TestData.MinimalEpub;

public class PipelineIntegrationTests
{
    private static readonly ConversionOptions EpubOnly = new() { OutputEpub = true, OutputMobi = false };

    /// <summary>以 MinimalEpub 為來源跑完整管線，回傳輸出 EPUB 的路徑（MOBI 會產生在同目錄）。</summary>
    private static string Convert(string bodyHtml, ConversionOptions opts)
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var outEpub = Path.Combine(dir, "out.epub");
        new ConversionPipeline(TestEnv.Tools()).Run(
            MinimalEpub.Create(dir, bodyHtml), outEpub, opts, new Progress<string>(_ => { }));
        return outEpub;
    }

    [Fact]
    public void Full_pipeline_produces_vertical_epub()
    {
        using var zip = ZipFile.OpenRead(Convert("<p>他说“简体软件”2024年。</p>", EpubOnly));

        Assert.Equal("mimetype", zip.Entries[0].FullName);
        Assert.Contains(zip.Entries, e => e.FullName.EndsWith("vertical.css"));
        Assert.Contains(zip.Entries, e => e.FullName.EndsWith("embedded.ttf"));

        var html = ReadEntry(zip, "ch1.xhtml");
        Assert.Contains("簡體軟體", html);
        Assert.Contains("「", html);
        Assert.Contains("class=\"tcy\">2024", html);
        Assert.Contains("vertical.css", html);   // 內文實際引用直排樣式（管線單次解析時注入）
    }

    [Theory]
    [InlineData(true, "他說「共１２３４５人，第１名，Ａ級ＮＢＡ球員」。")]
    [InlineData(false, "他說「共12345人，第1名，A級NBA球員」。")]   // 橫排不套用英數字直立，引號照轉
    public void Txt_chapter_gets_corner_quotes_and_upright_alphanumerics_only_in_vertical(bool vertical, string expected)
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var txt = Path.Combine(dir, "小說.txt");
        File.WriteAllText(txt, "第一章 起\n他說\"共12345人，第1名，A級NBA球員\"。\n");
        var outEpub = Path.Combine(dir, "out.epub");
        new ConversionPipeline(TestEnv.Tools()).Run(txt, outEpub, EpubOnly with { Vertical = vertical }, new Progress<string>(_ => { }));

        using var zip = ZipFile.OpenRead(outEpub);
        var chapters = string.Concat(zip.Entries.Where(e => e.FullName.EndsWith(".xhtml")).Select(e => ReadEntry(zip, e.FullName)));
        Assert.Contains($"<p>{expected}</p>", chapters);
        if (!vertical) Assert.DoesNotContain("１", chapters);
    }

    [Fact]
    public void Book_whose_chapter_points_outside_itself_fails_and_leaves_that_file_untouched()
    {
        // 誘餌檔與書的暫存資料夾同在系統暫存區；惡意書的內文位置往上跳兩層指到它
        const string decoyContent = """
            <?xml version="1.0" encoding="utf-8"?>
            <html xmlns="http://www.w3.org/1999/xhtml"><head><title>d</title></head><body><p>简体</p></body></html>
            """;
        var decoy = Path.Combine(Path.GetTempPath(), $"decoy-{Guid.NewGuid():N}.xhtml");
        File.WriteAllText(decoy, decoyContent);
        var writtenAt = File.GetLastWriteTimeUtc(decoy);
        try
        {
            var dir = Directory.CreateTempSubdirectory().FullName;
            var malicious = MinimalEpub.Create(dir, chapterHref: "../../" + Path.GetFileName(decoy));

            var failure = Record.Exception(() => RunEpubOnly(malicious, Path.Combine(dir, "out.epub")));

            Assert.Equal(decoyContent, File.ReadAllText(decoy));
            Assert.Equal(writtenAt, File.GetLastWriteTimeUtc(decoy));
            Assert.IsType<InvalidDataException>(failure);
            Assert.Contains("指向書外", failure.Message);
        }
        finally
        {
            File.Delete(decoy);
        }
    }

    [Fact]
    public void Book_whose_container_points_to_an_opf_outside_itself_fails_and_writes_nothing_there()
    {
        // 書外放一本完整解開的書；惡意書的 rootfile 從暫存資料夾往上一層指到它的 OPF
        var outside = Directory.CreateTempSubdirectory().FullName;
        ZipFile.ExtractToDirectory(MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName), outside);
        var outsideOpf = Path.Combine(outside, "OEBPS", "content.opf");
        var opfContent = File.ReadAllText(outsideOpf);
        var dir = Directory.CreateTempSubdirectory().FullName;
        var malicious = MinimalEpub.Create(dir, rootfile: $"../{Path.GetFileName(outside)}/OEBPS/content.opf");

        var failure = Record.Exception(() => RunEpubOnly(malicious, Path.Combine(dir, "out.epub")));

        Assert.False(File.Exists(Path.Combine(outside, "OEBPS", "vertical.css")));
        Assert.False(File.Exists(Path.Combine(outside, "OEBPS", "embedded.ttf")));
        Assert.Equal(opfContent, File.ReadAllText(outsideOpf));
        Assert.IsType<InvalidDataException>(failure);
        Assert.Contains("指向書外", failure.Message);
    }

    [Fact]
    public void Reconverting_a_converted_book_changes_nothing_further()
    {
        var first = Convert("<p>他说“简体软件”2024年。</p>", EpubOnly);
        var second = ConvertAgain(first, "pass2.epub");
        var third = ConvertAgain(second, "pass3.epub");   // 以前：第三次載入即因 manifest id 重複而失敗

        using var zip1 = ZipFile.OpenRead(first);
        using var zip2 = ZipFile.OpenRead(second);
        using var zip3 = ZipFile.OpenRead(third);
        Assert.Equal(ReadEntry(zip1, "content.opf"), ReadEntry(zip2, "content.opf"));
        Assert.Equal(ReadEntry(zip1, "ch1.xhtml"), ReadEntry(zip2, "ch1.xhtml"));
        Assert.Equal(ReadEntry(zip2, "content.opf"), ReadEntry(zip3, "content.opf"));

        var opf = ReadEntry(zip2, "content.opf");
        Assert.Equal(1, CountOf(opf, "id=\"embeddedfont\""));
        Assert.Equal(1, CountOf(opf, "id=\"verticalcss\""));
        Assert.Equal(1, CountOf(opf, "property=\"primary-writing-mode\""));
        Assert.Equal(1, CountOf(opf, "name=\"primary-writing-mode\""));
    }

    [Fact]
    public void Repairs_book_left_with_duplicate_items_by_earlier_versions()
    {
        // v1.0.0–v1.0.3 對同一本書轉第二次時，會留下兩筆相同的 embeddedfont 項目與多餘的直排宣告
        const string duplicateFont = """<item id="embeddedfont" href="embedded.ttf" media-type="font/ttf"/>""";
        var dir = Directory.CreateTempSubdirectory().FullName;
        var damaged = MinimalEpub.Create(dir, "<p>简体</p>", extraManifestItems: duplicateFont + duplicateFont);
        var repaired = ConvertAgain(damaged, "repaired.epub");

        using var zip = ZipFile.OpenRead(repaired);
        Assert.Equal(1, CountOf(ReadEntry(zip, "content.opf"), "id=\"embeddedfont\""));
    }

    [Theory]
    [InlineData(FontChoice.Serif)]
    [InlineData(FontChoice.Sans)]
    public void Embedded_font_keeps_every_rare_character_beyond_the_basic_plane(FontChoice sourceFont)
    {
        // 𠮷 U+20BB7 與 𠮟 U+20B9F 的 UTF-16 高位代理相同（D842）；以前只有先出現的那個進得了嵌入字型
        using var zip = ZipFile.OpenRead(Convert("<p>𠮷野家與𠮟責</p>", new ConversionOptions { OutputEpub = true, OutputMobi = false, Font = sourceFont }));

        var embeddedCodePoints = FontCmap.CodePoints(ReadEntryBytes(zip, "embedded.ttf"));
        Assert.Contains(0x91CE, embeddedCodePoints);        // 野
        Assert.DoesNotContain(0x2000B, embeddedCodePoints); // 𠀋：來源字型有、書中沒有，子集不該帶
        Assert.Contains(0x20BB7, embeddedCodePoints);       // 𠮷
        Assert.Contains(0x20B9F, embeddedCodePoints);       // 𠮟
    }

    private static string ConvertAgain(string epub, string outputName)
    {
        var outEpub = Path.Combine(Path.GetDirectoryName(epub)!, outputName);
        RunEpubOnly(epub, outEpub);
        return outEpub;
    }

    private static void RunEpubOnly(string sourceEpub, string outEpub) =>
        new ConversionPipeline(TestEnv.Tools()).Run(sourceEpub, outEpub, EpubOnly, new Progress<string>(_ => { }));

    private static int CountOf(string text, string fragment) =>
        (text.Length - text.Replace(fragment, "").Length) / fragment.Length;

    [Fact]
    public void Converts_ncx_navigation_labels_to_traditional()
    {
        // MinimalEpub 的 toc.ncx 含「简体目录」
        using var zip = ZipFile.OpenRead(Convert("<p>简体</p>", EpubOnly));

        var ncx = ReadEntry(zip, "toc.ncx");
        Assert.Contains("簡體目錄", ncx);
        Assert.DoesNotContain("简体目录", ncx);
    }

    [Fact]
    public void Converts_opf_metadata_to_traditional()
    {
        // MinimalEpub 的 metadata 含「简体书名」「简体作者」
        using var zip = ZipFile.OpenRead(Convert("<p>简体</p>", EpubOnly));

        var opf = ReadEntry(zip, "content.opf");
        Assert.Contains("簡體書名", opf);
        Assert.Contains("簡體作者", opf);
        Assert.DoesNotContain("简体书名", opf);
    }

    [Fact]
    public void Sets_language_zh_tw_and_converts_file_as()
    {
        using var zip = ZipFile.OpenRead(Convert("<p>简体</p>", EpubOnly));

        var opf = ReadEntry(zip, "content.opf");
        Assert.Contains("zh-TW", opf);
        Assert.DoesNotContain("zh-Hans", opf);
        Assert.Contains("簡體作者排序", opf);        // file-as 排序鍵已轉繁
        Assert.DoesNotContain("简体作者排序", opf);
    }

    [Fact]
    public void Converts_chinese_in_css_files()
    {
        // MinimalEpub 的 style.css 含「简体注释」
        using var zip = ZipFile.OpenRead(Convert("<p>简体</p>", EpubOnly));

        var css = ReadEntry(zip, "style.css");
        Assert.Contains("簡體註釋", css);
        Assert.DoesNotContain("简体注释", css);
    }

    [Fact]
    public void Horizontal_mode_skips_vertical_layout_but_still_converts_to_traditional()
    {
        using var zip = ZipFile.OpenRead(Convert("<p>简体2024</p>",
            new ConversionOptions { Vertical = false, OutputEpub = true, OutputMobi = false }));

        // 橫排：不注入直排 CSS、不嵌入字型
        Assert.DoesNotContain(zip.Entries, e => e.FullName.EndsWith("vertical.css"));
        Assert.DoesNotContain(zip.Entries, e => e.FullName.EndsWith("embedded.ttf"));

        var opf = ReadEntry(zip, "content.opf");
        Assert.DoesNotContain("primary-writing-mode", opf);   // 不設直排
        Assert.DoesNotContain("page-progression-direction", opf);

        var html = ReadEntry(zip, "ch1.xhtml");
        Assert.Contains("簡體", html);              // 仍轉繁
        Assert.DoesNotContain("class=\"tcy\"", html); // 橫排不做縱中橫
    }

    [Fact]
    public void Uses_selected_opencc_config()
    {
        using var zip = ZipFile.OpenRead(Convert("<p>软件</p>",
            new ConversionOptions { OutputEpub = true, Vertical = true, OpenCcConfig = "s2tw.json" }));

        var html = ReadEntry(zip, "ch1.xhtml");
        Assert.Contains("軟件", html);       // s2tw：僅字形（软→軟）
        Assert.DoesNotContain("軟體", html); // 非 s2twp 的慣用詞轉換
    }

    [Fact]
    public void No_conversion_rule_keeps_every_glyph_but_still_normalizes_punctuation_and_goes_vertical()
    {
        using var zip = ZipFile.OpenRead(Convert("<p>他说“简体软件”2024年。</p>",
            EpubOnly with { OpenCcConfig = ConversionRule.NoConversion.OpenCcConfig }));

        var html = ReadEntry(zip, "ch1.xhtml");
        Assert.Contains("简体软件", html);
        Assert.Contains("「", html);                       // 標點照常正規化
        Assert.Contains("class=\"tcy\">2024", html);       // 縱中橫照常
        Assert.Contains("vertical.css", html);            // 直排照常
        Assert.Contains(zip.Entries, e => e.FullName.EndsWith("embedded.ttf"));

        Assert.Contains("简体目录", ReadEntry(zip, "toc.ncx"));
        var opf = ReadEntry(zip, "content.opf");
        Assert.Contains("简体书名", opf);
        Assert.Contains("简体作者排序", opf);
        Assert.Contains("简体注释", ReadEntry(zip, "style.css"));
    }

    [Fact]
    public void Refuses_to_run_without_any_output_format()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var outEpub = Path.Combine(dir, "out.epub");

        Assert.Throws<ArgumentException>(() => new ConversionPipeline(TestEnv.Tools()).Run(
            MinimalEpub.Create(dir), outEpub,
            new ConversionOptions { OutputEpub = false, OutputMobi = false }, new Progress<string>(_ => { })));
        Assert.False(File.Exists(outEpub));
    }

    [Fact]
    public void Mobi_only_leaves_no_intermediate_epub_when_kindlegen_produces_nothing()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var outEpub = Path.Combine(dir, "out.epub");

        Assert.Throws<InvalidOperationException>(() => new ConversionPipeline(TestEnv.ToolsWithKindlegenThatProducesNothing()).Run(
            MinimalEpub.Create(dir), outEpub,
            new ConversionOptions { OutputEpub = false, OutputMobi = true }, new Progress<string>(_ => { })));

        Assert.False(File.Exists(outEpub));
    }

    [Fact]
    public void Pipeline_with_mobi_only_produces_mobi_and_removes_epub()
    {
        var outEpub = Convert("<p>简体2024</p>", new ConversionOptions { OutputMobi = true, OutputEpub = false });

        Assert.True(File.Exists(Path.ChangeExtension(outEpub, ".mobi")));
        Assert.False(File.Exists(outEpub));   // 中繼 EPUB 已刪除
    }
}
