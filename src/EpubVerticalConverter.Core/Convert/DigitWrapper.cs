using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>把文字節點中連續 2–4 位數字以 &lt;span class="tcy"&gt; 包裹（縱中橫）。</summary>
internal static class DigitWrapper
{
    // 緊鄰任何 ASCII 可見字元（U+0021–U+007E）就不包：12:30、iPhone15、UTF-16 都不是獨立的數字
    private static readonly Regex Run = new(@"(?<![\d\x21-\x7E])\d{2,4}(?![\d\x21-\x7E])", RegexOptions.Compiled);

    private const string TcyClass = "tcy";

    public static void Wrap(IText text)
    {
        // 已轉換過的書再轉一次時，不可把已包好的數字再包一層
        if (IsAlreadyWrapped(text)) return;

        var s = text.TextContent;
        var matches = Run.Matches(s);
        if (matches.Count == 0) return;

        var doc = text.Owner!;
        var parent = text.Parent!;
        var frag = doc.CreateDocumentFragment();
        int pos = 0;
        foreach (Match m in matches)
        {
            if (m.Index > pos)
                frag.AppendChild(doc.CreateTextNode(s[pos..m.Index]));
            frag.AppendChild(CreateTcySpan(doc, m.Value));
            pos = m.Index + m.Length;
        }
        if (pos < s.Length)
            frag.AppendChild(doc.CreateTextNode(s[pos..]));

        parent.ReplaceChild(frag, text);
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
