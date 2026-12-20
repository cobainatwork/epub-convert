using System.Text;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>章節預覽（規格 §2.3）：轉換前列出一本 TXT 會被切成什麼樣子。</summary>
public class TxtPreviewTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private string WriteTxt(string text, string name = "書名.txt")
    {
        var path = Path.Combine(_temp.New(), name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    [Fact]
    public void Lists_the_introduction_volumes_and_chapters_in_reading_order_with_line_numbers_and_counts()
    {
        var preview = TxtPreview.Load(WriteTxt(
            "這本書的開頭。\n\n第一卷 起源\n\n第一章 开始\n　　他 說：好。\n\n第二捲書記載了遠古的歷史\n\n第二章 承接\n內文\n\n" +
            "第二卷 發展\n\n第三章 繼續\n內文\n\n第四章 終\n內文\n"));

        // 標題照原文（「开」不轉成「開」）；字數不含標題與空白；卷列出所含章數
        Assert.Equal(
            [
                new TxtPreviewRow("簡介", null, "7 字", false, 0),
                new TxtPreviewRow("第一卷 起源", 3, "2 章", true, 0),
                new TxtPreviewRow("第一章 开始", 5, "17 字", false, 1),
                new TxtPreviewRow("第二章 承接", 10, "2 字", false, 1),
                new TxtPreviewRow("第二卷 發展", 13, "2 章", true, 0),
                new TxtPreviewRow("第三章 繼續", 15, "2 字", false, 1),
                new TxtPreviewRow("第四章 終", 18, "2 字", false, 1),
            ],
            preview.Rows);
        Assert.Equal("偵測到 2 卷、4 章，疑似標題 1 行", preview.Summary);
        var suspect = Assert.Single(preview.Suspects);
        Assert.Equal((8, "第二捲書記載了遠古的歷史", "寫法與其他標題不同"), (suspect.LineNumber, suspect.Text, suspect.Reason));
    }

    [Fact]
    public void Without_chapter_headings_the_summary_says_how_many_segments_of_10000_characters()
    {
        var paragraph = new string('字', 6_000);
        var preview = TxtPreview.Load(WriteTxt($"{paragraph}\n{paragraph}\n{paragraph}\n"));

        Assert.Equal("沒有找到章節標題，將每 10,000 字分一段，共 2 段", preview.Summary);
        Assert.Equal(
            [new TxtPreviewRow("第 1 段", 1, "12,000 字", false, 0), new TxtPreviewRow("第 2 段", 3, "6,000 字", false, 0)],
            preview.Rows);
    }

    [Fact]
    public void A_book_without_volumes_is_summarised_by_chapters_only()
    {
        var preview = TxtPreview.Load(WriteTxt("第1章 起\n內文\n第2章 承\n內文\n"));

        Assert.Equal("偵測到 2 章，疑似標題 0 行", preview.Summary);
    }

    [Theory]
    [InlineData(new[] { @"C:\書\a.txt" }, false, true)]
    [InlineData(new[] { @"C:\書\A.TXT" }, false, true)]
    [InlineData(new[] { @"C:\書\a.txt" }, true, false)]    // 轉換進行中
    [InlineData(new[] { @"C:\書\a.epub" }, false, false)]
    [InlineData(new[] { @"C:\書\a.txt", @"C:\書\b.txt" }, false, false)]
    [InlineData(new string[0], false, false)]
    public void Preview_is_available_only_for_exactly_one_selected_txt_while_not_converting(string[] selected, bool converting, bool expected)
    {
        Assert.Equal(expected, TxtPreview.CanOpen(selected, converting));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \n　\n")]
    public void An_empty_file_gives_the_same_message_as_converting_it(string text)
    {
        var ex = Assert.Throws<InvalidDataException>(() => TxtPreview.Load(WriteTxt(text)));
        Assert.Equal("TXT 檔案沒有文字（空檔或只有空白）。", ex.Message);
    }
}
