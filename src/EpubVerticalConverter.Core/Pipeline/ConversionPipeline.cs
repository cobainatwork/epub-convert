using System.Xml.Linq;
using AngleSharp.Html.Parser;
using EpubVerticalConverter.Core.Convert;
using EpubVerticalConverter.Core.Css;
using EpubVerticalConverter.Core.Epub;
using EpubVerticalConverter.Core.Fonts;
using EpubVerticalConverter.Core.Mobi;

namespace EpubVerticalConverter.Core.Pipeline;

/// <summary>串接整個直排轉換流程。</summary>
public sealed class ConversionPipeline
{
    private readonly Toolset _tools;
    public ConversionPipeline(Toolset tools) => _tools = tools;

    public void Run(string inputEpub, string outputEpub, ConversionOptions opts, IProgress<string> progress)
    {
        if (!opts.OutputEpub && !opts.OutputMobi)
            throw new ArgumentException("至少須選取一種輸出格式（OutputEpub 或 OutputMobi）。");

        progress.Report("載入 EPUB…");
        using var pkg = EpubPackage.Load(inputEpub);

        // 以 opencc-data 目錄 + 選定設定檔名解析 OpenCC 設定
        var openCcDir = Path.GetDirectoryName(_tools.OpenCcConfigPath)!;
        using var conv = new OpenCcCharConverter(Path.Combine(openCcDir, opts.OpenCcConfig));
        var textConv = new TextConverter(conv);
        // 縱中橫僅在直排有意義
        var punct = new PunctuationNormalizer(opts.FullWidthPunctuation, opts.Vertical && opts.TcyDigits, opts.NormalizeQuotes);
        var parser = new HtmlParser();
        var usedChars = new HashSet<char>();

        // 轉換 OPF metadata：文字（書名、作者、出版者等）、file-as 排序鍵，並把語言設為 zh-TW
        XNamespace opfNs = "http://www.idpf.org/2007/opf";
        XNamespace dcNs = "http://purl.org/dc/elements/1.1/";
        var metadata = pkg.OpfDoc.Descendants(opfNs + "metadata").FirstOrDefault();
        if (metadata != null)
        {
            foreach (var t in metadata.DescendantNodes().OfType<XText>())
                t.Value = conv.Convert(t.Value);
            foreach (var attr in metadata.Descendants().Attributes()
                         .Where(a => a.Name.LocalName == "file-as"))
                attr.Value = conv.Convert(attr.Value);
            foreach (var lang in metadata.Elements(dcNs + "language"))
                lang.Value = "zh-TW";
        }

        // 轉換原書 CSS 內的中文（註解、content 值等）；此時尚未產生 vertical.css
        foreach (var css in Directory.EnumerateFiles(pkg.WorkDir, "*.css", SearchOption.AllDirectories))
            File.WriteAllText(css, conv.Convert(File.ReadAllText(css)));

        progress.Report("轉換內文…");
        foreach (var docPath in pkg.ContentDocumentPaths)
        {
            var converted = textConv.ConvertHtml(File.ReadAllText(docPath));
            var doc = parser.ParseDocument(converted);
            punct.Normalize(doc.Body!);
            var finalHtml = XhtmlSerializer.ToXhtml(doc);
            File.WriteAllText(docPath, finalHtml);
            foreach (var ch in doc.Body!.TextContent) usedChars.Add(ch);
        }

        // 轉換導覽檔（目錄）：NCX（EPUB2）走 XText、nav（EPUB3）走 XHTML 文字節點
        if (pkg.NcxPath != null)
        {
            progress.Report("轉換目錄…");
            var ncx = XDocument.Load(pkg.NcxPath);
            foreach (var t in ncx.DescendantNodes().OfType<XText>())
                t.Value = conv.Convert(t.Value);
            ncx.Save(pkg.NcxPath);
        }
        if (pkg.NavDocPath != null && !pkg.ContentDocumentPaths.Contains(pkg.NavDocPath))
        {
            File.WriteAllText(pkg.NavDocPath, textConv.ConvertHtml(File.ReadAllText(pkg.NavDocPath)));
        }

        // 直排專屬：嵌入子集字型 + 注入直排 CSS/OPF 方向。橫排則全部跳過（維持原書橫排）。
        if (opts.Vertical)
        {
            progress.Report("子集化字型…");
            var srcFont = opts.Font == FontChoice.Serif ? _tools.SerifFontPath : _tools.SansFontPath;
            var subset = new FontSubsetter(_tools.HbSubsetExePath).Subset(srcFont, usedChars);
            pkg.AddResource("embedded.ttf", subset, "font/ttf", "embeddedfont");
            pkg.SaveOpf();

            progress.Report("注入直排樣式…");
            new VerticalCssInjector().Apply(pkg, "embedded.ttf");
        }
        else
        {
            pkg.SaveOpf();   // 保存 metadata（繁體/語言）變更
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
}
