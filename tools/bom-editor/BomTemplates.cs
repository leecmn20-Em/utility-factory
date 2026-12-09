using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using System.Threading;

namespace BomEditor;

internal static class BomTemplates
{
    public const string FileName = ".bom-templates.json";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    public static bool IsTemplateFile(string path) => string.Equals(Path.GetFileName(path), FileName, StringComparison.OrdinalIgnoreCase);

    public static Dictionary<string, string[]> Load(string folder)
    {
        var templates = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var path = Path.Combine(folder, FileName);
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            if (json.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
            foreach (var property in json.RootElement.EnumerateObject())
            {
                if (string.IsNullOrWhiteSpace(property.Name) || property.Value.ValueKind != JsonValueKind.Array)
                    throw new JsonException();
                var headers = property.Value.EnumerateArray().Select(header => header.GetString() ?? throw new JsonException()).ToArray();
                if (headers.Length == 0 || !templates.TryAdd(property.Name, headers)) throw new JsonException();
            }
            return templates;
        }
        catch (FileNotFoundException) { return templates; }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException($"{FileName}에서 양식을 읽을 수 없습니다.", ex);
        }
    }

    public static void Save(string folder, string name, string[] headers, bool overwrite)
    {
        if (string.IsNullOrWhiteSpace(name) || headers.Length == 0)
            throw new InvalidDataException("양식 이름과 열을 하나 이상 입력해 주세요.");

        // Lock the read-modify-write so separate editor windows can save different names safely.
        var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(directory.ToUpperInvariant())));
        using var mutex = new Mutex(false, $"BomEditor.Templates.{key}");
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(3))) throw new IOException("다른 창이 양식을 저장 중입니다. 다시 시도해 주세요.");
        }
        catch (AbandonedMutexException) { /* The previous writer exited and this thread acquired the mutex. */ }

        try
        {
            var templates = Load(directory);
            if (!overwrite && templates.ContainsKey(name)) throw new IOException($"'{name}' 양식이 이미 있습니다.");
            templates[name] = headers;
            var target = Path.Combine(directory, FileName);
            var temporary = Path.Combine(directory, $".bom-templates-{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(templates, JsonOptions));
                File.Move(temporary, target, overwrite: true);
            }
            finally { File.Delete(temporary); }
        }
        finally { mutex.ReleaseMutex(); }
    }
}
