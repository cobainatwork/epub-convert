namespace EpubVerticalConverter.Core.Txt;

/// <summary>章節編號的數值：阿拉伯數字（含全形）、中文一般讀法（一百零三）與逐位寫法（一零三）。</summary>
internal static class ChineseNumber
{
    private const string Digits = "零一二三四五六七八九";

    /// <param name="text">只含數字字元（呼叫端已用正規表示式限定字元與長度）。</param>
    /// <returns>超出 int 範圍時為 null。</returns>
    public static int? Parse(string text)
    {
        if (text.All(char.IsDigit))
            return text.Aggregate(0, (value, ch) => value * 10 + (int)char.GetNumericValue(ch));

        // 廿、卅只出現在一般讀法，換成「二十」「三十」後一起處理
        text = text.Replace("廿", "二十").Replace("卅", "三十");
        if (text.IndexOfAny(['十', '百', '千', '萬', '万']) < 0)
            return text.Aggregate(0, (value, ch) => value * 10 + DigitOf(ch));

        long total = 0, section = 0, digit = 0;
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '十': section += (digit == 0 ? 1 : digit) * 10; digit = 0; break;
                case '百': section += (digit == 0 ? 1 : digit) * 100; digit = 0; break;
                case '千': section += (digit == 0 ? 1 : digit) * 1000; digit = 0; break;
                case '萬' or '万': total += (section + digit) * 10_000; section = 0; digit = 0; break;
                default: digit = DigitOf(ch); break;
            }
        }
        var number = total + section + digit;
        return number <= int.MaxValue ? (int)number : null;
    }

    private static int DigitOf(char ch) => ch switch
    {
        '〇' => 0,
        '兩' or '两' => 2,
        _ => Digits.IndexOf(ch),
    };
}
