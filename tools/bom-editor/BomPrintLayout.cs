using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace BomEditor;

internal sealed record PrintColumn(int Index, string Header, double Width, bool Below = false);

internal sealed class BomPrintLayout
{
    private const double DipsPerPoint = 96.0 / 72.0;
    private const double Padding = 5;
    private const double DetailIndent = 16;
    private const double LineHeight = 15;
    private const double TitleHeight = 30;
    private const double FooterHeight = 20;
    private static readonly XSolidBrush TableHeader = new(XColor.FromArgb(231, 236, 244));
    private static readonly XSolidBrush AlternateRow = new(XColor.FromArgb(247, 249, 252));
    private static readonly XSolidBrush TextBrush = new(XColor.FromArgb(26, 33, 47));
    private static readonly XSolidBrush DetailGutter = new(XColor.FromArgb(226, 236, 249));
    private static readonly XSolidBrush DetailMarker = new(XColor.FromArgb(83, 119, 171));
    private static readonly XPen Rule = new(XColor.FromArgb(186, 197, 212), 0.5);
    private readonly XFont bodyFont = new("Malgun Gothic", 9);
    private readonly XFont headerFont = new("Malgun Gothic", 9, XFontStyleEx.Bold);
    private readonly XFont titleFont = new("Malgun Gothic", 15, XFontStyleEx.Bold);
    private readonly double margin;
    private readonly string title;
    private readonly double[] widths;
    private readonly double tableWidth;
    private readonly double detailIndent;
    private readonly string[][] headers;
    private readonly int headerLines;
    private readonly List<List<RowSlice>> pages = [[]];

    public XSize Paper { get; }
    public Size PaperDips => new(Paper.Width * DipsPerPoint, Paper.Height * DipsPerPoint);
    public int PageCount => pages.Count;

    public BomPrintLayout(string title, IReadOnlyList<PrintColumn> columns, IEnumerable<string[]> rows,
        bool landscape, double marginMm, bool fitWidth)
    {
        if (columns.Count == 0) throw new InvalidOperationException("출력할 열을 하나 이상 선택해 주세요.");

        Paper = landscape ? new(841.89, 595.28) : new(595.28, 841.89);
        margin = marginMm * 72 / 25.4;
        var availableWidth = Paper.Width - 2 * margin;
        var tableColumns = columns.Where(column => !column.Below).ToArray();
        var detailColumns = columns.Where(column => column.Below).ToArray();
        var totalWidth = tableColumns.Sum(column => column.Width);
        if (!fitWidth && totalWidth > availableWidth)
            throw new InvalidOperationException("표가 용지보다 넓습니다. 너비 맞춤을 켜거나 열 너비를 줄여 주세요.");

        var scale = fitWidth && totalWidth > 0 ? availableWidth / totalWidth : 1;
        widths = tableColumns.Select(column => column.Width * scale).ToArray();
        tableWidth = widths.Length == 0 ? availableWidth : widths.Sum();
        detailIndent = Math.Min(DetailIndent, tableWidth / 5);
        if (widths.Any(width => width < 21))
            throw new InvalidOperationException("일부 열이 너무 좁습니다. 가로 용지를 쓰거나 표시할 열을 줄여 주세요.");

        using var measure = XGraphics.CreateMeasureContext(Paper, XGraphicsUnit.Point, XPageDirection.Downwards);
        this.title = Wrap(title, availableWidth, titleFont, measure)[0];
        headers = tableColumns.Select((column, index) => Wrap(column.Header, widths[index] - 2 * Padding, headerFont, measure)).ToArray();
        headerLines = headers.Length == 0 ? 0 : headers.Max(lines => lines.Length);
        var rowArea = Paper.Height - 2 * margin - TitleHeight - FooterHeight - (headerLines == 0 ? 0 : RowHeight(headerLines));
        if (rowArea < RowHeight(detailColumns.Length == 0 ? 1 : 2))
            throw new InvalidOperationException("열 제목이 너무 높습니다. 열 너비를 늘려 주세요.");

        var remainingHeight = rowArea;
        var rowNumber = 0;
        foreach (var row in rows)
        {
            var itemName = $"품목 {rowNumber + 1}";
            var cells = tableColumns.Length == 0 ? [[itemName]] : tableColumns.Select((column, index) =>
                Wrap(row[column.Index], widths[index] - 2 * Padding, bodyFont, measure)).ToArray();
            var visibleDetails = detailColumns.Where(column => !string.IsNullOrWhiteSpace(row[column.Index])).ToArray();
            var groupStartHeight = RowHeight(cells.Max(lines => lines.Length)) + (visibleDetails.Length > 0 ? RowHeight(1) : 0);
            if (groupStartHeight <= rowArea && groupStartHeight > remainingHeight) StartPage();

            var itemPage = pages.Count;
            AppendRow(cells, fullWidth: tableColumns.Length == 0);
            if (visibleDetails.Length > 0)
            {
                var first = tableColumns.FirstOrDefault(column => column.Header == "품번") ?? tableColumns.FirstOrDefault();
                if (first is not null && !string.IsNullOrWhiteSpace(row[first.Index]))
                    itemName += $" · {Wrap(row[first.Index], Math.Max(21, tableWidth / 3), headerFont, measure)[0]}";
                foreach (var detail in visibleDetails)
                {
                    var label = detail.Header.ReplaceLineEndings(" ");
                    var lineWidth = tableWidth - 2 * Padding - detailIndent;
                    var lines = Wrap($"{label}: {row[detail.Index]}", lineWidth, bodyFont, measure);
                    var continued = Wrap($"{itemName} · {label} 계속", lineWidth, headerFont, measure)[0];
                    AppendRow([lines], fullWidth: true, continued, itemPage);
                    itemPage = pages.Count;
                }
            }
            rowNumber++;
        }

        void AppendRow(string[][] cells, bool fullWidth, string? continued = null, int itemPage = 0)
        {
            var lineCount = cells.Max(lines => lines.Length);
            for (var start = 0; start < lineCount;)
            {
                var label = start > 0 || pages.Count != itemPage ? continued : null;
                if (remainingHeight < RowHeight(label is null ? 1 : 2))
                {
                    StartPage();
                    label = continued;
                }
                var labelLines = label is null ? 0 : 1;
                var count = Math.Min(lineCount - start, (int)((remainingHeight - 2 * Padding) / LineHeight) - labelLines);
                pages[^1].Add(new(cells, start, count, rowNumber % 2 != 0, fullWidth, label, IsDetail: continued is not null));
                remainingHeight -= RowHeight(count + labelLines);
                start += count;
            }
        }

        void StartPage()
        {
            pages.Add([]);
            remainingHeight = rowArea;
        }
    }

