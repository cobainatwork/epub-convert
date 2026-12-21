using System.Text;
using System.Xml.Linq;
using EpubVerticalConverter.Core.Convert;
using EpubVerticalConverter.Core.Css;
using EpubVerticalConverter.Core.Epub;
using EpubVerticalConverter.Core.Fonts;
using EpubVerticalConverter.Core.Mobi;
using EpubVerticalConverter.Core.Txt;

namespace EpubVerticalConverter.Core.Pipeline;

/// <summary>轉換沒有全部完成，但已有檔案留下（例如 EPUB 已寫出、MOBI 沒做成）。</summary>
public sealed class PartialConversionException(Exception cause, IReadOnlyList<string> keptOutputs)
    : Exception($"{cause.Message}\n已產出的檔案仍保留：{string.Join("、", keptOutputs.Select(Path.GetFileName))}", cause)
{
    public IReadOnlyList<string> KeptOutputs { get; } = keptOutputs;
}

/// <summary>串接整個直排轉換流程：載入 → 轉繁（內文/目錄/metadata/CSS）→（直排）嵌字型＋注入 CSS → 打包 →（選用）MOBI。</summary>
public sealed class ConversionPipeline
{
    private const string EmbeddedFontName = "embedded.ttf";

    private readonly Toolset _tools;
    public ConversionPipeline(Toolset tools) => _tools = tools;

    /// <summary>回傳這次實際留下的檔案（EPUB、MOBI）。MOBI 沒做成而 EPUB 已留下時擲 <see cref="PartialConversionException"/>。</summary>
    /// <param name="input">來源檔：EPUB，或副檔名為 .txt（不分大小寫）的 TXT。</param>
    public IReadOnlyList<string> Run(string input, string outputEpub, ConversionOptions opts, IProgress<string> progress)
    {
        if (!opts.HasOutput)
            throw new ArgumentException("至少須選取一種輸出格式（OutputEpub 或 OutputMobi）。");

        using var pkg = OpenSource(input, opts.ShortChapterThreshold, progress);

        var conv = OpenConverter(_tools.OpenCcDataDir, EffectiveOpenCcConfig(pkg, opts.OpenCcConfig, progress));
        using var _ = conv as IDisposable;
        var textConv = new TextConverter(conv);
        var punct = new PunctuationNormalizer(
            fullWidthPunctuation: opts.FullWidthPunctuation,
            tcyDigits: opts.AppliesTcyDigits,
            normalizeQuotes: opts.NormalizeQuotes,
            uprightAlphanumerics: opts.AppliesUprightAlphanumerics);

        progress.Report("轉換內文…");
        pkg.RewriteMetadata(conv.Convert, language: "zh-TW");
        ConvertStylesheets(pkg, conv);
        // 直排時，內文檔在同一輪解析中即注入 vertical.css 連結（避免事後重新解析）
        var usedRunes = ConvertContentDocuments(pkg, textConv, punct, linkVerticalCss: opts.Vertical);

        progress.Report("轉換目錄…");
        ConvertNavigation(pkg, conv, textConv);

        if (opts.Vertical)
        {
            progress.Report("套用直排（子集化字型、注入樣式）…");
            EmbedFontAndApplyVerticalCss(pkg, opts, usedRunes);
        }

        progress.Report("打包 EPUB…");
        pkg.Save(outputEpub);

        var outputs = new List<string>();
        if (opts.OutputEpub) outputs.Add(outputEpub);
        if (opts.OutputMobi)
        {
            progress.Report("產生 MOBI…");
            try
            {
                outputs.Add(ExportMobi(outputEpub, keepEpub: opts.OutputEpub));
            }
            catch (Exception ex) when (outputs.Count > 0)
            {
                throw new PartialConversionException(ex, outputs);
            }
        }
        progress.Report("完成。");
        return outputs;
    }

