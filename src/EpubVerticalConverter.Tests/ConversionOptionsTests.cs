using EpubVerticalConverter.Core.Pipeline;
using Xunit;

public class ConversionOptionsTests
{
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void HasOutput_needs_at_least_one_format(bool epub, bool mobi, bool expected)
        => Assert.Equal(expected, new ConversionOptions { OutputEpub = epub, OutputMobi = mobi }.HasOutput);

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Tcy_digits_and_font_choice_are_available_only_in_vertical_layout(bool vertical, bool expected)
    {
        var opts = new ConversionOptions { Vertical = vertical };
        Assert.Equal(expected, opts.TcyDigitsAvailable);
        Assert.Equal(expected, opts.UprightAlphanumericsAvailable);
        Assert.Equal(expected, opts.FontChoiceAvailable);
    }

    [Fact]
    public void Upright_alphanumerics_is_on_by_default()
        => Assert.True(new ConversionOptions().UprightAlphanumerics);

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]   // 橫排時即使勾了英數字直立也不套用
    public void AppliesUprightAlphanumerics_requires_vertical_layout_and_the_setting(bool vertical, bool upright, bool expected)
        => Assert.Equal(expected, new ConversionOptions { Vertical = vertical, UprightAlphanumerics = upright }.AppliesUprightAlphanumerics);

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]   // 橫排時即使勾了縱中橫也不套用
    public void AppliesTcyDigits_requires_vertical_layout_and_the_setting(bool vertical, bool tcy, bool expected)
        => Assert.Equal(expected, new ConversionOptions { Vertical = vertical, TcyDigits = tcy }.AppliesTcyDigits);
}
