using System.Text;
using System.Xml;

namespace EpubVerticalConverter.Core.Txt;

/// <summary>
/// 一個章節或一段：標題、在 TXT 中的行號（從 1 起算；長度分段為該段第一行），與其下的段落（每段一行，已去掉首尾空白）。
/// <see cref="Level"/> 是層級（第 1 層最上層；具名式標題與長度分段在最下層）。
/// <see cref="IsUpper"/> 為上層章節（有扉頁），其段落是它與下一個標題之間的文字。
/// <see cref="Unit"/> 是單位（「卷」「章」「Chapter」…）；具名式標題與長度分段為 null。
/// <see cref="Number"/> 是切分時標題原文的編號；具名式標題與長度分段為 null。
/// </summary>
public sealed record TxtChapter(
    string Title, IReadOnlyList<string> Paragraphs, int LineNumber = 0, int Level = 1, bool IsUpper = false, string? Unit = null,
    ChapterNumber? Number = null);

/// <summary>
/// 目錄的一項（見 <see cref="TxtBook.TableOfContents"/>）：簡介頁的 <see cref="Chapter"/> 為 null。
/// <see cref="Children"/> 是掛在它底下的項目，只有上層章節才可能有。
/// </summary>
public sealed record TocEntry(string Title, IReadOnlyList<string> Paragraphs, TxtChapter? Chapter, IReadOnlyList<TocEntry> Children);

