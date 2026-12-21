using System.Text;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>章節預覽視窗的分組、篩選、搜尋與內容預覽（章節編修規格 §4.2–§4.5）：多層、一層、沒有章節三種書。</summary>
public class TxtPreviewBrowserTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private TxtPreviewBrowser Load(string text, int shortThreshold = 0)
    {
        var path = Path.Combine(_temp.New(), "書.txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return TxtPreviewBrowser.Load(path, shortThreshold);
    }

    private static string Book(params string[] headings) =>
        string.Concat(headings.Select(h => $"\n{h}\n　　內文。\n"));

    private static string[] Groups(TxtPreviewBrowser browser) =>
        browser.Groups.Select(g => $"{g.Name}|{g.Detail}").ToArray();

    /// <summary>兩卷各五章，第一卷之前一章（不到全書 20%，卷仍是上層）。</summary>
    private static readonly string TwoLevels = "書的簡介。\n" + Book(
        "第1章 序幕",
        "第一卷 起", "第2章 a", "第3章 b", "第4章 c", "第5章 d", "第6章 e",
        "第二卷 承", "第7章 f", "第8章 g", "第9章 h", "第10章 i", "第11章 j");

    [Fact]
    public void Two_levels_group_by_each_volume_and_chapters_before_the_first_volume_form_their_own_group()
    {
        var browser = Load(TwoLevels);

        Assert.Equal(["（第一卷之前）|1 章", "第一卷 起|5 章", "第二卷 承|5 章"], Groups(browser));
    }

    /// <summary>三層：第一部之前一卷兩章，之後兩部各兩卷、每卷五章。</summary>
    private static readonly string ThreeLevels = Book(
        [
            "第一卷 前", "第1章 a", "第2章 b",
            .. Enumerable.Range(0, 2).SelectMany(p => new[] { $"第{"一二"[p]}部 部{p}" }.Concat(
                Enumerable.Range(0, 2).SelectMany(v => new[] { $"第{"一二三四五"[p * 2 + v + 1]}卷 卷{p}{v}" }
                    .Concat(Enumerable.Range(1, 5).Select(c => $"第{(p * 2 + v) * 5 + c + 2}章 c")))))
        ]);

    [Fact]
    public void Three_levels_group_by_the_first_level_and_a_volume_before_the_first_part_is_in_the_group_before_it()
    {
        var browser = Load(ThreeLevels);

        Assert.Equal(["（第一部之前）|2 章", "第一部 部0|10 章", "第二部 部1|10 章"], Groups(browser));
    }

    [Fact]
    public void One_level_groups_every_hundred_chapters_in_reading_order_and_the_last_group_may_be_smaller()
    {
        var browser = Load(Book([.. Enumerable.Range(1, 205).Select(n => $"第{n}回 r")]));

        Assert.Equal(["第 1–100 回|100 回", "第 101–200 回|100 回", "第 201–205 回|5 回"], Groups(browser));
    }

    private static readonly string Segments = string.Concat(Enumerable.Repeat(new string('字', 10_000) + "\n", 150));

    [Fact]
    public void Without_chapters_every_hundred_segments_form_a_group()
    {
        var browser = Load(Segments);

        Assert.Equal(["第 1–100 段|100 段", "第 101–150 段|50 段"], Groups(browser));
    }

    /// <summary>清單的每一項：組名列寫成「# 組名」，章節列寫標題，疑似標題寫該行文字。</summary>
    private static string[] Items(PreviewListing listing) => listing.Items.Select(item => item switch
    {
        PreviewGroupHeading heading => $"# {heading.Title}",
        TxtPreviewRow row => row.Title,
        SuspectedHeading suspect => suspect.Text,
        _ => throw new InvalidOperationException(),
    }).ToArray();

    [Fact]
    public void Showing_everything_without_a_search_lists_only_the_selected_group()
    {
        var browser = Load(TwoLevels);

        Assert.Equal(["第二卷 承", "第7章 f", "第8章 g", "第9章 h", "第10章 i", "第11章 j"],
            Items(browser.List(PreviewFilter.All, "", group: 2)));
        Assert.Equal(["第1章 序幕"], Items(browser.List(PreviewFilter.All, " ", group: 0)));
    }

    [Fact]
    public void A_filter_lists_the_whole_book_under_group_headings_whichever_group_is_selected()
    {
        // 門檻 4：內文 3 字的章節過短；第 3、9 章加長到 5 字
        var browser = Load(TwoLevels.Replace("第3章 b\n　　內文。", "第3章 b\n　　內文長長。").Replace("第9章 h\n　　內文。", "第9章 h\n　　內文長長。"), 4);
        var listing = browser.List(PreviewFilter.TooShort, "", group: 0);

        Assert.Equal(["# （第一卷之前）", "第1章 序幕", "# 第一卷 起", "第2章 a", "第4章 c", "第5章 d", "第6章 e",
            "# 第二卷 承", "第7章 f", "第8章 g", "第10章 i", "第11章 j"], Items(listing));
        Assert.Equal([1, 4, 4], listing.Counts);
        // 點左側一組是捲動到該組的組名列，篩選不變
        Assert.Equal(7, listing.IndexOfGroup(2));
    }

    [Fact]
    public void A_matching_first_level_chapter_stands_for_its_group_without_a_repeated_heading()
    {
        var listing = Load(TwoLevels).List(PreviewFilter.All, "卷", group: 0);

        Assert.Equal(["第一卷 起", "第二卷 承"], Items(listing));
        Assert.Equal(1, listing.IndexOfGroup(2));
    }

    [Fact]
    public void Searching_a_number_finds_it_in_titles_of_every_unit_and_english_chapters_across_the_book()
    {
        var browser = Load(Book([.. Enumerable.Range(1, 130).Select(n => n switch
        {
            123 => "第一百二十三章 甲",
            124 => "Chapter 124",
            _ => $"第{n}章 c",
        })]));

        Assert.Equal(["# 第 101–130 章", "第一百二十三章 甲"], Items(browser.List(PreviewFilter.All, "123", group: 0)));
        Assert.Equal(["# 第 101–130 章", "Chapter 124"], Items(browser.List(PreviewFilter.All, "１２４", group: 0)));
        Assert.Equal(["# 第 101–130 章", "第一百二十三章 甲"], Items(browser.List(PreviewFilter.All, "甲", group: 0)));
        // 數字也照標題文字比對：「12」出現在第 12、112、120–129 章的標題中（第一百二十三章的編號 123 不是 12）
        Assert.Equal(
            ["# 第 1–100 章", "第12章 c", "# 第 101–130 章", "第112章 c", "第120章 c", "第121章 c", "第122章 c", "Chapter 124",
             "第125章 c", "第126章 c", "第127章 c", "第128章 c", "第129章 c"],
            Items(browser.List(PreviewFilter.All, "12", group: 0)));
    }

    [Fact]
    public void In_three_levels_searching_finds_upper_and_lowest_chapters_and_groups_without_matches_count_zero()
    {
        var browser = Load(ThreeLevels);
        var listing = browser.List(PreviewFilter.All, "卷1", group: 0);

        Assert.Equal(["# 第二部 部1", "第四卷 卷10", "第五卷 卷11"], Items(listing));
        Assert.Equal([0, 0, 2], listing.Counts);
        Assert.Null(listing.IndexOfGroup(1));
        // 上層章節列在全部列出時依層級縮排
        Assert.Equal([1, 2, 3, 3, 3, 3, 3], browser.List(PreviewFilter.All, "", group: 1).Items.Cast<TxtPreviewRow>().Take(7).Select(r => r.Level));
    }

    [Fact]
    public void Number_repeats_and_suspects_are_filtered_across_the_book_and_suspects_go_to_the_group_of_their_line()
    {
        // 第一卷的章號 2、3、4、3、4 有重複；簡介與第一卷中段各有一行疑似標題
        var browser = Load("書的簡介。\n\n第三捲書說的話\n" + Book(
            "第1章 序幕",
            "第一卷 起", "第2章 a", "第3章 b", "第4章 c", "第3章 d", "第4章 e",
            "第二卷 承", "第5章 f", "第6章 g", "第7章 h", "第8章 i", "第9章 j")
            .Replace("第3章 d\n", "第3章 d\n\n第二捲書記載了遠古的歷史\n"));

        Assert.Equal(["# 第一卷 起", "第3章 b", "第4章 c", "第3章 d", "第4章 e"], Items(browser.List(PreviewFilter.Duplicate, "", group: 0)));
        Assert.Equal(["# （第一卷之前）", "第三捲書說的話", "# 第一卷 起", "第二捲書記載了遠古的歷史"],
            Items(browser.List(PreviewFilter.Suspect, "", group: 0)));
        Assert.Equal(["# 第一卷 起", "第二捲書記載了遠古的歷史"], Items(browser.List(PreviewFilter.Suspect, "遠古", group: 0)));
    }

    [Fact]
    public void The_header_shows_the_summary_the_levels_and_how_many_each_filter_finds()
    {
        var two = Load(TwoLevels, 4);
        Assert.Equal(("偵測到 2 卷、11 章", "層級：卷 ＞ 章"), (two.Summary, two.LevelText));
        // 「全部」是最下層章節數；全書都是內文 3 字的章節
        Assert.Equal([11, 11, 0, 0, 0], Enum.GetValues<PreviewFilter>().Select(two.CountOf));

        Assert.Equal(("偵測到 2 部、5 卷、22 章", "層級：部 ＞ 卷 ＞ 章"), (Load(ThreeLevels).Summary, Load(ThreeLevels).LevelText));

        var one = Load(Book("第一集 a", "第二集 b", "第三集 c"));
        Assert.Equal(("偵測到 3 集", "層級：集（一層）"), (one.Summary, one.LevelText));

        var none = Load(Segments);
        Assert.Equal(("沒有找到章節標題，將每 10,000 字分一段，共 150 段", null), (none.Summary, none.LevelText));
        Assert.Equal([150, 0, 0, 0, 0], Enum.GetValues<PreviewFilter>().Select(none.CountOf));
    }

    [Fact]
    public void A_new_threshold_marks_chapters_again_without_rereading_the_txt()
    {
        var browser = Load(TwoLevels.Replace("第3章 b\n　　內文。", "第3章 b\n　　內文長長。"), 0);

        Assert.Equal(0, browser.CountOf(PreviewFilter.TooShort));
        Assert.Equal(10, browser.WithThreshold(4).CountOf(PreviewFilter.TooShort));
        Assert.Equal(11, browser.WithThreshold(6).CountOf(PreviewFilter.TooShort));
        Assert.Equal("過短", browser.WithThreshold(6).List(PreviewFilter.All, "", 1).Items.Cast<TxtPreviewRow>().Last().Problem);

        // 一層：每章都檢查；沒有章節：段不檢查
        Assert.Equal(3, Load(Book("第一集 a", "第二集 b", "第三集 c")).WithThreshold(4).CountOf(PreviewFilter.TooShort));
        Assert.Equal(0, Load(Segments).WithThreshold(100_000).CountOf(PreviewFilter.TooShort));
    }

    [Fact]
    public void One_level_and_segment_content_previews_show_the_line_and_characters()
    {
        var one = Load(Book("第一集 a", "第二集 b"));
        var chapter = one.ContentOf(one.List(PreviewFilter.All, "", 0).Items.Cast<TxtPreviewRow>().Last());
        Assert.Equal(("第二集 b", "第 5 行・3 字"), (chapter.Title, chapter.Info));

        var none = Load(Segments);
        var segment = none.ContentOf(none.List(PreviewFilter.All, "", 1).Items.Cast<TxtPreviewRow>().First());
        Assert.Equal(("第 101 段", "第 101 行・10,000 字"), (segment.Title, segment.Info));
        Assert.Single(segment.Paragraphs);
    }

    [Fact]
    public void The_content_preview_shows_the_title_line_size_and_the_first_thirty_paragraphs()
    {
        var browser = Load("書的簡介。\n第二段簡介。\n" + Book("第一卷 起", "第1章 x") + "\n第二卷 承\n\n第2章 a\n"
            + string.Concat(Enumerable.Range(1, 40).Select(n => $"段{n}\n")) + Book("第3章 b", "第三卷 轉", "第4章 c"));
        var rows = browser.List(PreviewFilter.All, "第", 0).Items.OfType<TxtPreviewRow>().ToList();

        var chapter = browser.ContentOf(rows.Single(r => r.Title == "第2章 a"));
        Assert.Equal(("第2章 a", "第 12 行・111 字"), (chapter.Title, chapter.Info));
        Assert.Equal(30, chapter.Paragraphs.Count);
        Assert.Equal("段30", chapter.Paragraphs[^1]);

        // 上層章節：所含章節數；它與下一個標題之間沒有文字時顯示「（沒有內文）」
        var volume = browser.ContentOf(rows.Single(r => r.Title == "第二卷 承"));
        Assert.Equal("第 10 行・2 章", volume.Info);
        Assert.Equal(["（沒有內文）"], volume.Paragraphs);
        Assert.Equal(["內文。"], browser.ContentOf(rows.Single(r => r.Title == "第一卷 起")).Paragraphs);

        // 簡介頁：全文
        Assert.Equal(("簡介", "11 字"), (browser.Introduction!.Title, browser.Introduction.Info));
        Assert.Equal(["書的簡介。", "第二段簡介。"], browser.Introduction.Paragraphs);
        Assert.Null(Load(Book("第1章 a", "第2章 b")).Introduction);
    }

    private string WriteTxt(string text)
    {
        var path = Path.Combine(_temp.New(), "書.txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    [Fact]
    public void A_book_with_every_chapter_deleted_is_shown_as_segments()
    {
        var txt = WriteTxt(Book("第1章 a", "第2章 b", "第3章 c"));
        ChapterEditSession.Open(txt).Delete([2, 5, 8]);
        var browser = TxtPreviewBrowser.Load(txt, 500);

        Assert.Equal("章節編修後沒有章節，將每 10,000 字分一段，共 1 段", browser.Summary);
        Assert.Null(browser.LevelText);
        Assert.Equal(["第 1–1 段|1 段"], Groups(browser));
        var row = Assert.IsType<TxtPreviewRow>(Assert.Single(browser.List(PreviewFilter.All, "", 0).Items));
        Assert.Equal("第 1 段", browser.ContentOf(row).Title);
        Assert.Equal(0, browser.CountOf(PreviewFilter.TooShort));
    }

    [Fact]
    public void Renamed_and_deleted_chapters_are_grouped_searched_and_counted_after_the_edits()
    {
        var txt = WriteTxt(TwoLevels);
        // TwoLevels 的行號：簡介 1，之後每個標題佔三行（空行、標題、內文），第 1 章在第 3 行
        ChapterEditSession.Open(txt).Rename(3 + 3 * 2, "第2章 改過的名字");   // 「第2章 a」
        ChapterEditSession.Open(txt).Delete([3 + 3 * 3]);                     // 「第3章 b」併入前一章
        var browser = TxtPreviewBrowser.Load(txt, 0);

        Assert.Equal(["（第一卷之前）|1 章", "第一卷 起|4 章", "第二卷 承|5 章"], Groups(browser));
        Assert.Equal(["第2章 改過的名字"], Items(browser.List(PreviewFilter.All, "改過", 0)).Skip(1));
        Assert.Equal(["第一卷 起", "第2章 改過的名字", "第4章 c", "第5章 d", "第6章 e"], Items(browser.List(PreviewFilter.All, "", 1)));
        Assert.Contains("第3章 b", browser.ContentOf(browser.List(PreviewFilter.All, "", 1).Items.OfType<TxtPreviewRow>().ElementAt(1)).Paragraphs);
    }

    [Fact]
    public void Without_chapters_segments_are_listed_by_group_and_searched_by_title()
    {
        var browser = Load(Segments);

        Assert.Equal(100, browser.List(PreviewFilter.All, "", group: 0).Items.Count);
        Assert.Equal(["第 101 段", "第 150 段"], Items(browser.List(PreviewFilter.All, "", group: 1)).Where((_, i) => i is 0 or 49));
        Assert.Equal(["# 第 101–150 段", "第 150 段"], Items(browser.List(PreviewFilter.All, "150", group: 0)));
        Assert.Empty(browser.List(PreviewFilter.TooShort, "", group: 0).Items);
        Assert.Empty(browser.List(PreviewFilter.Duplicate, "", group: 0).Items);
    }
}
