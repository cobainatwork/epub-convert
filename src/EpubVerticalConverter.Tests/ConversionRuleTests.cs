using EpubVerticalConverter.Core.Convert;
using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class ConversionRuleTests
{
    public static IEnumerable<object[]> EveryRule => ConversionRule.All.Select(rule => new object[] { rule });

    /// <summary>以管線同一套方式開啟規則的轉換器，轉換一段文字後釋放。</summary>
    private static string ConvertWith(ConversionRule rule, string text)
    {
        var conv = ConversionPipeline.OpenConverter(TestEnv.Tools().OpenCcDataDir, rule.OpenCcConfig);
        using var _ = conv as IDisposable;
        return conv.Convert(text);
    }

    // 畫面下拉選單就是這份目錄；設定檔名打錯或檔案沒隨附，會在這裡而不是在使用者轉換時才發現。
    // 引擎與詞庫版本不一致時，個別設定檔也會直接開啟失敗（例：1.3.1 引擎開不了 1.4.2 的 s2t.json）。
    [Theory]
    [MemberData(nameof(EveryRule))]
    public void Every_rule_in_the_catalogue_opens_and_converts(ConversionRule rule)
    {
        var expected = rule == ConversionRule.NoConversion ? "简体" : "簡體";
        Assert.Equal(expected, ConvertWith(rule, "简体"));
    }

    [Fact]
    public void Default_rule_is_listed_first_and_is_what_options_start_with()
    {
        Assert.Same(ConversionRule.Default, ConversionRule.All[0]);
        Assert.Equal(ConversionRule.Default.OpenCcConfig, new ConversionOptions().OpenCcConfig);
    }

    [Fact]
    public void Rules_are_distinguishable_by_name_and_by_config()
    {
        Assert.All(ConversionRule.All, rule => Assert.False(string.IsNullOrWhiteSpace(rule.DisplayName)));
        Assert.Equal(ConversionRule.All.Count, ConversionRule.All.Select(r => r.DisplayName).Distinct().Count());
        Assert.Equal(ConversionRule.All.Count, ConversionRule.All.Select(r => r.OpenCcConfig).Distinct().Count());
    }

    [Fact]
    public void Every_rule_converts_differently_from_the_others()
    {
        // 兩條規則若指到同一個（或行為相同的）設定檔，使用者選哪條都一樣：多半是設定檔名抄錯
        const string sample = "勇敢的士兵为了软件，把线放在里面。";
        var results = ConversionRule.All.Select(rule => ConvertWith(rule, sample)).ToList();

        Assert.Equal(results.Count, results.Distinct().Count());
    }

    [Fact]
    public void No_conversion_rule_follows_the_original_five_and_needs_no_opencc_config()
    {
        Assert.Equal(
            ["台灣正體・含慣用詞（jieba 分詞）", "台灣正體・含慣用詞", "台灣正體（僅字形）", "一般繁體", "香港繁體", "不轉換（已是繁體）"],
            ConversionRule.All.Select(r => r.DisplayName));
        Assert.Same(ConversionRule.NoConversion, ConversionRule.All[^1]);
        Assert.Null(ConversionRule.NoConversion.OpenCcConfig);
    }

    [Fact]
    public void Rule_reads_as_its_display_name()
    {
        // 下拉選單與螢幕報讀軟體顯示／讀出的是 ToString()
        Assert.Equal(ConversionRule.Default.DisplayName, ConversionRule.Default.ToString());
    }
}
