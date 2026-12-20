namespace EpubVerticalConverter.Tests.TestData;

/// <summary>
/// 測試用暫存資料夾。測試類別持有一份並實作 IDisposable：xUnit 每個測試用新的類別實例，
/// 測試結束時 Dispose，連同內容刪除。刪不掉（檔案仍開著）時讓測試失敗，殘檔才不會被忽略。
/// </summary>
public sealed class TempDirs : IDisposable
{
    private readonly List<string> _dirs = [];

    public string New()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        _dirs.Add(dir);
        return dir;
    }

    public void Dispose()
    {
        foreach (var dir in _dirs)
            Directory.Delete(dir, recursive: true);
    }
}
