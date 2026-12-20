using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Core.Txt;

namespace EpubVerticalConverter.App;

/// <summary>
/// 章節預覽與編修（章節編修規格 §4）：每次開啟都在背景重新讀取 TXT。分組、篩選、搜尋與內容由
/// <see cref="TxtPreviewBrowser"/> 決定，這裡只負責顯示與操作。
/// </summary>
public partial class ChapterPreviewWindow : Window
{
    /// <summary>左側的一項：簡介（<see cref="Group"/> 為 -1）或一組。</summary>
    private sealed record NavItem(string Name, string Detail, int Group, bool Dimmed);

    private const int IntroductionItem = -1;

    private readonly string _txtPath;
    private TxtPreviewBrowser? _browser;
    private PreviewListing? _listing;
    private PreviewFilter _filter = PreviewFilter.All;
    private int _group;
    private int _threshold;
    private int _savedThreshold;
    private bool _refreshingGroups;

    public ChapterPreviewWindow(string txtPath)
    {
        InitializeComponent();
        _txtPath = txtPath;
    }

    private async void OnLoaded(object s, RoutedEventArgs e)
    {
        _threshold = _savedThreshold = AppSettings.Load(AppSettings.DefaultPath).ShortChapterThreshold;
        try
        {
            _browser = await Task.Run(() => TxtPreviewBrowser.Load(_txtPath, _threshold));
        }
        catch (Exception ex)
        {
            // 讀不到檔案、編碼無法判斷、空檔、超過上限：與轉換時記錄區顯示的訊息相同，不顯示清單
            Summary.Text = ex.Message;
            return;
        }

        Summary.Text = _browser.Summary;
        LevelText.Text = _browser.LevelText ?? "";
        LevelText.Visibility = _browser.LevelText is null ? Visibility.Collapsed : Visibility.Visible;
        ThresholdBox.Text = _threshold.ToString(CultureInfo.InvariantCulture);
        Threshold.Visibility = Filters.Visibility = Body.Visibility = Visibility.Visible;
        // 開啟時預設選第一組，不是「簡介」
        _group = 0;
        Refresh();
    }

    /// <summary>依目前的篩選、搜尋與所選分組重新列出清單、分組與篩選鈕的數量。</summary>
    private void Refresh()
    {
        if (_browser is null) return;
        RefreshList();
        RefreshFilterButtons();
        RefreshGroups(IsGrouped);
        if (IsGrouped) ScrollToGroup();
    }

    private bool IsGrouped => _filter != PreviewFilter.All || SearchBox.Text.Trim().Length > 0;

    /// <summary>只重列右側清單：「全部」時點左側一組用，左側分組不重建，捲動位置與焦點才不會跑掉。</summary>
    private void RefreshList()
    {
        _listing = _browser!.List(_filter, SearchBox.Text, Math.Max(_group, 0));
        // 同一份 GridView：重新指定不會重設使用者拉過的欄寬
        ChapterList.View = (ViewBase)FindResource(_filter == PreviewFilter.Suspect ? "SuspectColumns" : "ChapterColumns");
        ShowList(_group != IntroductionItem || IsGrouped);
        ChapterList.ItemsSource = _listing.Items;
    }

    private void RefreshFilterButtons()
    {
        foreach (var (button, filter, name) in new[]
        {
            (FilterAll, PreviewFilter.All, "全部"), (FilterTooShort, PreviewFilter.TooShort, "過短"),
            (FilterDuplicate, PreviewFilter.Duplicate, "編號重複"), (FilterSuspect, PreviewFilter.Suspect, "疑似標題"),
        })
        {
            var count = _browser!.CountOf(filter);
            button.Content = $"{name} {count:N0}";
            // 數量為 0 時灰色，但仍可按
            button.Foreground = BrushOf(count == 0 ? "Muted" : "Ink");
        }
    }

    private void RefreshGroups(bool grouped)
    {
        var items = new List<NavItem>();
        if (_browser!.Introduction is { } introduction)
            items.Add(new NavItem(introduction.Title, introduction.Info, IntroductionItem, Dimmed: grouped));
        items.AddRange(_browser.Groups.Select((g, i) =>
        {
            var count = _listing!.Counts[i];
            var detail = grouped ? $"{g.Detail}・符合 {count:N0}" : count > 0 ? $"{g.Detail} ⚠{count:N0}" : g.Detail;
            return new NavItem(g.Name, detail, i, Dimmed: grouped && count == 0);
        }));

        _refreshingGroups = true;
        GroupList.ItemsSource = items;
        GroupList.SelectedItem = items.FirstOrDefault(i => i.Group == _group);
        _refreshingGroups = false;
    }

