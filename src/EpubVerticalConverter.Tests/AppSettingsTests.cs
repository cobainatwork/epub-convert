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
