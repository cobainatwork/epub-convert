using System.Text.RegularExpressions;

namespace EpubVerticalConverter.Core.Txt;

/// <summary>疑似標題：仍當內文輸出，記下行號（從 1 起算）、原文與原因，供章節預覽列出。</summary>
public sealed record SuspectedHeading(int LineNumber, string Text, string Reason);

/// <summary>
/// 章節切分的結果。<see cref="Chapters"/> 依閱讀順序列出章節或段；<see cref="SplitByLength"/> 表示找不到標題而改依長度分段。
/// <see cref="Introduction"/> 是第一個標題之前的段落；<see cref="DeletedBeforeFirst"/> 是第一個保留的章節之前、被刪除章節的章節標題與內文，
/// 接在簡介頁之後，不拿來找書名行與作者行。
/// </summary>
internal sealed record ChapterSplit(
    List<string> Introduction, List<TxtChapter> Chapters, List<SuspectedHeading> Suspects, bool SplitByLength)
{
    public ChapterEditOutcome Edits { get; init; } = ChapterEditOutcome.None;
    public List<string> DeletedBeforeFirst { get; init; } = [];
    public IReadOnlyList<ChapterUnit> Units { get; init; } = [];
}

/// <summary>
/// 層級調整的一列（章節編修規格 §5.3）：偵測到的單位、採用的標題數（編修前）、目前層級（自動判斷或層級調整，未移除空層）。
/// </summary>
public sealed record ChapterUnit(string Unit, int Count, int Level);

/// <summary>
/// 依規格 §4 做章節切分：先掃全書找出候選行並統計版面與寫法的規律，再逐行決定採用與否。
/// 原則是寧可少切也不錯切：拿不準的行當內文，記成疑似標題。
/// </summary>
internal static class ChapterSplitter
{
    private const double RuleThreshold = 0.8;
    public const int SegmentLength = 10_000;

    // 行首（允許前導空白）為「第＋編號＋單位」；含簡體寫法，因為比對的是轉換前的原文
    private static readonly Regex Numbered = new(
        @"^\s*第(?<num>[0-9０-９]{1,9}|[零〇一二三四五六七八九十百千萬万兩两廿卅]{1,9})(?<unit>[章回節节話话折幕卷捲部集篇])(?<rest>.*)$",
        RegexOptions.Compiled);

    private static readonly Regex Named = new(
        @"^(?:序|序章|序言|楔子|引子|前言|後記|后记|尾聲|尾声|番外|附錄|附录|完本感言)(?:[\s:：].*)?$",
        RegexOptions.Compiled);

