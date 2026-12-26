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

        static string Key(SheetItem i) => $"{i.Kind}|{i.Drawing}|{i.Level}|{i.Tab}|{i.Table}";

        void Add(string series, string group, string title, IReadOnlyList<SheetItem> items)
        {
            if (items.All(i => shown.Contains(Key(i)))) return;
            var number = Enumerable.Range(101, 899).Select(n => $"{series}-{n}").First(n => numbers.Add(n));
            var sheet = new Sheet(number, title, Paper) { Group = group, Items = items };
            project.Save(sheet);
            made.Add(sheet);
        }

        // An A3 sheet inside its margin, left of the name plate.
        SheetItem Plan(string level, string tab, string caption) =>
            new(SheetItem.Plan, drawingName, 12, 12, 318, 273) { Level = level, Tab = tab, Scale = 50, Caption = caption };
        bool Has(string level, string prefix) => drawing.Entities.Any(e => e.Layer.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && (level.Length == 0 || e.Level.Length == 0 || e.Level.Equals(level, StringComparison.OrdinalIgnoreCase)));

        var floors = drawing.Levels.Select(l => l.Name).Where(n => !Levels.IsView(n)).DefaultIfEmpty("").ToList();
        foreach (var floor in floors)
        {
            var title = floor.Length > 0 ? floor + " floor plan" : "Floor plan";
            Add("A", "Architectural", title, [Plan(floor, "Working", title)]);
        }
        foreach (var (series, tab) in new[] { ("E", "Electrical"), ("P", "Plumbing") })
            foreach (var floor in floors.Where(f => Has(f, series + "-")))
            {
                var title = floor.Length > 0 ? $"{floor} floor {tab.ToLowerInvariant()} layout" : tab + " layout";
                Add(series, tab, title, [Plan(floor, tab, title)]);
            }
        foreach (var view in drawing.Levels.Select(l => l.Name).Where(Levels.IsView))
            Add("A", "Architectural", view, [Plan(view, "All", view)]);
        Add("S", "Architectural", "Schedules",
        [
            new(SheetItem.Schedule, drawingName, 12, 12, 318, 70) { Table = "Openings" },
            new(SheetItem.Schedule, drawingName, 12, 90, 318, 60) { Table = "Finishes" },
            new(SheetItem.Schedule, drawingName, 12, 158, 318, 127) { Table = "Furniture" }
        ]);
        return made;
    }
}
