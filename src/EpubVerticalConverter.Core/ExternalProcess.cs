using System.Diagnostics;

namespace EpubVerticalConverter.Core;

internal sealed record ProcessResult(int ExitCode, string StdOut, string StdErr);

/// <summary>執行外部命令列工具並收集輸出。</summary>
internal static class ExternalProcess
{
    /// <summary>執行並等待結束。不依 exit code 擲例外：成功與否由呼叫端判斷（各工具的慣例不同）。</summary>
    public static ProcessResult Run(string exePath, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(exePath)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)!;
        // 並行排空兩個輸出串流：任一個緩衝滿而沒人讀，子行程就會卡住，形成死鎖
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return new ProcessResult(
            process.ExitCode,
            stdoutTask.GetAwaiter().GetResult(),
            stderrTask.GetAwaiter().GetResult());
    }
}
