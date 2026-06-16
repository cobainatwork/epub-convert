using System.Xml.Linq;
using AngleSharp.Dom;
using EpubVerticalConverter.Core.Epub;

namespace EpubVerticalConverter.Core.Css;

/// <summary>產生直排 vertical.css 並修改 OPF（spine rtl、primary-writing-mode、manifest）；另提供把樣式連結注入內文檔的方法。</summary>
public sealed class VerticalCssInjector
{
    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";

    /// <summary>vertical.css 於 OPF 目錄下的檔名（亦即其 manifest href）。</summary>
    public const string CssFileName = "vertical.css";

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

    /// <summary>寫出 vertical.css 並加入 manifest，設定 spine rtl 與 primary-writing-mode，最後保存 OPF。</summary>
    public void WriteCssAndPatchOpf(EpubPackage pkg, string fontFileName)
    {
        var opfDir = Path.GetDirectoryName(pkg.OpfPath)!;

        // 1) 寫 vertical.css 並加入 manifest
        File.WriteAllText(Path.Combine(opfDir, CssFileName), Css(fontFileName));
        var manifest = pkg.OpfDoc.Descendants(Opf + "manifest").First();
        if (!manifest.Elements(Opf + "item").Any(i => i.Attribute("href")?.Value == CssFileName))
            manifest.Add(new XElement(Opf + "item",
                new XAttribute("id", "verticalcss"),
                new XAttribute("href", CssFileName),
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
    }

    /// <summary>在已解析內文檔的 head 末尾加入指向 vertical.css 的樣式連結（cssHref 為相對路徑）。</summary>
    public static void InjectStylesheetLink(IDocument doc, string cssHref)
    {
        var link = doc.CreateElement("link");
        link.SetAttribute("rel", "stylesheet");
        link.SetAttribute("type", "text/css");
        link.SetAttribute("href", cssHref);
        doc.Head!.AppendChild(link);
    }
}
