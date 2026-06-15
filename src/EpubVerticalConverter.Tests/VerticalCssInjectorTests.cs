using System.Xml.Linq;
using EpubVerticalConverter.Core.Css;
using EpubVerticalConverter.Core.Epub;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class VerticalCssInjectorTests
{
    [Fact]
    public void Sets_rtl_spine_primary_writing_mode_and_links_css()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        using var pkg = EpubPackage.Load(MinimalEpub.Create(dir));

        new VerticalCssInjector().Apply(pkg, fontFileName: "embedded.ttf");

        var opf = XDocument.Load(pkg.OpfPath);
        XNamespace o = "http://www.idpf.org/2007/opf";
        Assert.Equal("rtl", opf.Descendants(o + "spine").First().Attribute("page-progression-direction")?.Value);
        Assert.Contains(opf.Descendants(o + "meta"),
            m => m.Attribute("name")?.Value == "primary-writing-mode"
              && m.Attribute("content")?.Value == "vertical-rl");

        var html = File.ReadAllText(pkg.ContentDocumentPaths[0]);
        Assert.Contains("vertical.css", html);
        var css = File.ReadAllText(Path.Combine(Path.GetDirectoryName(pkg.OpfPath)!, "vertical.css"));
        Assert.Contains("writing-mode: vertical-rl", css);
        Assert.Contains("embedded.ttf", css);
    }
}
