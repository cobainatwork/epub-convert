using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EpubVerticalConverter.Core.Pipeline;
using EpubVerticalConverter.Core.Txt;
using Microsoft.Win32;

namespace EpubVerticalConverter.App;

public partial class MainWindow : Window
{
    private readonly List<string> _inputs = new();
    private string? _folderToOpen;       // 最近一次轉換的輸出位置，供「開啟資料夾」按鈕使用
    private string? _outputDirOverride;  // 使用者指定的輸出目錄；null＝與來源同目錄
    private bool _converting;            // 轉換進行中：不可再按「開始轉換」與「預覽章節」

    public MainWindow()
    {
        InitializeComponent();
        Title = $"簡轉繁直排 v{typeof(MainWindow).Assembly.GetName().Version!.ToString(3)}";
        CmbRule.ItemsSource = ConversionRule.All;
        ApplyForm(MainWindowForm.Open(AppSettings.DefaultPath, Tools()));
        Closing += (_, _) => SaveChoices();
        // 螢幕工作區比預設視窗矮時（小筆電、高顯示縮放）不要開得比螢幕高，否則下緣會落在螢幕外
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
    }

    /// <summary>把選項表單開啟時的狀態對應到控制項。</summary>
    private void ApplyForm(MainWindowForm form)
    {
        var o = form.Options;
        ChkEpub.IsChecked = o.OutputEpub;
        ChkMobi.IsChecked = o.OutputMobi;
        CmbRule.SelectedItem = ConversionRule.All.First(r => r.OpenCcConfig == o.OpenCcConfig);
        RbSerif.IsChecked = o.Font == FontChoice.Serif;
        RbSans.IsChecked = o.Font == FontChoice.Sans;
        ChkVertical.IsChecked = o.Vertical;
        ChkFullWidth.IsChecked = o.FullWidthPunctuation;
        ChkTcy.IsChecked = o.TcyDigits;
        ChkUpright.IsChecked = o.UprightAlphanumerics;
        ChkQuotes.IsChecked = o.NormalizeQuotes;
        SetOutputDir(form.OutputDir);
        if (form.MobiNotice is { } mobi)
        {
            ChkMobi.IsEnabled = false;
            MobiUnavailable.Text = mobi.Label;
            MobiUnavailable.ToolTip = mobi.Reason;
            MobiUnavailable.Visibility = Visibility.Visible;
        }
    }

    private void SaveChoices() => MainWindowForm.Remember(AppSettings.DefaultPath, ReadOptions(), _outputDirOverride);

    private void SetOutputDir(string? dir)
    {
        _outputDirOverride = dir;
        OutputDirLabel.Text = dir ?? "與來源檔同一個資料夾";
    }

    private static string Base => AppContext.BaseDirectory;
    private static Toolset Tools() => new(
        OpenCcDataDir: Path.Combine(Base, "opencc-data"),
        HbSubsetExePath:  Path.Combine(Base, "assets", "hb-subset", "hb-subset.exe"),
        KindleGenExePath: Path.Combine(Base, "kindlegen.exe"),
        SerifFontPath:    Path.Combine(Base, "assets", "fonts", "NotoSerifCJKtc-Regular.ttf"),
        SansFontPath:     Path.Combine(Base, "assets", "fonts", "NotoSansCJKtc-Regular.ttf"));

    private void OnDragOver(object s, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDragEnter(object s, DragEventArgs e) => SetDropActive(true);
    private void OnDragLeave(object s, DragEventArgs e) => SetDropActive(false);

    private void SetDropActive(bool active)
    {
        DropOutline.Stroke = (Brush)FindResource(active ? "Accent" : "BoxBorder");
        DropOutline.Fill   = (Brush)FindResource(active ? "AccentTint" : "Surface");
    }

    private void OnDrop(object s, DragEventArgs e)
    {
        SetDropActive(false);
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
            AddInputs(files);
    }

    private void OnBrowse(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "EPUB 或 TXT 檔 (*.epub;*.txt)|*.epub;*.txt", Multiselect = true };
        if (dlg.ShowDialog() == true) AddInputs(dlg.FileNames);
    }

    private void OnClear(object s, RoutedEventArgs e)
    {
        _inputs.Clear();
        RefreshQueue();
    }

    private void OnPickOutputDir(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog();
        if (dlg.ShowDialog() == true) SetOutputDir(dlg.FolderName);
    }

    private void OnResetOutputDir(object s, RoutedEventArgs e) => SetOutputDir(null);