    private void OnGroupSelected(object s, SelectionChangedEventArgs e)
    {
        if (_refreshingGroups || GroupList.SelectedItem is not NavItem item) return;
        _group = item.Group;
        if (_group == IntroductionItem)
        {
            ShowList(false);
            ShowContent(_browser!.Introduction!);
        }
        else if (!IsGrouped)
            RefreshList();
        else
        {
            // 篩選或搜尋時點一組是捲動到該組，篩選與搜尋不變
            ShowList(true);
            ScrollToGroup();
        }
    }

    private void ScrollToGroup()
    {
        if (_listing!.IndexOfGroup(Math.Max(_group, 0)) is not { } index) return;
        // 先捲到最後再捲回來，組名列才會在清單頂端
        ChapterList.ScrollIntoView(_listing.Items[^1]);
        ChapterList.UpdateLayout();
        ChapterList.ScrollIntoView(_listing.Items[index]);
    }

    private void ShowList(bool visible)
    {
        ChapterList.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
        IntroductionNote.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnRowSelected(object s, SelectionChangedEventArgs e)
    {
        var selected = ChapterList.SelectedItems;
        if (selected.Count > 1)
        {
            ShowContent(new PreviewContent($"已選取 {selected.Count:N0} 個章節", "", []));
            return;
        }
        switch (ChapterList.SelectedItem)
        {
            case TxtPreviewRow row:
                ShowContent(_browser!.ContentOf(row));
                break;
            case SuspectedHeading suspect:
                ShowContent(new PreviewContent(suspect.Text, $"第 {suspect.LineNumber:N0} 行・{suspect.Reason}", []));
                break;
            default:
                ShowContent(new PreviewContent("", "", []));
                break;
        }
    }

    private void ShowContent(PreviewContent content)
    {
        ContentTitle.Text = content.Title;
        ContentInfo.Text = content.Info;
        ContentText.ItemsSource = content.Paragraphs;
    }

    private void OnFilterChecked(object s, RoutedEventArgs e)
    {
        _filter = s == FilterTooShort ? PreviewFilter.TooShort
            : s == FilterDuplicate ? PreviewFilter.Duplicate
            : s == FilterSuspect ? PreviewFilter.Suspect
            : PreviewFilter.All;
        Refresh();
    }

    private void OnSearchChanged(object s, TextChangedEventArgs e) => Refresh();

    /// <summary>合法值立即重新標示；不合法時標紅提示，沿用上一個合法值（§4.2）。</summary>
    private void OnThresholdChanged(object s, TextChangedEventArgs e)
    {
        if (_browser is null) return;
        var valid = AppSettings.TryParseThreshold(ThresholdBox.Text, out var threshold);
        ThresholdFrame.BorderBrush = BrushOf(valid ? "BoxBorder" : "Accent");
        ThresholdError.Visibility = valid ? Visibility.Collapsed : Visibility.Visible;
        if (!valid || threshold == _threshold) return;
        _threshold = threshold;
        _browser = _browser.WithThreshold(threshold);
        Refresh();
    }

    private System.Windows.Media.Brush BrushOf(string key) => (System.Windows.Media.Brush)FindResource(key);

    private void OnThresholdLostFocus(object s, RoutedEventArgs e) => SaveThreshold();

    private void OnClosing(object? s, System.ComponentModel.CancelEventArgs e) => SaveThreshold();

    /// <summary>失去焦點或關閉視窗時，以最後一個合法值寫入設定；不在每次按鍵時寫檔。</summary>
    private void SaveThreshold()
    {
        if (_threshold == _savedThreshold) return;
        // 寫不進去時設定不保存，但不影響預覽與轉換（主視窗下次讀到的仍是舊值）
        if (new AppSettings(_threshold).Save(AppSettings.DefaultPath))
            _savedThreshold = _threshold;
    }
}

/// <summary>清單依層級縮排：每深一層多縮一格。</summary>
public sealed class DepthIndentConverter : IValueConverter
{
    private const double Step = 20;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        new Thickness(value is int depth ? depth * Step : 0, 0, 0, 0);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
