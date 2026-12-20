using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace EpubVerticalConverter.Core.Txt;

/// <summary>一章：章節標題與其下的段落（每段一行，已去掉首尾空白）。</summary>
public sealed record TxtChapter(string Title, IReadOnlyList<string> Paragraphs);

/// <summary>
/// 讀進來並完成章節切分的 TXT。<see cref="Preface"/> 是第一個章節標題之前、要印在簡介頁的段落
/// （書名行與作者行已拿掉）。<see cref="Author"/> 找不到時是空字串。
/// 轉換與章節預覽都由 <see cref="Load"/> 取得同一份切分結果。
/// </summary>
public sealed record TxtBook(string Title, string Author, IReadOnlyList<string> Preface, IReadOnlyList<TxtChapter> Chapters)
{
    // 行首（允許前導空白）為「第＋數字＋章級單位」；含簡體寫法，因為比對的是轉換前的原文
    private static readonly Regex ChapterHeading =
        new(@"^\s*第[0-9０-９零〇一二三四五六七八九十百千萬万兩两廿卅]+[章回節节話话折幕]", RegexOptions.Compiled);

    private const long MaxFileBytes = 200L * 1024 * 1024;
    // 每章一個檔案；EPUB 處理上限是 10,000 個檔案，留空間給目錄、樣式、字型等
    private const int MaxChapters = 9_000;

    /// <exception cref="InvalidDataException">編碼不支援、沒有文字，或超過大小、章數上限。</exception>
    public static TxtBook Load(string txtPath)
    {
        if (new FileInfo(txtPath).Length > MaxFileBytes)
            throw new InvalidDataException("TXT 檔案超過 200 MB，不予處理。");

        var paragraphs = ReadLines(txtPath).Select(line => WithoutXmlDisallowedChars(line).Trim()).Where(p => p.Length > 0);
        var (preface, chapters) = SplitIntoChapters(paragraphs);

        if (preface.Count == 0 && chapters.Count == 0)
            throw new InvalidDataException("TXT 檔案沒有文字（空檔或只有空白）。");
        if (chapters.Count > MaxChapters)
            throw new InvalidDataException($"偵測到 {chapters.Count:N0} 章，超過上限 {MaxChapters:N0} 章，不予處理。");
        // 沒有章節標題時整本都是正文，不從中找書名行與作者行
        var hasChapters = chapters.Count > 0;
        var (title, author, introduction) = TxtBookInfo.Of(txtPath, hasChapters ? preface : []);
        return new TxtBook(title, author, hasChapters ? introduction : preface, chapters);
    }

    /// <summary>每個符合章節標題寫法的段落開始新的一章；第一個標題之前的段落歸入 preface。</summary>
    private static (List<string> Preface, List<TxtChapter> Chapters) SplitIntoChapters(IEnumerable<string> paragraphs)
    {
        // shortcut: 只看行首寫法，不比對編號與版面；精準切章（#7）、卷（#8）接手後取代這裡
        var preface = new List<string>();
        var chapters = new List<TxtChapter>();
        var current = preface;
        foreach (var paragraph in paragraphs)
        {
            if (ChapterHeading.IsMatch(paragraph))
            {
                current = [];
                chapters.Add(new TxtChapter(paragraph, current));
            }
            else
            {
                current.Add(paragraph);
            }
        }
        return (preface, chapters);
    }

    /// <summary>
    /// 刪掉 XML 1.0 不允許的字元（控制字元、U+FFFE／U+FFFF）：網路 TXT 常夾帶，留著會讓書不是合法 XML。
    /// 落單的代理字元在解碼時已被換成 U+FFFD，不會走到這裡。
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

    /// <summary>依 BOM 讀 UTF-8 或 UTF-16，沒有 BOM 時當成 UTF-8。CRLF、CR、LF 都算換行。</summary>
    /// <exception cref="InvalidDataException">不是這幾種編碼：寧可失敗，也不產出亂碼書。</exception>
    private static List<string> ReadLines(string txtPath)
    {
        // shortcut: 只認 UTF-8 與帶 BOM 的 UTF-16，GB18030、Big5、無 BOM 的 UTF-16 留待編碼自動判斷（#6）
        using var reader = new StreamReader(txtPath, new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true);
        var lines = new List<string>();
        try
        {
            while (reader.ReadLine() is { } line)
                lines.Add(line);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException("無法判斷文字編碼：目前只支援 UTF-8，以及帶 BOM 的 UTF-16。");
        }
        return lines;
    }
}
