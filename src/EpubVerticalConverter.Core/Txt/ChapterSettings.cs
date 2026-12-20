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
/// </summary>
public sealed record ChapterEditOutcome(
    int Applied, IReadOnlyList<ChapterEdit> Unmatched, bool Unreadable = false, bool NoChaptersLeft = false)
{
    public static readonly ChapterEditOutcome None = new(0, []);
}

/// <summary>讀到的章節設定檔。檔案不存在時沒有編修；<see cref="Unreadable"/> 表示檔案在但讀不了，已略過。</summary>
public sealed record ChapterSettingsContent(IReadOnlyList<ChapterEdit> Edits, bool Unreadable);

/// <summary>章節設定檔（章節編修規格 §6.3）：TXT 旁的 <c>&lt;檔名&gt;.chapters.json</c>，每次編修或還原後立即寫入。</summary>
public static class ChapterSettings
{
    public static string PathOf(string txtPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(txtPath))!, Path.GetFileNameWithoutExtension(txtPath) + ".chapters.json");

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
            var edits = JsonSerializer.Deserialize<FileJson>(File.ReadAllText(path))?.ValidEdits();
            return edits is null ? Unreadable : new(edits, Unreadable: false);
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
        return Write(txtPath, current, title == edit.Original ? others : [.. others, edit]);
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
        return Write(txtPath, current, edits);
    }

    /// <summary>還原一筆編修（含對不上 TXT 的）。還原到沒有編修時刪除檔案。</summary>
    public static string? Remove(string txtPath, ChapterEdit edit)
    {
        var current = Read(txtPath);
        return Write(txtPath, current, [.. current.Edits.Where(e => e != edit)]);
    }

    /// <summary>全部還原：刪除章節設定檔，回到程式自動切分的結果。</summary>
    public static string? RemoveAll(string txtPath) => Write(txtPath, Read(txtPath), []);

    private static ChapterSplit UneditedSplit(string txtPath) => ChapterSplitter.Split(TxtBook.ReadLines(txtPath));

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
    /// 先寫到同資料夾的暫存檔，完成後再取代正式檔，寫到一半失敗不會留下損毀的正式檔。沒有任何編修時刪除檔案，不留空設定檔。
    /// 原檔讀不了時，先改名為 .bak 再寫。
    /// </summary>
    private static string? Write(string txtPath, ChapterSettingsContent current, IReadOnlyList<ChapterEdit> edits)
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
            if (edits.Count == 0)
            {
                File.Delete(path);
                return notice;
            }
            var file = new FileJson { Version = Version, Edits = [.. edits.Select(EditJson.Of)] };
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
        [JsonPropertyName("edits")] public List<EditJson?>? Edits { get; set; }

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
