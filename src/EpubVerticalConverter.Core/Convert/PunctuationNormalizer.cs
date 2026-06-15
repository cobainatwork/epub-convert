using System.Text;
using AngleSharp.Dom;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>直排標點正規化：引號改直角引號、半形標點上下文式轉全形、連續數字包 tcy。</summary>
public sealed class PunctuationNormalizer
{
    private readonly bool _fullWidth, _tcy, _quotes;

    public PunctuationNormalizer(bool fullWidthPunctuation, bool tcyDigits, bool normalizeQuotes)
    {
        _fullWidth = fullWidthPunctuation;
        _tcy = tcyDigits;
        _quotes = normalizeQuotes;
    }

    private static readonly Dictionary<char, char> HalfToFull = new()
    {
        ['!'] = '！', ['?'] = '？', [','] = '，', [':'] = '：',
        [';'] = '；', ['('] = '（', [')'] = '）', ['.'] = '。',
    };

    public void Normalize(INode root)
    {
        foreach (var text in CollectTextNodes(root))
            text.TextContent = TransformText(text.TextContent);

        if (_tcy)
            foreach (var text in CollectTextNodes(root))
                WrapDigits(text);
    }

    private static List<IText> CollectTextNodes(INode node)
    {
        var list = new List<IText>();
        void Recurse(INode n)
        {
            foreach (var c in n.ChildNodes)
            {
                if (c is IText t) list.Add(t);
                else if (c is IElement e &&
                         !e.LocalName.Equals("script", StringComparison.OrdinalIgnoreCase) &&
                         !e.LocalName.Equals("style", StringComparison.OrdinalIgnoreCase))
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
        if (c == '’' && IsLatin(prev) && IsLatin(next)) { result = c; return false; }
        return true;
    }

    private bool TryFullWidth(char c, char? prev, char? next, out char result)
    {
        result = '\0';
        if (!HalfToFull.TryGetValue(c, out var full)) return false;
        if ((c == '.' || c == ',' || c == ':') && IsDigit(prev) && IsDigit(next)) return false;
        if (!(IsCjkCtx(prev) || IsCjkCtx(next))) return false;
        result = full;
        return true;
    }

    private static bool IsLatin(char? c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
    private static bool IsDigit(char? c) => c is >= '0' and <= '9';
    private static bool IsCjkCtx(char? c) => c.HasValue && Cjk.IsCjk(c.Value);

    private void WrapDigits(IText text) => DigitWrapper.Wrap(text);
}
