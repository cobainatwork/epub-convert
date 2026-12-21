using System.IO.Compression;
using System.Text;
using EpubVerticalConverter.Core.Epub;

namespace EpubVerticalConverter.Tests.TestData;

/// <summary>產生一個含一個內文檔與一張圖的最小合法 EPUB，回傳檔案路徑。</summary>
public static class MinimalEpub
{
    /// <param name="extraManifestItems">原樣插入 manifest 結尾的 XML，用來製造重複項目等不合規情形。</param>
    /// <param name="chapterHref">spine 內文在 manifest 的 href，用來製造指向書外的惡意書。</param>
    /// <param name="rootfile">container.xml 的 rootfile，用來製造 OPF 指向書外的惡意書；書內的 OPF 照樣放在 OEBPS/content.opf。</param>
    public static string Create(string dir, string bodyHtml = "<p>简体</p>", string extraManifestItems = "",
        string chapterHref = "text/ch1.xhtml", string rootfile = "OEBPS/content.opf")
    {
        var path = Path.Combine(dir, "sample.epub");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        AddEntry(zip, "mimetype", "application/epub+zip", CompressionLevel.NoCompression);
        AddEntry(zip, "META-INF/container.xml",
            $$"""
            <?xml version="1.0"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles><rootfile full-path="{{rootfile}}" media-type="application/oebps-package+xml"/></rootfiles>
            </container>
            """);
        AddEntry(zip, "OEBPS/content.opf",
            $$"""
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" xmlns:opf="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="bid">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:identifier id="bid">urn:uuid:test</dc:identifier>
                <dc:title>简体书名</dc:title><dc:creator opf:file-as="简体作者排序">简体作者</dc:creator><dc:language>zh-Hans</dc:language>
              </metadata>
              <manifest>
                <item id="c1" href="{{chapterHref}}" media-type="application/xhtml+xml"/>
                <item id="img1" href="images/p.png" media-type="image/png"/>
                <item id="ncx" href="toc.ncx" media-type="application/x-dtbncx+xml"/>
                <item id="css1" href="style.css" media-type="text/css"/>{{extraManifestItems}}
              </manifest>
              <spine toc="ncx"><itemref idref="c1"/></spine>
            </package>
            """);
        AddEntry(zip, "OEBPS/toc.ncx",
            """
            <?xml version="1.0" encoding="utf-8"?>
            <ncx xmlns="http://www.daisy.org/z3986/2005/ncx/" version="2005-1">
              <head/>
              <docTitle><text>样本</text></docTitle>
              <navMap>
                <navPoint id="n1" playOrder="1">
                  <navLabel><text>简体目录</text></navLabel>
                  <content src="text/ch1.xhtml"/>
                </navPoint>
              </navMap>
            </ncx>
            """);
        AddEntry(zip, "OEBPS/text/ch1.xhtml",
            $$"""
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE html>
            <html xmlns="http://www.w3.org/1999/xhtml" lang="zh-CN" xml:lang="zh-CN"><head><title>ch1</title></head>
            <body>{{bodyHtml}}</body></html>
            """);
        AddEntry(zip, "OEBPS/style.css", "/* 简体注释 */\nbody { line-height: 1.5; }\n");
        var png = System.Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+M8AAAMEAYHcuOEAAAAASUVORK5CYII=");
        var e = zip.CreateEntry("OEBPS/images/p.png");
        using (var s = e.Open()) s.Write(png);
        return path;
    }

    /// <summary>載入一本最小 EPUB、套用 <paramref name="change"/>、存檔，回傳存出來的壓縮檔（測試由此檢查結果）。</summary>
    public static ZipArchive SaveAfter(Action<EpubPackage> change, string extraManifestItems = "")
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var saved = Path.Combine(dir, "saved.epub");
        using (var pkg = EpubPackage.Load(Create(dir, extraManifestItems: extraManifestItems)))
        {
            change(pkg);
            pkg.Save(saved);
        }
        return ZipFile.OpenRead(saved);
    }

    /// <summary>讀出壓縮檔中檔名以 <paramref name="nameSuffix"/> 結尾的項目內容。</summary>
    public static string ReadEntry(ZipArchive zip, string nameSuffix)
    {
        using var reader = new StreamReader(zip.Entries.First(e => e.FullName.EndsWith(nameSuffix)).Open());
        return reader.ReadToEnd();
    }

    /// <summary>讀出壓縮檔中檔名以 nameSuffix 結尾的項目原始位元組（字型等非文字內容）。</summary>
    public static byte[] ReadEntryBytes(ZipArchive zip, string nameSuffix)
    {
        using var entry = zip.Entries.First(e => e.FullName.EndsWith(nameSuffix)).Open();
        using var bytes = new MemoryStream();
        entry.CopyTo(bytes);
        return bytes.ToArray();
    }

    /// <summary>在壓縮檔中寫入一個 UTF-8 文字項目（供需要自組不合規 EPUB 的測試共用）。</summary>
    public static void AddEntry(ZipArchive zip, string name, string content,
        CompressionLevel level = CompressionLevel.Optimal)
    {
        var e = zip.CreateEntry(name, level);
        using var s = e.Open();
        s.Write(Encoding.UTF8.GetBytes(content));
    }
}
