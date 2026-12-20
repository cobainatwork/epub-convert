using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AngleSharp;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using AngleSharp.Xhtml;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>
/// 把 AngleSharp 文件序列化為 polyglot-safe 的 XHTML：
/// (1) 還原被 HtmlParser 變成 bogus 註解的 XML 宣告；
/// (2) 把自閉合的「非 void」空元素（如 &lt;title/&gt;、&lt;div/&gt;）展開為明確開合標籤，
///     避免 HTML5 再解析時 &lt;title/&gt; 等 RCDATA 元素吞掉整份文件；
/// (3) 來源中不會執行的內容，輸出後也不會變成可執行元素（template 內容、rawtext 容器的文字）。
/// 內文以 HTML 規則解析、輸出卻由 EPUB 閱讀器以 XML 規則讀取，兩者對同一段文字的解讀不同，(3) 就是在補這個落差。
/// </summary>
internal static class XhtmlSerializer
{
    // 只比對解析器由 XML 宣告變出來的那個註解：它在第一個「>」就結束，所以中間不容許「>」，
    // 否則遇到「<?xml >」這種開頭會一路刪到內文裡第一個「?-->」，把文件前段整個吃掉
    private static readonly Regex BogusXmlComment =
        new(@"^\s*<!--\?xml[^>]*\?-->\s*", RegexOptions.Compiled);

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

    // 載入後會執行程式或另開瀏覽環境的元素
    private static readonly string[] ExecutableElements = ["script", "iframe", "object", "embed"];

    // 標籤名不是全小寫的可執行元素：例如 <SCRIPT>、<Iframe>
    private static readonly Regex NonLowercaseExecutableTag =
        new(@"<\s*/?\s*(?:[\w.-]+:)?(?!(?:script|iframe|object|embed)\b)(?i:script|iframe|object|embed)\b", RegexOptions.Compiled);

    /// <summary>
    /// 解析內文 XHTML。與 <see cref="ToXhtml"/> 成對使用。
    /// 先拒絕可執行元素的標籤名不是全小寫的文件：XML 區分大小寫，EPUB 閱讀器把 &lt;SCRIPT&gt; 當成不認得的元素而不執行，
    /// HTML 解析卻會把它改成小寫，寫出後就成了會執行的 script。合法的 XHTML 標籤名一律小寫，正常的書不會碰到。
    /// </summary>
    /// <exception cref="InvalidDataException">含有非全小寫的 script、iframe、object、embed 標籤。</exception>
    public static IDocument Parse(string xhtml)
    {
        if (NonLowercaseExecutableTag.Match(xhtml) is { Success: true } tag)
            throw new InvalidDataException($"內文含有大小寫不標準的標籤「{tag.Value.Trim()}」，轉換後會變成可執行元素，已停止轉換這本書。");
        return new HtmlParser().ParseDocument(xhtml);
    }

    /// <summary>序列化前會自文件移除所有 template 元素（見 <see cref="RemoveTemplates"/>）。</summary>
    /// <exception cref="InvalidDataException">輸出中出現來源沒有的可執行元素。</exception>
    public static string ToXhtml(IDocument doc)
    {
        RemoveTemplates(doc);

        var html = doc.ToHtml(Formatter);
        html = BogusXmlComment.Replace(html, "");
        html = ExpandNonVoidSelfClosing(html);
        var xhtml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + html;

        EnsureNoNewExecutableElements(doc, xhtml);
        return xhtml;
    }

    /// <summary>
    /// template 的內容依規範不顯示、不執行，但序列化時會被攤平成 template 之後的一般內容，
    /// 裡面的 script 因此變成會執行。沒有任何 XHTML 容器能讓內容保持不執行，所以整個元素移除。
    /// </summary>
    private static void RemoveTemplates(IDocument doc)
    {
        foreach (var template in doc.QuerySelectorAll("template").ToArray())
            template.Remove();
    }

    private static readonly XhtmlMarkupFormatter Formatter = new EscapingFormatter();

    /// <summary>
    /// 不跳脫就寫出的文字，XML 閱讀器會把裡面的「&lt;…&gt;」當成真的標籤，所以除了下述例外一律跳脫
    /// （iframe、noembed、noframes、xmp 等 rawtext 容器，以及 SVG 裡的 script／style，後者的 CDATA 內容在來源只是文字）。
    /// 例外是 HTML 的 script 與 style：解析時它們的內容一個字元都沒被解讀，原樣寫回才能與來源逐字相同，
    /// 來源若是合法 XHTML（用 &amp;lt; 或 CDATA 寫的程式）才不會被重複跳脫而壞掉。
    /// </summary>
    private sealed class EscapingFormatter : XhtmlMarkupFormatter
    {
        public override string LiteralText(ICharacterData text) =>
            text.ParentElement is IHtmlScriptElement or IHtmlStyleElement
                ? base.LiteralText(text)
                : Text(text);
    }

    /// <summary>
    /// 最後一道檢查，防的是上面的跳脫有遺漏：照 EPUB 閱讀器的方式把輸出當 XML 重新解析，
    /// style 的內容不得變成標籤（樣式表裡不會有標籤；有的話例如 img 的 onerror 就會執行），
    /// 可執行元素也不得比來源文件多。
    /// script 之內的一律不計：那段文字與來源逐字相同，閱讀器讀原書時看到的就是這樣，不是轉換造成的。
    /// 輸出不是合法 XML 時不擋：XML 閱讀器會整份拒讀，無從執行。
    /// </summary>
    private static void EnsureNoNewExecutableElements(IDocument source, string xhtml)
    {
        if (ParseAsXml(xhtml) is not { } output) return;

        var outsideScripts = output.Descendants()
            .Where(e => !e.Ancestors().Any(a => a.Name.LocalName == "script"))
            .ToList();

        if (outsideScripts.Any(e => e.Name.LocalName == "style" && e.HasElements))
            throw new InvalidDataException("內文的樣式表（style）含有轉換後會變成標籤的內容，已停止轉換這本書。");

        foreach (var name in ExecutableElements)
        {
            var inSource = source.All.Count(e => NameWithoutPrefix(e) == name);
            var inOutput = outsideScripts.Count(e => e.Name.LocalName == name);
            if (inOutput > inSource)
                throw new InvalidDataException(
                    $"內文含有轉換後會變成可執行元素 <{name}> 的內容（來源 {inSource} 個、輸出 {inOutput} 個），已停止轉換這本書。");
        }
    }

    /// <summary>來源以 HTML 規則解析，「svg:script」這種帶前綴的名稱整個算作元素名；XML 解析後的名稱不含前綴，比對前先去掉。</summary>
    private static string NameWithoutPrefix(IElement element) =>
        element.LocalName[(element.LocalName.LastIndexOf(':') + 1)..];

    private static XDocument? ParseAsXml(string xhtml)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        try
        {
            using var reader = XmlReader.Create(new StringReader(xhtml), settings);
            return XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static string ExpandNonVoidSelfClosing(string html) =>
        SelfClosing.Replace(html, m =>
        {
            var tag = m.Groups["tag"].Value;
            if (Void.Contains(tag)) return m.Value;          // void：保持 <br/>、<img/> 等
            return $"<{tag}{m.Groups["attrs"].Value}></{tag}>"; // 非 void：<title/> → <title></title>
        });
}
