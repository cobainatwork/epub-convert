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
        h1, h2, .titlepage p { text-indent: 0; }
        .cover img { max-width: 100%; max-height: 100%; }
        """;

    private sealed record Section(string FileName, string Title, IReadOnlyList<string> Paragraphs);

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
        NavDocument(book.Title, sections).Save(Path.Combine(opfDir, NavFileName));
        NcxDocument(book.Title, identifier, sections).Save(Path.Combine(opfDir, NcxFileName));
        PackageDocument(book, cover, identifier, sections).Save(Path.Combine(opfDir, "content.opf"));
    }

    /// <summary>簡介頁（有開頭文字時）接著每章一頁，也是目錄的項目。不丟掉任何文字。</summary>
    private static List<Section> SectionsOf(TxtBook book)
    {
        // shortcut: 沒有章節標題時整本一頁；長度分段（#7）接手後取代
        var parts = new List<(string Title, IReadOnlyList<string> Paragraphs)>();
        if (book.Preface.Count > 0)
            parts.Add((book.Chapters.Count > 0 ? "簡介" : book.Title, book.Preface));
        parts.AddRange(book.Chapters.Select(c => (c.Title, c.Paragraphs)));
        return parts.Select((p, i) => new Section($"c{i + 1:D4}.xhtml", p.Title, p.Paragraphs)).ToList();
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
                new XElement(Xhtml + "h2", section.Title),
                section.Paragraphs.Select(p => new XElement(Xhtml + "p", p))));

    private static XDocument NavDocument(string bookTitle, List<Section> sections) =>
        XhtmlDocument(
            new XElement(Xhtml + "head", new XElement(Xhtml + "title", bookTitle)),
            new XElement(Xhtml + "body",
                new XElement(Xhtml + "nav", new XAttribute(Ops + "type", "toc"),
                    new XElement(Xhtml + "ol",
                        sections.Select(s => new XElement(Xhtml + "li",
                            new XElement(Xhtml + "a", new XAttribute("href", s.FileName), s.Title)))))));

    private static XDocument NcxDocument(string bookTitle, string identifier, List<Section> sections) =>
        new(new XElement(Ncx + "ncx", new XAttribute("version", "2005-1"),
            new XElement(Ncx + "head",
                new XElement(Ncx + "meta", new XAttribute("name", "dtb:uid"), new XAttribute("content", identifier))),
            new XElement(Ncx + "docTitle", new XElement(Ncx + "text", bookTitle)),
            new XElement(Ncx + "navMap",
                sections.Select((s, i) => new XElement(Ncx + "navPoint",
                    new XAttribute("id", $"n{i + 1}"), new XAttribute("playOrder", i + 1),
                    new XElement(Ncx + "navLabel", new XElement(Ncx + "text", s.Title)),
                    new XElement(Ncx + "content", new XAttribute("src", s.FileName)))))));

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
                sections.Select((s, i) => ManifestItem($"c{i + 1}", s.FileName, "application/xhtml+xml"))),
            // nav 不放進 spine：它是目錄，不是內文，否則會被當成內文再處理一次。
            // spine 第一頁是書名頁，有封面圖時改為封面頁，其餘順序不變（規格 §5.1）
            new XElement(Opf + "spine", new XAttribute("toc", "ncx"),
                new XElement(Opf + "itemref", new XAttribute("idref", firstPageId)),
                sections.Select((_, i) => new XElement(Opf + "itemref", new XAttribute("idref", $"c{i + 1}")))),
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
