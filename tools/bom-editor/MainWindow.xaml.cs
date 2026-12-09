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
    private readonly List<(string[] Headers, BomCell[][] Rows, int Revision)> undo = [];
    private ObservableCollection<Row> rows = [];
    private BomDocument? document;
    private string? folder;
    private bool refreshingFiles;
    private bool editingCell;
    private string draftName = "새 BOM";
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
        .Where(file => BomDocument.FormatOf(file.Name) is not null && !BomTemplates.IsTemplateFile(file.Name))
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
        string[]? headers = null;
        try
        {
            var templates = folder is null ? null : BomTemplates.Load(folder);
            if (templates is { Count: > 0 })
            {
                var names = templates.Keys.Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
                var dialog = new TemplatePicker(folder!, names.Prepend("기본 열 (품번 · 품명 · 수량 · 비고)").ToArray(), editingName: false) { Owner = this };
                if (dialog.ShowDialog() != true) return;
                if (dialog.Choice > 0) headers = templates[names[dialog.Choice - 1]];
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ShowError("양식을 열 수 없어 기본 열을 사용합니다", ex);
        }
        if (!CanLeaveDocument()) return;
        ShowDocument(BomDocument.Create(headers));
        ShowFiles();
    }

    private void SaveTemplate(object sender, RoutedEventArgs e)
    {
        if (document is null || !CommitEdit()) return;
        var directory = document.FilePath is { } path ? Path.GetDirectoryName(path) : folder;
        if (directory is null)
        {
            Status.Text = "양식을 저장할 BOM 폴더를 먼저 열어 주세요.";
            return;
        }

        try
        {
            var templates = BomTemplates.Load(directory);
            var dialog = new TemplatePicker(directory, templates.Keys.Order(StringComparer.CurrentCultureIgnoreCase).ToArray(), editingName: true) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            var name = dialog.TemplateName;
            var replace = templates.ContainsKey(name);
            if (replace && MessageBox.Show(this, $"'{name}' 양식을 바꿀까요?", "양식 바꾸기",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            BomTemplates.Save(directory, name, document.Headers, replace);
            Status.Text = $"'{name}' 양식 저장됨";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ShowError("양식을 저장할 수 없습니다", ex);
        }
    }

    private void EditColumns(object sender, RoutedEventArgs e)
    {
        if (document is null || !CommitEdit()) return;
        var dialog = new ColumnEditor(document.Headers, document.Format) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var columns = dialog.GetColumns();
        if (columns.Length == document.Headers.Length && columns.Select((column, index) =>
            column.SourceIndex == index && column.Header == document.Headers[index]).All(matches => matches)) return;

        var kept = columns.Select(column => column.SourceIndex).ToHashSet();
        var removedWithValues = Enumerable.Range(0, document.Headers.Length)
            .Count(index => !kept.Contains(index) && rows.Any(row => row[index].Length > 0 || row.Values[index].Kind == JsonValueKind.Null));
        if (removedWithValues > 0 && MessageBox.Show(this, $"값이 들어 있는 열 {removedWithValues}개를 삭제할까요?", "열 삭제",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        ApplyColumns(columns);
    }

    private void ApplyColumns(ColumnDraft[] columns)
    {
        RememberUndo();
        var blank = document!.Format == BomFormat.Json ? new BomCell(JsonValueKind.Null) : BlankCell;
        var updated = rows.Select(row => Array.ConvertAll(columns, column => column.SourceIndex is { } index
            ? row.Values[index] : blank)).ToArray();
        document.Headers = Array.ConvertAll(columns, column => column.Header);
        RebuildColumns();
        FillRows(updated);
        UpdateStatus();
    }

    private void ShowDocument(BomDocument? opened)
    {
        document = opened;
        undo.Clear();
        nextRevision = revision = 0;
        savedRevision = opened is { FilePath: null } ? -1 : 0;
        editingCell = false;
        draftName = "새 BOM";
        RebuildColumns();
        FillRows(opened?.Rows ?? []);
        Sheet.Visibility = opened is null ? Visibility.Collapsed : Visibility.Visible;
        EmptyMessage.Visibility = opened is null ? Visibility.Visible : Visibility.Collapsed;
        EditButtons.IsEnabled = SaveButton.IsEnabled = SaveAsButton.IsEnabled = PrintButton.IsEnabled = SaveTemplateButton.IsEnabled = opened is not null;
        RefreshDocumentName();
        UpdateStatus();
    }

    private void RefreshDocumentName()
    {
        DocumentLabel.Visibility = document is null ? Visibility.Visible : Visibility.Collapsed;
        DocumentNamePanel.Visibility = document is null ? Visibility.Collapsed : Visibility.Visible;
        DocumentNameBox.Text = document?.FilePath is { } path ? Path.GetFileName(path) : draftName;
    }

    private void ResetUnconfirmedName(object sender, KeyboardFocusChangedEventArgs e) => RefreshDocumentName();

    private void DocumentNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyDocumentName(DocumentNameBox.Text);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            RefreshDocumentName();
            UpdateStatus();
            e.Handled = true;
        }
    }

    private void ApplyDocumentName(string requestedName)
    {
        if (document is null) return;
        var previous = document.FilePath;
        try
        {
            var name = BomDocument.ValidateName(requestedName);
            var extension = BomDocument.FormatOf(name);
            if (previous is not null && extension is { } format && format != document.Format)
                throw new InvalidDataException("형식을 바꾸려면 다른 이름으로 저장을 사용해 주세요.");

            var stem = extension is null ? name : Path.GetFileNameWithoutExtension(name);
            if (previous is null) draftName = BomDocument.ValidateName(stem);
            else document.Rename(stem);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Status.Text = $"이름을 바꿀 수 없습니다 · {ex.Message}";
            return;
        }

        RefreshDocumentName();
        UpdateStatus();
        if (!string.Equals(previous, document.FilePath, StringComparison.Ordinal))
        {
            Status.Text = $"파일 이름 변경됨 · {DocumentNameBox.Text}";
            RefreshFileList("이름을 바꿨지만 파일 목록을 새로 고칠 수 없습니다");
        }
    }

    private void RebuildColumns()
    {
        Sheet.Columns.Clear();
        if (document is not null)
        {
            for (var index = 0; index < document.Headers.Length; index++)
                Sheet.Columns.Add(new DataGridTextColumn
                {
                    Header = document.Headers[index],
                    Binding = new Binding($"[{index}]") { UpdateSourceTrigger = UpdateSourceTrigger.Explicit },
                    Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                    MinWidth = 100,
                });
        }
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
                InitialDirectory = folder ?? "", FileName = path is null ? draftName : Path.GetFileName(path),
            };
            if (dialog.ShowDialog(this) != true) return false;
            var format = dialog.FilterIndex == 2 ? BomFormat.Json : BomFormat.Csv;
            path = WithFormat(dialog.FileName, format);
            if (BomTemplates.IsTemplateFile(path))
            {
                Status.Text = $"{BomTemplates.FileName}은 양식 저장 파일입니다. BOM 파일의 이름을 바꿔 주세요.";
                return false;
            }
            if (File.Exists(path) && MessageBox.Show(this, $"'{Path.GetFileName(path)}' 파일을 덮어쓸까요?", "파일 바꾸기",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return false;

            var notice = (document.Format, format) switch
            {
                (BomFormat.Json, BomFormat.Csv) when rows.Any(row => row.Values.Any(cell => cell.Kind != JsonValueKind.String))
                    => "CSV로 저장하면 값은 텍스트가 되고, null과 누락된 필드는 빈 셀이 됩니다. 계속할까요?",
                _ => null,
            };
            if (notice is not null && MessageBox.Show(this, notice, "파일 형식 변환", MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return false;
        }
        else if (!IsDirty) return true;

        if (rows.Count == 0 && BomDocument.FormatOf(path) == BomFormat.Json && MessageBox.Show(this,
            "행이 없는 JSON에는 열 이름이 저장되지 않습니다. 열을 보관하려면 양식으로 저장할 수 있습니다. 지금 BOM을 저장할까요?",
            "빈 JSON 저장", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return false;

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
        RefreshDocumentName();
        UpdateStatus();
        Status.Text = $"저장됨 · {rows.Count}행";
        if (pathChanged) RefreshFileList("저장했지만 파일 목록을 새로 고칠 수 없습니다");
        return true;
    }

    private void RefreshFileList(string errorHeading)
    {
        if (folder is null) return;
        try { ShowFiles(ListFiles(new DirectoryInfo(folder))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowError(errorHeading, ex); }
    }

    private bool CommitEdit() => Sheet.CommitEdit(DataGridEditingUnit.Cell, true)
        && Sheet.CommitEdit(DataGridEditingUnit.Row, true);

    private void PrintClicked(object sender, RoutedEventArgs e) => OpenPrint();

    private void OpenPrint()
    {
        if (document is null || !CommitEdit()) return;
        var path = document.FilePath;
        var title = path is null ? draftName : Path.GetFileNameWithoutExtension(path);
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
        undo.Add((document!.Headers, rows.Select(row => row.Values.ToArray()).ToArray(), revision));
        revision = ++nextRevision;
    }

    private void UndoClicked(object sender, RoutedEventArgs e) => Undo();

    private void Undo()
    {
        if (!CommitEdit() || undo.Count == 0) return;
        var previous = undo[^1];
        undo.RemoveAt(undo.Count - 1);
        revision = previous.Revision;
        if (!ReferenceEquals(document!.Headers, previous.Headers))
        {
            document.Headers = previous.Headers;
            RebuildColumns();
        }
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
            case Key.Z when !editingCell && !DocumentNameBox.IsKeyboardFocusWithin: Undo(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void UpdateStatus()
    {
        DocumentChangedMark.Visibility = IsDirty ? Visibility.Visible : Visibility.Collapsed;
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
