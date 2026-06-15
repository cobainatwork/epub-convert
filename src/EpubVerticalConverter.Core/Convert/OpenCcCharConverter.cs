using OpenCCSharp;

namespace EpubVerticalConverter.Core.Convert;

/// <summary>以 OpenCC 實作簡→繁轉換；同一實例可重複轉換，用畢 Dispose。</summary>
public sealed class OpenCcCharConverter : ICharConverter, IDisposable
{
    private readonly OpenCCConverter _occ = new();

    public OpenCcCharConverter(string configPath)
    {
        if (!_occ.Open(configPath))
            throw new InvalidOperationException(
                $"OpenCC 開啟失敗（檢查 x64 與 opencc-data 同層）：{_occ.Error()}");
    }

    public string Convert(string input)
    {
        if (string.IsNullOrEmpty(input)) return input;
        if (!_occ.Convert(input, out var output))
            throw new InvalidOperationException($"OpenCC 轉換失敗：{_occ.Error()}");
        return output;
    }

    public void Dispose() => _occ.Close();
}
