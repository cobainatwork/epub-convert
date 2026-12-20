using System.Text;
using System.Xml;

namespace EpubVerticalConverter.Core.Txt;

/// <summary>
/// 一卷、一章或一段：標題、在 TXT 中的行號（從 1 起算；長度分段為該段第一行），與其下的段落（每段一行，已去掉首尾空白）。
/// <see cref="IsVolume"/> 為卷標題，其段落是卷標題與下一個標題之間的文字。
/// </summary>
public sealed record TxtChapter(string Title, IReadOnlyList<string> Paragraphs, int LineNumber = 0, bool IsVolume = false);

/// <summary>
/// 讀進來並完成章節切分的 TXT。<see cref="Introduction"/> 是第一個卷或章標題之前、要印在簡介頁的段落
/// （書名行與作者行已拿掉）。<see cref="Author"/> 找不到時是空字串。
/// <see cref="Chapters"/> 依閱讀順序列出卷、章（或找不到標題時的長度分段，見 <see cref="SplitByLength"/>）；
/// <see cref="Suspects"/> 是疑似標題（當成內文輸出）。轉換與章節預覽都由 <see cref="Load"/> 取得同一份切分結果。
/// </summary>
public sealed record TxtBook(
    string Title, string Author, IReadOnlyList<string> Introduction, IReadOnlyList<TxtChapter> Chapters,
    IReadOnlyList<SuspectedHeading> Suspects, bool SplitByLength)
{
    private const long MaxFileBytes = 200L * 1024 * 1024;
    // 每卷、每章、每段一個檔案；EPUB 處理上限是 10,000 個檔案，留空間給目錄、樣式、字型等
    private const int MaxChapters = 9_000;

    /// <summary>副檔名為 .txt（不分大小寫）的來源檔當 TXT 處理，其餘當 EPUB。</summary>
    public static bool IsTxt(string path) =>
        Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase);

    /// <exception cref="InvalidDataException">編碼不支援、沒有文字，或超過大小、章數上限。</exception>
    public static TxtBook Load(string txtPath)
    {
        if (new FileInfo(txtPath).Length > MaxFileBytes)
            throw new InvalidDataException("TXT 檔案超過 200 MB，不予處理。");

        // 章節切分要看縮排與空行，所以交給它的是未去空白、含空行的原始行
        var lines = ReadLines(txtPath).Select(WithoutXmlDisallowedChars).ToList();
        var (introduction, chapters, suspects, splitByLength) = ChapterSplitter.Split(lines);

        if (introduction.Count == 0 && chapters.Count == 0)
            throw new InvalidDataException("TXT 檔案沒有文字（空檔或只有空白）。");
        if (chapters.Count > MaxChapters)
            throw new InvalidDataException($"偵測到 {chapters.Count:N0} 個卷、章或段，超過上限 {MaxChapters:N0} 個，不予處理。");
        // 沒有章節標題（改為長度分段）時 introduction 是空的，整本都是正文，不從中找書名行與作者行
        var (title, author, introductionPage) = TxtBookInfo.Of(txtPath, introduction);
        return new TxtBook(title, author, introductionPage, chapters, suspects, splitByLength);
    }

    /// <summary>記錄區的章節切分摘要（規格 §2.4）。</summary>
    public string SplitSummary()
    {
        if (SplitByLength)
            return $"沒有找到章節標題，改為每 {ChapterSplitter.SegmentLength:N0} 字分一段";
        return Suspects.Count > 0
            ? $"偵測到 {ChapterCounts()}（疑似標題 {Suspects.Count:N0} 行未採用，可用『預覽章節』查看）"
            : $"偵測到 {ChapterCounts()}";
    }

    /// <summary>章節預覽的摘要（規格 §2.3）。</summary>
    public string PreviewSummary() => SplitByLength
        ? $"沒有找到章節標題，將每 {ChapterSplitter.SegmentLength:N0} 字分一段，共 {Chapters.Count:N0} 段"
        : $"偵測到 {ChapterCounts()}，疑似標題 {Suspects.Count:N0} 行";

    // 沒有卷時只寫章數，不寫「0 卷」
    private string ChapterCounts()
    {
        var volumes = Chapters.Count(c => c.IsVolume);
        return volumes > 0 ? $"{volumes:N0} 卷、{Chapters.Count - volumes:N0} 章" : $"{Chapters.Count:N0} 章";
    }

    /// <summary>
    /// 刪掉 XML 1.0 不允許的字元（控制字元、U+FFFE／U+FFFF）：網路 TXT 常夾帶，留著會讓書不是合法 XML。
    /// 落單的代理字元在解碼時已被丟掉（<see cref="TxtEncoding"/>），不會走到這裡。
    /// </summary>
    private static string WithoutXmlDisallowedChars(string line)
    {
        var kept = new StringBuilder(line.Length);
        for (var i = 0; i < line.Length; i++)
        {
            if (char.IsSurrogatePair(line, i))
                kept.Append(line, i++, 2);
            else if (XmlConvert.IsXmlChar(line[i]))
                kept.Append(line[i]);
        }
        return kept.ToString();
    }

    /// <summary>自動判斷編碼後逐行讀出。CRLF、CR、LF 都算換行。</summary>
    /// <exception cref="InvalidDataException">無法判斷文字編碼：寧可失敗，也不產出亂碼書。</exception>
    private static List<string> ReadLines(string txtPath)
    {
        using var reader = new StringReader(TxtEncoding.Decode(File.ReadAllBytes(txtPath)));
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
            lines.Add(line);
        return lines;
    }
}
