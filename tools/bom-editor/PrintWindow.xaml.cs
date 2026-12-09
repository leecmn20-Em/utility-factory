using System.ComponentModel;
using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace BomEditor;

public partial class PrintWindow : Window
{
    private readonly string title;
    private readonly string? folder;
    private readonly string[][] rows;
    private readonly ColumnChoice[] columns;
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private BomPrintLayout? layout;
    private int pageIndex;

    internal PrintWindow(string title, string? folder, string[] headers, double[] widths, string[][] rows)
    {
        this.title = title;
        this.folder = folder;
        this.rows = rows;
        columns = headers.Select((header, index) => new ColumnChoice(index, header,
            Math.Clamp(Math.Round(widths[index] * 72 / 96), 28, 600))).ToArray();
        InitializeComponent();
        ColumnList.ItemsSource = columns;
        foreach (var column in columns) column.PropertyChanged += SettingsChanged;
        refresh.Tick += (_, _) => RefreshPreview();
    }

    private void WindowLoaded(object sender, RoutedEventArgs e) => RefreshPreview();

    private void WindowClosed(object? sender, EventArgs e) => refresh.Stop();

    private void SettingsChanged(object? sender, EventArgs e)
    {
        if (!IsLoaded) return;
        refresh.Stop();
        refresh.Start();
        OutputStatus.Text = "";
    }

    private void RefreshPreview()
    {
        refresh.Stop();
        var visible = VisibleColumns();
        TextExportButton.IsEnabled = visible.Length > 0;
        try
        {
            layout = new(title, visible, rows, OrientationBox.SelectedIndex == 1, MarginSlider.Value,
                FitWidthBox.IsChecked == true);
            pageIndex = Math.Min(pageIndex, layout.PageCount - 1);
            PreviewMessage.Visibility = Visibility.Collapsed;
            PageExportButtons.IsEnabled = true;
            ShowPage();
        }
        catch (Exception ex)
        {
            layout = null;
            PreviewImage.Source = null;
            PreviewMessage.Text = ex.Message;
            PreviewMessage.Visibility = Visibility.Visible;
            PageExportButtons.IsEnabled = PreviousButton.IsEnabled = NextButton.IsEnabled = false;
            PageLabel.Text = "";
        }
    }

    private PrintColumn[] VisibleColumns() => columns.Where(column => column.Visible)
        .Select(column => new PrintColumn(column.Index, column.Header, column.Width, column.Below)).ToArray();

    private void ShowPage()
    {
        if (layout is null) return;
        PreviewImage.Source = layout.RenderImage(pageIndex, 120);
        PageLabel.Text = $"{pageIndex + 1} / {layout.PageCount}";
        PreviousButton.IsEnabled = pageIndex > 0;
        NextButton.IsEnabled = pageIndex + 1 < layout.PageCount;
    }

    private void PreviousPage(object sender, RoutedEventArgs e)
    {
        if (pageIndex == 0) return;
        pageIndex--;
        ShowPage();
    }

    private void NextPage(object sender, RoutedEventArgs e)
    {
        if (layout is null || pageIndex + 1 >= layout.PageCount) return;
        pageIndex++;
        ShowPage();
    }

    private void Export(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string extension }) return;
        var isText = extension == ".txt";
        if (!isText && refresh.IsEnabled) RefreshPreview();
        var current = layout;
        var textColumns = isText ? VisibleColumns() : [];
        if (isText ? textColumns.Length == 0 : current is null) return;

        var format = extension[1..].ToUpperInvariant();
        var dialog = new SaveFileDialog
        {
            Title = $"{format} 저장", Filter = $"{format} 파일 (*{extension})|*{extension}",
            DefaultExt = extension, FileName = title, InitialDirectory = folder ?? "", OverwritePrompt = false,
        };
        if (dialog.ShowDialog(this) != true) return;
        var path = dialog.FileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
            ? dialog.FileName : dialog.FileName + extension;
        var images = extension is ".jpg" or ".png";
        var paths = images ? current!.OutputImagePaths(path) : [path];
        var existing = paths.Where(File.Exists).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (existing.Count > 0 && MessageBox.Show(this, $"이미 있는 파일 {existing.Count}개를 덮어쓸까요?", "파일 바꾸기",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        Perform(() =>
        {
            if (isText) BomPrintLayout.SaveText(path, textColumns, rows, existing.Contains(path));
            else if (extension == ".pdf") current!.SavePdf(path, existing.Contains(path));
            else
                for (var index = 0; index < paths.Length; index++)
                    current!.SaveImage(index, paths[index], extension == ".jpg", existing.Contains(paths[index]));
            OutputStatus.Text = $"{format} {paths.Length}개 저장됨";
        });
    }

    private void Print(object sender, RoutedEventArgs e)
    {
        if (refresh.IsEnabled) RefreshPreview();
        if (layout is not { } current) return;

        Perform(() =>
        {
            var dialog = new PrintDialog();
            dialog.PrintTicket.PageMediaSize = new(PageMediaSizeName.ISOA4);
            dialog.PrintTicket.PageOrientation = OrientationBox.SelectedIndex == 1
                ? PageOrientation.Landscape : PageOrientation.Portrait;
            if (dialog.ShowDialog() != true) return;
            var capabilities = dialog.PrintQueue.GetPrintCapabilities(dialog.PrintTicket);
            var size = new Size(capabilities.OrientedPageMediaWidth ?? current.PaperDips.Width,
                capabilities.OrientedPageMediaHeight ?? current.PaperDips.Height);
            var area = capabilities.PageImageableArea;
            var printable = area is null ? new Rect(size) : new(area.OriginWidth, area.OriginHeight, area.ExtentWidth, area.ExtentHeight);
            dialog.PrintDocument(current.CreatePaginator(size, printable), title);
            OutputStatus.Text = "인쇄 대기열로 보냈습니다.";
        }, showWaitCursor: false);
    }

    private void Perform(Action action, bool showWaitCursor = true)
    {
        if (showWaitCursor) Mouse.OverrideCursor = Cursors.Wait;
        try { action(); }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "출력할 수 없습니다", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { if (showWaitCursor) Mouse.OverrideCursor = null; }
    }

    private sealed class ColumnChoice(int index, string header, double width) : INotifyPropertyChanged
    {
        private bool visible = true;
        private bool below;
        private double requestedWidth = width;
        public int Index { get; } = index;
        public string Header { get; } = header;
        public event PropertyChangedEventHandler? PropertyChanged;

        public bool Visible
        {
            get => visible;
            set
            {
                if (visible == value) return;
                visible = value;
                PropertyChanged?.Invoke(this, new(nameof(Visible)));
                PropertyChanged?.Invoke(this, new(nameof(WidthEnabled)));
            }
        }

        public bool WidthEnabled => Visible && !Below;

        public bool Below
        {
            get => below;
            set
            {
                if (below == value) return;
                below = value;
                PropertyChanged?.Invoke(this, new(nameof(Below)));
                PropertyChanged?.Invoke(this, new(nameof(WidthEnabled)));
            }
        }

        public double Width
        {
            get => requestedWidth;
            set
            {
                if (requestedWidth == value) return;
                requestedWidth = value;
                PropertyChanged?.Invoke(this, new(nameof(Width)));
            }
        }
    }
}
