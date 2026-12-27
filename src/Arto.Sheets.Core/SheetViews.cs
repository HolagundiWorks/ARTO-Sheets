using Arto.Cad;

namespace Arto.Sheets;

/// <summary>Something of a drawing that can go on a sheet, by the name it is offered by.</summary>
public sealed record SheetView(string Label, SheetItem Item);

/// <summary>
/// What a drawing has to put on sheets: each floor plan and its layouts, and each section and elevation, whether on a
/// level of its own or drawn beside a plan.
/// </summary>
public static class SheetViews
{
    private static readonly double[] Scales = [20, 25, 50, 75, 100, 150, 200, 250, 500];

    public static IReadOnlyList<SheetView> Of(string name, Drawing drawing)
    {
        var found = new List<SheetView>();
        void Offer(string label, string level, string tab, string group = "") =>
            found.Add(new(label, new SheetItem(SheetItem.Plan, name, 0, 0, 0, 0) { Level = level, Tab = tab, Group = group, Caption = label }));
        bool Has(string level, string prefix) => drawing.Entities.Any(e => e.Layer.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && (level.Length == 0 || e.Level.Length == 0 || e.Level.Equals(level, StringComparison.OrdinalIgnoreCase)));

        var floors = drawing.Levels.Select(l => l.Name).Where(n => !Levels.IsView(n)).DefaultIfEmpty("").ToList();
        foreach (var floor in floors) Offer(floor.Length > 0 ? floor + " floor plan" : "Floor plan", floor, "Working");
        foreach (var (prefix, tab) in new[] { ("E-", "Electrical"), ("P-", "Plumbing") })
            foreach (var floor in floors.Where(f => Has(f, prefix)))
                Offer(floor.Length > 0 ? $"{floor} floor {tab.ToLowerInvariant()} layout" : tab + " layout", floor, tab);
        foreach (var view in drawing.Levels.Select(l => l.Name).Where(Levels.IsView)) Offer(view, view, "All");
        var (sections, elevations) = (0, 0);
        foreach (var (group, level, cut) in Beside(drawing))
            Offer(cut ? $"Section {++sections}" : $"Elevation {++elevations}", level, "All", group);
        return found;
    }

    // The sections and elevations SECTION and ELEVATION drew beside a plan: each is one group of objects.
    private static IEnumerable<(string Group, string Level, bool Cut)> Beside(Drawing drawing) => drawing.Entities
        .Where(e => e.Group.Length > 0 && !Levels.IsView(e.Level))
        .GroupBy(e => e.Group)
        .Where(g => g.Any(e => e is PolyEntity && (On(e, "A-SECT") || On(e, "A-ELEV"))))
        .OrderBy(g => g.Min(e => e.Id))
        .Select(g => (g.Key, g.First().Level, g.Any(e => e is HatchEntity && On(e, "A-SECT"))));

    private static bool On(Entity e, string layer) => e.Layer.Equals(layer, StringComparison.OrdinalIgnoreCase);

    /// <summary>A copy of the drawing that holds what the item shows, set to its level and discipline.</summary>
    public static Drawing Shown(Drawing source, SheetItem item)
    {
        var drawing = source.Snapshot();
        (drawing.Tab, drawing.TraceLevel, drawing.TraceTab) = (item.Tab, "", "");
        if (item.Level.Length > 0)
            drawing.CurrentLevel = drawing.Levels.FirstOrDefault(l => l.Name.Equals(item.Level, StringComparison.OrdinalIgnoreCase))?.Name
                ?? throw new InvalidOperationException($"{item.Drawing} has no level {item.Level}.");

        var views = Levels.IsView(drawing.CurrentLevel) ? [] : Beside(source).Select(v => v.Group).ToList();
        var mm = 0.001 / drawing.MetresPerUnit;
        // The writing and dimensions added round a view go with it.
        var round = views.Select(group =>
        {
            var points = source.Entities.Where(e => e.Group == group).SelectMany(e => Arto.Cad.Plot.Extent(source, e)).ToList();
            return (Group: group, Min: new Pt(points.Min(p => p.X) - 1000 * mm, points.Min(p => p.Y) - 1000 * mm),
                Max: new Pt(points.Max(p => p.X) + 1000 * mm, points.Max(p => p.Y) + 1000 * mm));
        }).ToList();
        string View(Entity e)
        {
            if (views.Contains(e.Group)) return e.Group;
            if (!e.Layer.StartsWith("A-ANNO", StringComparison.OrdinalIgnoreCase)) return "";
            var points = Arto.Cad.Plot.Extent(source, e).ToList();
            return round.FirstOrDefault(v => points.Count > 0 && points.All(p => p.X >= v.Min.X && p.X <= v.Max.X && p.Y >= v.Min.Y && p.Y <= v.Max.Y)).Group ?? "";
        }

        if (item.Group.Length > 0 && !views.Contains(item.Group))
            throw new InvalidOperationException($"{item.Caption} is no longer in {item.Drawing}; add it again.");
        drawing.Entities.RemoveAll(e => View(e) != item.Group);
        return drawing;
    }

    private static List<Pt> Points(Drawing drawing) => drawing.Entities.Where(e => drawing.Visible(e) && e is not XLineEntity)
        .SelectMany(e => Arto.Cad.Plot.Extent(drawing, e)).ToList();

    /// <summary>
    /// The item at the largest usual scale at which it fits the paper, in a box to suit; fitted to the whole of the
    /// paper left of the name plate when no usual scale does.
    /// </summary>
    public static SheetItem Sized(Drawing source, SheetItem item, string paper, bool portrait = false, (double Right, double Bottom)? plate = null)
    {
        var page = Plot.Papers.TryGetValue(paper, out var found) ? found : Plot.Papers["A3"];
        var (wide, tall) = portrait ? (page.Short, page.Long) : (page.Long, page.Short);
        var (right, foot) = plate ?? (TitleBlock.Width(page.Short) / Composer.Mm, 0);
        var room = (Width: wide - right - 24, Height: tall - foot - 24.0);
        var drawing = Shown(source, item);
        var points = Points(drawing);
        if (points.Count == 0) throw new InvalidOperationException($"{item.Caption} has nothing to show yet.");
        var width = (points.Max(p => p.X) - points.Min(p => p.X)) * drawing.MetresPerUnit * 1000;
        var height = (points.Max(p => p.Y) - points.Min(p => p.Y)) * drawing.MetresPerUnit * 1000;
        var scale = Scales.FirstOrDefault(s => width / s + 10 <= room.Width && height / s + 18 <= room.Height);
        return scale > 0
            ? item with { Scale = scale, Width = Math.Ceiling(Math.Max(60, width / scale + 10)), Height = Math.Ceiling(Math.Max(40, height / scale + 18)) }
            : item with { Scale = 0, Width = Math.Floor(room.Width), Height = Math.Floor(room.Height) };
    }
}
