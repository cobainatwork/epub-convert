using EpubVerticalConverter.Core.Mobi;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class MobiExporterTests
{
    private static string NewEpub() => MinimalEpub.Create(Directory.CreateTempSubdirectory().FullName);

    [Fact]
    public void Produces_mobi_from_epub_with_the_known_kindlegen()
    {
        // 同時釘住：測試機上的 kindlegen.exe 就是程式認得的那個版本
        var exporter = new MobiExporter(TestEnv.Tools().KindleGenExePath, MobiExporter.KnownKindleGenSha256);

        Assert.Null(exporter.UnavailableReason());
        var mobi = exporter.Convert(NewEpub());

        Assert.True(File.Exists(mobi));
        Assert.True(new FileInfo(mobi).Length > 0);
    }

    [Fact]
    public void Never_runs_an_executable_that_is_not_the_known_kindlegen()
    {
        var epub = NewEpub();
        var exporter = new MobiExporter(TestEnv.NotKindlegenExePath, MobiExporter.KnownKindleGenSha256);

        var refusal = Assert.Throws<InvalidOperationException>(() => exporter.Convert(epub));

        // 被拒絕的訊息帶著預期的雜湊；若它真的被執行了，訊息會是「kindlegen 未產生 MOBI」
        Assert.Contains(MobiExporter.KnownKindleGenSha256, refusal.Message);
        Assert.DoesNotContain("未產生 MOBI", refusal.Message);
        Assert.Contains("不執行", exporter.UnavailableReason());
    }

    [Fact]
    public void Reports_a_missing_kindlegen()
    {
        var exporter = new MobiExporter(Path.Combine(Path.GetTempPath(), "not-installed.exe"), MobiExporter.KnownKindleGenSha256);

        Assert.Contains("找不到 kindlegen.exe", exporter.UnavailableReason());
        Assert.Throws<InvalidOperationException>(() => exporter.Convert(NewEpub()));
    }
}
