using System.Text;
using AngleSharp.Dom;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>直排標點正規化：引號改直角引號、半形標點上下文式轉全形、連續數字包 tcy。</summary>
public sealed class PunctuationNormalizer
{
    private static readonly Dictionary<char, char> HalfToFull = new()
    {
        ['!'] = '！', ['?'] = '？', [','] = '，', [':'] = '：',
        [';'] = '；', ['('] = '（', [')'] = '）', ['.'] = '。',
    };

    private readonly bool _fullWidth, _tcy, _quotes;

    public PunctuationNormalizer(bool fullWidthPunctuation, bool tcyDigits, bool normalizeQuotes)
    {
        _fullWidth = fullWidthPunctuation;
        _tcy = tcyDigits;
        _quotes = normalizeQuotes;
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
