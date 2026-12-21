using EpubVerticalConverter.Core.Convert;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>
/// 自動判斷原文簡繁的取樣（規格 2026-12-21-auto-detect-traditional-design「取樣」一節）：
/// 依內文檔個數分成前、中、後三段，各取 7,000 個漢字；內文檔少於 3 個時從頭連續取 21,000 個。
/// </summary>
public class TraditionalSourceDetectorTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private const string TraditionalSentence = "機械系的學生說，皇后與鄰里之間的事，我們不應該干涉。這個問題還需要經過討論，才能決定該怎麼處理。";
    private const string SimplifiedSentence = "机械学院的学生说，这件事我们不应该干涉。这个问题还需要经过讨论，才能决定该怎么处理。";

    private static string Repeat(string sentence, int times) => string.Concat(Enumerable.Repeat(sentence, times));

    /// <summary>把每段文字寫成一個內文檔，依序回傳路徑（書脊順序）。</summary>
    private List<string> Docs(params string[] bodies)
    {
        var dir = _temp.New();
        return bodies.Select((text, i) =>
        {
            var path = Path.Combine(dir, $"ch{i}.xhtml");
            File.WriteAllText(path,
                $"<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title>t</title></head><body><p>{text}</p></body></html>");
            return path;
        }).ToList();
    }

    private static bool IsTraditional(List<string> docs) =>
        TraditionalSourceDetector.IsTraditional(docs, TestEnv.Tools().OpenCcDataDir);

    [Fact]
    public void Simplified_book_with_a_long_traditional_preface_is_not_judged_traditional()
    {
        // 序言 21,500 個漢字，比從頭連續取的 21,000 個還多；其後五章簡體
        var simplifiedChapter = Repeat(SimplifiedSentence, 100);
        var docs = Docs(Repeat(TraditionalSentence, 500),
            simplifiedChapter, simplifiedChapter, simplifiedChapter, simplifiedChapter, simplifiedChapter);

        Assert.False(IsTraditional(docs));
    }

    [Fact]
    public void Traditional_book_with_more_than_three_documents_is_judged_traditional()
    {
        var chapter = Repeat(TraditionalSentence, 3);

        Assert.True(IsTraditional(Docs(chapter, chapter, chapter, chapter)));
    }

    /// <summary>取樣中每個漢字出現幾次。</summary>
    private static Dictionary<char, int> SampleCounts(List<string> docs) =>
        TraditionalSourceDetector.Sample(docs).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());

    [Fact]
    public void Each_segment_takes_7000_from_its_own_start()
    {
        var counts = SampleCounts(Docs(new string('甲', 8000), new string('乙', 8000), new string('丙', 8000)));

        Assert.Equal(new Dictionary<char, int> { ['甲'] = 7000, ['乙'] = 7000, ['丙'] = 7000 }, counts);
    }

    [Fact]
    public void A_segment_stops_at_the_next_segment_start_even_if_not_full()
    {
        // 六個內文檔，三段起點為第 0、2、4 個；各段沒取滿也不跨進下一段，所以每個字只被取一次
        var counts = SampleCounts(Docs("甲", "乙", "丙", "丁", "戊", "己"));

        Assert.Equal(new Dictionary<char, int> { ['甲'] = 1, ['乙'] = 1, ['丙'] = 1, ['丁'] = 1, ['戊'] = 1, ['己'] = 1 }, counts);
    }

    [Fact]
    public void A_full_segment_does_not_read_the_rest_of_its_documents()
    {
        // 第 1、3、5 個內文檔不存在：一旦讀到就會失敗
        var docs = Docs(new string('甲', 7000), "", new string('丙', 7000), "", new string('戊', 7000), "");
        foreach (var i in new[] { 1, 3, 5 }) File.Delete(docs[i]);

        var counts = SampleCounts(docs);

        Assert.Equal(new Dictionary<char, int> { ['甲'] = 7000, ['丙'] = 7000, ['戊'] = 7000 }, counts);
    }

    [Fact]
    public void Fewer_than_three_documents_are_sampled_from_the_start()
    {
        var counts = SampleCounts(Docs(new string('甲', 15000), new string('乙', 15000)));

        Assert.Equal(new Dictionary<char, int> { ['甲'] = 15000, ['乙'] = 6000 }, counts);
    }
}
