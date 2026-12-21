using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>把連續 2–4 位數字以 &lt;span class="tcy"&gt; 包裹（縱中橫）。</summary>
internal static class DigitWrapper
{
    // \d 也比對全形數字，前後不可再接 \d，否則５位全形數字會被切出前４位
    private static readonly Regex Run = TextScopes.Standalone(@"(?<!\d)\d{2,4}(?!\d)");

    private const string TcyClass = "tcy";

    /// <summary>在整個範圍上找數字串，才看得到相鄰文字節點的字元；跨越兩個文字節點的數字串不包。</summary>
    public static void Wrap(List<IText> scope)
    {
        var matches = Run.Matches(TextScopes.Join(scope));
        int start = 0;
        foreach (var text in scope)
        {
            int end = start + text.TextContent.Length;
            var inside = matches.Where(m => m.Index >= start && m.Index + m.Length <= end)
                .Select(m => (Index: m.Index - start, m.Length)).ToList();
            // 已轉換過的書再轉一次時，不可把已包好的數字再包一層
            if (inside.Count > 0 && !IsAlreadyWrapped(text)) WrapRuns(text, inside);
            start = end;
        }
    }

    private static void WrapRuns(IText text, List<(int Index, int Length)> runs)
    {
        var s = text.TextContent;
        var doc = text.Owner!;
        var frag = doc.CreateDocumentFragment();
        int pos = 0;
        foreach (var (index, length) in runs)
        {
            if (index > pos)
                frag.AppendChild(doc.CreateTextNode(s[pos..index]));
            frag.AppendChild(CreateTcySpan(doc, s.Substring(index, length)));
            pos = index + length;
        }
        if (pos < s.Length)
            frag.AppendChild(doc.CreateTextNode(s[pos..]));

        text.Parent!.ReplaceChild(frag, text);
    }

    // 往上找任一層：<span class="tcy"><b>2024</b></span> 也算已包好
    private static bool IsAlreadyWrapped(IText text) =>
        text.ParentElement?.Closest($"span.{TcyClass}") is not null;

    private static IElement CreateTcySpan(IDocument doc, string digits)
    {
        var span = doc.CreateElement("span");
        span.SetAttribute("class", TcyClass);
        span.TextContent = digits;
        return span;
    }
}
