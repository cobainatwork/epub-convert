namespace EpubVerticalConverter.Core.Txt;

/// <summary>
/// 章節預覽開啟後，TXT 或章節設定檔的層級調整被改過：預覽上的行號已對不上，這次編修不做、什麼都不寫（章節編修集中處理規格）。
/// <see cref="Exception.Message"/> 是給使用者看的提示。
/// </summary>
public sealed class PreviewOutdatedException(string message) : InvalidOperationException(message)
{
    internal static PreviewOutdatedException TxtChanged() =>
        new("TXT 在預覽開啟後有變動，這次編修沒有生效；請關閉預覽後重新開啟。");

    internal static PreviewOutdatedException LevelsChanged() =>
        new("章節設定檔的層級調整在預覽開啟後被改過，這次編修沒有生效；請關閉預覽後重新開啟。");
}

/// <summary>一次章節編修的結果：帶著新 TXT 書的章節編修 module，與要提示使用者的話（原檔讀不了、已備份；沒有時為 null）。</summary>
public sealed record ChapterEdited(ChapterEditSession Session, string? Notice);

/// <summary>
/// 章節編修 module（章節編修集中處理規格）：章節預覽開啟時讀一次 TXT，之後的改標題、刪除、還原、層級調整都在這份內容上做。
/// 每次編修先確認 TXT 沒被改過，從磁碟重讀章節設定檔（別的程式寫的編修不會被蓋掉）、立即寫入，再交出新的章節編修 module；
/// 自己不被改動，所以寫入失敗時呼叫端手上的仍是原本的結果。<see cref="Book"/> 與 <see cref="TxtBook.Load"/> 讀出的一定相同。
/// </summary>
public sealed class ChapterEditSession
{
    private readonly string _txtPath;
    private readonly TxtVersion _version;
    private readonly IReadOnlyList<string> _lines;
    // 依某組層級調整（可為 null）切分、不套用改標題與刪除的結果：預覽列的行號與同名順位都以它為準
    private readonly (IReadOnlyDictionary<string, int>? Levels, ChapterSplit Split)? _unedited;

    /// <summary>目前的 TXT 書：TXT 切分後套用章節設定檔。</summary>
    public TxtBook Book { get; }

    private ChapterEditSession(string txtPath, TxtVersion version, IReadOnlyList<string> lines,
        (IReadOnlyDictionary<string, int>?, ChapterSplit)? unedited, TxtBook book)
    {
        _txtPath = txtPath;
        _version = version;
        _lines = lines;
        _unedited = unedited;
        Book = book;
    }

    /// <exception cref="InvalidDataException">與轉換時相同：編碼不支援、沒有文字，或超過上限。</exception>
    public static ChapterEditSession Open(string txtPath)
    {
        // 先記版本再讀：讀到一半 TXT 被存檔時，之後的檢查才會發現
        var version = VersionOf(txtPath);
        var lines = TxtBook.ReadLines(txtPath);
        return new ChapterEditSession(txtPath, version, lines, null, TxtBook.From(txtPath, lines, ChapterSettings.Read(txtPath)));
    }

    // 以下編修都立即寫入章節設定檔（章節編修規格 §6.3）。
    // TXT（或改標題、刪除時的層級調整）在開啟後被改過時擲 PreviewOutdatedException，什麼都不寫；寫入失敗時擲 IOException「無法儲存章節設定檔：<原因>」。

    /// <summary>
    /// 把標題在第 <paramref name="lineNumber"/> 行的章節改名（§6.1）。已改名的再改一次覆寫同一筆；改回原標題時移除這一筆。
    /// </summary>
    /// <exception cref="ArgumentException">新標題空白，或那一行不是章節標題。</exception>
    public ChapterEdited Rename(int lineNumber, string newTitle)
    {
        var title = newTitle.Trim();
        if (title.Length == 0) throw new ArgumentException("標題不可空白。", nameof(newTitle));
        return Change((current, unedited) =>
        {
            EnsureSameLevelsAsShown(current);
            var edit = ChapterSplitter.EditAt(unedited, lineNumber, ChapterEditAction.Rename, title);
            var others = WithoutSameChapter(current.Edits, edit);
            return (title == edit.Original ? others : [.. others, edit], current.Levels);
        });
    }

    /// <summary>刪除標題在這些行的章節（§6.2）；已改名的章節改為刪除記錄。內容併入前一個章節，不會遺失文字。</summary>
    /// <exception cref="ArgumentException">某一行不是章節標題。</exception>
    public ChapterEdited Delete(IReadOnlyCollection<int> lineNumbers) => Change((current, unedited) =>
    {
        EnsureSameLevelsAsShown(current);
        var edits = current.Edits;
        foreach (var line in lineNumbers)
        {
            var edit = ChapterSplitter.EditAt(unedited, line, ChapterEditAction.Delete, newTitle: null);
            edits = [.. WithoutSameChapter(edits, edit), edit];
        }
        return (edits, current.Levels);
    });

    /// <summary>還原一筆編修（含對不上 TXT 的）。還原到沒有編修且沒有層級調整時刪除章節設定檔。</summary>
    public ChapterEdited Restore(ChapterEdit edit) =>
        Change((current, _) => ([.. current.Edits.Where(e => e != edit)], current.Levels));

