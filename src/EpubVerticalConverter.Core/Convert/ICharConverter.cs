namespace EpubVerticalConverter.Core.Convert;

/// <summary>純文字的簡→繁轉換抽象。</summary>
public interface ICharConverter
{
    string Convert(string input);
}
