namespace Arto.Sheets;

/// <summary>
/// How the boxes of the title block designer snap. Places are in millimetres in from the frame's right and up from its
/// foot, as <see cref="PlateRow"/> keeps them. The nearest line within reach wins; with none near, whole millimetres.
/// </summary>
public static class PlateSnap
{
    public static double To(double at, IEnumerable<double> lines, double reach)
    {
        var near = lines.Where(line => Math.Abs(line - at) <= reach).OrderBy(line => Math.Abs(line - at)).ToList();
        return near.Count > 0 ? near[0] : Math.Round(at);
    }

    // The shift that puts either of two edges on a line; with neither near, the one that leaves the first on a millimetre.
    private static double Shift(double first, double second, IReadOnlyList<double> lines, double reach)
    {
        var shifts = new[] { first, second }
            .SelectMany(edge => lines.Where(line => Math.Abs(line - edge) <= reach).Select(line => line - edge))
            .OrderBy(Math.Abs).ToList();
        return shifts.Count > 0 ? shifts[0] : Math.Round(first) - first;
    }

    /// <summary>A box carried to a new place, with whichever edges are near a line put on it.</summary>
    public static PlateRow Move(PlateRow row, double x, double y, IReadOnlyList<double> down, IReadOnlyList<double> across, double reach) =>
        row with { X = x + Shift(x, x - row.W, down, reach), Y = y + Shift(y, y - row.H, across, reach) };

    /// <summary>A box pulled by its lower right corner, whose right and lower edges snap.</summary>
    public static PlateRow Resize(PlateRow row, double w, double h, IReadOnlyList<double> down, IReadOnlyList<double> across, double reach) =>
        row with { W = row.X - To(row.X - w, down, reach), H = row.Y - To(row.Y - h, across, reach) };
}
