using System.Text;
using EpubVerticalConverter.Core.Txt;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>TXT 的書名、作者與簡介頁內容（規格 §4.6、§7.1）。</summary>
public class TxtBookInfoTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private TxtBook Load(string name, string text = "第一章 起\n內文")
    {
        var path = Path.Combine(_temp.New(), name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return TxtBook.Load(path);
    }

    [Theory]
    [InlineData("《超神机械师》（校对版全本）作者：齐佩甲.txt", "超神机械师", "齐佩甲")]
    [InlineData("《書》作者：某人(精校).txt", "書", "某人")]   // Windows 檔名不能有半形冒號，半形冒號由作者行的測試涵蓋
    [InlineData("作者：甲【完結】乙.txt", "作者：甲【完結】乙", "甲")]
    [InlineData("作者：丙[全本].txt", "作者：丙[全本]", "丙")]
    [InlineData("沒有書名號.txt", "沒有書名號", "")]
    public void Title_and_author_come_from_the_file_name(string name, string title, string author)
    {
        var book = Load(name);

        Assert.Equal(title, book.Title);
        Assert.Equal(author, book.Author);
    }

    [Fact]
    public void Title_and_author_lines_before_the_first_chapter_are_book_info_and_the_rest_is_the_introduction()
    {
        var book = Load("《超神机械师》作者：齐佩甲.txt",
            "《超神机械师》\n书名：超神机械师\n作者：齐佩甲\n本书由某网站整理\n内容简介：\n他重生了。\n本书作者：不是作者行\n第一章 起\n内文");

        Assert.Equal(["本书由某网站整理", "内容简介：", "他重生了。", "本书作者：不是作者行"], book.Introduction);
        Assert.Equal("第一章 起", Assert.Single(book.Chapters).Title);
    }

    [Fact]
    public void A_title_line_that_names_another_book_stays_in_the_introduction()
    {
        var book = Load("書.txt", "《另一本書》\n第一章 起");

        Assert.Equal(["《另一本書》"], book.Introduction);
    }

    [Theory]
    [InlineData("作者：齐佩甲（校对版）", "齐佩甲")]
    [InlineData("作者: 某人 [完]", "某人")]
    public void Without_an_author_in_the_file_name_the_author_line_is_used(string authorLine, string author)
    {
        var book = Load("書.txt", $"簡介文字\n{authorLine}\n第一章 起");

        Assert.Equal(author, book.Author);
        Assert.Equal(["簡介文字"], book.Introduction);
    }

    [Fact]
    public void The_file_name_author_wins_over_the_author_line()
    {
        Assert.Equal("甲", Load("作者：甲.txt", "作者：乙\n第一章 起").Author);
    }

    [Fact]
    public void A_book_with_only_title_and_author_lines_before_the_first_chapter_has_no_introduction()
    {
        Assert.Empty(Load("《書》.txt", "書名:書\n作者：甲\n第一章 起").Introduction);
    }
}
