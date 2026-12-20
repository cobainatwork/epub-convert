using System.Windows;
using System.Windows.Controls;

namespace EpubVerticalConverter.App;

/// <summary>改標題的輸入框（章節編修規格 §4.5）：預設填入目前標題，不可空白。</summary>
public partial class RenameDialog : Window
{
    public RenameDialog(string currentTitle)
    {
        InitializeComponent();
        TitleBox.Text = currentTitle;
        TitleBox.SelectAll();
    }

    public string NewTitle => TitleBox.Text.Trim();

    private void OnTitleChanged(object s, TextChangedEventArgs e)
    {
        var blank = NewTitle.Length == 0;
        OkButton.IsEnabled = !blank;
        BlankError.Visibility = blank ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnOk(object s, RoutedEventArgs e) => DialogResult = true;
}
