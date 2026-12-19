using EpubVerticalConverter.Core.Mobi;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class MobiExporterTests
{
    [Fact]
    public void Produces_mobi_from_epub()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var epub = MinimalEpub.Create(dir);
        var mobi = new MobiExporter(TestEnv.Tools().KindleGenExePath).Convert(epub);

        Assert.True(File.Exists(mobi));
        Assert.True(new FileInfo(mobi).Length > 0);
    }
}
