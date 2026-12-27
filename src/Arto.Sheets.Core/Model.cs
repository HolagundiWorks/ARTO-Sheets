namespace Arto.Sheets;

/// <summary>Something placed on a sheet. Sizes are in millimetres on the paper, from its top left corner.</summary>
/// <param name="Kind">Plan (a drawing), Schedule (of a drawing), Note (of a drawing) or Specifications.</param>
/// <param name="Drawing">The DXF's file name in the project folder; empty for specifications.</param>
public sealed record SheetItem(string Kind, string Drawing, double X, double Y, double Width, double Height)
{
    public const string Plan = "Plan", Schedule = "Schedule", Specifications = "Specifications", Note = "Note";

    /// <summary>100 for 1:100; zero fits the box.</summary>
    public double Scale { get; init; }
    public string Level { get; init; } = "";
    public string Tab { get; init; } = "All";
    public bool RoomColours { get; init; }
    /// <summary>Which schedule, such as Openings, or the title of a note.</summary>
    public string Table { get; init; } = "";
    /// <summary>The section or elevation drawn beside a plan that is shown alone; empty for the level itself.</summary>
    public string Group { get; init; } = "";
    /// <summary>The words under the view; empty uses the drawing's name.</summary>
    public string Caption { get; init; } = "";
}

public sealed record Revision(string Code, string Date, string Note);

public sealed record Sheet(string Number, string Title, string Paper)
{
    public IReadOnlyList<SheetItem> Items { get; init; } = [];
    public IReadOnlyList<Revision> Revisions { get; init; } = [];
    /// <summary>The branch of the drawing tree the sheet stands under, such as Architectural or Structural.</summary>
    public string Group { get; init; } = "Architectural";
    /// <summary>The paper stands upright; otherwise it lies on its long side.</summary>
    public bool Portrait { get; init; }
    /// <summary>The name of the sheet's title block template; empty for the usual one.</summary>
    public string Plate { get; init; } = "";
    public string Stage { get; init; } = "";
    public string Drawn { get; init; } = "";
    public string Checked { get; init; } = "";
    public string Approved { get; init; } = "";

    public string Current => Revisions.Count > 0 ? Revisions[^1].Code : "";
}

/// <summary>
/// A set of sheets that went out together. <see cref="Files"/> holds a PDF for each of <see cref="Sheets"/>, in that
/// order, then the PDF of the whole set.
/// </summary>
public sealed record Issue(string Revision, string Date, string Note, IReadOnlyList<string> Sheets, string Folder, IReadOnlyList<string> Files);
