using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using EpubVerticalConverter.Core.Txt;

namespace EpubVerticalConverter.Core.Pipeline;

/// <summary>
/// 全程式共用、下次開啟仍保留的設定（章節編修規格 §4.2、§8）。路徑由呼叫端給，正式路徑見 <see cref="DefaultPath"/>。
/// 各項設定分開讀：一項壞掉只讓那一項回到預設，不連累其他項。
/// </summary>
public sealed record AppSettings(
    int ShortChapterThreshold = ChapterIssues.DefaultShortThreshold,
    MainWindowChoices? Choices = null)
{
    public const int MaxShortChapterThreshold = 100_000;
    private const string ThresholdKey = "shortChapterThreshold";
    private const string ChoicesKey = "choices";
    private const string PathOverrideVariable = "EPUBVC_SETTINGS_PATH";

    /// <summary>
    /// %LocalAppData%\EpubVerticalConverter\settings.json；設了環境變數 EPUBVC_SETTINGS_PATH 時改用它，
    /// 讓版面檢查腳本不寫入真正的設定檔。
    /// </summary>
    public static string DefaultPath => Environment.GetEnvironmentVariable(PathOverrideVariable) is { Length: > 0 } overridden
        ? overridden
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EpubVerticalConverter", "settings.json");

    /// <summary>讀不到、損壞或值不合法時用預設值，不讓程式失敗。</summary>
    public static AppSettings Load(string path)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return new AppSettings();

            var threshold = root.TryGetProperty(ThresholdKey, out var value) && value.ValueKind == JsonValueKind.Number
                            && value.TryGetInt32(out var t) && IsValidThreshold(t)
                ? t : ChapterIssues.DefaultShortThreshold;
            var choices = root.TryGetProperty(ChoicesKey, out var c) ? MainWindowChoices.Read(c) : null;
            return new AppSettings(threshold, choices);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // 檔案不存在、無法讀取或不是 JSON：與內容不合法一樣，用預設值
            return new AppSettings();
        }
    }

    /// <summary>寫入設定，資料夾不存在時建立。寫不進去時回傳 false（設定沒保存，但不影響轉換）。</summary>
    public bool Save(string path)
    {
        var json = new JsonObject { [ThresholdKey] = ShortChapterThreshold };
        if (Choices is not null) json[ChoicesKey] = Choices.ToJson();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, json.ToJsonString());
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>過短門檻的輸入：0 到 100,000 的整數（前後空白不計）；0 表示不檢查。</summary>
    public static bool TryParseThreshold(string text, out int threshold) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out threshold) && IsValidThreshold(threshold);

    private static bool IsValidThreshold(int threshold) => threshold is >= 0 and <= MaxShortChapterThreshold;
}

/// <summary>
/// 主視窗上次的選項，下次開啟時還原。<see cref="ConversionOptions.ShortChapterThreshold"/> 不在這裡存（它是 <see cref="AppSettings"/> 自己的一項）。
/// <paramref name="OutputDir"/> 為 null 表示「與來源同目錄」。
/// </summary>
public sealed record MainWindowChoices(ConversionOptions Options, string? OutputDir)
{
    private const string NoConversion = "none";
    private const string UprightKey = "uprightAlphanumerics";

    internal JsonObject ToJson() => new()
    {
        ["outputEpub"] = Options.OutputEpub,
        ["outputMobi"] = Options.OutputMobi,
        ["vertical"] = Options.Vertical,
        ["font"] = Options.Font.ToString(),
        ["rule"] = Options.OpenCcConfig ?? NoConversion,
        ["fullWidthPunctuation"] = Options.FullWidthPunctuation,
        ["tcyDigits"] = Options.TcyDigits,
        ["normalizeQuotes"] = Options.NormalizeQuotes,
        [UprightKey] = Options.UprightAlphanumerics,
        ["outputDir"] = OutputDir,
    };

    /// <summary>
    /// 任何一欄缺少或不合法（例如規則已不存在）就整組不用，回傳 null，畫面維持預設。
    /// 例外：後來才加的「英數字直立」，舊設定檔一定沒有，缺少時用預設值；型別錯誤仍整組不用。
    /// </summary>
    internal static MainWindowChoices? Read(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object) return null;

        bool? Flag(string key) =>
            json.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
        string? Text(string key) =>
            json.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        var rule = Text("rule") switch
        {
            NoConversion => ConversionRule.NoConversion,
            var config => ConversionRule.All.FirstOrDefault(r => r.OpenCcConfig is not null && r.OpenCcConfig == config),
        };
        FontChoice? font = Enum.TryParse<FontChoice>(Text("font"), out var f) && Enum.IsDefined(f) ? f : null;

        if (Flag("outputEpub") is not { } epub || Flag("outputMobi") is not { } mobi || Flag("vertical") is not { } vertical
            || Flag("fullWidthPunctuation") is not { } fullWidth || Flag("tcyDigits") is not { } tcy
            || Flag("normalizeQuotes") is not { } quotes || font is not { } chosenFont || rule is null)
            return null;
        var upright = json.TryGetProperty(UprightKey, out _) ? Flag(UprightKey) : new ConversionOptions().UprightAlphanumerics;
        if (upright is null) return null;

        var options = new ConversionOptions
        {
            OutputEpub = epub, OutputMobi = mobi, Vertical = vertical, Font = chosenFont, OpenCcConfig = rule.OpenCcConfig,
            FullWidthPunctuation = fullWidth, TcyDigits = tcy, NormalizeQuotes = quotes, UprightAlphanumerics = upright.Value,
        };
        return new MainWindowChoices(options, Text("outputDir"));
    }
}
