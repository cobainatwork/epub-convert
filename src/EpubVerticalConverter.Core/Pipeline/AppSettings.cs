using System.Globalization;
using System.Text.Json;
using EpubVerticalConverter.Core.Txt;

namespace EpubVerticalConverter.Core.Pipeline;

/// <summary>
/// 全程式共用、下次開啟仍保留的設定（章節編修規格 §4.2、§8）。路徑由呼叫端給，正式路徑見 <see cref="DefaultPath"/>。
/// </summary>
public sealed record AppSettings(int ShortChapterThreshold = ChapterIssues.DefaultShortThreshold)
{
    public const int MaxShortChapterThreshold = 100_000;
    private const string ThresholdKey = "shortChapterThreshold";

    /// <summary>%LocalAppData%\EpubVerticalConverter\settings.json。</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EpubVerticalConverter", "settings.json");

    /// <summary>讀不到、損壞或值不合法時用預設值，不讓程式失敗。</summary>
    public static AppSettings Load(string path)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            if (json.RootElement.TryGetProperty(ThresholdKey, out var value) && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out var threshold) && IsValidThreshold(threshold))
                return new AppSettings(threshold);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // 檔案不存在、無法讀取或不是 JSON：與內容不合法一樣，用預設值
        }
        return new AppSettings();
    }

    /// <summary>寫入設定，資料夾不存在時建立。寫不進去時回傳 false（設定沒保存，但不影響轉換）。</summary>
    public bool Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new Dictionary<string, int> { [ThresholdKey] = ShortChapterThreshold }));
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
