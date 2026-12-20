using System.Security.Cryptography;

namespace EpubVerticalConverter.Core.Mobi;

/// <summary>
/// 以 kindlegen.exe 把 EPUB 轉為 MOBI。kindlegen 是使用者自備的第三方執行檔，
/// 所以只執行內容與已知版本完全相同（SHA-256 相符）的那一個，被換過的檔案不會被執行。
/// </summary>
public sealed class MobiExporter
{
    /// <summary>本程式認得的 kindlegen.exe：Amazon kindlegen (Windows) V2.9 build 1029-0897292。出處見 docs/kindlegen-provenance.md。</summary>
    public const string KnownKindleGenSha256 = "a5dd234180344a3241503252fd2b7752b5d7697d12c1c4cbd2cb4beb6cf3aa07";

    private readonly string _kindleGenExe;
    private readonly string _expectedSha256;

    public MobiExporter(string kindleGenExePath, string expectedSha256)
    {
        _kindleGenExe = kindleGenExePath;
        _expectedSha256 = expectedSha256;
    }

    /// <summary>不能產生 MOBI 的原因（給使用者看的說明）；可以產生時為 null。</summary>
    public string? UnavailableReason()
    {
        if (!File.Exists(_kindleGenExe))
            return $"找不到 kindlegen.exe（{_kindleGenExe}）。需要的版本 SHA-256 為 {_expectedSha256}";

        string actualSha256;
        try
        {
            using var exe = File.OpenRead(_kindleGenExe);
            actualSha256 = System.Convert.ToHexStringLower(SHA256.HashData(exe));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"無法讀取 kindlegen.exe（{_kindleGenExe}）以確認版本：{ex.Message}";
        }
        return actualSha256.Equals(_expectedSha256, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"kindlegen.exe（{_kindleGenExe}）不是本程式認得的版本，為安全起見不執行。SHA-256 應為 {_expectedSha256}，實際為 {actualSha256}";
    }

    /// <summary>回傳產生的 .mobi 路徑（與輸入 EPUB 同目錄、同檔名）。</summary>
    /// <exception cref="InvalidOperationException">kindlegen.exe 不存在、雜湊不符（此時不會執行它），或執行後沒有產出 MOBI。</exception>
    public string Convert(string epubPath)
    {
        if (UnavailableReason() is { } reason)
            throw new InvalidOperationException(reason + "。");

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
