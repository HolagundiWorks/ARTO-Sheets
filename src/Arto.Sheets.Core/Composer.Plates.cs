using System.Globalization;
using Arto.Cad;
using SkiaSharp;

namespace Arto.Sheets;

public sealed partial class Composer
{
    /// <summary>What the title block takes from the sheet at the right and at the foot, in millimetres. Free boxes take none.</summary>
    public (double Right, double Bottom) PlateRoom(Sheet sheet) => Template(sheet) switch
    {
        null => (TitleBlock.Width((Plot.Papers.TryGetValue(sheet.Paper, out var paper) ? paper : Plot.Papers["A3"]).Short) / Mm, 0),
        { Layout: PlateTemplate.Right } t => (t.Width, 0),
        { Layout: PlateTemplate.Bottom } t => (0, t.Height),
        _ => (0, 0)
    };

    // The one the sheet names, as the project holds it, so that the project's sheets look the same anywhere.
    private PlateTemplate? Template(Sheet sheet) => sheet.Plate.Length == 0 ? null
        : project.Plates().FirstOrDefault(t => t.Name.Equals(sheet.Plate, StringComparison.OrdinalIgnoreCase));

    private void TemplatePlate(SKCanvas canvas, Sheet sheet, PlateTemplate template, SKRect frame, List<(PlateRow Row, SKRect Box)>? placed = null)
    {
        using var rule = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.5f, Color = SKColors.Black };
        var block = new Block(this, canvas, sheet, Plate(sheet), rule) { Where = placed };
        // A free box is opaque, so that it reads over a drawing; shapes under the words lie on that paper.
        if (template.Layout == PlateTemplate.Free)
        {
            using var paper = new SKPaint { Color = SKColors.White };
            foreach (var row in template.Rows) canvas.DrawRect(Placed(row, frame), paper);
        }
        foreach (var shape in template.Shapes.Where(s => !s.Front)) Shape(canvas, shape, frame);
        canvas.DrawRect(frame, rule);
        if (template.Layout == PlateTemplate.Free)
        {
            foreach (var row in template.Rows)
            {
                placed?.Add((row, Placed(row, frame)));
                block.Box(Placed(row, frame), row);
            }
            Front();
            return;
        }
        void Front()
        {
            foreach (var shape in template.Shapes.Where(s => s.Front)) Shape(canvas, shape, frame);
        }
        var table = template.Rows.Where(r => r.Foot && r.Field is not ("logo" or "north" or "revisions")).ToList();
        var stacked = template.Rows.Where(r => !table.Contains(r)).ToList();
        var bottom = template.Layout == PlateTemplate.Bottom;
        var strip = bottom
            ? new SKRect(frame.Left, frame.Bottom - (float)template.Height * Mm, frame.Right, frame.Bottom)
            : new SKRect(frame.Right - (float)template.Width * Mm, frame.Top, frame.Right, frame.Bottom);
        if (bottom) canvas.DrawLine(strip.Left, strip.Top, strip.Right, strip.Top, rule);
        else canvas.DrawLine(strip.Left, strip.Top, strip.Left, strip.Bottom, rule);
        var end = bottom ? strip.Right - (float)template.Width * Mm : strip.Left;

        // The ruled table: at the foot of a strip at the right, or filling the right end of one along the foot.
        var tall = table.Select(r => Math.Max(6 * Mm, (float)r.Size * 1.6f)).ToList();
        var whole = tall.Sum();
        if (bottom && whole > strip.Height) tall = tall.Select(t => t * strip.Height / whole).ToList();
        var top = strip.Bottom - tall.Sum();
        var y = top;
        for (var i = 0; i < table.Count; i++)
        {
            canvas.DrawLine(end, y, strip.Right, y, rule);
            block.Line(new SKRect(end, y, strip.Right, y + tall[i]), table[i]);
            placed?.Add((table[i], new SKRect(end, y, strip.Right, y + tall[i])));
            y += tall[i];
        }

