namespace EpubVerticalConverter.Core.Convert;

/// <summary>判斷字元是否屬於「CJK 上下文」（用於標點轉全形的鄰接判斷）。</summary>
public static class Cjk
{
    public static bool IsCjk(char c)
    {
        // CJK 統一表意文字與擴充 A
        if (c >= '一' && c <= '鿿') return true;
        if (c >= '㐀' && c <= '䶿') return true;
        // 相容表意文字
        if (c >= '豈' && c <= '﫿') return true;
        // CJK 符號與標點（含 。「」（）等）U+3000–U+303F
        if (c >= '　' && c <= '〿') return true;
        // 全形 ASCII 與全形標點 U+FF00–U+FFEF
        if (c >= '＀' && c <= '￯') return true;
        return false;
    }
}
