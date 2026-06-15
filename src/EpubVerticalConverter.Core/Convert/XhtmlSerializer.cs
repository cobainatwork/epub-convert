using System.Text.RegularExpressions;
using AngleSharp;
using AngleSharp.Dom;
using AngleSharp.Xhtml;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>把 AngleSharp 文件序列化為合法 XHTML：還原被 HtmlParser 變成 bogus 註解的 XML 宣告。</summary>
internal static class XhtmlSerializer
{
    private static readonly Regex BogusXmlComment =
        new(@"^\s*<!--\?xml.*?\?-->\s*", RegexOptions.Singleline | RegexOptions.Compiled);

    public static string ToXhtml(IDocument doc)
    {
        var html = doc.ToHtml(XhtmlMarkupFormatter.Instance);
        html = BogusXmlComment.Replace(html, "");
        return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + html;
    }
}
