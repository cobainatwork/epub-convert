using System.Text;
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

    // 只比對半形數字；緊鄰任何 ASCII 可見字元（3.14、X5、UTF-8）就不是獨立的數字
    private static readonly Regex UprightDigitRun = new(@"(?<![\x21-\x7E])[0-9]+(?![\x21-\x7E])", RegexOptions.Compiled);
    private static readonly Regex UprightLetterRun = new(@"(?<![\x21-\x7E])[A-Za-z]+(?![\x21-\x7E])", RegexOptions.Compiled);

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
        // 直引號要看整個段落才能配對，先於逐文字節點的轉換
        if (_quotes) StraightQuotePairer.Pair(root);
        // 單次走訪：先轉換該文字節點，再（直排時）做縱中橫包裹。
        // CollectTextNodes 取的是快照，Wrap 的 ReplaceChild 不影響快照中其他葉節點。
        foreach (var text in CollectTextNodes(root))
        {
            text.TextContent = TransformText(text.TextContent);
            if (_upright) text.TextContent = MakeLettersUpright(MakeDigitsUpright(text.TextContent));
            if (_tcy) DigitWrapper.Wrap(text);
        }
    }

    internal static List<IText> CollectTextNodes(INode node)
    {
        var list = new List<IText>();
        void Recurse(INode n)
        {
            foreach (var c in n.ChildNodes)
            {
                if (c is IText t) list.Add(t);
                else if (c is IElement e && !TextConverter.IsNonProseElement(e))
                    Recurse(c);
            }
        }
        Recurse(node);
        return list;
    }

    private string TransformText(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            char? prev = i > 0 ? s[i - 1] : (char?)null;
            char? next = i + 1 < s.Length ? s[i + 1] : (char?)null;

            if (_quotes && TryQuote(c, prev, next, out char q)) { sb.Append(q); continue; }
            if (_fullWidth && TryReplaceRun(s, i, out string? run, out int runEnd))
            {
                sb.Append(run);
                i = runEnd - 1;
                continue;
            }
            if (_fullWidth && TryFullWidth(c, prev, next, out char f)) { sb.Append(f); continue; }
            sb.Append(c);
        }
        return sb.ToString();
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
