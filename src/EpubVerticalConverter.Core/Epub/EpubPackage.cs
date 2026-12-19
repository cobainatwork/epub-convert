using System.IO.Compression;
using System.Xml.Linq;
using static EpubVerticalConverter.Core.Epub.EpubNamespaces;

namespace EpubVerticalConverter.Core.Epub;

/// <summary>載入 EPUB 至暫存工作目錄、解析 OPF、列舉內文，並可重新打包。用畢 Dispose 清暫存。</summary>
public sealed class EpubPackage : IDisposable
{
    private const string XhtmlMediaType = "application/xhtml+xml";
    private const string NcxMediaType = "application/x-dtbncx+xml";

    public string WorkDir { get; }
    public string OpfPath { get; }
    /// <summary>OPF 所在目錄；manifest 的 href 皆相對於此。</summary>
    public string OpfDir { get; }
    public XDocument OpfDoc { get; }
    public IReadOnlyList<string> ContentDocumentPaths { get; }

    /// <summary>EPUB2 導覽檔 toc.ncx 的絕對路徑（若有）。</summary>
    public string? NcxPath { get; }
    /// <summary>EPUB3 導覽檔（manifest properties 含 nav）的絕對路徑（若有）。</summary>
    public string? NavDocPath { get; }

    private EpubPackage(string workDir, string opfPath)
    {
        WorkDir = workDir;
        OpfPath = opfPath;
        OpfDir = Path.GetDirectoryName(opfPath)!;
        OpfDoc = XDocument.Load(opfPath);

        var manifestItems = OpfDoc.Descendants(Opf + "item").ToList();
        ContentDocumentPaths = SpineContentDocuments(manifestItems);
        NcxPath = PathOf(manifestItems.FirstOrDefault(IsNcx));
        NavDocPath = PathOf(manifestItems.FirstOrDefault(IsNav));
    }

    public static EpubPackage Load(string epubPath)
    {
        var workDir = Directory.CreateTempSubdirectory("epubvc_").FullName;
        try
        {
            ZipFile.ExtractToDirectory(epubPath, workDir, overwriteFiles: true);
            return new EpubPackage(workDir, LocateOpf(workDir));
        }
        catch
        {
            // 載入失敗時呼叫端拿不到物件、無從 Dispose，暫存目錄須在此清掉
            DeleteWorkDir(workDir);
            throw;
        }
    }

    /// <summary>依 META-INF/container.xml 的 rootfile 找出 OPF 的絕對路徑。</summary>
    private static string LocateOpf(string workDir)
    {
        var containerPath = Path.Combine(workDir, "META-INF", "container.xml");
        if (!File.Exists(containerPath))
            throw new InvalidDataException("非法 EPUB：缺少 META-INF/container.xml。");

        var rootFile = XDocument.Load(containerPath)
                           .Descendants(Container + "rootfile").FirstOrDefault()?.Attribute("full-path")?.Value
                       ?? throw new InvalidDataException("非法 EPUB：container.xml 無 rootfile。");

        var opfPath = Path.Combine(workDir, rootFile.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(opfPath))
            throw new InvalidDataException($"非法 EPUB：找不到 OPF（{rootFile}）。");
        return opfPath;
    }

    /// <summary>依 spine 順序列出 XHTML 內文檔的絕對路徑。</summary>
    private List<string> SpineContentDocuments(List<XElement> manifestItems)
    {
        var itemsById = manifestItems.ToDictionary(
            i => RequiredAttribute(i, "id"),
            i => (href: RequiredAttribute(i, "href"), type: i.Attribute("media-type")?.Value ?? ""));

        var documents = new List<string>();
        foreach (var idref in OpfDoc.Descendants(Opf + "itemref").Select(r => r.Attribute("idref")?.Value))
        {
            if (idref != null && itemsById.TryGetValue(idref, out var item) && item.type == XhtmlMediaType)
                documents.Add(AbsolutePath(item.href));
        }
        return documents;
    }

    private static bool IsNcx(XElement manifestItem) =>
        (string?)manifestItem.Attribute("media-type") == NcxMediaType;

    private static bool IsNav(XElement manifestItem) =>
        ((string?)manifestItem.Attribute("properties") ?? "")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("nav");

    private string? PathOf(XElement? manifestItem) =>
        manifestItem == null ? null : AbsolutePath(RequiredAttribute(manifestItem, "href"));

    private static string RequiredAttribute(XElement manifestItem, string name) =>
        manifestItem.Attribute(name)?.Value
        ?? throw new InvalidDataException($"非法 EPUB：manifest 項目缺少 {name} 屬性。");

    private string AbsolutePath(string href) =>
        Path.GetFullPath(Path.Combine(OpfDir, href.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>把資源寫入 OPF 同層目錄並加入 manifest。回傳寫入檔的絕對路徑。</summary>
    public string AddResource(string fileName, byte[] data, string mediaType, string id)
    {
        var dest = Path.Combine(OpfDir, fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.WriteAllBytes(dest, data);

        var manifest = OpfDoc.Descendants(Opf + "manifest").First();
        manifest.Add(new XElement(Opf + "item",
            new XAttribute("id", id),
            new XAttribute("href", fileName.Replace('\\', '/')),
            new XAttribute("media-type", mediaType)));
        return dest;
    }

    public void SaveOpf() => OpfDoc.Save(OpfPath);

    public void Save(string outputEpubPath)
    {
        if (File.Exists(outputEpubPath)) File.Delete(outputEpubPath);
        using var zip = ZipFile.Open(outputEpubPath, ZipArchiveMode.Create);

        // EPUB 規範：mimetype 必須是壓縮檔的第一個項目，且不得壓縮
        var mime = zip.CreateEntry("mimetype", CompressionLevel.NoCompression);
        using (var s = mime.Open())
            s.Write(System.Text.Encoding.ASCII.GetBytes("application/epub+zip"));

        foreach (var file in Directory.EnumerateFiles(WorkDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(WorkDir, file).Replace('\\', '/');
            if (rel == "mimetype") continue;
            zip.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
        }
    }

    public void Dispose() => DeleteWorkDir(WorkDir);

    private static void DeleteWorkDir(string workDir)
    {
        // 暫存清理為盡力而為：檔案被占用等情況不應讓轉換結果變成失敗
        try { if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true); }
        catch { }
    }
}
