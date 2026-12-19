using System.Text;
using EpubVerticalConverter.Core.Fonts;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class FontSubsetterTests
{
    [Fact]
    public void Subset_is_small_and_retains_vertical_tables()
    {
        var tools = TestEnv.Tools();
        var chars = new HashSet<char>("繁體中文「」。，2024".ToCharArray());
        var bytes = new FontSubsetter(tools.HbSubsetExePath).Subset(tools.SerifFontPath, chars);

        Assert.True(bytes.Length < 300_000, $"子集過大：{bytes.Length}");
        // TrueType（glyf）字型 magic 為 0x00010000；Kindle 才能算繪內嵌字型（CFF 不可靠）
        Assert.Equal(new byte[]{0x00,0x01,0x00,0x00}, bytes[..4]);

        var blob = Encoding.Latin1.GetString(bytes);
        foreach (var tag in new[] { "vert", "vmtx", "glyf" })
            Assert.Contains(tag, blob);
    }
}
