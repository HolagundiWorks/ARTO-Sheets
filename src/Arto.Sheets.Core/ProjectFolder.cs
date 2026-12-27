using System.Text.Json;
using Arto.Cad;

namespace Arto.Sheets;

/// <summary>
/// A project's folder: ARTO Draft's drawings and the drawing database that ARTO, ARTO Draft and ARTO Sheets share.
/// Sheets and issues are rows of that database, so the register in ARTO sees them.
/// </summary>
public sealed class ProjectFolder
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
    private readonly Dictionary<string, (DateTime Written, Drawing Drawing)> loaded = new(StringComparer.OrdinalIgnoreCase);

    public string Folder { get; }
    public string Database { get; }

    private ProjectFolder(string folder, string database) => (Folder, Database) = (folder, database);

    /// <summary>Opens a folder, making its drawing database when it has none, by the name ARTO Draft would give it.</summary>
    public static ProjectFolder Open(string folder)
    {
        folder = Path.GetFullPath(folder);
        if (!Directory.Exists(folder)) throw new InvalidOperationException("That folder is not there.");
        var found = Directory.GetFiles(folder, "*" + SharedDatabase.Extension);
        if (found.Length > 1) throw new InvalidOperationException("The folder holds more than one drawing database; keep one.");
        var database = found.Length == 1 ? found[0]
            : Path.Combine(folder, new DirectoryInfo(folder).Name + SharedDatabase.Extension);
        if (found.Length == 0) SharedDatabase.Create(database);
        return new(folder, database);
    }

    public IReadOnlyList<string> Drawings() => Directory.GetFiles(Folder, "*.dxf").Select(f => Path.GetFileName(f))
        .Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>A drawing as last saved by ARTO Draft; read again when the file changes.</summary>
    public Drawing Drawing(string name)
    {
        // A name, never a path out of the folder.
        if (name.Length == 0 || Path.GetFileName(name) != name) throw new InvalidOperationException("Choose a drawing of this project.");
        var path = Path.Combine(Folder, name);
        if (!File.Exists(path)) throw new InvalidOperationException($"{name} is not in the project folder.");
        var written = File.GetLastWriteTimeUtc(path);
        if (loaded.TryGetValue(name, out var held) && held.Written == written) return held.Drawing;
        var drawing = Dxf.Read(File.ReadAllBytes(path)).Drawing;
        loaded[name] = (written, drawing);
        return drawing;
    }

    private Dictionary<string, string> Rows()
    {
        using var db = SharedDatabase.Connect(Database);
        using var transaction = db.BeginTransaction();
        return SharedDatabase.Read(db, transaction);
    }

    private static T From<T>(string payload) => JsonSerializer.Deserialize<T>(payload, Options)
        ?? throw new InvalidDataException("A row of the drawing database is empty.");

    public long Version => SharedDatabase.Revision(Database);

    /// <summary>
    /// The PDF an issue wrote, when it is still in the project. The row is checked, since it could say anything: only a
    /// PDF inside the folder is given.
    /// </summary>
    public string? IssuedFile(Issue issue, int index)
    {
        if (index < 0 || index >= issue.Files.Count) return null;
        var file = issue.Files[index];
        if (Path.GetFileName(file) != file || !file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return null;
        var path = Path.GetFullPath(Path.Combine(Folder, issue.Folder, file));
        return path.StartsWith(Folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            && File.Exists(path) ? path : null;
    }

    /// <summary>The project, client and firm details.</summary>
    public IReadOnlyDictionary<string, string> Details() => Rows().Where(r => r.Key.StartsWith("project/", StringComparison.Ordinal))
        .ToDictionary(r => r.Key[8..], r => From<string>(r.Value), StringComparer.Ordinal);

    public IReadOnlyList<Specification> Specifications() => Rows().Where(r => r.Key.StartsWith("spec/", StringComparison.Ordinal))
        .Select(r => From<Specification>(r.Value)).OrderBy(s => s.Code, StringComparer.OrdinalIgnoreCase).ToList();

    public IReadOnlyList<Sheet> Sheets() => Rows().Where(r => r.Key.StartsWith("sheet/", StringComparison.Ordinal))
        .Select(r => From<Sheet>(r.Value)).OrderBy(s => s.Number, StringComparer.OrdinalIgnoreCase).ToList();

    public IReadOnlyList<Issue> Issues() => Rows().Where(r => r.Key.StartsWith("issue/", StringComparison.Ordinal))
        .OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => From<Issue>(r.Value)).ToList();

    /// <param name="was">The sheet's earlier number, when it is being renumbered.</param>
    public void Save(Sheet sheet, string? was = null)
    {
        if (sheet.Number.Trim().Length == 0 || sheet.Number.Length > 20 || sheet.Number.Contains('/'))
            throw new InvalidOperationException("Give the sheet a number of up to 20 characters, such as A-101.");
        if (!Plot.Papers.ContainsKey(sheet.Paper)) throw new InvalidOperationException("Choose A4, A3, A2, A1 or A0.");
        Write((db, transaction, rows) =>
        {
            var renumbered = was is not null && was != sheet.Number;
            if ((was is null || renumbered) && rows.ContainsKey("sheet/" + sheet.Number))
                throw new InvalidOperationException($"There is a sheet {sheet.Number} already.");
            if (renumbered) SharedDatabase.Put(db, transaction, "sheet/" + was, null);
            SharedDatabase.Put(db, transaction, "sheet/" + sheet.Number, JsonSerializer.Serialize(sheet, Options));
        });
    }

    /// <summary>The title blocks this project's sheets use.</summary>
    public IReadOnlyList<PlateTemplate> Plates() => Rows().Where(r => r.Key.StartsWith("titleblock/", StringComparison.Ordinal))
        .Select(r => From<PlateTemplate>(r.Value)).OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();

    public void Save(PlateTemplate template)
    {
        template = template.Checked();
        Write((db, transaction, rows) =>
        {
            foreach (var key in rows.Keys.Where(k => k.Equals("titleblock/" + template.Name, StringComparison.OrdinalIgnoreCase)))
                SharedDatabase.Put(db, transaction, key, null);
            SharedDatabase.Put(db, transaction, "titleblock/" + template.Name, JsonSerializer.Serialize(template, Options));
        });
    }

    public void DeletePlate(string name) => Write((db, transaction, _) => SharedDatabase.Put(db, transaction, "titleblock/" + name, null));

    public void Delete(string number) => Write((db, transaction, _) => SharedDatabase.Put(db, transaction, "sheet/" + number, null));

    /// <summary>Records an issue and puts its revision on the sheets that went out, all at once.</summary>
    internal void Record(Issue issue, IReadOnlyList<Sheet> sheets) => Write((db, transaction, _) =>
    {
        foreach (var sheet in sheets) SharedDatabase.Put(db, transaction, "sheet/" + sheet.Number, JsonSerializer.Serialize(sheet, Options));
        SharedDatabase.Put(db, transaction, $"issue/{DateTime.UtcNow:yyyyMMddHHmmssfff}", JsonSerializer.Serialize(issue, Options));
    });

    private void Write(Action<Microsoft.Data.Sqlite.SqliteConnection, Microsoft.Data.Sqlite.SqliteTransaction, Dictionary<string, string>> work)
    {
        using var db = SharedDatabase.Connect(Database);
        using var transaction = db.BeginTransaction(deferred: false);
        work(db, transaction, SharedDatabase.Read(db, transaction));
        transaction.Commit();
    }
}
