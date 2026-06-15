using EpubVerticalConverter.Core.Convert;
using Xunit;

public class OpenCcCharConverterTests
{
    private static string ConfigPath =>
        Path.Combine(AppContext.BaseDirectory, "opencc-data", "s2twp_jieba.json");

    [Fact]
    public void Converts_simplified_to_taiwan_traditional()
    {
        using var conv = new OpenCcCharConverter(ConfigPath);
        Assert.Equal("簡體軟體", conv.Convert("简体软件"));
    }
}