    /// <summary>
    /// 層級調整（§5.3）：記錄這本書偵測到的所有單位與各自的層級（整組），之後依這組層級重新切分。
    /// 既有的改標題與刪除不改寫；同名數因此改變的會對不上（確定前可用 <see cref="UnmatchedAfterLevels"/> 試算）。
    /// </summary>
    /// <exception cref="ArgumentException">單位不到 2 個、單位與偵測到的不同，或組合不合法（<see cref="ChapterSettings.LevelProblem"/>）。</exception>
    public ChapterEdited SetLevels(IReadOnlyDictionary<string, int> levels) => Change((current, unedited) =>
    {
        var units = unedited.Units;
        if (units.Count < 2) throw new ArgumentException("偵測到的單位不到 2 個，沒有可調整的組合。", nameof(levels));
        if (!levels.Keys.ToHashSet().SetEquals(units.Select(u => u.Unit)))
            throw new ArgumentException("單位與這本書偵測到的不同。", nameof(levels));
        if (ChapterSettings.LevelProblem(levels) is { } problem) throw new ArgumentException(problem, nameof(levels));
        return (current.Edits, levels);
    });

    /// <summary>還原為自動判斷：移除層級調整，改標題與刪除保留。</summary>
    public ChapterEdited RestoreLevels() => Change((current, _) => (current.Edits, null));

    /// <summary>全部還原：刪除章節設定檔（含層級調整），回到程式自動切分的結果。</summary>
    public ChapterEdited RestoreAll() => Change((_, _) => ([], null));

    /// <summary>
    /// 試算改用 <paramref name="levels"/>（null 為還原為自動判斷）後，有幾筆目前套用得上的改標題與刪除將對不上（§5.3，確定前提示）。不寫檔。
    /// </summary>
    /// <exception cref="PreviewOutdatedException">TXT 在開啟後被改過。</exception>
    public int UnmatchedAfterLevels(IReadOnlyDictionary<string, int>? levels)
    {
        EnsureTxtUnchanged();
        var current = ChapterSettings.Read(_txtPath);
        var before = ChapterSplitter.Split(_lines, current.Edits, current.Levels).Edits.Unmatched;
        return ChapterSplitter.Split(_lines, current.Edits, levels).Edits.Unmatched.Except(before).Count();
    }

    /// <summary>
    /// 一次編修：確認 TXT 未變動 → 重讀章節設定檔 → 算出新的編修與層級調整 → 寫入 → 用記憶體裡的 TXT 重新計算。
    /// </summary>
    private ChapterEdited Change(
        Func<ChapterSettingsContent, ChapterSplit, (IReadOnlyList<ChapterEdit> Edits, IReadOnlyDictionary<string, int>? Levels)> change)
    {
        EnsureTxtUnchanged();
        var current = ChapterSettings.Read(_txtPath);
        var unedited = _unedited is { } cached && SameLevels(cached.Levels, current.Levels)
            ? cached.Split
            : ChapterSplitter.Split(_lines, levels: current.Levels);
        var (edits, newLevels) = change(current, unedited);
        var notice = ChapterSettings.Write(_txtPath, current, edits, newLevels);
        var book = TxtBook.From(_txtPath, _lines, new ChapterSettingsContent(edits, Unreadable: false, newLevels));
        return new ChapterEdited(new ChapterEditSession(_txtPath, _version, _lines, (current.Levels, unedited), book), notice);
    }

    private void EnsureTxtUnchanged()
    {
        if (!File.Exists(_txtPath) || VersionOf(_txtPath) != _version) throw PreviewOutdatedException.TxtChanged();
    }

    /// <summary>
    /// 行號來自 <see cref="Book"/>，依當時的層級調整切分；別的程式改了層級調整，切分就變了，同一個行號可能已不是章節標題。
    /// </summary>
    private void EnsureSameLevelsAsShown(ChapterSettingsContent current)
    {
        if (!SameLevels(current.Levels, Book.Edits.Levels)) throw PreviewOutdatedException.LevelsChanged();
    }

    /// <summary>「讀的是哪一版 TXT」：大小與最後修改時間（不讀內容，編修時才不必重讀整本）。</summary>
    private readonly record struct TxtVersion(long Length, DateTime LastWrite);

    private static TxtVersion VersionOf(string txtPath)
    {
        var info = new FileInfo(txtPath);
        return new TxtVersion(info.Length, info.LastWriteTimeUtc);
    }

    private static bool SameLevels(IReadOnlyDictionary<string, int>? a, IReadOnlyDictionary<string, int>? b) =>
        a is null ? b is null : b is not null && a.Count == b.Count && a.All(l => b.TryGetValue(l.Key, out var level) && level == l.Value);

    /// <summary>
    /// 同一個章節（原文與順位相同）最多一筆：新的取代舊的。對不上的舊記錄（同名數不同）也一併取代，
    /// 否則兩筆（原文、順位）相同，下次讀取整個檔案不合法。
    /// </summary>
    private static List<ChapterEdit> WithoutSameChapter(IEnumerable<ChapterEdit> edits, ChapterEdit edit) =>
        [.. edits.Where(e => (e.Original, e.Occurrence) != (edit.Original, edit.Occurrence))];
}
