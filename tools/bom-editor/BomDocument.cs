using System.IO;
using System.Text;

namespace BomEditor;

internal enum BomFormat { Csv, Json }

internal sealed class BomDocument(string[] headers, List<BomCell[]> rows, BomFormat format)
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly byte[] Bom = Encoding.UTF8.GetPreamble();
    private CsvStyle csvStyle = CsvStyle.Default;
    private bool jsonHasBom;
    private byte[]? savedBytes;

    public string[] Headers { get; set; } = headers;
    public List<BomCell[]> Rows { get; } = rows;
    public string? FilePath { get; private set; }
    public BomFormat Format { get; private set; } = format;

    public static BomDocument Create(string[]? headers = null) => new(headers is null ? DefaultHeaders() : [.. headers], [], BomFormat.Csv);

    public static BomFormat? FormatOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".csv" => BomFormat.Csv,
        ".json" => BomFormat.Json,
        _ => null,
    };

    public static BomDocument Open(string path)
    {
        var format = GetFormat(path);
        var bytes = File.ReadAllBytes(path);
        var hasBom = bytes.AsSpan().StartsWith(Bom);
        string text;
        try { text = Utf8.GetString(bytes.AsSpan(hasBom ? Bom.Length : 0)); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("UTF-8 파일을 선택해 주세요.", ex); }

        BomDocument document;
        if (format == BomFormat.Csv)
        {
            var (headers, rows, style) = CsvDocument.Read(text, hasBom);
            document = new(headers, rows, format) { csvStyle = style };
        }
        else
        {
            var (headers, rows) = JsonBom.Read(text, DefaultHeaders());
            document = new(headers, rows, format) { jsonHasBom = hasBom };
        }

        document.FilePath = Path.GetFullPath(path);
        document.savedBytes = bytes;
        return document;
    }

    public void Save(string path, IEnumerable<BomCell[]> editedRows)
    {
        if (BomTemplates.IsTemplateFile(path))
            throw new InvalidDataException($"{BomTemplates.FileName}은 열 양식 저장 파일입니다. 다른 이름을 골라 주세요.");
        path = Path.GetFullPath(path);
        var format = GetFormat(path);
        var hasBom = format == BomFormat.Csv ? csvStyle.HasBom : jsonHasBom;
        var body = format == BomFormat.Csv
            ? Utf8.GetBytes(CsvDocument.Write(Headers, editedRows, csvStyle))
            : JsonBom.Write(Headers, editedRows, preserveTypes: Format == BomFormat.Json);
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
        Format = format;
        savedBytes = bytes;
    }

    public void Rename(string stem)
    {
        var source = FilePath ?? throw new InvalidOperationException("먼저 BOM을 저장해 주세요.");
        var destination = Path.Combine(Path.GetDirectoryName(source)!, ValidateName(stem) + Path.GetExtension(source));
        if (string.Equals(source, destination, StringComparison.Ordinal)) return;
        if (BomTemplates.IsTemplateFile(destination))
            throw new InvalidDataException($"{BomTemplates.FileName}은 열 양식 저장 파일입니다. 다른 이름을 골라 주세요.");

        File.Move(source, destination);
        FilePath = destination;
    }

    public static string ValidateName(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("폴더 구분자나 특수문자를 제외하고 파일 이름을 입력해 주세요.");
        return name;
    }

    private static string[] DefaultHeaders() => ["품번", "품명", "수량", "비고"];

    private static BomFormat GetFormat(string path) => FormatOf(path)
        ?? throw new InvalidDataException("파일 이름을 .csv 또는 .json으로 끝내 주세요.");
}
