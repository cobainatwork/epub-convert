namespace EpubVerticalConverter.Core.Txt;

/// <summary>
/// 左側分組導覽的一組（章節編修規格 §4.3）。<see cref="FirstLine"/> 是組內第一個章節或段的行號；
/// <see cref="Detail"/> 是組內最下層章節數（沒有章節的書為段數），例如「105 章」。
/// </summary>
public sealed record PreviewGroup(string Name, int FirstLine, string Detail);

/// <summary>下方的內容預覽（§4.5）。<see cref="Info"/> 例如「第 1,204 行・120 字」。</summary>
public sealed record PreviewContent(string Title, string Info, IReadOnlyList<string> Paragraphs);

/// <summary>篩選或搜尋時清單中的組名列（§4.3）。<see cref="Group"/> 是在 <see cref="TxtPreviewBrowser.Groups"/> 中的位置。</summary>
public sealed record PreviewGroupHeading(string Title, int Group)
{
    // 與章節列、疑似標題列同名的欄位，清單的欄位繫結才不必分型別：組名寫在標題欄（或該行文字欄）、粗體、不縮排、沒有色條
    public string Text => Title;
    public bool IsUpper => true;
    public int Depth => 0;
    public string Problem => "";
}

/// <summary>§4.2 的篩選鈕（「已編修」另見編修功能）。</summary>
public enum PreviewFilter { All, TooShort, Duplicate, Suspect }

/// <summary>
/// 右側清單的內容。<see cref="Items"/> 是 <see cref="TxtPreviewRow"/>，「疑似標題」篩選時是 <see cref="SuspectedHeading"/>；
/// 篩選或搜尋時跨全書並夾有 <see cref="PreviewGroupHeading"/>。<see cref="Counts"/> 是每組的符合數，
/// 「全部」且沒有搜尋時是每組有問題的章節數。
/// </summary>
public sealed record PreviewListing(IReadOnlyList<object> Items, IReadOnlyList<int> Counts)
{
    internal Dictionary<int, int> Starts { get; init; } = [];

    /// <summary>
    /// 點左側一組時要捲動到的位置：該組的組名列，或該組第 1 層章節本身符合時的那一列；沒有符合項目或不分組列出時為 null。
    /// </summary>
    public int? IndexOfGroup(int group) => Starts.TryGetValue(group, out var index) ? index : null;
}

/// <summary>
/// 章節預覽視窗的內容（章節編修規格 §4）：分組、篩選、搜尋與內容預覽。視窗只負責顯示與操作。
/// </summary>
public sealed class TxtPreviewBrowser
{
    private const int GroupSize = 100;
    private const int ContentParagraphs = 30;
    private readonly TxtBook _book;
    private readonly ChapterIssues _issues;
    // 簡介不在清單中，在左側另列（§4.3）；所以每一列都有行號，下面的 LineNumber! 不會是 null
    private readonly List<TxtPreviewRow> _rows;
    private readonly Dictionary<int, TxtChapter> _chapterAt;

    private TxtPreviewBrowser(TxtBook book, int shortThreshold)
    {
        _book = book;
        _issues = ChapterIssues.Of(book, shortThreshold);
        _rows = TxtPreview.Of(book, shortThreshold).Rows.Where(r => r.LineNumber is not null).ToList();
        _chapterAt = book.Chapters.ToDictionary(c => c.LineNumber);
        Groups = GroupsOf(book);
    }

    /// <exception cref="InvalidDataException">與轉換時相同：編碼不支援、沒有文字，或超過上限。</exception>
    public static TxtPreviewBrowser Load(string txtPath, int shortThreshold) => new(TxtBook.Load(txtPath), shortThreshold);

    public IReadOnlyList<PreviewGroup> Groups { get; }

    /// <summary>§4.2 的摘要，例如「偵測到 14 卷、1,463 章」。</summary>
    public string Summary => _book.PreviewSummary();

    /// <summary>§4.2：「層級：卷 ＞ 章」；一層「層級：章（一層）」；沒有章節時為 null。</summary>
    public string? LevelText
    {
        get
        {
            if (_book.SplitByLength) return null;
            var names = _book.Chapters.GroupBy(c => c.Level).OrderBy(g => g.Key).Select(TxtBook.LevelName).ToList();
            return names.Count == 1 ? $"層級：{names[0]}（一層）" : $"層級：{string.Join(" ＞ ", names)}";
        }
    }

    /// <summary>篩選鈕上的數量：「全部」是最下層章節（沒有章節時為段）數，其餘是符合的章節或行數。</summary>
    public int CountOf(PreviewFilter filter) => filter switch
    {
        PreviewFilter.TooShort => _issues.TooShort.Count,
        PreviewFilter.Duplicate => _issues.Duplicates.Count,
        PreviewFilter.Suspect => _book.Suspects.Count,
        _ => _book.Chapters.Count(c => !c.IsUpper),
    };

    /// <summary>以新的過短門檻重新標示（§4.2），不重新讀取 TXT。</summary>
    public TxtPreviewBrowser WithThreshold(int shortThreshold) => new(_book, shortThreshold);

    /// <summary>點「簡介」時的內容預覽：簡介頁全文。沒有簡介頁時為 null，左側不列「簡介」。</summary>
    public PreviewContent? Introduction => _book.Introduction.Count == 0 ? null
        : new PreviewContent(TxtEpubWriter.IntroductionTitle,
            $"{_book.Introduction.Sum(ChapterSplitter.CharCount):N0} 字", _book.Introduction);

