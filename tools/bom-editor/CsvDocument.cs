using System.IO;
using System.Text;

namespace BomEditor;

internal readonly record struct CsvStyle(string NewLine, bool FinalNewLine, bool HasBom)
{
    public static CsvStyle Default { get; } = new("\r\n", true, true);
}

internal static class CsvDocument
{
    public static (string[] Headers, List<BomCell[]> Rows, CsvStyle Style) Read(string text, bool hasBom)
    {
        if (text.Contains('\0')) throw new InvalidDataException("UTF-8 CSV 파일을 선택해 주세요.");
        var (records, newLine, finalNewLine) = ReadRecords(text, ',');
        if (records.Count == 0) throw new InvalidDataException("CSV에 열 이름을 담은 첫 행이 필요합니다.");
        var headers = records[0];
        for (var index = 1; index < records.Count; index++)
        {
            if (records[index].Length != headers.Length)
                throw new InvalidDataException($"CSV의 {index + 1}번째 레코드에 열이 {headers.Length}개 있어야 합니다.");
        }
        records.RemoveAt(0);
        return (headers, records.ConvertAll(row => Array.ConvertAll(row, BomCell.FromText)), new(newLine, finalNewLine, hasBom));
    }

    public static string Write(string[] headers, IEnumerable<BomCell[]> rows, CsvStyle style)
    {
        var records = rows.Select(row => Array.ConvertAll(row, cell => cell.Text)).Prepend(headers)
            .Select(row => row is [""] ? "\"\"" : string.Join(',', row.Select(Quote)));
        var text = string.Join(style.NewLine, records) + (style.FinalNewLine ? style.NewLine : "");
        if (text.Contains('\0')) throw new InvalidDataException("NUL 문자가 포함된 값은 CSV로 저장할 수 없습니다.");
        return text;
    }

    public static List<string[]> Parse(string text, char delimiter) => ReadRecords(text, delimiter).Records;

    private static (List<string[]> Records, string NewLine, bool FinalNewLine) ReadRecords(string text, char delimiter)
    {
        var records = new List<string[]>();
        var fields = new List<string>();
        string? newLine = null;
        var index = 0;
        var finalNewLine = false;
        while (index < text.Length)
        {
            fields.Add(ReadField(text, delimiter, ref index, records.Count + 1));
            finalNewLine = false;
            if (index == text.Length) break;
            switch (text[index++])
            {
                case '\r':
                case '\n':
                    var start = index - 1;
                    if (text[start] == '\r' && index < text.Length && text[index] == '\n') index++;
                    newLine ??= text[start..index];
                    finalNewLine = true;
                    records.Add([.. fields]);
                    fields.Clear();
                    break;
                default:
                    if (text[index - 1] != delimiter) throw InvalidQuote(records.Count + 1);
                    if (index == text.Length) fields.Add("");
                    break;
            }
        }
        if (fields.Count > 0) records.Add([.. fields]);
        return (records, newLine ?? "\r\n", finalNewLine);
    }

    private static string ReadField(string text, char delimiter, ref int index, int record)
    {
        if (text[index] != '"')
        {
            var start = index;
            while (index < text.Length && text[index] != delimiter && text[index] is not ('\r' or '\n'))
            {
                if (text[index++] == '"') throw InvalidQuote(record);
            }
            return text[start..index];
        }

        index++;
        var value = new StringBuilder();
        while (index < text.Length)
        {
            var character = text[index++];
            if (character == '"')
            {
                if (index == text.Length || text[index] != '"') return value.ToString();
                index++;
            }
            value.Append(character);
        }
        throw InvalidQuote(record);
    }

    private static InvalidDataException InvalidQuote(int record) => new($"CSV의 {record}번째 레코드에서 따옴표를 확인해 주세요.");

    private static string Quote(string value) => value.AsSpan().ContainsAny(",\"\r\n")
        ? $"\"{value.Replace("\"", "\"\"")}\""
        : value;
}
