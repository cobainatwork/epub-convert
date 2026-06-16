using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>解析 XHTML，僅轉換文字節點（跳過 script/style），以 XHTML 形式序列化回字串。</summary>
public sealed class TextConverter
{
    private static readonly HashSet<string> Skip =
        new(StringComparer.OrdinalIgnoreCase) { "script", "style" };

    // 含人類可讀文字的屬性，一併轉繁體
    private static readonly string[] TextAttrs = { "title", "alt", "aria-label", "summary" };

    private readonly ICharConverter _conv;
    public TextConverter(ICharConverter conv) => _conv = conv;

    public string ConvertHtml(string xhtml)
    {
        var parser = new HtmlParser();
        var doc = parser.ParseDocument(xhtml);
        var root = doc.DocumentElement;
        if (root != null)
        {
            ConvertElementAttributes(root);
            WalkAndConvert(root);
        }
        return XhtmlSerializer.ToXhtml(doc);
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
                if (Skip.Contains(el.LocalName)) continue;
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
