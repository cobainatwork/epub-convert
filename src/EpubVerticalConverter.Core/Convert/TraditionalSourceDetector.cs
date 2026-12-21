namespace EpubVerticalConverter.Core.Convert;

/// <summary>
/// 從內文取樣判斷原文是不是繁體（規格 docs/superpowers/specs/2026-12-21-auto-detect-traditional-design.md）。
/// 簡體專用字：s2t 會改、t2s 不會改；繁體專用字反之；兩組都改或都不改的字不計。
/// 兩者合計達下限、且繁體佔比達門檻才判為繁體；寧可不認，也不要把簡體書誤判為繁體。
/// </summary>
internal static class TraditionalSourceDetector
{
    private const int SampleHanCount = 21_000;
    private const int SegmentCount = 3;
    private const int MinDistinguishingCount = 50;
    private const double MinTraditionalShare = 0.8;

    public static bool IsTraditional(IReadOnlyList<string> contentDocumentPaths, string openCcDataDir)
    {
        var counts = CountHan(Sample(contentDocumentPaths));
        using var s2t = new OpenCcCharConverter(Path.Combine(openCcDataDir, "s2t.json"));
        using var t2s = new OpenCcCharConverter(Path.Combine(openCcDataDir, "t2s.json"));

        int simplified = 0, traditional = 0;
        // 每個不同的字只查一次，再乘上出現次數：結果與逐字查相同，跨進 OpenCC 的次數少得多
        foreach (var (han, count) in counts)
        {
            var ch = han.ToString();
            var s2tChanges = s2t.Convert(ch) != ch;
            var t2sChanges = t2s.Convert(ch) != ch;
            if (s2tChanges && !t2sChanges) simplified += count;
            else if (t2sChanges && !s2tChanges) traditional += count;
        }

        var total = simplified + traditional;
        return total >= MinDistinguishingCount && traditional >= total * MinTraditionalShare;
    }

    /// <summary>
    /// 取樣：內文檔依書脊順序分成前、中、後三段，從第 0、⌊n/3⌋、⌊2n/3⌋ 個起往後連續取，各取滿 7,000 個漢字就停，
    /// 讀到下一段的起點也停；簡體書開頭的繁體序言因此不會佔滿取樣。內文檔少於 3 個時三段起點重疊，改為從頭連續取。
    /// </summary>
    internal static IEnumerable<char> Sample(IReadOnlyList<string> contentDocumentPaths)
    {
        var n = contentDocumentPaths.Count;
        if (n < SegmentCount)
            return contentDocumentPaths.SelectMany(HanCharacters).Take(SampleHanCount);

        return Enumerable.Range(0, SegmentCount).SelectMany(segment =>
        {
            var start = segment * n / SegmentCount;
            var end = (segment + 1) * n / SegmentCount;
            return contentDocumentPaths.Take(start..end).SelectMany(HanCharacters).Take(SampleHanCount / SegmentCount);
        });
    }

    /// <summary>一個內文檔 body 裡的漢字，依文件順序；不含 head、script、style 等非內文元素。延遲讀檔，取滿後的檔案不會解析。</summary>
    private static IEnumerable<char> HanCharacters(string docPath)
    {
        var body = XhtmlSerializer.Parse(File.ReadAllText(docPath)).Body;
        if (body is null) yield break;
        foreach (var text in TextScopes.Of(body).SelectMany(scope => scope))
            foreach (var c in text.Data)
                if (Cjk.IsHan(c)) yield return c;
    }

    private static Dictionary<char, int> CountHan(IEnumerable<char> han)
    {
        var counts = new Dictionary<char, int>();
        foreach (var c in han) counts[c] = counts.GetValueOrDefault(c) + 1;
        return counts;
    }
}
