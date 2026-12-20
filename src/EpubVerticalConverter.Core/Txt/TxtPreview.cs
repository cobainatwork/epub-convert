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
        !converting && selectedPaths.Count == 1
        && Path.GetExtension(selectedPaths.First()).Equals(".txt", StringComparison.OrdinalIgnoreCase);

    private static List<TxtPreviewRow> RowsOf(TxtBook book)
    {
        var rows = new List<TxtPreviewRow>();
        if (book.Preface.Count > 0)
            rows.Add(new TxtPreviewRow(TxtEpubWriter.PrefaceTitle, null, CharCountDetail(book.Preface), false));
        for (var i = 0; i < book.Chapters.Count; i++)
        {
            var chapter = book.Chapters[i];
            var detail = chapter.IsVolume ? $"{ChaptersInVolume(book.Chapters, i):N0} 章" : CharCountDetail(chapter.Paragraphs);
            rows.Add(new TxtPreviewRow(chapter.Title, chapter.LineNumber, detail, chapter.IsVolume));
        }
        return rows;
    }

    // 卷之後到下一卷之前的章都屬於這一卷，與目錄的層級相同（規格 §4.4）
    private static int ChaptersInVolume(IReadOnlyList<TxtChapter> chapters, int volumeIndex) =>
        chapters.Skip(volumeIndex + 1).TakeWhile(c => !c.IsVolume).Count();

    private static string CharCountDetail(IEnumerable<string> paragraphs) =>
        $"{paragraphs.Sum(ChapterSplitter.CharCount):N0} 字";
}
