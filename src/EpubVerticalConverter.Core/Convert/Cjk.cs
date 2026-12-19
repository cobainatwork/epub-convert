namespace EpubVerticalConverter.Core.Convert;

/// <summary>判斷字元是否屬於「CJK 上下文」（用於標點轉全形的鄰接判斷）。</summary>
public static class Cjk
{
    // 端點一律寫成 \u 碼位：原字元有些不可見（U+3000 是全形空白），看不出範圍
    public static bool IsCjk(char c) => c is
        >= '\u4E00' and <= '\u9FFF'      // CJK 統一表意文字
        or >= '\u3400' and <= '\u4DBF'   // CJK 統一表意文字擴充 A
        or >= '\uF900' and <= '\uFAFF'   // CJK 相容表意文字
        or >= '\u3000' and <= '\u303F'   // CJK 符號與標點（。「」等）
        or >= '\uFF00' and <= '\uFFEF';  // 全形 ASCII 與全形標點
}
