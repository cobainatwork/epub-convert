using System.Text;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>
/// 章節預覽視窗中的層級調整（章節編修規格 §4.2、§4.6、§5.3）。
/// 多層（兩層、三層）、一層、沒有章節（一開始就沒有、全部刪除後）三種狀態。
/// </summary>
public class TxtPreviewLevelTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private string Txt(string text)
    {
        var path = Path.Combine(_temp.New(), "書.txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private static string Book(params string[] headings) =>
        "書的簡介。\n" + string.Concat(headings.Select(h => $"\n{h}\n　　內文。\n"));

    /// <summary>卷包含集：兩層，名稱不影響判斷。</summary>
    private static readonly string VolumesAndParts = Book(
        "第一卷 起", "第1集 a", "第2集 b", "第3集 c",
        "第二卷 承", "第4集 d", "第5集 e", "第6集 f");

    private static Dictionary<string, int> Levels(string text) =>
        text.Split(',').Select(p => p.Split(':')).ToDictionary(p => p[0], p => int.Parse(p[1]));

    [Fact]
    public void A_two_level_book_can_be_adjusted_and_the_summary_level_and_groups_follow_the_new_levels()
    {
        var browser = TxtPreviewBrowser.Load(Txt(VolumesAndParts), 0);
        Assert.True(browser.CanAdjustLevels);
        Assert.Equal([new ChapterUnit("卷", 2, 1), new ChapterUnit("集", 6, 2)], browser.Units);

        browser = browser.SetLevels(Levels("卷:1,集:1")).Browser;

        // 同一層共用編號序列（§2）：「第二卷」接在第 3 集之後接不上，成為疑似標題（§5.3 採用的標題改變）
        Assert.Equal([new ChapterUnit("卷", 1, 1), new ChapterUnit("集", 6, 1)], browser.Units);
        Assert.Equal("層級：集（一層）", browser.LevelText);
        Assert.Equal("偵測到 7 集", browser.Summary);
        Assert.Equal(1, browser.CountOf(PreviewFilter.Suspect));
        Assert.Equal(["第 1–7 集"], browser.Groups.Select(g => g.Name));
    }

    /// <summary>已編修清單的每一項：組名列「# 組名」，其餘「動作 原標題 → 新標題 @行號|狀態|還原鈕」。</summary>
    private static string[] Edited(TxtPreviewBrowser browser) =>
        browser.List(PreviewFilter.Edited, "", 0).Items.Select(item => item switch
        {
            PreviewGroupHeading heading => $"# {heading.Title}",
            EditedRow row => $"{row.ActionText} {row.Text} → {row.Change} @{row.LineText}|{row.Status}|{row.RestoreText}",
            LevelEditRow row => $"{row.ActionText} {row.Text} → {row.Change} @{row.LineText}|{row.Status}|{row.RestoreText}",
            _ => throw new InvalidOperationException(),
        }).ToArray();

    private static TxtPreviewRow Row(TxtPreviewBrowser browser, string title) =>
        browser.List(PreviewFilter.All, title, 0).Items.OfType<TxtPreviewRow>().Single(r => r.Title == title);

    [Fact]
    public void The_level_adjustment_is_listed_first_in_edited_and_restoring_it_returns_to_automatic_levels()
    {
        var browser = TxtPreviewBrowser.Load(Txt(VolumesAndParts), 0);
        browser = browser.Rename(Row(browser, "第2集 b"), "第2集 新b").Browser;
        browser = browser.SetLevels(Levels("卷:1,集:1")).Browser;

        Assert.Equal(
        [
            "層級調整 卷、集 → 卷 第 1 層、集 第 1 層 @||還原",
            "# 第 1–7 集", "改標題 第2集 b → 第2集 新b @第 9 行||還原",
        ], Edited(browser));
        Assert.Equal(2, browser.CountOf(PreviewFilter.Edited));
        Assert.True(browser.HasLevelAdjustment);

        browser = browser.RestoreLevels().Browser;

        Assert.Equal("層級：卷 ＞ 集", browser.LevelText);
        Assert.False(browser.HasLevelAdjustment);
        Assert.Equal(["# 第一卷 起", "改標題 第2集 b → 第2集 新b @第 9 行||還原"], Edited(browser));
        Assert.Equal(1, browser.CountOf(PreviewFilter.Edited));
    }

    /// <summary>第一卷之前有超過 20% 的章：自動判斷時卷全是疑似標題，調成上層後才是章節。</summary>
    private static readonly string VolumesAfterManyChapters = Book(
        "第一章 a", "第二章 b", "第三章 c", "第一卷 甲", "第一章 d", "第二章 e", "第二卷 乙", "第一章 f", "第二章 g");

    [Fact]
    public void Before_changing_levels_the_number_of_edits_that_would_no_longer_match_is_shown_and_none_means_no_prompt()
    {
        var browser = TxtPreviewBrowser.Load(Txt(VolumesAfterManyChapters), 0);
        Assert.Null(browser.LevelsConfirmation(Levels("卷:1,章:2")));
        browser = browser.SetLevels(Levels("卷:1,章:2")).Browser;
        browser = browser.Rename(Row(browser, "第一卷 甲"), "第一卷 新名").Browser;

        // 還原為自動判斷後卷又成了疑似標題，改卷名的那一筆對不上
        Assert.Equal("調整層級後，有 1 筆編修將對不上。", browser.LevelsConfirmation(levels: null));
        Assert.Null(browser.LevelsConfirmation(Levels("卷:1,章:2")));
        Assert.Equal("調整層級後，有 1 筆編修將對不上。", browser.LevelsConfirmation(Levels("卷:1,章:1")));
    }

    [Fact]
    public void The_level_adjustment_is_listed_above_edits_that_no_longer_match()
    {
        var txt = Txt(VolumesAfterManyChapters);
        var browser = TxtPreviewBrowser.Load(txt, 0).SetLevels(Levels("卷:1,章:2")).Browser;
        browser = browser.Rename(Row(browser, "第一卷 甲"), "第一卷 新名").Browser;
        // TXT 中卷名被改掉：改標題那一筆對不上，單位組合不變，層級調整仍套用
        File.WriteAllText(txt, VolumesAfterManyChapters.Replace("第一卷 甲", "第一卷 丙"), new UTF8Encoding(false));
        browser = TxtPreviewBrowser.Load(txt, 0);

        Assert.Equal(
        [
            "層級調整 卷、章 → 卷 第 1 層、章 第 2 層 @||還原",
            "# 對不上 TXT，已略過", "改標題 第一卷 甲 → 第一卷 新名 @第 12 行|對不上，已略過|移除",
        ], Edited(browser).Take(3));
    }

    [Fact]
    public void A_three_level_book_can_move_a_middle_unit_onto_the_top_level()
    {
        var browser = TxtPreviewBrowser.Load(Txt(Book(
            "第一部 天", "第一卷 甲", "第1章 a", "第2章 b", "第二卷 乙", "第3章 c", "第4章 d",
            "第二部 地", "第三卷 丙", "第5章 e", "第6章 f", "第四卷 丁", "第7章 g", "第8章 h")), 0);
        Assert.Equal("層級：部 ＞ 卷 ＞ 章", browser.LevelText);
        Assert.Equal([new ChapterUnit("部", 2, 1), new ChapterUnit("卷", 4, 2), new ChapterUnit("章", 8, 3)], browser.Units);

        browser = browser.SetLevels(Levels("部:1,卷:2,章:2")).Browser;

        Assert.Equal("層級：部 ＞ 章", browser.LevelText);
        Assert.Equal("層級調整 部、卷、章 → 部 第 1 層、卷 第 2 層、章 第 2 層 @||還原", Edited(browser)[0]);
    }

    [Fact]
    public void A_one_level_book_with_a_single_unit_cannot_be_adjusted()
    {
        var browser = TxtPreviewBrowser.Load(Txt(Book("第1章 a", "第2章 b", "第3章 c")), 0);

        Assert.Equal("層級：章（一層）", browser.LevelText);
        Assert.False(browser.CanAdjustLevels);
    }

    [Fact]
    public void A_one_level_book_whose_chapters_and_episodes_share_the_level_can_be_split_into_two_levels()
    {
        var browser = TxtPreviewBrowser.Load(Txt(Book("第1章 a", "第2章 b", "第3章 c", "第4回 d", "第5回 e", "第6回 f")), 0);
        Assert.Equal("層級：章（一層）", browser.LevelText);
        Assert.True(browser.CanAdjustLevels);
        Assert.Equal([new ChapterUnit("章", 3, 1), new ChapterUnit("回", 3, 1)], browser.Units);

        browser = browser.SetLevels(Levels("章:1,回:2")).Browser;

        Assert.Equal([new ChapterUnit("章", 3, 1), new ChapterUnit("回", 3, 2)], browser.Units);
        Assert.Equal(1, browser.CountOf(PreviewFilter.Edited));
    }

    [Fact]
    public void A_book_without_chapters_has_no_level_and_cannot_be_adjusted()
    {
        var browser = TxtPreviewBrowser.Load(Txt("只有一段文字，沒有章節標題。\n"), 0);

        Assert.Null(browser.LevelText);
        Assert.False(browser.CanAdjustLevels);
        Assert.Empty(Edited(browser));
    }

    [Fact]
    public void After_every_chapter_is_deleted_the_level_adjustment_can_no_longer_be_changed_but_is_still_listed_and_restorable()
    {
        var browser = TxtPreviewBrowser.Load(Txt(VolumesAndParts), 0);
        browser = browser.SetLevels(Levels("卷:2,集:1")).Browser;
        browser = browser.Delete([.. browser.Groups.SelectMany((_, g) => browser.List(PreviewFilter.All, "", g).Items.OfType<TxtPreviewRow>())]).Browser;
        Assert.Null(browser.LevelText);
        Assert.False(browser.CanAdjustLevels);
        Assert.Equal("層級調整 卷、集 → 集 第 1 層、卷 第 2 層 @||還原", Edited(browser)[0]);

        browser = browser.RestoreLevels().Browser;

        Assert.DoesNotContain(browser.List(PreviewFilter.Edited, "", 0).Items, item => item is LevelEditRow);
    }

    [Fact]
    public void A_level_adjustment_whose_units_no_longer_match_the_txt_is_listed_as_unmatched_and_can_be_removed()
    {
        var txt = Txt(VolumesAndParts);
        var browser = TxtPreviewBrowser.Load(txt, 0).SetLevels(Levels("卷:1,集:1")).Browser;
        // TXT 中的卷標題被拿掉：單位只剩「集」
        File.WriteAllText(txt, VolumesAndParts.Replace("第一卷 起", "").Replace("第二卷 承", ""), new UTF8Encoding(false));
        browser = TxtPreviewBrowser.Load(txt, 0);

        Assert.Equal(ChapterSettings.LevelsUnmatchedNotice, browser.Notice);
        Assert.False(browser.CanAdjustLevels);
        Assert.Equal(["層級調整 卷、集 → 卷 第 1 層、集 第 1 層 @|對不上，已略過|移除"], Edited(browser));
        Assert.Equal(1, browser.CountOf(PreviewFilter.Edited));

        browser = browser.RestoreLevels().Browser;

        Assert.Null(browser.Notice);
        Assert.False(File.Exists(ChapterSettings.PathOf(txt)));
    }

    [Fact]
    public void Confirming_the_current_levels_writes_nothing()
    {
        var txt = Txt(VolumesAndParts);
        var browser = TxtPreviewBrowser.Load(txt, 0);

        browser = browser.SetLevels(Levels("卷:1,集:2")).Browser;

        Assert.False(File.Exists(ChapterSettings.PathOf(txt)));
        Assert.Equal(0, browser.CountOf(PreviewFilter.Edited));
    }
}
