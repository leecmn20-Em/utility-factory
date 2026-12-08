using System.IO;
using System.Text;

namespace BomEditor;

internal sealed class CsvDocument(string[] headers, List<string[]> rows, string newLine, bool finalNewLine, bool hasBom)
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly byte[] Bom = Encoding.UTF8.GetPreamble();
    private byte[]? savedBytes;

    public string[] Headers { get; } = headers;
    public List<string[]> Rows { get; } = rows;
    public string? FilePath { get; private set; }

    public static CsvDocument Create() => new(["품번", "품명", "수량", "비고"], [], "\r\n", true, true);

    public static CsvDocument Open(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var hasBom = bytes.AsSpan().StartsWith(Bom);
        string text;
        try { text = Utf8.GetString(bytes.AsSpan(hasBom ? Bom.Length : 0)); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("UTF-8 CSV 파일을 선택해 주세요.", ex); }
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
        return new(headers, records, newLine, finalNewLine, hasBom)
        {
            FilePath = Path.GetFullPath(path),
            savedBytes = bytes,
        };
    }

    public void Save(string path, IEnumerable<string[]> editedRows)
    {
        path = Path.GetFullPath(path);
        var records = editedRows.Prepend(Headers).Select(row => row is [""] ? "\"\"" : string.Join(',', row.Select(Quote)));
        var text = string.Join(newLine, records) + (finalNewLine ? newLine : "");
        var body = Utf8.GetBytes(text);
        byte[] bytes = hasBom ? [.. Bom, .. body] : body;
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".bom-editor-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temporary, bytes);
            if (string.Equals(FilePath, path, StringComparison.OrdinalIgnoreCase))
            {
                if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(savedBytes))
                    throw new IOException("다른 곳에서 파일이 바뀌었습니다. 다른 이름으로 저장한 뒤 원본을 다시 열어 주세요.");
                File.Replace(temporary, path, null);
            }
            else
            {
                File.Move(temporary, path, overwrite: true);
            }
        }
        finally
        {
            File.Delete(temporary);
        }
        FilePath = path;
        savedBytes = bytes;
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
