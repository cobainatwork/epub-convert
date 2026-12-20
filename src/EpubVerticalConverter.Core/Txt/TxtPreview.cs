namespace EpubVerticalConverter.Core.Txt;

/// <summary>
/// 章節預覽的一列：簡介頁、章節或段。<see cref="LineNumber"/> 是標題在 TXT 中的行號（簡介頁沒有）；
/// <see cref="Detail"/> 對上層章節是其下最下層章節的數量，其餘是字數（不含標題與空白字元）。
/// <see cref="Level"/> 是在目錄中的層級（最外層為第 1 層），與電子書的標題元素一致。<see cref="Problem"/> 是問題欄的文字（章節編修規格 §4.4），沒有問題時為空字串。
/// </summary>
public sealed record TxtPreviewRow(string Title, int? LineNumber, string Detail, bool IsUpper, int Level, string Problem = "");

/// <summary>
/// 章節預覽（規格 §2.3）：與轉換共用 <see cref="TxtBook.Load"/> 的切分結果（已套用章節設定檔），標題照 TXT 原文或新標題、不套轉換規則。
/// <see cref="Edits"/> 是章節設定檔的套用結果（對不上的編修、設定檔讀不了）。
/// </summary>
public sealed record TxtPreview(string Summary, IReadOnlyList<TxtPreviewRow> Rows, IReadOnlyList<SuspectedHeading> Suspects)
{
    public ChapterEditOutcome Edits { get; init; } = ChapterEditOutcome.None;

    /// <summary>層級調整用的單位、數量與目前層級，見 <see cref="TxtBook.Units"/>。</summary>
    public IReadOnlyList<ChapterUnit> Units { get; init; } = [];

    /// <summary>見 <see cref="TxtBook.CanAdjustLevels"/>。</summary>
    public bool CanAdjustLevels { get; init; }

    /// <exception cref="InvalidDataException">與轉換時相同：編碼不支援、沒有文字，或超過上限。</exception>
    /// <param name="shortThreshold">過短門檻，見 <see cref="ChapterIssues.Of"/>。</param>
    public static TxtPreview Load(string txtPath, int shortThreshold) => Of(TxtBook.Load(txtPath), shortThreshold);

    internal static TxtPreview Of(TxtBook book, int shortThreshold) =>
        new(book.PreviewSummary(), RowsOf(book, ChapterIssues.Of(book, shortThreshold)), book.Suspects)
        {
            Edits = book.Edits,
            Units = book.Units,
            CanAdjustLevels = book.CanAdjustLevels,
        };

    /// <summary>「預覽章節」按鈕可按：佇列中恰好選取一個 TXT，且沒有轉換進行中。</summary>
    public static bool CanOpen(IReadOnlyCollection<string> selectedPaths, bool converting) =>
        !converting && selectedPaths.Count == 1 && TxtBook.IsTxt(selectedPaths.First());

    private static List<TxtPreviewRow> RowsOf(TxtBook book, ChapterIssues issues)
    {
        var rows = new List<TxtPreviewRow>();
        if (book.Introduction.Count > 0)
            rows.Add(new TxtPreviewRow(TxtEpubWriter.IntroductionTitle, null, CharCountDetail(book.Introduction), false, 1));
        // 上層章節的章數照目錄的巢狀算（章節編修規格 §7），以最下層的單位稱呼
        var lowestName = TxtBook.LevelName(book.Chapters.Where(c => !c.IsUpper));
        AddRows(TxtEpubWriter.Nest(book.Chapters, c => c.Level, c => c.IsUpper), 1);
        return rows;

        void AddRows(List<TxtEpubWriter.TocNode<TxtChapter>> nodes, int level)
        {
            foreach (var (chapter, children) in nodes)
            {
                var detail = chapter.IsUpper
                    ? $"{LowestUnder(children):N0} {lowestName}"
                    : CharCountDetail(chapter.Paragraphs);
                rows.Add(new TxtPreviewRow(chapter.Title, chapter.LineNumber, detail, chapter.IsUpper, level, ProblemOf(chapter.LineNumber, issues, book.Edits)));
                AddRows(children, level + 1);
            }
        }
    }

    /// <summary>
    /// §4.4：「過短」「編號重複（與第 N 行相同）」；其他同號者兩個以內全列，超過時列前兩個再加總數「等 K 處」；「已改名」。
    /// </summary>
    private static string ProblemOf(int line, ChapterIssues issues, ChapterEditOutcome edits)
    {
        var problems = new List<string>();
        if (issues.TooShort.Contains(line)) problems.Add("過短");
        if (issues.Duplicates.TryGetValue(line, out var others))
        {
            var listed = string.Join("、", others.Take(2).Select(n => n.ToString("N0")));
            problems.Add(others.Count > 2 ? $"編號重複（與第 {listed} 行等 {others.Count:N0} 處相同）" : $"編號重複（與第 {listed} 行相同）");
        }
        if (edits.AppliedAt.TryGetValue(line, out var edit) && edit.Action == ChapterEditAction.Rename) problems.Add("已改名");
        return string.Join("、", problems);
    }

    private static int LowestUnder(List<TxtEpubWriter.TocNode<TxtChapter>> nodes) =>
        nodes.Sum(n => (n.Item.IsUpper ? 0 : 1) + LowestUnder(n.Children));

    private static string CharCountDetail(IEnumerable<string> paragraphs) =>
        $"{paragraphs.Sum(ChapterSplitter.CharCount):N0} 字";
}
