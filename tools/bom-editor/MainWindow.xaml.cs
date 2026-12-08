using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.Win32;

namespace BomEditor;

public partial class MainWindow : Window
{
    private readonly List<(string[][] Rows, int Revision)> undo = [];
    private ObservableCollection<Row> rows = [];
    private CsvDocument? document;
    private string? folder;
    private bool refreshingFiles;
    private bool editingCell;
    private int revision;
    private int nextRevision;
    private int savedRevision;
    private bool IsDirty => document is not null && revision != savedRevision;

    public MainWindow(string initialFolder)
    {
        InitializeComponent();
        ChangeFolder(initialFolder);
    }

    private void ChooseFolder(object sender, RoutedEventArgs e) => ChooseFolder();

    private void ChooseFolder()
    {
        var dialog = new OpenFolderDialog { Title = "BOM 폴더 열기", InitialDirectory = folder ?? "" };
        if (dialog.ShowDialog(this) == true) ChangeFolder(dialog.FolderName);
    }

    private void ChangeFolder(string path)
    {
        try
        {
            var directory = new DirectoryInfo(path);
            var files = ListFiles(directory);
            if (!CanLeaveDocument()) return;
            folder = directory.FullName;
            FolderLabel.Text = folder;
            ShowDocument(null);
            ShowFiles(files);
            Status.Text = $"CSV 파일 {files.Length}개";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ShowError("폴더를 열 수 없습니다", ex);
        }
    }

