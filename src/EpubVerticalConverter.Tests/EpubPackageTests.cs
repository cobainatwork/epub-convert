using System.IO.Compression;
using EpubVerticalConverter.Core.Epub;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class EpubPackageTests
{
    [Fact]
    public void Loads_opf_and_lists_content_documents_in_spine_order()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir);
        using var pkg = EpubPackage.Load(epub);

        Assert.Single(pkg.ContentDocumentPaths);
        Assert.EndsWith("ch1.xhtml", pkg.ContentDocumentPaths[0].Replace('\\','/'));
        Assert.True(File.Exists(pkg.OpfPath));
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
}