    /// <summary>§4.5：標題、行號、字數（上層章節為所含章節數），與內文開頭最多 30 段。</summary>
    public PreviewContent ContentOf(TxtPreviewRow row)
    {
        var line = row.LineNumber!.Value;
        var paragraphs = _chapterAt[line].Paragraphs;
        return new PreviewContent(row.Title, $"第 {line:N0} 行・{row.Detail}",
            paragraphs.Count == 0 ? ["（沒有內文）"] : paragraphs.Take(ContentParagraphs).ToList());
    }

    /// <summary>
    /// §4.3、§4.4：「全部」且搜尋框空白時只列 <paramref name="group"/>；否則跨全書列出符合的項目，依分組加上組名列。
    /// </summary>
    public PreviewListing List(PreviewFilter filter, string search, int group)
    {
        search = search.Trim();
        return filter == PreviewFilter.All && search.Length == 0 ? ListGroup(group) : ListAcrossBook(filter, search);
    }

    /// <summary>行號所屬的分組（在 <see cref="Groups"/> 中的位置）；在第一組之前的行（簡介中的疑似標題）歸第一組。</summary>
    public int GroupOf(int line) => IndexOf(Groups, line);

    private PreviewListing ListGroup(int group)
    {
        var problems = new int[Groups.Count];
        foreach (var row in _rows.Where(r => r.Problem.Length > 0))
            problems[GroupOf(row.LineNumber!.Value)]++;
        return new PreviewListing(_rows.Where(r => GroupOf(r.LineNumber!.Value) == group).ToList<object>(), problems);
    }

    private PreviewListing ListAcrossBook(PreviewFilter filter, string search)
    {
        var matches = filter == PreviewFilter.Suspect
            ? _book.Suspects.Where(s => s.Text.Contains(search, StringComparison.OrdinalIgnoreCase))
                .Select(s => ((object)s, s.LineNumber))
            : _rows.Where(r => Passes(r, filter) && Matches(r, search)).Select(r => ((object)r, r.LineNumber!.Value));
        var counts = new int[Groups.Count];
        var items = new List<object>();
        var starts = new Dictionary<int, int>();
        foreach (var (item, line) in matches)
        {
            var at = GroupOf(line);
            if (starts.TryAdd(at, items.Count) && !IsGroupChapter(item, at))
                items.Add(new PreviewGroupHeading(Groups[at].Name, at));
            items.Add(item);
            counts[at]++;
        }
        return new PreviewListing(items, counts) { Starts = starts };
    }

    /// <summary>多層的書中，組的第 1 層章節列本身就是組名，不再重複加組名列。</summary>
    private bool IsGroupChapter(object item, int group) =>
        item is TxtPreviewRow { IsUpper: true } row && row.LineNumber == Groups[group].FirstLine;

    private bool Passes(TxtPreviewRow row, PreviewFilter filter) => filter switch
    {
        PreviewFilter.TooShort => _issues.TooShort.Contains(row.LineNumber!.Value),
        PreviewFilter.Duplicate => _issues.Duplicates.ContainsKey(row.LineNumber!.Value),
        _ => true,
    };

    /// <summary>§4.4：標題含搜尋文字；輸入數字時另外比對標題中的編號（各種單位與 Chapter N）。</summary>
    private bool Matches(TxtPreviewRow row, string search) =>
        row.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
        || (search.Length is > 0 and <= 9 && search.All(char.IsDigit)
            && _chapterAt[row.LineNumber!.Value].Number?.Value == ChineseNumber.Parse(search));

    /// <summary>
    /// §4.3：兩層以上每個第 1 層章節一組，之前的章節自成「（第一個○之前）」；一層每 100 個章節一組；沒有章節每 100 段一組。
    /// </summary>
    private static List<PreviewGroup> GroupsOf(TxtBook book)
    {
        var chapters = book.Chapters;
        var lowestName = book.SplitByLength ? "段" : TxtBook.LevelName(chapters.Where(c => !c.IsUpper));
        List<(string Name, int FirstLine)> starts;
        if (chapters.Any(c => c.IsUpper))
        {
            var tops = chapters.Where(c => c.IsUpper && c.Level == 1).ToList();
            starts = tops.Select(c => (c.Title, c.LineNumber)).ToList();
            if (chapters[0] is { IsUpper: false } or { Level: > 1 })
                starts.Insert(0, ($"（第一{TxtBook.LevelName(tops)}之前）", chapters[0].LineNumber));
        }
        else
        {
            starts = chapters.Chunk(GroupSize).Select((chunk, i) =>
                ($"第 {i * GroupSize + 1:N0}–{i * GroupSize + chunk.Length:N0} {lowestName}", chunk[0].LineNumber)).ToList();
        }

        var groups = starts.Select(s => new PreviewGroup(s.Name, s.FirstLine, "")).ToList();
        var counts = new int[groups.Count];
        foreach (var chapter in chapters.Where(c => !c.IsUpper))
            counts[IndexOf(groups, chapter.LineNumber)]++;
        return groups.Select((g, i) => g with { Detail = $"{counts[i]:N0} {lowestName}" }).ToList();
    }

    private static int IndexOf(IReadOnlyList<PreviewGroup> groups, int line)
    {
        var index = 0;
        while (index + 1 < groups.Count && groups[index + 1].FirstLine <= line)
            index++;
        return index;
    }
}