        if (!bottom)
        {
            block.Stack(new SKRect(strip.Left, strip.Top, strip.Right, top), stacked);
            Front();
            return;
        }
        // Along the foot the other rows run in columns, a new one when one is full.
        canvas.DrawLine(end, strip.Top, end, strip.Bottom, rule);
        var x = strip.Left;
        var left = stacked;
        while (left.Count > 0 && end - x >= 20 * Mm)
        {
            var column = new SKRect(x, strip.Top, Math.Min(end, x + 60 * Mm), strip.Bottom);
            var taken = block.Stack(column, left);
            left = left.Skip(Math.Max(1, taken)).ToList();
            x = column.Right;
            if (left.Count > 0) canvas.DrawLine(x, strip.Top, x, strip.Bottom, rule);
        }
        Front();
    }

    private static void Shape(SKCanvas canvas, PlateShape shape, SKRect frame)
    {
        var box = SKRect.Create(frame.Right - (float)shape.X * Mm, frame.Bottom - (float)shape.Y * Mm, (float)shape.W * Mm, (float)shape.H * Mm);
        using var outline = new SKPathBuilder();
        switch (shape.Kind)
        {
            case "Ellipse": outline.AddOval(box); break;
            case "Rounded rectangle": outline.AddRoundRect(box, 3 * Mm, 3 * Mm); break;
            case "Triangle":
                outline.MoveTo(box.MidX, box.Top);
                outline.LineTo(box.Right, box.Bottom);
                outline.LineTo(box.Left, box.Bottom);
                outline.Close();
                break;
            case "Line":
                outline.MoveTo(box.Left, box.Top);
                outline.LineTo(box.Right, box.Bottom);
                break;
            default: outline.AddRect(box); break;
        }
        using var path = outline.Detach();
        using var paint = new SKPaint { IsAntialias = true };
        SKColor? Colour(string name) => PlateShape.Colours.Where(c => c.Name == name).Select(c => (SKColor?)new SKColor(c.Argb)).FirstOrDefault();
        if (shape.Kind != "Line" && Colour(shape.Fill) is { } fill)
        {
            paint.Color = fill;
            canvas.DrawPath(path, paint);
        }
        if (shape.Weight > 0 && Colour(shape.Stroke) is { } stroke)
        {
            (paint.Color, paint.Style, paint.StrokeWidth) = (stroke, SKPaintStyle.Stroke, (float)shape.Weight);
            canvas.DrawPath(path, paint);
        }
    }

    /// <summary>The title block alone, on its frame, for the designer.</summary>
    public IReadOnlyList<(PlateRow Row, SKRect Box)> DrawPlate(SKCanvas canvas, Sheet sheet, PlateTemplate template)
    {
        var placed = new List<(PlateRow, SKRect)>();
        TemplatePlate(canvas, sheet, template, Frame(sheet.Paper, sheet.Portrait), placed);
        return placed;
    }

    /// <summary>What a template takes up on a frame: its strip, or for free boxes what holds them all.</summary>
    public static SKRect PlateArea(PlateTemplate template, SKRect frame)
    {
        if (template.Layout == PlateTemplate.Right) return new(frame.Right - (float)template.Width * Mm, frame.Top, frame.Right, frame.Bottom);
        if (template.Layout == PlateTemplate.Bottom) return new(frame.Left, frame.Bottom - (float)template.Height * Mm, frame.Right, frame.Bottom);
        var boxes = template.Rows.Select(row => Placed(row, frame)).ToList();
        return boxes.Count == 0 ? frame : new(boxes.Min(b => b.Left), boxes.Min(b => b.Top), boxes.Max(b => b.Right), boxes.Max(b => b.Bottom));
    }

    /// <summary>Where a free box stands on a frame.</summary>
    public static SKRect Placed(PlateRow row, SKRect frame) =>
        SKRect.Create(frame.Right - (float)row.X * Mm, frame.Bottom - (float)row.Y * Mm, (float)row.W * Mm, (float)row.H * Mm);

    /// <summary>The frame inside which a sheet is drawn, in points.</summary>
    public static SKRect Frame(string paper, bool portrait)
    {
        var (width, height) = Page(paper, portrait);
        return new SKRect(Margin, Margin, width - Margin, height - Margin);
    }

    // The rows of one title block, drawn into the places a layout gives them.
    private sealed class Block(Composer composer, SKCanvas canvas, Sheet sheet, Drawing drawing, SKPaint rule)
    {
        private const float Pad = 1.5f * Mm;
        // Where each row was drawn, when that is asked for.
        public List<(PlateRow Row, SKRect Box)>? Where { get; init; }

        private string Value(PlateRow row) => row.Field switch
        {
            "text" => row.Text ?? "",
            "scale" => $"{Scales(sheet)} at {sheet.Paper}",
            "sheet.date" => Project.Get(drawing, row.Field) is { Length: > 0 } date ? date : DateTime.Now.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
            "logo" or "north" or "revisions" => "",
            _ => Project.Get(drawing, row.Field)
        };

        /// <summary>One line of a table: the label, then the value.</summary>
        public void Line(SKRect box, PlateRow row)
        {
            var line = box.MidY + (float)row.Size * 0.35f;
            var x = box.Left + 2 * Mm;
            var divide = box.Left + Math.Min(box.Width * 0.4f, 28 * Mm);
            Put(row.Label ?? "", x, line, 7, false, divide - x - Pad);
            var from = string.IsNullOrEmpty(row.Label) ? x : divide;
            Put(Value(row), from, line, (float)row.Size, row.Bold, box.Right - from - Pad);
        }

        /// <summary>A ruled box of its own.</summary>
        public void Box(SKRect box, PlateRow row)
        {
            canvas.DrawRect(box, rule);
            // A shallow box has no room for the label over the value, so the two stand side by side.
            var needed = (string.IsNullOrEmpty(row.Label) ? 0 : 7 * 1.3f) + (float)row.Size * 1.35f;
            if (row.Field is not ("logo" or "north" or "revisions") && box.Height < needed)
            {
                canvas.Save();
                canvas.ClipRect(box);
                Line(box, row);
                canvas.Restore();
                return;
            }
            canvas.Save();
            canvas.ClipRect(box);
            var y = box.Top;
            if (!string.IsNullOrEmpty(row.Label))
            {
                y += 7 * 1.3f;
                Put(row.Label, box.Left + Pad, y, 7, false, box.Width - 2 * Pad);
            }
            Content(new SKRect(box.Left + Pad, y, box.Right - Pad, box.Bottom), row);
            canvas.Restore();
        }

        /// <summary>Rows one under another; returns how many of them were placed within the area.</summary>
        public int Stack(SKRect area, IReadOnlyList<PlateRow> rows)
        {
            canvas.Save();
            canvas.ClipRect(area);
            var (x, room) = (area.Left + 2 * Mm, area.Width - 4 * Mm);
            var y = area.Top;
            var (count, ruled) = (0, false);
            foreach (var row in rows)
            {
                var value = Value(row);
                var labelled = !string.IsNullOrEmpty(row.Label);
                var empty = row.Field switch
                {
                    "logo" => composer.Logo is null,
                    "north" => !North.IsDefined(drawing),
                    "revisions" => false,
                    _ => value.Length == 0
                };
                if (empty) { count++; continue; }
                // A labelled row starts a new part of the block, under a rule.
                var parted = labelled || row.Field == "revisions";
                var content = Height(row, value, room);
                var height = (parted ? Pad : 0) + (labelled ? 7 * 1.4f : 0) + content;
                if (count > 0 && y + height > area.Bottom + 0.5f) break;
                if (parted)
                {
                    y += Pad;
                    canvas.DrawLine(area.Left, y, area.Right, y, rule);
                    ruled = true;
                }
                if (labelled)
                {
                    y += 7 * 1.4f;
                    Put(row.Label!, x, y, 7, false, room);
                }
                y = Content(new SKRect(x, y, x + room, y + content), row);
                Where?.Add((row, new SKRect(area.Left, y - height, area.Right, y)));
                count++;
            }
            if (ruled && y + Pad < area.Bottom) canvas.DrawLine(area.Left, y + Pad, area.Right, y + Pad, rule);
            canvas.Restore();
            return count;
        }

        private float Height(PlateRow row, string value, float room)
        {
            var size = (float)row.Size;
            if (row.Field == "logo") return 20 * Mm;
            if (row.Field == "north") return 23 * Mm;
            if (row.Field == "revisions") return Math.Min(6, sheet.Revisions.Count) * size * 1.4f + Pad;
            using var face = new SKFont(composer.Face ?? SKTypeface.Default, size) { Embolden = row.Bold };
            return value.Split('\n').Sum(part => TitleBlock.Wrap(part, face, room).Count()) * size * 1.35f;
        }

        // What a row shows, from the top of the box given; returns where it ends.
        private float Content(SKRect box, PlateRow row)
        {
            var size = (float)row.Size;
            if (row.Field == "logo")
            {
                if (composer.Logo is null) return box.Top;
                using var picture = SKBitmap.Decode(composer.Logo);
                if (picture is not { Width: > 0, Height: > 0 }) return box.Top;
                var fit = Math.Max(0, Math.Min(box.Width / picture.Width, Math.Min(18 * Mm, box.Height - 2 * Mm) / picture.Height));
                using var image = SKImage.FromBitmap(picture);
                canvas.DrawImage(image, SKRect.Create(box.Left, box.Top + Mm, picture.Width * fit, picture.Height * fit), new SKSamplingOptions(SKCubicResampler.Mitchell));
                return box.Top + Mm + picture.Height * fit;
            }
            if (row.Field == "north")
            {
                if (!North.IsDefined(drawing)) return box.Top;
                var radius = Math.Max(2 * Mm, Math.Min(7 * Mm, Math.Min(box.Width, box.Height - 6 * Mm) / 2));
                var (middle, centre) = (box.MidX, box.Top + radius + 5 * Mm);
                canvas.Save();
                canvas.RotateDegrees((float)North.Angle(drawing), middle, centre);
                canvas.DrawCircle(middle, centre, radius, rule);
                canvas.DrawLine(middle, centre - radius, middle - radius * 0.6f, centre + radius * 0.75f, rule);
                canvas.DrawLine(middle - radius * 0.6f, centre + radius * 0.75f, middle, centre + radius * 0.3f, rule);
                canvas.DrawLine(middle, centre + radius * 0.3f, middle + radius * 0.6f, centre + radius * 0.75f, rule);
                canvas.DrawLine(middle + radius * 0.6f, centre + radius * 0.75f, middle, centre - radius, rule);
                Put("N", middle - 3, centre - radius - 2, 9, true, 12);
                canvas.Restore();
                return centre + radius + Mm;
            }
            var y = box.Top;
            if (row.Field == "revisions")
            {
                foreach (var revision in sheet.Revisions.Reverse().Take(6))
                {
                    y += size * 1.4f;
                    Put($"{revision.Code}   {revision.Date}   {revision.Note}", box.Left, y, size, row.Bold, box.Width);
                }
                return y + Pad;
            }
            using var face = new SKFont(composer.Face ?? SKTypeface.Default, size) { Embolden = row.Bold };
            using var ink = new SKPaint { IsAntialias = true, Color = SKColors.Black };
            foreach (var line in Value(row).Split('\n').SelectMany(part => TitleBlock.Wrap(part, face, box.Width)))
            {
                y += size * 1.35f;
                canvas.DrawText(line, box.Left, y, SKTextAlign.Left, face, ink);
            }
            return y;
        }

        // One line, made to fit its space.
        private void Put(string text, float at, float line, float size, bool bold, float space)
        {
            using var face = new SKFont(composer.Face ?? SKTypeface.Default, size) { Embolden = bold };
            using var ink = new SKPaint { IsAntialias = true, Color = SKColors.Black };
            var width = face.MeasureText(text);
            if (width > space && width > 0) face.Size = size * Math.Max(0, space) / width;
            canvas.DrawText(text, at, line, SKTextAlign.Left, face, ink);
        }
    }
}
