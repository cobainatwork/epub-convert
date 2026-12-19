using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>解析 XHTML，僅轉換文字節點（跳過 script/style），以 XHTML 形式序列化回字串。</summary>
public sealed class TextConverter
{
    private static readonly HashSet<string> NonProseElements =
        new(StringComparer.OrdinalIgnoreCase) { "script", "style" };

    /// <summary>內容是程式碼或樣式而非文章的元素（script/style），其文字不可轉換。</summary>
    internal static bool IsNonProseElement(IElement el) => NonProseElements.Contains(el.LocalName);

    // 含人類可讀文字的屬性，一併轉繁體
    private static readonly string[] TextAttrs = { "title", "alt", "aria-label", "summary" };

    private readonly ICharConverter _conv;
    public TextConverter(ICharConverter conv) => _conv = conv;

    public string ConvertHtml(string xhtml)
    {
        var doc = new HtmlParser().ParseDocument(xhtml);
        ConvertDocument(doc);
        return XhtmlSerializer.ToXhtml(doc);
    }

    /// <summary>就地轉換已解析文件的文字節點、顯示屬性與語言碼（不序列化）。供管線單次解析重用。</summary>
    public void ConvertDocument(IDocument doc)
    {
        var root = doc.DocumentElement;
        if (root is null) return;
        ConvertElementAttributes(root);
        WalkAndConvert(root);
    }

    private void WalkAndConvert(INode node)
    {
        foreach (var child in node.ChildNodes.ToArray())
        {
            if (child.NodeType == NodeType.Text)
            {
                child.TextContent = _conv.Convert(child.TextContent);
            }
            else if (child.NodeType == NodeType.Element)
            {
                var el = (IElement)child;
                if (IsNonProseElement(el)) continue;
                ConvertElementAttributes(el);
                WalkAndConvert(child);
            }
        }
    }

    private void ConvertElementAttributes(IElement el)
    {
        foreach (var name in TextAttrs)
        {
            var v = el.GetAttribute(name);
            if (!string.IsNullOrEmpty(v)) el.SetAttribute(name, _conv.Convert(v));
        }
        NormalizeLang(el, "lang");
        NormalizeLang(el, "xml:lang");
    }

    // 任何中文語言碼（zh, zh-CN, zh-Hans…）正規化為 zh-TW
    private static void NormalizeLang(IElement el, string attr)
    {
        var v = el.GetAttribute(attr);
        if (!string.IsNullOrEmpty(v) && v.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            el.SetAttribute(attr, "zh-TW");
    }
}
