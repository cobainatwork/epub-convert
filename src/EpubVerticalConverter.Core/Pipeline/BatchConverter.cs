namespace EpubVerticalConverter.Core.Pipeline;

/// <summary>單一檔案的批次轉換結果。</summary>
public sealed record BatchItemResult(string Input, bool Success, string? Error, string? OutputEpub);

/// <summary>批次轉換多個 EPUB：逐檔執行，單檔失敗不中斷其餘，並可同步寫入日誌檔。</summary>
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

        // 批次與內層管線的訊息都同時送往 UI 進度與日誌
        var report = new ForwardProgress(message =>
        {
            progress.Report(message);
            log?.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}");
        });

        var results = new List<BatchItemResult>(inputs.Count);
        for (int i = 0; i < inputs.Count; i++)
        {
            report.Report($"[{i + 1}/{inputs.Count}] {Path.GetFileName(inputs[i])}");
            results.Add(ConvertOne(inputs[i], opts, outputDir, report));
        }

        var succeeded = results.Count(r => r.Success);
        report.Report($"批次完成：成功 {succeeded} / {inputs.Count}");
        return results;
    }

    /// <summary>轉換單一檔案；失敗時回報並回傳失敗結果，不擲例外（批次不因單檔中斷）。</summary>
    private BatchItemResult ConvertOne(string input, ConversionOptions opts, string? outputDir, IProgress<string> report)
    {
        try
        {
            var outEpub = PrepareOutputEpubPath(input, opts, outputDir);
            new ConversionPipeline(_tools).Run(input, outEpub, opts, report);
            report.Report("  ✓ 完成");
            return new BatchItemResult(input, true, null, opts.OutputEpub ? outEpub : null);
        }
        catch (Exception ex)
        {
            report.Report($"  ✗ 失敗：{ex.Message}");
            return new BatchItemResult(input, false, ex.Message, null);
        }
    }

    private static string PrepareOutputEpubPath(string input, ConversionOptions opts, string? outputDir)
    {
        var dir = string.IsNullOrWhiteSpace(outputDir)
            ? Path.GetDirectoryName(Path.GetFullPath(input))!
            : outputDir;
        Directory.CreateDirectory(dir);
        var suffix = opts.Vertical ? ".vertical" : ".horizontal";
        return Path.Combine(dir, Path.GetFileNameWithoutExtension(input) + suffix + ".epub");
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
