namespace EpubVerticalConverter.Core.Pipeline;

public enum FontChoice { Serif, Sans }

/// <summary>轉換行為選項。</summary>
public sealed record ConversionOptions
{
    public bool OutputEpub { get; init; } = true;
    public bool OutputMobi { get; init; } = false;
    /// <summary>直排（vertical-rl）。關閉則維持橫排：不套用直排 CSS/OPF 方向、不嵌入字型、不做縱中橫。簡→繁轉換不受影響。</summary>
    public bool Vertical { get; init; } = true;
    public FontChoice Font { get; init; } = FontChoice.Serif;
    /// <summary>OpenCC 簡轉繁設定檔名（位於 opencc-data）；null 表示不轉換字形。可選的規則見 <see cref="ConversionRule.All"/>。</summary>
    public string? OpenCcConfig { get; init; } = ConversionRule.Default.OpenCcConfig;
    public bool FullWidthPunctuation { get; init; } = true;
    public bool TcyDigits { get; init; } = true;
    public bool NormalizeQuotes { get; init; } = true;
    /// <summary>英數字直立：中文旁的 1 位與 5 位以上數字、單一字母與 2–3 字母的大寫縮寫轉全形。只在直排套用。</summary>
    public bool UprightAlphanumerics { get; init; } = true;
    /// <summary>TXT 過短章節的門檻（字），只影響記錄區的問題數；由 App 從設定檔讀入。</summary>
    public int ShortChapterThreshold { get; init; } = Txt.ChapterIssues.DefaultShortThreshold;

    // 以下是選項之間的規則，集中在這裡而不由呼叫端各自再寫一次：
    // 轉換流程用 HasOutput 與兩個 Applies…；畫面用 HasOutput 與各個 …Available 決定控制項能不能用。

    /// <summary>至少選了一種輸出格式；否則沒有東西可產出。</summary>
    public bool HasOutput => OutputEpub || OutputMobi;

    /// <summary>縱中橫只在直排可用；橫排時這個設定沒有作用。</summary>
    public bool TcyDigitsAvailable => Vertical;

    /// <summary>嵌入字型的選擇只在直排可用；橫排不嵌入字型。</summary>
    public bool FontChoiceAvailable => Vertical;

    /// <summary>這次轉換是否實際套用縱中橫。</summary>
    public bool AppliesTcyDigits => TcyDigitsAvailable && TcyDigits;

    /// <summary>英數字直立只在直排可用；橫排時這個設定沒有作用。</summary>
    public bool UprightAlphanumericsAvailable => Vertical;

    /// <summary>這次轉換是否實際套用英數字直立。</summary>
    public bool AppliesUprightAlphanumerics => UprightAlphanumericsAvailable && UprightAlphanumerics;

    /// <summary>要 MOBI 但不能用時改成只輸出 EPUB，不讓兩種格式都沒有；主視窗開啟時與批次轉換開跑前共用這一條。</summary>
    public ConversionOptions WithMobiAvailability(bool mobiAvailable) =>
        OutputMobi && !mobiAvailable ? this with { OutputEpub = true, OutputMobi = false } : this;
}

/// <summary>
/// 外部工具與資產的絕對路徑（由 App 注入；測試指向輸出目錄下的 assets）。
/// KindleGenSha256 是允許執行的 kindlegen.exe 的 SHA-256；沒有「不驗證」的設定，測試要換執行檔就得連雜湊一起換。
/// </summary>
public sealed record Toolset(
    string OpenCcDataDir,
    string HbSubsetExePath,
    string KindleGenExePath,
    string SerifFontPath,
    string SansFontPath,
    string KindleGenSha256 = Mobi.MobiExporter.KnownKindleGenSha256);
