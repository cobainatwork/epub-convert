using System.Xml.Linq;
using AngleSharp.Html.Parser;
using EpubVerticalConverter.Core.Css;
using EpubVerticalConverter.Core.Epub;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class VerticalCssInjectorTests
{
    [Fact]
    public void WriteCssAndPatchOpf_sets_rtl_spine_meta_and_writes_css()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        using var pkg = EpubPackage.Load(MinimalEpub.Create(dir));

        new VerticalCssInjector().WriteCssAndPatchOpf(pkg, fontFileName: "embedded.ttf");

        var opf = XDocument.Load(pkg.OpfPath);
        XNamespace o = "http://www.idpf.org/2007/opf";
        Assert.Equal("rtl", opf.Descendants(o + "spine").First().Attribute("page-progression-direction")?.Value);
        Assert.Contains(opf.Descendants(o + "meta"),
            m => m.Attribute("name")?.Value == "primary-writing-mode"
              && m.Attribute("content")?.Value == "vertical-rl");
        Assert.Contains(opf.Descendants(o + "item"),
            i => i.Attribute("href")?.Value == VerticalCssInjector.CssFileName);

        var css = File.ReadAllText(Path.Combine(Path.GetDirectoryName(pkg.OpfPath)!, VerticalCssInjector.CssFileName));
        Assert.Contains("writing-mode: vertical-rl", css);
        Assert.Contains("embedded.ttf", css);
    }

    [Fact]
    public void InjectStylesheetLink_appends_stylesheet_link_to_head()
    {
        var doc = new HtmlParser().ParseDocument("<html><head><title>t</title></head><body><p>x</p></body></html>");

        VerticalCssInjector.InjectStylesheetLink(doc, "../vertical.css");

        var link = doc.Head!.QuerySelector("link");
        Assert.NotNull(link);
        Assert.Equal("stylesheet", link!.GetAttribute("rel"));
        Assert.Equal("../vertical.css", link.GetAttribute("href"));
    }
}
