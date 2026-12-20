using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using EpubVerticalConverter.Core.Convert;
using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Tests.TestData;
using Xunit;
using static EpubVerticalConverter.Tests.TestData.MinimalEpub;

/// <summary>
/// 來源書中「不會執行」的內容，轉換後不得變成可執行元素。
/// 輸出一律照 EPUB 閱讀器的方式以 XML 解析後檢查，因為同一段文字以 HTML 與 XML 解析的結果不同。
/// </summary>
public class XhtmlSafetyTests
{
    private sealed class KeepText : ICharConverter
    {
        public string Convert(string input) => input;
    }

    private static string Serialize(string bodyHtml) => new TextConverter(new KeepText()).ConvertHtml(
        $"""
        <?xml version="1.0" encoding="utf-8"?>
        <!DOCTYPE html PUBLIC "-//W3C//DTD XHTML 1.1//EN" "http://www.w3.org/TR/xhtml11/DTD/xhtml11.dtd">
        <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops"><head><title>t</title></head>
        <body>{bodyHtml}</body></html>
        """);

    /// <summary>照 EPUB 閱讀器的方式解析：XML、不讀外部 DTD。</summary>
    private static XDocument AsReaderSeesIt(string xhtml)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(xhtml), settings);
        return XDocument.Load(reader);
    }

    private static int CountOf(XDocument doc, string elementName) =>
        doc.Descendants().Count(e => e.Name.LocalName == elementName);

    [Fact]
    public void Template_content_never_reaches_the_output()
    {
        var output = AsReaderSeesIt(Serialize(
            "<p>before</p><template><script>alert(1)</script><p>hidden</p></template><p>after</p>"));

        Assert.Equal(0, CountOf(output, "script"));
        Assert.DoesNotContain("hidden", output.Root!.Value);
        Assert.Contains("before", output.Root.Value);
        Assert.Contains("after", output.Root.Value);
    }

    [Theory]
    [InlineData("iframe")]
    [InlineData("noembed")]
    [InlineData("noframes")]
    [InlineData("xmp")]
    public void Text_inside_raw_text_containers_stays_text(string container)
    {
        var output = AsReaderSeesIt(Serialize($"<p>before</p><{container}><script>alert(1)</script></{container}>"));

        Assert.Equal(0, CountOf(output, "script"));
        Assert.Contains("<script>alert(1)</script>", output.Descendants().Single(e => e.Name.LocalName == container).Value);
    }

    [Fact]
    public void Refuses_a_document_whose_stylesheet_text_would_become_a_script()
    {
        // style 的內容照原樣寫出（CSS 不可跳脫）；裡面若藏著完整的 script 標籤，XML 閱讀器會把它當真
        var refusal = Assert.Throws<InvalidDataException>(() =>
            Serialize("<style><script>alert(1)</script></style><p>text</p>"));

        Assert.Contains("style", refusal.Message);
    }

    [Fact]
    public void Refuses_a_document_whose_stylesheet_text_would_become_any_element()
    {
        // 不限於 script：img 的 onerror 一樣會執行
        Assert.Throws<InvalidDataException>(() =>
            Serialize("<style><img src=\"x\" onerror=\"alert(1)\"/></style><p>text</p>"));
    }

    [Fact]
    public void Ordinary_stylesheets_are_written_unchanged()
    {
        var xhtml = Serialize("<style>/* a > b */ p > span { content: \"x\"; margin: 0 }</style><p>text</p>");

        Assert.Contains("<style>/* a > b */ p > span { content: \"x\"; margin: 0 }</style>", xhtml);
    }

    [Fact]
    public void Markup_quoted_inside_an_svg_stylesheet_stays_text()
    {
        // SVG 裡的 style 不是 HTML 的 rawtext：CDATA 包住的標籤在來源只是文字，寫出時必須跳脫
        var output = AsReaderSeesIt(Serialize(
            """
            <svg xmlns="http://www.w3.org/2000/svg"><style><![CDATA[</style><img xmlns="http://www.w3.org/1999/xhtml" src="x" onerror="alert(1)"/><style>]]></style></svg>
            """));

        Assert.Equal(0, CountOf(output, "img"));
    }

    [Fact]
    public void A_decoy_script_cannot_hide_one_smuggled_through_an_svg_stylesheet()
    {
        // 誘餌 script 讓「可執行元素數量」前後相等；真正的防線是文字不得變成標籤
        var output = AsReaderSeesIt(Serialize(
            """
            <svg xmlns="http://www.w3.org/2000/svg"><style><![CDATA[<!--]]></style><script type="text/plain"></script><style><![CDATA[--></style><script>alert(1)</script><style>]]></style></svg>
            """));

        Assert.DoesNotContain(output.Descendants(), e => e.Name.LocalName == "script" && e.Value.Contains("alert(1)"));
    }

    [Fact]
    public void Restoring_the_xml_declaration_never_deletes_document_content()
    {
        // 「<?xml >」會被解析成註解；還原 XML 宣告時不可一路刪到內文裡出現的「?-->」
        var xhtml = new TextConverter(new KeepText()).ConvertHtml(
            "<?xml ><html><head><title>t</title><script type=\"text/plain\"></script><style>?--><html xmlns=\"http://www.w3.org/1999/xhtml\">" +
            "<head><title>t</title><script>alert(1)</script><style></style></head><body><p>x</p></body></html>");

        Assert.Contains("<script type=\"text/plain\">", xhtml);
    }

    [Fact]
    public void Namespace_prefixed_scripts_the_book_really_has_do_not_trip_the_check()
    {
        var xhtml = Serialize(
            """
            <svg:svg xmlns:svg="http://www.w3.org/2000/svg"><svg:script>var a = 1;</svg:script></svg:svg><p>text</p>
            """);

        Assert.Contains("<p>text</p>", xhtml);
    }

    [Fact]
    public void A_script_that_mentions_stylesheet_markup_in_a_string_does_not_trip_the_check()
    {
        var xhtml = Serialize("<script>var s = \"<style><b></b></style>\";</script><p>text</p>");

        Assert.Contains("<p>text</p>", xhtml);
    }

    [Theory]
    [InlineData("<SCRIPT>alert(1)</SCRIPT>")]
    [InlineData("<Iframe src=\"x.xhtml\"></Iframe>")]
    public void Refuses_executable_tags_that_are_not_lowercase(string inertInXml)
    {
        // XML 區分大小寫：閱讀器把 <SCRIPT> 當成不認得的元素、不執行；HTML 解析卻會把它改成小寫的 script，輸出後就會執行
        Assert.Throws<InvalidDataException>(() => Serialize(inertInXml + "<p>text</p>"));
    }

    [Fact]
    public void Whole_book_conversion_refuses_uppercase_script_tags()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;

        Assert.Throws<InvalidDataException>(() => new ConversionPipeline(TestEnv.Tools()).Run(
            MinimalEpub.Create(dir, "<SCRIPT>alert(1)</SCRIPT><p>简体</p>"), Path.Combine(dir, "out.epub"),
            new ConversionOptions { OutputEpub = true, OutputMobi = false }, new Progress<string>(_ => { })));
    }

    [Fact]
    public void Scripts_the_book_really_has_are_kept_and_do_not_trip_the_check()
    {
        var output = AsReaderSeesIt(Serialize(
            """
            <script src="a.js"></script><noscript><script src="b.js"></script></noscript>
            <script>var markup = "<iframe></iframe>";</script>
            <p epub:type="pagebreak" id="p1">text&nbsp;&lt;&amp;</p>
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1 1"><a xmlns:xlink="http://www.w3.org/1999/xlink" xlink:href="#p1"><rect width="1" height="1"/></a></svg>
            """));

        Assert.Equal(3, CountOf(output, "script"));
        Assert.Equal(1, CountOf(output, "rect"));
        Assert.Contains("text\u00A0<&", output.Root!.Value);
    }

    [Fact]
    public void Inline_script_that_is_not_well_formed_xml_is_still_converted_as_before()
    {
        // 行內腳本含 < 與 && 時，輸出本來就不是合法 XML（既有行為，另案）；不可因為新增的檢查而讓這類書轉換失敗
        var xhtml = Serialize("<script>var ok = 1 < 2 && 3;</script><p>text</p>");

        Assert.Contains("var ok = 1 < 2 && 3;", xhtml);
        Assert.Contains("<p>text</p>", xhtml);
    }

    [Fact]
    public void Whole_book_conversion_drops_template_content()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var outEpub = Path.Combine(dir, "out.epub");
        new ConversionPipeline(TestEnv.Tools()).Run(
            MinimalEpub.Create(dir, "<p>简体</p><template><script>alert(1)</script><p>hidden</p></template>"), outEpub,
            new ConversionOptions { OutputEpub = true, OutputMobi = false }, new Progress<string>(_ => { }));

        using var zip = ZipFile.OpenRead(outEpub);
        var chapter = AsReaderSeesIt(ReadEntry(zip, "ch1.xhtml"));
        Assert.Equal(0, CountOf(chapter, "script"));
        Assert.DoesNotContain("hidden", chapter.Root!.Value);
        Assert.Contains("簡體", chapter.Root.Value);
    }
}