    // 累加進佇列（去重，保留既有），符合「佇列」語意
    private void AddInputs(IEnumerable<string> paths)
    {
        var sources = paths.Where(p => p.EndsWith(".epub", StringComparison.OrdinalIgnoreCase)
                                    || TxtBook.IsTxt(p)).ToList();
        if (sources.Count == 0)
        {
            if (_inputs.Count == 0) MessageBox.Show("請選擇 .epub 或 .txt 檔（可多個）。");
            return;
        }
        foreach (var p in sources)
            if (!_inputs.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)))
                _inputs.Add(p);
        RefreshQueue();
    }

    // 佇列的一項：畫面顯示檔名，選取時取完整路徑（不同資料夾可能有同名檔）
    private sealed record QueuedFile(string Path)
    {
        public string Name => System.IO.Path.GetFileName(Path);
        public override string ToString() => Name;   // 螢幕報讀軟體與 UI Automation 讀到的名稱
    }

    private void RefreshQueue()
    {
        FileList.ItemsSource = _inputs.Select(p => new QueuedFile(p)).ToList();
        FileCount.Text = $"共 {_inputs.Count} 個";
        bool any = _inputs.Count > 0;
        DropEmpty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        DropList.Visibility  = any ? Visibility.Visible   : Visibility.Collapsed;
        RefreshActionButtons();
    }

    private void RefreshActionButtons()
    {
        BtnConvert.IsEnabled = _inputs.Count > 0 && !_converting;
        RefreshPreviewButton();
    }

    private void OnQueueSelectionChanged(object s, SelectionChangedEventArgs e) => RefreshPreviewButton();

    private void RefreshPreviewButton() =>
        BtnPreview.IsEnabled = TxtPreviewBrowser.CanOpen(SelectedPaths(), _converting);

    private List<string> SelectedPaths() => FileList.SelectedItems.Cast<QueuedFile>().Select(f => f.Path).ToList();

    private void OnPreview(object s, RoutedEventArgs e)
    {
        if (SelectedPaths() is [var txtPath])
            new ChapterPreviewWindow(txtPath) { Owner = this }.ShowDialog();
    }

    private async void OnConvert(object s, RoutedEventArgs e)
    {
        if (_inputs.Count == 0) return;
        if (MainWindowForm.PrepareConversion(AppSettings.DefaultPath, ReadOptions(), _outputDirOverride) is not { } opts)
        {
            MessageBox.Show("請至少選一種輸出格式（EPUB 或 MOBI）。"); return;
        }
        SetConverting(true);
        BtnOpenFolder.IsEnabled = false;   // 這一輪有產出才重新啟用，避免開到上一輪的資料夾
        Log.Clear();

        var inputs = _inputs.ToList();
        var outDir = _outputDirOverride;
        var logPath = Path.Combine(Base, "logs", $"convert-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        var progress = new Progress<string>(m => Log.AppendText(m + Environment.NewLine));

        try
        {
            var results = await Task.Run(() =>
                new BatchConverter(Tools()).Run(inputs, opts, progress, logPath, outDir));
            // 開第一個實際產出的檔案所在的資料夾；整批都沒產出就沒有可開的地方
            _folderToOpen = results.SelectMany(r => r.Outputs).Select(Path.GetDirectoryName).FirstOrDefault();
            BtnOpenFolder.IsEnabled = _folderToOpen is not null;
            Log.AppendText($"{Environment.NewLine}日誌：{logPath}{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            Log.AppendText($"{Environment.NewLine}轉換中斷：{ErrorText.ForUser(ex)}{Environment.NewLine}");
            // 白話訊息說「詳細原因寫在日誌檔」，這裡就要真的寫進去；寫不進去時直接附上原文
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
                File.AppendAllText(logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  轉換中斷：{ex}{Environment.NewLine}");
                Log.AppendText($"日誌：{logPath}{Environment.NewLine}");
            }
            catch (Exception logEx) when (logEx is IOException or UnauthorizedAccessException)
            {
                Log.AppendText($"（日誌檔寫不進去，原始訊息：{ex.Message}）{Environment.NewLine}");
            }
        }
        finally { SetConverting(false); }
    }

    private void SetConverting(bool converting)
    {
        _converting = converting;
        RefreshActionButtons();
    }

    private ConversionOptions ReadOptions() => new()
    {
        OutputEpub = ChkEpub.IsChecked == true,
        OutputMobi = ChkMobi.IsChecked == true,
        Vertical = ChkVertical.IsChecked == true,
        OpenCcConfig = ((ConversionRule?)CmbRule.SelectedItem ?? ConversionRule.Default).OpenCcConfig,
        Font = RbSans.IsChecked == true ? FontChoice.Sans : FontChoice.Serif,
        FullWidthPunctuation = ChkFullWidth.IsChecked == true,
        TcyDigits = ChkTcy.IsChecked == true,
        UprightAlphanumerics = ChkUpright.IsChecked == true,
        NormalizeQuotes = ChkQuotes.IsChecked == true,
    };

    private void OnOpenFolder(object s, RoutedEventArgs e)
    {
        if (_folderToOpen is not null) Process.Start("explorer.exe", _folderToOpen);
    }

    // 橫排時，縱中橫、英數字直立與嵌入字型選擇無作用，停用以避免誤會
    private void OnVerticalToggled(object s, RoutedEventArgs e)
    {
        if (ChkTcy is null) return;   // 載入期 Checked 事件可能早於其他控制項建立
        var opts = ReadOptions();
        ChkTcy.IsEnabled = opts.TcyDigitsAvailable;
        ChkUpright.IsEnabled = opts.UprightAlphanumericsAvailable;
        RbSerif.IsEnabled = opts.FontChoiceAvailable;
        RbSans.IsEnabled = opts.FontChoiceAvailable;
    }
}
