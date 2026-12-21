using AngleSharp.Html.Parser;
using EpubVerticalConverter.Core.Convert;
using Xunit;

public class PunctuationNormalizerTests
{
    private static string Run(string bodyHtml, bool fullWidth = true,
        bool tcy = true, bool quotes = true, bool upright = true)
    {
        var doc = new HtmlParser().ParseDocument($"<body>{bodyHtml}</body>");
        new PunctuationNormalizer(fullWidth, tcy, quotes, upright).Normalize(doc.Body!);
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
        // \u2019 是彎引號形式的撇號；直撇號 ' 本來就不在引號對照表內，測不到這條規則
        Assert.Equal("don\u2019t", Run("don\u2019t", fullWidth: false, tcy: false));
    }

    [Fact]
    public void Wraps_two_to_four_digit_runs_with_tcy()
    {
        Assert.Equal("<span class=\"tcy\">2024</span>年", Run("2024年", fullWidth: false, quotes: false));
    }

    [Theory]
    [InlineData("12:30")]
    [InlineData("iPhone15")]
    [InlineData("X15")]
    [InlineData("UTF-16")]
    public void Does_not_wrap_digits_next_to_ascii_visible_characters(string text)
    {
        Assert.Equal(text, Run(text, fullWidth: false, quotes: false));
    }

    [Fact]
    public void Wraps_digits_next_to_spaces_or_fullwidth_brackets()
    {
        Assert.Equal("第 <span class=\"tcy\">12</span> 章", Run("第 12 章", fullWidth: false, quotes: false));
        Assert.Equal("（<span class=\"tcy\">2024</span>）", Run("（2024）", fullWidth: false, quotes: false));
    }

    [Fact]
    public void Does_not_wrap_digits_that_are_already_wrapped()
    {
        // 已轉換過的書再轉一次：不可包成巢狀的 span
        const string alreadyWrapped = "<span class=\"tcy\">2024</span>年";
        Assert.Equal(alreadyWrapped, Run(alreadyWrapped, fullWidth: false, quotes: false));

        const string wrappedWithInnerMarkup = "<span class=\"tcy\"><b>2024</b></span>年";
        Assert.Equal(wrappedWithInnerMarkup, Run(wrappedWithInnerMarkup, fullWidth: false, quotes: false));
    }

    [Fact]
    public void Does_not_wrap_single_or_long_digits()
    {
        Assert.Equal("第5章", Run("第5章", fullWidth: false, quotes: false, upright: false));
        Assert.Equal("12345", Run("12345", fullWidth: false, quotes: false, upright: false));
    }

    [Fact]
    public void FullWidth_punctuation_only_next_to_cjk()
    {
        Assert.Equal("你好，世界！", Run("你好,世界!", tcy: false, quotes: false));
        Assert.Equal("3.14", Run("3.14", tcy: false, quotes: false));
        Assert.Equal("12:30", Run("12:30", tcy: false, quotes: false));
    }

    [Fact]
    public void Converts_single_curly_quotes_to_white_corner_brackets()
    {
        Assert.Equal("他說『你好』。", Run("他說‘你好’。", fullWidth:false, tcy:false));
    }

    [Fact]
    public void Converts_parentheses_to_fullwidth_next_to_cjk()
    {
        Assert.Equal("中文（註）", Run("中文(註)", tcy:false, quotes:false));
    }

    [Fact]
    public void FullWidth_triggered_by_single_cjk_side()
    {
        Assert.Equal("中文，abc", Run("中文,abc", tcy:false, quotes:false));   // 左側 CJK
        Assert.Equal("abc！中文", Run("abc!中文", tcy:false, quotes:false));   // 右側 CJK
    }

    [Fact]
    public void Skips_text_inside_script_and_style()
    {
        // 若沒跳過，逗號鄰接 CJK 會被轉全形；跳過則原樣保留
        Assert.Equal("<script>你好,世界</script>", Run("<script>你好,世界</script>", tcy:false, quotes:false));
        Assert.Equal("<style>“x”</style>", Run("<style>“x”</style>", fullWidth:false, tcy:false));
    }

    [Fact]
    public void Pairs_straight_double_quotes_into_corner_brackets()
    {
        Assert.Equal("<p>他說「你好」</p>", Run("<p>他說\"你好\"</p>", fullWidth: false, tcy: false));
    }

    [Fact]
    public void Pairs_nested_straight_quotes()
    {
        Assert.Equal("<p>「他說『好』吧」</p>", Run("<p>\"他說'好'吧\"</p>", fullWidth: false, tcy: false));
    }

    [Fact]
    public void Pairs_straight_quotes_across_inline_formatting()
    {
        Assert.Equal("<p>「他說<b>好</b>」</p>", Run("<p>\"他說<b>好</b>\"</p>", fullWidth: false, tcy: false));
    }