    private static readonly Regex English = new(
        @"^chapter\s*[:.]?\s*(?<num>[0-9０-９]{1,9})(?![0-9０-９])", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>英文 <c>Chapter N</c> 標題的單位。</summary>
    public const string EnglishUnit = "Chapter";

    /// <summary>
    /// §4.2 C 編號式單位字之後接什麼。<see cref="EndsAtUnit"/>（例如只有「第一章」）屬分隔型，但與兩種主寫法都算一致。
    /// 英文與具名式不比寫法，為 <see cref="Unchecked"/>。
    /// </summary>
    private enum Style { Unchecked, Separated, EndsAtUnit, Attached }

    /// <param name="Unit">單位（章節編修規格 §1.5），「捲」記為「卷」、簡體記為繁體；具名式為 null。</param>
    /// <param name="Number">編號；具名式為 null。</param>
    private sealed record Candidate(int Index, string Text, string? Unit, int? Number, Style Style)
    {
        public bool IsSeparated => Style is Style.Separated or Style.EndsAtUnit;
    }

    /// <param name="edits">章節設定檔的改標題與刪除，在切分之後套用（章節編修規格 §6），不改變其他章節的判斷。</param>
    /// <param name="levels">
    /// 章節設定檔的層級調整（§3.3）。單位組合與偵測到的完全相同時取代包含關係判斷的層級，否則整組對不上、改用自動判斷。
    /// </param>
    public static ChapterSplit Split(
        IReadOnlyList<string> lines, IReadOnlyList<ChapterEdit>? edits = null, IReadOnlyDictionary<string, int>? levels = null)
    {
        var candidates = FindCandidates(lines);
        var rejected = new Dictionary<int, string>();
        RejectByLayout(lines, candidates, rejected);
        RejectLoneAttached(candidates, rejected);

        // 偵測到的單位：參與層級判斷的候選行的單位，與層級無關，所以套用層級調整後再讀一次仍相同
        var levelOf = LevelsByContainment(candidates.Where(c => c.Unit is not null && !rejected.ContainsKey(c.Index)).ToList());
        var levelsMatch = levels is not null && levelOf.Keys.ToHashSet().SetEquals(levels.Keys);
        if (levelsMatch) levelOf = new Dictionary<string, int>(levels!);
        var numbered = candidates.Where(c => c.Unit is not null && levelOf.ContainsKey(c.Unit)).ToList();
        RejectByStyle(numbered.GroupBy(c => levelOf[c.Unit!]), rejected);
        var sequenceOf = AcceptNumberingTopDown(numbered, levelOf, rejected);
        var headings = candidates.Where(c => !rejected.ContainsKey(c.Index)).ToList();

        var suspects = candidates.Where(c => rejected.ContainsKey(c.Index))
            .Select(c => new SuspectedHeading(c.Index + 1, c.Text, rejected[c.Index])).ToList();
        edits ??= [];
        var editOf = MatchEdits(headings, edits);
        var outcome = new ChapterEditOutcome(editOf.Count, [.. edits.Except(editOf.Values)],
            LevelsApplied: levelsMatch, LevelsUnmatched: levels is not null && !levelsMatch)
        {
            AppliedAt = editOf.ToDictionary(e => e.Key + 1, e => e.Value),
            Levels = levels,
        };
        var units = UnitsOf(levelOf, candidates, headings);
        if (headings.Count == 0)
            return new ChapterSplit([], SplitByLength(lines), suspects, SplitByLength: true) { Edits = outcome, Units = units };

        // 層級依編修前的標題決定：上層章節底下的章節全刪了仍是上層章節（§1.5）
        var keptLevels = WithoutEmptyLevels(levelOf, headings);
        var kept = WithEdits(headings, editOf);
        // §6.2 全部刪除後與一開始就沒有標題的 TXT 相同
        return kept.Count == 0
            ? new ChapterSplit([], SplitByLength(lines), suspects, SplitByLength: true) { Edits = outcome with { NoChaptersLeft = true }, Units = units }
            : SplitAtHeadings(lines, kept, headings[0].Index, keptLevels, sequenceOf, suspects) with { Edits = outcome, Units = units };
    }

    /// <summary>層級調整的單位列表：依層級、再依首次出現的順序；數量是採用的標題數（編修前），所有標題都沒被採用的單位為 0。</summary>
    private static List<ChapterUnit> UnitsOf(Dictionary<string, int> levelOf, List<Candidate> candidates, List<Candidate> headings) =>
    [
        .. levelOf.OrderBy(u => u.Value).ThenBy(u => candidates.First(c => c.Unit == u.Key).Index)
            .Select(u => new ChapterUnit(u.Key, headings.Count(h => h.Unit == u.Key), u.Value)),
    ];

    /// <summary>拿掉刪除的標題、換上新標題；被刪除的章節標題在 <see cref="SplitAtHeadings"/> 中照常當內文。</summary>
    private static List<Candidate> WithEdits(List<Candidate> headings, Dictionary<int, ChapterEdit> editOf) =>
    [
        .. headings
            .Where(h => editOf.GetValueOrDefault(h.Index)?.Action != ChapterEditAction.Delete)
            .Select(h => editOf.TryGetValue(h.Index, out var e) ? h with { Text = e.NewTitle! } : h),
    ];

    /// <summary>
    /// §3.1 層級：沒有被任何單位包含的單位是第 1 層，其餘是包含它的單位中最大的層級 + 1。
    /// <paramref name="candidates"/> 是通過版面規律與孤立標題保護的編號式候選行。
    /// </summary>
    private static Dictionary<string, int> LevelsByContainment(List<Candidate> candidates)
    {
        var linesOf = candidates.GroupBy(c => c.Unit!).ToDictionary(g => g.Key, g => g.Select(c => c.Index).ToList());
        var levelOf = new Dictionary<string, int>();
        // 包含者的候選行一定比較少，所以依數量由少到多算，算到某單位時包含它的單位都已有層級
        foreach (var (unit, inner) in linesOf.OrderBy(u => u.Value.Count))
        {
            levelOf[unit] = 1 + linesOf.Where(outer => Contains(outer.Value, inner))
                .Select(outer => levelOf[outer.Key]).DefaultIfEmpty(0).Max();
        }
        return levelOf;
    }

    /// <summary>
    /// §3.1 包含關係：outer 至少 2 行且比 inner 少；80% 以上的 outer 行到下一個 outer 行（或全書結尾）之間有 inner 行；
    /// inner 行出現在第一個 outer 行之前的不超過 20%。後兩條擋下書中段誤中一兩行就接管全書層級。
    /// </summary>
    private static bool Contains(List<int> outer, List<int> inner)
    {
        if (outer.Count < 2 || outer.Count >= inner.Count) return false;
        var followed = outer.Where((line, i) =>
        {
            var next = ~inner.BinarySearch(line);  // 兩個單位不會在同一行，一定找不到，補數即其後第一個 inner 行
            return next < inner.Count && (i + 1 == outer.Count || inner[next] < outer[i + 1]);
        }).Count();
        var before = inner.Count(line => line < outer[0]);
        return followed * 5 >= outer.Count * 4 && before * 5 <= inner.Count;
    }

    /// <summary>
    /// §3.2：依層級由上而下判斷編號，只有已採用的上層標題能讓下層編號重編。
    /// 回傳每個候選行所屬編號序列一段的代號（§5.2 編號重複的範圍）。
    /// </summary>
    private static Dictionary<int, int> AcceptNumberingTopDown(
        List<Candidate> numbered, Dictionary<string, int> levelOf, Dictionary<int, string> rejected)
    {
        var upper = new List<int>();
        var sequenceOf = new Dictionary<int, int>();
        foreach (var level in levelOf.Values.Distinct().Order())
        {
            var eligible = numbered.Where(c => levelOf[c.Unit!] == level && c.Number is not null && !rejected.ContainsKey(c.Index)).ToList();
            upper = [.. upper.Concat(AcceptNumbering(eligible, upper, rejected, sequenceOf)).Order()];
        }
        return sequenceOf;
    }

    /// <summary>
    /// 記下一筆編修（章節編修規格 §6.3 同名順位）：在未編修的切分結果中，找出標題在 <paramref name="lineNumber"/> 行的章節，
    /// 算出原文相同的章節數與它是第幾個。套用時由 <see cref="MatchEdits"/> 依同一規則找回。
    /// </summary>
    /// <exception cref="ArgumentException">那一行不是章節標題（長度分段的「第 N 段」也不是，§1.4）。</exception>
    internal static ChapterEdit EditAt(ChapterSplit unedited, int lineNumber, ChapterEditAction action, string? newTitle)
    {
        var chapter = (unedited.SplitByLength ? null : unedited.Chapters.SingleOrDefault(c => c.LineNumber == lineNumber))
            ?? throw new ArgumentException($"第 {lineNumber} 行不是章節標題。", nameof(lineNumber));
        var same = unedited.Chapters.Where(c => c.Title == chapter.Title).ToList();
        return new ChapterEdit(action, chapter.Title, same.IndexOf(chapter) + 1, same.Count, lineNumber, newTitle);
    }

    /// <summary>
    /// 章節編修規格 §6.3 同名順位：切分結果中原文相同的章節數與記錄相同時，取同一順位的那一個；不同時對不上。
    /// 每一筆都對未編修的切分結果比對，刪掉一個同名章節不會改變其他筆的同名數。
    /// </summary>
    private static Dictionary<int, ChapterEdit> MatchEdits(List<Candidate> headings, IReadOnlyList<ChapterEdit> edits)
    {
        var byText = headings.GroupBy(h => h.Text).ToDictionary(g => g.Key, g => g.ToList());
        var matched = new Dictionary<int, ChapterEdit>();
        foreach (var edit in edits)
        {
            if (byText.TryGetValue(edit.Original, out var same) && same.Count == edit.Count)
                matched[same[edit.Occurrence - 1].Index] = edit;
        }
        return matched;
    }

    /// <summary>§3.1 移除空層：沒有任何標題被採用的單位移除，其餘層級依原順序重新編為 1、2、3…</summary>
    private static Dictionary<string, int> WithoutEmptyLevels(Dictionary<string, int> levelOf, List<Candidate> headings)
    {
        var units = headings.Where(h => h.Unit is not null).Select(h => h.Unit!).Distinct().ToList();
        var levels = units.Select(u => levelOf[u]).Distinct().Order().ToList();
        return units.ToDictionary(u => u, u => levels.IndexOf(levelOf[u]) + 1);
    }

    private static List<Candidate> FindCandidates(IReadOnlyList<string> lines)
    {
        var candidates = new List<Candidate>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (ToCandidate(i, lines[i]) is { } candidate)
                candidates.Add(candidate);
        }
        return candidates;
    }