    /// <summary>把來源檔放進暫存工作目錄：EPUB 解壓縮，TXT 切章後直接寫出書的檔案。</summary>
    private static EpubPackage OpenSource(string input, int shortChapterThreshold, IProgress<string> progress)
    {
        if (!TxtBook.IsTxt(input))
        {
            progress.Report("載入 EPUB…");
            return EpubPackage.Load(input);
        }

        progress.Report("讀取 TXT…");
        var book = TxtBook.Load(input);
        progress.Report(book.SplitSummary(shortChapterThreshold));
        foreach (var line in book.EditSummary()) progress.Report(line);
        var cover = TxtCover.Find(input, progress);
        return EpubPackage.Create(workDir => TxtEpubWriter.WriteTo(workDir, book, cover));
    }

    /// <summary>由剛打包好的 EPUB 產生 MOBI。沒要求輸出 EPUB 時它只是中繼檔，不論 MOBI 成敗都刪除。</summary>
    private string ExportMobi(string epub, bool keepEpub)
    {
        try
        {
            return new MobiExporter(_tools.KindleGenExePath, _tools.KindleGenSha256).Convert(epub);
        }
        finally
        {
            if (!keepEpub) File.Delete(epub);
        }
    }

    /// <summary>
    /// 這本書實際要用的設定檔名：原文判斷為繁體時改為不轉換（null），整本書（內文、目錄、metadata、CSS）都套用。
    /// 使用者選了不轉換就不判斷。判斷在開啟轉換器之前，繁體書不必載入使用者選的轉換規則的字表（例如 jieba 詞庫）。
    /// </summary>
    private string? EffectiveOpenCcConfig(EpubPackage pkg, string? selectedConfig, IProgress<string> progress)
    {
        if (selectedConfig is null || !TraditionalSourceDetector.IsTraditional(pkg.ContentDocumentPaths, _tools.OpenCcDataDir))
            return selectedConfig;
        progress.Report("  原文判斷為繁體，不做簡轉繁（標點與直排照常）。");
        return null;
    }

    /// <summary>以 opencc-data 目錄 + 選定設定檔名開啟 OpenCC；設定檔名為 null（不轉換規則）時文字原樣輸出。回傳值若可 Dispose，呼叫端用畢須 Dispose。</summary>
    internal static ICharConverter OpenConverter(string openCcDataDir, string? openCcConfig)
        => openCcConfig is null
            ? NoCharConversion.Instance
            : new OpenCcCharConverter(Path.Combine(openCcDataDir, openCcConfig));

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

    /// <summary>逐一轉換內文 XHTML（單次解析：簡轉繁＋標點正規化＋直排連結注入），回傳全書用到的字（供字型子集化）。</summary>
    private static HashSet<Rune> ConvertContentDocuments(EpubPackage pkg, TextConverter textConv, PunctuationNormalizer punct, bool linkVerticalCss)
    {
        var usedRunes = new HashSet<Rune>();
        foreach (var docPath in pkg.ContentDocumentPaths)
        {
            var doc = XhtmlSerializer.Parse(File.ReadAllText(docPath));
            textConv.ConvertDocument(doc);
            punct.Normalize(doc.Body!);
            if (linkVerticalCss)
                VerticalCssInjector.InjectStylesheetLink(doc, pkg.HrefFrom(docPath, VerticalCssInjector.CssFileName));
            File.WriteAllText(docPath, XhtmlSerializer.ToXhtml(doc));
            usedRunes.UnionWith(doc.Body!.TextContent.EnumerateRunes());
        }
        return usedRunes;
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
    private void EmbedFontAndApplyVerticalCss(EpubPackage pkg, ConversionOptions opts, HashSet<Rune> usedRunes)
    {
        var srcFont = opts.Font == FontChoice.Serif ? _tools.SerifFontPath : _tools.SansFontPath;
        var subset = new FontSubsetter(_tools.HbSubsetExePath).Subset(srcFont, usedRunes);
        pkg.SetResource(EmbeddedFontName, subset, "font/ttf", "embeddedfont");
        VerticalCssInjector.ApplyTo(pkg, EmbeddedFontName);
    }
}
