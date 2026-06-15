namespace EpubVerticalConverter.Core.Epub;

internal static class PathUtil
{
    /// <summary>計算從 fromFile 所在目錄到 toFile 的 POSIX 相對路徑（用於 href）。</summary>
    public static string RelativeHref(string fromFile, string toFile)
    {
        var fromDir = Path.GetDirectoryName(Path.GetFullPath(fromFile))!;
        var rel = Path.GetRelativePath(fromDir, Path.GetFullPath(toFile));
        return rel.Replace('\\', '/');
    }
}
