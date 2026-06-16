using System.Diagnostics;
using System.Text;

namespace EpubVerticalConverter.Core.Fonts;

/// <summary>以 hb-subset.exe 子集化字型，保留直排版面特性。</summary>
public sealed class FontSubsetter
{
    private readonly string _hbSubsetExe;
    public FontSubsetter(string hbSubsetExePath) => _hbSubsetExe = hbSubsetExePath;

    /// <summary>回傳子集化後字型的位元組。chars 為全書使用到的字元集合。</summary>
    public byte[] Subset(string sourceFontPath, IReadOnlyCollection<char> chars)
    {
        if (!File.Exists(_hbSubsetExe))
            throw new FileNotFoundException($"找不到 hb-subset.exe：{_hbSubsetExe}");

        var textFile = Path.GetTempFileName();
        var outFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(textFile, new string(chars.ToArray()), new UTF8Encoding(false));

            var psi = new ProcessStartInfo(_hbSubsetExe)
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add(sourceFontPath);
            psi.ArgumentList.Add($"--text-file={textFile}");
            psi.ArgumentList.Add("--layout-features=*");
            psi.ArgumentList.Add($"--output-file={outFile}");

            using var p = Process.Start(psi)!;
            // 並行排空兩個輸出串流（即使只用 stderr，未讀的 stdout 緩衝滿也會卡住子行程）
            var stdoutTask = p.StandardOutput.ReadToEndAsync();
            var stderrTask = p.StandardError.ReadToEndAsync();
            p.WaitForExit();
            _ = stdoutTask.GetAwaiter().GetResult();
            var stderr = stderrTask.GetAwaiter().GetResult();
            if (p.ExitCode != 0)
                throw new InvalidOperationException($"hb-subset 失敗（exit {p.ExitCode}）：{stderr}");

            return File.ReadAllBytes(outFile);
        }
        finally
        {
            File.Delete(textFile);
            File.Delete(outFile);
        }
    }
}
