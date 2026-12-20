namespace EpubVerticalConverter.Core.Pipeline;

/// <summary>
/// 一條簡轉繁規則：給使用者看的名稱，與對應的 OpenCC 設定檔名（位於 opencc-data）；
/// 設定檔名為 null 表示不做簡繁字形轉換。
/// <see cref="All"/> 是程式裡唯一的規則清單：畫面的下拉選單由它產生，測試逐一開啟它。
/// 新增規則時程式只需改這裡（README 的功能說明另以文字列出規則名稱，需自行同步）。
/// </summary>
public sealed record ConversionRule(string DisplayName, string? OpenCcConfig)
{
    /// <summary>預設規則：台灣正體含慣用詞，以 jieba 分詞。</summary>
    public static ConversionRule Default { get; } = new("台灣正體・含慣用詞（jieba 分詞）", "s2twp_jieba.json");

    /// <summary>來源本來就是繁體時用：不改字形，標點、直排等其他處理照常。</summary>
    public static ConversionRule NoConversion { get; } = new("不轉換（已是繁體）", null);

    /// <summary>提供給使用者選擇的規則，依顯示順序排列；第一條是 <see cref="Default"/>。</summary>
    public static IReadOnlyList<ConversionRule> All { get; } =
    [
        Default,
        new("台灣正體・含慣用詞", "s2twp.json"),
        new("台灣正體（僅字形）", "s2tw.json"),
        new("一般繁體", "s2t.json"),
        new("香港繁體", "s2hk.json"),
        NoConversion,
    ];

    // 下拉選單的顯示文字與螢幕報讀軟體讀出的名稱都取自 ToString()
    public override string ToString() => DisplayName;
}
