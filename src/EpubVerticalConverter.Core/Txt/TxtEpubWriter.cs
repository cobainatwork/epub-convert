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
    private const string Language = "zh-TW";

    // 段首縮排兩字；直排樣式只管方向與字型，所以這份在直排與橫排都生效
    private const string BaseCss =
        """
        p { text-indent: 2em; }
        h1, h2 { text-indent: 0; }
        """;

    private sealed record Section(string FileName, string Title, IReadOnlyList<string> Paragraphs);

    public static void WriteTo(string workDir, TxtBook book)
    {
        var sections = SectionsOf(book);
        var opfDir = Directory.CreateDirectory(Path.Combine(workDir, OpfDir)).FullName;
        var identifier = $"urn:uuid:{Guid.NewGuid()}";

        WriteContainer(workDir);
        File.WriteAllText(Path.Combine(opfDir, BaseCssFileName), BaseCss);
        foreach (var section in sections)
            ChapterDocument(section).Save(Path.Combine(opfDir, section.FileName));
        NavDocument(book.Title, sections).Save(Path.Combine(opfDir, NavFileName));
        NcxDocument(book.Title, identifier, sections).Save(Path.Combine(opfDir, NcxFileName));
        PackageDocument(book.Title, identifier, sections).Save(Path.Combine(opfDir, "content.opf"));
    }

    /// <summary>每章一頁。第一個章節標題之前的文字自成一頁放在最前面，不丟掉任何文字。</summary>
    private static List<Section> SectionsOf(TxtBook book)
    {
        // shortcut: 開頭文字一律稱「簡介」、沒有章節標題時整本一頁；簡介頁的書名行與作者行（#9）、長度分段（#7）接手後取代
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

    private static XDocument ChapterDocument(Section section) =>
        XhtmlDocument(
            new XElement(Xhtml + "head",
                new XElement(Xhtml + "title", section.Title),
                new XElement(Xhtml + "link",
                    new XAttribute("rel", "stylesheet"), new XAttribute("type", "text/css"), new XAttribute("href", BaseCssFileName))),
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

    private static XDocument PackageDocument(string bookTitle, string identifier, List<Section> sections) =>
        new(new XElement(Opf + "package",
            new XAttribute("version", "3.0"), new XAttribute("unique-identifier", "bookid"),
            new XElement(Opf + "metadata", new XAttribute(XNamespace.Xmlns + "dc", Dc),
                new XElement(Dc + "identifier", new XAttribute("id", "bookid"), identifier),
                new XElement(Dc + "title", bookTitle),
                new XElement(Dc + "language", Language),
                new XElement(Opf + "meta", new XAttribute("property", "dcterms:modified"),
                    DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))),
            new XElement(Opf + "manifest",
                ManifestItem("nav", NavFileName, "application/xhtml+xml", properties: "nav"),
                ManifestItem("ncx", NcxFileName, "application/x-dtbncx+xml"),
                ManifestItem("basecss", BaseCssFileName, "text/css"),
                sections.Select((s, i) => ManifestItem($"c{i + 1}", s.FileName, "application/xhtml+xml"))),
            // nav 不放進 spine：它是目錄，不是內文，否則會被當成內文再處理一次
            new XElement(Opf + "spine", new XAttribute("toc", "ncx"),
                sections.Select((_, i) => new XElement(Opf + "itemref", new XAttribute("idref", $"c{i + 1}"))))));

    private static XElement ManifestItem(string id, string href, string mediaType, string? properties = null) =>
        new(Opf + "item",
            new XAttribute("id", id), new XAttribute("href", href), new XAttribute("media-type", mediaType),
            properties is null ? null : new XAttribute("properties", properties));
}
