using System.IO.Compression;
using System.Text;
using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Tests.TestData;
using Xunit;
using static EpubVerticalConverter.Tests.TestData.MinimalEpub;

/// <summary>
/// 自動判斷原文簡繁（規格 2026-12-21-auto-detect-traditional-design）：判斷為繁體的書不做簡轉繁。
/// 每段測試文字的簡繁專用字合計都在 50 次以上（低於下限的案例除外），否則落入「照使用者選的轉換規則轉換」，測不到判斷。
/// </summary>
public class AutoDetectTraditionalTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private const string DetectedLine = "  原文判斷為繁體，不做簡轉繁（標點與直排照常）。";

    // 每句繁體專用字 22 次、簡體專用字（后、里、干）3 次；三句合計 75 次，繁體佔八成以上
    private const string TraditionalSentence = "機械系的學生說，皇后與鄰里之間的事，我們不應該干涉。這個問題還需要經過討論，才能決定該怎麼處理。";
    private const string TraditionalBody =
        "<p>" + TraditionalSentence + "</p><p>" + TraditionalSentence + "</p><p>" + TraditionalSentence + "</p>";
    private const string TraditionalTxt =
        "第一章 開始\n" + TraditionalSentence + "\n" + TraditionalSentence + "\n" + TraditionalSentence + "\n";

    // 簡體專用字每句約 22 次，三句超過 50 次
    private const string SimplifiedSentence = "机械学院的学生说，这件事我们不应该干涉。这个问题还需要经过讨论，才能决定该怎么处理。";
    private const string SimplifiedBody =
        "<p>" + SimplifiedSentence + "</p><p>" + SimplifiedSentence + "</p><p>" + SimplifiedSentence + "</p>";
    private const string SimplifiedConverted = "機械學院的學生說，這件事我們不應該干涉。這個問題還需要經過討論，才能決定該怎麼處理。";
    private const string SimplifiedTxt =
        "第一章 开始\n" + SimplifiedSentence + "\n" + SimplifiedSentence + "\n" + SimplifiedSentence + "\n";

    private static readonly ConversionOptions EpubOnly = new() { OutputEpub = true, OutputMobi = false };

    private (string html, List<string> log) ConvertEpub(string bodyHtml, ConversionOptions opts)
    {
        var dir = _temp.New();
        var outEpub = Path.Combine(dir, "out.epub");
        var log = new List<string>();
        new ConversionPipeline(TestEnv.Tools()).Run(Create(dir, bodyHtml), outEpub, opts, new SyncProgress(log.Add));
        using var zip = ZipFile.OpenRead(outEpub);
        return (ReadEntry(zip, "ch1.xhtml"), log);
    }

    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    [Fact]
    public void Traditional_epub_keeps_its_characters_and_the_log_says_why()
    {
        var (html, log) = ConvertEpub(TraditionalBody, EpubOnly);

        Assert.Contains("機械系的學生說，皇后與鄰里之間的事，我們不應該干涉。", html);
        Assert.Contains(DetectedLine, log);
    }

    [Fact]
    public void Traditional_book_does_not_open_the_selected_rule()
    {
        // 使用者選的轉換規則，其設定檔不存在：一旦開啟就會失敗，轉換成功即表示沒有開啟（例如不載入 jieba 詞庫）
        var (html, _) = ConvertEpub(TraditionalBody, EpubOnly with { OpenCcConfig = "不存在的規則.json" });

        Assert.Contains("機械系的學生說", html);
    }

    [Fact]
    public void Simplified_epub_is_converted_by_the_selected_rule_without_the_detection_line()
    {
        var (html, log) = ConvertEpub(SimplifiedBody, EpubOnly);

        Assert.Contains(SimplifiedConverted, html);
        Assert.DoesNotContain(DetectedLine, log);
    }

    [Fact]
    public void Too_few_distinguishing_characters_fall_back_to_the_selected_rule()
    {
        var (html, log) = ConvertEpub("<p>機械系的學生。</p>", EpubOnly);

        Assert.Contains("機械繫的學生。", html);   // 預設規則的詞組轉換照常發生
        Assert.DoesNotContain(DetectedLine, log);
    }

    [Theory]
    [InlineData(SimplifiedBody, "机械学院的学生说")]
    [InlineData(TraditionalBody, "機械系的學生說")]
    public void No_conversion_rule_skips_detection_and_keeps_the_text(string body, string expected)
    {
        var (html, log) = ConvertEpub(body, EpubOnly with { OpenCcConfig = ConversionRule.NoConversion.OpenCcConfig });

        Assert.Contains(expected, html);
        Assert.DoesNotContain(DetectedLine, log);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Traditional_txt_in_big5_or_utf8_keeps_its_characters(bool big5)
    {
        var dir = _temp.New();
        var txt = Path.Combine(dir, "繁體.txt");
        var encoding = big5 ? CodePagesEncodingProvider.Instance.GetEncoding(950)! : new UTF8Encoding(false);
        File.WriteAllBytes(txt, encoding.GetBytes(TraditionalTxt));
        var outEpub = Path.Combine(dir, "out.epub");
        var log = new List<string>();

        new ConversionPipeline(TestEnv.Tools()).Run(txt, outEpub, EpubOnly, new SyncProgress(log.Add));

        Assert.Contains("機械系的學生說，皇后與鄰里之間的事，我們不應該干涉。", AllChapters(outEpub));
        Assert.Contains(DetectedLine, log);
    }

    [Fact]
    public void Simplified_txt_is_converted_by_the_selected_rule()
    {
        var dir = _temp.New();
        var txt = Path.Combine(dir, "简体.txt");
        File.WriteAllText(txt, SimplifiedTxt);
        var outEpub = Path.Combine(dir, "out.epub");
        var log = new List<string>();

        new ConversionPipeline(TestEnv.Tools()).Run(txt, outEpub, EpubOnly, new SyncProgress(log.Add));

        Assert.Contains(SimplifiedConverted, AllChapters(outEpub));
        Assert.DoesNotContain(DetectedLine, log);
    }

    [Fact]
    public void One_batch_with_simplified_and_traditional_books_handles_each_on_its_own()
    {
        var simplified = Create(_temp.New(), SimplifiedBody);
        var traditionalDir = _temp.New();
        var traditional = Path.Combine(traditionalDir, "繁體.txt");
        File.WriteAllText(traditional, TraditionalTxt);

        var results = new BatchConverter(TestEnv.Tools()).Run([simplified, traditional], EpubOnly, new SyncProgress(_ => { }));

        Assert.All(results, r => Assert.True(r.Success, r.Error));
        using (var zip = ZipFile.OpenRead(results[0].Outputs[0]))
            Assert.Contains(SimplifiedConverted, ReadEntry(zip, "ch1.xhtml"));
        Assert.Contains("機械系的學生說，皇后與鄰里之間的事，我們不應該干涉。", AllChapters(results[1].Outputs[0]));
    }

    private static string AllChapters(string epub)
    {
        using var zip = ZipFile.OpenRead(epub);
        return string.Concat(zip.Entries.Where(e => e.FullName.EndsWith(".xhtml")).Select(e => ReadEntry(zip, e.FullName)));
    }
}
