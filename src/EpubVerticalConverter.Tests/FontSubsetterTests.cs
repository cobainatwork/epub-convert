using System.Text;
using EpubVerticalConverter.Core.Fonts;
using Xunit;

public class FontSubsetterTests
{
    private static string HbSubset => Path.Combine(AppContext.BaseDirectory, "assets", "hb-subset", "hb-subset.exe");
    private static string Serif => Path.Combine(AppContext.BaseDirectory, "assets", "fonts", "NotoSerifCJKtc-Regular.ttf");

    [Fact]
    public void Subset_is_small_and_retains_vertical_tables()
    {
        var chars = new HashSet<char>("繁體中文「」。，2024".ToCharArray());
        var bytes = new FontSubsetter(HbSubset).Subset(Serif, chars);

        Assert.True(bytes.Length < 300_000, $"子集過大：{bytes.Length}");
        // TrueType（glyf）字型 magic 為 0x00010000；Kindle 才能算繪內嵌字型（CFF 不可靠）
        Assert.Equal(new byte[]{0x00,0x01,0x00,0x00}, bytes[..4]);

        var blob = Encoding.Latin1.GetString(bytes);
        foreach (var tag in new[] { "vert", "vmtx", "glyf" })
            Assert.Contains(tag, blob);
    }
}
