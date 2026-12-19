using EpubVerticalConverter.Core.Convert;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class OpenCcCharConverterTests
{
    private static string ConfigPath(string config) =>
        Path.Combine(TestEnv.Tools().OpenCcDataDir, config);

    [Fact]
    public void Converts_simplified_to_taiwan_traditional()
    {
        using var conv = new OpenCcCharConverter(ConfigPath("s2twp_jieba.json"));
        Assert.Equal("簡體軟體", conv.Convert("简体软件"));
    }

    // UI 下拉選單提供的五種規則（MainWindow.xaml 的 Tag）。
    // 引擎與詞庫版本不一致時，個別設定檔會直接開啟失敗（例：1.3.1 引擎開不了 1.4.2 的 s2t.json）。
    [Theory]
    [InlineData("s2twp_jieba.json")]
    [InlineData("s2twp.json")]
    [InlineData("s2tw.json")]
    [InlineData("s2t.json")]
    [InlineData("s2hk.json")]
    public void Opens_every_rule_offered_in_the_ui(string config)
    {
        using var conv = new OpenCcCharConverter(ConfigPath(config));
        Assert.Equal("簡體", conv.Convert("简体"));
    }
}
