using System.Text;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>
/// 章節編修 module（章節編修集中處理規格）：開啟時讀一次 TXT，之後的章節編修都在記憶體裡的同一份 TXT 上做；
/// TXT 在開啟後被改過就擋下。一般編修規則見 <see cref="ChapterEditTests"/> 與 <see cref="ChapterLevelAdjustmentTests"/>。
/// </summary>
public class ChapterEditSessionTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private string WriteTxt(string text)
    {
        var path = Path.Combine(_temp.New(), "書.txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    /// <summary>每個標題後接一行內文，標題前空一行（同 <see cref="ChapterEditTests"/>）。</summary>
    private static string Book(params string[] headings) =>
        string.Concat(headings.Select(h => $"\n{h}\n「{h}」的內文。\n"));

    private static int Line(int n) => n * 3 + 2;

    private static string[] Titles(TxtBook book) => book.Chapters.Select(c => c.Title).ToArray();

    /// <summary>比對用：TXT 書看得到的內容（簡介頁、每個章節的標題、層級、段落，與編修套用結果的筆數）。</summary>
    private static string Contents(TxtBook book) => string.Join("\n",
        [.. book.Introduction, .. book.Chapters.Select(c => $"{c.Level}|{c.IsUpper}|{c.Title}|{string.Join("/", c.Paragraphs)}"),
         $"applied={book.Edits.Applied} unmatched={book.Edits.Unmatched.Count} levels={book.Edits.LevelsApplied}"]);

    private static void ChangeTxtAfterOpening(string txt, string newText) => File.WriteAllText(txt, newText, new UTF8Encoding(false));

    public static TheoryData<string, Action<ChapterEditSession>> EditsBlockedAfterTheTxtChanged => new()
    {
        { "改標題", s => s.Rename(Line(1), "第二章 新名") },
        { "刪除", s => s.Delete([Line(1)]) },
        { "設定層級", s => s.SetLevels(new Dictionary<string, int> { ["卷"] = 2, ["章"] = 1 }) },
        { "還原為自動判斷", s => s.RestoreLevels() },
        { "全部還原", s => s.RestoreAll() },
        { "層級試算", s => s.UnmatchedAfterLevels(null) },
    };

    [Theory]
    [MemberData(nameof(EditsBlockedAfterTheTxtChanged))]
    public void Any_edit_after_the_txt_changed_is_refused_and_writes_nothing(string _, Action<ChapterEditSession> edit)
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 起", "第二章 承", "第二卷 乙", "第三章 轉"));
        var session = ChapterEditSession.Open(txt);
        ChangeTxtAfterOpening(txt, Book("第一卷 甲", "第一章 起", "第二章 承", "第二卷 乙", "第三章 轉", "第四章 合"));

        Assert.Throws<PreviewOutdatedException>(() => edit(session));

        Assert.False(File.Exists(ChapterSettings.PathOf(txt)));
    }

    [Fact]
    public void After_the_txt_changed_an_existing_settings_file_is_left_untouched()
    {
        var txt = WriteTxt(Book("第一章 起", "第二章 承", "第三章 轉"));
        var session = ChapterEditSession.Open(txt).Rename(Line(0), "第一章 新名").Session;
        var before = File.ReadAllText(ChapterSettings.PathOf(txt));
        ChangeTxtAfterOpening(txt, Book("第一章 起", "第二章 承", "第三章 轉", "第四章 合"));

        Assert.Throws<PreviewOutdatedException>(() => session.Delete([Line(1)]));

        Assert.Equal(before, File.ReadAllText(ChapterSettings.PathOf(txt)));
    }

    [Theory]
    [InlineData("改標題")]
    [InlineData("刪除")]
    public void Renaming_or_deleting_after_someone_else_changed_the_level_adjustment_is_refused_with_its_own_notice(string action)
    {
        // 第二卷前面沒有空行，自動判斷與層級調整後的切分不同，預覽上的行號就可能對不上
        var txt = WriteTxt(Book("第一卷 甲", "第一章 起", "第二章 承", "第二卷 乙", "第三章 轉"));
        var session = ChapterEditSession.Open(txt);
        ChapterEditSession.Open(txt).SetLevels(new Dictionary<string, int> { ["卷"] = 2, ["章"] = 1 });   // 例如另一個程式
        var before = File.ReadAllText(ChapterSettings.PathOf(txt));

        var refused = Assert.Throws<PreviewOutdatedException>(() =>
        {
            if (action == "改標題") session.Rename(Line(1), "第一章 新名");
            else session.Delete([Line(1)]);
        });

        Assert.Contains("層級調整", refused.Message);
        Assert.Equal(before, File.ReadAllText(ChapterSettings.PathOf(txt)));
    }

    [Fact]
    public void The_notice_for_a_changed_txt_is_the_one_the_preview_shows()
    {
        var txt = WriteTxt(Book("第一章 起", "第二章 承"));
        var session = ChapterEditSession.Open(txt);
        ChangeTxtAfterOpening(txt, Book("第一章 起"));

        var refused = Assert.Throws<PreviewOutdatedException>(() => session.Rename(Line(0), "第一章 新名"));

        Assert.Equal("TXT 在預覽開啟後有變動，這次編修沒有生效；請關閉預覽後重新開啟。", refused.Message);
    }

    [Fact]
    public void An_edit_is_refused_even_when_its_line_is_now_some_other_chapters_heading()
    {
        var txt = WriteTxt(Book("第一章 起", "第二章 承", "第三章 轉"));
        var session = ChapterEditSession.Open(txt);
        // 前面插入一章：原本第二章那一行，現在是第一章的標題
        ChangeTxtAfterOpening(txt, Book("楔子", "第一章 起", "第二章 承", "第三章 轉"));

        Assert.Throws<PreviewOutdatedException>(() => session.Rename(Line(1), "第二章 新名"));

        Assert.Equal(["楔子", "第一章 起", "第二章 承", "第三章 轉"], Titles(TxtBook.Load(txt)));
    }

    [Fact]
    public void After_a_series_of_edits_the_book_in_hand_is_the_same_as_the_one_conversion_reads()
    {
        var txt = WriteTxt(Book("第一卷 甲", "第一章 起", "第二章 承", "第二卷 乙", "第三章 轉", "第四章 合"));

        var session = ChapterEditSession.Open(txt)
            .Rename(Line(1), "第一章 新名").Session
            .Delete([Line(4)]).Session
            .SetLevels(new Dictionary<string, int> { ["卷"] = 2, ["章"] = 1 }).Session
            .Rename(Line(2), "第二章 新名").Session;

        Assert.Equal(Contents(TxtBook.Load(txt)), Contents(session.Book));
        Assert.Contains("第二章 新名", Titles(session.Book));
    }

    [Fact]
    public void When_saving_fails_the_session_in_hand_is_unchanged_and_works_once_saving_is_possible_again()
    {
        var txt = WriteTxt(Book("第一章 起", "第二章 承"));
        var session = ChapterEditSession.Open(txt).Rename(Line(0), "第一章 新名").Session;
        var settings = ChapterSettings.PathOf(txt);
        File.SetAttributes(settings, FileAttributes.ReadOnly);   // 章節設定檔被設為唯讀，寫不進去

        Assert.Throws<IOException>(() => session.Rename(Line(1), "第二章 新名"));
        Assert.Equal(["第一章 新名", "第二章 承"], Titles(session.Book));

        File.SetAttributes(settings, FileAttributes.Normal);
        var renamed = session.Rename(Line(1), "第二章 新名").Session;
        Assert.Equal(["第一章 新名", "第二章 新名"], Titles(renamed.Book));
        Assert.Equal(Contents(TxtBook.Load(txt)), Contents(renamed.Book));
    }

    [Fact]
    public void An_edit_written_by_someone_else_after_opening_is_kept()
    {
        var txt = WriteTxt(Book("第一章 起", "第二章 承", "第三章 轉"));
        var session = ChapterEditSession.Open(txt);
        ChapterEditSession.Open(txt).Rename(Line(0), "第一章 別人改的");   // 例如另一個程式

        var edited = session.Rename(Line(2), "第三章 我改的").Session;

        Assert.Equal(2, ChapterSettings.Read(txt).Edits.Count);
        Assert.Equal(["第一章 別人改的", "第二章 承", "第三章 我改的"], Titles(edited.Book));
    }
}
