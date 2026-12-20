namespace EpubVerticalConverter.Core.Txt;

/// <summary>
/// 章節問題（章節編修規格 §5.1、§5.2），以章節標題的行號標示。
/// <see cref="TooShort"/> 是過短的最下層章節；<see cref="Duplicates"/> 是編號重複的章節，對應其他同號者的行號。
/// </summary>
public sealed record ChapterIssues(IReadOnlySet<int> TooShort, IReadOnlyDictionary<int, IReadOnlyList<int>> Duplicates)
{
    /// <summary>預設的過短門檻（字）。</summary>
    public const int DefaultShortThreshold = 500;

    /// <summary>
    /// 偵測 <paramref name="book"/> 的章節問題。編修後（§5.1、§5.2 末段）以編修後的章節清單另組一本書傳入即可，
    /// 例如 <c>book with { Chapters = edited }</c>：刪除後併入前一章的內文會算進字數；編號與序列沿用切分時記下的值。
    /// </summary>
    /// <param name="shortThreshold">內文字數少於此值為過短；0 不檢查。</param>
    public static ChapterIssues Of(TxtBook book, int shortThreshold)
    {
        var tooShort = book.SplitByLength || shortThreshold <= 0
            ? []
            : book.Chapters.Where(c => !c.IsUpper && c.Paragraphs.Sum(ChapterSplitter.CharCount) < shortThreshold)
                .Select(c => c.LineNumber).ToHashSet();
        return new ChapterIssues(tooShort, DuplicatesOf(book.Chapters));
    }

    /// <summary>§5.2：同一段序列內編號（含上下章）相同的章節，每一個都對應其他同號者的行號。</summary>
    private static Dictionary<int, IReadOnlyList<int>> DuplicatesOf(IEnumerable<TxtChapter> chapters)
    {
        var duplicates = new Dictionary<int, IReadOnlyList<int>>();
        foreach (var same in chapters.Where(c => c.Number is not null).GroupBy(c => c.Number).Where(g => g.Count() > 1))
        {
            var lines = same.Select(c => c.LineNumber).ToList();
            foreach (var line in lines)
                duplicates[line] = lines.Where(other => other != line).ToList();
        }
        return duplicates;
    }
}
