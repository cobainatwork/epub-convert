namespace EpubVerticalConverter.Core.Convert;

/// <summary>「不轉換（已是繁體）」規則用：文字原樣輸出，不開啟 OpenCC。</summary>
public sealed class NoCharConversion : ICharConverter
{
    public static NoCharConversion Instance { get; } = new();

    private NoCharConversion() { }

    public string Convert(string input) => input;
}
