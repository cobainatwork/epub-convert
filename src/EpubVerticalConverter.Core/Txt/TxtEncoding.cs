using System.Text;
using System.Text.Unicode;

namespace EpubVerticalConverter.Core.Txt;

/// <summary>判斷 TXT 的文字編碼並解碼。</summary>
public static class TxtEncoding
{
    private static readonly Encoding Gb18030 = CodePage(54936);
    private static readonly Encoding Big5 = CodePage(950);

    // 常用漢字：GB2312 一級字（簡體常用）∪ Big5 常用字（繁體常用），直接由兩種編碼的字表區段解出
    private static readonly HashSet<char> CommonHanzi =
    [
        .. DecodeRange(Gb18030, 0xB0, 0xD7, 0xA1, 0xFE),
        .. DecodeRange(Big5, 0xA4, 0xC5, 0x40, 0xFE),
        .. DecodeRange(Big5, 0xC6, 0xC6, 0x40, 0x7E),
    ];

    // 正確的編碼實測約 0.8，猜錯的編碼實測在 0.45 以下
    private const double MinCommonRatio = 0.6;
    private const double MaxBadCharRatio = 0.001;
    private const int SampleBytes = 1024 * 1024;
    // 網路 TXT 偶爾夾帶幾個控制字元（之後會被刪掉）；多到這種程度就是二進位檔或判斷錯誤
    private const double MaxControlCharRatio = 0.25;

    // 落單的代理字元直接丟掉（規格 §3.3），不換成 U+FFFD
    private static readonly Encoding Utf16Le = Encoding.GetEncoding(1200, EncoderFallback.ReplacementFallback, new DecoderReplacementFallback(""));
    private static readonly Encoding Utf16Be = Encoding.GetEncoding(1201, EncoderFallback.ReplacementFallback, new DecoderReplacementFallback(""));

    /// <exception cref="InvalidDataException">無法判斷文字編碼：寧可失敗，也不產出亂碼書。</exception>
    public static string Decode(byte[] bytes)
    {
        var text = DecodeOrNull(bytes);
        if (text is null || ControlCharRatio(text) > MaxControlCharRatio)
            throw new InvalidDataException("無法判斷文字編碼，不是 UTF-8、UTF-16、GB18030 或 Big5 的文字檔。");
        return text;
    }

    private static string? DecodeOrNull(byte[] bytes)
    {
        ReadOnlySpan<byte> span = bytes;
        if (span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) return Encoding.UTF8.GetString(span[3..]);
        if (span.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return Utf16Le.GetString(span[2..]);
        if (span.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return Utf16Be.GetString(span[2..]);

        foreach (var utf16 in Utf16WithoutBom(span))
            if (CommonRatio(utf16) >= MinCommonRatio) return utf16;
        if (Utf8.IsValid(span)) return Encoding.UTF8.GetString(span);

        // 只用檔頭計分：最大 200 MB 的檔案不必整份解碼兩次；切在字中間只多一個壞位元組
        var sample = bytes[..Math.Min(bytes.Length, SampleBytes)];
        var (best, score) = new[] { Gb18030, Big5 }
            .Select(encoding => (encoding, score: Score(encoding.GetString(sample))))
            .MaxBy(candidate => candidate.score);
        return score >= MinCommonRatio ? best.GetString(bytes) : null;
    }

    /// <summary>
    /// 有對齊的 UTF-16 換行（LE 為 0A 00，BE 為 00 0A）就以該端序解碼，交給呼叫端以常用漢字比例確認。
    /// 不看 0x00 偏在哪一側：純中文的 UTF-16 很少有 0x00，而「一」（U+4E00）這類字的 0x00 落在換行的另一側，
    /// 短文常因此兩側一樣多。
    /// </summary>
    private static List<string> Utf16WithoutBom(ReadOnlySpan<byte> bytes)
    {
        var candidates = new List<string>();
        if (bytes.Length % 2 != 0) return candidates;
        bool newlineLe = false, newlineBe = false;
        for (var i = 0; i < bytes.Length; i += 2)
        {
            newlineLe |= bytes[i] == 0x0A && bytes[i + 1] == 0;
            newlineBe |= bytes[i] == 0 && bytes[i + 1] == 0x0A;
        }
        if (newlineLe) candidates.Add(Utf16Le.GetString(bytes));
        if (newlineBe) candidates.Add(Utf16Be.GetString(bytes));
        return candidates;
    }

    /// <summary>壞位元組超過 0.1% 直接判負；少量的不扣分，網路 TXT 偶有一兩個，正確的編碼不能因此輸掉。</summary>
    private static double Score(string text) => BadCharRatio(text) <= MaxBadCharRatio ? CommonRatio(text) : 0;

    /// <summary>非 ASCII 字元中常用漢字的比例；壞位元組解成的 U+FFFD 也算在分母。</summary>
    private static double CommonRatio(string text)
    {
        int nonAscii = 0, common = 0;
        foreach (var c in text)
        {
            if (c < 0x80) continue;
            nonAscii++;
            if (CommonHanzi.Contains(c)) common++;
        }
        return nonAscii == 0 ? 0 : (double)common / nonAscii;
    }

    private static double BadCharRatio(string text) => Ratio(text, c => c == '\uFFFD');

    private static double ControlCharRatio(string text) => Ratio(text, c => char.IsControl(c) && c is not ('\t' or '\r' or '\n'));

    private static double Ratio(string text, Func<char, bool> predicate) =>
        text.Length == 0 ? 0 : (double)text.Count(predicate) / text.Length;

    private static IEnumerable<char> DecodeRange(Encoding encoding, int leadFrom, int leadTo, int trailFrom, int trailTo) =>
        from lead in Enumerable.Range(leadFrom, leadTo - leadFrom + 1)
        from trail in Enumerable.Range(trailFrom, trailTo - trailFrom + 1)
        let decoded = encoding.GetString([(byte)lead, (byte)trail])
        where decoded.Length == 1 && decoded[0] >= 0x80 && decoded[0] != '\uFFFD'
        select decoded[0];

    private static Encoding CodePage(int codePage) =>
        CodePagesEncodingProvider.Instance.GetEncoding(codePage, EncoderFallback.ReplacementFallback, new DecoderReplacementFallback("\uFFFD"))!;
}
