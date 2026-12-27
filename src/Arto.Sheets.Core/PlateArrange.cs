namespace Arto.Sheets;

/// <summary>One thing on a title block: a row or a shape, by where it stands in its list.</summary>
public readonly record struct PlateItem(bool Shape, int Index);

public enum PlateAlign { Left, Centre, Right, Top, Middle, Bottom }

/// <summary>What several items are lined up with.</summary>
public enum PlateAnchor { Selection, First, Block }

/// <summary>
/// What can be done to several things of a title block at once. A place is in millimetres in from the frame's right
/// (X, the left edge) and up from its foot (Y, the top edge), so a greater X is farther left. Rows are moved only once
/// they are free boxes.
/// </summary>
public static class PlateArrange
{
    public static (double X, double Y, double W, double H) Box(PlateTemplate t, PlateItem item) => item.Shape
        ? (t.Shapes[item.Index].X, t.Shapes[item.Index].Y, t.Shapes[item.Index].W, t.Shapes[item.Index].H)
        : (t.Rows[item.Index].X, t.Rows[item.Index].Y, t.Rows[item.Index].W, t.Rows[item.Index].H);

    public static bool Has(PlateTemplate t, PlateItem item) =>
        item.Index >= 0 && item.Index < (item.Shape ? t.Shapes.Count : t.Rows.Count);

    private static PlateTemplate Place(PlateTemplate t, IReadOnlyDictionary<PlateItem, (double X, double Y)> to) => t with
    {
        Rows = t.Rows.Select((r, n) => to.TryGetValue(new(false, n), out var at)
            ? r with { X = Math.Max(r.W, Math.Round(at.X, 1)), Y = Math.Max(r.H, Math.Round(at.Y, 1)) } : r).ToList(),
        Shapes = t.Shapes.Select((s, n) => to.TryGetValue(new(true, n), out var at)
            ? s with { X = Math.Round(at.X, 1), Y = Math.Round(at.Y, 1) } : s).ToList()
    };

    public static PlateTemplate Move(PlateTemplate t, IReadOnlyList<PlateItem> items, double x, double y) =>
        Place(t, items.ToDictionary(i => i, i => (Box(t, i).X + x, Box(t, i).Y + y)));

    /// <summary>
    /// Lines the items up with the outermost of them, with the one chosen first, or with <paramref name="within"/>,
    /// which is also what one item alone is lined up with.
    /// </summary>
    public static PlateTemplate Align(PlateTemplate t, IReadOnlyList<PlateItem> items, PlateAlign how,
        (double Left, double Top, double Right, double Foot) within, PlateAnchor anchor = PlateAnchor.Selection)
    {
        if (items.Count == 0) return t;
        var boxes = items.Select(i => Box(t, i)).ToList();
        var (left, top, right, foot) = anchor == PlateAnchor.Block || items.Count == 1 ? within
            : anchor == PlateAnchor.First ? (boxes[0].X, boxes[0].Y, boxes[0].X - boxes[0].W, boxes[0].Y - boxes[0].H)
            : (boxes.Max(b => b.X), boxes.Max(b => b.Y), boxes.Min(b => b.X - b.W), boxes.Min(b => b.Y - b.H));
        return Place(t, items.ToDictionary(i => i, i =>
        {
            var (x, y, w, h) = Box(t, i);
            return how switch
            {
                PlateAlign.Left => (left, y),
                PlateAlign.Right => (right + w, y),
                PlateAlign.Centre => ((left + right + w) / 2, y),
                PlateAlign.Top => (x, top),
                PlateAlign.Bottom => (x, foot + h),
                _ => (x, (top + foot + h) / 2)
            };
        }));
    }

