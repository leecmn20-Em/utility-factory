using System.IO;
using System.Text.Json;

namespace BomEditor;

internal readonly record struct BomCell(JsonValueKind Kind, string? Value = null)
{
    public string Text => Value ?? "";

    public static BomCell FromText(string text) => new(JsonValueKind.String, text);

    public static BomCell FromJson(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => FromText(value.GetString()!),
        JsonValueKind.Null => new(JsonValueKind.Null),
        _ => new(value.ValueKind, value.GetRawText()),
    };

    public BomCell Edit(string text)
    {
        if (text == Text) return this;
        if (Kind is JsonValueKind.String or JsonValueKind.Undefined or JsonValueKind.Null) return FromText(text);
        if (text.Length == 0) return new(JsonValueKind.Null);

        var expected = Kind switch
        {
            JsonValueKind.Number => "JSON 숫자",
            JsonValueKind.True or JsonValueKind.False => "true 또는 false",
            JsonValueKind.Object => "JSON 객체",
            _ => "JSON 배열",
        };
        try
        {
            using var parsed = JsonDocument.Parse(text);
            var kind = parsed.RootElement.ValueKind;
            if (kind == Kind || ((Kind is JsonValueKind.True or JsonValueKind.False) && (kind is JsonValueKind.True or JsonValueKind.False)))
                return FromJson(parsed.RootElement);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{expected} 값을 입력해 주세요.", ex);
        }
        throw new InvalidDataException($"{expected} 값을 입력해 주세요.");
    }
}
