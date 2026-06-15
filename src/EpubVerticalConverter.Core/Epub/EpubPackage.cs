using System.IO.Compression;
using System.Xml.Linq;

namespace EpubVerticalConverter.Core.Epub;

/// <summary>載入 EPUB 至暫存工作目錄、解析 OPF、列舉內文，並可重新打包。用畢 Dispose 清暫存。</summary>
public sealed class EpubPackage : IDisposable
{
    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";
    private static readonly XNamespace Cnt = "urn:oasis:names:tc:opendocument:xmlns:container";

    public string WorkDir { get; }
    public string OpfPath { get; }
    public XDocument OpfDoc { get; }
    public IReadOnlyList<string> ContentDocumentPaths { get; }

    private EpubPackage(string workDir, string opfPath, XDocument opf, List<string> content)
    {
        WorkDir = workDir; OpfPath = opfPath; OpfDoc = opf; ContentDocumentPaths = content;
    }

    public static EpubPackage Load(string epubPath)
    {
        var work = Directory.CreateTempSubdirectory("epubvc_").FullName;
        ZipFile.ExtractToDirectory(epubPath, work, overwriteFiles: true);

        var container = Path.Combine(work, "META-INF", "container.xml");
        if (!File.Exists(container))
            throw new InvalidDataException("非法 EPUB：缺少 META-INF/container.xml。");
        var cdoc = XDocument.Load(container);
        var full = cdoc.Descendants(Cnt + "rootfile").FirstOrDefault()?.Attribute("full-path")?.Value
                   ?? throw new InvalidDataException("非法 EPUB：container.xml 無 rootfile。");
        var opfPath = Path.Combine(work, full.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(opfPath))
            throw new InvalidDataException($"非法 EPUB：找不到 OPF（{full}）。");

        var opf = XDocument.Load(opfPath);
        var opfDir = Path.GetDirectoryName(opfPath)!;

        var items = opf.Descendants(Opf + "item")
            .ToDictionary(
                i => i.Attribute("id")!.Value,
                i => (href: i.Attribute("href")!.Value, type: i.Attribute("media-type")?.Value ?? ""));

        var content = new List<string>();
        foreach (var idref in opf.Descendants(Opf + "itemref")
                                  .Select(r => r.Attribute("idref")?.Value)
                                  .Where(v => v != null))
        {
            if (items.TryGetValue(idref!, out var it) && it.type == "application/xhtml+xml")
                content.Add(Path.GetFullPath(Path.Combine(opfDir, it.href.Replace('/', Path.DirectorySeparatorChar))));
        }
        return new EpubPackage(work, opfPath, opf, content);
    }

    /// <summary>把資源寫入 OPF 同層目錄並加入 manifest。回傳寫入檔的絕對路徑。</summary>
    public string AddResource(string fileName, byte[] data, string mediaType, string id)
    {
        var opfDir = Path.GetDirectoryName(OpfPath)!;
        var dest = Path.Combine(opfDir, fileName);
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

    public void Dispose()
    {
        try { if (Directory.Exists(WorkDir)) Directory.Delete(WorkDir, recursive: true); }
        catch { }
    }
}
