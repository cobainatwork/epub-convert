using System.Xml.Linq;
using AngleSharp.Html.Parser;
using EpubVerticalConverter.Core.Convert;
using EpubVerticalConverter.Core.Css;
using EpubVerticalConverter.Core.Epub;
using EpubVerticalConverter.Core.Fonts;
using EpubVerticalConverter.Core.Mobi;

namespace EpubVerticalConverter.Core.Pipeline;

/// <summary>串接整個直排轉換流程：載入 → 轉繁（內文/目錄/metadata/CSS）→（直排）嵌字型＋注入 CSS → 打包 →（選用）MOBI。</summary>
public sealed class ConversionPipeline
{
    private const string EmbeddedFontName = "embedded.ttf";

    private readonly Toolset _tools;
    public ConversionPipeline(Toolset tools) => _tools = tools;

    public void Run(string inputEpub, string outputEpub, ConversionOptions opts, IProgress<string> progress)
    {
        if (!opts.OutputEpub && !opts.OutputMobi)
            throw new ArgumentException("至少須選取一種輸出格式（OutputEpub 或 OutputMobi）。");

        progress.Report("載入 EPUB…");
        using var pkg = EpubPackage.Load(inputEpub);

        using var conv = OpenConverter(opts);
        var textConv = new TextConverter(conv);
        var punct = new PunctuationNormalizer(
            fullWidthPunctuation: opts.FullWidthPunctuation,
            tcyDigits: opts.Vertical && opts.TcyDigits,   // 縱中橫只在直排有意義
            normalizeQuotes: opts.NormalizeQuotes);

        progress.Report("轉換內文…");
        pkg.RewriteMetadata(conv.Convert, language: "zh-TW");
        ConvertStylesheets(pkg, conv);
        // 直排時，內文檔在同一輪解析中即注入 vertical.css 連結（避免事後重新解析）
        var usedChars = ConvertContentDocuments(pkg, textConv, punct, linkVerticalCss: opts.Vertical);

        progress.Report("轉換目錄…");
        ConvertNavigation(pkg, conv, textConv);

        if (opts.Vertical)
        {
            progress.Report("套用直排（子集化字型、注入樣式）…");
            EmbedFontAndApplyVerticalCss(pkg, opts, usedChars);
        }

        progress.Report("打包 EPUB…");
        pkg.Save(outputEpub);

        if (opts.OutputMobi)
        {
            progress.Report("產生 MOBI…");
            new MobiExporter(_tools.KindleGenExePath).Convert(outputEpub);
            if (!opts.OutputEpub)
                File.Delete(outputEpub);
        }
        progress.Report("完成。");
    }

    /// <summary>以 opencc-data 目錄 + 選定設定檔名開啟 OpenCC。</summary>
    private OpenCcCharConverter OpenConverter(ConversionOptions opts)
        => new(Path.Combine(_tools.OpenCcDataDir, opts.OpenCcConfig));

    /// <summary>就地轉換 XML 容器（NCX）內所有文字節點。</summary>
    private static void ConvertXmlText(XContainer container, ICharConverter conv)
    {
        foreach (var text in container.DescendantNodes().OfType<XText>())
            text.Value = conv.Convert(text.Value);
    }

    /// <summary>轉換原書 CSS 內的中文（註解、content 值等）。須在寫入 vertical.css 之前執行：首次轉換時它還不存在，重轉時既有的那份稍後會被覆寫。</summary>
    private static void ConvertStylesheets(EpubPackage pkg, ICharConverter conv)
    {
        foreach (var css in pkg.StylesheetPaths)
            File.WriteAllText(css, conv.Convert(File.ReadAllText(css)));
    }

    /// <summary>逐一轉換內文 XHTML（單次解析：簡轉繁＋標點正規化＋直排連結注入），回傳全書用到的字碼集合（供字型子集化）。</summary>
    private static HashSet<char> ConvertContentDocuments(EpubPackage pkg, TextConverter textConv, PunctuationNormalizer punct, bool linkVerticalCss)
    {
        var parser = new HtmlParser();
        var usedChars = new HashSet<char>();
        foreach (var docPath in pkg.ContentDocumentPaths)
        {
            var doc = parser.ParseDocument(File.ReadAllText(docPath));
            textConv.ConvertDocument(doc);
            punct.Normalize(doc.Body!);
            if (linkVerticalCss)
                VerticalCssInjector.InjectStylesheetLink(doc, pkg.HrefFrom(docPath, VerticalCssInjector.CssFileName));
            File.WriteAllText(docPath, XhtmlSerializer.ToXhtml(doc));
            foreach (var ch in doc.Body!.TextContent) usedChars.Add(ch);
        }
        return usedChars;
    }

    /// <summary>轉換導覽檔（目錄）：NCX（EPUB2）走 XText、nav（EPUB3，且不在 spine）走 XHTML 文字節點。</summary>
    private static void ConvertNavigation(EpubPackage pkg, ICharConverter conv, TextConverter textConv)
    {
        if (pkg.NcxPath is not null)
        {
            var ncx = XDocument.Load(pkg.NcxPath);
            ConvertXmlText(ncx, conv);
            ncx.Save(pkg.NcxPath);
        }
        if (pkg.NavDocPath is not null && !pkg.ContentDocumentPaths.Contains(pkg.NavDocPath))
            File.WriteAllText(pkg.NavDocPath, textConv.ConvertHtml(File.ReadAllText(pkg.NavDocPath)));
    }

    /// <summary>直排專屬：子集化所選字型並嵌入，注入直排 CSS 與 OPF 方向設定。</summary>
    private void EmbedFontAndApplyVerticalCss(EpubPackage pkg, ConversionOptions opts, HashSet<char> usedChars)
    {
        var srcFont = opts.Font == FontChoice.Serif ? _tools.SerifFontPath : _tools.SansFontPath;
        var subset = new FontSubsetter(_tools.HbSubsetExePath).Subset(srcFont, usedChars);
        pkg.SetResource(EmbeddedFontName, subset, "font/ttf", "embeddedfont");
        VerticalCssInjector.ApplyTo(pkg, EmbeddedFontName);
    }
}
