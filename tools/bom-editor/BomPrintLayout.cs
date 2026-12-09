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

internal sealed record PrintColumn(int Index, string Header, double Width);

internal sealed class BomPrintLayout
{
    private const double DipsPerPoint = 96.0 / 72.0;
    private const double Padding = 5;
    private const double LineHeight = 15;
    private const double TitleHeight = 30;
    private const double FooterHeight = 20;
    private static readonly XSolidBrush TableHeader = new(XColor.FromArgb(231, 236, 244));
    private static readonly XSolidBrush AlternateRow = new(XColor.FromArgb(247, 249, 252));
    private static readonly XSolidBrush TextBrush = new(XColor.FromArgb(26, 33, 47));
    private static readonly XPen Rule = new(XColor.FromArgb(186, 197, 212), 0.5);
    private readonly XFont bodyFont = new("Malgun Gothic", 9);
    private readonly XFont headerFont = new("Malgun Gothic", 9, XFontStyleEx.Bold);
    private readonly XFont titleFont = new("Malgun Gothic", 15, XFontStyleEx.Bold);
    private readonly double margin;
    private readonly string title;
    private readonly double[] widths;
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
        var totalWidth = columns.Sum(column => column.Width);
        if (!fitWidth && totalWidth > availableWidth)
            throw new InvalidOperationException("표가 용지보다 넓습니다. 너비 맞춤을 켜거나 열 너비를 줄여 주세요.");

        var scale = fitWidth ? availableWidth / totalWidth : 1;
        widths = columns.Select(column => column.Width * scale).ToArray();
        if (widths.Min() < 21)
            throw new InvalidOperationException("일부 열이 너무 좁습니다. 가로 용지를 쓰거나 표시할 열을 줄여 주세요.");

        using var measure = XGraphics.CreateMeasureContext(Paper, XGraphicsUnit.Point, XPageDirection.Downwards);
        this.title = Wrap(title, availableWidth, titleFont, measure)[0];
        headers = columns.Select((column, index) => Wrap(column.Header, widths[index] - 2 * Padding, headerFont, measure)).ToArray();
        headerLines = headers.Max(lines => lines.Length);
        var rowArea = Paper.Height - 2 * margin - TitleHeight - FooterHeight - RowHeight(headerLines);
        if (rowArea < RowHeight(1)) throw new InvalidOperationException("열 제목이 너무 높습니다. 열 너비를 늘려 주세요.");

        var remainingHeight = rowArea;
        var rowNumber = 0;
        foreach (var row in rows)
        {
            var cells = columns.Select((column, index) => Wrap(row[column.Index], widths[index] - 2 * Padding, bodyFont, measure)).ToArray();
            var lineCount = cells.Max(lines => lines.Length);
            if (RowHeight(lineCount) <= rowArea && RowHeight(lineCount) > remainingHeight) StartPage();

            for (var start = 0; start < lineCount;)
            {
                if (remainingHeight < RowHeight(1)) StartPage();
                var count = Math.Min(lineCount - start, (int)((remainingHeight - 2 * Padding) / LineHeight));
                pages[^1].Add(new(cells, start, count, rowNumber % 2 != 0));
                remainingHeight -= RowHeight(count);
                start += count;
            }
            rowNumber++;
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
        DrawRow(new(headers, 0, headerLines, false), headerFont, TableHeader);
        foreach (var row in pages[pageIndex]) DrawRow(row, bodyFont, row.Alternate ? AlternateRow : XBrushes.White);

        var footer = new XRect(margin, Paper.Height - margin - FooterHeight + 4, contentWidth, FooterHeight - 4);
        graphics.DrawString($"{pageIndex + 1} / {PageCount}", bodyFont, TextBrush, footer, XStringFormats.TopRight);

        void DrawRow(RowSlice row, XFont font, XBrush fill)
        {
            var height = RowHeight(row.Count);
            var x = margin;
            for (var column = 0; column < widths.Length; column++)
            {
                var cell = new XRect(x, y, widths[column], height);
                graphics.DrawRectangle(Rule, fill, cell);
                var state = graphics.Save();
                graphics.IntersectClip(cell);
                var lines = row.Cells[column];
                for (var line = 0; line < row.Count && row.Start + line < lines.Length; line++)
                {
                    var value = lines[row.Start + line];
                    if (value.Length == 0) continue;
                    var box = new XRect(x + Padding, y + Padding + line * LineHeight, cell.Width - 2 * Padding, LineHeight);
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

    public void SaveText(string path, bool overwrite) => WriteFile(path, overwrite, temporary =>
    {
        var textWidths = widths.Select(width => (int)Math.Ceiling((width - 2 * Padding) / 5)).ToArray();
        var header = new RowSlice(headers, 0, headerLines, false);
        foreach (var row in pages.SelectMany(page => page).Prepend(header))
            for (var column = 0; column < widths.Length; column++)
                foreach (var line in row.Cells[column].Skip(row.Start).Take(row.Count))
                    textWidths[column] = Math.Max(textWidths[column], TextWidth(line));

        using var writer = new StreamWriter(temporary, false, new UTF8Encoding(true));
        var separator = "+" + string.Join("+", textWidths.Select(width => new string('-', width + 2))) + "+";
        for (var index = 0; index < PageCount; index++)
        {
            if (index > 0) writer.WriteLine();
            writer.WriteLine($"{title}  [{index + 1} / {PageCount}]");
            writer.WriteLine(separator);
            WriteRow(header);
            writer.WriteLine(separator);
            foreach (var row in pages[index])
            {
                WriteRow(row);
                writer.WriteLine(separator);
            }
        }

        void WriteRow(RowSlice row)
        {
            for (var line = 0; line < row.Count; line++)
            {
                writer.Write('|');
                for (var column = 0; column < textWidths.Length; column++)
                {
                    var lines = row.Cells[column];
                    var value = row.Start + line < lines.Length ? lines[row.Start + line] : "";
                    writer.Write(' ');
                    writer.Write(value);
                    writer.Write(new string(' ', textWidths[column] - TextWidth(value) + 1));
                    writer.Write('|');
                }
                writer.WriteLine();
            }
        }
    });

    private static int TextWidth(string text)
    {
        var width = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format)
                continue;
            width += rune.Value is >= 0x1100 and <= 0x115F or >= 0x2E80 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3
                or >= 0xF900 and <= 0xFAFF or >= 0xFE30 and <= 0xFE6F or >= 0xFF01 and <= 0xFF60
                or >= 0x1F300 and <= 0x1FAFF or >= 0x20000 and <= 0x3FFFD ? 2 : 1;
        }
        return width;
    }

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

    private sealed record RowSlice(string[][] Cells, int Start, int Count, bool Alternate);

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
