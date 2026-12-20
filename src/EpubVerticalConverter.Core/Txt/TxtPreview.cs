namespace EpubVerticalConverter.Core.Txt;

/// <summary>
/// 章節預覽的一列：簡介頁、卷、章或段。<see cref="LineNumber"/> 是標題在 TXT 中的行號（簡介頁沒有）；
/// <see cref="Detail"/> 對卷是所含章數，其餘是字數（不含標題與空白字元）。
/// </summary>
public sealed record TxtPreviewRow(string Title, int? LineNumber, string Detail, bool IsVolume);

/// <summary>
/// 章節預覽（規格 §2.3）：與轉換共用 <see cref="TxtBook.Load"/> 的切分結果，標題照 TXT 原文、不套轉換規則。
/// </summary>
public sealed record TxtPreview(string Summary, IReadOnlyList<TxtPreviewRow> Rows, IReadOnlyList<SuspectedHeading> Suspects)
{
    /// <exception cref="InvalidDataException">與轉換時相同：編碼不支援、沒有文字，或超過上限。</exception>
    public static TxtPreview Load(string txtPath)
    {
        var book = TxtBook.Load(txtPath);
        return new TxtPreview(book.PreviewSummary(), RowsOf(book), book.Suspects);
    }

    /// <summary>「預覽章節」按鈕可按：佇列中恰好選取一個 TXT，且沒有轉換進行中。</summary>
    public static bool CanOpen(IReadOnlyCollection<string> selectedPaths, bool converting) =>
        !converting && selectedPaths.Count == 1 && TxtBook.IsTxt(selectedPaths.First());

    private static List<TxtPreviewRow> RowsOf(TxtBook book)
    {
        var rows = new List<TxtPreviewRow>();
        if (book.Introduction.Count > 0)
            rows.Add(new TxtPreviewRow(TxtEpubWriter.IntroductionTitle, null, CharCountDetail(book.Introduction), false));
        // 卷的章數照目錄的層級算（規格 §4.4）
        foreach (var (entry, children) in TxtEpubWriter.GroupByVolume(book.Chapters, c => c.IsVolume))
        {
            rows.Add(RowOf(entry, entry.IsVolume ? $"{children.Count:N0} 章" : CharCountDetail(entry.Paragraphs)));
            rows.AddRange(children.Select(c => RowOf(c, CharCountDetail(c.Paragraphs))));
        }
        return rows;
    }

    private static TxtPreviewRow RowOf(TxtChapter chapter, string detail) =>
        new(chapter.Title, chapter.LineNumber, detail, chapter.IsVolume);

    private static string CharCountDetail(IEnumerable<string> paragraphs) =>
        $"{paragraphs.Sum(ChapterSplitter.CharCount):N0} 字";
}
