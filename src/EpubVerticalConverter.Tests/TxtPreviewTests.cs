using System.Text;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>章節預覽（規格 §2.3）：轉換前列出一本 TXT 會被切成什麼樣子。清單列照目錄攤平，簡介頁在左側另列。</summary>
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
        var txt = WriteTxt(
            "這本書的開頭。\n\n第一卷 起源\n\n第一章 开始\n　　他 說：好。\n\n第二捲書記載了遠古的歷史\n\n第二章 承接\n內文\n\n" +
            "第二卷 發展\n\n第三章 繼續\n內文\n\n第四章 終\n內文\n");
        var preview = TxtPreviewBrowser.Load(txt, 0);

        // 標題照原文（「开」不轉成「開」）；字數不含標題與空白；卷列出所含章數；簡介頁在左側另列
        Assert.Equal(("簡介", "7 字"), (preview.Introduction!.Title, preview.Introduction.Info));
        Assert.Equal(
            [
                new TxtPreviewRow("第一卷 起源", 3, "2 章", true, 1),
                new TxtPreviewRow("第一章 开始", 5, "17 字", false, 2),
                new TxtPreviewRow("第二章 承接", 10, "2 字", false, 2),
                new TxtPreviewRow("第二卷 發展", 13, "2 章", true, 1),
                new TxtPreviewRow("第三章 繼續", 15, "2 字", false, 2),
                new TxtPreviewRow("第四章 終", 18, "2 字", false, 2),
            ],
            PreviewRows.Of(preview));
        Assert.Equal("偵測到 2 卷、4 章", preview.Summary);
        var suspect = Assert.Single(TxtBook.Load(txt).Suspects);
        Assert.Equal((8, "第二捲書記載了遠古的歷史", "寫法與其他標題不同"), (suspect.LineNumber, suspect.Text, suspect.Reason));
    }

    [Fact]
    public void Without_chapter_headings_the_summary_says_how_many_segments_of_10000_characters()
    {
        var paragraph = new string('字', 6_000);
        var preview = TxtPreviewBrowser.Load(WriteTxt($"{paragraph}\n{paragraph}\n{paragraph}\n"), 0);

        Assert.Equal("沒有找到章節標題，將每 10,000 字分一段，共 2 段", preview.Summary);
        Assert.Equal(
            [new TxtPreviewRow("第 1 段", 1, "12,000 字", false, 1), new TxtPreviewRow("第 2 段", 3, "6,000 字", false, 1)],
            PreviewRows.Of(preview));
    }

    [Fact]
    public void A_book_without_volumes_is_summarised_by_chapters_only()
    {
        var preview = TxtPreviewBrowser.Load(WriteTxt("第1章 起\n內文\n第2章 承\n內文\n"), 0);

        Assert.Equal("偵測到 2 章", preview.Summary);
    }

    private static string NumberedBook(params int[] numbers) =>
        string.Concat(numbers.Select(n => $"第{n}章\n內文\n"));

    [Fact]
    public void Rows_say_which_chapters_are_too_short_or_repeat_a_number_and_where_the_others_are()
    {
        // 標題在第 1、3、5…行；第 2 章三個、第 3 章三個、第 4 章兩個
        var preview = TxtPreviewBrowser.Load(WriteTxt(NumberedBook(1, 2, 3, 2, 3, 4, 2, 3, 4, 5)), 3);
        string ProblemAt(int line) => PreviewRows.Of(preview).Single(r => r.LineNumber == line).Problem;

        Assert.Equal("過短", ProblemAt(1));
        Assert.Equal("過短、編號重複（與第 7、13 行相同）", ProblemAt(3));
        Assert.Equal("過短、編號重複（與第 17 行相同）", ProblemAt(11));
        Assert.Equal("編號重複（與第 3、13 行相同）", PreviewRows.Of(preview.WithThreshold(0)).Single(r => r.LineNumber == 7).Problem);
    }

    [Fact]
    public void In_two_levels_volumes_are_never_too_short_but_can_repeat_a_number()
    {
        var volumes = new[] { 1, 2, 3, 2, 3, 4 };
        var preview = TxtPreviewBrowser.Load(WriteTxt(string.Concat(volumes.Select((n, i) =>
            $"\n第{n}卷 卷{i}\n\n第1章 a{i}\n內文\n\n第2章 b{i}\n內文長長長長\n"))), 5);
        string ProblemOf(string title) => PreviewRows.Of(preview).Single(r => r.Title == title).Problem;

        Assert.Equal("", ProblemOf("第1卷 卷0"));
        Assert.Equal("編號重複（與第 26 行相同）", ProblemOf("第2卷 卷1"));
        Assert.Equal("過短", ProblemOf("第1章 a0"));
        Assert.Equal("", ProblemOf("第2章 b0"));
    }

    [Fact]
    public void Segments_of_a_book_without_chapters_have_no_problems()
    {
        var preview = TxtPreviewBrowser.Load(WriteTxt("短短一段。\n"), 500);

        Assert.All(PreviewRows.Of(preview), row => Assert.Equal("", row.Problem));
    }

    [Fact]
    public void More_than_three_repeats_list_the_first_two_others_and_how_many_in_all()
    {
        var preview = TxtPreviewBrowser.Load(WriteTxt(NumberedBook(1, 2, 3, 4, 2, 3, 4, 2, 3, 4, 2, 3, 4, 5)), 0);

        Assert.Equal("編號重複（與第 9、15 行等 3 處相同）", PreviewRows.Of(preview).Single(r => r.LineNumber == 3).Problem);
        Assert.Equal("", PreviewRows.Of(preview).Single(r => r.LineNumber == 1).Problem);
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
        Assert.Equal(expected, TxtPreviewBrowser.CanOpen(selected, converting));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \n　\n")]
    public void An_empty_file_gives_the_same_message_as_converting_it(string text)
    {
        var ex = Assert.Throws<InvalidDataException>(() => TxtPreviewBrowser.Load(WriteTxt(text), 0));
        Assert.Equal("TXT 檔案沒有文字（空檔或只有空白）。", ex.Message);
    }
}
