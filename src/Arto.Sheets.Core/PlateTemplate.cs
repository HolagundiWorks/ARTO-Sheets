using System.Text.Json;

namespace Arto.Sheets;

/// <summary>One row of a title block.</summary>
/// <param name="Field">What it shows: a detail such as client.name, or text, logo, north or revisions.</param>
/// <param name="Label">The small words over it, or beside it at the foot; empty for none.</param>
/// <param name="Text">The words shown when the field is text.</param>
/// <param name="Size">Height of the lettering in points.</param>
/// <param name="Foot">In the ruled table at the foot; otherwise stacked from the top.</param>
public sealed record PlateRow(string Field, string Label = "", string Text = "", double Size = 8, bool Bold = false, bool Foot = false)
{
    // A freely placed box, in millimetres: how far its left and top edges stand in from the frame's right and foot, so that
    // it keeps its place on any paper.
    public double X { get; init; }
    public double Y { get; init; }
    public double W { get; init; }
    public double H { get; init; }
}

/// <summary>A reference line of the designer: across the block, that far above the frame's foot, or down it, that far in from
/// the frame's right. Millimetres, so that it keeps its place on any paper, as the boxes do.</summary>
public sealed record PlateGuide(bool Across, double At);

/// <summary>A geometric shape of the block. X and Y are its left and top edges, in from the frame's right and up from its
/// foot, as a box's are; a line runs from that corner to the opposite one. Colours are named; empty for none.</summary>
public sealed record PlateShape(string Kind, double X, double Y, double W, double H)
{
    public string Fill { get; init; } = "";
    public string Stroke { get; init; } = "Black";
    public double Weight { get; init; } = 0.5;
    /// <summary>Over the words; otherwise under them.</summary>
    public bool Front { get; init; }

    public static readonly IReadOnlyList<string> Kinds = ["Rectangle", "Rounded rectangle", "Ellipse", "Triangle", "Line"];
    /// <summary>The colours offered, from the Carbon palette.</summary>
    public static readonly IReadOnlyList<(string Name, uint Argb)> Colours =
    [
        ("Black", 0xFF161616), ("White", 0xFFFFFFFF), ("Gray 10", 0xFFF4F4F4), ("Gray 30", 0xFFC6C6C6), ("Gray 50", 0xFF8D8D8D),
        ("Gray 70", 0xFF525252), ("Blue 20", 0xFFD0E2FF), ("Blue 60", 0xFF0F62FE), ("Blue 80", 0xFF002D9C), ("Cyan 50", 0xFF1192E8),
        ("Teal 50", 0xFF009D9A), ("Green 50", 0xFF24A148), ("Yellow 30", 0xFFF1C21B), ("Red 60", 0xFFDA1E28),
        ("Magenta 50", 0xFFEE5396), ("Purple 60", 0xFF8A3FFC)
    ];
}

/// <summary>A title block: a strip down the right of the sheet or along its foot, or boxes placed freely. Millimetres.</summary>
// Down the right, Width is the strip's. Along the foot, Height is, and Width that of the ruled table at its right end.
public sealed record PlateTemplate(string Name, double Width, IReadOnlyList<PlateRow> Rows)
{
    public const double Narrowest = 40, Widest = 150;
    public const double Lowest = 20, Tallest = 100;
    public const string Right = "Right", Bottom = "Bottom", Free = "Free";
    public static readonly IReadOnlyList<string> Layouts = [Right, Bottom, Free];
    public string Layout { get; init; } = Right;
    public double Height { get; init; } = 40;
    public IReadOnlyList<PlateGuide> Guides { get; init; } = [];
    public const int MostGuides = 100;
    public IReadOnlyList<PlateShape> Shapes { get; init; } = [];
    public const int MostShapes = 100;

    /// <summary>The same rows as free boxes; those without a place are stacked up from the foot at the right.</summary>
    public PlateTemplate Freed()
    {
        double x = Width, y = 0;
        var rows = Rows.ToList();
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            if (rows[i].W > 0 && rows[i].H > 0) continue;
            var tall = rows[i].Field is "logo" or "north" or "revisions" ? 20.0 : rows[i].Label.Length > 0 ? 10 : 7;
            // A column that has grown high is left for one to its left.
            if (y + tall > 190) (x, y) = (x + Width, 0);
            y += tall;
            rows[i] = rows[i] with { X = x, Y = y, W = Width, H = tall };
        }
        return this with { Layout = Free, Rows = rows };
    }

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
        if (!Layouts.Contains(Layout)) throw new InvalidOperationException("A title block stands at the right, along the foot or free.");
        if (!(Height >= Lowest && Height <= Tallest)) throw new InvalidOperationException($"A title block along the foot is {Lowest} to {Tallest} mm high.");
        if (Rows is null || Rows.Count is 0 or > MostRows) throw new InvalidOperationException($"A title block has 1 to {MostRows} rows.");
        foreach (var row in Rows)
        {
            if (!Fields.Any(f => f.Key == row.Field)) throw new InvalidOperationException($"A title block cannot show {row.Field}.");
            if (!(row.Size >= 5 && row.Size <= 24)) throw new InvalidOperationException("Lettering is 5 to 24 points high.");
            if (Layout == Free && !(row.W is >= 10 and <= 400 && row.H is >= 4 and <= 200 && row.X >= row.W && row.X <= 1200 && row.Y >= row.H && row.Y <= 900))
                throw new InvalidOperationException("A free box is 10 to 400 mm wide, 4 to 200 mm high and inside the frame.");
            if ((row.Label ?? "").Length > NameLength || (row.Text ?? "").Length > TextLength)
                throw new InvalidOperationException($"A label holds {NameLength} characters and your own words {TextLength}.");
        }
        var guides = Guides ?? [];
        if (guides.Count > MostGuides || guides.Any(g => g is null || !(g.At >= -1000 && g.At <= 2000)))
            throw new InvalidOperationException($"A title block has up to {MostGuides} reference lines.");
        var shapes = Shapes ?? [];
        if (shapes.Count > MostShapes) throw new InvalidOperationException($"A title block has up to {MostShapes} shapes.");
        foreach (var shape in shapes)
        {
            if (shape is null || !PlateShape.Kinds.Contains(shape.Kind)) throw new InvalidOperationException("That is not a shape a title block can hold.");
            if (!(shape.W is >= 0 and <= 1200 && shape.H is >= 0 and <= 900 && shape.W + shape.H > 0 && shape.X is >= -100 and <= 1300 && shape.Y is >= -100 and <= 1000))
                throw new InvalidOperationException("A shape has a size and stands on the sheet.");
            if (!(shape.Weight is >= 0 and <= 12)) throw new InvalidOperationException("A shape's line is 0 to 12 points thick.");
            foreach (var colour in new[] { shape.Fill, shape.Stroke })
                if (!string.IsNullOrEmpty(colour) && !PlateShape.Colours.Any(c => c.Name == colour))
                    throw new InvalidOperationException($"{colour} is not one of the title block colours.");
        }
        return this with { Name = name, Guides = guides, Shapes = shapes };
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
