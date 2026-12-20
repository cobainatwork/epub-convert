using System.Globalization;
using System.Xml.Linq;
using static EpubVerticalConverter.Core.Epub.EpubNamespaces;

namespace EpubVerticalConverter.Core.Txt;

/// <summary>
/// 把切好章的 TXT 寫成一本未壓縮 EPUB 的檔案（container、OPF、每章一份 XHTML、NCX、nav、基礎樣式表）。
/// 之後交給現有流程做轉換規則、標點、直排等處理。文字一律以 XML 文字節點寫入，不會產生標籤。
/// </summary>
internal static class TxtEpubWriter
{
    private const string OpfDir = "OEBPS";
    private const string BaseCssFileName = "base.css";
    private const string NavFileName = "nav.xhtml";
    private const string NcxFileName = "toc.ncx";
    private const string TitlePageFileName = "titlepage.xhtml";
    private const string TitlePageId = "titlepage";
    private const string CoverPageFileName = "coverpage.xhtml";
    private const string CoverPageId = "coverpage";
    private const string CoverImageId = "cover-image";
    private const string Language = "zh-TW";
    /// <summary>簡介頁在目錄中的名稱，章節預覽也用這個名稱。</summary>
    internal const string IntroductionTitle = "簡介";

    // 段首縮排兩字；直排樣式只管方向與字型，所以這份在直排與橫排都生效
    private const string BaseCss =
        """
        p { text-indent: 2em; }
        h1, h2, .titlepage p { text-indent: 0; }
        .cover img { max-width: 100%; max-height: 100%; }
        """;

    /// <param name="Number">閱讀順序，從 1 起算；也是檔名、manifest id 與 NCX playOrder 的編號。</param>
    /// <param name="IsVolume">卷扉頁：卷名用 h1，目錄中其後的章掛在它底下。</param>
    private sealed record Section(int Number, string Title, IReadOnlyList<string> Paragraphs, bool IsVolume)
    {
        public string FileName => $"c{Number:D4}.xhtml";
    }

    /// <summary>目錄的一個第一層項目：卷帶著其下的章，其餘（簡介、第一卷之前的章、沒有卷的書）沒有子項目。</summary>
    private sealed record TocEntry(Section Section, List<Section> Children);

    /// <param name="cover">有封面圖時，書的第一頁是封面頁而不是書名頁（規格 §5.1）。</param>
    public static void WriteTo(string workDir, TxtBook book, TxtCover? cover)
    {
        var sections = SectionsOf(book);
        var opfDir = Directory.CreateDirectory(Path.Combine(workDir, OpfDir)).FullName;
        var identifier = $"urn:uuid:{Guid.NewGuid()}";

        WriteContainer(workDir);
        File.WriteAllText(Path.Combine(opfDir, BaseCssFileName), BaseCss);
        if (cover is null)
        {
            TitlePageDocument(book).Save(Path.Combine(opfDir, TitlePageFileName));
        }
        else
        {
            File.Copy(cover.ImagePath, Path.Combine(opfDir, cover.FileName));
            CoverPageDocument(book.Title, cover).Save(Path.Combine(opfDir, CoverPageFileName));
        }
        foreach (var section in sections)
            ChapterDocument(section).Save(Path.Combine(opfDir, section.FileName));
        var toc = TableOfContents(sections);
        NavDocument(book.Title, toc).Save(Path.Combine(opfDir, NavFileName));
        NcxDocument(book.Title, identifier, toc).Save(Path.Combine(opfDir, NcxFileName));
        PackageDocument(book, cover, identifier, sections).Save(Path.Combine(opfDir, "content.opf"));
    }

    /// <summary>簡介頁（有開頭文字時）接著每卷、每章或每段一頁，也是目錄的項目。不丟掉任何文字。</summary>
    private static List<Section> SectionsOf(TxtBook book)
    {
        var parts = new List<(string Title, IReadOnlyList<string> Paragraphs, bool IsVolume)>();
        if (book.Introduction.Count > 0)
            parts.Add((IntroductionTitle, book.Introduction, false));
        parts.AddRange(book.Chapters.Select(c => (c.Title, c.Paragraphs, c.IsVolume)));
        return parts.Select((p, i) => new Section(i + 1, p.Title, p.Paragraphs, p.IsVolume)).ToList();
    }

