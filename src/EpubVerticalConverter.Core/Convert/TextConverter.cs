using AngleSharp;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using AngleSharp.Xhtml;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>解析 XHTML，僅轉換文字節點（跳過 script/style），以 XHTML 形式序列化回字串。</summary>
public sealed class TextConverter
{
    private static readonly HashSet<string> Skip =
        new(StringComparer.OrdinalIgnoreCase) { "script", "style" };

    private readonly ICharConverter _conv;
    public TextConverter(ICharConverter conv) => _conv = conv;

    public string ConvertHtml(string xhtml)
    {
        var parser = new HtmlParser();
        var doc = parser.ParseDocument(xhtml);
        WalkAndConvert(doc.DocumentElement);
        return doc.ToHtml(XhtmlMarkupFormatter.Instance);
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
                if (Skip.Contains(((IElement)child).LocalName)) continue;
                WalkAndConvert(child);
            }
        }
    }
}