    /// <summary>Leaves equal gaps between three or more items, the outermost staying where they are.</summary>
    public static PlateTemplate Distribute(PlateTemplate t, IReadOnlyList<PlateItem> items, bool across)
    {
        if (items.Count < 3) return t;
        (double From, double Size) Span(PlateItem i)
        {
            var (x, y, w, h) = Box(t, i);
            return across ? (x - w, w) : (y - h, h);
        }
        var order = items.OrderBy(i => Span(i).From + Span(i).Size / 2).ToList();
        var first = order.Min(i => Span(i).From);
        var gap = (order.Max(i => Span(i).From + Span(i).Size) - first - order.Sum(i => Span(i).Size)) / (order.Count - 1);
        var to = new Dictionary<PlateItem, (double, double)>();
        foreach (var item in order)
        {
            var (x, y, w, h) = Box(t, item);
            to[item] = across ? (first + w, y) : (x, first + h);
            first += Span(item).Size + gap;
        }
        return Place(t, to);
    }

    /// <summary>Takes the items away; a title block keeps its last row.</summary>
    public static PlateTemplate Remove(PlateTemplate t, IReadOnlyList<PlateItem> items)
    {
        var rows = t.Rows.Where((_, n) => !items.Contains(new(false, n))).ToList();
        if (rows.Count == 0) rows = [t.Rows[0]];
        return t with { Rows = rows, Shapes = t.Shapes.Where((_, n) => !items.Contains(new(true, n))).ToList() };
    }

    /// <summary>Copies the items a little to the left and above, and says which the copies are.</summary>
    public static (PlateTemplate Template, IReadOnlyList<PlateItem> Copies) Duplicate(PlateTemplate t, IReadOnlyList<PlateItem> items)
    {
        var (rows, shapes, made) = (t.Rows.ToList(), t.Shapes.ToList(), new List<PlateItem>());
        foreach (var item in items.OrderBy(i => i.Index))
        {
            if (item.Shape && shapes.Count < PlateTemplate.MostShapes)
            {
                shapes.Add(t.Shapes[item.Index] with { X = t.Shapes[item.Index].X + 4, Y = t.Shapes[item.Index].Y + 4 });
                made.Add(new(true, shapes.Count - 1));
            }
            else if (!item.Shape && rows.Count < PlateTemplate.MostRows)
            {
                rows.Add(t.Rows[item.Index] with { X = t.Rows[item.Index].X + 4, Y = t.Rows[item.Index].Y + 4 });
                made.Add(new(false, rows.Count - 1));
            }
        }
        return (t with { Rows = rows, Shapes = shapes }, made);
    }

    /// <summary>
    /// Puts the items over the others, or under them. Shapes are drawn under the words or over them, so a row brought
    /// to the front also sends under it any other shape that lies on it, and the other way about.
    /// </summary>
    public static (PlateTemplate Template, IReadOnlyList<PlateItem> Items) Order(PlateTemplate t, IReadOnlyList<PlateItem> items, bool front)
    {
        var rows = t.Rows.Select((row, n) => (row, chosen: items.Contains(new(false, n)))).ToList();
        var shapes = t.Shapes.Select((shape, n) => (shape, chosen: items.Contains(new(true, n)))).ToList();
        bool Under(PlateShape s) => rows.Any(r => r.chosen && s.X > r.row.X - r.row.W && s.X - s.W < r.row.X
            && s.Y > r.row.Y - r.row.H && s.Y - s.H < r.row.Y);
        shapes = shapes.Select(s => s.chosen ? (s.shape with { Front = front }, true)
            : Under(s.shape) ? (s.shape with { Front = !front }, false) : s).ToList();
        var orderedRows = (front ? rows.OrderBy(r => r.chosen) : rows.OrderByDescending(r => r.chosen)).ToList();
        var orderedShapes = (front ? shapes.OrderBy(s => s.chosen) : shapes.OrderByDescending(s => s.chosen)).ToList();
        var chosen = orderedRows.Select((r, n) => (r.chosen, Item: new PlateItem(false, n)))
            .Concat(orderedShapes.Select((s, n) => (s.chosen, Item: new PlateItem(true, n))))
            .Where(x => x.chosen).Select(x => x.Item).ToList();
        return (t with { Rows = orderedRows.Select(r => r.row).ToList(), Shapes = orderedShapes.Select(s => s.shape).ToList() }, chosen);
    }
}