    private static double RowHeight(int lines) => 2 * Padding + LineHeight * lines;

    private static string[] Wrap(string text, double width, XFont font, XGraphics measure)
    {
        var result = new List<string>();
        foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ").Split('\n'))
        {
            if (measure.MeasureString(line, font).Width <= width)
            {
                result.Add(line);
                continue;
            }

            var starts = StringInfo.ParseCombiningCharacters(line);
            for (var start = 0; start < starts.Length;)
            {
                var low = start + 1;
                var high = starts.Length;
                var end = low;
                while (low <= high)
                {
                    var count = (low + high) / 2;
                    if (measure.MeasureString(Section(count), font).Width <= width)
                    {
                        end = count;
                        low = count + 1;
                    }
                    else high = count - 1;
                }

                // Prefer a word boundary when at least half of the line would remain filled.
                if (end < starts.Length)
                    for (var split = end; split > start + (end - start) / 2; split--)
                        if (char.IsWhiteSpace(line[starts[split - 1]]))
                        {
                            end = split;
                            break;
                        }
                result.Add(Section(end).TrimEnd());
                start = end;

                string Section(int endIndex) => line[starts[start]..(endIndex < starts.Length ? starts[endIndex] : line.Length)];
            }
        }
        return [.. result];
    }

    private void DrawPage(XGraphics graphics, int pageIndex)
    {
        graphics.DrawRectangle(XBrushes.White, 0, 0, Paper.Width, Paper.Height);
        var contentWidth = Paper.Width - 2 * margin;
        var titleBox = new XRect(margin, margin, contentWidth, TitleHeight);
        graphics.DrawString(title, titleFont, TextBrush, titleBox, XStringFormats.TopLeft);
        var y = margin + TitleHeight;
        if (headerLines > 0) DrawRow(new(headers, 0, headerLines, false), headerFont, TableHeader);
        foreach (var row in pages[pageIndex]) DrawRow(row, bodyFont, row.Alternate ? AlternateRow : XBrushes.White);

        var footer = new XRect(margin, Paper.Height - margin - FooterHeight + 4, contentWidth, FooterHeight - 4);
        graphics.DrawString($"{pageIndex + 1} / {PageCount}", bodyFont, TextBrush, footer, XStringFormats.TopRight);

        void DrawRow(RowSlice row, XFont font, XBrush fill)
        {
            var labelLines = row.Label is null ? 0 : 1;
            var height = RowHeight(row.Count + labelLines);
            var x = margin;
            for (var column = 0; column < row.Cells.Length; column++)
            {
                var cell = new XRect(x, y, row.FullWidth ? tableWidth : widths[column], height);
                graphics.DrawRectangle(Rule, fill, cell);
                var state = graphics.Save();
                graphics.IntersectClip(cell);
                var indent = row.IsDetail ? detailIndent : 0;
                if (row.IsDetail)
                {
                    graphics.DrawRectangle(DetailGutter, x + 0.5, y + 0.5, indent - 0.5, height - 1);
                    graphics.DrawRectangle(DetailMarker, x + indent / 2 - 1, y + Padding, 2, height - 2 * Padding);
                }
                if (row.Label is not null)
                {
                    var heading = new XRect(x + Padding + indent, y + Padding, cell.Width - 2 * Padding - indent, LineHeight);
                    graphics.DrawString(row.Label, headerFont, TextBrush, heading, XStringFormats.TopLeft);
                }
                var lines = row.Cells[column];
                for (var line = 0; line < row.Count && row.Start + line < lines.Length; line++)
                {
                    var value = lines[row.Start + line];
                    if (value.Length == 0) continue;
                    var box = new XRect(x + Padding + indent, y + Padding + (line + labelLines) * LineHeight, cell.Width - 2 * Padding - indent, LineHeight);
                    graphics.DrawString(value, font, TextBrush, box, XStringFormats.TopLeft);
                }
                graphics.Restore(state);
                x += cell.Width;
            }
            y += height;
        }
    }

