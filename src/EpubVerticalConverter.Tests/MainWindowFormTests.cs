using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>選項表單：主視窗開啟、開始轉換、關閉時的選項行為（轉換選項集中管理規格）。設定檔一律寫在暫存路徑。</summary>
public class MainWindowFormTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private string SettingsPath() => Path.Combine(_temp.New(), "settings.json");

    private static readonly Toolset WithoutKindlegen =
        TestEnv.Tools() with { KindleGenExePath = Path.Combine(Path.GetTempPath(), "not-installed.exe") };

    private static readonly Toolset WithUsableKindlegen = TestEnv.ToolsWithKindlegenThatProducesNothing();

    private static void SaveLast(string path, ConversionOptions options, string? outputDir = null) =>
        new AppSettings(Choices: new MainWindowChoices(options, outputDir)).Save(path);

    [Fact]
    public void Last_time_mobi_only_without_kindlegen_opens_with_epub_checked_and_mobi_unavailable()
    {
        var path = SettingsPath();
        SaveLast(path, new ConversionOptions { OutputEpub = false, OutputMobi = true });

        var form = MainWindowForm.Open(path, WithoutKindlegen);

        Assert.Equal((true, false), (form.Options.OutputEpub, form.Options.OutputMobi));
        Assert.NotNull(form.MobiNotice);
        Assert.Equal("無法使用：程式資料夾裡沒有 kindlegen.exe", form.MobiNotice.Label);
        Assert.Contains("找不到 kindlegen.exe", form.MobiNotice.Reason);
    }

    [Theory]
    [InlineData(null)]                     // 第一次開啟，還沒有設定檔
    [InlineData("不是 JSON")]
    [InlineData("""{"choices": {"rule": "unknown.json"}}""")]
    public void Without_usable_last_choices_the_window_opens_with_its_first_time_defaults(string? content)
    {
        var path = SettingsPath();
        if (content is not null) File.WriteAllText(path, content);

        var form = MainWindowForm.Open(path, WithUsableKindlegen);

        // 主視窗一直以來第一次開啟就是黑體，其餘與轉換選項的預設相同
        Assert.Equal(new MainWindowForm(new ConversionOptions { Font = FontChoice.Sans }, null, null), form);
    }

    [Fact]
    public void An_output_folder_that_no_longer_exists_goes_back_to_beside_the_source()
    {
        var path = SettingsPath();
        var gone = Path.Combine(_temp.New(), "已刪除的資料夾");
        SaveLast(path, new ConversionOptions(), gone);

        Assert.Null(MainWindowForm.Open(path, WithUsableKindlegen).OutputDir);
    }

    [Fact]
    public void Remembered_choices_come_back_next_time_and_the_threshold_is_left_alone()
    {
        var path = SettingsPath();
        new AppSettings(1200).Save(path);
        var outputDir = _temp.New();
        var chosen = new ConversionOptions
        {
            OutputEpub = true, OutputMobi = true, Vertical = false, Font = FontChoice.Sans, OpenCcConfig = "s2tw.json",
            FullWidthPunctuation = false, TcyDigits = false, NormalizeQuotes = false, UprightAlphanumerics = false,
        };

        MainWindowForm.Remember(path, chosen, outputDir);

        var form = MainWindowForm.Open(path, WithUsableKindlegen);
        Assert.Equal(new MainWindowForm(chosen, outputDir, null), form);
        Assert.Equal(1200, AppSettings.Load(path).ShortChapterThreshold);
    }

    [Fact]
    public void Last_time_without_mobi_still_shows_mobi_as_unavailable_when_kindlegen_is_missing()
    {
        var path = SettingsPath();
        var chosen = new ConversionOptions { OutputEpub = true, OutputMobi = false };
        MainWindowForm.Remember(path, chosen, null);

        var form = MainWindowForm.Open(path, WithoutKindlegen);

        Assert.Equal(chosen, form.Options);
        Assert.NotNull(form.MobiNotice);
    }

    private string UnwritableSettingsPath()
    {
        var blocker = Path.Combine(_temp.New(), "是檔案不是資料夾");
        File.WriteAllText(blocker, "");
        return Path.Combine(blocker, "settings.json");
    }

    [Fact]
    public void A_settings_file_that_cannot_be_written_does_not_stop_anything()
    {
        var path = UnwritableSettingsPath();

        MainWindowForm.Remember(path, new ConversionOptions(), null);

        Assert.NotNull(MainWindowForm.PrepareConversion(path, new ConversionOptions(), null));
    }

    [Fact]
    public void Starting_with_no_output_format_is_refused_and_writes_nothing()
    {
        var path = SettingsPath();
        new AppSettings(1200).Save(path);
        var before = File.ReadAllText(path);

        var started = MainWindowForm.PrepareConversion(path, new ConversionOptions { OutputEpub = false, OutputMobi = false }, null);

        Assert.Null(started);
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void Starting_remembers_the_choices_and_uses_the_threshold_saved_at_that_moment()
    {
        var path = SettingsPath();
        new AppSettings(1200).Save(path);   // 例如剛在章節預覽改過門檻
        var outputDir = _temp.New();
        var chosen = new ConversionOptions { Vertical = false };

        var started = MainWindowForm.PrepareConversion(path, chosen, outputDir);

        Assert.Equal(chosen with { ShortChapterThreshold = 1200 }, started);
        Assert.Equal(new MainWindowForm(chosen, outputDir, null), MainWindowForm.Open(path, WithUsableKindlegen));
    }
}
