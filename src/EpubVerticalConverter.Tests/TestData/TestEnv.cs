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
            OpenCcConfigPath: Path.Combine(bin, "opencc-data", "s2twp_jieba.json"),
            HbSubsetExePath:  Path.Combine(bin, "assets", "hb-subset", "hb-subset.exe"),
            KindleGenExePath: Path.Combine(root, "kindlegen.exe"),
            SerifFontPath:    Path.Combine(bin, "assets", "fonts", "NotoSerifCJKtc-Regular.ttf"),
            SansFontPath:     Path.Combine(bin, "assets", "fonts", "NotoSansCJKtc-Regular.ttf"));
    }
}
