using System.IO.Compression;
using System.Xml.Linq;
using EpubVerticalConverter.Core.Epub;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class EpubPackageTests
{
    [Fact]
    public void Loads_and_lists_content_documents_in_spine_order()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir);
        using var pkg = EpubPackage.Load(epub);

        Assert.Single(pkg.ContentDocumentPaths);
        Assert.EndsWith("ch1.xhtml", pkg.ContentDocumentPaths[0].Replace('\\','/'));
        Assert.True(File.Exists(pkg.ContentDocumentPaths[0]));
    }

    [Fact]
    public void Load_leaves_no_work_directory_behind_when_epub_is_invalid()
    {
        // 缺 container.xml 的壓縮檔；內含名稱唯一的檔案，用來辨認它被解壓到哪個暫存目錄
        var marker = $"leak-probe-{Guid.NewGuid():N}.txt";
        var badEpub = Path.Combine(Directory.CreateTempSubdirectory().FullName, "bad.epub");
        using (var zip = ZipFile.Open(badEpub, ZipArchiveMode.Create))
            zip.CreateEntry(marker);

        Assert.Throws<InvalidDataException>(() => EpubPackage.Load(badEpub));

        var leftovers = Directory.EnumerateDirectories(Path.GetTempPath(), "epubvc_*")
            .Where(d => File.Exists(Path.Combine(d, marker)));
        Assert.Empty(leftovers);
    }

    [Theory]
    [InlineData("""<item id="c1" media-type="application/xhtml+xml"/>""", "href")]
    [InlineData("""<item href="ch1.xhtml" media-type="application/xhtml+xml"/>""", "id")]
    public void Load_reports_invalid_epub_when_manifest_item_lacks_required_attribute(string item, string missing)
    {
        var epub = EpubWithOpf($"""<manifest>{item}</manifest><spine><itemref idref="c1"/></spine>""");

        var ex = Assert.Throws<InvalidDataException>(() => EpubPackage.Load(epub));
        Assert.StartsWith("非法 EPUB：", ex.Message);
        Assert.Contains(missing, ex.Message);
    }

    [Fact]
    public void Load_collapses_repeated_identical_manifest_items()
    {
        // 舊版本工具對同一本書重複轉換時留下的形狀：同 id、同 href 的項目出現兩次
        const string repeated = """<item id="embeddedfont" href="embedded.ttf" media-type="font/ttf"/>""";

        using var zip = MinimalEpub.SaveAfter(_ => { }, extraManifestItems: repeated + repeated);

        Assert.Single(ManifestItems(zip), i => (string?)i.Attribute("id") == "embeddedfont");
    }

    [Fact]
    public void Load_reports_invalid_epub_when_one_manifest_id_names_two_files()
    {
        const string conflicting = """<item id="c1" href="text/other.xhtml" media-type="application/xhtml+xml"/>""";
        var epub = MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName, extraManifestItems: conflicting);

        var ex = Assert.Throws<InvalidDataException>(() => EpubPackage.Load(epub));
        Assert.StartsWith("非法 EPUB：", ex.Message);
        Assert.Contains("c1", ex.Message);
    }

    [Fact]
    public void SetResource_twice_keeps_one_manifest_item_and_the_latest_content()
    {
        using var zip = MinimalEpub.SaveAfter(pkg =>
        {
            pkg.SetResource("extra.css", "old"u8.ToArray(), "text/css", "extra");
            pkg.SetResource("extra.css", "new"u8.ToArray(), "text/css", "extra");
        });   // 不需另外存 OPF：Save 會自行寫回

        Assert.Single(ManifestItems(zip), i => (string?)i.Attribute("id") == "extra");
        Assert.Equal("new", MinimalEpub.ReadEntry(zip, "OEBPS/extra.css"));
    }

    [Fact]
    public void SetResource_leaves_alone_a_different_file_that_already_uses_the_same_id()
    {
        // 來源書剛好有別的檔案用了同一個 id：不可把它的項目改指到我們的檔案
        const string someoneElses = """<item id="extra" href="theirs.css" media-type="text/css" properties="x"/>""";

        using var zip = MinimalEpub.SaveAfter(
            pkg => pkg.SetResource("extra.css", "ours"u8.ToArray(), "text/css", "extra"),
            extraManifestItems: someoneElses);

        var items = ManifestItems(zip);
        var theirs = Assert.Single(items, i => (string?)i.Attribute("href") == "theirs.css");
        Assert.Equal("extra", (string?)theirs.Attribute("id"));
        Assert.Equal("x", (string?)theirs.Attribute("properties"));
        Assert.Single(items, i => (string?)i.Attribute("href") == "extra.css");
        Assert.Equal(items.Count, items.Select(i => (string?)i.Attribute("id")).Distinct().Count());   // id 仍然唯一
    }

    [Fact]
    public void SetResource_reports_invalid_epub_when_opf_has_no_manifest()
    {
        using var pkg = EpubPackage.Load(EpubWithOpf("<spine/>"));

        var ex = Assert.Throws<InvalidDataException>(() => pkg.SetResource("extra.css", [], "text/css", "extra"));
        Assert.StartsWith("非法 EPUB：", ex.Message);
    }

    [Fact]
    public void RewriteMetadata_converts_text_and_sets_language()
    {
        using var zip = MinimalEpub.SaveAfter(
            pkg => pkg.RewriteMetadata(text => text.Replace("简体", "簡體"), language: "zh-TW"));

        var opf = MinimalEpub.ReadEntry(zip, "content.opf");
        Assert.Contains("簡體书名", opf);            // 文字節點
        Assert.Contains("簡體作者排序", opf);        // file-as 排序鍵
        Assert.Contains(">zh-TW<", opf);
        Assert.DoesNotContain("zh-Hans", opf);
    }

    [Fact]
    public void Save_repackages_with_mimetype_first_and_uncompressed()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir);
        var outPath = Path.Combine(dir, "out.epub");
        using (var pkg = EpubPackage.Load(epub)) pkg.Save(outPath);

        using var zip = ZipFile.OpenRead(outPath);
        var first = zip.Entries[0];
        Assert.Equal("mimetype", first.FullName);
        Assert.Equal(first.Length, first.CompressedLength);
        Assert.Contains(zip.Entries, e => e.FullName == "OEBPS/images/p.png");
    }

    private static List<XElement> ManifestItems(ZipArchive zip) =>
        XDocument.Parse(MinimalEpub.ReadEntry(zip, "content.opf"))
            .Descendants().Where(e => e.Name.LocalName == "item").ToList();

    /// <summary>手工組一本只有 container.xml 與 OPF 的 EPUB，OPF 的 package 內容由呼叫端給定（用來製造不合規的 OPF）。</summary>
    private static string EpubWithOpf(string packageContent)
    {
        var epub = Path.Combine(Directory.CreateTempSubdirectory().FullName, "hand-built.epub");
        using var zip = ZipFile.Open(epub, ZipArchiveMode.Create);
        MinimalEpub.AddEntry(zip, "META-INF/container.xml",
            """
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles><rootfile full-path="content.opf"/></rootfiles>
            </container>
            """);
        MinimalEpub.AddEntry(zip, "content.opf",
            $"""<package xmlns="http://www.idpf.org/2007/opf" version="3.0">{packageContent}</package>""");
        return epub;
    }
}
