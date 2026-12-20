using System.Security.Cryptography;
using EpubVerticalConverter.Core.Pipeline;

namespace EpubVerticalConverter.Tests.TestData;

/// <summary>測試共用：指向測試輸出目錄下已複製資產（opencc-data、assets、kindlegen）的 Toolset。</summary>
public static class TestEnv
{
    public static Toolset Tools()
    {
        var bin = AppContext.BaseDirectory;
        var root = Path.GetFullPath(Path.Combine(bin, "..", "..", "..", "..", ".."));
        return new Toolset(
            OpenCcDataDir: Path.Combine(bin, "opencc-data"),
            HbSubsetExePath:  Path.Combine(bin, "assets", "hb-subset", "hb-subset.exe"),
            KindleGenExePath: Path.Combine(root, "kindlegen.exe"),
            SerifFontPath:    Path.Combine(bin, "assets", "fonts", "NotoSerifCJKtc-Regular.ttf"),
            SansFontPath:     Path.Combine(bin, "assets", "fonts", "NotoSansCJKtc-Regular.ttf"));
    }

    /// <summary>一支不是 kindlegen 的系統程式：收到 kindlegen 的參數會立刻報錯結束，不產出任何檔案。</summary>
    public static string NotKindlegenExePath => Path.Combine(Environment.SystemDirectory, "hostname.exe");

    /// <summary>把上面那支程式登記為「認得的 kindlegen」：會被執行，但做不出 MOBI。用來測 kindlegen 失敗時的處理。</summary>
    public static Toolset ToolsWithKindlegenThatProducesNothing() => Tools() with
    {
        KindleGenExePath = NotKindlegenExePath,
        KindleGenSha256 = System.Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(NotKindlegenExePath))),
    };
}
