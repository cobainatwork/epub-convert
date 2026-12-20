using System.Text;
using EpubVerticalConverter.Core.Txt;
using Xunit;

public class TxtBookTests
{
    private static string WriteTxt(byte[] content, string name = "書名.txt")
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory().FullName, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static string WriteTxt(string text, string name = "書名.txt") =>
        WriteTxt(new UTF8Encoding(false).GetBytes(text), name);

    [Fact]
    public void Splits_at_lines_starting_with_a_chapter_number_and_keeps_each_line_as_a_paragraph()
    {
        var book = TxtBook.Load(WriteTxt(
            "第1章 開端\r\n　　他走了。\r\n\r\n  她來了。 \n第二章 轉折\r這是開天闢地的第一回\n  第十二回 尾聲\n最後一行"));

        Assert.Equal("書名", book.Title);
        Assert.Empty(book.Preface);
        Assert.Equal(["第1章 開端", "第二章 轉折", "第十二回 尾聲"], book.Chapters.Select(c => c.Title));
        Assert.Equal(["他走了。", "她來了。"], book.Chapters[0].Paragraphs);
        Assert.Equal(["這是開天闢地的第一回"], book.Chapters[1].Paragraphs);
        Assert.Equal(["最後一行"], book.Chapters[2].Paragraphs);
    }

    public static TheoryData<Encoding> EncodingsWithBom =>
        [new UTF8Encoding(true), new UnicodeEncoding(false, true), new UnicodeEncoding(true, true)];

    [Theory]
    [MemberData(nameof(EncodingsWithBom))]
    public void Reads_utf8_and_utf16_by_their_byte_order_mark(Encoding encoding)
    {
        var book = TxtBook.Load(WriteTxt([.. encoding.GetPreamble(), .. encoding.GetBytes("第一章 起\n简体内文")]));

        Assert.Equal("第一章 起", Assert.Single(book.Chapters).Title);
        Assert.Equal(["简体内文"], book.Chapters[0].Paragraphs);
    }

    [Fact]
    public void Characters_xml_does_not_allow_are_removed_and_other_text_is_kept()
    {
        var book = TxtBook.Load(WriteTxt("第一章\u0001 起\n內\u0000文\u000B含\u001F𠀀與\uFFFF<b>&amp;"));

        Assert.Equal("第一章 起", book.Chapters[0].Title);
        Assert.Equal(["內文含𠀀與<b>&amp;"], book.Chapters[0].Paragraphs);
    }

    [Fact]
    public void A_lone_surrogate_in_utf16_text_does_not_reach_the_book()
    {
        // FF FE 是 UTF-16 LE 的 BOM；00 D8 是沒有下半部的高位代理
        var book = TxtBook.Load(WriteTxt([0xFF, 0xFE, 0x2C, 0x7B, 0x00, 0x4E, 0xE0, 0x7A, 0x0A, 0x00, 0x87, 0x65, 0x00, 0xD8, 0x57, 0x5B]));

        var paragraph = Assert.Single(book.Chapters[0].Paragraphs);
        Assert.DoesNotContain(paragraph, char.IsSurrogate);
        Assert.StartsWith("文", paragraph);
    }

    [Fact]
    public void A_file_over_200_mb_is_refused_before_it_is_read()
    {
        var path = WriteTxt([]);
        try
        {
            using (var file = File.OpenWrite(path)) file.SetLength(200L * 1024 * 1024 + 1);

            var error = Assert.Throws<InvalidDataException>(() => TxtBook.Load(path));
            Assert.Contains("200 MB", error.Message);
        }
        finally
        {
            File.Delete(path);   // 200 MB 的暫存檔不能每跑一次測試就留一份
        }
    }

    [Fact]
    public void More_than_9000_chapters_is_refused_but_9000_is_fine()
    {
        string Chapters(int count) => string.Concat(Enumerable.Range(1, count).Select(n => $"第{n}章\n"));

        Assert.Equal(9_000, TxtBook.Load(WriteTxt(Chapters(9_000))).Chapters.Count);
        var error = Assert.Throws<InvalidDataException>(() => TxtBook.Load(WriteTxt(Chapters(9_001))));
        Assert.Contains("9,000", error.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \r\n　\n\t")]
    public void An_empty_or_blank_file_is_refused(string text)
    {
        var error = Assert.Throws<InvalidDataException>(() => TxtBook.Load(WriteTxt(text)));
        Assert.Contains("沒有文字", error.Message);
    }

    [Fact]
    public void Text_that_is_not_utf8_fails_with_an_explanation_instead_of_garbled_text()
    {
        var gb18030 = new byte[] { 0xB5, 0xDA, 0xD2, 0xBB, 0xD5, 0xC2 };   // 「第一章」的 GB18030 位元組

        var error = Assert.Throws<InvalidDataException>(() => TxtBook.Load(WriteTxt(gb18030)));
        Assert.Contains("無法判斷文字編碼", error.Message);
    }
}
