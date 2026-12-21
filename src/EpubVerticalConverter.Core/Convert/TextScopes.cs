using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>
/// 標點正規化的處理範圍：一個區塊元素自己的行內文字（不含子區塊內的文字），被子區塊隔開的前後各算一個範圍。
/// 引號配對與「中文鄰居」「緊鄰字元」都只看同一範圍內的文字，範圍頭尾就是段落頭尾。
/// </summary>
internal static class TextScopes
{
    /// <summary>刪除記號：轉換後變短（...→……）時，多出的位置填這個字元，寫回時拿掉，讓各位置與文字節點的對應不變。</summary>
    public const char Removed = '\0';

    private static readonly HashSet<string> BlockElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "body", "p", "div", "h1", "h2", "h3", "h4", "h5", "h6", "li", "ul", "ol", "dl", "dt", "dd",
        "blockquote", "section", "article", "aside", "header", "footer", "nav", "figure", "figcaption",
        "table", "tr", "td", "th", "caption", "pre", "address",
    };

    /// <summary>依文件順序列出每個範圍的文字節點；跳過非內文元素。每個文字節點只屬於一個範圍。</summary>
    public static List<List<IText>> Of(INode root)
    {
        var scopes = new List<List<IText>>();
        var current = new List<IText>();
        void Close()
        {
            if (current.Count > 0) scopes.Add(current);
            current = new List<IText>();
        }
        void Walk(INode n)
        {
            foreach (var c in n.ChildNodes)
            {
                if (c is IText t) current.Add(t);
                else if (c is IElement e && !TextConverter.IsNonProseElement(e))
                {
                    bool block = BlockElements.Contains(e.LocalName);
                    if (block) Close();
                    Walk(e);
                    if (block) Close();
                }
            }
        }
        Walk(root);
        Close();
        return scopes;
    }

    /// <summary>
    /// 只比對前後緊鄰字元都不是 ASCII 可見字元（U+0021–U+007E）的一串：3.14、12:30、X5、iPhone15、UTF-8、C++ 都不是獨立的一串。
    /// 用在範圍串起來的整段文字上，才看得到相鄰文字節點的字元。
    /// </summary>
    public static Regex Standalone(string run) => new($@"(?<![\x21-\x7E]){run}(?![\x21-\x7E])", RegexOptions.Compiled);

    public static string Join(List<IText> texts) => string.Concat(texts.Select(t => t.TextContent));

    /// <summary>依各文字節點原本的長度把整串切回去，拿掉刪除記號。</summary>
    public static void WriteBack(List<IText> texts, char[] chars)
    {
        int start = 0;
        foreach (var t in texts)
        {
            int length = t.TextContent.Length;
            var replaced = new string(chars, start, length).Replace(Removed.ToString(), "");
            if (replaced != t.TextContent) t.TextContent = replaced;
            start += length;
        }
    }
}
