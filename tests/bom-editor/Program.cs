using System.Text;
using BomEditor;

var folder = Directory.CreateTempSubdirectory("bom-editor-check-");
try
{
    var path = Path.Combine(folder.FullName, "assembly.csv");
    var utf8WithBom = new UTF8Encoding(true);
    File.WriteAllText(path, "품번,설명,설명,수량\n00127,\"너트, M6\",\"첫 줄\r\n둘째 \"\"줄\"\"\",2\n00009,,,", utf8WithBom);

    var document = CsvDocument.Open(path);
    Check(document.Headers.SequenceEqual(new[] { "품번", "설명", "설명", "수량" }), "headers and their order");
    Check(document.Rows.Count == 2 && document.Rows[0].SequenceEqual(new[]
        { "00127", "너트, M6", "첫 줄\r\n둘째 \"줄\"", "2" }), "literal values and multiline quotes");
    Check(document.Rows[1].SequenceEqual(new[] { "00009", "", "", "" }), "empty trailing cells");

    document.Rows[1][3] = "3";
    document.Save(path, document.Rows);
    var saved = File.ReadAllBytes(path);
    Check(saved.AsSpan().StartsWith(utf8WithBom.GetPreamble()), "UTF-8 BOM");
    Check(File.ReadAllText(path) == "품번,설명,설명,수량\n00127,\"너트, M6\",\"첫 줄\r\n둘째 \"\"줄\"\"\",2\n00009,,,3",
        "edited CSV preserves LF record endings and the absent final newline");
    Check(CsvDocument.Open(path).Rows[1][3] == "3", "saved CSV reopens");

    File.WriteAllText(path, "품번\nother-editor\n");
    Expect<IOException>(() => document.Save(path, document.Rows), "external edits cannot be overwritten by Save");
    Check(File.ReadAllText(path).Contains("other-editor"), "external edits are retained");

    File.WriteAllText(path, "a,b\n\"unterminated,1");
    Expect<InvalidDataException>(() => CsvDocument.Open(path), "unclosed quote");
    File.WriteAllText(path, "a,b\n1,2,3");
    Expect<InvalidDataException>(() => CsvDocument.Open(path), "unexpected columns");

    var clipboard = CsvDocument.Parse("00127\t\"a\tb\"\r\n00099\t\r\n", '\t');
    Check(clipboard.Count == 2 && clipboard[0][1] == "a\tb" && clipboard[1][1] == "", "Excel clipboard rows");

    var newPath = Path.Combine(folder.FullName, "new.csv");
    var newDocument = CsvDocument.Create();
    var rows = new[] { new[] { "00127", " ", "1", "" } };
    newDocument.Save(newPath, rows);
    Check(CsvDocument.Open(newPath).Rows.Single().SequenceEqual(rows[0]), "new CSV round trip");

    File.WriteAllText(path, "part\n00127");
    var singleColumn = CsvDocument.Open(path);
    singleColumn.Save(path, new[] { new[] { "" } });
    Check(CsvDocument.Open(path).Rows.Single()[0] == "", "empty final row in a single-column CSV");
    Console.WriteLine("BOM Editor CSV checks passed.");
}
finally
{
    foreach (var file in folder.GetFiles()) file.Delete();
    folder.Delete();
}

static void Check(bool success, string scenario)
{
    if (!success) throw new Exception($"Failed: {scenario}");
}

static void Expect<T>(Action action, string scenario) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception($"Failed: {scenario}");
}
