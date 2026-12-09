using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.Win32;

namespace BomEditor;

public partial class MainWindow : Window
{
    private readonly List<(BomCell[][] Rows, int Revision)> undo = [];
    private ObservableCollection<Row> rows = [];
    private BomDocument? document;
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
            Status.Text = $"BOM 파일 {files.Length}개";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ShowError("폴더를 열 수 없습니다", ex);
        }
    }

    private static FileInfo[] ListFiles(DirectoryInfo directory) => directory.EnumerateFiles()
        .Where(file => BomDocument.FormatOf(file.Name) is not null)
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
            if (CanLeaveDocument()) ShowDocument(BomDocument.Open(file.FullName));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ShowError("BOM 파일을 열 수 없습니다", ex);
        }
        ShowFiles();
    }

    private void NewDocument(object sender, RoutedEventArgs e) => NewDocument();

    private void NewDocument()
    {
        if (!CanLeaveDocument()) return;
        ShowDocument(BomDocument.Create());
        ShowFiles();
    }

    private void ShowDocument(BomDocument? opened)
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
        EditButtons.IsEnabled = SaveButton.IsEnabled = SaveAsButton.IsEnabled = PrintButton.IsEnabled = opened is not null;
        UpdateStatus();
    }

    private void FillRows(IEnumerable<BomCell[]> values)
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
        if (saveAs || path is null)
        {
            var dialog = new SaveFileDialog
            {
                Title = "BOM 저장", Filter = "CSV 파일 (*.csv)|*.csv|JSON 파일 (*.json)|*.json",
                FilterIndex = document.Format == BomFormat.Json ? 2 : 1,
                AddExtension = false, OverwritePrompt = false,
                InitialDirectory = folder ?? "", FileName = path is null ? "bom" : Path.GetFileName(path),
            };
            if (dialog.ShowDialog(this) != true) return false;
            var format = dialog.FilterIndex == 2 ? BomFormat.Json : BomFormat.Csv;
            path = WithFormat(dialog.FileName, format);
            if (File.Exists(path) && MessageBox.Show(this, $"'{Path.GetFileName(path)}' 파일을 덮어쓸까요?", "파일 바꾸기",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return false;

            var notice = (document.Format, format) switch
            {
                (BomFormat.Json, BomFormat.Csv) when rows.Any(row => row.Values.Any(cell => cell.Kind != JsonValueKind.String))
                    => "CSV로 저장하면 값은 텍스트가 되고, null과 누락된 필드는 빈 셀이 됩니다. 계속할까요?",
                (BomFormat.Csv, BomFormat.Json) when rows.Count == 0
                    => "행이 없는 JSON 배열에는 열 이름이 저장되지 않습니다. 계속할까요?",
                _ => null,
            };
            if (notice is not null && MessageBox.Show(this, notice, "파일 형식 변환", MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return false;
        }
        else if (!IsDirty) return true;

        return SaveToPath(path);
    }

    private static string WithFormat(string path, BomFormat format)
    {
        var enteredFormat = BomDocument.FormatOf(path);
        var extension = format == BomFormat.Json ? ".json" : ".csv";
        return enteredFormat == format ? path : enteredFormat is null ? path + extension : Path.ChangeExtension(path, extension);
    }

    private bool SaveToPath(string path)
    {
        var previousFormat = document!.Format;
        var pathChanged = !string.Equals(document.FilePath, path, StringComparison.OrdinalIgnoreCase);
        try
        {
            document.Save(path, rows.Select(row => row.Values));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or EncoderFallbackException)
        {
            ShowError("BOM 파일을 저장할 수 없습니다", ex);
            return false;
        }

        if (previousFormat != document.Format)
        {
            undo.Clear();
            if (document.Format == BomFormat.Csv)
                foreach (var row in rows)
                    for (var column = 0; column < row.Values.Length; column++)
                        row.Set(column, BomCell.FromText(row[column]));
        }
        savedRevision = revision;
        UpdateStatus();
        Status.Text = $"저장됨 · {rows.Count}행";
        if (pathChanged && folder is not null)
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

    private void PrintClicked(object sender, RoutedEventArgs e) => OpenPrint();

    private void OpenPrint()
    {
        if (document is null || !CommitEdit()) return;
        var path = document.FilePath;
        var title = path is null ? "새 BOM" : Path.GetFileNameWithoutExtension(path);
        var directory = path is null ? folder : Path.GetDirectoryName(path);
        var widths = Sheet.Columns.Select(column => column.ActualWidth).ToArray();
        var snapshot = rows.Select(row => Array.ConvertAll(row.Values, cell => cell.Text)).ToArray();
        new PrintWindow(title, directory, document.Headers, widths, snapshot) { Owner = this }.ShowDialog();
    }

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
        if (e.EditAction != DataGridEditAction.Commit || e.EditingElement is not TextBox editor ||
            e.Row.Item is not Row row)
        {
            editingCell = false;
            UpdateStatus();
            return;
        }

        var column = e.Column.DisplayIndex;
        try
        {
            var value = row.Values[column].Edit(editor.Text);
            if (value != row.Values[column])
            {
                RememberUndo();
                row.Set(column, value);
            }
        }
        catch (InvalidDataException ex)
        {
            e.Cancel = true;
            Status.Text = ex.Message;
            return;
        }
        editingCell = false;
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

    private BomCell BlankCell => document!.Format == BomFormat.Json ? default : BomCell.FromText("");

    private Row BlankRow() => new(Array.ConvertAll(document!.Headers, _ => BlankCell));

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
        var updates = new List<BomCell[]>(pasted.Count);
        for (var rowIndex = 0; rowIndex < pasted.Count; rowIndex++)
        {
            var rowValues = startRow + rowIndex < rows.Count ? rows[startRow + rowIndex].Values : null;
            var cells = new BomCell[pasted[rowIndex].Length];
            for (var column = 0; column < cells.Length; column++)
            {
                var original = rowValues is null ? BlankCell : rowValues[startColumn + column];
                cells[column] = original.Edit(pasted[rowIndex][column]);
            }
            updates.Add(cells);
        }
        RememberUndo();
        while (rows.Count < startRow + updates.Count) rows.Add(BlankRow());
        for (var rowIndex = 0; rowIndex < updates.Count; rowIndex++)
            for (var column = 0; column < updates[rowIndex].Length; column++)
                rows[startRow + rowIndex].Set(startColumn + column, updates[rowIndex][column]);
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
            case Key.P: OpenPrint(); break;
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

    private sealed class Row(BomCell[] values) : INotifyPropertyChanged
    {
        public BomCell[] Values { get; } = values;
        public event PropertyChangedEventHandler? PropertyChanged;

        public string this[int index]
        {
            get => Values[index].Text;
            set => Set(index, Values[index].Edit(value));
        }

        public void Set(int index, BomCell value)
        {
            if (Values[index] == value) return;
            Values[index] = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }
    }
}
