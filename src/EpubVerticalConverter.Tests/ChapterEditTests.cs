using System.Text;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>章節編修（章節編修規格 §6）：改標題與刪除存在 TXT 旁的章節設定檔，載入時重新套用。</summary>
public class ChapterEditTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private string WriteTxt(string text)
    {
        var path = Path.Combine(_temp.New(), "書.txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    /// <summary>每個標題後接一行內文「「標題」的內文」（不以「第」開頭，免得內文成了候選行），標題前空一行。</summary>
    private static string Book(params string[] headings) =>
        string.Concat(headings.Select(h => $"\n{h}\n「{h}」的內文。\n"));

    /// <summary>Book() 中第 n 個標題（從 0 起）的行號。</summary>
    private static int Line(int n) => n * 3 + 2;

    private static string[] Titles(TxtBook book) => book.Chapters.Select(c => c.Title).ToArray();

    [Fact]
    public void Renaming_a_chapter_changes_its_title_when_the_book_is_loaded_again()
    {
        var txt = WriteTxt(Book("第一章 起", "第二章 承"));

        ChapterEditSession.Open(txt).Rename(Line(1), "第二章 新名");

        Assert.Equal(["第一章 起", "第二章 新名"], Titles(TxtBook.Load(txt)));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(txt)!, "書.chapters.json")));
    }

    [Fact]
    public void Renaming_again_overwrites_the_record_and_renaming_back_to_the_original_removes_it()
    {
        var txt = WriteTxt(Book("第一章 起", "第二章 承"));

        ChapterEditSession.Open(txt).Rename(Line(1), "第二章 甲");
        ChapterEditSession.Open(txt).Rename(Line(1), "第二章 乙");
        var edit = Assert.Single(ChapterSettings.Read(txt).Edits);
        Assert.Equal(new ChapterEdit(ChapterEditAction.Rename, "第二章 承", 1, 1, Line(1), "第二章 乙"), edit);

        ChapterEditSession.Open(txt).Rename(Line(1), "第二章 承");
        Assert.Empty(ChapterSettings.Read(txt).Edits);
        Assert.False(File.Exists(ChapterSettings.PathOf(txt)));   // 沒有編修時不留空設定檔
        Assert.Equal(["第一章 起", "第二章 承"], Titles(TxtBook.Load(txt)));
    }

    /// <summary>全書內文的字數總和：簡介頁、每個章節的標題與段落（§6.2）。</summary>
    private static int TotalChars(TxtBook book) =>
        book.Introduction.Sum(ChapterSplitter.CharCount)
        + book.Chapters.Sum(c => (book.SplitByLength ? 0 : ChapterSplitter.CharCount(c.Title)) + c.Paragraphs.Sum(ChapterSplitter.CharCount));

    [Fact]
    public void Deleting_a_chapter_appends_its_title_line_and_text_to_the_previous_chapter_without_losing_text()
    {
        var txt = WriteTxt("簡介。\n" + Book("第一章 起", "第二章 承", "第三章 轉"));
        var before = TotalChars(TxtBook.Load(txt));

        ChapterEditSession.Open(txt).Delete([Line(1) + 1]);   // 簡介佔一行

        var book = TxtBook.Load(txt);
        Assert.Equal(["第一章 起", "第三章 轉"], Titles(book));
        Assert.Equal(["「第一章 起」的內文。", "第二章 承", "「第二章 承」的內文。"], book.Chapters[0].Paragraphs);
        Assert.Equal(before, TotalChars(book));
    }

    [Fact]
    public void Deleting_the_first_chapter_appends_it_to_the_introduction_page_creating_one_if_needed()
    {
        var withIntroduction = WriteTxt("簡介。\n" + Book("第一章 起", "第二章 承"));
        var without = WriteTxt(Book("第一章 起", "第二章 承"));

        ChapterEditSession.Open(withIntroduction).Delete([Line(0) + 1]);
        ChapterEditSession.Open(without).Delete([Line(0)]);

        Assert.Equal(["簡介。", "第一章 起", "「第一章 起」的內文。"], TxtBook.Load(withIntroduction).Introduction);
        Assert.Equal(["第一章 起", "「第一章 起」的內文。"], TxtBook.Load(without).Introduction);
        Assert.Equal(["第二章 承"], Titles(TxtBook.Load(without)));
    }

    [Fact]
    public void Deleting_a_renamed_chapter_turns_its_record_into_a_deletion()
    {
        var txt = WriteTxt(Book("第一章 起", "第二章 承"));

        ChapterEditSession.Open(txt).Rename(Line(1), "第二章 新名");
        ChapterEditSession.Open(txt).Delete([Line(1)]);

        var edit = Assert.Single(ChapterSettings.Read(txt).Edits);
        Assert.Equal(new ChapterEdit(ChapterEditAction.Delete, "第二章 承", 1, 1, Line(1)), edit);
        Assert.Equal(["第一章 起"], Titles(TxtBook.Load(txt)));
    }

    /// <summary>目錄寫成「縮排＋標題」，上層章節加「*」：看目錄的巢狀。</summary>
    private static string[] Tree(string txt) => [.. TocTree.Of(TxtBook.Load(txt).TableOfContents)];

    [Fact]
    public void Deleting_an_upper_chapter_moves_its_own_text_to_the_previous_chapter_and_its_chapters_to_the_previous_upper_chapter()
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 a", "第二章 b", "第二卷 乙", "第三章 c", "第四章 d"));
        var before = TotalChars(TxtBook.Load(txt));

        ChapterEditSession.Open(txt).Delete([Line(3)]);

        var book = TxtBook.Load(txt);
        Assert.Equal(["第一卷 甲*", "  第一章 a", "  第二章 b", "  第三章 c", "  第四章 d"], Tree(txt));
        Assert.Equal(["「第二章 b」的內文。", "第二卷 乙", "「第二卷 乙」的內文。"], book.Chapters[2].Paragraphs);
        Assert.Equal(before, TotalChars(book));
    }

    [Fact]
    public void Chapters_of_a_deleted_first_upper_chapter_move_up_a_level()
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 a", "第二章 b", "第二卷 乙", "第三章 c", "第四章 d"));

        ChapterEditSession.Open(txt).Delete([Line(0)]);

        Assert.Equal(["簡介", "第一章 a", "第二章 b", "第二卷 乙*", "  第三章 c", "  第四章 d"], Tree(txt));
    }

    [Fact]
    public void Deleting_a_middle_level_chapter_in_a_three_level_book_moves_its_chapters_to_the_previous_one_of_that_level()
    {
        var txt = WriteTxt(Book(
            "第一部 天", "第一卷 起", "第一章 a", "第二章 b", "第二卷 承", "第一章 c", "第二章 d",
            "第二部 地", "第一卷 轉", "第一章 e", "第二章 f", "第二卷 合", "第一章 g", "第二章 h"));
        var before = TotalChars(TxtBook.Load(txt));

        ChapterEditSession.Open(txt).Delete([Line(8)]);   // 第二部的第一卷：之前沒有同部的卷，章改歸第二部

        Assert.Equal(
            ["第一部 天*", "  第一卷 起*", "    第一章 a", "    第二章 b", "  第二卷 承*", "    第一章 c", "    第二章 d",
             "第二部 地*", "  第一章 e", "  第二章 f", "  第二卷 合*", "    第一章 g", "    第二章 h"],
            Tree(txt));
        Assert.Equal(before, TotalChars(TxtBook.Load(txt)));
    }

    [Fact]
    public void Deleting_the_first_chapter_of_an_upper_chapter_and_then_the_upper_chapter_loses_no_text()
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 a", "第二章 b", "第二卷 乙", "第一章 c", "第二章 d"));
        var before = TotalChars(TxtBook.Load(txt));

        ChapterEditSession.Open(txt).Delete([Line(4)]);
        ChapterEditSession.Open(txt).Delete([Line(3)]);

        var book = TxtBook.Load(txt);
        Assert.Equal(["第一卷 甲", "第一章 a", "第二章 b", "第二章 d"], Titles(book));
        Assert.Equal(["「第二章 b」的內文。", "第二卷 乙", "「第二卷 乙」的內文。", "第一章 c", "「第一章 c」的內文。"], book.Chapters[2].Paragraphs);
        Assert.Equal(before, TotalChars(book));
    }

    [Fact]
    public void An_upper_chapter_whose_chapters_are_all_deleted_is_still_an_upper_chapter()
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 a", "第二章 b", "第二卷 乙", "第一章 c", "第二章 d"));

        ChapterEditSession.Open(txt).Delete([Line(4), Line(5)]);

        Assert.Equal(["第一卷 甲*", "  第一章 a", "  第二章 b", "第二卷 乙*"], Tree(txt));
    }

    [Theory]
    [InlineData("第一卷 甲", "第一章 a", "第二章 b", "第二卷 乙", "第一章 c", "第二章 d")]   // 兩層
    [InlineData("第一章 a", "第二章 b", "第三章 c")]   // 一層
    public void Deleting_every_chapter_splits_the_whole_text_by_length_like_a_txt_without_headings(params string[] headings)
    {
        // 書名行與作者行也在：與一開始就沒有標題的 TXT 相同，它們成為正文，全書不少一個字
        var text = "《書》\n作者：某人\n簡介。\n" + Book(headings);
        var txt = WriteTxt(text);

        ChapterEditSession.Open(txt).Delete([.. headings.Select((_, i) => Line(i) + 3)]);

        var book = TxtBook.Load(txt);
        Assert.True(book.SplitByLength);
        Assert.True(book.Edits.NoChaptersLeft);
        Assert.Equal(["第 1 段"], Titles(book));
        Assert.Empty(book.Introduction);
        Assert.Equal(ChapterSplitter.CharCount(text), TotalChars(book));
        Assert.Equal("章節編修後沒有章節，改為每 10,000 字分一段", book.SplitSummary(shortThreshold: 0));
        Assert.Equal("章節編修後沒有章節，將每 10,000 字分一段，共 1 段", book.PreviewSummary());
    }

    [Fact]
    public void Edits_can_be_undone_one_by_one_in_any_order_even_after_every_chapter_was_deleted()
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 a", "第二章 b", "第二卷 乙", "第三章 c"));
        ChapterEditSession.Open(txt).Rename(Line(2), "第二章 新名");
        ChapterEditSession.Open(txt).Delete([.. Enumerable.Range(0, 5).Select(Line)]);
        Assert.True(TxtBook.Load(txt).SplitByLength);

        var edits = ChapterSettings.Read(txt).Edits;
        void Undo(string original) => ChapterEditSession.Open(txt).Restore(edits.Single(e => e.Original == original));

        Undo("第一章 a");
        Assert.Equal(["簡介", "第一章 a"], Tree(txt));
        Undo("第一卷 甲");
        Assert.Equal(["第一卷 甲*", "  第一章 a"], Tree(txt));
        Undo("第三章 c");
        Assert.Equal(["第一卷 甲*", "  第一章 a", "  第三章 c"], Tree(txt));
        Undo("第二章 b");
        Undo("第二卷 乙");
        Assert.Equal(["第一卷 甲*", "  第一章 a", "  第二章 b", "第二卷 乙*", "  第三章 c"], Tree(txt));
        Assert.False(File.Exists(ChapterSettings.PathOf(txt)));
    }

    [Fact]
    public void Undoing_everything_deletes_the_settings_file()
    {
        var txt = WriteTxt(Book("第一章 a", "第二章 b"));
        ChapterEditSession.Open(txt).Rename(Line(0), "第一章 新名");
        ChapterEditSession.Open(txt).Delete([Line(1)]);

        ChapterEditSession.Open(txt).RestoreAll();

        Assert.False(File.Exists(ChapterSettings.PathOf(txt)));
        Assert.Equal(["第一章 a", "第二章 b"], Titles(TxtBook.Load(txt)));
    }

    /// <summary>改寫 TXT（模擬使用者事後修改原檔），設定檔不動。</summary>
    private static void Rewrite(string txt, string text) => File.WriteAllText(txt, text, new UTF8Encoding(false));

    [Fact]
    public void Edits_still_apply_after_lines_are_added_before_the_chapters()
    {
        var txt = WriteTxt(Book("第一章 a", "第二章 b", "第三章 c"));
        ChapterEditSession.Open(txt).Rename(Line(0), "第一章 新名");
        ChapterEditSession.Open(txt).Delete([Line(1)]);

        Rewrite(txt, "新增的簡介。\n再一行。\n" + Book("第一章 a", "第二章 b", "第三章 c"));

        var book = TxtBook.Load(txt);
        Assert.Equal(["第一章 新名", "第三章 c"], Titles(book));
        Assert.Equal(2, book.Edits.Applied);
        Assert.Empty(book.Edits.Unmatched);
    }

    [Fact]
    public void When_a_duplicate_title_is_removed_from_the_txt_the_deletion_of_the_other_one_no_longer_matches()
    {
        var txt = WriteTxt(Book("第一章 前", "第二章 決戰", "第二章 決戰", "第三章 後", "第四章 終"));
        ChapterEditSession.Open(txt).Delete([Line(2)]);
        Assert.Equal(["第一章 前", "第二章 決戰", "第三章 後", "第四章 終"], Titles(TxtBook.Load(txt)));

        Rewrite(txt, Book("第一章 前", "第二章 決戰", "第三章 後", "第四章 終"));

        var book = TxtBook.Load(txt);
        Assert.Equal(["第一章 前", "第二章 決戰", "第三章 後", "第四章 終"], Titles(book));   // 留下的那一個沒有被刪
        Assert.Equal(0, book.Edits.Applied);
        Assert.Equal("第二章 決戰", Assert.Single(book.Edits.Unmatched).Original);
    }

    [Fact]
    public void When_one_of_several_same_titles_is_renamed_in_the_txt_edits_of_that_title_no_longer_match_in_any_volume()
    {
        string Volumes(string thirdFirstChapter) => Book(
            "第一卷 甲", "第一章", "第二章", "第二卷 乙", "第一章", "第二章", "第三卷 丙", thirdFirstChapter, "第二章");
        var txt = WriteTxt(Volumes("第一章"));
        ChapterEditSession.Open(txt).Delete([Line(4)]);   // 第二卷的第一章（同名 3 個中的第 2 個）

        Rewrite(txt, Volumes("第一章 改了"));

        var book = TxtBook.Load(txt);
        Assert.Equal(2, book.Chapters.Count(c => c.Title == "第一章"));   // 第一、二卷的都在，沒有跨卷刪錯
        Assert.Single(book.Edits.Unmatched);
    }

    [Fact]
    public void An_edit_whose_title_was_changed_in_the_txt_no_longer_matches()
    {
        var txt = WriteTxt(Book("第一章 a", "第二章 b"));
        ChapterEditSession.Open(txt).Rename(Line(1), "第二章 新名");

        Rewrite(txt, Book("第一章 a", "第二章 b 修訂"));

        var book = TxtBook.Load(txt);
        Assert.Equal(["第一章 a", "第二章 b 修訂"], Titles(book));
        Assert.Equal("第二章 b", Assert.Single(book.Edits.Unmatched).Original);
    }

    [Fact]
    public void A_new_edit_replaces_an_unmatched_one_with_the_same_title_and_occurrence_so_the_file_stays_readable()
    {
        var txt = WriteTxt(Book("第一章 a", "第二章 b", "第二章 b", "第三章 c"));
        ChapterEditSession.Open(txt).Delete([Line(1)]);   // 「第二章 b」同名 2 個中的第 1 個
        Rewrite(txt, Book("第一章 a", "第二章 b", "第三章 c"));

        ChapterEditSession.Open(txt).Rename(Line(1), "第二章 新名");   // 現在同名 1 個中的第 1 個

        var settings = ChapterSettings.Read(txt);
        Assert.False(settings.Unreadable);
        Assert.Equal(new ChapterEdit(ChapterEditAction.Rename, "第二章 b", 1, 1, Line(1), "第二章 新名"), Assert.Single(settings.Edits));
    }

    [Fact]
    public void Edits_never_match_a_book_without_headings_and_its_segments_cannot_be_edited()
    {
        var txt = WriteTxt(Book("第一章 a", "第二章 b"));
        ChapterEditSession.Open(txt).Rename(Line(0), "第一章 新名");
        Rewrite(txt, "沒有標題的一段文字。\n");

        var book = TxtBook.Load(txt);
        Assert.True(book.SplitByLength);
        Assert.Equal(0, book.Edits.Applied);
        Assert.Equal(ChapterSettings.Read(txt).Edits, book.Edits.Unmatched);
        Assert.Equal("沒有找到章節標題，改為每 10,000 字分一段", book.SplitSummary(shortThreshold: 0));
        Assert.Throws<ArgumentException>(() => ChapterEditSession.Open(txt).Delete([1]));
    }

    private const string ValidEdit = """{ "action": "delete", "original": "第二章 b", "occurrence": 1, "count": 1, "line": 5 }""";

    [Fact]
    public void A_hand_written_settings_file_in_the_documented_format_is_applied()
    {
        var txt = WriteTxt(Book("第一章 a", "第二章 b"));
        File.WriteAllText(ChapterSettings.PathOf(txt), $$"""{ "version": 1, "edits": [ {{ValidEdit}} ] }""");

        Assert.Equal(["第一章 a"], Titles(TxtBook.Load(txt)));
    }

    /// <summary>§6.3 欄位驗證：每一條各一個不合法的例子，整個檔案依讀取失敗處理。</summary>
    [Theory]
    [InlineData("不是 JSON")]
    [InlineData("""{ "edits": [] }""")]                                       // 沒有版本欄位
    [InlineData("""{ "version": 2, "edits": [] }""")]                         // 版本不認得
    [InlineData("""{ "version": 1, "edits": [ { "action": "move", "original": "第二章 b", "occurrence": 1, "count": 1, "line": 5 } ] }""")]
    [InlineData("""{ "version": 1, "edits": [ { "action": "delete", "original": " ", "occurrence": 1, "count": 1, "line": 5 } ] }""")]
    [InlineData("""{ "version": 1, "edits": [ { "action": "delete", "occurrence": 1, "count": 1, "line": 5 } ] }""")]
    [InlineData("""{ "version": 1, "edits": [ { "action": "delete", "original": "第二章 b", "occurrence": 1, "count": 0, "line": 5 } ] }""")]
    [InlineData("""{ "version": 1, "edits": [ { "action": "delete", "original": "第二章 b", "occurrence": 0, "count": 1, "line": 5 } ] }""")]
    [InlineData("""{ "version": 1, "edits": [ { "action": "delete", "original": "第二章 b", "occurrence": 2, "count": 1, "line": 5 } ] }""")]
    [InlineData("""{ "version": 1, "edits": [ { "action": "delete", "original": "第二章 b", "occurrence": 1, "count": 1, "line": 0 } ] }""")]
    [InlineData("""{ "version": 1, "edits": [ { "action": "rename", "original": "第二章 b", "occurrence": 1, "count": 1, "line": 5, "newTitle": "" } ] }""")]
    [InlineData("""{ "version": 1, "edits": [ { "action": "rename", "original": "第二章 b", "occurrence": 1, "count": 1, "line": 5 } ] }""")]
    [InlineData("""{ "version": 1, "edits": [ { "action": "delete", "original": "第二章 b", "occurrence": 1, "count": 1, "line": 5 }, { "action": "rename", "original": "第二章 b", "occurrence": 1, "count": 1, "line": 5, "newTitle": "x" } ] }""")]
    [InlineData("""{ "version": 1, "edits": [ null ] }""")]
    // 層級調整：單位重複、層級 < 1、沒有第 1 層、中間有空缺、缺單位或層級
    [InlineData("""{ "version": 1, "levels": [ { "unit": "章", "level": 1 }, { "unit": "章", "level": 2 } ] }""")]
    [InlineData("""{ "version": 1, "levels": [ { "unit": "卷", "level": 0 }, { "unit": "章", "level": 1 } ] }""")]
    [InlineData("""{ "version": 1, "levels": [ { "unit": "卷", "level": 2 }, { "unit": "章", "level": 2 } ] }""")]
    [InlineData("""{ "version": 1, "levels": [ { "unit": "卷", "level": 1 }, { "unit": "章", "level": 3 } ] }""")]
    [InlineData("""{ "version": 1, "levels": [ { "level": 1 }, { "unit": "章", "level": 2 } ] }""")]
    [InlineData("""{ "version": 1, "levels": [ { "unit": "卷" }, { "unit": "章", "level": 1 } ] }""")]
    [InlineData("""{ "version": 1, "levels": [ null ] }""")]
    [InlineData("""{ "version": 1, "levels": [] }""")]
    public void An_invalid_settings_file_is_skipped_without_failing_the_book(string json)
    {
        var txt = WriteTxt(Book("第一章 a", "第二章 b"));
        File.WriteAllText(ChapterSettings.PathOf(txt), json);

        var book = TxtBook.Load(txt);

        Assert.Equal(["第一章 a", "第二章 b"], Titles(book));
        Assert.True(book.Edits.Unreadable);
        Assert.True(ChapterSettings.Read(txt).Unreadable);
        Assert.Empty(ChapterSettings.Read(txt).Edits);
    }

    [Fact]
    public void A_settings_file_over_1_mb_is_skipped()
    {
        var txt = WriteTxt(Book("第一章 a", "第二章 b"));
        File.WriteAllText(ChapterSettings.PathOf(txt), $$"""{ "version": 1, "edits": [ {{ValidEdit}} ], "pad": "{{new string('x', 1024 * 1024)}}" }""");

        Assert.Equal(["第一章 a", "第二章 b"], Titles(TxtBook.Load(txt)));
        Assert.True(TxtBook.Load(txt).Edits.Unreadable);
    }

    [Fact]
    public void The_first_edit_after_an_unreadable_settings_file_backs_it_up_as_bak()
    {
        var txt = WriteTxt(Book("第一章 a", "第二章 b"));
        var path = ChapterSettings.PathOf(txt);
        File.WriteAllText(path, "損壞的內容");

        var notice = ChapterEditSession.Open(txt).Delete([Line(1)]).Notice;

        Assert.Equal("原章節設定檔無法讀取，已另存為 書.chapters.json.bak", notice);
        Assert.Equal("損壞的內容", File.ReadAllText(path + ".bak"));
        Assert.False(ChapterSettings.Read(txt).Unreadable);
        Assert.Equal(["第一章 a"], Titles(TxtBook.Load(txt)));
        Assert.Null(ChapterEditSession.Open(txt).Delete([Line(0)]).Notice);   // 之後的編修不再備份
    }

    [Fact]
    public void A_failed_write_keeps_the_old_file_intact_reports_the_reason_and_the_edit_does_not_take_effect()
    {
        var txt = WriteTxt(Book("第一章 a", "第二章 b"));
        ChapterEditSession.Open(txt).Rename(Line(0), "第一章 新名");
        var path = ChapterSettings.PathOf(txt);
        var before = File.ReadAllText(path);

        // 別的程式開著正式檔（可讀寫、不可刪除或取代）：直接覆寫正式檔會成功而改掉內容，
        // 先寫暫存檔再取代則在取代時失敗、正式檔不變
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var error = Assert.Throws<IOException>(() => ChapterEditSession.Open(txt).Delete([Line(1)]));
            Assert.StartsWith("無法儲存章節設定檔：", error.Message);
        }

        Assert.Equal(before, File.ReadAllText(path));
        Assert.Equal(   // 沒有留下暫存檔
            new[] { Path.GetFileName(txt), Path.GetFileName(path) }.Order(),
            Directory.GetFiles(Path.GetDirectoryName(txt)!).Select(Path.GetFileName).Order());
        Assert.Equal(["第一章 新名", "第二章 b"], Titles(TxtBook.Load(txt)));
    }

    [Fact]
    public void The_preview_shows_the_same_edited_book_as_the_conversion_and_lists_unmatched_edits()
    {
        var txt = WriteTxt(Book("第一章 a", "第二章 b", "第三章 c"));
        ChapterEditSession.Open(txt).Rename(Line(0), "第一章 新名");
        ChapterEditSession.Open(txt).Delete([Line(2)]);
        File.WriteAllText(txt, Book("第一章 a", "第二章 b", "第三章 c 改過"), new UTF8Encoding(false));

        var preview = TxtPreviewBrowser.Load(txt, shortThreshold: 0);

        Assert.Equal(Titles(TxtBook.Load(txt)), PreviewRows.Of(preview).Select(r => r.Title));
        Assert.Equal(["第一章 新名", "第二章 b", "第三章 c 改過"], PreviewRows.Of(preview).Select(r => r.Title));
        var unmatched = preview.List(PreviewFilter.Edited, "", 0).Items.OfType<EditedRow>().Where(r => r.Unmatched);
        Assert.Equal("第三章 c", Assert.Single(unmatched).Edit.Original);
    }

    [Fact]
    public void Duplicate_numbers_are_judged_on_the_edited_book_by_the_original_titles()
    {
        var txt = WriteTxt(Book(
            "第一章 a", "第二章 b", "第三章 c（上）", "第三章 c（下）", "第四章 d", "第三章 又（下）", "第四章 e", "第五章 f"));
        int[] Duplicated() => [.. ChapterIssues.Of(TxtBook.Load(txt), shortThreshold: 0).Duplicates.Keys.Order()];
        Assert.Equal([Line(3), Line(4), Line(5), Line(6)], Duplicated());   // 兩個「第三章（下）」、兩個「第四章」

        ChapterEditSession.Open(txt).Rename(Line(3), "第三章 改名後沒有括號");   // 改標題不影響比對，仍看原文的（下）
        Assert.Equal([Line(3), Line(4), Line(5), Line(6)], Duplicated());

        ChapterEditSession.Open(txt).Delete([Line(5)]);   // 刪除後不參與比對
        Assert.Equal([Line(4), Line(6)], Duplicated());
    }

    [Theory]
    [InlineData("")]
    [InlineData("　 ")]
    public void A_blank_title_is_rejected_and_nothing_is_saved(string blank)
    {
        var txt = WriteTxt(Book("第一章 起"));

        Assert.Throws<ArgumentException>(() => ChapterEditSession.Open(txt).Rename(Line(0), blank));
        Assert.False(File.Exists(ChapterSettings.PathOf(txt)));
    }
}