    [Fact]
    public void Odd_straight_quotes_stay_only_in_their_paragraph()
    {
        // 外層 div 不是配對範圍：第一段少打一個引號，不影響第二段
        Assert.Equal("<div><p>\"他說\"好\"</p><p>「你好」</p></div>",
            Run("<div><p>\"他說\"好\"</p><p>\"你好\"</p></div>", fullWidth: false, tcy: false));
    }

    [Fact]
    public void Pairs_straight_quotes_in_a_blocks_own_text_beside_child_blocks()
    {
        Assert.Equal("<div>他說「好」<p>段</p></div>",
            Run("<div>他說\"好\"<p>段</p></div>", fullWidth: false, tcy: false));
        // 子區塊前後的文字各自成一個範圍，引號不跨段配對
        Assert.Equal("<div>他說\"好<p>段</p>\"</div>",
            Run("<div>他說\"好<p>段</p>\"</div>", fullWidth: false, tcy: false));
    }

    [Fact]
    public void Odd_count_of_one_quote_kind_keeps_only_that_kind()
    {
        Assert.Equal("<p>「他說'好」</p>", Run("<p>\"他說'好\"</p>", fullWidth: false, tcy: false));
    }

    [Fact]
    public void Apostrophes_are_not_straight_quotes()
    {
        Assert.Equal("<p>「don't」與『It's』</p>",
            Run("<p>\"don't\"與'It's'</p>", fullWidth: false, tcy: false));
    }

    [Fact]
    public void Decade_apostrophes_are_not_straight_quotes()
    {
        Assert.Equal("<p>'80s與'90s</p>", Run("<p>'80s與'90s</p>", fullWidth: false, tcy: false, upright: false));
    }

    [Fact]
    public void Leaves_straight_quotes_in_paragraph_without_cjk()
    {
        Assert.Equal("<p>He said \"hi\"</p>", Run("<p>He said \"hi\"</p>", fullWidth: false, tcy: false));
    }

    [Fact]
    public void Straight_quotes_inside_style_are_not_counted()
    {
        // 若計入 style 裡的單一 "，總數變單數，整段會保留原樣
        Assert.Equal("<p>「好」<style>q{quotes:\"}</style></p>",
            Run("<p>\"好\"<style>q{quotes:\"}</style></p>", fullWidth: false, tcy: false));
    }

    [Fact]
    public void Leaves_straight_quotes_when_quote_normalization_is_off()
    {
        Assert.Equal("<p>他說\"你好\"</p>", Run("<p>他說\"你好\"</p>", fullWidth: false, tcy: false, quotes: false));
    }

    [Fact]
    public void Straight_quote_pairing_is_idempotent()
    {
        const string expected = "<div><p>「他說『好』」</p><p>\"單\"數\"</p></div>";
        Assert.Equal(expected, Run("<div><p>\"他說'好'\"</p><p>\"單\"數\"</p></div>"));
        Assert.Equal(expected, Run(expected));
    }

    [Fact]
    public void Does_not_wrap_decimal_or_thousands_digits()
    {
        Assert.Equal("3.14", Run("3.14", fullWidth:false, quotes:false));
        Assert.Equal("1,000", Run("1,000", fullWidth:false, quotes:false));
    }

    [Fact]
    public void Converts_dot_runs_next_to_cjk_to_ellipsis()
    {
        Assert.Equal("好……", Run("好...", tcy:false, quotes:false));
        Assert.Equal("好……", Run("好......", tcy:false, quotes:false));
    }

    [Fact]
    public void Converts_tilde_runs_next_to_cjk_as_a_whole()
    {
        Assert.Equal("好～", Run("好~", tcy:false, quotes:false));
        Assert.Equal("你好～～", Run("你好~~", tcy:false, quotes:false));
    }

    [Fact]
    public void Keeps_dots_and_tildes_in_english()
    {
        Assert.Equal("Wait... what", Run("Wait... what", tcy:false, quotes:false));
        Assert.Equal("Hello world...", Run("Hello world...", tcy:false, quotes:false));
        Assert.Equal("about ~5 km", Run("about ~5 km", tcy:false, quotes:false));
        // 段落開頭、結尾不算中文鄰居；第一個非空格字元是英文
        Assert.Equal("中文 Hello world...", Run("中文 Hello world...", tcy:false, quotes:false));
    }

    [Fact]
    public void Ellipsis_and_tilde_need_fullwidth_option_and_are_stable()
    {
        Assert.Equal("好...你好~", Run("好...你好~", fullWidth:false, tcy:false, quotes:false));
        Assert.Equal("好……你好～～", Run("好……你好～～", tcy:false, quotes:false));
        Assert.Equal("3.14", Run("3.14", tcy:false, quotes:false));
    }

