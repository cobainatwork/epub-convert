using System.Runtime.CompilerServices;

namespace EpubVerticalConverter.Tests.TestData;

/// <summary>
/// 整個測試執行期間，設定檔路徑一律導到暫存資料夾：任何測試忘了自己導，也寫不到使用者真正的
/// %LocalAppData%\EpubVerticalConverter\settings.json（2026-12-21 曾有測試在紅燈階段寫到真正的檔案）。
/// 要暫時改掉這個環境變數的測試，結束時用 <see cref="Restore"/> 改回來，不可設成 null。
/// </summary>
internal static class SettingsIsolation
{
    public const string Variable = "EPUBVC_SETTINGS_PATH";

    public static readonly string TestSettingsPath =
        Path.Combine(Path.GetTempPath(), "epubvc-tests", Guid.NewGuid().ToString("N"), "settings.json");

    [ModuleInitializer]
    internal static void RedirectSettingsForTheWholeRun() => Restore();

    public static void Restore() => Environment.SetEnvironmentVariable(Variable, TestSettingsPath);
}
