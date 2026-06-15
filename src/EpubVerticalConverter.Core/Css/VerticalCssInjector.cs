using System.Xml.Linq;
using AngleSharp.Html.Parser;
using EpubVerticalConverter.Core.Convert;
using EpubVerticalConverter.Core.Epub;

namespace EpubVerticalConverter.Core.Css;

/// <summary>注入直排 vertical.css 並修改 OPF（spine rtl、primary-writing-mode、manifest）。</summary>
public sealed class VerticalCssInjector
{
    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";

    private static string Css(string fontFileName) =>
        $$"""
        html {
          -epub-writing-mode: vertical-rl;
          -webkit-writing-mode: vertical-rl;
          writing-mode: vertical-rl !important;
          -epub-text-orientation: mixed;
          -webkit-text-orientation: mixed;
          text-orientation: mixed;
          line-height: 1.7 !important;
          font-family: "EmbeddedTC", serif;
        }
        .tcy {
          -webkit-text-combine: horizontal;
          -epub-text-combine: horizontal;
          text-combine-upright: all;
        }
        img, svg { max-block-size: 100%; max-inline-size: 100%; height: auto; }
        @font-face { font-family: "EmbeddedTC"; src: url("{{fontFileName}}"); }
        """;

    public void Apply(EpubPackage pkg, string fontFileName)
    {
        var opfDir = Path.GetDirectoryName(pkg.OpfPath)!;

        // 1) 寫 vertical.css 並加入 manifest
        var cssPath = Path.Combine(opfDir, "vertical.css");
        File.WriteAllText(cssPath, Css(fontFileName));
        var manifest = pkg.OpfDoc.Descendants(Opf + "manifest").First();
        if (!manifest.Elements(Opf + "item").Any(i => i.Attribute("href")?.Value == "vertical.css"))
            manifest.Add(new XElement(Opf + "item",
                new XAttribute("id", "verticalcss"),
                new XAttribute("href", "vertical.css"),
                new XAttribute("media-type", "text/css")));

        // 2) spine page-progression-direction="rtl"
        pkg.OpfDoc.Descendants(Opf + "spine").First()
            .SetAttributeValue("page-progression-direction", "rtl");

        // 3) primary-writing-mode（EPUB3 property + Kindle 相容 name）
        var metadata = pkg.OpfDoc.Descendants(Opf + "metadata").First();
        metadata.Add(new XElement(Opf + "meta",
            new XAttribute("property", "primary-writing-mode"), "vertical-rl"));
        metadata.Add(new XElement(Opf + "meta",
            new XAttribute("name", "primary-writing-mode"),
            new XAttribute("content", "vertical-rl")));

        pkg.SaveOpf();

        // 4) 每個內文檔 head 末尾加 <link>（相對路徑）
        var parser = new HtmlParser();
        foreach (var docPath in pkg.ContentDocumentPaths)
        {
            var href = PathUtil.RelativeHref(docPath, cssPath);
            var doc = parser.ParseDocument(File.ReadAllText(docPath));
            var head = doc.Head!;
            var link = doc.CreateElement("link");
            link.SetAttribute("rel", "stylesheet");
            link.SetAttribute("type", "text/css");
            link.SetAttribute("href", href);
            head.AppendChild(link);
            File.WriteAllText(docPath, XhtmlSerializer.ToXhtml(doc));
        }
    }
}
