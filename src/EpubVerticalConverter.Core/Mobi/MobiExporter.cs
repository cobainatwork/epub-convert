namespace EpubVerticalConverter.Core.Mobi;

/// <summary>以 kindlegen.exe 把 EPUB 轉為 MOBI。</summary>
public sealed class MobiExporter
{
    private readonly string _kindleGenExe;
    public MobiExporter(string kindleGenExePath) => _kindleGenExe = kindleGenExePath;

    /// <summary>kindlegen.exe 是否就位。本專案不隨附它，使用者沒放就做不出 MOBI。</summary>
    public bool IsAvailable => File.Exists(_kindleGenExe);

    /// <summary>回傳產生的 .mobi 路徑（與輸入 EPUB 同目錄、同檔名）。</summary>
    public string Convert(string epubPath)
    {
        if (!IsAvailable)
            throw new FileNotFoundException($"找不到 kindlegen.exe：{_kindleGenExe}");

        var outName = Path.GetFileNameWithoutExtension(epubPath) + ".mobi";
        var mobiPath = Path.Combine(Path.GetDirectoryName(epubPath)!, outName);
        if (File.Exists(mobiPath)) File.Delete(mobiPath);

        var result = ExternalProcess.Run(_kindleGenExe, epubPath, "-c1", "-o", outName);

        // kindlegen 對警告回傳 exit 1 但仍產出檔案；僅在「無輸出檔」時視為失敗
        if (!File.Exists(mobiPath))
            throw new InvalidOperationException(
                $"kindlegen 未產生 MOBI（exit {result.ExitCode}）。\n{result.StdOut}\n{result.StdErr}");
        return mobiPath;
    }
}
