using System.Text.Json;

namespace Arto.Sheets;

/// <summary>One row of a title block.</summary>
/// <param name="Field">What it shows: a detail such as client.name, or text, logo, north or revisions.</param>
/// <param name="Label">The small words over it, or beside it at the foot; empty for none.</param>
/// <param name="Text">The words shown when the field is text.</param>
/// <param name="Size">Height of the lettering in points.</param>
/// <param name="Foot">In the ruled table at the foot; otherwise stacked from the top.</param>
public sealed record PlateRow(string Field, string Label = "", string Text = "", double Size = 8, bool Bold = false, bool Foot = false);

/// <summary>A title block layout: a strip down the right of the sheet, of a width in millimetres.</summary>
public sealed record PlateTemplate(string Name, double Width, IReadOnlyList<PlateRow> Rows)
{
    public const double Narrowest = 40, Widest = 150;
    public const int NameLength = 40, MostRows = 40, TextLength = 200;

    /// <summary>What a row can show, with the name it is offered by.</summary>
    public static readonly IReadOnlyList<(string Key, string Name)> Fields =
    [
        ("text", "Your own words"), ("logo", "Firm logo"), ("firm.name", "Firm name"), ("firm.address", "Firm address"),
        ("firm.phone", "Firm phone"), ("firm.email", "Firm email"), ("firm.website", "Firm website"),
        ("firm.registration", "Registration number"), ("client.name", "Client name"), ("client.address", "Client address"),
        ("project.name", "Project name"), ("project.location", "Project location"), ("project.number", "Project number"),
        ("sheet.title", "Drawing title"), ("sheet.number", "Drawing number"), ("sheet.revision", "Revision"),
        ("sheet.stage", "Stage"), ("scale", "Scale"), ("sheet.date", "Date"), ("sheet.drawn", "Drawn by"),
        ("sheet.checked", "Checked by"), ("sheet.approved", "Approved by"), ("revisions", "Revision table"), ("north", "North point")
    ];

    /// <summary>The layout a new template starts from: what a sheet without a template shows.</summary>
    public static PlateTemplate Standard(string name) => new(name, 75,
    [
        new("logo"), new("firm.name", Size: 11, Bold: true), new("firm.address", Size: 7), new("firm.phone", Size: 7),
        new("client.name", "Client", Size: 9, Bold: true), new("client.address", Size: 7),
        new("project.name", "Project", Size: 9, Bold: true), new("project.location", Size: 7),
        new("sheet.title", "Drawing", Size: 10, Bold: true), new("north"),
        new("sheet.number", "Drawing no.", Foot: true), new("sheet.revision", "Revision", Foot: true), new("sheet.stage", "Stage", Foot: true),
        new("scale", "Scale", Foot: true), new("sheet.date", "Date", Foot: true), new("sheet.drawn", "Drawn by", Foot: true),
        new("sheet.checked", "Checked by", Foot: true), new("sheet.approved", "Approved by", Foot: true)
    ]);

    /// <summary>The template as it may be kept; refused when it could not be drawn.</summary>
    public PlateTemplate Checked()
    {
        var name = (Name ?? "").Trim();
        if (name.Length is 0 or > NameLength || name.Contains('/')) throw new InvalidOperationException($"Give the title block a name of up to {NameLength} characters.");
        if (!(Width >= Narrowest && Width <= Widest)) throw new InvalidOperationException($"A title block is {Narrowest} to {Widest} mm wide.");
        if (Rows is null || Rows.Count is 0 or > MostRows) throw new InvalidOperationException($"A title block has 1 to {MostRows} rows.");
        foreach (var row in Rows)
        {
            if (!Fields.Any(f => f.Key == row.Field)) throw new InvalidOperationException($"A title block cannot show {row.Field}.");
            if (!(row.Size >= 5 && row.Size <= 24)) throw new InvalidOperationException("Lettering is 5 to 24 points high.");
            if ((row.Label ?? "").Length > NameLength || (row.Text ?? "").Length > TextLength)
                throw new InvalidOperationException($"A label holds {NameLength} characters and your own words {TextLength}.");
        }
        return this with { Name = name };
    }
}

/// <summary>The title blocks kept for every project of this user, so that one designed once is there for the next.</summary>
public sealed class PlateLibrary(string file)
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    public static PlateLibrary Mine { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Arto Sheets", "titleblocks.json"));

    public IReadOnlyList<PlateTemplate> All()
    {
        if (!System.IO.File.Exists(file)) return [];
        if (new FileInfo(file).Length > 1024 * 1024) throw new InvalidDataException("The title block library is too large to read.");
        return JsonSerializer.Deserialize<List<PlateTemplate>>(System.IO.File.ReadAllText(file), Options) ?? [];
    }

    public void Save(PlateTemplate template)
    {
        template = template.Checked();
        Write([.. All().Where(t => !t.Name.Equals(template.Name, StringComparison.OrdinalIgnoreCase)), template]);
    }

    public void Delete(string name) => Write(All().Where(t => !t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));

    private void Write(IEnumerable<PlateTemplate> all)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        // Written whole beside it, then put in its place, so that a failure leaves the old one.
        var next = file + ".new";
        System.IO.File.WriteAllText(next, JsonSerializer.Serialize(all.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase), Options));
        System.IO.File.Move(next, file, true);
    }
}
