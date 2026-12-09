using System.Text;
using System.Text.Json;
using BomEditor;

var folder = Directory.CreateTempSubdirectory("bom-editor-check-");
try
{
    var path = Path.Combine(folder.FullName, "assembly.csv");
    var utf8WithBom = new UTF8Encoding(true);
    File.WriteAllText(path, "품번,설명,설명,수량\n00127,\"너트, M6\",\"첫 줄\r\n둘째 \"\"줄\"\"\",2\n00009,,,", utf8WithBom);

    var document = BomDocument.Open(path);
    Check(document.Headers.SequenceEqual(new[] { "품번", "설명", "설명", "수량" }), "headers and their order");
    Check(document.Rows.Count == 2 && Texts(document.Rows[0]).SequenceEqual(new[]
        { "00127", "너트, M6", "첫 줄\r\n둘째 \"줄\"", "2" }), "literal values and multiline quotes");
    Check(Texts(document.Rows[1]).SequenceEqual(new[] { "00009", "", "", "" }), "empty trailing cells");

    document.Rows[1][3] = BomCell.FromText("3");
    document.Save(path, document.Rows);
    var saved = File.ReadAllBytes(path);
    Check(saved.AsSpan().StartsWith(utf8WithBom.GetPreamble()), "UTF-8 BOM");
    Check(File.ReadAllText(path) == "품번,설명,설명,수량\n00127,\"너트, M6\",\"첫 줄\r\n둘째 \"\"줄\"\"\",2\n00009,,,3",
        "edited CSV preserves LF record endings and the absent final newline");
    Check(BomDocument.Open(path).Rows[1][3].Text == "3", "saved CSV reopens");

    var converted = Path.Combine(folder.FullName, "assembly.json");
    Expect<InvalidDataException>(() => document.Save(converted, document.Rows), "duplicate CSV headers cannot become JSON keys");
    Check(!File.Exists(converted) && document.FilePath == path, "failed conversion leaves the original document active");

    File.WriteAllText(path, "품번\nother-editor\n");
    Expect<IOException>(() => document.Save(path, document.Rows), "external edits cannot be overwritten by Save");
    Check(File.ReadAllText(path).Contains("other-editor"), "external edits are retained");

    File.WriteAllText(path, "a,b\n\"unterminated,1");
    Expect<InvalidDataException>(() => BomDocument.Open(path), "unclosed quote");
    File.WriteAllText(path, "a,b\n1,2,3");
    Expect<InvalidDataException>(() => BomDocument.Open(path), "unexpected columns");

    var clipboard = CsvDocument.Parse("00127\t\"a\tb\"\r\n00099\t\r\n", '\t');
    Check(clipboard.Count == 2 && clipboard[0][1] == "a\tb" && clipboard[1][1] == "", "Excel clipboard rows");

    var newPath = Path.Combine(folder.FullName, "new.csv");
    var newDocument = BomDocument.Create();
    var rows = new[] { new[] { "00127", " ", "1", "" } };
    var cells = rows.Select(row => Array.ConvertAll(row, BomCell.FromText)).ToArray();
    newDocument.Save(newPath, cells);
    Check(Texts(BomDocument.Open(newPath).Rows.Single()).SequenceEqual(rows[0]), "new CSV round trip");
    var csvBytes = File.ReadAllBytes(newPath);
    newDocument.Save(converted, cells);
    using (var json = JsonDocument.Parse(File.ReadAllBytes(converted)))
    {
        Check(json.RootElement[0].GetProperty("품번").GetString() == "00127", "CSV part number stays a string in JSON");
        Check(json.RootElement[0].GetProperty("수량").GetString() == "1", "CSV conversion does not infer types");
        Check(json.RootElement[0].GetProperty("비고").GetString() == "", "empty CSV cell becomes an empty JSON string");
    }
    Check(csvBytes.SequenceEqual(File.ReadAllBytes(newPath)) && newDocument.FilePath == converted,
        "successful conversion switches to the new file and preserves the source");

    File.WriteAllText(path, "part\n00127");
    var singleColumn = BomDocument.Open(path);
    singleColumn.Save(path, new[] { new[] { BomCell.FromText("") } });
    Check(BomDocument.Open(path).Rows.Single()[0].Text == "", "empty final row in a single-column CSV");

    File.WriteAllText(converted, "[{\"part\":\"00127\",\"qty\":1e2,\"enabled\":true,\"note\":null,\"spec\":{\"size\":2}}, {\"part\":\"00009\",\"location\":[1,2]}]", utf8WithBom);
    var typed = BomDocument.Open(converted);
    Check(typed.Headers.SequenceEqual(new[] { "part", "qty", "enabled", "note", "spec", "location" }), "JSON column union follows first occurrence");
    Check(typed.Rows[0][1].Text == "1e2" && typed.Rows[1][1].Kind == JsonValueKind.Undefined, "JSON number and absent property");
    Expect<InvalidDataException>(() => typed.Rows[0][1].Edit("wrong"), "invalid number edit is rejected");
    typed.Rows[0][1] = typed.Rows[0][1].Edit("12.50");
    typed.Rows[0][2] = typed.Rows[0][2].Edit("false");
    typed.Save(converted, typed.Rows);
    var reopened = BomDocument.Open(converted);
    Check(reopened.Rows[0][1] == new BomCell(JsonValueKind.Number, "12.50") &&
        reopened.Rows[0][2].Kind == JsonValueKind.False && reopened.Rows[0][3].Kind == JsonValueKind.Null &&
        reopened.Rows[0][4].Kind == JsonValueKind.Object && reopened.Rows[1][1].Kind == JsonValueKind.Undefined &&
        reopened.Rows[1][5].Kind == JsonValueKind.Array, "JSON save preserves edited types, null, objects, arrays and missing fields");
    var originalJson = File.ReadAllBytes(converted);
    var export = Path.Combine(folder.FullName, "export.CSV");
    typed.Save(export, typed.Rows);
    var flat = BomDocument.Open(export);
    Check(Texts(flat.Rows[0]).SequenceEqual(new[] { "00127", "12.50", "false", "", "{\"size\":2}", "" }) &&
        Texts(flat.Rows[1]).SequenceEqual(new[] { "00009", "", "", "", "", "[1,2]" }), "JSON to CSV conversion");
    Check(originalJson.SequenceEqual(File.ReadAllBytes(converted)), "JSON source survives CSV conversion");

    File.WriteAllText(converted, "[{\"a\":1,\"a\":2}]");
    Expect<InvalidDataException>(() => BomDocument.Open(converted), "duplicate JSON properties are rejected");
    File.WriteAllText(converted, "[[]]");
    Expect<InvalidDataException>(() => BomDocument.Open(converted), "JSON rows must be objects");
    File.WriteAllText(converted, "[{},{}]");
    var emptyObjects = BomDocument.Open(converted);
    Check(emptyObjects.Headers.Length > 0 && emptyObjects.Rows.Count == 2, "empty JSON objects remain editable");
    emptyObjects.Save(converted, emptyObjects.Rows);
    Check(BomDocument.Open(converted).Rows.All(row => row.All(cell => cell.Kind == JsonValueKind.Undefined)), "empty JSON rows remain empty");

    var originalHeaders = new[] { "부품 번호", "품명", "규격", "비고" };
    BomTemplates.Save(folder.FullName, "조립 명세", originalHeaders, overwrite: false);
    BomTemplates.Save(folder.FullName, "구매 목록", ["품번", "수량", "공급사"], overwrite: false);
    var templates = BomTemplates.Load(folder.FullName);
    Check(templates.Count == 2 && templates["조립 명세"].SequenceEqual(originalHeaders), "named templates share one folder file and preserve column order");
    var fromTemplate = BomDocument.Create(templates["조립 명세"]);
    Check(fromTemplate.Headers.SequenceEqual(originalHeaders) && fromTemplate.Rows.Count == 0, "templates create empty BOMs");
    Expect<IOException>(() => BomTemplates.Save(folder.FullName, "조립 명세", ["다른 열"], overwrite: false), "templates require confirmation before replacement");
    BomTemplates.Save(folder.FullName, "조립 명세", ["품번", "도면 번호"], overwrite: true);
    Check(BomTemplates.Load(folder.FullName)["조립 명세"].SequenceEqual(new[] { "품번", "도면 번호" }), "confirmed overwrite replaces one template");
    var templatePath = Path.Combine(folder.FullName, BomTemplates.FileName);
    var savedTemplates = File.ReadAllBytes(templatePath);
    Expect<InvalidDataException>(() => fromTemplate.Save(templatePath, fromTemplate.Rows), "ordinary BOM export cannot overwrite the template store");
    Check(File.ReadAllBytes(templatePath).SequenceEqual(savedTemplates), "template store survives BOM save attempt");
    File.WriteAllText(templatePath, "[]");
    Expect<InvalidDataException>(() => BomTemplates.Save(folder.FullName, "추가", ["품번"], overwrite: false), "unrecognized template file is preserved");
    Check(File.ReadAllText(templatePath) == "[]", "malformed template bytes remain intact");

    var renamed = Path.Combine(folder.FullName, "조립.v2.csv");
    var source = BomDocument.Open(newPath);
    var beforeRename = File.ReadAllBytes(newPath);
    source.Rename("조립.v2");
    Check(source.FilePath == renamed && !File.Exists(newPath) && File.ReadAllBytes(renamed).SequenceEqual(beforeRename),
        "renaming moves the original bytes and updates the active path");
    Expect<IOException>(() => source.Rename("assembly"), "rename cannot replace another BOM");
    Expect<InvalidDataException>(() => source.Rename("../outside"), "rename cannot point outside the BOM folder");
    source.Rename("조립.V2");
    var caseAdjusted = Path.Combine(folder.FullName, "조립.V2.csv");
    Check(source.FilePath == caseAdjusted && folder.EnumerateFiles().Any(file => file.Name == "조립.V2.csv"), "case-only rename applies on Windows");
    source.Rows[0][3] = BomCell.FromText("수정 뒤 저장");
    source.Save(caseAdjusted, source.Rows);
    Check(BomDocument.Open(caseAdjusted).Rows[0][3].Text == "수정 뒤 저장", "document stays editable after rename");
    Expect<InvalidDataException>(() => BomDocument.Open(converted).Rename(".bom-templates"), "rename cannot replace the template store");
    Console.WriteLine("BOM Editor CSV, JSON and conversion checks passed.");
}
finally
{
    foreach (var file in folder.GetFiles()) file.Delete();
    folder.Delete();
}

static IEnumerable<string> Texts(BomCell[] row) => row.Select(cell => cell.Text);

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
