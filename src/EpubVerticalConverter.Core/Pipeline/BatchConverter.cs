using EpubVerticalConverter.Core.Convert;
using EpubVerticalConverter.Core.Mobi;

namespace EpubVerticalConverter.Core.Pipeline;

/// <summary>單一檔案的批次轉換結果。Outputs 是這本書實際留下的檔案；失敗時通常為空，但 EPUB 已寫出而 MOBI 沒做成時仍會列出 EPUB。</summary>
public sealed record BatchItemResult(string Input, bool Success, string? Error, IReadOnlyList<string> Outputs);

/// <summary>批次轉換多個來源檔（EPUB、TXT）：逐檔執行，單檔失敗不中斷其餘，並可同步寫入日誌檔。要 MOBI 卻沒有可用的 kindlegen.exe（缺檔或不是認得的版本）時，開跑前提示一次並改為輸出 EPUB。</summary>
public sealed class BatchConverter
{
    private readonly Toolset _tools;
    public BatchConverter(Toolset tools) => _tools = tools;

    /// <param name="outputDir">輸出目錄；null/空白＝輸出到各來源檔同目錄（預設）。</param>
    public IReadOnlyList<BatchItemResult> Run(
        IReadOnlyList<string> inputs,
        ConversionOptions opts,
        IProgress<string> progress,
        string? logFilePath = null,
        string? outputDir = null)
    {
        using var log = logFilePath is null ? null : CreateLog(logFilePath);
        void WriteLog(string message) => log?.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}");

        // 批次與內層管線的訊息都同時送往 UI 進度與日誌
        var report = new ForwardProgress(message =>
        {
            progress.Report(message);
            WriteLog(message);
        });

        // 要 MOBI 卻沒有可用的 kindlegen.exe：開跑前提示一次，整批改為輸出 EPUB，不讓每本書轉完才失敗
        var mobiUnavailableReason = opts.OutputMobi
            ? new MobiExporter(_tools.KindleGenExePath, _tools.KindleGenSha256).UnavailableReason()
            : null;
        var mobiSkipped = mobiUnavailableReason is not null;
        if (mobiSkipped)
            report.Report($"提示：{mobiUnavailableReason}。這次不產生 MOBI，改為輸出 EPUB。");
        var effectiveOpts = opts.WithMobiAvailability(mobiUnavailableReason is null);

        var results = new List<BatchItemResult>(inputs.Count);
        // 這一批已分配出去的 EPUB 路徑。Windows 檔名不分大小寫，比對也不分
        var claimedOutputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 輸出檔名用使用者選的規則轉換（簡體檔名轉繁體）。整批共用一個，第一次用到才開啟：開不了時那本書照常記為失敗
        ICharConverter? nameConverter = null;
        string ConvertName(string name) =>
            (nameConverter ??= ConversionPipeline.OpenConverter(_tools.OpenCcDataDir, opts.OpenCcConfig)).Convert(name);
        try
        {
            for (int i = 0; i < inputs.Count; i++)
            {
                report.Report($"[{i + 1}/{inputs.Count}] {Path.GetFileName(inputs[i])}");
                results.Add(ConvertOne(inputs[i], effectiveOpts, outputDir, claimedOutputs, ConvertName, report, logOnly: WriteLog));
            }
        }
        finally
        {
            (nameConverter as IDisposable)?.Dispose();
        }

        var succeeded = results.Count(r => r.Success);
        report.Report($"批次完成：成功 {succeeded} / {inputs.Count}" + (mobiSkipped ? "（未產生 MOBI，原因見開頭的提示）" : ""));
        return results;
    }

    /// <summary>轉換單一檔案；失敗時回報並回傳失敗結果，不擲例外（批次不因單檔中斷）。</summary>
    /// <param name="logOnly">只寫進日誌檔、不顯示在記錄區的技術細節。</param>
    private BatchItemResult ConvertOne(string input, ConversionOptions opts, string? outputDir, HashSet<string> claimedOutputs,
        Func<string, string> convertName, IProgress<string> report, Action<string> logOnly)
    {
        string? outEpub = null;
        try
        {
            outEpub = ClaimOutputEpubPath(input, opts, outputDir, claimedOutputs, convertName, report);
            var outputs = new ConversionPipeline(_tools).Run(input, outEpub, opts, report);
            report.Report("  ✓ 完成");
            return new BatchItemResult(input, true, null, outputs);
        }
        catch (Exception ex)
        {
            report.Report($"  ✗ 失敗：{ErrorText.ForUser(ex)}");
            logOnly($"  詳細原因：{ex}");
            var kept = (ex as PartialConversionException)?.KeptOutputs ?? [];
            // 什麼都沒留下就把檔名還回去，後面的書不必為了一本失敗的書改名
            if (kept.Count == 0 && outEpub is not null) claimedOutputs.Remove(outEpub);
            return new BatchItemResult(input, false, ex.Message, kept);
        }
    }

    /// <summary>
    /// 輸出 EPUB 的路徑（MOBI 跟著它命名）。同一批已有書用了這個檔名時，改用「名稱 (2)」「名稱 (3)」…，並在記錄區說明；
    /// 上一次轉換留下的同名舊檔則照舊覆寫。這是使用者 2026-12-20 決定的行為。
    /// </summary>
    private static string ClaimOutputEpubPath(string input, ConversionOptions opts, string? outputDir, HashSet<string> claimedOutputs,
        Func<string, string> convertName, IProgress<string> report)
    {
        var dir = string.IsNullOrWhiteSpace(outputDir)
            ? Path.GetDirectoryName(Path.GetFullPath(input))!
            : outputDir;
        Directory.CreateDirectory(dir);
        var name = convertName(Path.GetFileNameWithoutExtension(input));
        var suffix = opts.Vertical ? ".vertical.epub" : ".horizontal.epub";

        var path = Path.GetFullPath(Path.Combine(dir, name + suffix));
        for (var n = 2; !claimedOutputs.Add(path); n++)
            path = Path.GetFullPath(Path.Combine(dir, $"{name} ({n}){suffix}"));

        if (!Path.GetFileName(path).Equals(name + suffix, StringComparison.OrdinalIgnoreCase))
            report.Report($"  提示：同一批已有同名的輸出檔，這本改存為「{Path.GetFileName(path)}」。");
        return path;
    }

    private static StreamWriter CreateLog(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        return new StreamWriter(path, append: false) { AutoFlush = true };
    }

    private sealed class ForwardProgress(Action<string> sink) : IProgress<string>
    {
        public void Report(string value) => sink(value);
    }
}
