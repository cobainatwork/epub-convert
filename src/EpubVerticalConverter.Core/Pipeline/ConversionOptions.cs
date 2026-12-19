namespace EpubVerticalConverter.Core.Pipeline;

public enum FontChoice { Serif, Sans }

/// <summary>轉換行為選項。</summary>
public sealed class ConversionOptions
{
    public const string DefaultOpenCcConfig = "s2twp_jieba.json";

    public bool OutputEpub { get; init; } = true;
    public bool OutputMobi { get; init; } = false;
    /// <summary>直排（vertical-rl）。關閉則維持橫排：不套用直排 CSS/OPF 方向、不嵌入字型、不做縱中橫。簡→繁轉換不受影響。</summary>
    public bool Vertical { get; init; } = true;
    public FontChoice Font { get; init; } = FontChoice.Serif;
    /// <summary>OpenCC 簡轉繁設定檔名（位於 opencc-data）。預設台灣正體含慣用詞＋jieba。</summary>
    public string OpenCcConfig { get; init; } = DefaultOpenCcConfig;
    public bool FullWidthPunctuation { get; init; } = true;
    public bool TcyDigits { get; init; } = true;
    public bool NormalizeQuotes { get; init; } = true;
}

/// <summary>外部工具與資產的絕對路徑（由 App 注入；測試指向輸出目錄下的 assets）。</summary>
public sealed record Toolset(
    string OpenCcDataDir,
    string HbSubsetExePath,
    string KindleGenExePath,
    string SerifFontPath,
    string SansFontPath);
