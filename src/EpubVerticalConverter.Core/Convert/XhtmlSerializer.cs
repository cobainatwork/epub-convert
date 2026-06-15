using System.Text.RegularExpressions;
using AngleSharp;
using AngleSharp.Dom;
using AngleSharp.Xhtml;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>
/// 把 AngleSharp 文件序列化為 polyglot-safe 的 XHTML：
/// (1) 還原被 HtmlParser 變成 bogus 註解的 XML 宣告；
/// (2) 把自閉合的「非 void」空元素（如 &lt;title/&gt;、&lt;div/&gt;）展開為明確開合標籤，
///     避免 HTML5 再解析時 &lt;title/&gt; 等 RCDATA 元素吞掉整份文件。
/// </summary>
internal static class XhtmlSerializer
{
    private static readonly Regex BogusXmlComment =
        new(@"^\s*<!--\?xml.*?\?-->\s*", RegexOptions.Singleline | RegexOptions.Compiled);

    // HTML void 元素：維持自閉合即可，不需開合
    private static readonly HashSet<string> Void = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input",
        "link", "meta", "param", "source", "track", "wbr",
    };

    // 比對自閉合標籤：<tag ...attrs.../>
    private static readonly Regex SelfClosing =
        new(@"<(?<tag>[a-zA-Z][a-zA-Z0-9]*)(?<attrs>(?:""[^""]*""|'[^']*'|[^>""'])*?)\s*/>",
            RegexOptions.Compiled);

    public static string ToXhtml(IDocument doc)
    {
        var html = doc.ToHtml(XhtmlMarkupFormatter.Instance);
        html = BogusXmlComment.Replace(html, "");
        html = ExpandNonVoidSelfClosing(html);
        return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + html;
    }

    private static string ExpandNonVoidSelfClosing(string html) =>
        SelfClosing.Replace(html, m =>
        {
            var tag = m.Groups["tag"].Value;
            if (Void.Contains(tag)) return m.Value;          // void：保持 <br/>、<img/> 等
            return $"<{tag}{m.Groups["attrs"].Value}></{tag}>"; // 非 void：<title/> → <title></title>
        });
}