    private static Candidate? ToCandidate(int index, string line)
    {
        var text = line.Trim();
        if (Numbered.Match(text) is { Success: true } numbered && ChineseNumber.Parse(numbered.Groups["num"].Value) is { } number)
            return new Candidate(index, text, UnitOf(numbered.Groups["unit"].Value), number, StyleOf(numbered.Groups["rest"].Value));
        if (English.Match(text) is { Success: true } english)
            return new Candidate(index, text, EnglishUnit, ChineseNumber.Parse(english.Groups["num"].Value), Style.Unchecked);
        if (Named.IsMatch(text))
            return new Candidate(index, text, Unit: null, Number: null, Style.Unchecked);
        return null;
    }

    private static string UnitOf(string unit) => unit switch { "捲" => "卷", "节" => "節", "话" => "話", _ => unit };

    /// <summary>單位在摘要與原因中的寫法：英文的 <c>Chapter</c> 稱為「章」。</summary>
    internal static string DisplayName(string unit) => unit == EnglishUnit ? "章" : unit;

    private static Style StyleOf(string afterUnit) =>
        afterUnit.Length == 0 ? Style.EndsAtUnit
        : char.IsWhiteSpace(afterUnit[0]) || afterUnit[0] is ':' or '：' or '.' or '．' or '。' ? Style.Separated
        : Style.Attached;

