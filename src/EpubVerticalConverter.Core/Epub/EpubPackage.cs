using System.IO.Compression;
using System.Xml.Linq;
using static EpubVerticalConverter.Core.Epub.EpubNamespaces;

namespace EpubVerticalConverter.Core.Epub;

/// <summary>
/// 一本解開的 EPUB：載入至暫存工作目錄、列舉內文，並擁有 OPF（manifest／spine／metadata）的所有修改。
/// 各項修改都是「設定成」而非「再加一筆」，所以對已轉換過的書重複執行不會累積重複內容。
/// <see cref="Save"/> 會自行寫回 OPF。用畢 Dispose 清暫存。
/// </summary>
public sealed class EpubPackage : IDisposable
{
    private const string XhtmlMediaType = "application/xhtml+xml";
    private const string NcxMediaType = "application/x-dtbncx+xml";
    private const string WritingModeMeta = "primary-writing-mode";
    private const string VerticalRightToLeft = "vertical-rl";

    // 解壓縮上限：寬到真實的書（多圖、附音訊）不會碰到，又能讓惡意壓縮檔寫不滿磁碟
    private const int MaxEntries = 10_000;
    private const long MaxUnpackedBytes = 2L * 1024 * 1024 * 1024;
    private const int MaxPathDepth = 32;

    private readonly string _workDir;
    private readonly string _opfPath;
    private readonly string _opfDir;   // manifest 的 href 皆相對於此
    private readonly XDocument _opf;

    public IReadOnlyList<string> ContentDocumentPaths { get; }

    /// <summary>EPUB2 導覽檔 toc.ncx 的絕對路徑（若有）。</summary>
    public string? NcxPath { get; }
    /// <summary>EPUB3 導覽檔（manifest properties 含 nav）的絕對路徑（若有）。</summary>
    public string? NavDocPath { get; }

    /// <summary>書內所有 CSS 檔的絕對路徑（依目前檔案系統內容列舉）。</summary>
    public IReadOnlyList<string> StylesheetPaths =>
        Directory.EnumerateFiles(_workDir, "*.css", SearchOption.AllDirectories).ToList();

    private EpubPackage(string workDir, string opfPath)
    {
        _workDir = workDir;
        _opfPath = opfPath;
        _opfDir = Path.GetDirectoryName(opfPath)!;
        _opf = XDocument.Load(opfPath);

        var manifestItems = DistinctManifestItems();
        ContentDocumentPaths = SpineContentDocuments(manifestItems);
        NcxPath = PathOf(manifestItems.FirstOrDefault(IsNcx));
        NavDocPath = PathOf(manifestItems.FirstOrDefault(IsNav));
    }

    /// <exception cref="InvalidDataException">不是合法的 EPUB，或解壓縮後會超過上限。</exception>
    public static EpubPackage Load(string epubPath)
    {
        using var archive = ZipFile.OpenRead(epubPath);
        EnsureWithinUnpackLimits(archive);   // 先看目錄資訊，超限就在寫出任何檔案之前拒絕

        return Create(workDir => archive.ExtractToDirectory(workDir, overwriteFiles: true));
    }

    /// <summary>由 <paramref name="writeInto"/> 直接在新的暫存工作目錄寫出一本未壓縮的書（例如由 TXT 產生），不經壓縮再解壓。</summary>
    /// <exception cref="InvalidDataException">寫出的內容不是合法的 EPUB 結構。</exception>
    public static EpubPackage Create(Action<string> writeInto)
    {
        var workDir = Directory.CreateTempSubdirectory("epubvc_").FullName;
        try
        {
            writeInto(workDir);
            return new EpubPackage(workDir, LocateOpf(workDir));
        }
        catch
        {
            // 載入失敗時呼叫端拿不到物件、無從 Dispose，暫存目錄須在此清掉
            DeleteWorkDir(workDir);
            throw;
        }
    }

    /// <summary>
    /// 只讀壓縮檔的目錄資訊就判斷會不會超限。宣稱的大小可以造假，但解壓縮時寫出的資料不會比宣稱的多
    /// （.NET 的行為，有測試釘住），所以宣稱大小的總和就是實際寫入量的上限。
    /// </summary>
    private static void EnsureWithinUnpackLimits(ZipArchive archive)
    {
        if (archive.Entries.Count > MaxEntries)
            throw new InvalidDataException($"EPUB 內有 {archive.Entries.Count} 個檔案，超過上限 {MaxEntries} 個，不予處理。");

        long unpackedBytes = 0;
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.Split('/', '\\').Length > MaxPathDepth)
                throw new InvalidDataException($"EPUB 內的資料夾超過 {MaxPathDepth} 層，不予處理。");

            // 先比再加：造假的 64 位元大小可以大到讓總和溢位成負數，或本身就是負值
            if (entry.Length < 0 || entry.Length > MaxUnpackedBytes - unpackedBytes)
                throw new InvalidDataException("EPUB 解壓縮後超過 2 GiB，為避免塞滿磁碟不予處理。");
            unpackedBytes += entry.Length;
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

