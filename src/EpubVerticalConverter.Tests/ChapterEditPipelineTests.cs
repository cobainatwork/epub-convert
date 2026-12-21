using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>端到端（章節編修規格 §9.1）：TXT 旁有章節設定檔時，轉出的 EPUB 目錄與內文反映編修，記錄區寫出套用結果。</summary>
public class ChapterEditPipelineTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private static readonly XNamespace Xhtml = "http://www.w3.org/1999/xhtml";
    private static readonly XNamespace Ncx = "http://www.daisy.org/z3986/2005/ncx/";

    private string WriteTxt(string text)
    {
        var path = Path.Combine(_temp.New(), "書.txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private static string Book(params string[] headings) =>
        string.Concat(headings.Select(h => $"\n{h}\n「{h}」的內文。\n"));

    private static int Line(int n) => n * 3 + 2;

    private static (ZipArchive Zip, List<string> Log) Convert(string txt)
    {
        var outEpub = Path.Combine(Path.GetDirectoryName(txt)!, "out.epub");
        var log = new List<string>();
        new ConversionPipeline(TestEnv.Tools()).Run(txt, outEpub, new ConversionOptions(), new SyncProgress(log.Add));
        return (ZipFile.OpenRead(outEpub), log);
    }

    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    private static XDocument Xml(ZipArchive zip, string entryName)
    {
        using var stream = zip.GetEntry(entryName)!.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        return XDocument.Load(reader);
    }

    /// <summary>NCX 目錄寫成「縮排＋標題」，略過書名頁。</summary>
    private static string[] Toc(ZipArchive zip)
    {
        var ncx = Xml(zip, zip.Entries.Single(e => e.FullName.EndsWith(".ncx")).FullName);
        return ncx.Descendants(Ncx + "navPoint")
            .Select(p => new string(' ', 2 * (p.Ancestors(Ncx + "navPoint").Count())) + p.Element(Ncx + "navLabel")!.Value.Trim())
            .Where(t => t != "書名頁").ToArray();
    }

    private static List<XDocument> Documents(ZipArchive zip) =>
        zip.Entries.Where(e => e.Name.StartsWith('c') && e.Name.EndsWith(".xhtml")).OrderBy(e => e.Name).Select(e => Xml(zip, e.FullName)).ToList();

    /// <summary>每頁的「標題:標題元素」，依閱讀順序，略過書名頁。</summary>
    private static string[] Headings(ZipArchive zip) =>
        Documents(zip).Select(d => d.Descendants().Single(e => e.Name.LocalName is ['h', >= '1' and <= '6']))
            .Select(h => $"{h.Value}:{h.Name.LocalName}").ToArray();

    [Fact]
    public void Heading_elements_follow_the_table_of_contents_after_deleting_every_top_level_chapter_of_a_three_level_book()
    {
        var txt = WriteTxt(Book(
            "第一部 天", "第一卷 起", "第一章 a", "第二章 b", "第二卷 承", "第一章 c",
            "第二部 地", "第一卷 轉", "第一章 d", "第二卷 合", "第一章 e"));
        ChapterEditSession.Open(txt).Delete([Line(0), Line(6)]);

        var (zip, _) = Convert(txt);
        using var _z = zip;

        Assert.Equal(
            ["簡介", "第一卷 起", "  第一章 a", "  第二章 b", "第二卷 承", "  第一章 c", "第一卷 轉", "  第一章 d", "第二卷 合", "  第一章 e"],
            Toc(zip));
        // 刪除的第一部標題與內文併入簡介頁（§6.2）
        Assert.Equal(
            ["簡介:h1", "第一卷 起:h1", "第一章 ａ:h2", "第二章 ｂ:h2", "第二卷 承:h1", "第一章 ｃ:h2", "第一卷 轉:h1", "第一章 ｄ:h2", "第二卷 合:h1", "第一章 ｅ:h2"],
            Headings(zip));
    }

    [Fact]
    public void Heading_elements_follow_the_table_of_contents_after_deleting_only_the_first_part_of_a_three_level_book()
    {
        var txt = WriteTxt(Book(
            "第一部 天", "第一卷 起", "第一章 a", "第二章 b", "第二卷 承", "第一章 c",
            "第二部 地", "第一卷 轉", "第一章 d", "第二卷 合", "第一章 e"));
        ChapterEditSession.Open(txt).Delete([Line(0)]);

        var (zip, _) = Convert(txt);
        using var _z = zip;

        Assert.Equal(
            ["簡介:h1", "第一卷 起:h1", "第一章 ａ:h2", "第二章 ｂ:h2", "第二卷 承:h1", "第一章 ｃ:h2",
             "第二部 地:h1", "第一卷 轉:h2", "第一章 ｄ:h3", "第二卷 合:h2", "第一章 ｅ:h3"],
            Headings(zip));
    }

    [Fact]
    public void Heading_elements_follow_the_table_of_contents_after_deleting_the_first_volume_of_a_two_level_book()
    {
        // 第一行是簡介（之後的行號都多 1）；刪除第一卷後，其下兩章與簡介都在目錄最外層
        var txt = WriteTxt("前言。\n" + Book("第一卷 甲", "第一章 a", "第二章 b", "第二卷 乙", "第三章 c"));
        ChapterEditSession.Open(txt).Delete([Line(0) + 1]);

        var (zip, _) = Convert(txt);
        using var _z = zip;

        Assert.Equal(["簡介", "第一章 a", "第二章 b", "第二卷 乙", "  第三章 c"], Toc(zip));
        Assert.Equal(["簡介:h1", "第一章 ａ:h1", "第二章 ｂ:h1", "第二卷 乙:h1", "第三章 ｃ:h2"], Headings(zip));
    }

    [Fact]
    public void A_two_level_book_is_converted_with_its_renamed_and_deleted_chapters()
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 a", "第二章 b", "第二卷 乙", "第三章 c", "第四章 d"));
        ChapterEditSession.Open(txt).Rename(Line(3), "第二卷 新卷名");
        ChapterEditSession.Open(txt).Rename(Line(1), "第一章 简体,说明2024");
        ChapterEditSession.Open(txt).Delete([Line(5)]);

        var (zip, log) = Convert(txt);
        using var _ = zip;

        Assert.Equal(["第一卷 甲", "  第一章 簡體,說明2024", "  第二章 b", "第二卷 新卷名", "  第三章 c"], Toc(zip));
        // 目錄經過轉換規則；內文的標題也換成新標題，照常經過轉換規則、標點正規化與縱中橫
        var renamed = Documents(zip).Single(d => d.Descendants(Xhtml + "h2").Any(h => h.Value == "第一章 簡體，說明2024"));
        Assert.Contains(renamed.Descendants(Xhtml + "h2").Single().Descendants(Xhtml + "span"), s => s.Value == "2024");
        Assert.DoesNotContain(Documents(zip).SelectMany(d => d.Descendants(Xhtml + "p")), p => p.Value == "第一章 ａ");
        // 刪除的章節併入前一章
        var third = Documents(zip).Single(d => d.Descendants(Xhtml + "h2").Any(h => h.Value == "第三章 ｃ"));
        Assert.Equal(["「第三章 ｃ」的內文。", "第四章 ｄ", "「第四章 ｄ」的內文。"], third.Descendants(Xhtml + "p").Select(p => p.Value));
        Assert.Equal(["偵測到 2 卷、3 章（過短 3 章，可用『預覽章節』查看）", "套用章節編修 3 筆"], log.SkipWhile(l => !l.StartsWith("偵測到")).Take(2));
    }

    [Fact]
    public void A_one_level_book_is_converted_with_its_edits_and_unmatched_edits_are_reported()
    {
        var txt = WriteTxt(Book("第一章 a", "第二章 b", "第三章 c"));
        ChapterEditSession.Open(txt).Rename(Line(0), "第一章 新名");
        ChapterEditSession.Open(txt).Delete([Line(2)]);
        ChapterEditSession.Open(txt).Rename(Line(1), "第二章 新名");
        File.WriteAllText(txt, Book("第一章 a", "第二章 b 改過", "第三章 c"), new UTF8Encoding(false));

        var (zip, log) = Convert(txt);
        using var _ = zip;

        Assert.Equal(["第一章 新名", "第二章 b 改過"], Toc(zip));
        Assert.Contains("套用章節編修 2 筆，1 筆對不上 TXT，已略過", log);
    }

    [Fact]
    public void A_three_level_book_is_converted_with_a_deleted_middle_level_chapter()
    {
        var txt = WriteTxt(Book(
            "第一部 天", "第一卷 起", "第一章 a", "第二章 b", "第二卷 承", "第一章 c",
            "第二部 地", "第一卷 轉", "第一章 d", "第二卷 合", "第一章 e"));
        ChapterEditSession.Open(txt).Delete([Line(4)]);
        ChapterEditSession.Open(txt).Rename(Line(6), "第二部 新名");

        var (zip, log) = Convert(txt);
        using var _ = zip;

        Assert.Equal(
            ["第一部 天", "  第一卷 起", "    第一章 a", "    第二章 b", "    第一章 c",
             "第二部 新名", "  第一卷 轉", "    第一章 d", "  第二卷 合", "    第一章 e"],
            Toc(zip));
        Assert.Contains("套用章節編修 2 筆", log);
    }

    [Fact]
    public void A_two_level_adjustment_and_a_rename_are_converted_and_counted_together_in_the_log()
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 a", "第二章 b"));
        ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 2 });
        ChapterEditSession.Open(txt).Rename(Line(2), "第二章 新名");

        var (zip, log) = Convert(txt);
        using var _ = zip;

        Assert.Equal(["第一卷 甲", "  第一章 a", "  第二章 新名"], Toc(zip));
        Assert.Contains(Documents(zip), d => d.Descendants(Xhtml + "h2").Any(h => h.Value == "第二章 新名"));
        Assert.Contains("套用章節編修 2 筆（含層級調整）", log);
    }

    [Fact]
    public void A_three_level_adjustment_alone_is_converted_and_logged_as_one_edit()
    {
        var txt = WriteTxt(Book("第一部 天", "第一卷 甲", "第一章 a", "第二卷 乙", "第一章 b"));
        ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["部"] = 1, ["卷"] = 2, ["章"] = 3 });

        var (zip, log) = Convert(txt);
        using var _ = zip;

        Assert.Equal(["第一部 天", "  第一卷 甲", "    第一章 a", "  第二卷 乙", "    第一章 b"], Toc(zip));
        Assert.Contains("套用章節編修 1 筆（含層級調整）", log);
    }

    [Fact]
    public void A_level_adjustment_whose_units_changed_is_reported_and_automatic_levels_are_used()
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 a", "第二章 b"));
        ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 2 });
        File.WriteAllText(txt, Book("第一章 a", "第二章 b"), new UTF8Encoding(false));

        var (zip, log) = Convert(txt);
        using var _ = zip;

        Assert.Equal(["第一章 a", "第二章 b"], Toc(zip));
        Assert.Contains("層級調整對不上 TXT（單位已變動），已改用自動判斷", log);
        Assert.DoesNotContain(log, l => l.StartsWith("套用章節編修"));
    }

    [Fact]
    public void A_book_whose_chapters_are_all_deleted_is_converted_split_by_length()
    {
        var txt = WriteTxt("簡介。\n" + Book("第一章 a", "第二章 b"));
        ChapterEditSession.Open(txt).Delete([Line(0) + 1, Line(1) + 1]);

        var (zip, log) = Convert(txt);
        using var _ = zip;

        Assert.Equal(["第 1 段"], Toc(zip));
        Assert.Contains("章節編修後沒有章節，改為每 10,000 字分一段", log);
        Assert.Contains("套用章節編修 2 筆", log);
    }

    [Fact]
    public void A_book_without_headings_reports_edits_that_no_longer_match()
    {
        var txt = WriteTxt(Book("第一章 a", "第二章 b"));
        ChapterEditSession.Open(txt).Delete([Line(1)]);
        File.WriteAllText(txt, "沒有標題的文字。\n", new UTF8Encoding(false));

        var (zip, log) = Convert(txt);
        using var _ = zip;

        Assert.Equal(["第 1 段"], Toc(zip));
        Assert.Contains("沒有找到章節標題，改為每 10,000 字分一段", log);
        Assert.Contains("套用章節編修 0 筆，1 筆對不上 TXT，已略過", log);
    }

    [Fact]
    public void An_unreadable_settings_file_does_not_fail_the_conversion()
    {
        var txt = WriteTxt(Book("第一章 a", "第二章 b"));
        File.WriteAllText(ChapterSettings.PathOf(txt), "{ 壞掉");

        var (zip, log) = Convert(txt);
        using var _ = zip;

        Assert.Equal(["第一章 a", "第二章 b"], Toc(zip));
        Assert.Contains("章節設定檔無法讀取，已略過", log);
    }

    [Fact]
    public void Without_a_settings_file_the_log_has_no_edit_line()
    {
        var (zip, log) = Convert(WriteTxt(Book("第一章 a", "第二章 b")));
        using var _ = zip;

        Assert.DoesNotContain(log, l => l.Contains("章節編修") || l.Contains("章節設定檔"));
    }
}
