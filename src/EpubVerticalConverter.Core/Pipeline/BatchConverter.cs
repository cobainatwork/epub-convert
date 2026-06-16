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

        void Report(string m)
        {
            progress.Report(m);
            log?.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {m}");
        }

        // 內層管線訊息同步轉發到 UI 進度與日誌
        var inner = new ForwardProgress(Report);

        var results = new List<BatchItemResult>(inputs.Count);
        for (int i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            Report($"[{i + 1}/{inputs.Count}] {Path.GetFileName(input)}");
            try
            {
                var dir = string.IsNullOrWhiteSpace(outputDir)
                    ? Path.GetDirectoryName(Path.GetFullPath(input))!
                    : outputDir;
                Directory.CreateDirectory(dir);
                var suffix = opts.Vertical ? ".vertical" : ".horizontal";
                var outEpub = Path.Combine(dir, Path.GetFileNameWithoutExtension(input) + suffix + ".epub");
                new ConversionPipeline(_tools).Run(input, outEpub, opts, inner);
                results.Add(new BatchItemResult(input, true, null, opts.OutputEpub ? outEpub : null));
                Report("  ✓ 完成");
            }
            catch (Exception ex)
            {
                results.Add(new BatchItemResult(input, false, ex.Message, null));
                Report($"  ✗ 失敗：{ex.Message}");
            }
        }

        var ok = results.Count(r => r.Success);
        Report($"批次完成：成功 {ok} / {inputs.Count}");
        return results;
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
