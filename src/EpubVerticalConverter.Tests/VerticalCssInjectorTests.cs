using System.IO.Compression;
using System.Xml.Linq;
using AngleSharp.Html.Parser;
using EpubVerticalConverter.Core.Css;
using EpubVerticalConverter.Core.Epub;
using EpubVerticalConverter.Tests.TestData;
using Xunit;

public class VerticalCssInjectorTests
{
    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";

    [Fact]
    public void ApplyTo_adds_stylesheet_and_declares_vertical_right_to_left()
    {
        using var zip = MinimalEpub.SaveAfter(pkg => VerticalCssInjector.ApplyTo(pkg, fontFileName: "embedded.ttf"));

        var opf = XDocument.Parse(MinimalEpub.ReadEntry(zip, "content.opf"));
        Assert.Equal("rtl", opf.Descendants(Opf + "spine").First().Attribute("page-progression-direction")?.Value);
        Assert.Single(opf.Descendants(Opf + "meta"),
            m => m.Attribute("name")?.Value == "primary-writing-mode" && m.Attribute("content")?.Value == "vertical-rl");
        Assert.Single(opf.Descendants(Opf + "meta"),
            m => m.Attribute("property")?.Value == "primary-writing-mode" && m.Value == "vertical-rl");
        Assert.Single(opf.Descendants(Opf + "item"), i => i.Attribute("href")?.Value == VerticalCssInjector.CssFileName);

        var css = MinimalEpub.ReadEntry(zip, VerticalCssInjector.CssFileName);
        Assert.Contains("writing-mode: vertical-rl", css);
        Assert.Contains("embedded.ttf", css);
    }

    [Fact]
    public void ApplyTo_twice_gives_the_same_book_as_once()
    {
        using var once = MinimalEpub.SaveAfter(pkg => VerticalCssInjector.ApplyTo(pkg, "embedded.ttf"));
        using var twice = MinimalEpub.SaveAfter(pkg =>
        {
            VerticalCssInjector.ApplyTo(pkg, "embedded.ttf");
            VerticalCssInjector.ApplyTo(pkg, "embedded.ttf");
        });

        Assert.Equal(MinimalEpub.ReadEntry(once, "content.opf"), MinimalEpub.ReadEntry(twice, "content.opf"));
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

    [Fact]
    public void InjectStylesheetLink_twice_leaves_a_single_link()
    {
        var doc = new HtmlParser().ParseDocument(
            "<html><head><link rel=\"stylesheet\" href=\"book.css\"></head><body><p>x</p></body></html>");

        VerticalCssInjector.InjectStylesheetLink(doc, "../vertical.css");
        VerticalCssInjector.InjectStylesheetLink(doc, "../vertical.css");

        var hrefs = doc.Head!.QuerySelectorAll("link").Select(l => l.GetAttribute("href"));
        Assert.Equal(new[] { "book.css", "../vertical.css" }, hrefs);   // 原書自己的樣式連結不受影響
    }
}
