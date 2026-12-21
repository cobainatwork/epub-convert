namespace EpubVerticalConverter.Tests.TestData;

/// <summary>自動判斷原文簡繁的測試共用句子（規格 2026-12-21-auto-detect-traditional-design）。</summary>
public static class ChineseSamples
{
    /// <summary>每句繁體專用字 22 次、簡體專用字（后、里、干）3 次；三句合計 75 次，繁體佔八成以上。</summary>
    public const string TraditionalSentence = "機械系的學生說，皇后與鄰里之間的事，我們不應該干涉。這個問題還需要經過討論，才能決定該怎麼處理。";

    /// <summary><see cref="TraditionalSentence"/> 的前半句：轉換後仍原樣出現，表示沒有被簡轉繁改動。</summary>
    public const string TraditionalClause = "機械系的學生說，皇后與鄰里之間的事，我們不應該干涉。";

    /// <summary>簡體專用字每句約 22 次，三句超過 50 次。</summary>
    public const string SimplifiedSentence = "机械学院的学生说，这件事我们不应该干涉。这个问题还需要经过讨论，才能决定该怎么处理。";

    /// <summary><see cref="SimplifiedSentence"/> 經預設規則轉換後的樣子。</summary>
    public const string SimplifiedConverted = "機械學院的學生說，這件事我們不應該干涉。這個問題還需要經過討論，才能決定該怎麼處理。";

    public static string Repeat(string sentence, int times) => string.Concat(Enumerable.Repeat(sentence, times));
}
