using System.Text.RegularExpressions;

namespace EpubVerticalConverter.Core.Pipeline;

/// <summary>
/// 把例外換成記錄區給人看的一行字。本程式自己寫的中文訊息照用（只取第一行）；
/// .NET 或系統的英文訊息換成白話說明，原文只寫進日誌檔。
/// </summary>
public static class ErrorText
{
    public static string ForUser(Exception ex) => ex switch
    {
        PartialConversionException p =>
            $"{ForUser(p.InnerException!)} 已產出的檔案仍保留：{string.Join("、", p.KeptOutputs.Select(Path.GetFileName))}",
        _ when HasHan(FirstLine(ex.Message)) => FirstLine(ex.Message),
        FileNotFoundException or DirectoryNotFoundException => "找不到這個檔案，可能已被移動或刪除。",
        UnauthorizedAccessException => "沒有權限讀寫這個位置。請換一個輸出資料夾，或確認檔案不是唯讀。",
        IOException => "檔案讀寫失敗，可能正被其他程式開著，或磁碟空間不足。關掉相關程式後再轉一次；詳細原因寫在日誌檔。",
        InvalidDataException => "檔案內容無法解讀，可能已損壞，或不是 EPUB／TXT。詳細原因寫在日誌檔。",
        _ => "發生未預期的錯誤，詳細原因寫在日誌檔。",
    };

    private static string FirstLine(string message) => message.Split('\n', 2)[0].TrimEnd('\r');

    // 中文訊息是本程式寫的（或已在地化的系統訊息），使用者看得懂。
    // .NET 的英文訊息把路徑放在單引號裡（Could not find file '…\書名.epub'），中文檔名不能算數，先拿掉
    private static bool HasHan(string s) =>
        Regex.Replace(s, "'[^']*'", "").Any(c => c is >= '\u4E00' and <= '\u9FFF');
}
