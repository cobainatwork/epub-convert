using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>直排標點正規化：引號改直角引號、半形標點上下文式轉全形、英數字直立、連續數字包 tcy。</summary>
public sealed class PunctuationNormalizer
{
    private static readonly Dictionary<char, char> HalfToFull = new()
    {
        ['!'] = '！', ['?'] = '？', [','] = '，', [':'] = '：',
        [';'] = '；', ['('] = '（', [')'] = '）', ['.'] = '。',
    };

    // 只比對半形數字與字母
    private static readonly Regex UprightDigitRun = TextScopes.Standalone("[0-9]+");
    private static readonly Regex UprightLetterRun = TextScopes.Standalone("[A-Za-z]+");

    private readonly bool _fullWidth, _tcy, _quotes, _upright;

    public PunctuationNormalizer(bool fullWidthPunctuation, bool tcyDigits, bool normalizeQuotes, bool uprightAlphanumerics)
    {
        _fullWidth = fullWidthPunctuation;
        _tcy = tcyDigits;
        _quotes = normalizeQuotes;
        _upright = uprightAlphanumerics;
    }

    public void Normalize(INode root)
    {
        // 範圍清單是快照，Wrap 的 ReplaceChild 不影響其他文字節點。
        // 每一步都把整個範圍串起來處理，鄰居才看得到相鄰文字節點（<b>、<i> 等）的字元；
        // 後一步看的是前一步處理過的文字，例如 (1) 的括號先轉全形，1 才有中文鄰居。
        foreach (var scope in TextScopes.Of(root))
        {
            if (_quotes) StraightQuotePairer.Pair(scope);
            if (_quotes || _fullWidth) Rewrite(scope, TransformText);
            if (_upright) Rewrite(scope, s => MakeLettersUpright(MakeDigitsUpright(s)).ToCharArray());
            if (_tcy) DigitWrapper.Wrap(scope);
        }
    }

    private static void Rewrite(List<IText> scope, Func<string, char[]> transform) =>
        TextScopes.WriteBack(scope, transform(TextScopes.Join(scope)));

    // 一字換一字，判斷鄰居時看原文（不看已轉過的前一字）；變短的整串用刪除記號補足長度
    private char[] TransformText(string s)
    {
        var result = s.ToCharArray();
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            char? prev = i > 0 ? s[i - 1] : (char?)null;
            char? next = i + 1 < s.Length ? s[i + 1] : (char?)null;

            if (_quotes && TryQuote(c, prev, next, out char q)) { result[i] = q; continue; }
            if (_fullWidth && TryReplaceRun(s, i, out string? run, out int runEnd))
            {
                for (int k = i; k < runEnd; k++)
                    result[k] = k - i < run!.Length ? run[k - i] : TextScopes.Removed;
                i = runEnd - 1;
                continue;
            }
            if (_fullWidth && TryFullWidth(c, prev, next, out char f)) result[i] = f;
        }
        return result;
    }

    private static bool TryQuote(char c, char? prev, char? next, out char result)
    {
        result = c switch
        {
            '“' => '「',
            '”' => '」',
            '‘' => '『',
            '’' => '』',
            _ => '\0'
        };
        if (result == '\0') return false;
        // 英文字母之間的 ’ 是撇號（don’t），不是引號
        if (c == '’' && IsLatin(prev) && IsLatin(next)) return false;
        return true;
    }

    /// <summary>
    /// 整串處理的標點：3 個以上的 . 換成 ……，一串 ~ 換成等長的 ～。
    /// 旁邊沒有中文鄰居時，~ 串原樣保留；. 串交回逐字規則（不足 3 個時仍可能轉 。）。
    /// </summary>
    private static bool TryReplaceRun(string s, int start, out string? result, out int end)
    {
        result = null;
        char c = s[start];
        end = start;
        if (c != '.' && c != '~') return false;
        while (end < s.Length && s[end] == c) end++;

        bool nextToChinese = HasChineseNeighbor(s, start, end);
        if (c == '.')
        {
            if (end - start < 3 || !nextToChinese) return false;
            result = "……";
        }
        else
        {
            result = nextToChinese ? new string('～', end - start) : s[start..end];
        }
        return true;
    }

    /// <summary>
    /// 英數字直立（數字部分）：1 位與 5 位以上的半形數字，兩側緊鄰字元都不是 ASCII 可見字元、且有中文鄰居時，逐字轉全形。
    /// 2–4 位留給縱中橫。只比對半形數字，轉過的全形數字不會再被處理。
    /// </summary>
    private static string MakeDigitsUpright(string s) => UprightDigitRun.Replace(s, m =>
        IsTcyLength(m.Length) || !HasChineseNeighbor(s, m.Index, m.Index + m.Length) ? m.Value : ToFullWidthDigits(m.Value));

    private static bool IsTcyLength(int digits) => digits is >= 2 and <= 4;

    private static string ToFullWidthDigits(string digits) => string.Concat(digits.Select(d => (char)(d - '0' + '０')));

    /// <summary>
    /// 英數字直立（字母部分）：長度 1（大小寫皆可）或 2–3 個全大寫的 ASCII 字母，邊界與中文鄰居條件同數字，逐字轉全形。
    /// 其他英文維持側躺。只比對半形字母，轉過的全形字母不會再被處理。
    /// </summary>
    private static string MakeLettersUpright(string s) => UprightLetterRun.Replace(s, m =>
        IsUprightLetterRun(m.Value) && HasChineseNeighbor(s, m.Index, m.Index + m.Length) ? ToFullWidthLetters(m.Value) : m.Value);

    private static bool IsUprightLetterRun(string letters) =>
        letters.Length == 1 || (letters.Length <= 3 && letters.All(char.IsAsciiLetterUpper));

    // 大小寫字母與全形的距離相同（U+FF21 對 A、U+FF41 對 a）
    private static string ToFullWidthLetters(string letters) => string.Concat(letters.Select(c => (char)(c + ('Ａ' - 'A'))));

    /// <summary>往前、往後各找最近一個非半形空格字元，任一側是中文字或全形標點；段落頭尾不算。</summary>
    private static bool HasChineseNeighbor(string s, int start, int end)
    {
        int before = start - 1;
        while (before >= 0 && s[before] == ' ') before--;
        int after = end;
        while (after < s.Length && s[after] == ' ') after++;
        return (before >= 0 && Cjk.IsCjk(s[before])) || (after < s.Length && Cjk.IsCjk(s[after]));
    }

    private static bool TryFullWidth(char c, char? prev, char? next, out char result)
    {
        result = '\0';
        if (!HalfToFull.TryGetValue(c, out var full)) return false;
        // 數字之間的 . , : 是小數點、千分位、時間，保持半形
        if ((c == '.' || c == ',' || c == ':') && IsDigit(prev) && IsDigit(next)) return false;
        if (!(IsCjkCtx(prev) || IsCjkCtx(next))) return false;
        result = full;
        return true;
    }

    internal static bool IsLatin(char? c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
    private static bool IsDigit(char? c) => c is >= '0' and <= '9';
    private static bool IsCjkCtx(char? c) => c.HasValue && Cjk.IsCjk(c.Value);
}
