using System.Diagnostics;

namespace EpubVerticalConverter.Core.Mobi;

/// <summary>以 kindlegen.exe 把 EPUB 轉為 MOBI。</summary>
public sealed class MobiExporter
{
    private readonly string _kindleGenExe;
    public MobiExporter(string kindleGenExePath) => _kindleGenExe = kindleGenExePath;

    /// <summary>回傳產生的 .mobi 路徑（與輸入 EPUB 同目錄、同檔名）。</summary>
    public string Convert(string epubPath)
    {
        if (!File.Exists(_kindleGenExe))
            throw new FileNotFoundException($"找不到 kindlegen.exe：{_kindleGenExe}");

        var outName = Path.GetFileNameWithoutExtension(epubPath) + ".mobi";
        var psi = new ProcessStartInfo(_kindleGenExe)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add(epubPath);
        psi.ArgumentList.Add("-c1");
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add(outName);

        var mobiPath = Path.Combine(Path.GetDirectoryName(epubPath)!, outName);
        if (File.Exists(mobiPath)) File.Delete(mobiPath);

        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();

        // kindlegen 對警告回傳 exit 1 但仍產出檔案；僅在「無輸出檔」時視為失敗
        if (!File.Exists(mobiPath))
            throw new InvalidOperationException(
                $"kindlegen 未產生 MOBI（exit {p.ExitCode}）。\n{stdout}\n{stderr}");
        return mobiPath;
    }
}
