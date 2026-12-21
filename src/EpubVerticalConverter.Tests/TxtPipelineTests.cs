using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>TXT 來源檔走完整管線。輸出一律照 EPUB 閱讀器的方式以 XML 解析後檢查。</summary>
public class TxtPipelineTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private const string Book =
        "這本書的開頭。\n第1章 起\n　　他說<b>&amp;</b>。\n\n第二章 承\n2024年。\n";

    private static readonly XNamespace Xhtml = "http://www.w3.org/1999/xhtml";
    private static readonly XNamespace Ncx = "http://www.daisy.org/z3986/2005/ncx/";
    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";

    private static string WriteTxt(string dir, string text = Book, string name = "小說.TXT")
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private (ZipArchive zip, List<string> log) Convert(ConversionOptions opts, string text = Book, string name = "小說.TXT")
    {
        var dir = _temp.New();
        var outEpub = Path.Combine(dir, "out.epub");
        var log = new List<string>();
        new ConversionPipeline(TestEnv.Tools()).Run(WriteTxt(dir, text, name), outEpub, opts, new SyncProgress(log.Add));
        return (ZipFile.OpenRead(outEpub), log);
    }

    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    private static XDocument Xml(ZipArchive zip, string entryName)
    {
        using var stream = zip.GetEntry(entryName)!.Open();
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using var reader = XmlReader.Create(stream, settings);
        return XDocument.Load(reader);
    }

    private static List<XDocument> ChaptersInSpineOrder(ZipArchive zip, string opfEntry)
    {
        var opf = Xml(zip, opfEntry);
        var hrefById = opf.Descendants(Opf + "item").ToDictionary(i => (string)i.Attribute("id")!, i => (string)i.Attribute("href")!);
        var opfDir = Path.GetDirectoryName(opfEntry)!.Replace('\\', '/');
        return opf.Descendants(Opf + "itemref")
            .Select(r => Xml(zip, $"{opfDir}/{hrefById[(string)r.Attribute("idref")!]}"))
            .ToList();
    }

    [Fact]
    public void Txt_becomes_a_vertical_epub_with_one_document_per_chapter_and_matching_tables_of_contents()
    {
        var (zip, log) = Convert(new ConversionOptions { OutputEpub = true, OutputMobi = false });
        using var _ = zip;

        foreach (var entry in zip.Entries.Where(e => e.FullName is var n && (n.EndsWith(".xhtml") || n.EndsWith(".opf") || n.EndsWith(".ncx") || n.EndsWith(".xml"))))
            Xml(zip, entry.FullName);   // 每份都要是合法 XML

        var opfEntry = zip.Entries.Single(e => e.FullName.EndsWith(".opf")).FullName;
        var documents = ChaptersInSpineOrder(zip, opfEntry);
        Assert.Equal(4, documents.Count);   // 書名頁、開頭文字一頁、兩章各一頁
        // 直排的內文標題做英數字直立；目錄（NCX）照原文
        Assert.Equal(["第１章 起", "第二章 承"], documents.Skip(2).Select(d => d.Descendants(Xhtml + "h1").Single().Value));

        var first = documents[2];
        Assert.Equal(["他說<b>&amp;</b>。"], first.Descendants(Xhtml + "p").Select(p => p.Value));
        Assert.DoesNotContain(first.Descendants(), e => e.Name.LocalName == "b");
        Assert.Contains(documents[3].Descendants(Xhtml + "span"), s => (string?)s.Attribute("class") == "tcy" && s.Value == "2024");

        // 基礎樣式表先於直排樣式載入
        var links = first.Descendants(Xhtml + "link").Select(l => (string)l.Attribute("href")!).ToList();
        Assert.Equal(2, links.Count);
        Assert.EndsWith("vertical.css", links[1]);
        var baseCss = new StreamReader(zip.Entries.Single(e => e.FullName.EndsWith("/" + links[0])).Open()).ReadToEnd();
        Assert.Contains("text-indent: 2em", baseCss);

        // NCX 與 nav 內容一致，每個節點都指向書裡的檔案
        var ncx = Xml(zip, zip.Entries.Single(e => e.FullName.EndsWith(".ncx")).FullName);
        var ncxPoints = ncx.Descendants(Ncx + "navPoint")
            .Select(p => (p.Descendants(Ncx + "text").First().Value, (string)p.Element(Ncx + "content")!.Attribute("src")!)).ToList();
        var opf = Xml(zip, opfEntry);
        var navHref = (string)opf.Descendants(Opf + "item").Single(i => (string?)i.Attribute("properties") == "nav").Attribute("href")!;
        var opfDir = Path.GetDirectoryName(opfEntry)!.Replace('\\', '/');
        var navPoints = Xml(zip, $"{opfDir}/{navHref}").Descendants(Xhtml + "a")
            .Select(a => (a.Value, (string)a.Attribute("href")!)).ToList();
        Assert.Equal(["第1章 起", "第二章 承"], ncxPoints.Skip(1).Select(p => p.Item1));
        Assert.Equal(ncxPoints, navPoints);
        Assert.All(ncxPoints, p => Assert.NotNull(zip.GetEntry($"{opfDir}/{p.Item2}")));

        // 預設門檻 500：兩章都過短
        Assert.Contains("偵測到 2 章（過短 2 章，可用『預覽章節』查看）", log);
    }

    [Fact]
    public void Book_opens_with_a_title_page_then_the_introduction_and_title_and_author_are_converted()
    {
        var (zip, _) = Convert(new ConversionOptions { OutputEpub = true, OutputMobi = false },
            "《超神机械师》\n作者：齐佩甲\n本书由某网站整理\n第一章 起\n内文",
            "《超神机械师》（校对版全本）作者：齐佩甲.txt");
        using var _z = zip;

        var opfEntry = zip.Entries.Single(e => e.FullName.EndsWith(".opf")).FullName;
        var opf = Xml(zip, opfEntry);
        XNamespace dc = "http://purl.org/dc/elements/1.1/";
        Assert.Equal("超神機械師", opf.Descendants(dc + "title").Single().Value);
        Assert.Equal("齊佩甲", opf.Descendants(dc + "creator").Single().Value);

        var documents = ChaptersInSpineOrder(zip, opfEntry);
        var titlePage = documents[0].Descendants(Xhtml + "body").Single();
        Assert.Equal(["超神機械師", "齊佩甲"], titlePage.Descendants().Where(e => !e.HasElements).Select(e => e.Value));
        Assert.Equal("titlepage", (string?)titlePage.Attribute("class"));   // 基礎樣式表靠它讓書名頁不縮排
        Assert.Equal(["本書由某網站整理"], documents[1].Descendants(Xhtml + "p").Select(p => p.Value));
        Assert.Equal(["簡介", "第一章 起"], documents.Skip(1).Select(d => d.Descendants(Xhtml + "h1").Single().Value));

        // 書名頁不在目錄裡，目錄第一項是簡介
        var ncx = Xml(zip, zip.Entries.Single(e => e.FullName.EndsWith(".ncx")).FullName);
        Assert.Equal(["簡介", "第一章 起"], ncx.Descendants(Ncx + "navLabel").Select(l => l.Element(Ncx + "text")!.Value));
    }

    [Fact]
    public void Without_an_author_the_book_has_no_creator_and_the_title_page_shows_only_the_title()
    {
        var (zip, _) = Convert(new ConversionOptions { OutputEpub = true, OutputMobi = false }, "第一章 起\n內文", "書.txt");
        using var _z = zip;

        var opfEntry = zip.Entries.Single(e => e.FullName.EndsWith(".opf")).FullName;
        Assert.DoesNotContain(Xml(zip, opfEntry).Descendants(), e => e.Name.LocalName == "creator");
        var documents = ChaptersInSpineOrder(zip, opfEntry);
        Assert.Equal(2, documents.Count);   // 書名頁、第一章；沒有開頭文字就沒有簡介頁
        var titlePage = documents[0].Descendants(Xhtml + "body").Single();
        Assert.Equal("書", titlePage.Element(Xhtml + "h1")!.Value);
        Assert.Empty(titlePage.Descendants(Xhtml + "p"));
    }

    [Fact]
    public void Txt_and_epub_convert_side_by_side_in_one_batch_and_a_failing_txt_does_not_stop_the_others()
    {
        var dir = _temp.New();
        var txt = WriteTxt(dir);
        var epub = MinimalEpub.Create(dir);
        var broken = Path.Combine(dir, "壞檔.txt");
        File.WriteAllBytes(broken, [0x00, 0x01, 0x02, 0x03, 0xFF, 0xFE, 0x00]);   // 二進位資料，判斷不出編碼
        var log = Path.Combine(dir, "batch.log");

        var results = new BatchConverter(TestEnv.Tools()).Run(
            [txt, broken, epub], new ConversionOptions { OutputEpub = true, OutputMobi = true }, new SyncProgress(_ => { }), log);

        Assert.True(results[0].Success, results[0].Error);
        Assert.Equal(["小說.vertical.epub", "小說.vertical.mobi"], results[0].Outputs.Select(Path.GetFileName));
        Assert.All(results[0].Outputs, file => Assert.True(File.Exists(file)));
        Assert.False(results[1].Success);
        Assert.True(results[2].Success, results[2].Error);

        var logText = File.ReadAllText(log);
        Assert.Contains("偵測到 2 章", logText);
        Assert.Contains("✗ 失敗：無法判斷文字編碼", logText);
    }

    [Fact]
    public void Volumes_get_a_title_page_each_and_hold_their_chapters_in_a_two_level_table_of_contents()
    {
        var (zip, log) = Convert(new ConversionOptions { OutputEpub = true, OutputMobi = false },
            "楔子\n開場。\n\n第一卷 出發\n\n第一章 起\n內文一。\n\n第二章 承\n內文二。\n\n第二卷 歸來\n\n第一章 轉\n內文三。\n", "書.txt");
        using var _z = zip;

        var opfEntry = zip.Entries.Single(e => e.FullName.EndsWith(".opf")).FullName;
        var opfDir = Path.GetDirectoryName(opfEntry)!.Replace('\\', '/');
        var documents = ChaptersInSpineOrder(zip, opfEntry);
        // 書名頁之後依原順序：楔子、卷扉頁、兩章、卷扉頁、一章
        var volumePage = documents[2].Descendants(Xhtml + "body").Single();
        Assert.Equal("第一卷 出發", volumePage.Element(Xhtml + "h1")!.Value);
        Assert.Empty(volumePage.Descendants(Xhtml + "h2"));
        Assert.Empty(volumePage.Descendants(Xhtml + "p"));
        Assert.Equal("第二卷 歸來", documents[5].Descendants(Xhtml + "h1").Single().Value);
        // 標題元素依目錄層級（章節編修規格 §7）：第一卷之前的楔子在第 1 層，是 h1
        Assert.Equal("楔子", documents[1].Descendants(Xhtml + "h1").Single().Value);
        Assert.Equal(["第一章 起", "第二章 承", "第一章 轉"],
            documents.Where(d => d.Descendants(Xhtml + "h2").Any()).Select(d => d.Descendants(Xhtml + "h2").Single().Value));

        // NCX 兩層：卷在第一層、其章在卷之下；第一卷之前的具名式標題在第一層
        var ncx = Xml(zip, zip.Entries.Single(e => e.FullName.EndsWith(".ncx")).FullName);
        string Label(XElement point) => point.Element(Ncx + "navLabel")!.Element(Ncx + "text")!.Value;
        var top = ncx.Descendants(Ncx + "navMap").Single().Elements(Ncx + "navPoint").ToList();
        Assert.Equal(["楔子", "第一卷 出發", "第二卷 歸來"], top.Select(Label));
        Assert.Equal(["第一章 起", "第二章 承"], top[1].Elements(Ncx + "navPoint").Select(Label));
        Assert.Equal(["第一章 轉"], top[2].Elements(Ncx + "navPoint").Select(Label));
        Assert.Empty(top[0].Elements(Ncx + "navPoint"));

        // 每個節點都指向自己的頁面，卷節點指向卷扉頁；playOrder 依閱讀順序連號
        var points = ncx.Descendants(Ncx + "navPoint").ToList();
        Assert.Equal(Enumerable.Range(1, 6), points.Select(p => (int)p.Attribute("playOrder")!));
        var sources = points.Select(p => (string)p.Element(Ncx + "content")!.Attribute("src")!).ToList();
        Assert.Equal(sources.Count, sources.Distinct().Count());
        Assert.All(sources, s => Assert.NotNull(zip.GetEntry($"{opfDir}/{s}")));
        Assert.Equal("第一卷 出發", Xml(zip, $"{opfDir}/{sources[1]}").Descendants(Xhtml + "h1").Single().Value);

        // nav 與 NCX 同樣兩層、同樣指向
        var navHref = (string)Xml(zip, opfEntry).Descendants(Opf + "item").Single(i => (string?)i.Attribute("properties") == "nav").Attribute("href")!;
        var navList = Xml(zip, $"{opfDir}/{navHref}").Descendants(Xhtml + "nav").Single().Element(Xhtml + "ol")!;
        // 兩邊都攤成「縮排＋標題＞檔名」的行，比較整棵樹
        IEnumerable<string> NavTree(XElement ol) =>
            ol.Elements(Xhtml + "li").SelectMany(li => new[] { $"{li.Element(Xhtml + "a")!.Value}>{(string)li.Element(Xhtml + "a")!.Attribute("href")!}" }
                .Concat(li.Element(Xhtml + "ol") is { } sub ? NavTree(sub).Select(s => "  " + s) : []));
        IEnumerable<string> NcxTree(XElement parent) =>
            parent.Elements(Ncx + "navPoint").SelectMany(p => new[] { $"{Label(p)}>{(string)p.Element(Ncx + "content")!.Attribute("src")!}" }
                .Concat(NcxTree(p).Select(s => "  " + s)));
        Assert.Equal(NcxTree(ncx.Descendants(Ncx + "navMap").Single()), NavTree(navList));

        Assert.Contains(log, line => line.StartsWith("偵測到 2 卷、4 章"));
    }

    [Fact]
    public void A_three_level_book_nests_its_table_of_contents_three_deep_and_every_upper_chapter_has_its_own_page()
    {
        // 第二卷沒有章（空的上層章節仍有扉頁）；楔子在任何上層章節之前，放目錄最外層
        var (zip, log) = Convert(new ConversionOptions
            { OutputEpub = true, OutputMobi = false, OpenCcConfig = null, FullWidthPunctuation = false, NormalizeQuotes = false },
            "楔子\n開場。\n\n第一部 天\n\n第一卷 起\n\n第一章 a\n內文。\n\n第二章 b\n內文。\n\n第二卷 空\n\n第三卷 承\n\n第三章 c\n內文。\n\n" +
            "第二部 地\n\n第四卷 轉\n\n第四章 d\n內文。\n\n第五章 e\n內文。\n\n第五卷 合\n\n第六章 f\n內文。\n", "書.txt");
        using var _z = zip;

        var opfEntry = zip.Entries.Single(e => e.FullName.EndsWith(".opf")).FullName;
        var opfDir = Path.GetDirectoryName(opfEntry)!.Replace('\\', '/');
        var ncx = Xml(zip, zip.Entries.Single(e => e.FullName.EndsWith(".ncx")).FullName);
        string Label(XElement point) => point.Element(Ncx + "navLabel")!.Element(Ncx + "text")!.Value;
        IEnumerable<string> NcxTree(XElement parent) =>
            parent.Elements(Ncx + "navPoint").SelectMany(p => new[] { Label(p) }.Concat(NcxTree(p).Select(s => "  " + s)));
        Assert.Equal(
            ["楔子", "第一部 天", "  第一卷 起", "    第一章 a", "    第二章 b", "  第二卷 空", "  第三卷 承", "    第三章 c",
             "第二部 地", "  第四卷 轉", "    第四章 d", "    第五章 e", "  第五卷 合", "    第六章 f"],
            NcxTree(ncx.Descendants(Ncx + "navMap").Single()));

        // 每個節點指向自己的頁面；頁面的標題元素依目錄層級：部 h1、卷 h2、章 h3，第一部之前的楔子在第 1 層是 h1
        var points = ncx.Descendants(Ncx + "navPoint").ToList();
        Assert.Equal(Enumerable.Range(1, 14), points.Select(p => (int)p.Attribute("playOrder")!));
        var headings = points.Select(p =>
        {
            var page = Xml(zip, $"{opfDir}/{(string)p.Element(Ncx + "content")!.Attribute("src")!}");
            var heading = page.Descendants().Single(e => e.Name.LocalName is ['h', >= '1' and <= '6']);
            return $"{heading.Value}:{heading.Name.LocalName}";
        });
        Assert.Equal(
            ["楔子:h1", "第一部 天:h1", "第一卷 起:h2", "第一章 ａ:h3", "第二章 ｂ:h3", "第二卷 空:h2", "第三卷 承:h2", "第三章 ｃ:h3",
             "第二部 地:h1", "第四卷 轉:h2", "第四章 ｄ:h3", "第五章 ｅ:h3", "第五卷 合:h2", "第六章 ｆ:h3"],
            headings);

        // nav 與 NCX 同樣巢狀
        var navHref = (string)Xml(zip, opfEntry).Descendants(Opf + "item").Single(i => (string?)i.Attribute("properties") == "nav").Attribute("href")!;
        IEnumerable<string> NavTree(XElement ol) =>
            ol.Elements(Xhtml + "li").SelectMany(li => new[] { li.Element(Xhtml + "a")!.Value }
                .Concat(li.Element(Xhtml + "ol") is { } sub ? NavTree(sub).Select(s => "  " + s) : []));
        Assert.Equal(NcxTree(ncx.Descendants(Ncx + "navMap").Single()),
            NavTree(Xml(zip, $"{opfDir}/{navHref}").Descendants(Xhtml + "nav").Single().Element(Xhtml + "ol")!));

        Assert.Contains(log, line => line.StartsWith("偵測到 2 部、5 卷、7 章"));
        var css = new StreamReader(zip.Entries.Single(e => e.FullName.EndsWith("base.css")).Open()).ReadToEnd();
        Assert.Contains("h1, h2, h3, h4, h5, h6", css);
    }

    [Fact]
    public void A_book_without_headings_gets_a_flat_table_of_contents_of_segments_with_h1_titles()
    {
        var paragraph = new string('字', 6_000);
        var (zip, log) = Convert(new ConversionOptions { OutputEpub = true, OutputMobi = false },
            $"{paragraph}\n{paragraph}\n{paragraph}\n", "書.txt");
        using var _z = zip;

        var ncx = Xml(zip, zip.Entries.Single(e => e.FullName.EndsWith(".ncx")).FullName);
        var top = ncx.Descendants(Ncx + "navMap").Single().Elements(Ncx + "navPoint").ToList();
        Assert.Equal(2, top.Count);
        Assert.Empty(top.SelectMany(p => p.Elements(Ncx + "navPoint")));
        var opfEntry = zip.Entries.Single(e => e.FullName.EndsWith(".opf")).FullName;
        Assert.Equal(["第 １ 段", "第 ２ 段"], ChaptersInSpineOrder(zip, opfEntry).Skip(1).Select(d => d.Descendants(Xhtml + "h1").Single().Value));
        Assert.Contains("沒有找到章節標題，改為每 10,000 字分一段", log);
    }

    [Fact]
    public void Chapter_preview_lists_the_same_sections_as_the_converted_book()
    {
        const string text = "這本書的開頭。\n\n第一卷 起源\n\n第一章 开始\n內文\n\n第二捲書記載了遠古的歷史\n\n第二章 承接\n內文\n\n第二卷 發展\n\n第三章 繼續\n內文\n\n第四章 終\n內文\n";
        var dir = _temp.New();
        var preview = TxtPreview.Load(WriteTxt(dir, text, "書.txt"), 0);
        // 不轉換字形、不改標點，目錄標籤才會與 TXT 原文相同
        var (zip, _) = Convert(new ConversionOptions
            { OutputEpub = true, OutputMobi = false, OpenCcConfig = null, FullWidthPunctuation = false, NormalizeQuotes = false }, text, "書.txt");
        using var _z = zip;

        var ncx = Xml(zip, zip.Entries.Single(e => e.FullName.EndsWith(".ncx")).FullName);
        IEnumerable<string> NcxTree(XElement parent) =>
            parent.Elements(Ncx + "navPoint").SelectMany(p => new[] { p.Element(Ncx + "navLabel")!.Element(Ncx + "text")!.Value }
                .Concat(NcxTree(p).Select(s => "  " + s)));
        // 預覽列依層級縮排，攤成同樣的樹
        var previewTree = preview.Rows.Select(r => new string(' ', 2 * (r.Level - 1)) + r.Title).ToList();

        Assert.Equal(NcxTree(ncx.Descendants(Ncx + "navMap").Single()), previewTree);
        Assert.Equal(["簡介", "第一卷 起源", "  第一章 开始", "  第二章 承接", "第二卷 發展", "  第三章 繼續", "  第四章 終"], previewTree);
    }

    [Fact]
    public void Horizontal_txt_output_is_named_after_the_source_file_and_still_indents_paragraphs()
    {
        var dir = _temp.New();

        var result = Assert.Single(new BatchConverter(TestEnv.Tools()).Run(
            [WriteTxt(dir)], new ConversionOptions { OutputEpub = true, OutputMobi = false, Vertical = false }, new SyncProgress(_ => { })));

        Assert.Equal(Path.Combine(dir, "小說.horizontal.epub"), Assert.Single(result.Outputs));
        using var zip = ZipFile.OpenRead(result.Outputs[0]);
        Assert.DoesNotContain(zip.Entries, e => e.FullName.EndsWith("vertical.css"));
        Assert.Contains("text-indent: 2em", new StreamReader(zip.Entries.Single(e => e.FullName.EndsWith("base.css")).Open()).ReadToEnd());
    }

    [Theory]
    [InlineData(true, "共１２３４５人，第１名，Ａ級ＮＢＡ球員。")]
    [InlineData(false, "共12345人，第1名，A級NBA球員。")]   // 橫排不套用英數字直立
    public void Upright_alphanumerics_appear_in_chapters_only_in_vertical_layout(bool vertical, string expected)
    {
        var (zip, _) = Convert(new ConversionOptions { OutputEpub = true, OutputMobi = false, Vertical = vertical },
            "第一章 起\n共12345人，第1名，A級NBA球員。\n");
        using var _ = zip;

        var opfEntry = zip.Entries.Single(e => e.FullName.EndsWith(".opf")).FullName;
        var chapter = ChaptersInSpineOrder(zip, opfEntry).Last();
        Assert.Equal([expected], chapter.Descendants(Xhtml + "p").Select(p => p.Value));
    }
}
