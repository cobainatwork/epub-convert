using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using EpubVerticalConverter.Core.Pipeline;
using Microsoft.Win32;

namespace EpubVerticalConverter.App;

public partial class MainWindow : Window
{
    private string? _input;
    private string? _outputDir;

    public MainWindow() => InitializeComponent();

    private static string Base => AppContext.BaseDirectory;
    private static Toolset Tools() => new(
        OpenCcConfigPath: Path.Combine(Base, "opencc-data", "s2twp_jieba.json"),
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
            SetInput(files[0]);
    }

    private void OnBrowse(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "EPUB 檔 (*.epub)|*.epub" };
        if (dlg.ShowDialog() == true) SetInput(dlg.FileName);
    }

    private void SetInput(string path)
    {
        if (!path.EndsWith(".epub", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("請選擇 .epub 檔。"); return;
        }
        _input = path;
        FileLabel.Text = Path.GetFileName(path);
        FileLabel.Foreground = (Brush)FindResource("Ink");
        FileLabel.FontWeight = FontWeights.SemiBold;
        BtnConvert.IsEnabled = true;
    }

    private async void OnConvert(object s, RoutedEventArgs e)
    {
        if (_input is null) return;
        if (ChkEpub.IsChecked != true && ChkMobi.IsChecked != true)
        {
            MessageBox.Show("請至少選一種輸出格式（EPUB 或 MOBI）。"); return;
        }
        BtnConvert.IsEnabled = false;
        Log.Clear();

        var opts = new ConversionOptions
        {
            OutputEpub = ChkEpub.IsChecked == true,
            OutputMobi = ChkMobi.IsChecked == true,
            Vertical = ChkVertical.IsChecked == true,
            Font = RbSans.IsChecked == true ? FontChoice.Sans : FontChoice.Serif,
            FullWidthPunctuation = ChkFullWidth.IsChecked == true,
            TcyDigits = ChkTcy.IsChecked == true,
            NormalizeQuotes = ChkQuotes.IsChecked == true,
        };
        var dir = Path.GetDirectoryName(_input)!;
        var suffix = opts.Vertical ? ".vertical" : ".horizontal";
        var outEpub = Path.Combine(dir, Path.GetFileNameWithoutExtension(_input) + suffix + ".epub");
        var progress = new Progress<string>(m => Log.AppendText(m + Environment.NewLine));

        try
        {
            await Task.Run(() => new ConversionPipeline(Tools()).Run(_input, outEpub, opts, progress));
            _outputDir = dir;
            BtnOpenFolder.IsEnabled = true;
            Log.AppendText("輸出完成於：" + dir + Environment.NewLine);
        }
        catch (Exception ex)
        {
            Log.AppendText("\nStatus：失敗\nRoot Cause：" + ex.Message + "\n");
        }
        finally { BtnConvert.IsEnabled = true; }
    }

    private void OnOpenFolder(object s, RoutedEventArgs e)
    {
        if (_outputDir is not null) Process.Start("explorer.exe", _outputDir);
    }

    // 橫排時，縱中橫與嵌入字型選擇無作用，停用以避免誤會
    private void OnVerticalToggled(object s, RoutedEventArgs e)
    {
        if (ChkTcy is null) return;   // 載入期 Checked 事件可能早於其他控制項建立
        var v = ChkVertical.IsChecked == true;
        ChkTcy.IsEnabled = v;
        RbSerif.IsEnabled = v;
        RbSans.IsEnabled = v;
    }
}
