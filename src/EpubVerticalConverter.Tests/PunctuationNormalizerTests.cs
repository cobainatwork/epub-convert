using AngleSharp.Html.Parser;
using EpubVerticalConverter.Core.Convert;
using Xunit;

public class PunctuationNormalizerTests
{
    private static string Run(string bodyHtml, bool fullWidth = true,
        bool tcy = true, bool quotes = true)
    {
        var doc = new HtmlParser().ParseDocument($"<body>{bodyHtml}</body>");
        new PunctuationNormalizer(fullWidth, tcy, quotes).Normalize(doc.Body!);
        return doc.Body!.InnerHtml;
    }

    [Fact]
    public void Converts_curly_quotes_to_corner_brackets()
    {
        Assert.Equal("他說「你好」。", Run("他說“你好”。", fullWidth: false, tcy: false));
    }

    [Fact]
    public void Keeps_apostrophe_between_latin_letters()
    {
        Assert.Equal("don’t", Run("don’t", fullWidth: false, tcy: false));
    }

    [Fact]
    public void Wraps_two_to_four_digit_runs_with_tcy()
    {
        Assert.Equal("<span class=\"tcy\">2024</span>年", Run("2024年", fullWidth: false, quotes: false));
    }

    [Fact]
    public void Does_not_wrap_single_or_long_digits()
    {
        Assert.Equal("第5章", Run("第5章", fullWidth: false, quotes: false));
        Assert.Equal("12345", Run("12345", fullWidth: false, quotes: false));
    }

    [Fact]
    public void FullWidth_punctuation_only_next_to_cjk()
    {
        Assert.Equal("你好，世界！", Run("你好,世界!", tcy: false, quotes: false));
        Assert.Equal("3.14", Run("3.14", tcy: false, quotes: false));
        Assert.Equal("12:30", Run("12:30", tcy: false, quotes: false));
    }
}
