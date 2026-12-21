namespace EpubVerticalConverter.Core.Txt;

/// <summary>
/// 章節預覽清單的一列：章節或段。<see cref="LineNumber"/> 是標題在 TXT 中的行號；
/// <see cref="Detail"/> 對上層章節是其下最下層章節的數量，其餘是字數（不含標題與空白字元）。
/// <see cref="Level"/> 是在目錄中的深度（最外層為 1），與電子書的標題元素一致。<see cref="Problem"/> 是問題欄的文字（章節編修規格 §4.4），沒有問題時為空字串。
/// </summary>
public sealed record TxtPreviewRow(string Title, int? LineNumber, string Detail, bool IsUpper, int Level, string Problem = "");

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
    public int Level => 1;
    public string Problem => "";
}

/// <summary>編修或還原後由 TXT 重新計算的內容；<see cref="Notice"/> 是要提示的話（原檔讀不了、已備份 .bak），沒有時為 null。</summary>
public sealed record PreviewEdited(TxtPreviewBrowser Browser, string? Notice);

/// <summary>§4.2 的篩選鈕。</summary>
public enum PreviewFilter { All, TooShort, Duplicate, Suspect, Edited }

/// <summary>
/// 「已編修」中的一筆（§4.6）。<see cref="Line"/> 是標題在目前 TXT 中的行號；對不上 TXT 時為 null，顯示記錄時的行號。
/// </summary>
public sealed record EditedRow(ChapterEdit Edit, int? Line)
{
    public bool Unmatched => Line is null;
    public string ActionText => Edit.Action == ChapterEditAction.Rename ? "改標題" : "刪除";
    /// <summary>原標題；與組名列同名，組名寫在同一欄。</summary>
    public string Text => Edit.Original;
    public string Change => Edit.NewTitle ?? "";
    public string LineText => $"第 {Line ?? Edit.LineNumber:N0} 行";
    public string Status => Unmatched ? "對不上，已略過" : "";
    /// <summary>對不上的只能移除這一筆。</summary>
    public string RestoreText => Unmatched ? "移除" : "還原";
}