    private static List<TocEntry> TableOfContents(List<Section> sections) =>
        GroupByVolume(sections, s => s.IsVolume).Select(g => new TocEntry(g.Entry, g.Children)).ToList();

    /// <summary>
    /// 目錄層級（規格 §4.4）：卷之後的章都屬於最近的那一卷，第一卷之前的放第一層。
    /// 章節預覽算每卷章數也用這份分組，兩邊才不會不一致。
    /// </summary>
    internal static List<(T Entry, List<T> Children)> GroupByVolume<T>(IEnumerable<T> items, Func<T, bool> isVolume)
    {
        var entries = new List<(T Entry, List<T> Children)>();
        List<T>? volumeChildren = null;
        foreach (var item in items)
        {
            if (isVolume(item))
                entries.Add((item, volumeChildren = []));
            else if (volumeChildren is not null)
                volumeChildren.Add(item);
            else
                entries.Add((item, []));
        }
        return entries;
    }

    private static void WriteContainer(string workDir)
    {
        var container = new XDocument(
            new XElement(Container + "container", new XAttribute("version", "1.0"),
                new XElement(Container + "rootfiles",
                    new XElement(Container + "rootfile",
                        new XAttribute("full-path", $"{OpfDir}/content.opf"),
                        new XAttribute("media-type", "application/oebps-package+xml")))));
        container.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(workDir, "META-INF")).FullName, "container.xml"));
    }

    private static XDocument XhtmlDocument(XElement head, XElement body) =>
        new(new XDocumentType("html", null, null, null),
            new XElement(Xhtml + "html",
                new XAttribute(XNamespace.Xmlns + "epub", Ops),
                new XAttribute("lang", Language), new XAttribute(XNamespace.Xml + "lang", Language),
                head, body));

    private static XElement HeadWithBaseCss(string title) =>
        new(Xhtml + "head",
            new XElement(Xhtml + "title", title),
            new XElement(Xhtml + "link",
                new XAttribute("rel", "stylesheet"), new XAttribute("type", "text/css"), new XAttribute("href", BaseCssFileName)));

    /// <summary>書名頁：書名與作者（沒有作者就只有書名）。放在書的最前面，不列入目錄。</summary>
    private static XDocument TitlePageDocument(TxtBook book) =>
        XhtmlDocument(
            HeadWithBaseCss(book.Title),
            new XElement(Xhtml + "body", new XAttribute("class", "titlepage"),
                new XElement(Xhtml + "h1", book.Title),
                book.Author.Length > 0 ? new XElement(Xhtml + "p", book.Author) : null));

    /// <summary>封面頁：只有封面圖，不列入目錄。</summary>
    private static XDocument CoverPageDocument(string bookTitle, TxtCover cover) =>
        XhtmlDocument(
            HeadWithBaseCss(bookTitle),
            new XElement(Xhtml + "body", new XAttribute("class", "cover"),
                new XElement(Xhtml + "img", new XAttribute("src", cover.FileName), new XAttribute("alt", "封面"))));

    private static XDocument ChapterDocument(Section section) =>
        XhtmlDocument(
            HeadWithBaseCss(section.Title),
            new XElement(Xhtml + "body",
                new XElement(Xhtml + (section.IsVolume ? "h1" : "h2"), section.Title),
                section.Paragraphs.Select(p => new XElement(Xhtml + "p", p))));

    private static XDocument NavDocument(string bookTitle, List<TocEntry> toc) =>
        XhtmlDocument(
            new XElement(Xhtml + "head", new XElement(Xhtml + "title", bookTitle)),
            new XElement(Xhtml + "body",
                new XElement(Xhtml + "nav", new XAttribute(Ops + "type", "toc"),
                    new XElement(Xhtml + "ol", toc.Select(e => NavItem(e.Section, e.Children))))));

    private static XElement NavItem(Section section, List<Section> children) =>
        new(Xhtml + "li",
            new XElement(Xhtml + "a", new XAttribute("href", section.FileName), section.Title),
            // nav 規定 ol 不可為空，沒有子項目就不寫
            children.Count == 0 ? null : new XElement(Xhtml + "ol", children.Select(c => NavItem(c, []))));

    // 巢狀 navPoint 依文件順序就是閱讀順序，playOrder 沿用 Section.Number 即連號
    private static XDocument NcxDocument(string bookTitle, string identifier, List<TocEntry> toc) =>
        new(new XElement(Ncx + "ncx", new XAttribute("version", "2005-1"),
            new XElement(Ncx + "head",
                new XElement(Ncx + "meta", new XAttribute("name", "dtb:uid"), new XAttribute("content", identifier))),
            new XElement(Ncx + "docTitle", new XElement(Ncx + "text", bookTitle)),
            new XElement(Ncx + "navMap",
                toc.Select(e => NavPoint(e.Section, e.Children)))));

    private static XElement NavPoint(Section section, List<Section> children) =>
        new(Ncx + "navPoint",
            new XAttribute("id", $"n{section.Number}"), new XAttribute("playOrder", section.Number),
            new XElement(Ncx + "navLabel", new XElement(Ncx + "text", section.Title)),
            new XElement(Ncx + "content", new XAttribute("src", section.FileName)),
            children.Select(c => NavPoint(c, [])));

    private static XDocument PackageDocument(TxtBook book, TxtCover? cover, string identifier, List<Section> sections)
    {
        var firstPageId = cover is null ? TitlePageId : CoverPageId;
        return new(new XElement(Opf + "package",
            new XAttribute("version", "3.0"), new XAttribute("unique-identifier", "bookid"),
            new XElement(Opf + "metadata", new XAttribute(XNamespace.Xmlns + "dc", Dc),
                new XElement(Dc + "identifier", new XAttribute("id", "bookid"), identifier),
                new XElement(Dc + "title", book.Title),
                book.Author.Length > 0 ? new XElement(Dc + "creator", book.Author) : null,
                new XElement(Dc + "language", Language),
                new XElement(Opf + "meta", new XAttribute("property", "dcterms:modified"),
                    DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
                // EPUB2 閱讀器與 kindlegen 靠這筆找封面圖
                cover is null ? null : new XElement(Opf + "meta", new XAttribute("name", "cover"), new XAttribute("content", CoverImageId))),
            new XElement(Opf + "manifest",
                ManifestItem("nav", NavFileName, "application/xhtml+xml", properties: "nav"),
                ManifestItem("ncx", NcxFileName, "application/x-dtbncx+xml"),
                ManifestItem("basecss", BaseCssFileName, "text/css"),
                cover is null
                    ? [ManifestItem(TitlePageId, TitlePageFileName, "application/xhtml+xml")]
                    : new[]
                    {
                        ManifestItem(CoverImageId, cover.FileName, cover.MediaType, properties: "cover-image"),
                        ManifestItem(CoverPageId, CoverPageFileName, "application/xhtml+xml"),
                    },
                sections.Select(s => ManifestItem($"c{s.Number}", s.FileName, "application/xhtml+xml"))),
            // nav 不放進 spine：它是目錄，不是內文，否則會被當成內文再處理一次。
            // spine 第一頁是書名頁，有封面圖時改為封面頁，其餘順序不變（規格 §5.1）
            new XElement(Opf + "spine", new XAttribute("toc", "ncx"),
                new XElement(Opf + "itemref", new XAttribute("idref", firstPageId)),
                sections.Select(s => new XElement(Opf + "itemref", new XAttribute("idref", $"c{s.Number}")))),
            // 三處宣告封面且 spine 只有一頁封面頁，Kindle 才不會出現兩張封面或沒有縮圖（規格 §7.2）
            cover is null ? null : new XElement(Opf + "guide",
                new XElement(Opf + "reference",
                    new XAttribute("type", "cover"), new XAttribute("title", "封面"), new XAttribute("href", CoverPageFileName)))));
    }

    private static XElement ManifestItem(string id, string href, string mediaType, string? properties = null) =>
        new(Opf + "item",
            new XAttribute("id", id), new XAttribute("href", href), new XAttribute("media-type", mediaType),
            properties is null ? null : new XAttribute("properties", properties));
}
