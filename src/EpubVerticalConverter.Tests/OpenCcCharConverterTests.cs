using EpubVerticalConverter.Core.Convert;
using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class OpenCcCharConverterTests
{
    [Fact]
    public void Converts_simplified_to_taiwan_traditional()
    {
        var config = Path.Combine(TestEnv.Tools().OpenCcDataDir, ConversionRule.Default.OpenCcConfig);
        using var conv = new OpenCcCharConverter(config);
        Assert.Equal("簡體軟體", conv.Convert("简体软件"));
    }
}
