using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;

namespace BomEditor;

public partial class ColumnEditor : Window
{
    private readonly string[] original;
    private readonly BomFormat format;
    private readonly ObservableCollection<ColumnDraft> columns;

    internal ColumnEditor(string[] headers, BomFormat format)
    {
        original = headers;
        this.format = format;
        columns = new(headers.Select((header, index) => new ColumnDraft(header, index)));
        InitializeComponent();
        ColumnList.ItemsSource = columns;
        ColumnList.SelectedIndex = 0;
    }

    internal ColumnDraft[] GetColumns() => [.. columns];

    private void Add(object sender, RoutedEventArgs e)
    {
        var next = 1;
        while (columns.Any(column => column.Header == $"열 {next}")) next++;
        var index = ColumnList.SelectedIndex + 1;
        columns.Insert(index, new($"열 {next}", null));
        ColumnList.SelectedIndex = index;
        ColumnList.ScrollIntoView(ColumnList.SelectedItem);
        HeaderBox.Focus();
        HeaderBox.SelectAll();
        ErrorLabel.Text = "";
    }

    private void Remove(object sender, RoutedEventArgs e)
    {
        var index = ColumnList.SelectedIndex;
        if (index < 0) return;
        if (columns.Count == 1)
        {
            ErrorLabel.Text = "열을 하나 이상 남겨 주세요.";
            return;
        }
        columns.RemoveAt(index);
        ColumnList.SelectedIndex = Math.Min(index, columns.Count - 1);
        ErrorLabel.Text = "";
    }

    private void MoveUp(object sender, RoutedEventArgs e) => Move(-1);
    private void MoveDown(object sender, RoutedEventArgs e) => Move(1);

    private void Move(int offset)
    {
        var index = ColumnList.SelectedIndex;
        var target = index + offset;
        if (index < 0 || target < 0 || target >= columns.Count) return;
        columns.Move(index, target);
        ColumnList.SelectedIndex = target;
        ColumnList.ScrollIntoView(ColumnList.SelectedItem);
        ErrorLabel.Text = "";
    }

    private void Apply(object sender, RoutedEventArgs e)
    {
        if (columns.Any(column => (column.SourceIndex is not { } index || column.Header != original[index])
            && (string.IsNullOrWhiteSpace(column.Header) || column.Header.Contains('\0'))))
        {
            ErrorLabel.Text = "새로 추가하거나 변경한 열의 이름을 확인해 주세요.";
            return;
        }
        if (format == BomFormat.Json && columns.Select(column => column.Header).Distinct(StringComparer.Ordinal).Count() != columns.Count)
        {
            ErrorLabel.Text = "JSON의 열 이름은 서로 달라야 합니다.";
            return;
        }
        DialogResult = true;
    }
}

internal sealed class ColumnDraft(string header, int? sourceIndex) : INotifyPropertyChanged
{
    private string value = header;
    public int? SourceIndex { get; } = sourceIndex;
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Header
    {
        get => value;
        set
        {
            if (this.value == value) return;
            this.value = value;
            PropertyChanged?.Invoke(this, new(nameof(Header)));
        }
    }
}
