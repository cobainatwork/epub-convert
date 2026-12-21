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

        Assert.Empty(WorkDirectoriesContaining(marker));
    }

    [Fact]
    public void Load_refuses_an_archive_that_claims_to_unpack_beyond_the_size_limit()
    {
        // 1 MB 的零壓縮後不到 2 KB；再把宣稱的解壓縮大小改寫成 3 GiB，模擬小檔案解出巨量資料的壓縮炸彈
        var marker = $"bomb-probe-{Guid.NewGuid():N}.txt";
        var bomb = ArchiveWith(zip =>
        {
            zip.CreateEntry(marker);
            using var payload = zip.CreateEntry("payload.bin", CompressionLevel.Optimal).Open();
            payload.Write(new byte[1_000_000]);
        });
        OverwriteDeclaredSize(bomb, from: 1_000_000, to: 3u * 1024 * 1024 * 1024);

        var refusal = Assert.Throws<InvalidDataException>(() => EpubPackage.Load(bomb));

        Assert.Contains("2 GiB", refusal.Message);
        Assert.Empty(WorkDirectoriesContaining(marker));   // 在寫出任何檔案之前就拒絕
    }

    [Fact]
    public void Load_refuses_when_many_entries_together_exceed_the_size_limit()
    {
        // 每個項目各自宣稱 1.5 GiB，單看都沒超過；加總才超過
        var bomb = ArchiveWith(zip =>
        {
            foreach (var name in new[] { "a.bin", "b.bin" })
            {
                using var payload = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                payload.Write(new byte[1_000_000]);
            }
        });
        OverwriteDeclaredSize(bomb, from: 1_000_000, to: 1536u * 1024 * 1024, expectedOccurrences: 4);

        Assert.Throws<InvalidDataException>(() => EpubPackage.Load(bomb));
    }

    [Fact]
    public void Load_refuses_an_archive_with_too_many_entries()
    {
        var crowded = ArchiveWith(zip =>
        {
            for (var i = 0; i <= 10_000; i++) zip.CreateEntry($"f{i}");
        });

        var refusal = Assert.Throws<InvalidDataException>(() => EpubPackage.Load(crowded));

        Assert.Contains("10000", refusal.Message);
    }

    [Fact]
    public void Load_refuses_an_archive_with_absurdly_deep_paths()
    {
        var deep = ArchiveWith(zip => zip.CreateEntry(string.Join('/', Enumerable.Repeat("d", 33)) + "/f.txt"));

        var refusal = Assert.Throws<InvalidDataException>(() => EpubPackage.Load(deep));

        Assert.Contains("32", refusal.Message);
    }

    [Fact]
    public void Load_never_writes_more_than_an_entry_claims()
    {
        // 大小上限只看壓縮檔目錄宣稱的大小，前提是實際寫出的資料不會比宣稱的多。
        // 這是 .NET 解壓縮的行為；哪天執行環境改了，這個測試會先失敗。
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir);
        using (var zip = ZipFile.Open(epub, ZipArchiveMode.Update))
        {
            using var understated = zip.CreateEntry("OEBPS/understated.css", CompressionLevel.Optimal).Open();
            understated.Write(new byte[1_000_000]);
        }
        OverwriteDeclaredSize(epub, from: 1_000_000, to: 10);

        using var pkg = EpubPackage.Load(epub);

        var extracted = pkg.StylesheetPaths.Single(path => path.EndsWith("understated.css"));
        Assert.Equal(10, new FileInfo(extracted).Length);
    }

    [Fact]
    public void Load_never_writes_outside_its_work_directory()
    {
        var escapee = $"zip-slip-probe-{Guid.NewGuid():N}.txt";
        var traversal = ArchiveWith(zip => zip.CreateEntry("../" + escapee));

        Assert.ThrowsAny<Exception>(() => EpubPackage.Load(traversal));

        Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), escapee)));
    }

    [Theory]
    [InlineData("../../escape.xhtml")]
    [InlineData("..\\..\\escape.xhtml")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("C:evil.txt")]
    [InlineData("\\\\no-such-host.invalid\\share\\x.xhtml")]
    public void Load_refuses_a_chapter_located_outside_the_book(string chapterHref)
    {
        var epub = MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName, chapterHref: chapterHref);

        var refusal = Assert.Throws<InvalidDataException>(() => EpubPackage.Load(epub));

        Assert.StartsWith("非法 EPUB：", refusal.Message);
        Assert.Contains(chapterHref, refusal.Message);
    }

    [Theory]
    [InlineData("""<item id="ncx2" href="../../toc.ncx" media-type="application/x-dtbncx+xml"/>""")]
    [InlineData("""<item id="nav" href="../../nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>""")]
    [InlineData("""<item id="cover" href="../../cover.jpg" media-type="image/jpeg"/>""")]
    public void Load_refuses_any_manifest_item_located_outside_the_book(string manifestItem)
    {
        var epub = MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName, extraManifestItems: manifestItem);

        var refusal = Assert.Throws<InvalidDataException>(() => EpubPackage.Load(epub));

        Assert.Contains("指向書外", refusal.Message);
    }

    [Theory]
    [InlineData("../")]
    [InlineData("..\\")]
    public void Load_refuses_a_manifest_item_located_at_the_work_directory_itself(string href)
    {
        // OPF 在 OEBPS/，往上一層剛好是暫存資料夾本身；展開後結尾帶分隔符號
        var item = $"""<item id="root" href="{href}" media-type="image/png"/>""";
        var epub = MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName, extraManifestItems: item);

        var refusal = Assert.Throws<InvalidDataException>(() => EpubPackage.Load(epub));

        Assert.Contains("指向書外", refusal.Message);
    }

    [Theory]
    [InlineData("../no-such-folder/content.opf")]
    [InlineData("\\\\no-such-host.invalid\\share\\content.opf")]   // 先查檔案的話會對外連線，且回報「找不到 OPF」
    [InlineData("C:/Windows/content.opf")]
    public void Load_refuses_a_rootfile_outside_the_book_before_looking_for_it(string rootfile)
    {
        var epub = MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName, rootfile: rootfile);

        var refusal = Assert.Throws<InvalidDataException>(() => EpubPackage.Load(epub));

        Assert.Contains("指向書外", refusal.Message);
        Assert.Contains(rootfile, refusal.Message);
    }

    [Fact]
    public void Load_refuses_a_location_too_long_to_be_a_path_as_an_invalid_epub()
    {
        // 展開路徑時 .NET 丟出的其他錯誤（這裡是路徑過長）也要算成非法 EPUB
        var epub = MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName, chapterHref: new string('a', 40_000));

        var refusal = Assert.Throws<InvalidDataException>(() => EpubPackage.Load(epub));

        Assert.StartsWith("非法 EPUB：", refusal.Message);
    }

    [Fact]
    public void A_location_naming_the_work_directory_in_different_case_is_inside_the_book()
    {
        // Windows 路徑不分大小寫：繞出去再以大寫名稱走回暫存資料夾，仍是書內
        using var pkg = EpubPackage.Create(workDir =>
        {
            var sameFolderUpperCase = $"../../{Path.GetFileName(workDir).ToUpperInvariant()}/OEBPS/text/ch1.xhtml";
            var archive = MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName, chapterHref: sameFolderUpperCase);
            ZipFile.ExtractToDirectory(archive, workDir);
        });

        Assert.EndsWith(Path.Combine("OEBPS", "text", "ch1.xhtml"), pkg.ContentDocumentPaths.Single());
    }

    [Fact]
    public void A_neighbour_folder_sharing_the_work_directory_name_prefix_is_outside_the_book()
    {
        // 暫存資料夾名稱是隨機的，只有在寫出書的當下才知道，所以由 Create 組書
        var refusal = Assert.Throws<InvalidDataException>(() => EpubPackage.Create(workDir =>
        {
            var neighbour = $"../../{Path.GetFileName(workDir)}2/ch1.xhtml";
            var archive = MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName, chapterHref: neighbour);
            ZipFile.ExtractToDirectory(archive, workDir);
        }));

        Assert.Contains("指向書外", refusal.Message);
    }

    [Fact]
    public void Load_accepts_locations_that_climb_a_level_but_stay_inside_the_book_and_web_resources()
    {
        const string items = """
            <item id="up" href="text/../images/p.png" media-type="image/png"/>
            <item id="audio" href="https://example.com/a.mp3" media-type="audio/mpeg"/>
            """;
        var epub = MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName,
            extraManifestItems: items, chapterHref: "images/../text/ch1.xhtml");

        using var pkg = EpubPackage.Load(epub);

        Assert.EndsWith(Path.Combine("OEBPS", "text", "ch1.xhtml"), pkg.ContentDocumentPaths.Single());
    }

    [Fact]
    public void SetResource_refuses_to_write_outside_the_book()
    {
        using var pkg = EpubPackage.Load(MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName));
        var escapee = $"set-resource-probe-{Guid.NewGuid():N}.css";

        Assert.Throws<InvalidDataException>(() => pkg.SetResource("../../" + escapee, [], "text/css", "probe"));

        Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), escapee)));
    }

    private static string ArchiveWith(Action<ZipArchive> addEntries)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "hand-built.epub");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        addEntries(zip);
        return path;
    }

    /// <summary>直接改寫壓縮檔內記錄的「解壓縮後大小」欄位（本機檔頭與中央目錄各一處），內容不動。</summary>
    private static void OverwriteDeclaredSize(string zipPath, uint from, uint to, int expectedOccurrences = 2)
    {
        var bytes = File.ReadAllBytes(zipPath);
        var recorded = BitConverter.GetBytes(from);
        var occurrences = 0;
        for (var i = 0; i + recorded.Length <= bytes.Length; i++)
        {
            if (!bytes.AsSpan(i, recorded.Length).SequenceEqual(recorded)) continue;
            BitConverter.GetBytes(to).CopyTo(bytes, i);
            occurrences++;
        }
        Assert.Equal(expectedOccurrences, occurrences);
        File.WriteAllBytes(zipPath, bytes);
    }

    private static IEnumerable<string> WorkDirectoriesContaining(string fileName) =>
        Directory.EnumerateDirectories(Path.GetTempPath(), "epubvc_*")
            .Where(workDir => File.Exists(Path.Combine(workDir, fileName)));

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