    private static FileInfo[] ListFiles(DirectoryInfo directory) => directory.EnumerateFiles("*.csv")
        .OrderBy(file => file.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private void ShowFiles(FileInfo[]? files = null)
    {
        refreshingFiles = true;
        try
        {
            if (files is not null) FileList.ItemsSource = files;
            var match = FileList.Items.Cast<FileInfo>().FirstOrDefault(file =>
                string.Equals(file.FullName, document?.FilePath, StringComparison.OrdinalIgnoreCase));
            FileList.SelectedItem = match;
        }
        finally { refreshingFiles = false; }
    }

    private void SelectFile(object sender, SelectionChangedEventArgs e)
    {
        if (refreshingFiles || FileList.SelectedItem is not FileInfo file || file.FullName == document?.FilePath) return;
        try
        {
            if (CanLeaveDocument()) ShowDocument(CsvDocument.Open(file.FullName));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ShowError("CSV를 열 수 없습니다", ex);
        }
        ShowFiles();
    }

    private void NewDocument(object sender, RoutedEventArgs e) => NewDocument();

    private void NewDocument()
    {
        if (!CanLeaveDocument()) return;
        ShowDocument(CsvDocument.Create());
        ShowFiles();
    }

    private void ShowDocument(CsvDocument? opened)
    {
        document = opened;
        undo.Clear();
        nextRevision = revision = 0;
        savedRevision = opened is { FilePath: null } ? -1 : 0;
        editingCell = false;
        Sheet.Columns.Clear();
        if (opened is not null)
        {
            for (var index = 0; index < opened.Headers.Length; index++)
                Sheet.Columns.Add(new DataGridTextColumn
                {
                    Header = opened.Headers[index],
                    Binding = new Binding($"[{index}]") { UpdateSourceTrigger = UpdateSourceTrigger.Explicit },
                    Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                    MinWidth = 100,
                });
        }
        FillRows(opened?.Rows ?? []);
        Sheet.Visibility = opened is null ? Visibility.Collapsed : Visibility.Visible;
        EmptyMessage.Visibility = opened is null ? Visibility.Visible : Visibility.Collapsed;
        EditButtons.IsEnabled = SaveButton.IsEnabled = SaveAsButton.IsEnabled = opened is not null;
        UpdateStatus();
    }

    private void FillRows(IEnumerable<string[]> values)
    {
        rows = new(values.Select(cells => new Row([.. cells])));
        Sheet.ItemsSource = rows;
    }

    private void SaveClicked(object sender, RoutedEventArgs e) => SaveDocument();
    private void SaveAsClicked(object sender, RoutedEventArgs e) => SaveDocument(saveAs: true);

    private bool SaveDocument(bool saveAs = false)
    {
        if (document is null || !CommitEdit()) return false;
        var path = document.FilePath;
        var choosePath = saveAs || path is null;
        if (choosePath)
        {
            var dialog = new SaveFileDialog
            {
                Title = "BOM 저장", Filter = "CSV 파일 (*.csv)|*.csv", DefaultExt = ".csv",
                InitialDirectory = folder ?? "", FileName = path is null ? "bom.csv" : Path.GetFileName(path),
            };
            if (dialog.ShowDialog(this) != true) return false;
            path = dialog.FileName;
            if (!string.Equals(Path.GetExtension(path), ".csv", StringComparison.OrdinalIgnoreCase))
            {
                ShowError("CSV를 저장할 수 없습니다", new InvalidDataException("파일 이름을 .csv로 끝내 주세요."));
                return false;
            }
        }
        else if (!IsDirty) return true;

        try
        {
            document.Save(path!, rows.Select(row => row.Values));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EncoderFallbackException)
        {
            ShowError("CSV를 저장할 수 없습니다", ex);
            return false;
        }

        savedRevision = revision;
        UpdateStatus();
        Status.Text = $"저장됨 · {rows.Count}행";
        if (choosePath && folder is not null)
        {
            try { ShowFiles(ListFiles(new DirectoryInfo(folder))); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ShowError("저장했지만 파일 목록을 새로 고칠 수 없습니다", ex);
            }
        }
        return true;
    }

    private bool CommitEdit() => Sheet.CommitEdit(DataGridEditingUnit.Cell, true)
        && Sheet.CommitEdit(DataGridEditingUnit.Row, true);

    private bool CanLeaveDocument()
    {
        if (!CommitEdit()) return false;
        if (!IsDirty) return true;
        var choice = MessageBox.Show(this, "편집 내용을 저장할까요?", "저장하지 않은 변경 사항",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        return choice == MessageBoxResult.No || (choice == MessageBoxResult.Yes && SaveDocument());
    }

    private void HandleClosing(object? sender, CancelEventArgs e) => e.Cancel = !CanLeaveDocument();

    private void PrepareCellEdit(object sender, DataGridPreparingCellForEditEventArgs e) => editingCell = true;

    private void FinishCellEdit(object sender, DataGridCellEditEndingEventArgs e)
    {
        editingCell = false;
        if (e.EditAction != DataGridEditAction.Commit || e.EditingElement is not TextBox editor ||
            e.Row.Item is not Row row || row[e.Column.DisplayIndex] == editor.Text) return;
        RememberUndo();
        row[e.Column.DisplayIndex] = editor.Text;
        UpdateStatus();
    }

    private void AddRow(object sender, RoutedEventArgs e)
    {
        if (document is null || !CommitEdit()) return;
        RememberUndo();
        var row = BlankRow();
        rows.Add(row);
        Sheet.Focus();
        Sheet.CurrentCell = new DataGridCellInfo(row, Sheet.Columns[0]);
        Sheet.ScrollIntoView(row, Sheet.Columns[0]);
        UpdateStatus();
    }

    private void DeleteRows(object sender, RoutedEventArgs e)
    {
        if (!CommitEdit()) return;
        var selected = Sheet.SelectedCells.Select(cell => cell.Item).OfType<Row>().Distinct().ToArray();
        if (selected.Length == 0) return;
        RememberUndo();
        foreach (var row in selected) rows.Remove(row);
        UpdateStatus();
    }

    private Row BlankRow() => new(Array.ConvertAll(document!.Headers, _ => ""));

    private void RememberUndo()
    {
        // Keep at most 32 snapshots of the working sheet.
        if (undo.Count == 32) undo.RemoveAt(0);
        undo.Add((rows.Select(row => row.Values.ToArray()).ToArray(), revision));
        revision = ++nextRevision;
    }

    private void UndoClicked(object sender, RoutedEventArgs e) => Undo();

    private void Undo()
    {
        if (!CommitEdit() || undo.Count == 0) return;
        var previous = undo[^1];
        undo.RemoveAt(undo.Count - 1);
        revision = previous.Revision;
        FillRows(previous.Rows);
        UpdateStatus();
    }

    private void Paste()
    {
        try { PasteText(Clipboard.GetText()); }
        catch (Exception ex) when (ex is InvalidDataException or ExternalException)
        {
            ShowError("붙여넣을 수 없습니다", ex);
        }
    }

    private void PasteText(string text)
    {
        if (document is null) return;
        var pasted = CsvDocument.Parse(text, '\t');
        if (pasted.Count == 0) return;
        var startColumn = Sheet.CurrentCell.Column?.DisplayIndex ?? 0;
        var startRow = Sheet.CurrentCell.Item is Row row ? Math.Max(0, rows.IndexOf(row)) : 0;
        if (pasted.Any(values => values.Length > document.Headers.Length - startColumn))
            throw new InvalidDataException("선택한 셀부터 붙여넣기에 필요한 열이 부족합니다.");
        RememberUndo();
        while (rows.Count < startRow + pasted.Count) rows.Add(BlankRow());
        for (var rowIndex = 0; rowIndex < pasted.Count; rowIndex++)
            for (var column = 0; column < pasted[rowIndex].Length; column++)
                rows[startRow + rowIndex][startColumn + column] = pasted[rowIndex][column];
        UpdateStatus();
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (e.Key)
        {
            case Key.O: ChooseFolder(); break;
            case Key.N: NewDocument(); break;
            case Key.S: SaveDocument(); break;
            case Key.V when Sheet.IsKeyboardFocusWithin && !editingCell: Paste(); break;
            case Key.Z when !editingCell: Undo(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void UpdateStatus()
    {
        var name = document?.FilePath is { } file ? Path.GetFileName(file) : "새 BOM";
        DocumentLabel.Text = document is null ? "BOM Editor" : name + (IsDirty ? " *" : "");
        UndoButton.IsEnabled = undo.Count > 0;
        Status.Text = document is null ? "" : $"{rows.Count}행 · {document.Headers.Length}열";
    }

    private void ShowError(string heading, Exception error)
    {
        if (IsLoaded) MessageBox.Show(this, error.Message, heading, MessageBoxButton.OK, MessageBoxImage.Warning);
        else Status.Text = $"{heading} · {error.Message}";
    }

    private sealed class Row(string[] values) : INotifyPropertyChanged
    {
        public string[] Values { get; } = values;
        public event PropertyChangedEventHandler? PropertyChanged;

        public string this[int index]
        {
            get => Values[index];
            set
            {
                Values[index] = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            }
        }
    }
}