        // 先做純字串檢查再查檔案：網路路徑才不會因查詢而連線，書外的位置也不會被報成找不到
        var opfPath = PathInsideBook(workDir, workDir, rootFile);
        if (!File.Exists(opfPath))
            throw new InvalidDataException($"非法 EPUB：找不到 OPF（{rootFile}）。");
        return opfPath;
    }

    /// <summary>依 spine 順序列出 XHTML 內文檔的絕對路徑。</summary>
    private List<string> SpineContentDocuments(List<XElement> manifestItems)
    {
        var itemsById = ManifestItemsById(manifestItems);

        var documents = new List<string>();
        foreach (var idref in _opf.Descendants(Opf + "itemref").Select(r => r.Attribute("idref")?.Value))
        {
            if (idref != null && itemsById.TryGetValue(idref, out var item) && item.type == XhtmlMediaType)
                documents.Add(item.path);
        }
        return documents;
    }

    /// <summary>
    /// manifest 的項目。同 id 且同 href 的重複項目只留第一筆、其餘自 OPF 移除：
    /// 舊版本工具對同一本書重複轉換時會留下這種項目，內容完全相同，收斂掉不影響書。
    /// </summary>
    private List<XElement> DistinctManifestItems()
    {
        var seen = new HashSet<(string id, string href)>();
        var distinct = new List<XElement>();
        foreach (var manifestItem in _opf.Descendants(Opf + "item").ToList())
        {
            if (seen.Add((RequiredAttribute(manifestItem, "id"), RequiredAttribute(manifestItem, "href"))))
                distinct.Add(manifestItem);
            else
                manifestItem.Remove();
        }
        return distinct;
    }

    /// <summary>id 對應完整路徑的表。manifest 每一筆都在這裡檢查位置，不只 spine 用到的：轉 MOBI 時 kindlegen 也會讀其他項目。</summary>
    private Dictionary<string, (string path, string type)> ManifestItemsById(List<XElement> manifestItems)
    {
        var itemsById = new Dictionary<string, (string path, string type)>();
        foreach (var manifestItem in manifestItems)
        {
            var id = RequiredAttribute(manifestItem, "id");
            var entry = (path: PathInBookFromOpf(RequiredAttribute(manifestItem, "href")), type: manifestItem.Attribute("media-type")?.Value ?? "");
            if (!itemsById.TryAdd(id, entry))
                throw new InvalidDataException($"非法 EPUB：manifest 的 id「{id}」重複且指向不同檔案。");
        }
        return itemsById;
    }

    private static bool IsNcx(XElement manifestItem) =>
        (string?)manifestItem.Attribute("media-type") == NcxMediaType;

    private static bool IsNav(XElement manifestItem) =>
        ((string?)manifestItem.Attribute("properties") ?? "")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("nav");

    private string? PathOf(XElement? manifestItem) =>
        manifestItem == null ? null : PathInBookFromOpf(RequiredAttribute(manifestItem, "href"));

    private static string RequiredAttribute(XElement manifestItem, string name) =>
        manifestItem.Attribute(name)?.Value
        ?? throw new InvalidDataException($"非法 EPUB：manifest 項目缺少 {name} 屬性。");

    private XElement RequiredSection(string localName) =>
        _opf.Descendants(Opf + localName).FirstOrDefault()
        ?? throw new InvalidDataException($"非法 EPUB：OPF 缺少 {localName}。");

    private string PathInBookFromOpf(string href) => PathInsideBook(_workDir, _opfDir, href);

    /// <summary>
    /// 把相對於 <paramref name="baseDir"/> 的 <paramref name="location"/> 展開成完整路徑；落在 <paramref name="workDir"/> 外就拒絕。
    /// 只做字串運算，不碰磁碟，所以網路路徑不會引發連線。日後若要解碼 href 的 URL 編碼，必須解碼後再檢查。
    /// </summary>
    /// <exception cref="InvalidDataException">位置不在書內，或無法展開成路徑。</exception>
    private static string PathInsideBook(string workDir, string baseDir, string location)
    {
        var outside = $"非法 EPUB：「{location}」指向書外的位置。";
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(Path.Combine(baseDir, location.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException)
        {
            throw new InvalidDataException(outside, e);
        }

        // 結尾補一個分隔符號，名稱開頭相同的鄰近資料夾才不會被當成書內；
        // 展開結果也先去掉結尾分隔符號，「../」這類剛好等於暫存資料夾本身的位置才不會通過
        var root = Path.GetFullPath(workDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return fullPath.TrimEnd('\\', '/').StartsWith(root, StringComparison.OrdinalIgnoreCase)
            ? fullPath
            : throw new InvalidDataException(outside);
    }

    /// <summary>從內文檔 <paramref name="documentPath"/> 指向「OPF 同層資源 <paramref name="resourceFileName"/>」的相對 href。</summary>
    public string HrefFrom(string documentPath, string resourceFileName) =>
        PathUtil.RelativeHref(documentPath, Path.Combine(_opfDir, resourceFileName));

    /// <summary>以 <paramref name="convert"/> 轉換 metadata 內的文字與 file-as 排序鍵，並把語言設為 <paramref name="language"/>。</summary>
    public void RewriteMetadata(Func<string, string> convert, string language)
    {
        var metadata = _opf.Descendants(Opf + "metadata").FirstOrDefault();
        if (metadata is null) return;

        foreach (var text in metadata.DescendantNodes().OfType<XText>())
            text.Value = convert(text.Value);
        foreach (var fileAs in metadata.Descendants().Attributes().Where(a => a.Name.LocalName == "file-as"))
            fileAs.Value = convert(fileAs.Value);
        foreach (var languageElement in metadata.Elements(Dc + "language"))
            languageElement.Value = language;
    }

    /// <summary>
    /// 把資源寫入 OPF 同層目錄並登記到 manifest。manifest 內指向同一個檔案的既有項目會被這一筆取代，
    /// 所以重複呼叫（或書裡本來就有）都只會留下一筆。
    /// </summary>
    public void SetResource(string fileName, byte[] data, string mediaType, string id)
    {
        WriteBesideOpf(fileName, data);
        SetManifestItem(id, href: fileName.Replace('\\', '/'), mediaType);
    }

    private void WriteBesideOpf(string fileName, byte[] data)
    {
        var destination = PathInBookFromOpf(fileName);   // 呼叫端目前只傳固定檔名，檢查是防日後誤用
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, data);
    }

    /// <summary>讓 manifest 恰有一筆指向 <paramref name="href"/> 的項目：既有的沿用第一筆的位置（輸出穩定），多餘的移除。</summary>
    private void SetManifestItem(string id, string href, string mediaType)
    {
        var manifest = RequiredSection("manifest");
        var sameFile = manifest.Elements(Opf + "item").Where(i => (string?)i.Attribute("href") == href).ToList();

        var item = sameFile.FirstOrDefault();
        if (item is null)
        {
            item = new XElement(Opf + "item");
            manifest.Add(item);
        }
        foreach (var repeated in sameFile.Skip(1)) repeated.Remove();

        item.SetAttributeValue("id", IdNotUsedByOthers(manifest, id, item));
        item.SetAttributeValue("href", href);
        item.SetAttributeValue("media-type", mediaType);
    }

    /// <summary>來源書若已有別的檔案用了 <paramref name="wanted"/> 這個 id，就改用加上序號的 id，不去動那個項目。</summary>
    private static string IdNotUsedByOthers(XElement manifest, string wanted, XElement self)
    {
        var taken = manifest.Elements(Opf + "item").Where(i => i != self)
            .Select(i => (string?)i.Attribute("id")).ToHashSet();
        var id = wanted;
        for (var suffix = 2; taken.Contains(id); suffix++) id = $"{wanted}-{suffix}";
        return id;
    }

    /// <summary>
    /// 宣告全書為直排、由右至左翻頁：spine 方向，以及 primary-writing-mode
    /// （EPUB3 的 property 與 Kindle 相容的 name 兩種寫法各一筆）。
    /// </summary>
    public void DeclareVerticalRightToLeft()
    {
        RequiredSection("spine").SetAttributeValue("page-progression-direction", "rtl");

        var metadata = RequiredSection("metadata");
        metadata.Elements(Opf + "meta")
            .Where(m => (string?)m.Attribute("property") == WritingModeMeta || (string?)m.Attribute("name") == WritingModeMeta)
            .Remove();
        metadata.Add(new XElement(Opf + "meta",
            new XAttribute("property", WritingModeMeta), VerticalRightToLeft));
        metadata.Add(new XElement(Opf + "meta",
            new XAttribute("name", WritingModeMeta),
            new XAttribute("content", VerticalRightToLeft)));
    }

    /// <summary>寫回 OPF 並把工作目錄重新打包成 EPUB。</summary>
    public void Save(string outputEpubPath)
    {
        _opf.Save(_opfPath);

        if (File.Exists(outputEpubPath)) File.Delete(outputEpubPath);
        using var zip = ZipFile.Open(outputEpubPath, ZipArchiveMode.Create);

        // EPUB 規範：mimetype 必須是壓縮檔的第一個項目，且不得壓縮
        var mime = zip.CreateEntry("mimetype", CompressionLevel.NoCompression);
        using (var s = mime.Open())
            s.Write(System.Text.Encoding.ASCII.GetBytes("application/epub+zip"));

        foreach (var file in Directory.EnumerateFiles(_workDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(_workDir, file).Replace('\\', '/');
            if (rel == "mimetype") continue;
            zip.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
        }
    }

    public void Dispose() => DeleteWorkDir(_workDir);

    private static void DeleteWorkDir(string workDir)
    {
        // 暫存清理為盡力而為：檔案被占用等情況不應讓轉換結果變成失敗
        try { if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true); }
        catch { }
    }
}
