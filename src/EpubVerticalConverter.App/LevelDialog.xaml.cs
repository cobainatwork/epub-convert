using System.Windows;
using System.Windows.Controls;
using EpubVerticalConverter.Core.Txt;

namespace EpubVerticalConverter.App;

/// <summary>
/// 層級調整（章節編修規格 §5.3）：每個單位選第 1 到第 N 層，可同層；不合法的組合時「確定」停用並說明原因。
/// 結果是 <see cref="Levels"/>（確定）或 null（還原為自動判斷）。
/// </summary>
public partial class LevelDialog : Window
{
    /// <summary>一列：單位、數量與所選層級。</summary>
    private sealed class Row(ChapterUnit unit, IReadOnlyList<int> choices)
    {
        public string Unit => unit.Unit;
        public int Count => unit.Count;
        public IReadOnlyList<int> Choices => choices;
        public int Level { get; set; } = unit.Level;
    }

    private readonly List<Row> _rows;

    /// <param name="canRestore">章節設定檔中有層級調整時才提供「還原為自動判斷」。</param>
    public LevelDialog(IReadOnlyList<ChapterUnit> units, bool canRestore)
    {
        InitializeComponent();
        var choices = Enumerable.Range(1, units.Count).ToList();
        _rows = units.Select(u => new Row(u, choices)).ToList();
        Rows.ItemsSource = _rows;
        RestoreButton.Visibility = canRestore ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>所選的層級；按「還原為自動判斷」時為 null。只在 UI 執行緒讀。</summary>
    public IReadOnlyDictionary<string, int>? Levels { get; private set; }

    private Dictionary<string, int> Selected => _rows.ToDictionary(r => r.Unit, r => r.Level);

    private void OnLevelChanged(object s, SelectionChangedEventArgs e)
    {
        if (s is ComboBox { DataContext: Row row, SelectedItem: int level }) row.Level = level;
        var problem = ChapterSettings.LevelProblem(Selected);
        OkButton.IsEnabled = problem is null;
        Problem.Text = problem ?? "";
        Problem.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnOk(object s, RoutedEventArgs e)
    {
        Levels = Selected;
        DialogResult = true;
    }

    private void OnRestore(object s, RoutedEventArgs e) => DialogResult = true;
}
