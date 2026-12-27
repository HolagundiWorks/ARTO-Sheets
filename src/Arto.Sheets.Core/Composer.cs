using Arto.Cad;
using SkiaSharp;

namespace Arto.Sheets;

/// <summary>Draws one sheet, in points, the same way for the screen and for the PDF.</summary>
public sealed partial class Composer(ProjectFolder project, SKTypeface? font, byte[]? logo = null)
{
    public const float Mm = 72 / 25.4f;
    private SKTypeface? Face => font;
    private byte[]? Logo => logo;
    private const float Margin = 10 * Mm;

    public static (float Width, float Height) Page(string paper, bool portrait = false)
    {
        var size = Plot.Papers.TryGetValue(paper, out var found) ? found : Plot.Papers["A3"];
        return portrait ? (size.Short * Mm, size.Long * Mm) : (size.Long * Mm, size.Short * Mm);
    }

    /// <returns>What could not be shown as asked.</returns>
    /// <param name="trial">A title block to try in place of the sheet's own, as the designer does.</param>
    public IReadOnlyList<string> Draw(SKCanvas canvas, Sheet sheet, PlateTemplate? trial = null)
    {
        var warnings = new List<string>();
        var (width, height) = Page(sheet.Paper, sheet.Portrait);
        canvas.Clear(SKColors.White);
        var frame = new SKRect(Margin, Margin, width - Margin, height - Margin);
        var template = trial ?? Template(sheet);
        var plate = TitleBlock.Width(Plot.Papers[sheet.Paper].Short);
        if (trial is null && sheet.Plate.Length > 0 && template is null) warnings.Add($"The project has no title block {sheet.Plate}; the usual one is shown.");
        foreach (var item in sheet.Items)
        {
            var box = SKRect.Create((float)item.X * Mm, (float)item.Y * Mm, (float)item.Width * Mm, (float)item.Height * Mm);
            canvas.Save();
            canvas.ClipRect(box);
            try
            {
                if (item.Kind == SheetItem.Plan) Plan(canvas, item, box, warnings);
                else if (item.Kind == SheetItem.Note) Note(canvas, item, box, warnings);
                else if (item.Kind == SheetItem.Schedule)
                {
                    var schedule = Schedules.Of(project.Drawing(item.Drawing), item.Table);
                    Table(canvas, box, schedule.Title, schedule.Columns, schedule.Rows, warnings);
                }
                else Table(canvas, box, "Specifications", ["Code", "Description", "Material", "Finish", "Make"],
                    project.Specifications().Select(s => (IReadOnlyList<string>)[s.Code, s.Description, s.Material, s.Finish, s.Make]).ToList(), warnings);
            }
            catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or IOException or ArgumentException)
            {
                warnings.Add(exception.Message);
                Write(canvas, exception.Message, box.Left + 2 * Mm, box.Top + 6 * Mm, 8);
            }
            canvas.Restore();
        }
        if (template is not null) TemplatePlate(canvas, sheet, template, frame);
        else TitleBlock.Draw(canvas, Plate(sheet), frame, plate, font, Scales(sheet), sheet.Paper, logo is null ? null : SKBitmap.Decode(logo));
        return warnings;
    }

    /// <summary>The scale of the sheet's drawings: the one they share, or "As shown".</summary>
    private static string Scales(Sheet sheet)
    {
        var scales = sheet.Items.Where(i => i.Kind == SheetItem.Plan).Select(i => i.Scale).Distinct().ToList();
        return scales.Count == 1 && scales[0] > 0 ? $"1:{scales[0]:0.##}" : scales.Count == 0 ? "-" : "As shown";
    }

    /// <summary>What the name plate says: the drawing's own details, what the project shares, then the sheet's.</summary>
    internal Drawing Plate(Sheet sheet)
    {
        var plate = new Drawing();
        // From the drawing of whatever is on the sheet, so that a sheet of notes or schedules is named too.
        foreach (var name in sheet.Items.Select(i => i.Drawing).Where(d => d.Length > 0).Distinct())
            try
            {
                foreach (var (key, value) in project.Drawing(name).Info) plate.Info.TryAdd(key, value);
            }
            catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or IOException) { }
        foreach (var (key, value) in project.Details()) plate.Info[key] = value;
        foreach (var (key, value) in new[]
        {
            ("sheet.number", sheet.Number), ("sheet.title", sheet.Title), ("sheet.revision", sheet.Current), ("sheet.stage", sheet.Stage),
            ("sheet.drawn", sheet.Drawn), ("sheet.checked", sheet.Checked), ("sheet.approved", sheet.Approved),
            ("sheet.date", sheet.Revisions.Count > 0 ? sheet.Revisions[^1].Date : "")
        }) plate.Info[key] = value;
        return plate;
    }

    private void Plan(SKCanvas canvas, SheetItem item, SKRect box, List<string> warnings)
    {
        var drawing = SheetViews.Shown(project.Drawing(item.Drawing), item);
        var points =drawing.Entities.Where(e => drawing.Visible(e) && e is not XLineEntity).SelectMany(e => Arto.Cad.Plot.Extent(drawing, e)).ToList();
        if (points.Count == 0) throw new InvalidOperationException($"{item.Drawing} has nothing to show here.");
        double left = points.Min(p => p.X), right = points.Max(p => p.X), bottom = points.Min(p => p.Y), top = points.Max(p => p.Y);
        // The caption takes a strip at the foot of the box.
        var room = new SKRect(box.Left, box.Top, box.Right, box.Bottom - 8 * Mm);
        var fit = Math.Min(room.Width / Math.Max(right - left, 1e-9), room.Height / Math.Max(top - bottom, 1e-9));
        var scale = item.Scale > 0 ? drawing.MetresPerUnit * 1000 / item.Scale * Mm : fit;
        if (scale > fit * 1.0001) warnings.Add($"{item.Drawing} at 1:{item.Scale:0.##} is larger than its box and is cut off.");
        var view = new DrawingView(scale, room.MidX - (left + right) / 2 * scale, room.MidY + (bottom + top) / 2 * scale);
        canvas.Save();
        canvas.ClipRect(room);
        // The renderer paints its own background, so it draws into a layer held to the box.
        Renderer.Draw(canvas, drawing, view, font, [], [], RenderStyle.Colour, item.RoomColours);
        canvas.Restore();
        var caption = item.Caption.Length > 0 ? item.Caption : Path.GetFileNameWithoutExtension(item.Drawing);
        var note = item.Scale > 0 ? $"1:{item.Scale:0.##}" : "Not to scale";
        Write(canvas, $"{caption}   {note}", box.MidX, box.Bottom - 2.5f * Mm, 9, SKTextAlign.Center);
    }

    /// <summary>A note or legend of a drawing: its title over a rule, then its rows, each with its symbol when it has one.</summary>
    private void Note(SKCanvas canvas, SheetItem item, SKRect box, List<string> warnings)
    {
        var drawing = project.Drawing(item.Drawing);
        var note = Notes.Find(drawing, item.Table) ?? throw new InvalidOperationException($"{item.Drawing} has no note {item.Table}.");
        using var face = new SKFont(font ?? SKTypeface.Default, 7);
        using var rule = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.6f, Color = SKColors.Black };
        Write(canvas, note.Title, box.Left, box.Top + 10, 10);
        canvas.DrawLine(box.Left, box.Top + 13, box.Right, box.Top + 13, rule);
        var y = box.Top + 13 + 2 * Mm;
        var rows = note.Body.Split('\n');
        // All the words of a legend start at the same place, clear of the symbols.
        var indent = rows.Any(r => Notes.Row(r).Block.Length > 0) ? 11 * Mm : 0;
        for (var i = 0; i < rows.Length; i++)
        {
            var (block, words) = Notes.Row(rows[i]);
            var lines = TitleBlock.Wrap(words, face, box.Width - indent).ToList();
            var tall = Math.Max(block.Length > 0 ? 6 * Mm : face.Size * 0.6f, lines.Count * face.Size * 1.35f);
            if (y + tall > box.Bottom + 0.5f)
            {
                warnings.Add($"{note.Title}: {rows.Length - i} row(s) do not fit; make the box taller.");
                return;
            }
            if (block.Length > 0) Symbol(canvas, drawing, block, SKRect.Create(box.Left, y, 9 * Mm, tall - 0.5f * Mm), warnings);
            var first = y + (tall - lines.Count * face.Size * 1.35f) / 2 + face.Size;
            for (var line = 0; line < lines.Count; line++)
                Write(canvas, lines[line], box.Left + indent, first + line * face.Size * 1.35f, face.Size);
            y += tall + 0.5f * Mm;
        }
    }

    private void Symbol(SKCanvas canvas, Drawing drawing, string block, SKRect box, List<string> warnings)
    {
        if (!drawing.Blocks.ContainsKey(block)) { warnings.Add($"The drawing has no symbol {block}."); return; }
        var alone = new Drawing { Units = drawing.Units };
        foreach (var layer in drawing.Layers) alone.SetLayer(layer with { Visible = true });
        foreach (var (name, made) in drawing.Blocks) alone.Blocks[name] = made;
        var placed = alone.Add(new InsertEntity(block, default));
        var points = Arto.Cad.Plot.Extent(alone, placed).ToList();
        if (points.Count == 0) return;
        double left = points.Min(p => p.X), right = points.Max(p => p.X), bottom = points.Min(p => p.Y), top = points.Max(p => p.Y);
        var scale = Math.Min(box.Width / Math.Max(right - left, 1e-9), box.Height / Math.Max(top - bottom, 1e-9)) * 0.9;
        var view = new DrawingView(scale, box.MidX - (left + right) / 2 * scale, box.MidY + (bottom + top) / 2 * scale);
        canvas.Save();
        canvas.ClipRect(box);
        Renderer.Draw(canvas, alone, view, font, [], [], RenderStyle.Colour, false);
        canvas.Restore();
    }

    private void Table(SKCanvas canvas, SKRect box, string title, IReadOnlyList<string> columns,
        IReadOnlyList<IReadOnlyList<string>> rows, List<string> warnings)
    {
        using var face = new SKFont(font ?? SKTypeface.Default, 7);
        using var rule = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.4f, Color = SKColors.Black };
        var pad = 1.5f * Mm;
        // Each column as wide as its longest entry, up to 70 mm; all narrowed alike when the box is narrower.
        var widths = columns.Select((c, i) => Math.Min(70 * Mm, rows.Select(r => face.MeasureText(r[i])).Append(face.MeasureText(c)).Max() + 2 * pad)).ToArray();
        var narrow = Math.Min(1, box.Width / widths.Sum());
        for (var i = 0; i < widths.Length; i++) widths[i] *= narrow;

        Write(canvas, title, box.Left, box.Top + 10, 10);
        var y = box.Top + 4 * Mm + 4;
        var shown = 0;
        foreach (var row in rows.Prepend(columns))
        {
            var cells = row.Select((text, i) => TitleBlock.Wrap(text, face, widths[i] - 2 * pad).ToList()).ToList();
            var tall = Math.Max(1, cells.Max(c => c.Count)) * face.Size * 1.3f + pad * 1.5f;
            if (y + tall > box.Bottom) break;
            var x = box.Left;
            for (var i = 0; i < widths.Length; i++)
            {
                canvas.DrawRect(SKRect.Create(x, y, widths[i], tall), rule);
                for (var line = 0; line < cells[i].Count; line++)
                    Write(canvas, cells[i][line], x + pad, y + face.Size * 1.3f * (line + 1), face.Size);
                x += widths[i];
            }
            y += tall;
            shown++;
        }
        if (shown <= rows.Count) warnings.Add($"{title}: {rows.Count - Math.Max(0, shown - 1)} row(s) do not fit; make the box taller.");
    }

    private void Write(SKCanvas canvas, string text, float x, float y, float size, SKTextAlign align = SKTextAlign.Left)
    {
        using var face = new SKFont(font ?? SKTypeface.Default, size);
        using var ink = new SKPaint { IsAntialias = true, Color = SKColors.Black };
        canvas.DrawText(text, x, y, align, face, ink);
    }
}
