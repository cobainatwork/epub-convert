using EpubVerticalConverter.Core.Mobi;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class MobiExporterTests
{
    private static string KindleGen()
    {
        // bin\Debug\net10.0 → 專案根（上溯 5 層）
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        return Path.Combine(root, "kindlegen.exe");
    }

    [Fact]
    public void Produces_mobi_from_epub()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir);
        var mobi = new MobiExporter(KindleGen()).Convert(epub);

        Assert.True(File.Exists(mobi));
        Assert.True(new FileInfo(mobi).Length > 0);
    }
}
