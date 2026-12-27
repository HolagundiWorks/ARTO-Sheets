using Arto.Cad;

namespace Arto.Sheets;

/// <summary>
/// The sheets a drawing calls for: a plan of each floor, its electrical and plumbing layouts, each section and
/// elevation, and the schedules. Sheets already there keep their place and are not made again.
/// </summary>
public static class SheetSet
{
    private const string Paper = "A3";

    public static IReadOnlyList<Sheet> Make(ProjectFolder project, string drawingName)
    {
        var drawing = project.Drawing(drawingName);
        var there = project.Sheets();
        var numbers = there.Select(s => s.Number).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var shown = there.SelectMany(s => s.Items).Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var made = new List<Sheet>();

        static string Key(SheetItem i) => $"{i.Kind}|{i.Drawing}|{i.Level}|{i.Tab}|{i.Table}|{i.Group}";

        void Add(string series, string group, string title, IReadOnlyList<SheetItem> items)
        {
            if (items.All(i => shown.Contains(Key(i)))) return;
            var number = Enumerable.Range(101, 899).Select(n => $"{series}-{n}").First(n => numbers.Add(n));
            var sheet = new Sheet(number, title, Paper) { Group = group, Items = items };
            project.Save(sheet);
            made.Add(sheet);
        }

        // Each view at the largest usual scale that fits an A3 sheet left of the name plate.
        foreach (var view in SheetViews.Of(drawingName, drawing))
        {
            var (series, group) = view.Item.Tab switch { "Electrical" => ("E", "Electrical"), "Plumbing" => ("P", "Plumbing"), _ => ("A", "Architectural") };
            SheetItem item;
            // A floor with nothing drawn on it yet has no sheet.
            try { item = SheetViews.Sized(drawing, view.Item, Paper); }
            catch (InvalidOperationException) { continue; }
            Add(series, group, view.Label, [item with { X = 12, Y = 12, Width = 318, Height = 273 }]);
        }
        Add("S", "Architectural", "Schedules",
        [
            new(SheetItem.Schedule, drawingName, 12, 12, 318, 70) { Table = "Openings" },
            new(SheetItem.Schedule, drawingName, 12, 90, 318, 60) { Table = "Finishes" },
            new(SheetItem.Schedule, drawingName, 12, 158, 318, 127) { Table = "Furniture" }
        ]);
        return made;
    }
}
