using AngleSharp.Dom;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>直引號配對：在一個處理範圍（見 <see cref="TextScopes"/>）內依文件順序，把 " 轉成「」、' 轉成『』。</summary>
internal static class StraightQuotePairer
{
    // 範圍內的文字串成一條處理，轉換是一字換一字，再依原長度切回各文字節點
    public static void Pair(List<IText> scope)
    {
        var chars = TextScopes.Join(scope).ToCharArray();
        if (!chars.Any(Cjk.IsCjk)) return;

        PairQuote(chars, '"', '「', '」');
        PairQuote(chars, '\'', '『', '』');
        TextScopes.WriteBack(scope, chars);
    }

    private static void PairQuote(char[] chars, char quote, char open, char close)
    {
        var positions = Enumerable.Range(0, chars.Length)
            .Where(i => chars[i] == quote && !IsApostrophe(chars, i))
            .ToList();
        // 單數個代表原文少打一個，無從判斷哪個落單，整個範圍保留原樣
        if (positions.Count % 2 != 0) return;
        for (int k = 0; k < positions.Count; k++)
            chars[positions[k]] = k % 2 == 0 ? open : close;
    }

    // 英文字母之間的 ' 是撇號（don't）；後面直接接數字的是年代縮寫（'80s），也是撇號
    private static bool IsApostrophe(char[] chars, int i)
    {
        if (chars[i] != '\'' || i + 1 >= chars.Length) return false;
        char next = chars[i + 1];
        return char.IsAsciiDigit(next)
            || (i > 0 && PunctuationNormalizer.IsLatin(chars[i - 1]) && PunctuationNormalizer.IsLatin(next));
    }
}