/// <summary>
/// 章節的編號（章節編修規格 §5.2）。<see cref="Sequence"/> 是所屬編號序列一段的代號（該段第一個標題的行號），
/// 同一層在已採用的上層章節後重編時開新的一段；<see cref="Part"/> 是同號上下章的「上」「中」「下」「續」，沒有時為 null。
/// 三者都相同的章節即編號重複。都在切分時記下，所以改標題、刪除上層章節不影響比對。
/// </summary>
public sealed record ChapterNumber(int Sequence, int Value, string? Part);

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
    /// <summary>章節設定檔的套用結果。</summary>
    public ChapterEditOutcome Edits { get; init; } = ChapterEditOutcome.None;

    /// <summary>偵測到的單位、數量與目前層級（層級調整用，章節編修規格 §5.3）。</summary>
    public IReadOnlyList<ChapterUnit> Units { get; init; } = [];

    /// <summary>
    /// 單位不到 2 個（只有一個單位、只有具名式標題）時沒有可調的組合（§4.2）；沒有章節（含全部刪除後）時不提供（§1.4）。
    /// </summary>
    public bool CanAdjustLevels => !SplitByLength && Units.Count >= 2;

    /// <summary>簡介頁在目錄中的名稱，章節預覽也用這個名稱。</summary>
    internal const string IntroductionTitle = "簡介";

    /// <summary>
    /// 目錄：簡介頁（有的話，固定在最外層第一個）與章節依閱讀順序排成的樹；電子書的目錄與章節預覽的清單都照它排。
    /// 掛法（章節編修規格 §7）：每個章節掛在它之前最近一個層級較高（數字較小）的上層章節之下，前面沒有時放在最外層。
    /// 在樹中的深度決定標題元素與清單縮排，不一定等於章節的層級（例如第一卷之前的序章在最外層）。
    /// 每次取用時由簡介頁與章節推得，不存起來：換掉章節的 TXT 書自然得到新的目錄。
    /// </summary>
    public IReadOnlyList<TocEntry> TableOfContents
    {
        get
        {
            var roots = new List<TocEntry>();
            if (Introduction.Count > 0) roots.Add(new TocEntry(IntroductionTitle, Introduction, Chapter: null, []));
            var open = new Stack<(int Level, List<TocEntry> Children)>();
            foreach (var chapter in Chapters)
            {
                while (open.Count > 0 && open.Peek().Level >= chapter.Level)
                    open.Pop();
                var children = new List<TocEntry>();
                (open.Count > 0 ? open.Peek().Children : roots).Add(new TocEntry(chapter.Title, chapter.Paragraphs, chapter, children));
                if (chapter.IsUpper)
                    open.Push((chapter.Level, children));
            }
            return roots;
        }
    }

    private const long MaxFileBytes = 200L * 1024 * 1024;
    // 每卷、每章、每段一個檔案；EPUB 處理上限是 10,000 個檔案，留空間給目錄、樣式、字型等
    private const int MaxChapters = 9_000;

    /// <summary>副檔名為 .txt（不分大小寫）的來源檔當 TXT 處理，其餘當 EPUB。</summary>
    public static bool IsTxt(string path) =>
        Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase);

    /// <exception cref="InvalidDataException">編碼不支援、沒有文字，或超過大小、章數上限。</exception>
    public static TxtBook Load(string txtPath) => From(txtPath, ReadLines(txtPath), ChapterSettings.Read(txtPath));

    /// <summary>
    /// 由已讀好的 TXT 行與章節設定檔內容組成 TXT 書。結果永遠由「TXT → 切分 → 套用編修」重新計算（章節編修規格 §8），
    /// 轉換（<see cref="Load"/>）與章節預覽的章節編修都走這裡，所以兩者看到的一定相同。
    /// </summary>
    /// <exception cref="InvalidDataException">沒有文字，或超過章數上限。</exception>
    internal static TxtBook From(string txtPath, IReadOnlyList<string> lines, ChapterSettingsContent settings)
    {
        var split = ChapterSplitter.Split(lines, settings.Edits, settings.Levels);
        var (introduction, chapters, suspects, splitByLength) = split;

        if (introduction.Count == 0 && chapters.Count == 0)
            throw new InvalidDataException("TXT 檔案沒有文字（空檔或只有空白）。");
        if (chapters.Count > MaxChapters)
            throw new InvalidDataException($"偵測到 {chapters.Count:N0} 個章節或段，超過上限 {MaxChapters:N0} 個，不予處理。");
        // 沒有章節標題（改為長度分段）時 introduction 是空的，整本都是正文，不從中找書名行與作者行
        var (title, author, introductionPage) = TxtBookInfo.Of(txtPath, introduction);
        introductionPage.AddRange(split.DeletedBeforeFirst);
        return new TxtBook(title, author, introductionPage, chapters, suspects, splitByLength)
        {
            Edits = split.Edits with { Unreadable = settings.Unreadable },
            Units = split.Units,
        };
    }

    /// <summary>記錄區的章節切分摘要（章節編修規格 §5.4）：帶出問題數，沒有問題時不寫括號。</summary>
    /// <param name="shortThreshold">過短門檻，見 <see cref="ChapterIssues.Of"/>。</param>
    public string SplitSummary(int shortThreshold)
    {
        var issues = ChapterIssues.Of(this, shortThreshold);
        var counts = new List<string>();
        if (issues.TooShort.Count > 0) counts.Add($"過短 {issues.TooShort.Count:N0} 章");
        if (issues.Duplicates.Count > 0) counts.Add($"編號重複 {issues.Duplicates.Count:N0} 章");
        if (Suspects.Count > 0) counts.Add($"疑似標題 {Suspects.Count:N0} 行");
        var split = SplitByLength
            ? $"{NoChaptersReason}，改為每 {ChapterSplitter.SegmentLength:N0} 字分一段"
            : $"偵測到 {ChapterCounts()}";
        return counts.Count > 0 ? $"{split}（{string.Join("、", counts)}，可用『預覽章節』查看）" : split;
    }

    /// <summary>
    /// 記錄區另起的章節設定檔套用結果（章節編修規格 §5.4）；沒有設定檔時沒有。
    /// 層級調整算一筆，寫「（含層級調整）」；單位組合變動時另起一行提示已改用自動判斷。
    /// </summary>
    public IEnumerable<string> EditSummary()
    {
        if (Edits.Unreadable)
        {
            yield return ChapterSettings.UnreadableNotice;
            yield break;
        }
        if (Edits.LevelsUnmatched) yield return ChapterSettings.LevelsUnmatchedNotice;
        var applied = Edits.Applied + (Edits.LevelsApplied ? 1 : 0);
        if (applied == 0 && Edits.Unmatched.Count == 0) yield break;
        var summary = $"套用章節編修 {applied:N0} 筆{(Edits.LevelsApplied ? "（含層級調整）" : "")}";
        yield return Edits.Unmatched.Count == 0 ? summary : $"{summary}，{Edits.Unmatched.Count:N0} 筆對不上 TXT，已略過";
    }

    /// <summary>章節預覽的摘要（章節編修規格 §4.2）；疑似標題的行數在篩選鈕上。</summary>
    public string PreviewSummary() => SplitByLength
        ? $"{NoChaptersReason}，將每 {ChapterSplitter.SegmentLength:N0} 字分一段，共 {Chapters.Count:N0} 段"
        : $"偵測到 {ChapterCounts()}";

    private string NoChaptersReason => Edits.NoChaptersLeft ?"章節編修後沒有章節" : "沒有找到章節標題";

    /// <summary>
    /// 章節編修規格 §4.2：依層級由上而下列出各層的數量，以該層最常見的單位命名（例如「3 部、14 卷、1,463 章」）。
    /// 具名式標題算在最下層；某一層只有具名式標題時稱為「章」。
    /// </summary>
    private string ChapterCounts() => string.Join("、", Chapters.GroupBy(c => c.Level).OrderBy(g => g.Key)
        .Select(level => $"{level.Count():N0} {LevelName(level)}"));

    /// <summary>一群章節的稱呼：其中最常見的單位；沒有單位（只有具名式標題）時為「章」。</summary>
    internal static string LevelName(IEnumerable<TxtChapter> chapters) =>
        chapters.Where(c => c.Unit is not null).GroupBy(c => c.Unit!).MaxBy(g => g.Count()) is { } most
            ? ChapterSplitter.DisplayName(most.Key) : "章";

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

    /// <summary>
    /// 自動判斷編碼後逐行讀出，已刪掉 XML 不允許的字元。CRLF、CR、LF 都算換行。
    /// 章節切分要看縮排與空行，所以是未去空白、含空行的原始行。
    /// </summary>
    /// <exception cref="InvalidDataException">超過 200 MB，或無法判斷文字編碼：寧可失敗，也不產出亂碼書。</exception>
    internal static List<string> ReadLines(string txtPath)
    {
        if (new FileInfo(txtPath).Length > MaxFileBytes)
            throw new InvalidDataException("TXT 檔案超過 200 MB，不予處理。");
        using var reader = new StringReader(TxtEncoding.Decode(File.ReadAllBytes(txtPath)));
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
            lines.Add(WithoutXmlDisallowedChars(line));
        return lines;
    }
}
