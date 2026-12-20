using System.Text.RegularExpressions;

namespace EpubVerticalConverter.Core.Txt;

/// <summary>疑似標題：仍當內文輸出，記下行號（從 1 起算）、原文與原因，供章節預覽列出。</summary>
public sealed record SuspectedHeading(int LineNumber, string Text, string Reason);

/// <summary>章節切分的結果。<see cref="Chapters"/> 依閱讀順序列出卷、章或段；<see cref="SplitByLength"/> 表示找不到標題而改依長度分段。</summary>
internal sealed record ChapterSplit(
    List<string> Introduction, List<TxtChapter> Chapters, List<SuspectedHeading> Suspects, bool SplitByLength);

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
        @"^\s*第(?<num>[0-9０-９]{1,9}|[零〇一二三四五六七八九十百千萬万兩两廿卅]{1,9})(?:(?<chapter>[章回節节話话折幕])|[卷捲部集篇])(?<rest>.*)$",
        RegexOptions.Compiled);

    private static readonly Regex Named = new(
        @"^(?:序|序章|序言|楔子|引子|前言|後記|后记|尾聲|尾声|番外|附錄|附录|完本感言)(?:[\s:：].*)?$",
        RegexOptions.Compiled);

    private static readonly Regex English = new(
        @"^chapter\s*[:.]?\s*(?<num>[0-9０-９]{1,9})(?![0-9０-９])", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private enum Level { Volume, Chapter }

    /// <summary>
    /// §4.2 C 編號式單位字之後接什麼。<see cref="EndsAtUnit"/>（例如只有「第一章」）屬分隔型，但與兩種主寫法都算一致。
    /// 英文與具名式不比寫法，為 <see cref="Unchecked"/>。
    /// </summary>
    private enum Style { Unchecked, Separated, EndsAtUnit, Attached }

    /// <param name="Number">編號；具名式為 null。</param>
    private sealed record Candidate(int Index, string Text, Level Level, int? Number, Style Style)
    {
        public bool IsSeparated => Style is Style.Separated or Style.EndsAtUnit;
    }

    public static ChapterSplit Split(IReadOnlyList<string> lines)
    {
        var candidates = FindCandidates(lines);
        var rejected = new Dictionary<int, string>();
        RejectByLayout(lines, candidates, rejected);
        RejectByStyle(candidates, rejected);

        // 卷先判斷完：只有已採用的卷標題能讓章號重編
        var volumes = AcceptNumbering(Eligible(candidates, Level.Volume, rejected), [], rejected);
        AcceptNumbering(Eligible(candidates, Level.Chapter, rejected), volumes, rejected);
        var headings = candidates.Where(c => !rejected.ContainsKey(c.Index)).ToDictionary(c => c.Index);

        var suspects = candidates.Where(c => rejected.ContainsKey(c.Index))
            .Select(c => new SuspectedHeading(c.Index + 1, c.Text, rejected[c.Index])).ToList();
        return headings.Count == 0
            ? new ChapterSplit([], SplitByLength(lines), suspects, SplitByLength: true)
            : SplitAtHeadings(lines, headings, suspects);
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
        {
            var level = numbered.Groups["chapter"].Success ? Level.Chapter : Level.Volume;
            return new Candidate(index, text, level, number, StyleOf(numbered.Groups["rest"].Value));
        }
        if (English.Match(text) is { Success: true } english)
            return new Candidate(index, text, Level.Chapter, ChineseNumber.Parse(english.Groups["num"].Value), Style.Unchecked);
        if (Named.IsMatch(text))
            return new Candidate(index, text, Level.Chapter, Number: null, Style.Unchecked);
        return null;
    }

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

    /// <summary>§4.3 第 2、3 點：編號式要與該級多數的寫法相同；該級全書只有一個候選時必須是分隔型。</summary>
    private static void RejectByStyle(List<Candidate> candidates, Dictionary<int, string> rejected)
    {
        foreach (var level in candidates.Where(c => c.Style != Style.Unchecked).GroupBy(c => c.Level))
        {
            if (level.Count() == 1)
            {
                Reject(level.Where(c => !c.IsSeparated), $"全書只有這一個{UnitName(level.Key)}標題，且編號後直接接文字", rejected);
                continue;
            }
            var mainStyle = level.Count(c => c.IsSeparated) * 2 >= level.Count() ? Style.Separated : Style.Attached;
            Reject(level.Where(c => c.Style != mainStyle && c.Style != Style.EndsAtUnit), "寫法與其他標題不同", rejected);
        }
    }

    private static string UnitName(Level level) => level == Level.Volume ? "卷" : "章";

    private static List<Candidate> Eligible(List<Candidate> candidates, Level level, Dictionary<int, string> rejected) =>
        candidates.Where(c => c.Level == level && c.Number is not null && !rejected.ContainsKey(c.Index)).ToList();

    private enum Link { Continues, StartsRun, Breaks }

    /// <summary>
    /// §4.3 第 4 點：同一級的編號要接得上，接不上的不採用。最後剔除全書第一段不足 3 個、且不從 1 開始的序列。
    /// <paramref name="restartsAfter"/> 是已採用卷標題的行索引，章號可在其後從 1 重新開始。回傳採用者的行索引。
    /// </summary>
    private static List<int> AcceptNumbering(List<Candidate> eligible, List<int> restartsAfter, Dictionary<int, string> rejected)
    {
        var firstRun = new List<Candidate>();
        var accepted = new List<int>();
        int? last = null;
        var runCount = 0;
        var nextRestart = 0;
        // 卷之後先出現接不上的雜號時，重編的機會留給之後的章
        var restartAllowed = false;
        for (var i = 0; i < eligible.Count; i++)
        {
            for (; nextRestart < restartsAfter.Count && restartsAfter[nextRestart] < eligible[i].Index; nextRestart++)
                restartAllowed = true;

            var link = LinkOf(eligible, i, last, restartAllowed);
            if (link == Link.Breaks)
            {
                rejected[eligible[i].Index] = $"與上一{UnitName(eligible[i].Level)}編號接不上";
                continue;
            }
            if (link == Link.StartsRun) runCount++;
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
    /// 加 1 或同號上下章接續上一個；全書第一個、已採用的卷之後的 1、
    /// 或與其後兩個同級候選構成連續 3 個遞增編號（原書漏章或重複章號）時，從這裡開始新的一段。
    /// </summary>
    private static Link LinkOf(List<Candidate> eligible, int i, int? last, bool restartAllowed)
    {
        var n = eligible[i].Number!.Value;
        if (last is null) return Link.StartsRun;
        if (n == last + 1 || (n == last && IsPartOfSameChapter(eligible[i].Text))) return Link.Continues;
        if (restartAllowed && n == 1) return Link.StartsRun;
        var rejoins = i + 2 < eligible.Count && eligible[i + 1].Number == n + 1 && eligible[i + 2].Number == n + 2;
        return rejoins ? Link.StartsRun : Link.Breaks;
    }

    private static bool IsPartOfSameChapter(string title) =>
        new[] { "上", "中", "下", "續" }.Any(part => title.Contains($"（{part}）") || title.Contains($"({part})"));

    private static void Reject(IEnumerable<Candidate> candidates, string reason, Dictionary<int, string> rejected)
    {
        foreach (var c in candidates)
            rejected.TryAdd(c.Index, reason);
    }

    /// <summary>每個採用的標題開始新的一卷或一章；第一個標題之前的段落歸入 introduction。未採用的候選行照常是內文。</summary>
    private static ChapterSplit SplitAtHeadings(IReadOnlyList<string> lines, Dictionary<int, Candidate> headings, List<SuspectedHeading> suspects)
    {
        var introduction = new List<string>();
        var chapters = new List<TxtChapter>();
        var current = introduction;
        for (var i = 0; i < lines.Count; i++)
        {
            if (headings.TryGetValue(i, out var heading))
            {
                current = [];
                chapters.Add(new TxtChapter(heading.Text, current, i + 1, IsVolume: heading.Level == Level.Volume));
            }
            else if (lines[i].Trim() is { Length: > 0 } paragraph)
            {
                current.Add(paragraph);
            }
        }
        return new ChapterSplit(introduction, chapters, suspects, SplitByLength: false);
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
