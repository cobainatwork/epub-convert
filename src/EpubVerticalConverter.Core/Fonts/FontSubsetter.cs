using System.Text;

namespace EpubVerticalConverter.Core.Fonts;

/// <summary>以 hb-subset.exe 子集化字型，保留直排版面特性。</summary>
public sealed class FontSubsetter
{
    private readonly string _hbSubsetExe;
    public FontSubsetter(string hbSubsetExePath) => _hbSubsetExe = hbSubsetExePath;

    /// <summary>回傳子集化後字型的位元組。usedRunes 為全書使用到的字（以碼位為單位，BMP 以外的罕用字才不會被拆成兩半）。</summary>
    public byte[] Subset(string sourceFontPath, IReadOnlyCollection<Rune> usedRunes)
    {
        if (!File.Exists(_hbSubsetExe))
            throw new FileNotFoundException($"找不到 hb-subset.exe：{_hbSubsetExe}");

        var textFile = Path.GetTempFileName();
        var outFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(textFile, string.Concat(usedRunes), new UTF8Encoding(false));

            var result = ExternalProcess.Run(_hbSubsetExe,
                sourceFontPath,
                $"--text-file={textFile}",
                "--layout-features=*",
                $"--output-file={outFile}");
            if (result.ExitCode != 0)
                throw new InvalidOperationException($"hb-subset 失敗（exit {result.ExitCode}）：{result.StdErr}");

            return File.ReadAllBytes(outFile);
        }
        finally
        {
            File.Delete(textFile);
            File.Delete(outFile);
        }
    }
}