    [Theory]
    [InlineData("第1章", "第１章")]
    [InlineData("第 1 章", "第 １ 章")]
    [InlineData("12345人", "１２３４５人")]
    [InlineData("共 1", "共 １")]                  // 一側有中文鄰居就夠
    public void Makes_one_digit_and_five_or_more_digit_runs_upright_next_to_chinese(string text, string expected)
    {
        Assert.Equal(expected, Run(text, fullWidth: false, quotes: false));
    }

    [Fact]
    public void Leaves_two_to_four_digit_runs_to_tcy()
    {
        Assert.Equal("<span class=\"tcy\">2024</span>年", Run("2024年", fullWidth: false, quotes: false));
        // 關掉縱中橫時，2–4 位維持半形，不因英數字直立變成全形
        Assert.Equal("2024年", Run("2024年", fullWidth: false, tcy: false, quotes: false));
    }

    [Theory]
    [InlineData("約3.14倍")]
    [InlineData("共1,000人")]
    [InlineData("在12:30時")]
    [InlineData("X5型")]
    [InlineData("CO2排放")]
    [InlineData("UTF-8編碼")]
    [InlineData("Chapter 1")]
    [InlineData("page 12345")]
    public void Does_not_make_digits_upright_next_to_ascii_or_without_chinese_neighbor(string text)
    {
        Assert.Equal(text, Run(text, tcy: false, quotes: false));
    }

    [Fact]
    public void Sees_brackets_already_made_fullwidth_as_chinese_neighbors()
    {
        Assert.Equal("見（１）說明", Run("見(1)說明", tcy: false, quotes: false));
        Assert.Equal("見（１）說明", Run("見（1）說明", fullWidth: false, tcy: false, quotes: false));
    }

    [Fact]
    public void Upright_digits_need_the_option_and_are_stable()
    {
        Assert.Equal("第1章", Run("第1章", fullWidth: false, quotes: false, upright: false));
        Assert.Equal("第１章１２３４５人", Run("第１章１２３４５人", quotes: false));
    }

    [Theory]
    [InlineData("A級", "Ａ級")]
    [InlineData("x光", "ｘ光")]
    [InlineData("看 CEO 的信", "看 ＣＥＯ 的信")]
    [InlineData("NBA球員", "ＮＢＡ球員")]
    public void Makes_single_letters_and_short_capital_abbreviations_upright_next_to_chinese(string text, string expected)
    {
        Assert.Equal(expected, Run(text, quotes: false));
    }

    [Theory]
    [InlineData("NASA總部")]
    [InlineData("Mr王")]
    [InlineData("新的iPhone")]
    [InlineData("Plan A")]
    [InlineData("I am")]
    [InlineData("USA is")]
    [InlineData("穿T-shirt")]
    [InlineData("寄E-mail")]
    [InlineData("用CD-ROM")]
    [InlineData("學C++")]
    [InlineData("學C#")]
    [InlineData("他說don't")]
    public void Leaves_other_english_sideways(string text)
    {
        Assert.Equal(text, Run(text, tcy: false));
    }

    [Theory]
    [InlineData("<p><b>iPhone</b>15年</p>", "<p><b>iPhone</b>15年</p>")]
    [InlineData("<p><b>iPhone</b>5代</p>", "<p><b>iPhone</b>5代</p>")]
    [InlineData("<p>型號X<b>15</b></p>", "<p>型號X<b>15</b></p>")]
    [InlineData("<p>穿T<b>-shirt</b></p>", "<p>穿T<b>-shirt</b></p>")]
    [InlineData("<p>第<b>1</b>章</p>", "<p>第<b>１</b>章</p>")]
    [InlineData("<p>見(<b>1</b>)說明</p>", "<p>見（<b>１</b>）說明</p>")]
    [InlineData("<p>他說<i>...</i></p>", "<p>他說<i>……</i></p>")]
    [InlineData("<p>好<i>~</i></p>", "<p>好<i>～</i></p>")]
    public void Looks_up_neighbors_across_inline_tags(string html, string expected)
    {
        Assert.Equal(expected, Run(html));
    }

    [Fact]
    public void Paragraph_edges_are_not_neighbors()
    {
        // 前一段結尾的中文不是下一段的中文鄰居
        Assert.Equal("<p>中文</p><p>1 apple</p>", Run("<p>中文</p><p>1 apple</p>"));
    }

    [Fact]
    public void Upright_letters_need_the_option_and_are_stable()
    {
        Assert.Equal("A級", Run("A級", quotes: false, upright: false));
        Assert.Equal("Ａ級ＮＢＡ球員", Run("Ａ級ＮＢＡ球員", quotes: false));
    }
}
