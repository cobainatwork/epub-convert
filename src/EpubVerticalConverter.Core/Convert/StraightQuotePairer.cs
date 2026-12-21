using AngleSharp.Dom;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>直引號配對：在最內層區塊元素內依文件順序，把 " 轉成「」、' 轉成『』。</summary>
internal static class StraightQuotePairer
{
    private static readonly HashSet<string> BlockElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "body", "p", "div", "h1", "h2", "h3", "h4", "h5", "h6", "li", "ul", "ol", "dl", "dt", "dd",
        "blockquote", "section", "article", "aside", "header", "footer", "nav", "figure", "figcaption",
        "table", "tr", "td", "th", "caption", "pre", "address",
    };

    public static void Pair(INode root)
    {
        foreach (var scope in InnermostBlocks(root))
            PairWithin(PunctuationNormalizer.CollectTextNodes(scope));
    }

    private static IEnumerable<IElement> InnermostBlocks(INode root)
    {
        var self = root is IElement e ? new[] { e } : Array.Empty<IElement>();
        return self.Concat(root.Descendants<IElement>())
            .Where(el => IsBlock(el) && !el.Descendants<IElement>().Any(IsBlock));
    }

    private static bool IsBlock(IElement el) => BlockElements.Contains(el.LocalName);

    // 範圍內的文字串成一條處理，轉換是一字換一字，再依原長度切回各文字節點
    private static void PairWithin(List<IText> texts)
    {
        var chars = string.Concat(texts.Select(t => t.TextContent)).ToCharArray();
        if (!chars.Any(Cjk.IsCjk)) return;

        PairQuote(chars, '"', '「', '」');
        PairQuote(chars, '\'', '『', '』');
        WriteBack(texts, chars);
    }

    private static void WriteBack(List<IText> texts, char[] chars)
    {
        int start = 0;
        foreach (var t in texts)
        {
            int length = t.TextContent.Length;
            var replaced = new string(chars, start, length);
            if (replaced != t.TextContent) t.TextContent = replaced;
            start += length;
        }
    }

    private static void PairQuote(char[] chars, char quote, char open, char close)
    {
        var positions = Enumerable.Range(0, chars.Length)
            .Where(i => chars[i] == quote && !IsApostrophe(chars, i))
            .ToList();
        // 單數個代表原文少打一個，無從判斷哪個落單，整個範圍保留原樣
        if (positions.Count % 2 != 0) return;
        for (int k = 0; k < positions.Count; k++)
            chars[positions[k]] = k % 2 == 0 ? open : close;
    }

    // 英文字母之間的 ' 是撇號（don't），不是引號
    private static bool IsApostrophe(char[] chars, int i) =>
        chars[i] == '\'' && i > 0 && i + 1 < chars.Length
        && PunctuationNormalizer.IsLatin(chars[i - 1]) && PunctuationNormalizer.IsLatin(chars[i + 1]);
}
