using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EpubVerticalConverter.Core.Txt;

public enum ChapterEditAction { Rename, Delete }

/// <summary>
/// 一筆改標題或刪除（章節編修規格 §6.3）。<see cref="Original"/> 是標題在 TXT 中的原文；
/// <see cref="Count"/> 是記錄當時切分結果中原文相同的章節數，<see cref="Occurrence"/> 是它是其中第幾個（同名順位）。
/// <see cref="LineNumber"/> 只用於顯示，比對不看它。
/// </summary>
public sealed record ChapterEdit(
    ChapterEditAction Action, string Original, int Occurrence, int Count, int LineNumber, string? NewTitle = null);

/// <summary>
/// 套用章節設定檔的結果：套用的筆數、對不上 TXT 而略過的編修、設定檔讀不了而略過、編修後沒有章節（全部刪除）。
/// <see cref="LevelsApplied"/> 是採用了層級調整；<see cref="LevelsUnmatched"/> 是單位組合已變動、層級調整整組對不上，改用自動判斷。
/// </summary>
public sealed record ChapterEditOutcome(
    int Applied, IReadOnlyList<ChapterEdit> Unmatched, bool Unreadable = false, bool NoChaptersLeft = false,
    bool LevelsApplied = false, bool LevelsUnmatched = false)
{
    public static readonly ChapterEditOutcome None = new(0, []);

    /// <summary>套用得上的改標題與刪除，以標題在目前 TXT 中的行號為鍵（記錄裡的行號可能已過時）。</summary>
    public IReadOnlyDictionary<int, ChapterEdit> AppliedAt { get; init; } = new Dictionary<int, ChapterEdit>();

    /// <summary>章節設定檔記錄的層級調整（不論是否套用）；沒有時為 null。對不上時，目前的單位列表看不到它記了什麼。</summary>
    public IReadOnlyDictionary<string, int>? Levels { get; init; }
}

/// <summary>
/// 讀到的章節設定檔。檔案不存在時沒有編修；<see cref="Unreadable"/> 表示檔案在但讀不了，已略過。
/// <see cref="Levels"/> 是層級調整（單位 → 層級，整組）；沒有層級調整時為 null。
/// </summary>
public sealed record ChapterSettingsContent(
    IReadOnlyList<ChapterEdit> Edits, bool Unreadable, IReadOnlyDictionary<string, int>? Levels = null);