/// <summary>
/// 「已編修」最上方的層級調整（§4.6）：原標題欄是單位名稱，新標題欄是各單位的新層級。欄位與 <see cref="EditedRow"/> 同名，清單共用欄位繫結。
/// </summary>
public sealed record LevelEditRow(IReadOnlyDictionary<string, int> Levels, bool Unmatched)
{
    public string ActionText => "層級調整";
    public string Text => string.Join("、", Levels.Keys);
    public string Change => string.Join("、", Levels.OrderBy(l => l.Value).Select(l => $"{l.Key} 第 {l.Value} 層"));
    public string LineText => "";
    public string Status => Unmatched ? "對不上，已略過" : "";
    public string RestoreText => Unmatched ? "移除" : "還原";
}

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
    /// <summary>「已編修」中對不上 TXT 的編修的組名列：不屬於 <see cref="Groups"/> 的任何一組。</summary>
    public const int UnmatchedGroup = -1;
    private readonly ChapterEditSession _session;
    private readonly int _shortThreshold;
    private readonly TxtBook _book;
    private readonly ChapterIssues _issues;
    // 簡介不在清單中，在左側另列（§4.3）；所以每一列都有行號，下面的 LineNumber! 不會是 null
    private readonly List<TxtPreviewRow> _rows;
    private readonly Dictionary<int, TxtChapter> _chapterAt;

    private TxtPreviewBrowser(ChapterEditSession session, int shortThreshold)
    {
        _session = session;
        var book = session.Book;
        _shortThreshold = shortThreshold;
        _book = book;
        _issues = ChapterIssues.Of(book, shortThreshold);
        _rows = RowsOf(book, _issues);
        _chapterAt = book.Chapters.ToDictionary(c => c.LineNumber);
        Groups = GroupsOf(book);
    }

    /// <exception cref="InvalidDataException">與轉換時相同：編碼不支援、沒有文字，或超過上限。</exception>
    public static TxtPreviewBrowser Load(string txtPath, int shortThreshold) => new(ChapterEditSession.Open(txtPath), shortThreshold);

    /// <summary>「預覽章節」按鈕可按：佇列中恰好選取一個 TXT，且沒有轉換進行中。</summary>
    public static bool CanOpen(IReadOnlyCollection<string> selectedPaths, bool converting) =>
        !converting && selectedPaths.Count == 1 && TxtBook.IsTxt(selectedPaths.First());

    /// <summary>
    /// 清單的每一列：照目錄（<see cref="TxtBook.TableOfContents"/>）攤平，在目錄中的深度就是縮排層級，所以與電子書的目錄一致。
    /// 簡介頁不在清單中，在左側另列（§4.3）。上層章節的章數照目錄的巢狀算（§7），以最下層的單位稱呼。
    /// </summary>
    private static List<TxtPreviewRow> RowsOf(TxtBook book, ChapterIssues issues)
    {
        var rows = new List<TxtPreviewRow>();
        var lowestName = TxtBook.LevelName(book.Chapters.Where(c => !c.IsUpper));
        AddRows(book.TableOfContents, 1);
        return rows;

        void AddRows(IReadOnlyList<TocEntry> entries, int depth)
        {
            foreach (var entry in entries)
            {
                if (entry.Chapter is not { } chapter) continue;   // 簡介頁
                var detail = chapter.IsUpper
                    ? $"{LowestUnder(entry.Children):N0} {lowestName}"
                    : CharCountDetail(chapter.Paragraphs);
                rows.Add(new TxtPreviewRow(chapter.Title, chapter.LineNumber, detail, chapter.IsUpper, depth, ProblemOf(chapter.LineNumber, issues, book.Edits)));
                AddRows(entry.Children, depth + 1);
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

    private static int LowestUnder(IReadOnlyList<TocEntry> entries) =>
        entries.Sum(e => (e.Chapter!.IsUpper ? 0 : 1) + LowestUnder(e.Children));

    private static string CharCountDetail(IEnumerable<string> paragraphs) =>
        $"{paragraphs.Sum(ChapterSplitter.CharCount):N0} 字";

    // 以下編修與還原都立即寫入章節設定檔，再由 TXT 重新計算（§8 不變量），回傳 PreviewEdited。
    // 寫入失敗丟 IOException「無法儲存章節設定檔：<原因>」，編修不生效。

    /// <summary>§6.1 改標題。</summary>
    /// <exception cref="ArgumentException">新標題空白。</exception>
    public PreviewEdited Rename(TxtPreviewRow row, string newTitle) =>
        Reloaded(_session.Rename(row.LineNumber!.Value, newTitle));

    /// <summary>§6.2 刪除章節（可多選）。</summary>
    public PreviewEdited Delete(IReadOnlyCollection<TxtPreviewRow> rows) =>
        Reloaded(_session.Delete([.. rows.Select(r => r.LineNumber!.Value)]));

    /// <summary>§4.6 還原一筆（對不上 TXT 的則是移除這一筆），順序不限。</summary>
    public PreviewEdited Restore(EditedRow row) => Reloaded(_session.Restore(row.Edit));

    /// <summary>§5.3「還原為自動判斷」與 §4.6 還原（或移除）層級調整那一筆；改標題與刪除保留。</summary>
    public PreviewEdited RestoreLevels() => Reloaded(_session.RestoreLevels());

    /// <summary>§4.6 全部還原：刪除章節設定檔，回到程式自動切分的結果。</summary>
    public PreviewEdited RestoreAll() => Reloaded(_session.RestoreAll());

    /// <summary>§5.3 層級調整：依這組層級重新切分，再套用改標題與刪除。</summary>
    /// <exception cref="ArgumentException">組合不合法，或單位與偵測到的不同。</exception>
    public PreviewEdited SetLevels(IReadOnlyDictionary<string, int> levels) =>
        // 沒有改動時不寫檔，否則「已編修」會多出一筆什麼都沒變的層級調整
        IsCurrent(levels) ? new(this, null) : Reloaded(_session.SetLevels(levels));

    private bool IsCurrent(IReadOnlyDictionary<string, int> levels) =>
        levels.Count == Units.Count && Units.All(u => levels.GetValueOrDefault(u.Unit) == u.Level);

    /// <summary>
    /// §5.3 確定前的提示：改用 <paramref name="levels"/>（null 為還原為自動判斷）後，有既有編修將對不上時的文字；沒有時為 null。
    /// 會切分 TXT 兩次，大書不要在 UI 執行緒呼叫。TXT 在預覽開啟後被改過時擲 <see cref="PreviewOutdatedException"/>。
    /// </summary>
    public string? LevelsConfirmation(IReadOnlyDictionary<string, int>? levels) =>
        _session.UnmatchedAfterLevels(levels) is var n and > 0 ? $"調整層級後，有 {n:N0} 筆編修將對不上。" : null;

    /// <summary>§4.2「調整」：單位不到 2 個、沒有章節時不提供。</summary>
    public bool CanAdjustLevels => _book.CanAdjustLevels;

    /// <summary>§5.3 調整視窗的每一列：單位、數量、目前層級。</summary>
    public IReadOnlyList<ChapterUnit> Units => _book.Units;

    /// <summary>章節設定檔中有層級調整（含單位已變動而沒有採用的）：調整視窗才提供「還原為自動判斷」。</summary>
    public bool HasLevelAdjustment => _book.Edits.Levels is not null;

    /// <summary>章節設定檔的狀態提示（§6.3）：讀不了而略過、層級調整對不上；沒有時為 null。</summary>
    public string? Notice => _book.Edits.Unreadable ? ChapterSettings.UnreadableNotice
        : _book.Edits.LevelsUnmatched ? ChapterSettings.LevelsUnmatchedNotice
        : null;

    /// <summary>沒有章節的書（含全部刪除後）不提供改標題與刪除：長度分段的段不是章節（§1.4）。</summary>
    public bool CanEdit => !_book.SplitByLength;

    /// <summary>§4.5：只選一個章節時才能改標題（組名列、疑似標題、已編修的一筆都不是章節）。</summary>
    public bool CanRename(IReadOnlyCollection<object> selected) => CanEdit && selected.Count == 1 && selected.Single() is TxtPreviewRow;

    /// <summary>
    /// §4.5：選取的都是章節時才能刪除，可多選。篩選下範圍選取會帶到組名列，略過不算；疑似標題、已編修的一筆不是章節。
    /// </summary>
    public bool CanDelete(IReadOnlyCollection<object> selected) =>
        CanEdit && selected.Any(item => item is TxtPreviewRow) && selected.All(item => item is TxtPreviewRow or PreviewGroupHeading);

    /// <summary>§4.5 刪除前的確認文字：依最下層、上層、多選而不同；刪除後不剩章節時再加一句。</summary>
    public string DeleteConfirmation(IReadOnlyCollection<TxtPreviewRow> rows)
    {
        var text = rows.Count > 1 ? $"刪除這 {rows.Count:N0} 個章節？內容都會併入各自前一個章節，不會遺失文字。"
            : rows.Single().IsUpper ? "刪除後，扉頁會消失，標題與它自己的內文併入前一個章節；底下的章節改歸前一個同層的章節（沒有時往上一層）。"
            : "刪除後，這個章節的內容會併入前一個章節，標題那一行改當成內文。";
        // 刪除上層章節不會連帶刪除底下的章節，所以選到全部章節才會不剩
        return rows.Select(r => r.LineNumber).Distinct().Count() == _book.Chapters.Count
            ? $"{text}刪除後這本書沒有章節，全書將改為每 {ChapterSplitter.SegmentLength:N0} 字分一段。"
            : text;
    }

    private PreviewEdited Reloaded(ChapterEdited edited) => new(new TxtPreviewBrowser(edited.Session, _shortThreshold), edited.Notice);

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
        PreviewFilter.Edited => _book.Edits.AppliedAt.Count + _book.Edits.Unmatched.Count + (LevelEdit is null ? 0 : 1),
        _ => _book.Chapters.Count(c => !c.IsUpper),
    };

    /// <summary>以新的過短門檻重新標示（§4.2），不重新讀取 TXT。</summary>
    public TxtPreviewBrowser WithThreshold(int shortThreshold) => new(_session, shortThreshold);

    /// <summary>點「簡介」時的內容預覽：簡介頁全文。沒有簡介頁時為 null，左側不列「簡介」。</summary>
    public PreviewContent? Introduction => _book.Introduction.Count == 0 ? null
        : new PreviewContent(TxtBook.IntroductionTitle,
            CharCountDetail(_book.Introduction), _book.Introduction);

    /// <summary>§4.5：標題、行號、字數（上層章節為所含章節數），與內文開頭最多 30 段。</summary>
    public PreviewContent ContentOf(TxtPreviewRow row)
    {
        var line = row.LineNumber!.Value;
        var paragraphs = _chapterAt[line].Paragraphs;
        var original = _book.Edits.AppliedAt.TryGetValue(line, out var edit) ? $"・原標題：{edit.Original}" : "";
        return new PreviewContent(row.Title, $"第 {line:N0} 行・{row.Detail}{original}",
            paragraphs.Count == 0 ? ["（沒有內文）"] : paragraphs.Take(ContentParagraphs).ToList());
    }

    /// <summary>
    /// §4.5 清單選取後的內容預覽：多選時「已選取 N 個章節」（組名列不算；都不是章節時「已選取 N 項」），
    /// 單選依章節、疑似標題、已編修的一筆而定；沒有選取或選到組名列時是空白。
    /// </summary>
    public PreviewContent ContentOf(IReadOnlyCollection<object> selected)
    {
        if (selected.Count > 1)
        {
            var chapters = selected.OfType<TxtPreviewRow>().Count();
            return new PreviewContent(chapters > 0 ? $"已選取 {chapters:N0} 個章節" : $"已選取 {selected.Count:N0} 項", "", []);
        }
        return selected.SingleOrDefault() switch
        {
            TxtPreviewRow row => ContentOf(row),
            SuspectedHeading suspect => new PreviewContent(suspect.Text, $"第 {suspect.LineNumber:N0} 行・{suspect.Reason}", []),
            EditedRow edited => new PreviewContent(edited.Text,
                $"{edited.LineText}・{edited.ActionText}{(edited.Change.Length > 0 ? $"為「{edited.Change}」" : "")}", []),
            LevelEditRow level => new PreviewContent(level.Text, $"{level.ActionText}為「{level.Change}」", []),
            _ => new PreviewContent("", "", []),
        };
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
        var matches = filter switch
        {
            PreviewFilter.Suspect => _book.Suspects.Where(s => s.Text.Contains(search, StringComparison.OrdinalIgnoreCase))
                .Select(s => ((object)s, s.LineNumber)),
            PreviewFilter.Edited => _book.Edits.AppliedAt.OrderBy(e => e.Key).Select(e => new EditedRow(e.Value, e.Key))
                .Where(e => Matches(e.Text, e.Change, search)).Select(e => ((object)e, e.Line!.Value)),
            _ => _rows.Where(r => Passes(r, filter) && Matches(r, search)).Select(r => ((object)r, r.LineNumber!.Value)),
        };
        var counts = new int[Groups.Count];
        var items = filter == PreviewFilter.Edited ? TopEdits(search) : [];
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

    /// <summary>
    /// §4.6：不屬於任何分組、列在最上方的編修：先是層級調整，再是對不上 TXT 的編修（夾在自己的組名列下）。
    /// </summary>
    private List<object> TopEdits(string search)
    {
        var unmatched = _book.Edits.Unmatched.Select(e => new EditedRow(e, Line: null)).Where(e => Matches(e.Text, e.Change, search)).ToList();
        List<object> items = LevelEdit is { } level && Matches(level.Text, level.Change, search) ? [level] : [];
        if (unmatched.Count > 0) items.AddRange([new PreviewGroupHeading("對不上 TXT，已略過", UnmatchedGroup), .. unmatched]);
        return items;
    }

    /// <summary>章節設定檔中的層級調整；單位組合已變動而沒有採用的也列出，才能移除。</summary>
    private LevelEditRow? LevelEdit => _book.Edits.Levels is { } levels ? new LevelEditRow(levels, _book.Edits.LevelsUnmatched) : null;

    /// <summary>多層的書中，組的第 1 層章節列本身就是組名，不再重複加組名列。</summary>
    private bool IsGroupChapter(object item, int group) =>
        item is TxtPreviewRow { IsUpper: true } row && row.LineNumber == Groups[group].FirstLine;

    private bool Passes(TxtPreviewRow row, PreviewFilter filter) => filter switch
    {
        PreviewFilter.TooShort => _issues.TooShort.Contains(row.LineNumber!.Value),
        PreviewFilter.Duplicate => _issues.Duplicates.ContainsKey(row.LineNumber!.Value),
        _ => true,
    };

    /// <summary>已編修的一筆：原標題（單位名稱）或新標題（新層級）含搜尋文字。</summary>
    private static bool Matches(string text, string change, string search) =>
        text.Contains(search, StringComparison.OrdinalIgnoreCase) || change.Contains(search, StringComparison.OrdinalIgnoreCase);

    /// <summary>§4.4：標題含搜尋文字；輸入數字時另外比對標題中的編號（各種單位與 Chapter N）。</summary>
    private bool Matches(TxtPreviewRow row, string search) =>
        row.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
        || (search.Length is > 0 and <= 9 && search.All(char.IsDigit)
            && _chapterAt[row.LineNumber!.Value].Number?.Value == ChineseNumber.Parse(search));

    /// <summary>
    /// §4.3：兩層以上每個第 1 層的上層章節一組，之前的章節自成「（第一個○之前）」；一層每 100 個章節一組；沒有章節每 100 段一組。
    /// </summary>
    private static List<PreviewGroup> GroupsOf(TxtBook book)
    {
        var chapters = book.Chapters;
        var lowestName = book.SplitByLength ? "段" : TxtBook.LevelName(chapters.Where(c => !c.IsUpper));
        List<(string Name, int FirstLine)> starts;
        // 以剩下的最上層單位分組：刪光「部」之後是卷。這些章節一定在目錄最外層；在它們之前的上層章節（第一部之前的卷）歸入「之前」那組
        var upper = chapters.Where(c => c.IsUpper).ToList();
        if (upper.Count > 0)
        {
            var topLevel = upper.Min(c => c.Level);
            var tops = upper.Where(c => c.Level == topLevel).ToList();
            starts = tops.Select(c => (c.Title, c.LineNumber)).ToList();
            if (chapters[0].LineNumber != tops[0].LineNumber)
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
