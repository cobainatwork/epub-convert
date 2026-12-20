using System.Text;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>章節切分（規格 §4）：哪些行成為章節標題、哪些只是疑似標題。</summary>
public class ChapterSplitTests : IDisposable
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

    /// <summary>每個標題前空一行、其後一段縮排的內文，像一般網路小說。</summary>
    private static string Book(params string[] headings) =>
        string.Concat(headings.Select(h => $"\n{h}\n{Body}\n"));

    private static string[] Titles(TxtBook book) => book.Chapters.Select(c => c.Title).ToArray();

    private static string[] SuspectTexts(TxtBook book) => book.Suspects.Select(s => s.Text).ToArray();

    [Fact]
    public void Numbered_headings_with_a_name_after_a_space_are_chapters()
    {
        var book = Load(Book("第1章 開端", "第2章 轉折", "第3章 結局"));

        Assert.Equal(["第1章 開端", "第2章 轉折", "第3章 結局"], Titles(book));
        Assert.All(book.Chapters, c => Assert.Equal(["內文。"], c.Paragraphs));
        Assert.Empty(book.Suspects);
    }

    [Fact]
    public void A_heading_word_in_the_middle_of_a_sentence_is_not_a_chapter()
    {
        var book = Load(Book("第一章 開端") + "　　這是開天闢地的第一回\n" + Book("第二章 轉折"));

        Assert.Equal(["第一章 開端", "第二章 轉折"], Titles(book));
        Assert.Equal(["內文。", "這是開天闢地的第一回"], book.Chapters[0].Paragraphs);
        Assert.Empty(book.Suspects);
    }

    [Fact]
    public void Punctuation_in_a_title_does_not_stop_it_being_a_chapter()
    {
        var book = Load(Book("第1章 你還好嗎？", "第2章 不，我很好！", "第3章 這樣啊……"));

        Assert.Equal(3, book.Chapters.Count);
        Assert.Empty(book.Suspects);
    }

    [Theory]
    [InlineData("第九十九章", "第一百章", "第一百零一章", "第一零二章", "第１０３章", "第104章")]
    [InlineData("第十八章", "第十九章", "第廿章", "第廿一章", "第二十二章", "第二三章")]
    [InlineData("第二十九章", "第卅章", "第三十一章", "第三二章", "第33章", "第三十四章")]
    [InlineData("第一九九章", "第兩百章", "第二〇一章", "第二零二章", "第两百零三章", "第二百〇四章")]
    [InlineData("第九千九百九十九章", "第一萬章", "第10001章", "第一万零二章", "第一〇〇〇三章", "第一萬零四章")]
    public void Chinese_and_full_width_numbers_are_read_as_the_same_running_sequence(params string[] headings)
    {
        var book = Load(Book(headings.Select(h => h + " 名稱").ToArray()));

        Assert.Equal(headings.Length, book.Chapters.Count);
        Assert.Empty(book.Suspects);
    }

    [Fact]
    public void English_chapter_headings_are_recognised_in_any_case_and_spacing()
    {
        var book = Load(Book("Chapter 1", "Chapter2", "chapter 3:", "CHAPTER.4", "Chapter 5. The End"));

        Assert.Equal(["Chapter 1", "Chapter2", "chapter 3:", "CHAPTER.4", "Chapter 5. The End"], Titles(book));
    }

    [Fact]
    public void An_english_chapter_that_breaks_the_numbering_is_a_suspect()
    {
        var book = Load(Book("Chapter 1", "Chapter 2", "Chapter 40", "Chapter 3"));

        Assert.Equal(["Chapter 40"], SuspectTexts(book));
    }

    [Fact]
    public void Named_headings_are_chapters_but_introduction_lines_are_not()
    {
        var book = Load(
            "書名\n\n內容簡介：\n簡介\n\n序\n" + Body + "\n\n楔子 夢\n" + Body + "\n" +
            Book("第一章 起", "第二章 承") + "\n后记：感想\n" + Body + "\n\n番外 一\n" + Body + "\n\n完本感言\n" + Body + "\n");

        Assert.Equal(["序", "楔子 夢", "第一章 起", "第二章 承", "后记：感想", "番外 一", "完本感言"], Titles(book));
        Assert.Equal(["書名", "內容簡介：", "簡介"], book.Introduction);
    }

    [Fact]
    public void A_line_merely_starting_with_a_named_heading_word_is_text()
    {
        var book = Load(Book("第一章 起") + "\n序言是作者寫的\n" + Book("第二章 承"));

        Assert.Equal(["第一章 起", "第二章 承"], Titles(book));
    }

    [Fact]
    public void A_volume_sentence_written_unlike_the_other_volume_headings_is_text()
    {
        // 內文不縮排、段落之間空行：版面規律分不出來，只靠寫法一致把關。
        // 章要比卷多、且多數卷後有章，卷才包含章（章節編修規格 §3.1），所以每卷兩章
        var book = Load("第一卷 起源\n\n第一章 開始\n\n第二捲書記載了遠古的歷史\n\n內文\n\n第二章 承接\n\n內文\n\n" +
            "第二卷 發展\n\n第三章 繼續\n\n內文\n\n第四章 終\n\n內文\n");

        Assert.Equal(["第一卷 起源", "第一章 開始", "第二章 承接", "第二卷 發展", "第三章 繼續", "第四章 終"], Titles(book));
        var suspect = Assert.Single(book.Suspects);
        Assert.Equal(("第二捲書記載了遠古的歷史", "寫法與其他標題不同"), (suspect.Text, suspect.Reason));
        Assert.Equal(["第二捲書記載了遠古的歷史", "內文"], book.Chapters[1].Paragraphs);
    }

    [Fact]
    public void The_only_volume_like_line_in_a_book_must_be_separated_from_its_name()
    {
        var book = Load("第一章 開始\n\n內文\n\n第二捲書記載了遠古的歷史\n\n內文\n\n第二章 繼續\n\n內文\n");

        Assert.Equal(["第一章 開始", "第二章 繼續"], Titles(book));
        var suspect = Assert.Single(book.Suspects);
        Assert.Equal((5, "全書只有這一個卷標題，且編號後直接接文字"), (suspect.LineNumber, suspect.Reason));
    }

    [Fact]
    public void A_missing_chapter_leaves_one_gap_and_the_rest_still_counts()
    {
        var book = Load(Book("第47章 a", "第48章 b", "第49章 c", "第51章 d", "第52章 e", "第53章 f"));

        Assert.Equal(6, book.Chapters.Count);
        Assert.Empty(book.Suspects);
    }

    [Fact]
    public void A_stray_number_before_the_story_starts_is_dropped_from_the_chapters()
    {
        var book = Load("內容簡介：\n" + Book("第二十章 試閱", "第一章 起", "第二章 承", "第三章 轉"));

        Assert.Equal(["第一章 起", "第二章 承", "第三章 轉"], Titles(book));
        var suspect = Assert.Single(book.Suspects);
        Assert.Equal(("第二十章 試閱", "開頭的編號與後文接不上"), (suspect.Text, suspect.Reason));
        Assert.Equal(["內容簡介：", "第二十章 試閱", "內文。"], book.Introduction);
    }

    [Fact]
    public void A_story_that_starts_at_one_keeps_its_opening_chapters_even_when_three_is_missing()
    {
        var book = Load(Book("第1章 a", "第2章 b", "第4章 d", "第5章 e", "第6章 f"));

        Assert.Equal(5, book.Chapters.Count);
        Assert.Empty(book.Suspects);
    }

    [Fact]
    public void Two_gaps_within_three_chapters_mid_book_leave_the_chapters_between_as_suspects_not_dropped_openings()
    {
        // 規格 §10：連續 3 個遞增才能重新接上，所以 102、103 接不上；它們不是開頭，不以「開頭」的理由剔除
        var book = Load(Book("第98章 a", "第99章 a", "第100章 b", "第102章 c", "第103章 d", "第105章 e", "第106章 f", "第107章 g"));

        Assert.Equal(["第98章 a", "第99章 a", "第100章 b", "第105章 e", "第106章 f", "第107章 g"], Titles(book));
        Assert.Equal(["與上一章編號接不上", "與上一章編號接不上"], book.Suspects.Select(s => s.Reason));
        Assert.Equal(["內文。", "第102章 c", "內文。", "第103章 d", "內文。"], book.Chapters[2].Paragraphs);
    }

    [Fact]
    public void Volume_spelled_with_either_character_continues_the_same_sequence()
    {
        var book = Load(Book("第一卷 起", "第一章 a", "第二章 b", "第二捲 承", "第三章 c"));

        Assert.Equal([true, false, false, true, false], book.Chapters.Select(c => c.IsUpper));
        Assert.Empty(book.Suspects);
    }

    [Theory]
    [InlineData("第一章", "第二章 初生", "第三章 長大")]
    [InlineData("第一章", "第二章初生", "第三章長大")]
    public void A_first_chapter_without_a_name_is_kept_alongside_named_ones(params string[] headings)
    {
        var book = Load(Book(headings));

        Assert.Equal(headings, Titles(book));
    }

    [Theory]
    [InlineData("（上）", "（下）")]
    [InlineData("(上)", "(續)")]
    public void A_chapter_split_into_parts_may_repeat_its_number(string first, string second)
    {
        var book = Load(Book("第4章 戰", "第5章 決戰" + first, "第5章 決戰" + second, "第6章 後"));

        Assert.Equal(4, book.Chapters.Count);
        Assert.Empty(book.Suspects);
    }

    [Fact]
    public void A_repeated_number_without_a_part_mark_is_a_suspect()
    {
        var book = Load(Book("第4章 戰", "第5章 決戰", "第5章 決戰", "第6章 後"));

        Assert.Equal(["第4章 戰", "第5章 決戰", "第6章 後"], Titles(book));
        Assert.Equal((8, "與上一章編號接不上"), (book.Suspects.Single().LineNumber, book.Suspects.Single().Reason));
    }

    [Fact]
    public void Indented_text_without_blank_lines_rejects_indented_lookalikes_but_keeps_flush_headings()
    {
        var book = Load("第一章 起\n　　內文\n　　第三章就要來了\n第二章 承\n　　內文\n第三章 轉\n　　內文\n");

        Assert.Equal(["第一章 起", "第二章 承", "第三章 轉"], Titles(book));
        var suspect = Assert.Single(book.Suspects);
        Assert.Equal((3, "與內文同樣縮排"), (suspect.LineNumber, suspect.Reason));
    }

    [Fact]
    public void Text_without_indents_or_blank_lines_still_splits()
    {
        var book = Load("第一章 起\n內文\n第二章 承\n內文\n第三章 轉\n內文\n");

        Assert.Equal(["第一章 起", "第二章 承", "第三章 轉"], Titles(book));
    }

    [Fact]
    public void When_headings_are_indented_like_every_other_line_they_are_all_kept()
    {
        var book = Load("　　第一章 起\n　　內文\n　　第二章 承\n　　內文\n　　第三章 轉\n　　內文\n");

        Assert.Equal(["第一章 起", "第二章 承", "第三章 轉"], Titles(book));
    }

    [Fact]
    public void Headings_indented_deeper_than_the_text_to_look_centred_are_kept()
    {
        var book = Load(Book("        第一章 起", "        第二章 承", "        第三章 轉"));

        Assert.Equal(["第一章 起", "第二章 承", "第三章 轉"], Titles(book));
    }

    [Fact]
    public void When_headings_follow_blank_lines_a_lookalike_inside_a_paragraph_block_is_a_suspect()
    {
        var book = Load(Book("第一章 起") + "第二章 不是標題\n" + Book("第二章 承", "第三章 轉", "第四章 合", "第五章 終"));

        Assert.Equal(["第一章 起", "第二章 承", "第三章 轉", "第四章 合", "第五章 終"], Titles(book));
        Assert.Equal("前一行不是空行", book.Suspects.Single().Reason);
    }

    [Fact]
    public void Two_lookalike_lines_in_a_row_inside_a_paragraph_block_are_both_suspects()
    {
        var real = Enumerable.Range(2, 9).Select(n => $"第{n}章 真").ToArray();
        var book = Load(Book("第1章 起") + "第2章 不是\n第3章 也不是\n" + Book(real));

        Assert.Equal(["第2章 不是", "第3章 也不是"], SuspectTexts(book));
        Assert.Equal(10, book.Chapters.Count);
    }

    [Fact]
    public void A_chapter_directly_under_its_volume_heading_counts_as_set_apart()
    {
        var book = Load("\n第一卷 起\n第一章 a\n" + Body + "\n" + Book("第二章 b", "第三章 c", "第四章 d", "第五章 e"));

        Assert.Equal(["第一卷 起", "第一章 a", "第二章 b", "第三章 c", "第四章 d", "第五章 e"], Titles(book));
    }

    [Fact]
    public void Chapters_restart_at_one_after_each_adopted_volume_and_chapters_before_the_first_volume_stay()
    {
        var book = Load(Book("楔子", "第一章 前傳", "第一卷 起", "第一章 a", "第二章 b", "第二卷 承", "第一章 c", "第二章 d"));

        Assert.Equal(8, book.Chapters.Count);
        Assert.Equal([2, 5], book.Chapters.Select((c, i) => (c, i)).Where(x => x.c.IsUpper).Select(x => x.i));
        Assert.Empty(book.Suspects);
    }

    [Fact]
    public void A_stray_number_right_after_a_volume_does_not_use_up_the_restart_at_one()
    {
        var book = Load(Book("第一卷 起", "第一章 a", "第二章 b", "第三章 c", "第二卷 承", "第九章 x", "第一章 d", "第二章 e"));

        Assert.Equal(["第九章 x"], SuspectTexts(book));
    }

    [Fact]
    public void Chapters_also_may_keep_counting_across_volumes()
    {
        var book = Load(Book("第一卷 起", "第一章 a", "第二章 b", "第二卷 承", "第三章 c", "第四章 d"));

        Assert.Equal(6, book.Chapters.Count);
    }

    [Fact]
    public void A_suspected_volume_heading_does_not_let_chapter_numbers_restart()
    {
        var book = Load(Book("第一卷 起", "第一章 a", "第二章 b", "第三章 c") + "\n　　第二卷書記載了遠古的歷史\n" + Book("第一章 d", "第二章 e"));

        Assert.Equal(["第一卷 起", "第一章 a", "第二章 b", "第三章 c"], Titles(book));
        Assert.Equal(["第二卷書記載了遠古的歷史", "第一章 d", "第二章 e"], SuspectTexts(book));
    }

    [Fact]
    public void Every_line_of_text_ends_up_in_the_book_exactly_once()
    {
        var text = "書名\n" + Book("第二十章 試閱", "第一卷 起", "第一章 a", "第二章 b") + "　　第三章就要來了\n" + Book("第三章 c", "第五章 x", "番外");
        var book = Load(text);

        var nonEmpty = text.Split('\n').Count(l => l.Trim().Length > 0);
        Assert.Equal(nonEmpty, book.Introduction.Count + book.Chapters.Sum(c => 1 + c.Paragraphs.Count));
    }

    [Fact]
    public void A_book_without_headings_is_split_about_every_ten_thousand_characters_between_paragraphs()
    {
        var paragraph = new string('字', 4_000);
        var book = Load(string.Join("\n", Enumerable.Repeat(paragraph, 7)));

        Assert.True(book.SplitByLength);
        Assert.Equal(["第 1 段", "第 2 段", "第 3 段"], Titles(book));
        Assert.Equal([3, 3, 1], book.Chapters.Select(c => c.Paragraphs.Count));
        Assert.Equal([1, 4, 7], book.Chapters.Select(c => c.LineNumber));
        Assert.All(book.Chapters, c => Assert.Equal((1, false, null), (c.Level, c.IsUpper, c.Unit)));
        Assert.Empty(book.Introduction);
        Assert.Equal("沒有找到章節標題，改為每 10,000 字分一段", book.SplitSummary());
    }

    [Fact]
    public void Suspects_alone_do_not_make_a_book_with_headings()
    {
        var book = Load("前面的文字\n\n第二十章 試閱\n\n內文\n");

        Assert.True(book.SplitByLength);
        Assert.Equal(["前面的文字", "第二十章 試閱", "內文"], Assert.Single(book.Chapters).Paragraphs);
        Assert.Single(book.Suspects);
    }

    [Fact]
    public void The_summary_counts_volumes_chapters_and_suspects()
    {
        var book = Load(Book("第一卷 起", "第一章 a", "第二章 b", "第二卷 承", "第三章 c", "第九章 x", "第四章 d"));

        Assert.Equal("偵測到 2 卷、4 章（疑似標題 1 行未採用，可用『預覽章節』查看）", book.SplitSummary());
        Assert.Equal("偵測到 1 章", Load(Book("第一章 起")).SplitSummary());
    }
}