/// <summary>章節設定檔（章節編修規格 §6.3）：TXT 旁的 <c>&lt;檔名&gt;.chapters.json</c>，每次編修或還原後立即寫入。</summary>
public static class ChapterSettings
{
    public static string PathOf(string txtPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(txtPath))!, Path.GetFileNameWithoutExtension(txtPath) + ".chapters.json");

    /// <summary>章節設定檔讀不了而略過時的提示（§6.3），預覽與記錄區共用。</summary>
    public const string UnreadableNotice = "章節設定檔無法讀取，已略過";

    /// <summary>層級調整的單位組合與 TXT 不同時的提示（§6.3），預覽與記錄區共用。</summary>
    public const string LevelsUnmatchedNotice = "層級調整對不上 TXT（單位已變動），已改用自動判斷";

    private const int Version = 1;
    private const long MaxBytes = 1024 * 1024;

    /// <summary>讀取並驗證（§6.3）。損壞、格式不符、版本不認得、超過 1 MB 都當成讀不了，不丟例外。</summary>
    public static ChapterSettingsContent Read(string txtPath)
    {
        var path = PathOf(txtPath);
        if (!File.Exists(path)) return new([], Unreadable: false);
        try
        {
            if (new FileInfo(path).Length > MaxBytes) return Unreadable;
            var file = JsonSerializer.Deserialize<FileJson>(File.ReadAllText(path));
            if (file?.ValidEdits() is not { } edits || !file.TryValidLevels(out var levels)) return Unreadable;
            return new(edits, Unreadable: false, levels);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return Unreadable;
        }
    }

    private static readonly ChapterSettingsContent Unreadable = new([], Unreadable: true);

    // 以下的編修操作都立即寫入（§6.3）。回傳要提示使用者的話（原檔讀不了、已備份），沒有時為 null。
    // 寫入失敗丟 IOException「無法儲存章節設定檔：<原因>」，這次編修不生效。

    /// <summary>
    /// 把切分結果中標題在第 <paramref name="lineNumber"/> 行的章節改名（§6.1）。已改名的再改一次覆寫同一筆；改回原標題時移除這一筆。
    /// </summary>
    /// <exception cref="ArgumentException">新標題空白，或那一行不是章節標題。</exception>
    public static string? Rename(string txtPath, int lineNumber, string newTitle)
    {
        var title = newTitle.Trim();
        if (title.Length == 0) throw new ArgumentException("標題不可空白。", nameof(newTitle));
        var edit = EditAt(UneditedSplit(txtPath), lineNumber, ChapterEditAction.Rename, title);
        var current = Read(txtPath);
        var others = WithoutSameChapter(current.Edits, edit);
        return Write(txtPath, current, title == edit.Original ? others : [.. others, edit], current.Levels);
    }

    /// <summary>
    /// 刪除切分結果中標題在這些行的章節（§6.2）；已改名的章節改為刪除記錄。內容併入前一個章節，不會遺失文字。
    /// </summary>
    /// <exception cref="ArgumentException">某一行不是章節標題。</exception>
    public static string? Delete(string txtPath, IReadOnlyCollection<int> lineNumbers)
    {
        var split = UneditedSplit(txtPath);
        var current = Read(txtPath);
        var edits = current.Edits;
        foreach (var line in lineNumbers)
        {
            var edit = EditAt(split, line, ChapterEditAction.Delete, newTitle: null);
            edits = [.. WithoutSameChapter(edits, edit), edit];
        }
        return Write(txtPath, current, edits, current.Levels);
    }

    /// <summary>還原一筆編修（含對不上 TXT 的）。還原到沒有編修且沒有層級調整時刪除檔案。</summary>
    public static string? Restore(string txtPath, ChapterEdit edit)
    {
        var current = Read(txtPath);
        return Write(txtPath, current, [.. current.Edits.Where(e => e != edit)], current.Levels);
    }

    /// <summary>
    /// 層級調整（§5.3）：記錄這本書偵測到的所有單位與各自的層級（整組），之後依這組層級重新切分。
    /// 既有的改標題與刪除不改寫；同名數因此改變的會對不上（確定前可用 <see cref="UnmatchedAfterLevels"/> 試算）。
    /// </summary>
    /// <exception cref="ArgumentException">單位不到 2 個、單位與偵測到的不同，或組合不合法（<see cref="LevelProblem"/>）。</exception>
    public static string? SetLevels(string txtPath, IReadOnlyDictionary<string, int> levels)
    {
        var units = UneditedSplit(txtPath).Units;
        if (units.Count < 2) throw new ArgumentException("偵測到的單位不到 2 個，沒有可調整的組合。", nameof(levels));
        if (!levels.Keys.ToHashSet().SetEquals(units.Select(u => u.Unit)))
            throw new ArgumentException("單位與這本書偵測到的不同。", nameof(levels));
        if (LevelProblem(levels) is { } problem) throw new ArgumentException(problem, nameof(levels));
        var current = Read(txtPath);
        return Write(txtPath, current, current.Edits, levels);
    }

    /// <summary>還原為自動判斷：移除層級調整，改標題與刪除保留。</summary>
    public static string? RestoreLevels(string txtPath)
    {
        var current = Read(txtPath);
        return Write(txtPath, current, current.Edits, levels: null);
    }

    /// <summary>
    /// 層級組合不合法的原因（§5.3、§6.3），合法時為 null：層級 ≥ 1、至少一個單位在第 1 層、層級中間沒有空缺。
    /// 每個單位只出現一次由字典保證；檔案中的重複在讀取時檢查。
    /// </summary>
    public static string? LevelProblem(IReadOnlyDictionary<string, int> levels)
    {
        if (levels.Values.Any(level => level < 1)) return "層級須為 1 以上。";
        if (!levels.Values.Contains(1)) return "至少要有一個單位在第 1 層。";
        var missing = Enumerable.Range(1, levels.Values.Max()).Except(levels.Values).FirstOrDefault();
        return missing > 0 ? $"層級中間不可有空缺（沒有第 {missing} 層）。" : null;
    }

    /// <summary>
    /// 試算改用 <paramref name="levels"/>（null 為還原為自動判斷）後，有幾筆目前套用得上的改標題與刪除將對不上（§5.3，確定前提示）。
    /// </summary>
    public static int UnmatchedAfterLevels(string txtPath, IReadOnlyDictionary<string, int>? levels)
    {
        var lines = TxtBook.ReadLines(txtPath);
        var current = Read(txtPath);
        var before = ChapterSplitter.Split(lines, current.Edits, current.Levels).Edits.Unmatched;
        return ChapterSplitter.Split(lines, current.Edits, levels).Edits.Unmatched.Except(before).Count();
    }

    /// <summary>全部還原：刪除章節設定檔（含層級調整），回到程式自動切分的結果。</summary>
    public static string? RestoreAll(string txtPath) => Write(txtPath, Read(txtPath), [], levels: null);

    /// <summary>依層級調整（若有）切分、不套用改標題與刪除：預覽列的行號與同名順位都以它為準。</summary>
    private static ChapterSplit UneditedSplit(string txtPath) =>
        ChapterSplitter.Split(TxtBook.ReadLines(txtPath), levels: Read(txtPath).Levels);

    /// <summary>在未編修的切分結果中，找出標題在 <paramref name="lineNumber"/> 行的章節，算出它的同名順位。</summary>
    private static ChapterEdit EditAt(ChapterSplit split, int lineNumber, ChapterEditAction action, string? newTitle)
    {
        // 長度分段的「第 N 段」不是章節，不能編修（§1.4）
        var chapter = (split.SplitByLength ? null : split.Chapters.SingleOrDefault(c => c.LineNumber == lineNumber))
            ?? throw new ArgumentException($"第 {lineNumber} 行不是章節標題。", nameof(lineNumber));
        var same = split.Chapters.Where(c => c.Title == chapter.Title).ToList();
        return new ChapterEdit(action, chapter.Title, same.IndexOf(chapter) + 1, same.Count, lineNumber, newTitle);
    }

    /// <summary>
    /// 同一個章節（原文與順位相同）最多一筆：新的取代舊的。對不上的舊記錄（同名數不同）也一併取代，
    /// 否則兩筆（原文、順位）相同，下次讀取整個檔案不合法。
    /// </summary>
    private static List<ChapterEdit> WithoutSameChapter(IEnumerable<ChapterEdit> edits, ChapterEdit edit) =>
        [.. edits.Where(e => (e.Original, e.Occurrence) != (edit.Original, edit.Occurrence))];

    /// <summary>
    /// 先寫到同資料夾的暫存檔，完成後再取代正式檔，寫到一半失敗不會留下損毀的正式檔。
    /// 沒有任何編修且沒有層級調整時刪除檔案，不留空設定檔。原檔讀不了時，先改名為 .bak 再寫。
    /// </summary>
    private static string? Write(
        string txtPath, ChapterSettingsContent current, IReadOnlyList<ChapterEdit> edits, IReadOnlyDictionary<string, int>? levels)
    {
        var path = PathOf(txtPath);
        var temp = path + ".tmp";
        try
        {
            string? notice = null;
            if (current.Unreadable)
            {
                File.Move(path, path + ".bak", overwrite: true);
                notice = $"原章節設定檔無法讀取，已另存為 {Path.GetFileName(path)}.bak";
            }
            if (edits.Count == 0 && levels is null)
            {
                File.Delete(path);
                return notice;
            }
            var file = new FileJson
            {
                Version = Version,
                Levels = levels?.Select(l => new LevelJson { Unit = l.Key, Level = l.Value }).ToList<LevelJson?>(),
                Edits = [.. edits.Select(EditJson.Of)],
            };
            File.WriteAllText(temp, JsonSerializer.Serialize(file, JsonOptions), new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
            return notice;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            File.Delete(temp);
            throw new IOException($"無法儲存章節設定檔：{e.Message}", e);
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed class FileJson
    {
        [JsonPropertyName("version")] public int? Version { get; set; }
        [JsonPropertyName("levels")] public List<LevelJson?>? Levels { get; set; }
        [JsonPropertyName("edits")] public List<EditJson?>? Edits { get; set; }

        /// <summary>
        /// 層級調整（§6.3）：每個單位只出現一次、層級 ≥ 1、至少一個在第 1 層、中間沒有空缺。沒有 levels 欄位時為 null（沒有層級調整）。
        /// 存成陣列而非物件，重複的單位才看得出來。
        /// </summary>
        public bool TryValidLevels(out IReadOnlyDictionary<string, int>? levels)
        {
            levels = null;
            if (Levels is null) return true;
            if (Levels.Any(l => string.IsNullOrWhiteSpace(l?.Unit) || l.Level is null)
                || Levels.DistinctBy(l => l!.Unit).Count() != Levels.Count)
                return false;
            var byUnit = Levels.ToDictionary(l => l!.Unit!, l => l!.Level!.Value);
            levels = byUnit;
            return LevelProblem(byUnit) is null;
        }

        /// <summary>任一欄位不符就整個檔案不用（回傳 null）。沒有 edits 欄位視為沒有編修（之後的層級調整可以單獨存在）。</summary>
        public List<ChapterEdit>? ValidEdits()
        {
            if (Version != ChapterSettings.Version) return null;
            var edits = (Edits ?? []).Select(e => e?.ToValidEdit()).ToList();
            if (edits.Any(e => e is null)) return null;
            var valid = edits.Select(e => e!).ToList();
            return valid.DistinctBy(e => (e.Original, e.Occurrence)).Count() == valid.Count ? valid : null;
        }
    }

    private sealed class LevelJson
    {
        [JsonPropertyName("unit")] public string? Unit { get; set; }
        [JsonPropertyName("level")] public int? Level { get; set; }
    }

    private sealed class EditJson
    {
        [JsonPropertyName("action")] public string? Action { get; set; }
        [JsonPropertyName("original")] public string? Original { get; set; }
        [JsonPropertyName("occurrence")] public int? Occurrence { get; set; }
        [JsonPropertyName("count")] public int? Count { get; set; }
        [JsonPropertyName("line")] public int? Line { get; set; }
        [JsonPropertyName("newTitle")] public string? NewTitle { get; set; }

        public static EditJson Of(ChapterEdit e) => new()
        {
            Action = e.Action == ChapterEditAction.Rename ? "rename" : "delete",
            Original = e.Original, Occurrence = e.Occurrence, Count = e.Count, Line = e.LineNumber, NewTitle = e.NewTitle,
        };

        /// <summary>動作是改標題或刪除；原文非空白；同名數 ≥ 1；1 ≤ 順位 ≤ 同名數；行號 ≥ 1；改標題的新標題非空白。不符時為 null。</summary>
        public ChapterEdit? ToValidEdit()
        {
            ChapterEditAction? action = Action switch { "rename" => ChapterEditAction.Rename, "delete" => ChapterEditAction.Delete, _ => null };
            if (action is null || string.IsNullOrWhiteSpace(Original)
                || Count is not >= 1 || Occurrence is not >= 1 || Occurrence > Count || Line is not >= 1
                || (action == ChapterEditAction.Rename && string.IsNullOrWhiteSpace(NewTitle)))
                return null;
            return new(action.Value, Original, Occurrence.Value, Count.Value, Line.Value,
                action == ChapterEditAction.Rename ? NewTitle : null);
        }
    }
}
