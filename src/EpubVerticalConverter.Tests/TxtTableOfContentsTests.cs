using System.Text;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>
/// 目錄（目錄由 TXT 書統一產生規格）：簡介頁與章節依閱讀順序排成的樹，電子書的目錄與章節預覽的清單都照它排。
/// 掛法見章節編修規格 §7：每一項掛在它之前最近一個層級較高的上層章節之下，前面沒有時放在最外層。
/// </summary>
public class TxtTableOfContentsTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private TxtBook Load(string text)
    {
        var path = Path.Combine(_temp.New(), "書.txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return TxtBook.Load(path);
    }

    [Fact]
    public void The_introduction_comes_first_at_the_outermost_level_and_volumes_hold_their_chapters()
    {
        var book = Load("這本書的開頭。\n\n第一卷 起源\n\n第一章 開始\n內文\n\n第二章 承接\n內文\n\n第二卷 發展\n\n第三章 繼續\n內文\n");

        Assert.Equal(["簡介", "第一卷 起源*", "  第一章 開始", "  第二章 承接", "第二卷 發展*", "  第三章 繼續"], TocTree.Of(book.TableOfContents));
        Assert.Equal(["這本書的開頭。"], book.TableOfContents[0].Paragraphs);
        Assert.Null(book.TableOfContents[0].Chapter);
    }

    /// <summary>每個標題後接一行內文，標題前空一行（同 <see cref="ChapterEditTests"/>）。</summary>
    private static string Book(params string[] headings) =>
        string.Concat(headings.Select(h => $"\n{h}\n「{h}」的內文。\n"));

    [Fact]
    public void Chapters_before_the_first_volume_stay_at_the_outermost_level()
    {
        var book = Load(Book("楔子", "第一卷 甲", "第一章 起", "第二章 承", "第二卷 乙", "第三章 轉", "第四章 合"));

        Assert.Equal(["楔子", "第一卷 甲*", "  第一章 起", "  第二章 承", "第二卷 乙*", "  第三章 轉", "  第四章 合"], TocTree.Of(book.TableOfContents));
    }

    [Fact]
    public void Three_levels_nest_one_inside_another()
    {
        var book = Load(Book("第一部 甲", "第一卷 子", "第一章 a", "第二章 b", "第二卷 丑", "第三章 c", "第四章 d",
            "第二部 乙", "第三卷 寅", "第五章 e", "第六章 f", "第四卷 卯", "第七章 g", "第八章 h"));

        Assert.Equal(["第一部 甲*", "  第一卷 子*", "    第一章 a", "    第二章 b", "  第二卷 丑*", "    第三章 c", "    第四章 d",
            "第二部 乙*", "  第三卷 寅*", "    第五章 e", "    第六章 f", "  第四卷 卯*", "    第七章 g", "    第八章 h"], TocTree.Of(book.TableOfContents));
    }

    [Fact]
    public void A_book_without_chapter_headings_lists_its_segments_flat()
    {
        var line = string.Concat(Enumerable.Repeat("沒有章節標題的文字。", 600)) + "\n";
        var book = Load(line + line + line);

        Assert.All(book.TableOfContents, entry => Assert.Empty(entry.Children));
        Assert.Equal(book.Chapters.Select(c => c.Title), book.TableOfContents.Select(e => e.Title));
    }

    [Fact]
    public void After_deleting_an_upper_chapter_its_chapters_hang_under_the_previous_upper_chapter()
    {
        var path = Path.Combine(_temp.New(), "書.txt");
        File.WriteAllText(path, Book("第一卷 甲", "第一章 起", "第二章 承", "第二卷 乙", "第三章 轉", "第四章 合"), new UTF8Encoding(false));
        var secondVolumeLine = 3 * 3 + 2;   // Book() 中第 3 個標題（從 0 起）的行號

        var book = ChapterEditSession.Open(path).Delete([secondVolumeLine]).Session.Book;

        Assert.Equal(["第一卷 甲*", "  第一章 起", "  第二章 承", "  第三章 轉", "  第四章 合"], TocTree.Of(book.TableOfContents));
    }

    [Fact]
    public void A_book_with_its_chapters_replaced_has_the_table_of_contents_of_the_new_chapters()
    {
        var book = Load(Book("第一卷 甲", "第一章 起", "第二章 承", "第二卷 乙", "第三章 轉"));

        var edited = book with { Chapters = [.. book.Chapters.Where(c => c.Title != "第二章 承")] };

        Assert.Equal(["第一卷 甲*", "  第一章 起", "第二卷 乙*", "  第三章 轉"], TocTree.Of(edited.TableOfContents));
    }
}
