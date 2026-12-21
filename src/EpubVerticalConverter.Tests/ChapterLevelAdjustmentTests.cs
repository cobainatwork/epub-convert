using System.Text;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>層級調整（章節編修規格 §3.3、§5.3、§6.3）：依單位指定層級，存在章節設定檔，之後預覽與轉換依調整後的層級切分。</summary>
public class ChapterLevelAdjustmentTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private string WriteTxt(string text)
    {
        var path = Path.Combine(_temp.New(), "書.txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    /// <summary>每個標題後接一行內文，標題前空一行（同 ChapterEditTests）。</summary>
    private static string Book(params string[] headings) =>
        string.Concat(headings.Select(h => $"\n{h}\n「{h}」的內文。\n"));

    /// <summary>Book() 中第 n 個標題（從 0 起）的行號。</summary>
    private static int Line(int n) => n * 3 + 2;

    private static (string Title, int Level)[] Levels(TxtBook book) => [.. book.Chapters.Select(c => (c.Title, c.Level))];

    private static readonly string[] TwoLevels = ["第一卷 甲", "第一章 a", "第二章 b", "第二卷 乙", "第一章 c", "第二章 d"];

    [Fact]
    public void A_two_level_book_lists_its_units_with_counts_and_current_levels_and_can_be_adjusted()
    {
        var book = TxtBook.Load(WriteTxt(Book(TwoLevels)));

        Assert.Equal([new ChapterUnit("卷", 2, 1), new ChapterUnit("章", 4, 2)], book.Units);
        Assert.True(book.CanAdjustLevels);
    }

    [Fact]
    public void Two_units_on_one_level_can_be_adjusted()
    {
        var book = TxtBook.Load(WriteTxt(Book("第一章 a", "第二回 b", "第三章 c")));

        Assert.Equal([new ChapterUnit("章", 2, 1), new ChapterUnit("回", 1, 1)], book.Units);
        Assert.True(book.CanAdjustLevels);
    }

    [Fact]
    public void A_book_with_only_one_volume_gets_two_levels_after_the_volume_is_set_above_the_chapters()
    {
        // §10：全書只有 1 卷時，卷不會成為上層，與章同一層
        var txt = WriteTxt(Book("第一卷 甲", "第一章 a", "第二章 b", "第三章 c"));
        Assert.Equal([("第一卷 甲", 1), ("第一章 a", 1), ("第二章 b", 1), ("第三章 c", 1)], Levels(TxtBook.Load(txt)));

        ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 2 });

        var book = TxtBook.Load(txt);
        Assert.Equal([("第一卷 甲", 1), ("第一章 a", 2), ("第二章 b", 2), ("第三章 c", 2)], Levels(book));
        Assert.True(book.Chapters[0].IsUpper);
        Assert.Equal([new ChapterUnit("卷", 1, 1), new ChapterUnit("章", 3, 2)], book.Units);
        Assert.True(book.Edits.LevelsApplied);
    }

    /// <summary>§10：第一卷之前超過 20% 的章時卷不包含章、與章同一層，卷號接不上全成疑似標題。</summary>
    private static readonly string[] VolumesAfterManyChapters =
        ["第一章 a", "第二章 b", "第三章 c", "第一卷 甲", "第一章 d", "第二章 e", "第二卷 乙", "第一章 f", "第二章 g"];

    [Fact]
    public void A_unit_whose_headings_were_all_rejected_is_still_listed_and_can_be_set_as_the_upper_level()
    {
        var txt = WriteTxt(Book(VolumesAfterManyChapters));
        var auto = TxtBook.Load(txt);
        Assert.Contains(new ChapterUnit("卷", 0, 1), auto.Units);
        Assert.DoesNotContain(auto.Chapters, c => c.Unit == "卷");

        ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 2 });

        var book = TxtBook.Load(txt);
        Assert.Equal(
            [("第一章 a", 2), ("第二章 b", 2), ("第三章 c", 2), ("第一卷 甲", 1), ("第一章 d", 2), ("第二章 e", 2),
             ("第二卷 乙", 1), ("第一章 f", 2), ("第二章 g", 2)],
            Levels(book));
        Assert.Empty(book.Suspects);
    }

    [Fact]
    public void Putting_two_units_on_the_same_level_still_matches_when_the_book_is_loaded_again()
    {
        // 同一層共用一個編號序列（§2），卷號接不上章號而成為疑似標題；單位組合不因此改變
        var txt = WriteTxt(Book(TwoLevels));
        ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 1 });

        var first = TxtBook.Load(txt);
        var second = TxtBook.Load(txt);

        // 序列：第一卷 1、第一章 1 接不上、第二章 2 接上，之後的 2、1、2 都接不上
        Assert.Equal([("第一卷 甲", 1), ("第二章 b", 1)], Levels(first));
        Assert.Equal([new ChapterUnit("卷", 1, 1), new ChapterUnit("章", 1, 1)], first.Units);
        Assert.True(second.Edits.LevelsApplied);
        Assert.False(second.Edits.LevelsUnmatched);
        Assert.Equal(first.Units, second.Units);
    }

    [Fact]
    public void A_three_level_book_with_a_single_part_gets_three_levels_after_adjustment()
    {
        var txt = WriteTxt(Book("第一部 天", "第一卷 甲", "第一章 a", "第二章 b", "第二卷 乙", "第一章 c", "第二章 d"));

        ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["部"] = 1, ["卷"] = 2, ["章"] = 3 });

        Assert.Equal(
            [("第一部 天", 1), ("第一卷 甲", 2), ("第一章 a", 3), ("第二章 b", 3), ("第二卷 乙", 2), ("第一章 c", 3), ("第二章 d", 3)],
            Levels(TxtBook.Load(txt)));
    }

    [Fact]
    public void Restoring_automatic_levels_removes_the_adjustment_and_keeps_the_edits()
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 a", "第二章 b", "第三章 c"));
        ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 2 });
        ChapterEditSession.Open(txt).Rename(Line(1), "第一章 新名");

        ChapterEditSession.Open(txt).RestoreLevels();

        var book = TxtBook.Load(txt);
        Assert.All(book.Chapters, c => Assert.Equal(1, c.Level));
        Assert.Equal("第一章 新名", book.Chapters[1].Title);
        Assert.False(book.Edits.LevelsApplied);
        Assert.Null(ChapterSettings.Read(txt).Levels);

        ChapterEditSession.Open(txt).RestoreAll();
        Assert.False(File.Exists(ChapterSettings.PathOf(txt)));
    }

    [Fact]
    public void The_settings_file_is_kept_while_there_is_a_level_adjustment_and_deleted_when_nothing_is_left()
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 a", "第二章 b", "第三章 c"));
        ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 2 });
        ChapterEditSession.Open(txt).Delete([Line(2)]);

        ChapterEditSession.Open(txt).Restore(Assert.Single(ChapterSettings.Read(txt).Edits));
        Assert.Equal(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 2 }, ChapterSettings.Read(txt).Levels);

        ChapterEditSession.Open(txt).RestoreLevels();
        Assert.False(File.Exists(ChapterSettings.PathOf(txt)));
    }

    [Fact]
    public void Edits_are_recorded_against_the_adjusted_split()
    {
        // 自動判斷時卷全是疑似標題，不能刪；層級調整後卷是章節，可以刪
        var txt = WriteTxt(Book(VolumesAfterManyChapters));
        Assert.Throws<ArgumentException>(() => ChapterEditSession.Open(txt).Delete([Line(3)]));
        ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 2 });

        ChapterEditSession.Open(txt).Delete([Line(3)]);

        var book = TxtBook.Load(txt);
        Assert.DoesNotContain(book.Chapters, c => c.Title == "第一卷 甲");
        Assert.Equal(1, book.Edits.Applied);
    }

    [Fact]
    public void The_number_of_edits_that_would_no_longer_match_is_known_before_the_levels_change()
    {
        var txt = WriteTxt(Book(VolumesAfterManyChapters));
        ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 2 });
        ChapterEditSession.Open(txt).Rename(Line(3), "第一卷 新名");
        ChapterEditSession.Open(txt).Rename(Line(0), "第一章 新名");

        // 還原為自動判斷後卷又成了疑似標題，改卷名的那一筆對不上；章名那一筆仍套用
        Assert.Equal(1, ChapterEditSession.Open(txt).UnmatchedAfterLevels(null));
        Assert.Equal(0, ChapterEditSession.Open(txt).UnmatchedAfterLevels(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 2 }));
    }

    [Theory]
    [InlineData("部:1,卷:2,章:3")]   // 新出現的單位
    [InlineData("章:1")]             // 消失的單位
    public void When_the_units_of_the_txt_changed_the_whole_adjustment_is_ignored_and_automatic_levels_are_used(string stored)
    {
        var txt = WriteTxt(Book(TwoLevels));
        WriteLevels(txt, stored);

        var book = TxtBook.Load(txt);

        Assert.True(book.Edits.LevelsUnmatched);
        Assert.False(book.Edits.LevelsApplied);
        Assert.Equal([("第一卷 甲", 1), ("第一章 a", 2), ("第二章 b", 2), ("第二卷 乙", 1), ("第一章 c", 2), ("第二章 d", 2)], Levels(book));
    }

    [Fact]
    public void A_level_adjustment_beside_a_txt_without_headings_does_not_match_and_does_not_fail()
    {
        var txt = WriteTxt("沒有標題的一段文字。\n");
        WriteLevels(txt, "卷:1,章:2");

        var book = TxtBook.Load(txt);

        Assert.True(book.SplitByLength);
        Assert.True(book.Edits.LevelsUnmatched);
    }

    [Fact]
    public void Deleting_every_chapter_after_an_adjustment_splits_the_text_by_length()
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 a", "第二章 b"));
        ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 2 });

        ChapterEditSession.Open(txt).Delete([Line(0), Line(1), Line(2)]);

        var book = TxtBook.Load(txt);
        Assert.True(book.SplitByLength);
        Assert.True(book.Edits.NoChaptersLeft);
        Assert.True(book.Edits.LevelsApplied);
        Assert.False(book.CanAdjustLevels);   // §1.4 沒有章節時不出現層級調整
        Assert.False(TxtPreviewBrowser.Load(txt, ChapterIssues.DefaultShortThreshold).CanAdjustLevels);
    }

    /// <summary>手寫設定檔的層級調整，「卷:1,章:2」。</summary>
    private static void WriteLevels(string txt, string levels)
    {
        var items = levels.Split(',').Select(p => p.Split(':')).Select(p => $$"""{ "unit": "{{p[0]}}", "level": {{p[1]}} }""");
        File.WriteAllText(ChapterSettings.PathOf(txt), $$"""{ "version": 1, "levels": [ {{string.Join(", ", items)}} ] }""");
    }

    [Fact]
    public void A_hand_written_level_adjustment_in_the_documented_format_is_applied()
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 a", "第二章 b", "第三章 c"));
        WriteLevels(txt, "卷:1,章:2");

        Assert.True(TxtBook.Load(txt).Chapters[0].IsUpper);
    }

    [Theory]
    [InlineData("卷:2,章:2", "至少要有一個單位在第 1 層。")]
    [InlineData("卷:1,章:3", "層級中間不可有空缺（沒有第 2 層）。")]
    [InlineData("卷:0,章:1", "層級須為 1 以上。")]
    public void An_invalid_combination_is_explained_and_rejected(string combination, string reason)
    {
        var txt = WriteTxt(Book(TwoLevels));
        var levels = combination.Split(',').Select(p => p.Split(':')).ToDictionary(p => p[0], p => int.Parse(p[1]));

        Assert.Equal(reason, ChapterSettings.LevelProblem(levels));
        Assert.Equal(reason, Assert.Throws<ArgumentException>(() => ChapterEditSession.Open(txt).SetLevels(levels)).Message.Split(" (")[0]);
        Assert.False(File.Exists(ChapterSettings.PathOf(txt)));
    }

    [Fact]
    public void Two_units_on_the_first_level_are_a_valid_combination_but_other_units_than_the_detected_ones_are_rejected()
    {
        var txt = WriteTxt(Book(TwoLevels));

        Assert.Null(ChapterSettings.LevelProblem(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 1 }));
        Assert.Throws<ArgumentException>(() => ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["卷"] = 1, ["回"] = 2 }));
        Assert.False(File.Exists(ChapterSettings.PathOf(txt)));
    }

    [Fact]
    public void The_preview_shows_the_adjusted_levels_like_the_conversion()
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 a", "第二章 b"));
        ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 2 });

        var preview = TxtPreviewBrowser.Load(txt, ChapterIssues.DefaultShortThreshold);

        Assert.Equal([1, 2, 2], PreviewRows.Of(preview).Select(r => r.Level));
        Assert.Equal(TxtBook.Load(txt).Units, preview.Units);
        Assert.True(preview.CanAdjustLevels);
        Assert.True(preview.HasLevelAdjustment);
        Assert.Null(preview.Notice);   // 有層級調整而沒有「對不上」的提示：已採用
    }

    [Theory]
    [InlineData("第一章 a", "第二章 b", "第三章 c")]   // 一層、只有一個單位
    [InlineData("序章", "楔子", "後記")]                // 只有具名式標題
    [InlineData("沒有標題的一段文字。")]               // 沒有章節
    public void A_book_with_fewer_than_two_units_cannot_be_adjusted_and_setting_levels_is_rejected(params string[] headings)
    {
        var txt = WriteTxt(Book(headings));
        var book = TxtBook.Load(txt);

        Assert.False(book.CanAdjustLevels);
        Assert.Throws<ArgumentException>(() => ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["章"] = 1 }));
        Assert.False(File.Exists(ChapterSettings.PathOf(txt)));
    }
}
