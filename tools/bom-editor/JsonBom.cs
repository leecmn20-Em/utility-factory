using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace BomEditor;

internal static class JsonBom
{
    public static (string[] Headers, List<BomCell[]> Rows) Read(string text, string[] defaultHeaders)
    {
        try
        {
            using var json = JsonDocument.Parse(text);
            if (json.RootElement.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("JSON은 BOM 행 객체의 배열이어야 합니다.");

            var columns = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in json.RootElement.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("JSON 배열의 각 항목은 BOM 행 객체여야 합니다.");

                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var field in row.EnumerateObject())
                {
                    var name = field.Name;
                    if (!names.Add(name))
                        throw new InvalidDataException($"JSON 행에 '{name}' 필드가 중복됩니다.");
                    columns.TryAdd(name, columns.Count);
                }
            }

            var headers = columns.Count == 0 ? defaultHeaders : columns.OrderBy(column => column.Value).Select(column => column.Key).ToArray();
            var rows = new List<BomCell[]>(json.RootElement.GetArrayLength());
            foreach (var row in json.RootElement.EnumerateArray())
            {
                var cells = new BomCell[headers.Length];
                foreach (var field in row.EnumerateObject()) cells[columns[field.Name]] = BomCell.FromJson(field.Value);
                rows.Add(cells);
            }
            return (headers, rows);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException($"JSON 파일을 읽을 수 없습니다. {ex.Message}", ex);
        }
    }

    public static byte[] Write(string[] headers, IEnumerable<BomCell[]> rows, bool preserveTypes)
    {
        if (headers.Distinct(StringComparer.Ordinal).Count() != headers.Length)
            throw new InvalidDataException("중복된 열 이름이 있어 JSON으로 저장할 수 없습니다.");

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new()
        {
            Indented = true,
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        }))
        {
            writer.WriteStartArray();
            foreach (var row in rows)
            {
                writer.WriteStartObject();
                for (var index = 0; index < headers.Length; index++)
                {
                    var cell = row[index];
                    if (!preserveTypes || cell.Kind == JsonValueKind.String)
                        writer.WriteString(headers[index], cell.Text);
                    else if (cell.Kind != JsonValueKind.Undefined)
                    {
                        writer.WritePropertyName(headers[index]);
                        if (cell.Kind == JsonValueKind.Null) writer.WriteNullValue();
                        else writer.WriteRawValue(cell.Text);
                    }
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }
}
