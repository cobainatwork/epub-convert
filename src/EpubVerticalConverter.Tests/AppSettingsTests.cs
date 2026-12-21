using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

/// <summary>全程式共用的設定（章節編修規格 §4.2、§8）：只讀寫測試給的路徑，不碰真正的使用者資料夾。</summary>
public class AppSettingsTests : IDisposable
{
    private readonly TempDirs _temp = new();
    public void Dispose() => _temp.Dispose();

    private string SettingsPath() => Path.Combine(_temp.New(), "EpubVerticalConverter", "settings.json");

    [Fact]
    public void The_threshold_is_kept_for_next_time()
    {
        var path = SettingsPath();

        Assert.True(new AppSettings(1200).Save(path));

        Assert.Equal(1200, AppSettings.Load(path).ShortChapterThreshold);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("不是 JSON")]
    [InlineData("{}")]
    [InlineData("""{"shortChapterThreshold": "300"}""")]
    [InlineData("""{"shortChapterThreshold": -1}""")]
    [InlineData("""{"shortChapterThreshold": 100001}""")]
    [InlineData("""{"shortChapterThreshold": 2.5}""")]
    public void A_missing_or_broken_settings_file_falls_back_to_500(string? content)
    {
        var path = SettingsPath();
        if (content is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        Assert.Equal(500, AppSettings.Load(path).ShortChapterThreshold);
    }

    private static string RealSettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EpubVerticalConverter", "settings.json");

    [Fact]
    public void During_tests_the_default_settings_path_never_points_at_the_real_settings_file()
    {
        Assert.NotEqual(RealSettingsPath, AppSettings.DefaultPath);
        Assert.StartsWith(Path.GetTempPath(), AppSettings.DefaultPath);
    }

    [Fact]
    public void The_settings_path_can_be_redirected_by_an_environment_variable()
    {
        var path = SettingsPath();
        Environment.SetEnvironmentVariable(SettingsIsolation.Variable, path);
        try
        {
            Assert.Equal(path, AppSettings.DefaultPath);    // 先確認，失敗時才不會寫到真正的設定檔
            Assert.True(new AppSettings(1200).Save(AppSettings.DefaultPath));

            Assert.True(File.Exists(path));
            Assert.Equal(1200, AppSettings.Load(AppSettings.DefaultPath).ShortChapterThreshold);
        }
        finally
        {
            SettingsIsolation.Restore();
        }
    }

    [Fact]
    public void Without_the_environment_variable_the_settings_live_in_local_app_data()
    {
        // 只比對路徑字串，不讀寫檔案
        Environment.SetEnvironmentVariable(SettingsIsolation.Variable, null);
        try
        {
            Assert.Equal(RealSettingsPath, AppSettings.DefaultPath);
        }
        finally
        {
            SettingsIsolation.Restore();
        }
    }

    private static readonly MainWindowChoices NonDefaultChoices = new(
        new ConversionOptions
        {
            OutputEpub = false, OutputMobi = true, Vertical = false, Font = FontChoice.Sans,
            OpenCcConfig = null, FullWidthPunctuation = false, TcyDigits = false, NormalizeQuotes = false,
            UprightAlphanumerics = false,
        },
        OutputDir: @"D:\書\輸出");

    [Fact]
    public void The_last_choices_are_kept_for_next_time_together_with_the_threshold()
    {
        var path = SettingsPath();

        Assert.True(new AppSettings(1200, NonDefaultChoices).Save(path));

        var loaded = AppSettings.Load(path);
        Assert.Equal(1200, loaded.ShortChapterThreshold);
        Assert.Equal(NonDefaultChoices, loaded.Choices);
    }

    [Theory]
    [InlineData("s2tw.json")]
    [InlineData("s2twp_jieba.json")]
    public void A_conversion_rule_is_restored(string rule)
    {
        var path = SettingsPath();
        var choices = NonDefaultChoices with { Options = NonDefaultChoices.Options with { OpenCcConfig = rule }, OutputDir = null };

        new AppSettings(Choices: choices).Save(path);

        Assert.Equal(choices, AppSettings.Load(path).Choices);
    }

    [Fact]
    public void A_settings_file_from_before_has_no_choices()
    {
        var path = SettingsPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{"shortChapterThreshold": 800}""");

        var loaded = AppSettings.Load(path);

        Assert.Equal(800, loaded.ShortChapterThreshold);
        Assert.Null(loaded.Choices);
    }

    [Theory]
    [InlineData("""{"rule": "unknown.json"}""")]          // 規則已不存在
    [InlineData("""{"font": "Comic"}""")]
    [InlineData("""{"outputMobi": "yes"}""")]
    [InlineData("""{"rule": 3}""")]
    [InlineData("""{"uprightAlphanumerics": "yes"}""")]
    public void Broken_choices_are_dropped_but_the_threshold_is_kept(string brokenField)
    {
        var path = SettingsPath();
        new AppSettings(700, NonDefaultChoices with { Options = NonDefaultChoices.Options with { OpenCcConfig = "s2tw.json" } }).Save(path);
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        foreach (var (key, value) in System.Text.Json.Nodes.JsonNode.Parse(brokenField)!.AsObject())
            json["choices"]![key] = value?.DeepClone();
        File.WriteAllText(path, json.ToJsonString());

        var loaded = AppSettings.Load(path);

        Assert.Equal(700, loaded.ShortChapterThreshold);
        Assert.Null(loaded.Choices);
    }

    [Fact]
    public void Choices_saved_before_upright_alphanumerics_existed_are_restored_with_it_on()
    {
        var path = SettingsPath();
        new AppSettings(700, NonDefaultChoices).Save(path);
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        json["choices"]!.AsObject().Remove("uprightAlphanumerics");
        File.WriteAllText(path, json.ToJsonString());

        var loaded = AppSettings.Load(path);

        Assert.Equal(NonDefaultChoices with { Options = NonDefaultChoices.Options with { UprightAlphanumerics = true } }, loaded.Choices);
    }

    [Fact]
    public void Missing_fields_drop_the_choices()
    {
        var path = SettingsPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{"shortChapterThreshold": 600, "choices": {"outputEpub": true}}""");

        Assert.Null(AppSettings.Load(path).Choices);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("100000", 100000)]
    [InlineData(" 300 ", 300)]
    public void Whole_numbers_from_0_to_100000_are_accepted(string text, int expected)
    {
        Assert.True(AppSettings.TryParseThreshold(text, out var threshold));
        Assert.Equal(expected, threshold);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("-1")]
    [InlineData("100001")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("99999999999")]
    public void Other_input_is_rejected(string text)
    {
        Assert.False(AppSettings.TryParseThreshold(text, out _));
    }
}
