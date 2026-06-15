using AngleSharp.Html.Parser;
using EpubVerticalConverter.Core.Convert;
using Xunit;

public class TextConverterTests
{
    private sealed class FakeConv : ICharConverter
    {
        public string Convert(string input) =>
            input.Replace('简', '簡').Replace('体', '體');
    }

    private static string Run(string xhtml)
        => new TextConverter(new FakeConv()).ConvertHtml(xhtml);

    [Fact]
    public void Converts_text_but_preserves_tags_and_attributes()
    {
        var input = "<p class=\"简\">简体</p>";
        var output = Run(input);
        Assert.Contains("簡體", output);          // 內文已轉
        Assert.Contains("class=\"简\"", output);   // 屬性值不可被轉換
    }

    [Fact]
    public void Does_not_convert_script_or_style()
    {
        var input = "<style>.简{}</style><script>var 体=1;</script><p>简</p>";
        var output = Run(input);
        Assert.Contains(".简{}", output);        // style 內容不轉
        Assert.Contains("var 体=1;", output);    // script 內容不轉
        Assert.Contains("簡", output);            // 內文有轉
    }

    [Fact]
    public void Output_has_xml_declaration_not_bogus_comment()
    {
        var input = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<!DOCTYPE html>\n"
                  + "<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title>t</title></head>"
                  + "<body><p>简</p></body></html>";
        var output = new TextConverter(new FakeConv()).ConvertHtml(input);
        Assert.StartsWith("<?xml", output.TrimStart());
        Assert.DoesNotContain("<!--?xml", output);
    }

    [Fact]
    public void Empty_non_void_elements_are_not_self_closed()
    {
        // 空的 title/div 不可序列化為自閉合（否則 HTML5 再解析 <title/> 會吞掉整份文件）
        var input = "<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title></title></head>"
                  + "<body><div></div><p>正文</p></body></html>";
        var output = Run(input);
        Assert.Contains("<title></title>", output);
        Assert.DoesNotContain("<title />", output);
        Assert.DoesNotContain("<div />", output);
    }

    [Fact]
    public void Converts_display_attributes_and_normalizes_lang()
    {
        var input = "<html lang=\"zh-CN\"><body><img src=\"a.jpg\" alt=\"简体\" /><p title=\"简体\">x</p></body></html>";
        var output = Run(input);
        Assert.Contains("alt=\"簡體\"", output);
        Assert.Contains("title=\"簡體\"", output);
        Assert.Contains("src=\"a.jpg\"", output);     // 結構屬性不動
        Assert.Contains("lang=\"zh-TW\"", output);    // 語言碼正規化
        Assert.DoesNotContain("zh-CN", output);
    }

    [Fact]
    public void Reparsing_output_does_not_swallow_body_into_title()
    {
        // 重現使用者回報：第二次解析時本文被吞進 title、body 變空
        var input = "<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title></title>"
                  + "<link href=\"flow.css\" rel=\"stylesheet\" type=\"text/css\" /></head>"
                  + "<body><h1>出版说明</h1><p>正文段落。</p></body></html>";
        var twice = Run(Run(input));   // 模擬管線/閱讀器的二次解析
        Assert.Contains("正文段落", twice);    // 本文仍在
        Assert.DoesNotContain("&lt;", twice);  // 標籤未被轉義吞入 title
    }
}