    private DrawingVisual DrawVisual(int pageIndex)
    {
        var visual = new DrawingVisual();
        using (var graphics = XGraphics.FromDrawingContext(visual.RenderOpen(), Paper, XGraphicsUnit.Point))
            DrawPage(graphics, pageIndex);
        return visual;
    }

    public BitmapSource RenderImage(int pageIndex, double dpi)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Round(Paper.Width * dpi / 72),
            (int)Math.Round(Paper.Height * dpi / 72), dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(DrawVisual(pageIndex));
        bitmap.Freeze();
        return bitmap;
    }

    public void SavePdf(string path, bool overwrite) => WriteFile(path, overwrite, temporary =>
    {
        using var pdf = new PdfDocument();
        pdf.Info.Title = title;
        for (var index = 0; index < PageCount; index++)
        {
            var page = pdf.AddPage();
            page.Width = XUnit.FromPoint(Paper.Width);
            page.Height = XUnit.FromPoint(Paper.Height);
            using var graphics = XGraphics.FromPdfPage(page);
            DrawPage(graphics, index);
        }
        pdf.Save(temporary);
    });

    public static void SaveText(string path, IReadOnlyList<PrintColumn> columns, IEnumerable<string[]> rows, bool overwrite) =>
        WriteFile(path, overwrite, temporary =>
    {
        using var writer = new StreamWriter(temporary, false, new UTF8Encoding(true));
        var first = true;
        foreach (var row in rows)
        {
            if (!first) writer.WriteLine();
            first = false;
            foreach (var column in columns)
            {
                var value = row[column.Index];
                writer.Write(column.Header.ReplaceLineEndings(" "));
                writer.Write(':');
                if (value.Length > 0)
                {
                    writer.Write(' ');
                    writer.Write(value.ReplaceLineEndings(writer.NewLine + "  "));
                }
                writer.WriteLine();
            }
        }
    });

    public string[] OutputImagePaths(string path)
    {
        if (PageCount == 1) return [path];
        var extension = Path.GetExtension(path);
        var basePath = path[..^extension.Length];
        var format = $"D{Math.Max(2, PageCount.ToString(CultureInfo.InvariantCulture).Length)}";
        return Enumerable.Range(1, PageCount).Select(page => $"{basePath}-{page.ToString(format, CultureInfo.InvariantCulture)}{extension}").ToArray();
    }

    public void SaveImage(int pageIndex, string path, bool jpeg, bool overwrite) => WriteFile(path, overwrite, temporary =>
    {
        BitmapEncoder encoder = jpeg ? new JpegBitmapEncoder { QualityLevel = 95 } : new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(RenderImage(pageIndex, 300)));
        using var stream = File.Create(temporary);
        encoder.Save(stream);
    });

    private static void WriteFile(string path, bool overwrite, Action<string> write)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".bom-print-{Guid.NewGuid():N}.tmp");
        try
        {
            write(temporary);
            File.Move(temporary, path, overwrite);
        }
        finally { File.Delete(temporary); }
    }

    public DocumentPaginator CreatePaginator(Size paper, Rect printable) => new Paginator(this, paper, printable);

    private sealed record RowSlice(string[][] Cells, int Start, int Count, bool Alternate, bool FullWidth = false,
        string? Label = null, bool IsDetail = false);

    private sealed class Paginator(BomPrintLayout layout, Size paper, Rect printable) : DocumentPaginator
    {
        public override bool IsPageCountValid => true;
        public override int PageCount => layout.PageCount;
        public override Size PageSize { get; set; } = paper;
        public override IDocumentPaginatorSource Source => null!;

        public override DocumentPage GetPage(int pageNumber)
        {
            if (pageNumber < 0 || pageNumber >= PageCount) return DocumentPage.Missing;
            var visual = layout.DrawVisual(pageNumber);
            var source = layout.PaperDips;
            var scale = Math.Min(1, Math.Min(printable.Width / source.Width, printable.Height / source.Height));
            var x = printable.X + (printable.Width - source.Width * scale) / 2;
            var y = printable.Y + (printable.Height - source.Height * scale) / 2;
            visual.Transform = new MatrixTransform(scale, 0, 0, scale, x, y);
            return new(visual, PageSize, new Rect(PageSize), printable);
        }
    }
}
