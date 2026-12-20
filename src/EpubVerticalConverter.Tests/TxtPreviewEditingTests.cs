using System.Text;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>
/// 章節預覽視窗中的編修（章節編修規格 §4.5、§4.6、§6）：改標題、刪除、已編修與還原。
/// 多層（兩層、三層）、一層、沒有章節（一開始就沒有、全部刪除後）三種狀態。
/// </summary>
public class TxtPreviewEditingTests : IDisposable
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
        string.Concat(headings.Select(h => $"\n{h}\n　　內文。\n"));

    /// <summary>兩卷各三章。</summary>
    private static readonly string TwoLevels = "書的簡介。\n" + Book(
        "第一卷 起", "第1章 a", "第2章 b", "第3章 c",
        "第二卷 承", "第4章 d", "第5章 e", "第6章 f");

    private static TxtPreviewRow Row(TxtPreviewBrowser browser, string title) =>
        browser.List(PreviewFilter.All, title, 0).Items.OfType<TxtPreviewRow>().Single(r => r.Title == title);

    [Fact]
    public void A_renamed_chapter_is_marked_and_its_preview_shows_the_original_title_even_after_lines_are_added_to_the_txt()
    {
        var txt = Txt(TwoLevels);
        var browser = TxtPreviewBrowser.Load(txt, 0);
        browser = browser.Rename(Row(browser, "第2章 b"), "第2章 新名").Browser;
        File.WriteAllText(txt, "新加的一行。\n\n" + TwoLevels, new UTF8Encoding(false));
        browser = TxtPreviewBrowser.Load(txt, 0);

        var row = Row(browser, "第2章 新名");
        Assert.Equal("已改名", row.Problem);
        Assert.Contains("原標題：第2章 b", browser.ContentOf(row).Info);
        Assert.Equal("", Row(browser, "第3章 c").Problem);
    }

    /// <summary>已編修清單的每一項：組名列寫成「# 組名」，編修寫成「動作 原標題 → 新標題 @行號」。</summary>
    private static string[] Edited(TxtPreviewBrowser browser, string search = "") =>
        browser.List(PreviewFilter.Edited, search, 0).Items.Select(item => item switch
        {
            PreviewGroupHeading heading => $"# {heading.Title}",
            EditedRow row => $"{row.ActionText} {row.Text} → {row.Change} @{row.LineText}|{row.Status}|{row.RestoreText}",
            _ => throw new InvalidOperationException(),
        }).ToArray();

    [Fact]
    public void Edited_lists_unmatched_edits_first_then_each_edit_in_its_group_by_line()
    {
        var txt = Txt(TwoLevels);
        var browser = TxtPreviewBrowser.Load(txt, 0);
        browser = browser.Rename(Row(browser, "第4章 d"), "第4章 新d").Browser;
        browser = browser.Delete([Row(browser, "第5章 e")]).Browser;
        browser = browser.Rename(Row(browser, "第2章 b"), "第2章 新b").Browser;
        // 第 4 章在 TXT 中被改掉：這筆對不上
        File.WriteAllText(txt, TwoLevels.Replace("第4章 d", "第4章 改過"), new UTF8Encoding(false));
        browser = TxtPreviewBrowser.Load(txt, 0);

        Assert.Equal(
        [
            "# 對不上 TXT，已略過", "改標題 第4章 d → 第4章 新d @第 18 行|對不上，已略過|移除",
            "# 第一卷 起", "改標題 第2章 b → 第2章 新b @第 9 行||還原",
            "# 第二卷 承", "刪除 第5章 e →  @第 21 行||還原",
        ], Edited(browser));
        Assert.Equal(3, browser.CountOf(PreviewFilter.Edited));
        Assert.Equal([1, 1], browser.List(PreviewFilter.Edited, "", 0).Counts);
        Assert.Equal(["# 第二卷 承", "刪除 第5章 e →  @第 21 行||還原"], Edited(browser, "5章"));
    }

    private const string LowestText = "刪除後，這個章節的內容會併入前一個章節，標題那一行改當成內文。";
    private const string UpperText = "刪除後，扉頁會消失，標題與它自己的內文併入前一個章節；底下的章節改歸前一個同層的章節（沒有時往上一層）。";
    private const string NoneLeftText = "刪除後這本書沒有章節，全書將改為每 10,000 字分一段。";

    [Fact]
    public void Delete_confirmation_depends_on_lowest_upper_or_several_chapters()
    {
        var browser = TxtPreviewBrowser.Load(Txt(TwoLevels), 0);

        Assert.Equal(LowestText, browser.DeleteConfirmation([Row(browser, "第2章 b")]));
        Assert.Equal(UpperText, browser.DeleteConfirmation([Row(browser, "第二卷 承")]));
        Assert.Equal("刪除這 2 個章節？內容都會併入各自前一個章節，不會遺失文字。",
            browser.DeleteConfirmation([Row(browser, "第2章 b"), Row(browser, "第二卷 承")]));
    }

    [Fact]
    public void Delete_confirmation_warns_when_no_chapters_would_be_left()
    {
        var browser = TxtPreviewBrowser.Load(Txt(Book("第1章 a", "第2章 b")), 0);

        Assert.Equal(LowestText, browser.DeleteConfirmation([Row(browser, "第1章 a")]));
        Assert.Equal($"刪除這 2 個章節？內容都會併入各自前一個章節，不會遺失文字。{NoneLeftText}",
            browser.DeleteConfirmation([Row(browser, "第1章 a"), Row(browser, "第2章 b")]));

        browser = browser.Delete([Row(browser, "第1章 a")]).Browser;
        Assert.Equal($"{LowestText}{NoneLeftText}", browser.DeleteConfirmation([Row(browser, "第2章 b")]));
    }

    [Fact]
    public void Only_one_chapter_can_be_renamed_and_only_chapters_can_be_deleted()
    {
        var browser = TxtPreviewBrowser.Load(Txt(TwoLevels), 0);
        var b = Row(browser, "第2章 b");
        var volume = Row(browser, "第二卷 承");
        var heading = new PreviewGroupHeading("第一卷 起", 0);

        Assert.True(browser.CanEdit);
        Assert.True(browser.CanRename([b]));
        Assert.True(browser.CanRename([volume]));
        Assert.False(browser.CanRename([b, volume]));
        Assert.False(browser.CanRename([]));
        Assert.True(browser.CanDelete([b, volume]));
        Assert.False(browser.CanDelete([]));
        // 篩選下的範圍選取會帶到組名列：略過組名列，仍可刪除；只有組名列時不行
        Assert.True(browser.CanDelete([b, heading]));
        Assert.False(browser.CanDelete([heading]));
        Assert.False(browser.CanRename([heading]));
        Assert.False(browser.CanDelete([new SuspectedHeading(1, "x", "y")]));
    }

    private static string Shown(PreviewContent content) => $"{content.Title}|{content.Info}|{string.Join("/", content.Paragraphs)}";

    [Fact]
    public void Content_preview_depends_on_what_is_selected()
    {
        var browser = TxtPreviewBrowser.Load(Txt(TwoLevels), 0);
        browser = browser.Rename(Row(browser, "第2章 b"), "第2章 新b").Browser;
        browser = browser.Delete([Row(browser, "第3章 c")]).Browser;
        var a = Row(browser, "第1章 a");
        var heading = new PreviewGroupHeading("第一卷 起", 0);

        Assert.Equal("第1章 a|第 6 行・3 字|內文。", Shown(browser.ContentOf([a])));
        Assert.Equal("已選取 2 個章節||", Shown(browser.ContentOf([a, Row(browser, "第2章 新b"), heading])));
        Assert.Equal("已選取 2 項||", Shown(browser.ContentOf([heading, heading])));
        Assert.Equal("第三章 x|第 12 行・孤立|", Shown(browser.ContentOf([new SuspectedHeading(12, "第三章 x", "孤立")])));
        Assert.Equal("第2章 b|第 9 行・改標題為「第2章 新b」|", Shown(browser.ContentOf([EditOf(browser, "第2章 b")])));
        Assert.Equal("第3章 c|第 12 行・刪除|", Shown(browser.ContentOf([EditOf(browser, "第3章 c")])));
        Assert.Equal("卷、章|層級調整為「卷 第 1 層、章 第 2 層」|",
            Shown(browser.ContentOf([new LevelEditRow(new Dictionary<string, int> { ["卷"] = 1, ["章"] = 2 }, false)])));
        Assert.Equal("||", Shown(browser.ContentOf([])));
        Assert.Equal("||", Shown(browser.ContentOf([heading])));
    }

    private static EditedRow EditOf(TxtPreviewBrowser browser, string original) =>
        browser.List(PreviewFilter.Edited, "", 0).Items.OfType<EditedRow>().Single(e => e.Text == original);

    /// <summary>畫面上看得到的全部：摘要、層級、分組，與「全部」下每一組的每一列。</summary>
    private static string[] Screen(TxtPreviewBrowser browser) =>
    [
        browser.Summary, browser.LevelText ?? "-", $"編修 {browser.CountOf(PreviewFilter.Edited)}",
        .. browser.Groups.SelectMany((g, i) => new[] { $"# {g.Name}|{g.Detail}" }.Concat(
            browser.List(PreviewFilter.All, "", i).Items.Cast<TxtPreviewRow>().Select(r => $"{r.Title}|{r.Detail}|{r.Level}|{r.Problem}"))),
    ];

    [Fact]
    public void One_level_deleting_every_chapter_switches_to_segments_and_edits_can_still_be_restored()
    {
        var txt = Txt(Book("第1章 a", "第2章 b"));
        var browser = TxtPreviewBrowser.Load(txt, 0);
        var original = Screen(browser);

        browser = browser.Delete([Row(browser, "第1章 a"), Row(browser, "第2章 b")]).Browser;

        Assert.StartsWith("章節編修後沒有章節，將每 10,000 字分一段，共 1 段", browser.Summary);
        Assert.Null(browser.LevelText);
        Assert.Equal(["第 1–1 段|1 段"], browser.Groups.Select(g => $"{g.Name}|{g.Detail}"));
        Assert.False(browser.CanEdit);
        Assert.Equal(["# 第 1–1 段", "刪除 第1章 a →  @第 2 行||還原", "刪除 第2章 b →  @第 5 行||還原"], Edited(browser));

        browser = browser.Restore(EditOf(browser, "第2章 b")).Browser;
        Assert.True(browser.CanEdit);
        Assert.Equal("偵測到 1 章", browser.Summary);
        Assert.Equal("第2章 b", Row(browser, "第2章 b").Title);

        browser = browser.Delete([Row(browser, "第2章 b")]).Browser;
        browser = browser.RestoreAll().Browser;
        Assert.Equal(original, Screen(browser));
        Assert.False(File.Exists(ChapterSettings.PathOf(txt)));
    }

    [Fact]
    public void Two_levels_no_chapters_are_left_only_when_the_volumes_are_deleted_too()
    {
        var txt = Txt(TwoLevels);
        var browser = TxtPreviewBrowser.Load(txt, 0);
        var original = Screen(browser);
        var all = browser.List(PreviewFilter.All, "第", 0).Items.OfType<TxtPreviewRow>().ToList();
        var chapters = all.Where(r => !r.IsUpper).ToList();

        Assert.DoesNotContain(NoneLeftText, browser.DeleteConfirmation(chapters));
        Assert.EndsWith(NoneLeftText, browser.DeleteConfirmation(all));

        browser = browser.Delete(all).Browser;
        Assert.StartsWith("章節編修後沒有章節", browser.Summary);
        Assert.All(browser.Groups, g => Assert.EndsWith("段", g.Detail));
        Assert.False(browser.CanEdit);
        Assert.Equal(8, browser.CountOf(PreviewFilter.Edited));

        browser = browser.RestoreAll().Browser;
        Assert.Equal(original, Screen(browser));
    }

    /// <summary>三層：部包含卷、卷包含章。</summary>
    private static readonly string ThreeLevels = Book(
        "第一部 甲", "第一卷 子", "第1章 a", "第2章 b", "第二卷 丑", "第3章 c", "第4章 d",
        "第二部 乙", "第三卷 寅", "第5章 e", "第6章 f", "第四卷 卯", "第7章 g", "第8章 h");

    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(2, 0, 1)]
    [InlineData(1, 2, 0)]
    public void Three_levels_restoring_edits_one_by_one_in_any_order_matches_a_book_with_only_the_remaining_edits(int first, int second, int third)
    {
        var txt = Txt(ThreeLevels);
        var browser = TxtPreviewBrowser.Load(txt, 0);
        var original = Screen(browser);
        browser = browser.Rename(Row(browser, "第二部 乙"), "第二部 新乙").Browser;
        browser = browser.Delete([Row(browser, "第二卷 丑")]).Browser;
        browser = browser.Rename(Row(browser, "第6章 f"), "第6章 新f").Browser;
        Assert.Equal(3, browser.CountOf(PreviewFilter.Edited));

        var originals = new[] { "第二部 乙", "第二卷 丑", "第6章 f" };
        var remaining = originals.ToList();
        foreach (var index in new[] { first, second, third })
        {
            browser = browser.Restore(EditOf(browser, originals[index])).Browser;
            remaining.Remove(originals[index]);
            Assert.Equal(Screen(WithEdits(remaining)), Screen(browser));
        }
        Assert.Equal(original, Screen(browser));
    }

    [Fact]
    public void Three_levels_deleting_every_top_level_chapter_groups_by_the_volumes_now_at_the_top()
    {
        var browser = TxtPreviewBrowser.Load(Txt(ThreeLevels), 0);

        browser = browser.Delete([Row(browser, "第一部 甲"), Row(browser, "第二部 乙")]).Browser;

        Assert.Equal(["第一卷 子|2 章", "第二卷 丑|2 章", "第三卷 寅|2 章", "第四卷 卯|2 章"], browser.Groups.Select(g => $"{g.Name}|{g.Detail}"));
        // 卷在目錄最外層，章在其下
        Assert.Equal(["第一卷 子|1", "第1章 a|2", "第2章 b|2"],
            browser.List(PreviewFilter.All, "", 0).Items.Cast<TxtPreviewRow>().Select(r => $"{r.Title}|{r.Level}"));
    }

    [Fact]
    public void Three_levels_deleting_only_the_first_part_puts_its_volumes_in_the_group_before_the_second_part()
    {
        var browser = TxtPreviewBrowser.Load(Txt(ThreeLevels), 0);

        browser = browser.Delete([Row(browser, "第一部 甲")]).Browser;

        // 分組以剩下的最上層單位（部）為準；第一部的卷雖然在目錄最外層，與「第一部之前的卷」一樣歸入之前那組
        Assert.Equal(["（第一部之前）|4 章", "第二部 乙|4 章"], browser.Groups.Select(g => $"{g.Name}|{g.Detail}"));
    }

    [Fact]
    public void Two_levels_deleting_every_volume_groups_every_100_chapters_like_one_level()
    {
        var browser = TxtPreviewBrowser.Load(Txt(TwoLevels), 0);

        browser = browser.Delete([Row(browser, "第一卷 起"), Row(browser, "第二卷 承")]).Browser;

        Assert.Equal(["第 1–6 章|6 章"], browser.Groups.Select(g => $"{g.Name}|{g.Detail}"));
    }

    /// <summary>另一份副本上只做 <paramref name="originals"/> 這幾筆編修（與上面相同的內容）。</summary>
    private TxtPreviewBrowser WithEdits(IReadOnlyCollection<string> originals)
    {
        var browser = TxtPreviewBrowser.Load(Txt(ThreeLevels), 0);
        if (originals.Contains("第二部 乙")) browser = browser.Rename(Row(browser, "第二部 乙"), "第二部 新乙").Browser;
        if (originals.Contains("第二卷 丑")) browser = browser.Delete([Row(browser, "第二卷 丑")]).Browser;
        if (originals.Contains("第6章 f")) browser = browser.Rename(Row(browser, "第6章 f"), "第6章 新f").Browser;
        return browser;
    }

    [Fact]
    public void Problem_counts_are_recomputed_after_each_edit()
    {
        // 第二個「第2章」與其後連號，被採用而與前面重複
        var txt = Txt(Book("第1章 a", "第2章 b", "第3章 c", "第2章 d", "第3章 e", "第4章 f") + "多一些字多一些字。\n");
        var browser = TxtPreviewBrowser.Load(txt, shortThreshold: 5);
        Assert.Equal(5, browser.CountOf(PreviewFilter.TooShort));
        Assert.Equal(4, browser.CountOf(PreviewFilter.Duplicate));
        Assert.Equal("過短、編號重複（與第 14 行相同）", Row(browser, "第3章 c").Problem);

        browser = browser.Delete([Row(browser, "第2章 d")]).Browser;

        // 第3章 c 併入了被刪的那一章，不再過短；第2章 b 的同號者已刪除
        Assert.Equal(3, browser.CountOf(PreviewFilter.TooShort));
        Assert.Equal(2, browser.CountOf(PreviewFilter.Duplicate));
        Assert.Equal(5, browser.CountOf(PreviewFilter.All));
        Assert.Equal("編號重複（與第 14 行相同）", Row(browser, "第3章 c").Problem);
    }

    [Fact]
    public void An_unreadable_settings_file_is_shown_and_the_first_edit_reports_the_backup()
    {
        var txt = Txt(TwoLevels);
        File.WriteAllText(ChapterSettings.PathOf(txt), "{ 壞掉");
        var browser = TxtPreviewBrowser.Load(txt, 0);
        Assert.Equal("章節設定檔無法讀取，已略過", browser.Notice);

        var (edited, notice) = browser.Rename(Row(browser, "第2章 b"), "第2章 新b");

        Assert.Equal("原章節設定檔無法讀取，已另存為 書.chapters.json.bak", notice);
        Assert.Null(edited.Notice);
        Assert.Equal("已改名", Row(edited, "第2章 新b").Problem);
    }

    [Fact]
    public void Without_chapters_from_the_start_leftover_edits_are_unmatched_and_can_be_removed()
    {
        var txt = Txt(Book("第1章 a", "第2章 b"));
        var before = TxtPreviewBrowser.Load(txt, 0);
        before.Rename(Row(before, "第1章 a"), "第1章 新a");
        File.WriteAllText(txt, NoHeadings, new UTF8Encoding(false));
        var browser = TxtPreviewBrowser.Load(txt, 0);

        Assert.False(browser.CanEdit);
        Assert.Equal(["# 對不上 TXT，已略過", "改標題 第1章 a → 第1章 新a @第 2 行|對不上，已略過|移除"], Edited(browser));

        browser = browser.Restore(EditOf(browser, "第1章 a")).Browser;
        Assert.Equal(0, browser.CountOf(PreviewFilter.Edited));
        Assert.False(File.Exists(ChapterSettings.PathOf(txt)));
    }

    private static readonly string NoHeadings = string.Concat(Enumerable.Repeat(new string('字', 6_000) + "\n", 3));

    [Fact]
    public void A_book_without_chapters_offers_no_rename_or_delete()
    {
        var browser = TxtPreviewBrowser.Load(Txt(NoHeadings), 0);
        var segment = browser.List(PreviewFilter.All, "", 0).Items.OfType<TxtPreviewRow>().First();

        Assert.False(browser.CanEdit);
        Assert.False(browser.CanRename([segment]));
        Assert.False(browser.CanDelete([segment]));
        Assert.Equal(0, browser.CountOf(PreviewFilter.Edited));
    }
}
