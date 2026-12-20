using System.Text.RegularExpressions;

namespace EpubVerticalConverter.Core.Txt;

/// <summary>
/// 從檔名與第一個章節標題之前的文字取得書名、作者，並挑出簡介頁要印的段落（規格 §4.6、§7.1）。
/// 比對的是轉換前的原文，所以簡體寫法也要認。
/// </summary>
internal static class TxtBookInfo
{
    private static readonly Regex TitleInBrackets = new(@"《([^》]+)》");
    // 作者名遇到括號就截止：「作者：齊佩甲（校對版全本）」取「齊佩甲」
    private const string AuthorAfterLabel = @"作者[：:]\s*([^（(【\[]*)";
    private static readonly Regex AuthorInFileName = new(AuthorAfterLabel);
    // 作者行要從行首開始，簡介裡句中提到「作者：」的行照印
    private static readonly Regex AuthorLine = new("^" + AuthorAfterLabel);
    private static readonly Regex TitleLabel = new(@"^[書书]名[：:]\s*");

    /// <summary>
    /// 書名：檔名中《》內的文字，否則整個檔名。作者：檔名中「作者：」之後，否則開頭文字的作者行，否則空白。
    /// 開頭文字中的書名行與作者行只當書籍資訊，其餘留給簡介頁。
    /// </summary>
    /// <param name="introduction">第一個章節標題之前的段落。沒有任何章節標題時傳空清單：那時整本都是正文。</param>
    public static (string Title, string Author, List<string> Introduction) Of(string txtPath, IReadOnlyList<string> introduction)
    {
        var name = Path.GetFileNameWithoutExtension(txtPath);
        var title = TitleInBrackets.Match(name) is { Success: true } t ? t.Groups[1].Value : name;
        var author = AuthorIn(AuthorInFileName.Match(name));

        var introductionPage = new List<string>();
        foreach (var line in introduction)
        {
            if (AuthorLine.Match(line) is { Success: true } authorLine)
                author = author.Length > 0 ? author : AuthorIn(authorLine);
            else if (!IsTitleLine(line, title))
                introductionPage.Add(line);
        }
        return (title, author, introductionPage);
    }

    /// <summary>去掉《》與「書名：」後與書名相同的行。</summary>
    private static bool IsTitleLine(string line, string title) =>
        TitleLabel.Replace(line.Replace("《", "").Replace("》", ""), "").Trim() == title;

    private static string AuthorIn(Match match) => match.Success ? match.Groups[1].Value.Trim() : "";
}
