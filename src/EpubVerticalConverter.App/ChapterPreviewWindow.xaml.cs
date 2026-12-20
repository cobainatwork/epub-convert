using System.IO;
using System.Windows;
using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Core.Txt;

namespace EpubVerticalConverter.App;

/// <summary>章節預覽（規格 §2.3）：每次開啟都在背景重新讀取 TXT，列出會被切成的卷、章與疑似標題。</summary>
public partial class ChapterPreviewWindow : Window
{
    private readonly string _txtPath;

    public ChapterPreviewWindow(string txtPath)
    {
        InitializeComponent();
        _txtPath = txtPath;
        Title = $"章節預覽：{Path.GetFileName(txtPath)}";
    }

    private async void OnLoaded(object s, RoutedEventArgs e)
    {
        try
        {
            var preview = await Task.Run(() => TxtPreview.Load(_txtPath, AppSettings.Load(AppSettings.DefaultPath).ShortChapterThreshold));
            Summary.Text = preview.Summary;
            ChapterList.ItemsSource = preview.Rows;
            SuspectList.ItemsSource = preview.Suspects;
            Lists.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            // 讀不到檔案、編碼無法判斷、空檔、超過上限：與轉換時記錄區顯示的訊息相同，不顯示清單
            Summary.Text = ex.Message;
        }
    }
}
