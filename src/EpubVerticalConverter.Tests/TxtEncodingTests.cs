using System.Text;
using EpubVerticalConverter.Core.Txt;
using Xunit;

public class TxtEncodingTests
{
    private const string Traditional = "第一章 開端\n他走進了房間，看見桌上放著一封信。「這是誰寫的？」他問。窗外下著雨，街上沒有人。";
    private const string Simplified = "第一章 开端\n他走进了房间，看见桌上放着一封信。「这是谁写的？」他问。窗外下着雨，街上没有人。";

    private static Encoding CodePage(int codePage) => CodePagesEncodingProvider.Instance.GetEncoding(codePage)!;

    [Theory]
    [InlineData(Traditional)]
    [InlineData(Simplified)]
    public void Reads_gb18030_whether_the_text_is_traditional_or_simplified(string text)
    {
        Assert.Equal(text, TxtEncoding.Decode(CodePage(54936).GetBytes(text)));
    }

    public static TheoryData<byte[]> Unicode => [
        new UTF8Encoding(false).GetBytes(Simplified),
        [.. new UTF8Encoding(true).GetPreamble(), .. Encoding.UTF8.GetBytes(Simplified)],
        [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(Simplified)],
        [.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes(Simplified)],
        Encoding.Unicode.GetBytes(Simplified),
        Encoding.BigEndianUnicode.GetBytes(Simplified),
    ];

    [Theory]
    [MemberData(nameof(Unicode))]
    public void Reads_utf8_and_utf16_with_or_without_a_byte_order_mark(byte[] bytes)
    {
        Assert.Equal(Simplified, TxtEncoding.Decode(bytes));
    }

    [Fact]
    public void Reads_big5()
    {
        Assert.Equal(Traditional, TxtEncoding.Decode(CodePage(950).GetBytes(Traditional)));
    }

    [Fact]
    public void A_gb18030_book_with_a_couple_of_broken_bytes_is_still_read_as_gb18030()
    {
        var text = string.Concat(Enumerable.Repeat(Traditional + "\n", 200));   // 約一萬字
        var bytes = CodePage(54936).GetBytes(text);
        bytes[100] = 0xFF;   // GB18030 不會出現 0xFF
        bytes[9000] = 0xFF;

        var decoded = TxtEncoding.Decode(bytes);

        Assert.Contains('\uFFFD', decoded);
        Assert.EndsWith(Traditional + "\n", decoded);
    }

    public static TheoryData<byte[]> Undecidable => [
        [.. Enumerable.Range(0, 4000).Select(i => (byte)(i * 7919 % 256))],   // 各種位元組平均出現的二進位檔
        new UTF8Encoding(false).GetBytes(string.Concat(Enumerable.Repeat("第一章\0\u0001\u0002\u0003\u0004", 20))),
        CodePage(54936).GetBytes("ÀÁÂÃÄÅÆÇÈÉ¢£¥§¨°±·×÷ĀāĒēĚěĪīŌōŪūǍǎǏǐǑǒǓǔ"),   // 合法但沒有常用漢字
    ];

    [Theory]
    [MemberData(nameof(Undecidable))]
    public void Binary_control_character_heavy_or_hanzi_poor_text_cannot_be_decided(byte[] bytes)
    {
        var error = Assert.Throws<InvalidDataException>(() => TxtEncoding.Decode(bytes));
        Assert.Contains("無法判斷文字編碼", error.Message);
    }
}
