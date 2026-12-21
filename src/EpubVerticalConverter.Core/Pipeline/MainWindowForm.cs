using EpubVerticalConverter.Core.Mobi;

namespace EpubVerticalConverter.Core.Pipeline;

/// <summary>MOBI 不能用時主視窗顯示的說明：<paramref name="Label"/> 是勾選框旁的短訊息，<paramref name="Reason"/> 是滑鼠提示的完整原因。</summary>
public sealed record MobiNotice(string Label, string Reason);

/// <summary>
/// 選項表單：主視窗上一組轉換選項在開啟、開始轉換、關閉時的行為（轉換選項集中管理規格）。
/// 主視窗只把這裡的結果對應到控制項，規則都在這裡。
/// </summary>
/// <param name="OutputDir">null 表示「與來源檔同一個資料夾」。</param>
/// <param name="MobiNotice">MOBI 能用時為 null。</param>
public sealed record MainWindowForm(ConversionOptions Options, string? OutputDir, MobiNotice? MobiNotice)
{
    /// <summary>沒有可用的上次選項時主視窗的選項：字型是黑體（主視窗一直以來如此），其餘同轉換選項的預設。</summary>
    private static readonly ConversionOptions FirstTimeOptions = new() { Font = FontChoice.Sans };

    /// <summary>
    /// 還原上次的選項；設定檔讀不到或不合法時用 <see cref="FirstTimeOptions"/>。MOBI 能不能用一律檢查，
    /// 不能用而上次要 MOBI 時改成只輸出 EPUB（與批次轉換開跑前同一條規則）。
    /// </summary>
    public static MainWindowForm Open(string settingsPath, Toolset tools)
    {
        var last = AppSettings.Load(settingsPath).Choices;
        var mobi = MobiNoticeFor(tools);
        var options = (last?.Options ?? FirstTimeOptions).WithMobiAvailability(mobi is null);
        var outputDir = Directory.Exists(last?.OutputDir) ? last.OutputDir : null;
        return new MainWindowForm(options, outputDir, mobi);
    }

    /// <summary>
    /// 按「開始轉換」時：一種輸出格式都沒選就回傳 null，什麼都不寫。否則先記下這次的選項（轉換中途當掉也留得住），
    /// 再補上當下設定檔裡的過短章節門檻（章節預覽可能剛改過），回傳要交給轉換的選項。
    /// </summary>
    public static ConversionOptions? PrepareConversion(string settingsPath, ConversionOptions options, string? outputDir)
    {
        if (!options.HasOutput) return null;
        Remember(settingsPath, options, outputDir);
        return options with { ShortChapterThreshold = AppSettings.Load(settingsPath).ShortChapterThreshold };
    }

    /// <summary>記下選項與輸出資料夾，下次開啟時還原；設定檔裡其他設定（過短章節門檻）不動。寫不進去就算了，不打擾使用者。</summary>
    public static void Remember(string settingsPath, ConversionOptions options, string? outputDir) =>
        (AppSettings.Load(settingsPath) with { Choices = new MainWindowChoices(options, outputDir) }).Save(settingsPath);

    private static MobiNotice? MobiNoticeFor(Toolset tools) =>
        new MobiExporter(tools.KindleGenExePath, tools.KindleGenSha256).UnavailableReason() is { } reason
            ? new MobiNotice(
                File.Exists(tools.KindleGenExePath)
                    ? "無法使用：kindlegen.exe 不是認得的版本"
                    : "無法使用：程式資料夾裡沒有 kindlegen.exe",
                reason)
            : null;
}
