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
}
