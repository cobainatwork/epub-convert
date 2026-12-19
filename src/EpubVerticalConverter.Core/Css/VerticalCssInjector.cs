using System.Text;
using AngleSharp.Dom;
using EpubVerticalConverter.Core.Epub;

namespace EpubVerticalConverter.Core.Css;

/// <summary>直排樣式：vertical.css 的內容、把它套用到一本書，以及把樣式連結注入內文檔。</summary>
public static class VerticalCssInjector
{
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

    /// <summary>把 vertical.css 放進書裡並宣告全書直排。對已套用過的書重複執行，結果相同。</summary>
    public static void ApplyTo(EpubPackage pkg, string fontFileName)
    {
        pkg.SetResource(CssFileName, new UTF8Encoding(false).GetBytes(Css(fontFileName)), "text/css", "verticalcss");
        pkg.DeclareVerticalRightToLeft();
    }

    /// <summary>讓內文檔的 head 末尾有「恰好一條」指向 vertical.css 的樣式連結（cssHref 為相對路徑）。</summary>
    public static void InjectStylesheetLink(IDocument doc, string cssHref)
    {
        // 先移除既有的同一條連結：已轉換過的書再轉一次時不會越疊越多
        foreach (var existing in doc.Head!.QuerySelectorAll("link").Where(l => l.GetAttribute("href") == cssHref).ToList())
            existing.Remove();

        var link = doc.CreateElement("link");
        link.SetAttribute("rel", "stylesheet");
        link.SetAttribute("type", "text/css");
        link.SetAttribute("href", cssHref);
        doc.Head!.AppendChild(link);
    }
}
