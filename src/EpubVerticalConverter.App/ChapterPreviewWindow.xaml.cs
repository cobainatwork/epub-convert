using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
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

        ThresholdBox.Text = _threshold.ToString(CultureInfo.InvariantCulture);
        Threshold.Visibility = Filters.Visibility = Body.Visibility = Visibility.Visible;
        // 開啟時預設選第一組，不是「簡介」
        _group = 0;
        ShowBrowser(_browser, notice: null);
    }

    /// <summary>
    /// 換上新的內容（開啟、編修或還原後由 TXT 重新計算）：摘要、層級、提示與編修按鈕都重設，篩選、搜尋與所選分組保留。
    /// </summary>
    private void ShowBrowser(TxtPreviewBrowser browser, string? notice)
    {
        _browser = browser;
        Summary.Text = browser.Summary;
        LevelText.Text = browser.LevelText ?? "";
        LevelText.Visibility = browser.LevelText is null ? Visibility.Collapsed : Visibility.Visible;
        // 全部刪除後、單位變動後都可能改變
        AdjustButton.Visibility = browser.CanAdjustLevels ? Visibility.Visible : Visibility.Collapsed;
        ShowNotice(notice ?? browser.Notice);
        // 分組可能變少或改為段（全部刪除後），簡介頁可能出現或消失
        if (_group >= browser.Groups.Count || (_group == IntroductionItem && browser.Introduction is null))
            _group = 0;
        Refresh();
    }

    private void ShowNotice(string? text)
    {
        EditNotice.Text = text ?? "";
        EditNotice.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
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
        ChapterList.View = (ViewBase)FindResource(_filter switch
        {
            PreviewFilter.Suspect => "SuspectColumns",
            PreviewFilter.Edited => "EditedColumns",
            _ => "ChapterColumns",
        });
        ShowList(_group != IntroductionItem || IsGrouped);
        ChapterList.ItemsSource = _listing.Items;
        RefreshEditButtons();
    }

    private List<object> Selected => ChapterList.SelectedItems.Cast<object>().ToList();

    /// <summary>§4.5、§4.6：沒有章節時不出現改標題與刪除；「全部還原」只在「已編修」下出現。</summary>
    private void RefreshEditButtons()
    {
        var editing = _browser!.CanEdit && _filter != PreviewFilter.Edited;
        RenameButton.Visibility = DeleteButton.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        RenameButton.IsEnabled = _browser.CanRename(Selected);
        DeleteButton.IsEnabled = _browser.CanDelete(Selected);
        RestoreAllButton.Visibility = _filter == PreviewFilter.Edited ? Visibility.Visible : Visibility.Collapsed;
        RestoreAllButton.IsEnabled = _browser.CountOf(PreviewFilter.Edited) > 0;
    }

    private void RefreshFilterButtons()
    {
        foreach (var (button, filter, name) in new[]
        {
            (FilterAll, PreviewFilter.All, "全部"), (FilterTooShort, PreviewFilter.TooShort, "過短"),
            (FilterDuplicate, PreviewFilter.Duplicate, "編號重複"), (FilterSuspect, PreviewFilter.Suspect, "疑似標題"),
            (FilterEdited, PreviewFilter.Edited, "已編修"),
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
            // 清單隱藏時不留選取，改標題與刪除才不會作用在看不到的章節
            ChapterList.UnselectAll();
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
        RefreshEditButtons();
        var selected = ChapterList.SelectedItems;
        if (selected.Count > 1)
        {
            var chapters = selected.OfType<TxtPreviewRow>().Count();
            ShowContent(new PreviewContent(chapters > 0 ? $"已選取 {chapters:N0} 個章節" : $"已選取 {selected.Count:N0} 項", "", []));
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
            case EditedRow edited:
                var change = edited.Change.Length > 0 ? $"為「{edited.Change}」" : "";
                ShowContent(new PreviewContent(edited.Text, $"{edited.LineText}・{edited.ActionText}{change}", []));
                break;
            case LevelEditRow level:
                ShowContent(new PreviewContent(level.Text, $"{level.ActionText}為「{level.Change}」", []));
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
            : s == FilterEdited ? PreviewFilter.Edited
            : PreviewFilter.All;
        Refresh();
    }

    /// <summary>只掛在清單上：焦點在搜尋框或門檻輸入框時，Delete 與 F2 只作用在輸入框本身（§4.5）。</summary>
    private void OnListKeyDown(object s, KeyEventArgs e)
    {
        if (e.Key == Key.F2) OnRename(s, e);
        else if (e.Key == Key.Delete) OnDelete(s, e);
        else return;
        e.Handled = true;
    }

    private async void OnRename(object s, RoutedEventArgs e)
    {
        if (!_browser!.CanRename(Selected)) return;
        var row = (TxtPreviewRow)Selected[0];
        var dialog = new RenameDialog(row.Title) { Owner = this };
        // 在背景寫入前先取出：輸入框只能在 UI 執行緒讀
        var newTitle = dialog.ShowDialog() == true ? dialog.NewTitle : row.Title;
        if (newTitle == row.Title) return;
        await EditAsync(browser => browser.Rename(row, newTitle), reselect: row.LineNumber);
    }

    private async void OnDelete(object s, RoutedEventArgs e)
    {
        if (!_browser!.CanDelete(Selected)) return;
        var rows = Selected.OfType<TxtPreviewRow>().ToList();
        if (MessageBox.Show(this, _browser.DeleteConfirmation(rows), "刪除章節", MessageBoxButton.OKCancel, MessageBoxImage.Question)
            != MessageBoxResult.OK) return;
        await EditAsync(browser => browser.Delete(rows));
    }

    private async void OnRestore(object s, RoutedEventArgs e)
    {
        switch (((FrameworkElement)s).DataContext)
        {
            case EditedRow row:
                await EditAsync(browser => browser.Restore(row));
                break;
            case LevelEditRow:
                await ChangeLevelsAsync(levels: null);
                break;
        }
    }

    private async void OnAdjust(object s, RoutedEventArgs e)
    {
        if (!_browser!.CanAdjustLevels) return;
        var dialog = new LevelDialog(_browser.Units, _browser.HasLevelAdjustment) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        // 在背景寫入前先取出：對話框的選擇只能在 UI 執行緒讀
        await ChangeLevelsAsync(dialog.Levels);
    }

    /// <summary>
    /// §5.3 改用 <paramref name="levels"/>（null 為還原為自動判斷）：有既有編修將對不上時先確認，再寫入並重新計算。
    /// </summary>
    private async Task ChangeLevelsAsync(IReadOnlyDictionary<string, int>? levels)
    {
        var browser = _browser!;
        string? confirmation;
        IsEnabled = false;
        try
        {
            // 試算要重新切分 TXT 兩次，大書不在 UI 執行緒做
            confirmation = await Task.Run(() => browser.LevelsConfirmation(levels));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ShowNotice(ex.Message);
            return;
        }
        finally
        {
            IsEnabled = true;
        }
        if (confirmation is not null
            && MessageBox.Show(this, confirmation, "調整層級", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        await EditAsync(b => levels is null ? b.RestoreLevels() : b.SetLevels(levels));
    }

    private async void OnRestoreAll(object s, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "全部還原後，所有改標題、刪除與層級調整都會取消，回到程式自動切分的結果。", "全部還原",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        await EditAsync(browser => browser.RestoreAll());
    }

    /// <summary>
    /// 在背景寫入章節設定檔並由 TXT 重新計算，再換上新內容。寫入失敗時顯示原因，編修不生效、畫面不變（§6.3）。
    /// </summary>
    private async Task EditAsync(Func<TxtPreviewBrowser, (TxtPreviewBrowser, string?)> edit, int? reselect = null)
    {
        var browser = _browser!;
        IsEnabled = false;
        try
        {
            var (edited, notice) = await Task.Run(() => edit(browser));
            ShowBrowser(edited, notice);
            // 改標題後選回同一章，內容預覽才看得到「已改名」與原標題
            if (_listing!.Items.OfType<TxtPreviewRow>().FirstOrDefault(r => r.LineNumber == reselect) is { } row)
            {
                ChapterList.SelectedItem = row;
                ChapterList.ScrollIntoView(row);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ShowNotice(ex.Message);
        }
        catch (ArgumentException)
        {
            // 預覽開啟後 TXT 被改過，選到的行已不是章節標題（空白標題已由輸入框擋下）
            ShowNotice("TXT 在預覽開啟後有變動，這次編修沒有生效；請關閉預覽後重新開啟。");
        }
        finally
        {
            IsEnabled = true;
            ChapterList.Focus();
        }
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
