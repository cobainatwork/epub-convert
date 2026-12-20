using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>TXT 旁的同名圖片當封面（規格 §7.2）。圖片只需檔頭正確，管線不解碼圖片。</summary>
public class TxtCoverTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private const string Book = "本書簡介。\n第一章 起\n內文";

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F'];
    private static readonly byte[] Png = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00];
    private static readonly byte[] WebP = "RIFF\0\0\0\0WEBPVP8 "u8.ToArray();

    private static readonly XNamespace Xhtml = "http://www.w3.org/1999/xhtml";
    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";

    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    private sealed record Converted(ZipArchive Zip, string OpfDir, XDocument Package, List<string> Log) : IDisposable
    {
        public byte[] Bytes(string href)
        {
            using var stream = Zip.GetEntry($"{OpfDir}/{href}")!.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }

        public XDocument Xml(string href) => Load(Zip, $"{OpfDir}/{href}");

        public string Href(string id) =>
            (string)Package.Descendants(Opf + "item").Single(i => (string?)i.Attribute("id") == id).Attribute("href")!;

        public List<string> SpineHrefs() =>
            Package.Descendants(Opf + "itemref").Select(r => Href((string)r.Attribute("idref")!)).ToList();

        public void Dispose() => Zip.Dispose();
    }

    private static XDocument Load(ZipArchive zip, string entryName)
    {
        using var stream = zip.GetEntry(entryName)!.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        return XDocument.Load(reader);
    }

    /// <summary>在暫存資料夾放「小說.txt」與指定的圖片後轉換。</summary>
    private Converted Convert((string Name, byte[] Bytes)[] images, bool lockImages = false)
    {
        var dir = _temp.New();
        var txt = Path.Combine(dir, "小說.txt");
        File.WriteAllText(txt, Book, new UTF8Encoding(false));
        foreach (var (name, bytes) in images)
            File.WriteAllBytes(Path.Combine(dir, name), bytes);
        // 不共用開啟，模擬圖片被其他程式鎖住而讀不到
        List<FileStream> locks = lockImages
            ? images.Select(i => new FileStream(Path.Combine(dir, i.Name), FileMode.Open, FileAccess.Read, FileShare.None)).ToList()
            : [];

        var outEpub = Path.Combine(dir, "out.epub");
        var log = new List<string>();
        try
        {
            new ConversionPipeline(TestEnv.Tools()).Run(txt, outEpub, new ConversionOptions { OutputEpub = true, OutputMobi = false }, new SyncProgress(log.Add));
        }
        finally
        {
            locks.ForEach(l => l.Dispose());
        }

        var zip = ZipFile.OpenRead(outEpub);
        var opfEntry = zip.Entries.Single(e => e.FullName.EndsWith(".opf")).FullName;
        return new Converted(zip, Path.GetDirectoryName(opfEntry)!.Replace('\\', '/'), Load(zip, opfEntry), log);
    }

    private static XElement CoverImageItem(Converted book) =>
        Assert.Single(book.Package.Descendants(Opf + "item"), i => (string?)i.Attribute("properties") == "cover-image");

    [Fact]
    public void Same_named_jpeg_becomes_the_only_cover_page_declared_three_ways_before_the_introduction()
    {
        using var book = Convert([("小說.jpg", Jpeg)]);

        var image = CoverImageItem(book);
        Assert.Equal("image/jpeg", (string?)image.Attribute("media-type"));
        Assert.Equal(Jpeg, book.Bytes((string)image.Attribute("href")!));

        // EPUB2 的 meta 指向圖片的 manifest id
        var meta = Assert.Single(book.Package.Descendants(Opf + "meta"), m => (string?)m.Attribute("name") == "cover");
        Assert.Equal((string?)image.Attribute("id"), (string?)meta.Attribute("content"));

        // spine：封面頁、簡介頁、第一章；不放書名頁
        var spine = book.SpineHrefs();
        Assert.Equal(3, spine.Count);
        var coverPage = book.Xml(spine[0]);
        Assert.Equal((string)image.Attribute("href")!, (string?)Assert.Single(coverPage.Descendants(Xhtml + "img")).Attribute("src"));
        Assert.Empty(coverPage.Descendants(Xhtml + "h1"));
        Assert.Equal(["簡介", "第一章 起"], spine.Skip(1).Select(h => book.Xml(h).Descendants(Xhtml + "h1").Single().Value));

        // guide 的封面就是 spine 第一頁
        var reference = Assert.Single(book.Package.Descendants(Opf + "reference"));
        Assert.Equal("cover", (string?)reference.Attribute("type"));
        Assert.Equal(spine[0], (string?)reference.Attribute("href"));
    }

    [Fact]
    public void Extensions_are_case_insensitive_and_jpeg_wins_over_png()
    {
        using var book = Convert([("小說.PNG", Png), ("小說.Jpeg", Jpeg), ("其他.jpg", Png)]);

        var image = CoverImageItem(book);
        Assert.Equal("image/jpeg", (string?)image.Attribute("media-type"));
        Assert.Equal(Jpeg, book.Bytes((string)image.Attribute("href")!));
    }

    [Fact]
    public void Png_cover_is_declared_as_png()
    {
        using var book = Convert([("小說.png", Png)]);

        var image = CoverImageItem(book);
        Assert.Equal("image/png", (string?)image.Attribute("media-type"));
        Assert.Equal(Png, book.Bytes((string)image.Attribute("href")!));
    }

    [Fact]
    public void Renamed_webp_is_not_used_the_log_says_so_and_the_book_opens_with_the_title_page()
    {
        using var book = Convert([("小說.jpg", WebP)]);

        Assert.DoesNotContain(book.Package.Descendants(Opf + "item"), i => ((string?)i.Attribute("media-type"))?.StartsWith("image/") == true);
        Assert.DoesNotContain(book.Package.Descendants(), e => e.Name.LocalName is "guide" || (string?)e.Attribute("name") == "cover");
        Assert.Equal("小說", book.Xml(book.SpineHrefs()[0]).Descendants(Xhtml + "h1").Single().Value);
        Assert.Contains(book.Log, m => m.Contains("小說.jpg") && m.Contains("不是 JPEG 或 PNG"));
    }

    [Fact]
    public void Without_a_same_named_image_nothing_is_logged_about_covers()
    {
        using var book = Convert([("小說二.jpg", Jpeg)]);

        Assert.DoesNotContain(book.Package.Descendants(Opf + "item"), i => ((string?)i.Attribute("media-type"))?.StartsWith("image/") == true);
        Assert.Equal("小說", book.Xml(book.SpineHrefs()[0]).Descendants(Xhtml + "h1").Single().Value);
        Assert.DoesNotContain(book.Log, m => m.Contains("封面"));
    }

    [Fact]
    public void Unreadable_image_is_not_used_and_the_log_says_so()
    {
        using var book = Convert([("小說.jpg", Jpeg)], lockImages: true);

        Assert.DoesNotContain(book.Package.Descendants(Opf + "item"), i => ((string?)i.Attribute("media-type"))?.StartsWith("image/") == true);
        Assert.Contains(book.Log, m => m.Contains("小說.jpg") && m.Contains("讀不到"));
    }
}