    /// <summary>§4.2 A、B：縮排規律與空行規律各自判斷是否適用，適用時不合規律的候選行不採用。</summary>
    private static void RejectByLayout(IReadOnlyList<string> lines, List<Candidate> candidates, Dictionary<int, string> rejected)
    {
        if (candidates.Count == 0) return;
        RejectByIndent(lines, candidates, rejected);
        RejectByBlankLines(lines, candidates, rejected);
    }

    private static void RejectByIndent(IReadOnlyList<string> lines, List<Candidate> candidates, Dictionary<int, string> rejected)
    {
        var candidateIndexes = candidates.Select(c => c.Index).ToHashSet();
        var bodyIndents = lines.Where((line, i) => !candidateIndexes.Contains(i) && !string.IsNullOrWhiteSpace(line))
            .Select(IndentWidth).ToList();
        var indented = bodyIndents.Where(width => width > 0).ToList();
        if (indented.Count > 0 && indented.Count >= RuleThreshold * bodyIndents.Count)
        {
            var bodyIndent = indented.GroupBy(width => width).MaxBy(g => g.Count())!.Key;
            // 全書連標題都統一縮排時不套用，否則整本都找不到標題
            if (candidates.Count(c => IndentWidth(lines[c.Index]) == bodyIndent) < RuleThreshold * candidates.Count)
                Reject(candidates.Where(c => IndentWidth(lines[c.Index]) == bodyIndent), "與內文同樣縮排", rejected);
        }
    }

    private static void RejectByBlankLines(IReadOnlyList<string> lines, List<Candidate> candidates, Dictionary<int, string> rejected)
    {
        var firstTextLine = Enumerable.Range(0, lines.Count).First(i => !string.IsNullOrWhiteSpace(lines[i]));
        // 緊接在一組標題之下（例如卷名下一行就是章名）時，看那組標題的第一行前面是不是空行；依行序算，所以前一個候選行已有結果
        var standsApart = new HashSet<int>();
        foreach (var index in candidates.Select(c => c.Index))
        {
            if (index == firstTextLine || string.IsNullOrWhiteSpace(lines[index - 1]) || standsApart.Contains(index - 1))
                standsApart.Add(index);
        }
        if (standsApart.Count >= RuleThreshold * candidates.Count)
            Reject(candidates.Where(c => !standsApart.Contains(c.Index)), "前一行不是空行", rejected);
    }

    /// <summary>行首空白寬度：全形空白算 2，其他空白算 1。</summary>
    private static int IndentWidth(string line) =>
        line.TakeWhile(char.IsWhiteSpace).Sum(ch => ch == '\u3000' ? 2 : 1);

