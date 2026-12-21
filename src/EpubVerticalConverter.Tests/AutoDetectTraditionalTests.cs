using System.IO.Compression;
using System.Text;
using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Tests.TestData;
using Xunit;
using static EpubVerticalConverter.Tests.TestData.ChineseSamples;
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

    private const string TraditionalBody =
        "<p>" + TraditionalSentence + "</p><p>" + TraditionalSentence + "</p><p>" + TraditionalSentence + "</p>";
    private const string TraditionalTxt =
        "第一章 開始\n" + TraditionalSentence + "\n" + TraditionalSentence + "\n" + TraditionalSentence + "\n";

    private const string SimplifiedBody =
        "<p>" + SimplifiedSentence + "</p><p>" + SimplifiedSentence + "</p><p>" + SimplifiedSentence + "</p>";
    private const string SimplifiedTxt =
        "第一章 开始\n" + SimplifiedSentence + "\n" + SimplifiedSentence + "\n" + SimplifiedSentence + "\n";

    private static readonly ConversionOptions EpubOnly = new() { OutputEpub = true, OutputMobi = false };

    private (string html, List<string> log) ConvertEpub(string bodyHtml, ConversionOptions opts) =>
        ConvertEpubFile(Create(_temp.New(), bodyHtml), opts);

    private (string html, List<string> log) ConvertEpubFile(string epub, ConversionOptions opts)
    {
        var outEpub = Path.Combine(_temp.New(), "out.epub");
        var log = new List<string>();
        new ConversionPipeline(TestEnv.Tools()).Run(epub, outEpub, opts, new SyncProgress(log.Add));
        using var zip = ZipFile.OpenRead(outEpub);
        return (ReadEntry(zip, "ch1.xhtml"), log);
    }

    /// <summary>把 TXT 以 <paramref name="encoding"/>（預設無 BOM 的 UTF-8）寫成檔案再轉換，回傳所有內文檔串接的結果與記錄。</summary>
    private (string chapters, List<string> log) ConvertTxt(string fileName, string text, Encoding? encoding = null)
    {
        var dir = _temp.New();
        var txt = Path.Combine(dir, fileName);
        File.WriteAllBytes(txt, (encoding ?? new UTF8Encoding(false)).GetBytes(text));
        var outEpub = Path.Combine(dir, "out.epub");
        var log = new List<string>();
        new ConversionPipeline(TestEnv.Tools()).Run(txt, outEpub, EpubOnly, new SyncProgress(log.Add));
        return (AllChapters(outEpub), log);
    }

    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    [Fact]
    public void Traditional_epub_keeps_its_characters_and_the_log_says_why()
    {
        var (html, log) = ConvertEpub(TraditionalBody, EpubOnly);

        Assert.Contains(TraditionalClause, html);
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
    public void Traditional_text_in_head_script_and_style_is_not_sampled()
    {
        // 內文是簡體；head 的 title、body 裡的 script 與 style 各放大量繁體，任一處被取樣都會判為繁體
        var traditional = Repeat(TraditionalSentence, 100);
        var epub = Create(_temp.New());
        using (var zip = ZipFile.Open(epub, ZipArchiveMode.Update))
        {
            zip.GetEntry("OEBPS/text/ch1.xhtml")!.Delete();
            AddEntry(zip, "OEBPS/text/ch1.xhtml",
                $"""
                <?xml version="1.0" encoding="utf-8"?>
                <!DOCTYPE html>
                <html xmlns="http://www.w3.org/1999/xhtml"><head><title>{traditional}</title></head>
                <body><style>/* {traditional} */</style><script>// {traditional}</script>{SimplifiedBody}</body></html>
                """);
        }

        var (html, log) = ConvertEpubFile(epub, EpubOnly);

        Assert.Contains(SimplifiedConverted, html);
        Assert.DoesNotContain(DetectedLine, log);
    }

    [Fact]
    public void Simplified_book_with_a_long_traditional_preface_is_converted()
    {
        // 序言約 21,500 個漢字，比從頭連續取的 21,000 個還多；其後五章簡體，全書超過 20,000 個漢字
        var preface = "第一章 序言\n" + Repeat(TraditionalSentence + "\n", 500);
        var chapters = string.Concat(new[] { "二", "三", "四", "五", "六" }.Select(n =>
            $"第{n}章 开始\n" + Repeat(SimplifiedSentence + "\n", 100)));

        var (allChapters, log) = ConvertTxt("简体.txt", preface + chapters);

        Assert.Contains(SimplifiedConverted, allChapters);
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
        var encoding = big5 ? CodePagesEncodingProvider.Instance.GetEncoding(950)! : new UTF8Encoding(false);

        var (chapters, log) = ConvertTxt("繁體.txt", TraditionalTxt, encoding);

        Assert.Contains(TraditionalClause, chapters);
        Assert.Contains(DetectedLine, log);
    }

    [Fact]
    public void Simplified_txt_is_converted_by_the_selected_rule()
    {
        var (chapters, log) = ConvertTxt("简体.txt", SimplifiedTxt);

        Assert.Contains(SimplifiedConverted, chapters);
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
        Assert.Contains(TraditionalClause, AllChapters(results[1].Outputs[0]));
    }

    private static string AllChapters(string epub)
    {
        using var zip = ZipFile.OpenRead(epub);
        return string.Concat(zip.Entries.Where(e => e.FullName.EndsWith(".xhtml")).Select(e => ReadEntry(zip, e.FullName)));
    }
}
