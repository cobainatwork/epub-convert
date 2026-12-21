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

    // 段首縮排兩字；直排樣式只管方向與字型，所以這份在直排與橫排都生效
    private const string BaseCss =
        """
        p { text-indent: 2em; }
        h1, h2, h3, h4, h5, h6, .titlepage p { text-indent: 0; }
        .cover img { max-width: 100%; max-height: 100%; }
        """;

    /// <param name="Number">閱讀順序，從 1 起算；也是檔名、manifest id 與 NCX playOrder 的編號。</param>
    private sealed record Section(int Number, string Title, IReadOnlyList<string> Paragraphs)
    {
        public string FileName => $"c{Number:D4}.xhtml";
    }

    /// <summary>目錄的一個節點：上層章節帶著其下的節點。</summary>
    private sealed record TocNode(Section Item, List<TocNode> Children);

    /// <param name="cover">有封面圖時，書的第一頁是封面頁而不是書名頁（規格 §5.1）。</param>
    public static void WriteTo(string workDir, TxtBook book, TxtCover? cover)
    {
        var toc = NumberedToc(book.TableOfContents);
        var sections = InReadingOrder(toc).ToList();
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
        SaveChapterDocuments(opfDir, toc, level: 1);
        NavDocument(book.Title, toc).Save(Path.Combine(opfDir, NavFileName));
        NcxDocument(book.Title, identifier, toc).Save(Path.Combine(opfDir, NcxFileName));
        PackageDocument(book, cover, identifier, sections).Save(Path.Combine(opfDir, "content.opf"));
    }

    /// <summary>
    /// 照 TXT 書的目錄（<see cref="TxtBook.TableOfContents"/>）每一項一頁，依閱讀順序（先序）編頁號；不丟掉任何文字。
    /// </summary>
    private static List<TocNode> NumberedToc(IReadOnlyList<TocEntry> toc)
    {
        var number = 0;
        List<TocNode> Nodes(IReadOnlyList<TocEntry> entries) =>
            [.. entries.Select(e => new TocNode(new Section(++number, e.Title, e.Paragraphs), Nodes(e.Children)))];
        return Nodes(toc);
    }

    private static IEnumerable<Section> InReadingOrder(List<TocNode> nodes) =>
        nodes.SelectMany(n => InReadingOrder(n.Children).Prepend(n.Item));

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

    /// <summary>標題元素依在目錄中的層級（章節編修規格 §7）：第 1 層 h1，依此類推，最多 h6。</summary>
    private static void SaveChapterDocuments(string opfDir, List<TocNode> nodes, int level)
    {
        foreach (var (section, children) in nodes)
        {
            ChapterDocument(section, level).Save(Path.Combine(opfDir, section.FileName));
            SaveChapterDocuments(opfDir, children, level + 1);
        }
    }

    private static XDocument ChapterDocument(Section section, int level) =>
        XhtmlDocument(
            HeadWithBaseCss(section.Title),
            new XElement(Xhtml + "body",
                new XElement(Xhtml + $"h{Math.Min(level, 6)}", section.Title),
                section.Paragraphs.Select(p => new XElement(Xhtml + "p", p))));

    private static XDocument NavDocument(string bookTitle, List<TocNode> toc) =>
        XhtmlDocument(
            new XElement(Xhtml + "head", new XElement(Xhtml + "title", bookTitle)),
            new XElement(Xhtml + "body",
                new XElement(Xhtml + "nav", new XAttribute(Ops + "type", "toc"),
                    new XElement(Xhtml + "ol", toc.Select(NavItem)))));

    private static XElement NavItem(TocNode node) =>
        new(Xhtml + "li",
            new XElement(Xhtml + "a", new XAttribute("href", node.Item.FileName), node.Item.Title),
            // nav 規定 ol 不可為空，沒有子項目就不寫
            node.Children.Count == 0 ? null : new XElement(Xhtml + "ol", node.Children.Select(NavItem)));

    // 巢狀 navPoint 依文件順序就是閱讀順序，playOrder 沿用 Section.Number 即連號
    private static XDocument NcxDocument(string bookTitle, string identifier, List<TocNode> toc) =>
        new(new XElement(Ncx + "ncx", new XAttribute("version", "2005-1"),
            new XElement(Ncx + "head",
                new XElement(Ncx + "meta", new XAttribute("name", "dtb:uid"), new XAttribute("content", identifier))),
            new XElement(Ncx + "docTitle", new XElement(Ncx + "text", bookTitle)),
            new XElement(Ncx + "navMap", toc.Select(NavPoint))));

    private static XElement NavPoint(TocNode node) =>
        new(Ncx + "navPoint",
            new XAttribute("id", $"n{node.Item.Number}"), new XAttribute("playOrder", node.Item.Number),
            new XElement(Ncx + "navLabel", new XElement(Ncx + "text", node.Item.Title)),
            new XElement(Ncx + "content", new XAttribute("src", node.Item.FileName)),
            node.Children.Select(NavPoint));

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
