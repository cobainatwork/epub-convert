using System.Text;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>章節層級（章節編修規格 §3）：層級依包含關係判斷，不看單位名稱、不限兩層。</summary>
public class ChapterLevelTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private const string Body = "　　內文。";

    private TxtBook Load(string text)
    {
        var path = Path.Combine(_temp.New(), "書.txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return TxtBook.Load(path);
    }

    private static string Book(params string[] headings) =>
        string.Concat(headings.Select(h => $"\n{h}\n{Body}\n"));

    /// <summary>每個章節寫成「標題:層級」，上層章節加「*」。</summary>
    private static string[] Levels(TxtBook book) =>
        book.Chapters.Select(c => $"{c.Title}:{c.Level}{(c.IsUpper ? "*" : "")}").ToArray();

    [Fact]
    public void Volumes_holding_chapters_make_two_levels()
    {
        var book = Load(Book("第一卷 起", "第一章 a", "第二章 b", "第二卷 承", "第一章 c", "第二章 d"));

        Assert.Equal(["第一卷 起:1*", "第一章 a:2", "第二章 b:2", "第二卷 承:1*", "第一章 c:2", "第二章 d:2"], Levels(book));
        Assert.Empty(book.Suspects);
    }

    [Fact]
    public void Parts_holding_volumes_holding_chapters_make_three_levels_and_each_level_restarts_under_its_parent()
    {
        var book = Load(Book(
            "第一部 天", "第一卷 起", "第一章 a", "第二章 b", "第二卷 承", "第一章 c", "第二章 d",
            "第二部 地", "第一卷 轉", "第一章 e", "第二章 f", "第二卷 合", "第一章 g", "第二章 h"));

        Assert.Equal(
            ["第一部 天:1*", "第一卷 起:2*", "第一章 a:3", "第二章 b:3", "第二卷 承:2*", "第一章 c:3", "第二章 d:3",
             "第二部 地:1*", "第一卷 轉:2*", "第一章 e:3", "第二章 f:3", "第二卷 合:2*", "第一章 g:3", "第二章 h:3"],
            Levels(book));
        Assert.Empty(book.Suspects);
    }

    [Fact]
    public void A_book_with_only_one_unit_has_one_level_whatever_the_unit_is_called()
    {
        var book = Load(Book("第一集 a", "第二集 b", "第三集 c"));

        Assert.Equal(["第一集 a:1", "第二集 b:1", "第三集 c:1"], Levels(book));
    }

    [Fact]
    public void The_name_of_a_unit_does_not_decide_its_level()
    {
        var book = Load(Book("第一卷 起", "第一集 a", "第二集 b", "第二卷 承", "第三集 c", "第四集 d"));

        Assert.Equal(["第一卷 起:1*", "第一集 a:2", "第二集 b:2", "第二卷 承:1*", "第三集 c:2", "第四集 d:2"], Levels(book));
        // 章也可以在卷之上：名稱只用來分辨序列
        var reversed = Load(Book("第一章 起", "第一卷 a", "第二卷 b", "第二章 承", "第三卷 c", "第四卷 d"));
        Assert.Equal(["第一章 起:1*", "第一卷 a:2", "第二卷 b:2", "第二章 承:1*", "第三卷 c:2", "第四卷 d:2"], Levels(reversed));
    }

    [Fact]
    public void Chapters_and_hui_that_do_not_contain_each_other_share_one_level_and_one_numbering()
    {
        var book = Load(Book("第一章 a", "第二回 b", "第三章 c", "第四回 d"));

        Assert.Equal(["第一章 a:1", "第二回 b:1", "第三章 c:1", "第四回 d:1"], Levels(book));
        Assert.Empty(book.Suspects);
    }

    /// <summary>5 卷，其中 <paramref name="volumesWithChapters"/> 卷底下有章；章共 10 個。</summary>
    [Theory]
    [InlineData(4, true)]   // 80%：包含
    [InlineData(3, false)]  // 60%：不包含
    public void A_unit_contains_another_only_when_eighty_percent_of_its_headings_are_followed_by_one(int volumesWithChapters, bool twoLevels)
    {
        var headings = new List<string>();
        var chapter = 0;
        for (var v = 1; v <= 5; v++)
        {
            headings.Add($"第{v}卷 卷名");
            var count = v <= volumesWithChapters ? 10 / volumesWithChapters + (v <= 10 % volumesWithChapters ? 1 : 0) : 0;
            for (var i = 0; i < count; i++)
                headings.Add($"第{++chapter}章 章名");
        }
        var book = Load(Book([.. headings]));

        Assert.Equal(twoLevels, book.Chapters.Any(c => c.IsUpper));
    }

    [Theory]
    [InlineData(2, true)]   // 第一卷之前 2 章，佔 20%：包含
    [InlineData(3, false)]  // 3 章，佔 27%：不包含
    public void Chapters_before_the_first_volume_may_be_at_most_twenty_percent(int before, bool twoLevels)
    {
        var total = before == 2 ? 10 : 11;
        var headings = new List<string>();
        for (var n = 1; n <= total; n++)
        {
            if (n == before + 1) headings.Add("第一卷 起");
            if (n == before + 5) headings.Add("第二卷 承");
            headings.Add($"第{n}章 章名");
        }
        var book = Load(Book([.. headings]));

        Assert.Equal(twoLevels, book.Chapters.Any(c => c.IsUpper));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Stray_hui_lines_in_the_middle_of_a_chapter_book_do_not_take_over_the_levels(int strays)
    {
        // 規格 §3.1 的例子縮小：10 章的書，第 4 章後誤中分隔型的「第一回」
        var headings = Enumerable.Range(1, 10).Select(n => $"第{n}章 章名").ToList();
        headings.Insert(4, "第一回 江湖夜雨");
        if (strays == 2) headings.Insert(7, "第二回 風起");
        var book = Load(Book([.. headings]));

        Assert.Equal(Enumerable.Range(1, 10).Select(n => $"第{n}章 章名:1"), Levels(book));
        Assert.Equal(strays, book.Suspects.Count);
        Assert.All(book.Suspects, s => Assert.Equal("與上一回編號接不上", s.Reason));
    }

    [Fact]
    public void A_unit_with_a_single_heading_contains_nothing()
    {
        var book = Load(Book("第一卷 起", "第一章 a", "第二章 b", "第三章 c"));

        Assert.All(book.Chapters, c => Assert.Equal(1, c.Level));
        Assert.DoesNotContain(book.Chapters, c => c.IsUpper);
    }

    [Fact]
    public void A_lone_volume_sentence_is_dropped_before_levels_are_judged()
    {
        var book = Load("第一章 開始\n\n內文\n\n第二捲書記載了遠古的歷史\n\n內文\n\n第二章 繼續\n\n內文\n\n第三章 終\n\n內文\n");

        Assert.Equal(["第一章 開始:1", "第二章 繼續:1", "第三章 終:1"], Levels(book));
        Assert.Equal("全書只有這一個卷標題，且編號後直接接文字", Assert.Single(book.Suspects).Reason);
    }

    /// <summary>
    /// 孤立標題保護以單位統計時只算通過版面規律的候選（§3.1）：「回」另有一行前面不是空行、被版面規律剔除，
    /// 剩下的那一行仍是全書唯一的回，編號後直接接文字就不採用，即使全書都是這種寫法。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_lone_unit_is_judged_only_by_headings_that_pass_the_layout_rules(bool volumes)
    {
        var headings = volumes
            ? new[] { "第一卷起", "第一章a", "第二章b", "第二卷承", "第一章c", "第二章d", "第三回江湖夜雨", "第三章e" }
            : ["第一章a", "第二章b", "第三回江湖夜雨", "第四章c", "第五章d", "第六章e"];
        // Book 的每段以內文結尾，所以這一行緊接內文、前面沒有空行
        var book = Load(Book(headings) + $"第九回風起\n{Body}\n");

        Assert.DoesNotContain(book.Chapters, c => c.Title == "第三回江湖夜雨");
        var lone = Assert.Single(book.Suspects, s => s.Text == "第三回江湖夜雨");
        Assert.Equal("全書只有這一個回標題，且編號後直接接文字", lone.Reason);
        Assert.Equal("前一行不是空行", Assert.Single(book.Suspects, s => s.Text == "第九回風起").Reason);
    }

    [Fact]
    public void A_unit_whose_headings_are_all_rejected_leaves_no_empty_level()
    {
        // 卷包含章，但兩個卷號都接不上（從 5 起、只有兩個）而被剔除：章升為第 1 層
        var book = Load(Book("第五卷 起", "第一章 a", "第二章 b", "第三章 c", "第七卷 承", "第四章 d", "第五章 e"));

        Assert.Equal(["第一章 a:1", "第二章 b:1", "第三章 c:1", "第四章 d:1", "第五章 e:1"], Levels(book));
        Assert.Equal(["第五卷 起", "第七卷 承"], book.Suspects.Select(s => s.Text));
    }

    [Fact]
    public void An_empty_volume_is_still_an_upper_chapter_and_a_prologue_before_it_is_a_lowest_level_chapter()
    {
        var book = Load(Book("序章", "第一卷 起", "第一章 a", "第二章 b", "第二卷 空", "第三卷 承", "第三章 c", "第四章 d",
            "第四卷 轉", "第五章 e", "第五卷 合", "第六章 f"));

        Assert.Equal(
            ["序章:2", "第一卷 起:1*", "第一章 a:2", "第二章 b:2", "第二卷 空:1*", "第三卷 承:1*", "第三章 c:2", "第四章 d:2",
             "第四卷 轉:1*", "第五章 e:2", "第五卷 合:1*", "第六章 f:2"],
            Levels(book));
    }

    [Fact]
    public void Named_headings_are_on_the_lowest_level_in_a_three_level_book()
    {
        var book = Load(Book("楔子", "第一部 天", "第一卷 起", "第一章 a", "第二章 b", "第二卷 承", "第三章 c", "第四章 d", "後記",
            "第二部 地", "第三卷 轉", "第五章 e", "第六章 f"));

        Assert.Equal(["楔子:3", "後記:3"], book.Chapters.Where(c => c.Unit is null).Select(c => $"{c.Title}:{c.Level}"));
        Assert.DoesNotContain(book.Chapters, c => c.Unit is null && c.IsUpper);
    }

    [Fact]
    public void A_suspected_upper_heading_does_not_let_lower_numbers_restart_in_three_levels()
    {
        var book = Load(Book("第一部 天", "第一卷 起", "第一章 a", "第二章 b", "第二卷 承", "第一章 c", "第二章 d",
            "第二部 地", "第三卷 轉", "第一章 e", "第二章 f") + "\n　　第九卷書\n" + Book("第一章 x", "第三章 g"));

        Assert.Contains("第一章 x", book.Suspects.Select(s => s.Text));
        Assert.Equal("第三章 g", book.Chapters[^1].Title);
    }

    [Fact]
    public void Units_are_named_once_for_either_spelling()
    {
        var book = Load(Book("第一卷 起", "第一章 a", "第二章 b", "第二捲 承", "第三章 c", "第四章 d"));
        Assert.Equal(["卷", "章", "章", "卷", "章", "章"], book.Chapters.Select(c => c.Unit));

        var simplified = Load(Book("第一节 a", "第二節 b", "第三话 c", "第四話 d"));
        Assert.Equal(["節", "節", "話", "話"], simplified.Chapters.Select(c => c.Unit));
    }

    [Fact]
    public void The_summary_lists_each_level_by_its_most_common_unit()
    {
        Assert.Equal("偵測到 2 部、4 卷、6 章", Load(Book(
            "第一部 天", "第一卷 起", "第一章 a", "第二章 b", "第二卷 承", "第三章 c",
            "第二部 地", "第三卷 轉", "第四章 d", "第四卷 合", "第五章 e", "第六章 f")).SplitSummary(0));
        // 同一層的章與回合併計數；具名式算在最下層
        Assert.Equal("偵測到 4 章", Load(Book("序", "第一章 a", "第二回 b", "第三章 c")).SplitSummary(0));
        Assert.Equal("偵測到 2 章", Load(Book("序", "後記")).SplitSummary(0));
        Assert.Equal("偵測到 3 章", Load(Book("Chapter 1", "Chapter 2", "Chapter 3")).SplitSummary(0));
    }
}
