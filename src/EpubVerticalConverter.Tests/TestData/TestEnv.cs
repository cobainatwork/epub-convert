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
            KindleGenExePath: KindleGenIn(root),
            SerifFontPath:    Path.Combine(bin, "assets", "fonts", "NotoSerifCJKtc-Regular.ttf"),
            SansFontPath:     Path.Combine(bin, "assets", "fonts", "NotoSansCJKtc-Regular.ttf"));
    }

    /// <summary>
    /// kindlegen.exe 不進版控，只放在主要工作目錄的根目錄。在 git worktree 裡跑測試時根目錄沒有它，
    /// 就沿著 worktree 的 .git 檔（gitdir: &lt;主目錄&gt;/.git/worktrees/&lt;名稱&gt;）找回主目錄那一份。
    /// </summary>
    private static string KindleGenIn(string root)
    {
        var here = Path.Combine(root, "kindlegen.exe");
        var gitFile = Path.Combine(root, ".git");
        if (File.Exists(here) || !File.Exists(gitFile)) return here;

        var gitDir = File.ReadAllText(gitFile).Trim().Replace("gitdir:", "").Trim();
        var mainRoot = Path.GetFullPath(Path.Combine(gitDir, "..", "..", ".."));
        var main = Path.Combine(mainRoot, "kindlegen.exe");
        return File.Exists(main) ? main : here;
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