    /// <summary>
    /// §4.3 第 3 點（孤立標題保護），判斷層級前以單位統計：某個單位全書只有一個候選時必須是分隔型。
    /// 只算通過版面規律的候選（章節編修規格 §3.1），已被版面規律剔除的行不算數。
    /// 判斷層級後以層統計的那一次不必另做，前提是兩次統計同一組候選（通過版面規律、未被這裡剔除）：
    /// 層級只給這組候選的單位，所以某一層只有一個候選時，其單位也只有這一個，已在這裡檢查過。
    /// </summary>
    private static void RejectLoneAttached(List<Candidate> candidates, Dictionary<int, string> rejected)
    {
        // 要比寫法的只有中文編號式，一定有單位
        foreach (var unit in candidates.Where(c => c.Style != Style.Unchecked && !rejected.ContainsKey(c.Index)).GroupBy(c => c.Unit!))
        {
            if (unit.Count() == 1)
                Reject(unit.Where(c => !c.IsSeparated), $"全書只有這一個{unit.Key}標題，且編號後直接接文字", rejected);
        }
    }

    /// <summary>§4.3 第 2 點：編號式要與同一層多數的寫法相同（同一層的所有單位一起多數決）。</summary>
    private static void RejectByStyle(IEnumerable<IEnumerable<Candidate>> levels, Dictionary<int, string> rejected)
    {
        foreach (var level in levels.Select(l => l.Where(c => c.Style != Style.Unchecked).ToList()).Where(l => l.Count > 1))
        {
            var mainStyle = level.Count(c => c.IsSeparated) * 2 >= level.Count ? Style.Separated : Style.Attached;
            Reject(level.Where(c => c.Style != mainStyle && c.Style != Style.EndsAtUnit), "寫法與其他標題不同", rejected);
        }
    }

    /// <summary><see cref="Restarts"/> 是在已採用的上層標題後從 1 重編，開始編號序列新的一段；其餘的 <see cref="StartsRun"/> 仍在同一段。</summary>
    private enum Link { Continues, StartsRun, Restarts, Breaks }

    /// <summary>
    /// §4.3 第 4 點：同一層（所有單位共用一個序列）的編號要接得上，接不上的不採用。最後剔除全書第一段不足 3 個、且不從 1 開始的序列。
    /// <paramref name="restartsAfter"/> 是已採用的上層標題的行索引（遞增），編號可在其後從 1 重新開始。回傳採用者的行索引。
    /// <paramref name="sequenceOf"/> 記下每個候選行所屬序列一段的代號：該段第一個標題的行號。
    /// </summary>
    private static List<int> AcceptNumbering(
        List<Candidate> eligible, List<int> restartsAfter, Dictionary<int, string> rejected, Dictionary<int, int> sequenceOf)
    {
        var firstRun = new List<Candidate>();
        var accepted = new List<int>();
        int? last = null;
        var runCount = 0;
        var nextRestart = 0;
        // 上層標題之後先出現接不上的雜號時，重編的機會留給之後的標題
        var restartAllowed = false;
        var sequence = 0;
        for (var i = 0; i < eligible.Count; i++)
        {
            for (; nextRestart < restartsAfter.Count && restartsAfter[nextRestart] < eligible[i].Index; nextRestart++)
                restartAllowed = true;

            var link = LinkOf(eligible, i, last, restartAllowed);
            if (link == Link.Breaks)
            {
                rejected[eligible[i].Index] = $"與上一{DisplayName(eligible[i].Unit!)}編號接不上";
                continue;
            }
            if (link is Link.StartsRun or Link.Restarts) runCount++;
            if (last is null || link == Link.Restarts) sequence = eligible[i].Index + 1;
            sequenceOf[eligible[i].Index] = sequence;
            if (runCount == 1) firstRun.Add(eligible[i]);
            accepted.Add(eligible[i].Index);
            last = eligible[i].Number;
            restartAllowed = false;
        }

        if (firstRun.Count is > 0 and < 3 && firstRun[0].Number != 1)
        {
            Reject(firstRun, "開頭的編號與後文接不上", rejected);
            accepted.RemoveAll(index => firstRun.Any(c => c.Index == index));
        }
        return accepted;
    }

