using System.Text;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>章節問題偵測（章節編修規格 §5.1 過短、§5.2 編號重複）：多層、一層、沒有章節三種狀態。</summary>
public class ChapterIssueTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private TxtBook Load(string text)
    {
        var path = Path.Combine(_temp.New(), "書.txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return TxtBook.Load(path);
    }

    /// <summary>每個標題寫成「標題:內文字數」；省略字數時內文 3 字。</summary>
    private static string Book(params string[] headings) => string.Concat(headings.Select(h =>
    {
        var parts = h.Split(':');
        var length = parts.Length > 1 ? int.Parse(parts[1]) : 3;
        return $"\n{parts[0]}\n　　{new string('字', length)}\n";
    }));

    private static int LineOf(TxtBook book, string title) => book.Chapters.Single(c => c.Title == title).LineNumber;

    private static string[] TooShort(TxtBook book, int threshold) =>
        ChapterIssues.Of(book, threshold).TooShort.Select(line => book.Chapters.Single(c => c.LineNumber == line).Title).ToArray();

    [Fact]
    public void Lowest_chapters_shorter_than_the_threshold_are_too_short_by_one_character_either_side()
    {
        // 上層章節（卷）只有 1 字也不檢查
        var book = Load(Book("第一卷 起:1", "第一章 a:9", "第二章 b:10", "第二卷 承:1", "第一章 c:11", "第二章 d:20"));

        Assert.Equal(["第一章 a"], TooShort(book, 10));
    }

    [Fact]
    public void In_three_levels_only_the_lowest_chapters_are_checked()
    {
        var book = Load(Book("第一部 天:1", "第一卷 起:1", "第一章 a:1", "第二章 b:50", "第二卷 承:1", "第一章 c:50", "第二章 d:50",
            "第二部 地:1", "第三卷 轉:1", "第一章 e:50", "第二章 f:50", "第四卷 合:1", "第一章 g:50", "第二章 h:1"));
        Assert.Equal(3, book.Chapters.Max(c => c.Level));

        Assert.Equal(["第一章 a", "第二章 h"], TooShort(book, 10));
    }

    [Fact]
    public void In_one_level_named_chapters_are_checked_but_the_introduction_is_not()
    {
        var book = Load("書名\n\n　　簡\n" + Book("序:2", "第一章 a:50", "第二章 b:2", "第三章 c:50"));

        Assert.Equal(["序", "第二章 b"], TooShort(book, 10));
    }

    [Fact]
    public void A_named_chapter_before_the_first_volume_is_checked()
    {
        var book = Load(Book("序章:2", "第一卷 起:1", "第一章 a:50", "第二卷 承:1", "第一章 b:50"));

        Assert.Equal(["序章"], TooShort(book, 10));
    }

    [Fact]
    public void A_threshold_of_zero_checks_nothing()
    {
        Assert.Empty(TooShort(Load(Book("第一卷 起:1", "第一章 a:1", "第二卷 承:1", "第一章 b:1")), 0));
        Assert.Empty(TooShort(Load(Book("第一章 a:1", "第二章 b:1")), 0));
    }

    [Fact]
    public void Segments_of_a_book_without_chapters_are_never_too_short()
    {
        var book = Load("　　只有一小段內文。\n");

        Assert.True(book.SplitByLength);
        Assert.Empty(ChapterIssues.Of(book, 500).TooShort);
        Assert.Empty(ChapterIssues.Of(book, 500).Duplicates);
    }

    [Fact]
    public void A_chapter_takes_in_the_text_of_a_deleted_next_chapter_and_is_no_longer_too_short()
    {
        var book = Load(Book("第一章 a:5", "第二章 b:5", "第三章 c:50"));
        Assert.Equal(["第一章 a", "第二章 b"], TooShort(book, 10));

        // 刪除第二章（#18 的編修）：章節標題與內文併入第一章
        var (a, b) = (book.Chapters[0], book.Chapters[1]);
        var edited = book with { Chapters = [a with { Paragraphs = [.. a.Paragraphs, b.Title, .. b.Paragraphs] }, book.Chapters[2]] };

        Assert.Empty(ChapterIssues.Of(edited, 10).TooShort);
    }

    /// <summary>編號重複的章節，寫成「標題→其他同號者的標題」。</summary>
    private static string[] Duplicates(TxtBook book)
    {
        string TitleAt(int line) => book.Chapters.Single(c => c.LineNumber == line).Title;
        return ChapterIssues.Of(book, 0).Duplicates.OrderBy(d => d.Key)
            .Select(d => $"{TitleAt(d.Key)}→{string.Join("、", d.Value.Select(TitleAt))}").ToArray();
    }

    [Fact]
    public void Two_chapters_with_the_same_number_in_one_level_point_at_each_other()
    {
        // 第二個「第三章」與其後兩章連號，重新接上而被採用
        var book = Load(Book("第一章 a", "第二章 b", "第三章 c", "第四章 d", "第三章 e", "第四章 f", "第五章 g"));

        Assert.Equal(["第三章 c→第三章 e", "第四章 d→第四章 f", "第三章 e→第三章 c", "第四章 f→第四章 d"], Duplicates(book));
    }

    [Fact]
    public void Three_chapters_with_the_same_number_each_point_at_the_other_two()
    {
        var book = Load(Book("第一章 a", "第二章 b", "第二章 c", "第三章 d", "第四章 e", "第二章 f", "第三章 g", "第四章 h"));

        Assert.Equal(
            ["第二章 b→第二章 c、第二章 f", "第二章 c→第二章 b、第二章 f", "第三章 d→第三章 g", "第四章 e→第四章 h",
             "第二章 f→第二章 b、第二章 c", "第三章 g→第三章 d", "第四章 h→第四章 e"],
            Duplicates(book));
    }

    [Fact]
    public void Numbers_restarted_under_a_volume_start_a_new_sequence_but_numbers_continued_across_volumes_do_not()
    {
        // 前兩卷章號跨卷連續（第二卷的第二章與第一卷重複），第三卷才從 1 重編
        var book = Load(Book(
            "第一卷 起", "第一章 a", "第二章 b", "第三章 c",
            "第二卷 承", "第二章 d", "第三章 e", "第四章 f",
            "第三卷 轉", "第一章 g", "第二章 h"));
        Assert.Empty(book.Suspects);

        Assert.Equal(["第二章 b→第二章 d", "第三章 c→第三章 e", "第二章 d→第二章 b", "第三章 e→第三章 c"], Duplicates(book));
    }

    [Fact]
    public void In_three_levels_each_level_has_its_own_sequences_and_upper_chapters_can_repeat_too()
    {
        var book = Load(Book(
            "第一部 天", "第一卷 起", "第一章 a", "第二章 b", "第二卷 承", "第一章 c", "第二章 d",
            "第二部 地", "第一卷 轉", "第一章 e", "第二章 f", "第二卷 合", "第一章 g", "第二章 h",
            "第二部 人", "第一卷 終", "第一章 i", "第二章 j", "第二卷 末", "第一章 k", "第二章 l",
            "第三部 完", "第一卷 尾", "第一章 m", "第二章 n", "第二卷 結", "第一章 o", "第二章 p",
            "第四部 續", "第一卷 外", "第一章 q", "第二章 r", "第二卷 傳", "第一章 s", "第二章 t"));
        Assert.Equal(3, book.Chapters.Max(c => c.Level));
        Assert.Empty(book.Suspects);

        Assert.Equal(["第二部 地→第二部 人", "第二部 人→第二部 地"], Duplicates(book));
    }

    [Fact]
    public void English_chapter_numbers_are_compared_too()
    {
        var book = Load(Book("Chapter 1", "Chapter 2", "Chapter 3", "Chapter 2", "Chapter 3", "Chapter 4"));

        Assert.Equal(["Chapter 2→Chapter 2", "Chapter 3→Chapter 3", "Chapter 2→Chapter 2", "Chapter 3→Chapter 3"], Duplicates(book));
    }

    [Fact]
    public void Parts_of_one_chapter_in_either_bracket_are_not_duplicates()
    {
        var book = Load(Book("第一章 a", "第二章 b（上）", "第二章 b（中）", "第二章 b(下)", "第二章 b（續）", "第三章 c"));
        Assert.Empty(book.Suspects);

        Assert.Empty(Duplicates(book));
    }

    [Fact]
    public void Deleting_one_of_two_duplicates_clears_the_other_and_renaming_does_not_change_the_number()
    {
        var book = Load(Book("第一章 a", "第二章 b", "第三章 c", "第二章 d", "第三章 e", "第四章 f"));
        Assert.Equal(4, ChapterIssues.Of(book, 0).Duplicates.Count);

        // #18 的編修：改標題後仍以原標題的編號比對；刪除第二個「第二章」後第一個不再重複
        var renamed = book with { Chapters = [.. book.Chapters.Select(c => c with { Title = "改名" })] };
        Assert.Equal(4, ChapterIssues.Of(renamed, 0).Duplicates.Count);
        var deleted = book with { Chapters = [.. book.Chapters.Where(c => c.Title != "第二章 d")] };
        Assert.Equal(["第三章 c→第三章 e", "第三章 e→第三章 c"], Duplicates(deleted));
    }

    [Fact]
    public void Deleting_a_volume_does_not_merge_the_sequences_around_it()
    {
        var book = Load(Book("第一卷 起", "第一章 a", "第二章 b", "第二卷 承", "第一章 c", "第二章 d"));
        var deleted = book with { Chapters = [.. book.Chapters.Where(c => c.Title != "第二卷 承")] };

        Assert.Empty(Duplicates(deleted));
    }

    [Fact]
    public void The_log_summary_counts_each_kind_of_issue()
    {
        var twoLevels = Load(Book("第一卷 起", "第一章 a:50", "第二章 b:50", "第二卷 承", "第二章 c:50", "第三章 d:2", "第四章 e:50")
            + "\n　　第九回又是誰\n");
        Assert.Equal("偵測到 2 卷、5 章（過短 1 章、編號重複 2 章、疑似標題 1 行，可用『預覽章節』查看）", twoLevels.SplitSummary(10));

        var threeLevels = Load(Book("第一部 天", "第一卷 起", "第一章 a:50", "第二章 b:2", "第二卷 承", "第一章 c:50",
            "第二部 地", "第三卷 轉", "第一章 d:50", "第四卷 合", "第一章 e:50", "第二章 f:50"));
        Assert.Equal("偵測到 2 部、4 卷、6 章（過短 1 章，可用『預覽章節』查看）", threeLevels.SplitSummary(10));

        var oneLevel = Load(Book("第一章 a:50", "第二章 b:2", "第三章 c:50"));
        Assert.Equal("偵測到 3 章（過短 1 章，可用『預覽章節』查看）", oneLevel.SplitSummary(10));
        Assert.Equal("偵測到 3 章", oneLevel.SplitSummary(0));
    }

    [Fact]
    public void The_log_summary_of_a_book_without_chapters_mentions_only_suspected_headings()
    {
        Assert.Equal("沒有找到章節標題，改為每 10,000 字分一段", Load("　　只有內文。\n").SplitSummary(500));
        Assert.Equal("沒有找到章節標題，改為每 10,000 字分一段（疑似標題 1 行，可用『預覽章節』查看）",
            Load("　　只有內文。\n\n第一章說的是\n").SplitSummary(500));
    }

    [Fact]
    public void An_upper_chapter_left_empty_is_still_not_checked()
    {
        var book = Load(Book("第一卷 起:1", "第一章 a:50", "第二卷 承:1", "第一章 b:50"));
        var edited = book with { Chapters = [.. book.Chapters.Take(3)] };  // 第二卷底下的章被刪除

        Assert.Empty(ChapterIssues.Of(edited, 10).TooShort);
    }
}
