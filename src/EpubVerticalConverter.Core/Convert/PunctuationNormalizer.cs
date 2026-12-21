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