    /// <summary>
    /// 加 1 或同號上下章接續上一個；全書第一個、已採用的上層標題之後的 1、
    /// 或與其後兩個同層候選構成連續 3 個遞增編號（原書漏章或重複章號）時，從這裡開始新的一串。
    /// 其中只有上層標題之後的 1 是重編（<see cref="Link.Restarts"/>），開始編號序列新的一段；重新接上仍在同一段，所以重複章號比得到。
    /// </summary>
    private static Link LinkOf(List<Candidate> eligible, int i, int? last, bool restartAllowed)
    {
        var n = eligible[i].Number!.Value;
        if (last is null) return Link.StartsRun;
        if (n == last + 1 || (n == last && PartOf(eligible[i].Text) is not null)) return Link.Continues;
        if (restartAllowed && n == 1) return Link.Restarts;
        var rejoins = i + 2 < eligible.Count && eligible[i + 1].Number == n + 1 && eligible[i + 2].Number == n + 2;
        return rejoins ? Link.StartsRun : Link.Breaks;
    }

    /// <summary>同號上下章的「上」「中」「下」「續」（全形或半形括號）；不是時為 null。</summary>
    private static string? PartOf(string title) =>
        new[] { "上", "中", "下", "續" }.FirstOrDefault(part => title.Contains($"（{part}）") || title.Contains($"({part})"));

    private static void Reject(IEnumerable<Candidate> candidates, string reason, Dictionary<int, string> rejected)
    {
        foreach (var c in candidates)
            rejected.TryAdd(c.Index, reason);
    }

    /// <summary>
    /// 每個採用的標題開始新的章節；第一個標題之前的段落歸入 introduction。未採用的候選行與被刪除的章節標題照常是內文。
    /// 被刪除的第一個章節（<paramref name="firstHeading"/> 起）接在簡介頁之後，另外放（§6.2）。
    /// 具名式標題在最下層（章節編修規格 §1.5）；只有具名式標題的書只有一層。
    /// </summary>
    private static ChapterSplit SplitAtHeadings(
        IReadOnlyList<string> lines, List<Candidate> headings, int firstHeading, Dictionary<string, int> levelOf,
        Dictionary<int, int> sequenceOf, List<SuspectedHeading> suspects)
    {
        var bottom = levelOf.Values.DefaultIfEmpty(1).Max();
        var byIndex = headings.ToDictionary(h => h.Index);
        var introduction = new List<string>();
        var deletedBeforeFirst = new List<string>();
        var chapters = new List<TxtChapter>();
        var current = introduction;
        for (var i = 0; i < lines.Count; i++)
        {
            if (i == firstHeading && current == introduction)
                current = deletedBeforeFirst;
            if (byIndex.TryGetValue(i, out var heading))
            {
                current = [];
                var level = heading.Unit is null ? bottom : levelOf[heading.Unit];
                var number = heading.Number is { } n && sequenceOf.TryGetValue(i, out var sequence)
                    ? new ChapterNumber(sequence, n, PartOf(lines[i])) : null;   // 改標題不影響編號重複的比對，看原文
                chapters.Add(new TxtChapter(heading.Text, current, i + 1, level, IsUpper: level < bottom, heading.Unit, number));
            }
            else if (lines[i].Trim() is { Length: > 0 } paragraph)
            {
                current.Add(paragraph);
            }
        }
        return new ChapterSplit(introduction, chapters, suspects, SplitByLength: false) { DeletedBeforeFirst = deletedBeforeFirst };
    }

    /// <summary>§4.7：約每 10,000 字（不含空白）分一段，只在段落之間切，命名「第 1 段」「第 2 段」…</summary>
    private static List<TxtChapter> SplitByLength(IReadOnlyList<string> lines)
    {
        var segments = new List<TxtChapter>();
        List<string>? current = null;
        var length = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Trim() is not { Length: > 0 } paragraph) continue;
            if (current is null)
            {
                current = [];
                segments.Add(new TxtChapter($"第 {segments.Count + 1} 段", current, i + 1));
                length = 0;
            }
            current.Add(paragraph);
            length += CharCount(paragraph);
            if (length >= SegmentLength) current = null;
        }
        return segments;
    }

    /// <summary>字數：不含空白字元。長度分段與章節預覽都用這個算法。</summary>
    public static int CharCount(string text) => text.Count(ch => !char.IsWhiteSpace(ch));
}
