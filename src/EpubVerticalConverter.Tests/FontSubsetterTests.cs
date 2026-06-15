using System.Text;
using EpubVerticalConverter.Core.Fonts;
using Xunit;

public class FontSubsetterTests
{
    private static string HbSubset => Path.Combine(AppContext.BaseDirectory, "assets", "hb-subset", "hb-subset.exe");
    private static string Serif => Path.Combine(AppContext.BaseDirectory, "assets", "fonts", "NotoSerifCJKtc-Regular.otf");

    [Fact]
    public void Subset_is_small_and_retains_vertical_tables()
    {
        var chars = new HashSet<char>("繁體中文「」。，2024".ToCharArray());
        var bytes = new FontSubsetter(HbSubset).Subset(Serif, chars);

        Assert.True(bytes.Length < 200_000, $"子集過大：{bytes.Length}");
        Assert.Equal(new byte[]{0x4F,0x54,0x54,0x4F}, bytes[..4]); // OTTO

        var blob = Encoding.Latin1.GetString(bytes);
        foreach (var tag in new[] { "vert", "vmtx", "VORG" })
            Assert.Contains(tag, blob);
    }
}
