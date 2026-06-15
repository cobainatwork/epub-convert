using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>把文字節點中連續 2–4 位數字以 &lt;span class="tcy"&gt; 包裹（縱中橫）。</summary>
internal static class DigitWrapper
{
    private static readonly Regex Run = new(@"(?<![\d.,])\d{2,4}(?![\d.,])", RegexOptions.Compiled);

    public static void Wrap(IText text)
    {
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
            var span = doc.CreateElement("span");
            span.SetAttribute("class", "tcy");
            span.TextContent = m.Value;
            frag.AppendChild(span);
            pos = m.Index + m.Length;
        }
        if (pos < s.Length)
            frag.AppendChild(doc.CreateTextNode(s[pos..]));

        parent.ReplaceChild(frag, text);
    }
}
