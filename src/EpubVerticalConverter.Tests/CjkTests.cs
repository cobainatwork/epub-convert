using EpubVerticalConverter.Core.Convert;
using Xunit;

public class CjkTests
{
    [Theory]
    [InlineData('中', true)]
    [InlineData('。', true)]   // CJK 標點 U+3002
    [InlineData('Ａ', true)]   // 全形 A U+FF21
    [InlineData('A', false)]
    [InlineData('1', false)]
    [InlineData(' ', false)]
    public void IsCjk_classifies(char c, bool expected)
        => Assert.Equal(expected, Cjk.IsCjk(c));
}
