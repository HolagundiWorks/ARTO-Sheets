using System.Globalization;
using Arto.Cad;
using SkiaSharp;

namespace Arto.Sheets;

public sealed partial class Composer
{
    /// <summary>The width of a sheet's title block in millimetres: its template's, or the usual one for the paper.</summary>
    public double PlateWidth(Sheet sheet) => Template(sheet)?.Width
        ?? TitleBlock.Width((Plot.Papers.TryGetValue(sheet.Paper, out var paper) ? paper : Plot.Papers["A3"]).Short) / Mm;

    // The one the sheet names, as the project holds it, so that the project's sheets look the same anywhere.
    private PlateTemplate? Template(Sheet sheet) => sheet.Plate.Length == 0 ? null
        : project.Plates().FirstOrDefault(t => t.Name.Equals(sheet.Plate, StringComparison.OrdinalIgnoreCase));

    private void TemplatePlate(SKCanvas canvas, Sheet sheet, PlateTemplate template, SKRect frame)
    {
        using var rule = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.5f, Color = SKColors.Black };
        using var ink = new SKPaint { IsAntialias = true, Color = SKColors.Black };
        var drawing = Plate(sheet);
        var strip = new SKRect(frame.Right - (float)template.Width * Mm, frame.Top, frame.Right, frame.Bottom);
        canvas.DrawRect(frame, rule);
        canvas.DrawLine(strip.Left, strip.Top, strip.Left, strip.Bottom, rule);
        var (x, room, pad) = (strip.Left + 2 * Mm, strip.Width - 4 * Mm, 1.5f * Mm);

        string Value(PlateRow row) => row.Field switch
        {
            "text" => row.Text ?? "",
            "scale" => $"{Scales(sheet)} at {sheet.Paper}",
            "sheet.date" => Project.Get(drawing, row.Field) is { Length: > 0 } date ? date : DateTime.Now.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
            "logo" or "north" or "revisions" => "",
            _ => Project.Get(drawing, row.Field)
        };

        // The table at the foot: a ruled row for each, so it is measured first.
        var foot = template.Rows.Where(r => r.Foot && r.Field is not ("logo" or "north" or "revisions")).ToList();
        var tall = foot.Select(r => Math.Max(6 * Mm, (float)r.Size * 1.6f)).ToList();
        var top = strip.Bottom - tall.Sum();
        var y = top;
        var divide = strip.Left + Math.Min(strip.Width * 0.4f, 28 * Mm);
        for (var i = 0; i < foot.Count; i++)
        {
            canvas.DrawLine(strip.Left, y, strip.Right, y, rule);
            var line = y + tall[i] / 2 + (float)foot[i].Size * 0.35f;
            Put(foot[i].Label ?? "", x, line, 7, false, divide - x - pad);
            var from = string.IsNullOrEmpty(foot[i].Label) ? x : divide;
            Put(Value(foot[i]), from, line, (float)foot[i].Size, foot[i].Bold, strip.Right - from - pad);
            y += tall[i];
        }

        canvas.Save();
        canvas.ClipRect(new SKRect(strip.Left, strip.Top, strip.Right, top));
        y = strip.Top;
        var ruled = false;
        foreach (var row in template.Rows.Where(r => !r.Foot || r.Field is "logo" or "north" or "revisions"))
        {
            var value = Value(row);
            var labelled = !string.IsNullOrEmpty(row.Label);
            if (row.Field == "logo")
            {
                if (logo is null) continue;
                using var picture = SKBitmap.Decode(logo);
                if (picture is not { Width: > 0, Height: > 0 }) continue;
                var fit = Math.Min(room / picture.Width, 18 * Mm / picture.Height);
                using var image = SKImage.FromBitmap(picture);
                canvas.DrawImage(image, SKRect.Create(x, y + 2 * Mm, picture.Width * fit, picture.Height * fit), new SKSamplingOptions(SKCubicResampler.Mitchell));
                y += 2 * Mm + picture.Height * fit;
                continue;
            }
            if (row.Field == "north")
            {
                if (!North.IsDefined(drawing)) continue;
                var (radius, middle) = (7 * Mm, strip.MidX);
                var centre = y + radius + 6 * Mm;
                canvas.Save();
                canvas.RotateDegrees((float)North.Angle(drawing), middle, centre);
                canvas.DrawCircle(middle, centre, radius, rule);
                canvas.DrawLine(middle, centre - radius, middle - radius * 0.6f, centre + radius * 0.75f, rule);
                canvas.DrawLine(middle - radius * 0.6f, centre + radius * 0.75f, middle, centre + radius * 0.3f, rule);
                canvas.DrawLine(middle, centre + radius * 0.3f, middle + radius * 0.6f, centre + radius * 0.75f, rule);
                canvas.DrawLine(middle + radius * 0.6f, centre + radius * 0.75f, middle, centre - radius, rule);
                Put("N", middle - 3, centre - radius - 2, 9, true, 12);
                canvas.Restore();
                y = centre + radius + 3 * Mm;
                continue;
            }
            if (row.Field != "revisions" && value.Length == 0) continue;
            // A labelled row starts a new part of the block, under a rule.
            if (labelled || row.Field == "revisions")
            {
                y += pad;
                canvas.DrawLine(strip.Left, y, strip.Right, y, rule);
                ruled = true;
            }
            if (labelled)
            {
                y += 7 * 1.4f;
                Put(row.Label!, x, y, 7, false, room);
            }
            var size = (float)row.Size;
            if (row.Field == "revisions")
            {
                foreach (var revision in sheet.Revisions.Reverse().Take(6))
                {
                    y += size * 1.4f;
                    Put($"{revision.Code}   {revision.Date}   {revision.Note}", x, y, size, row.Bold, room);
                }
                y += pad;
                continue;
            }
            using var face = new SKFont(font ?? SKTypeface.Default, size) { Embolden = row.Bold };
            foreach (var line in value.Split('\n').SelectMany(part => TitleBlock.Wrap(part, face, room)))
            {
                y += size * 1.35f;
                canvas.DrawText(line, x, y, SKTextAlign.Left, face, ink);
            }
        }
        if (ruled) canvas.DrawLine(strip.Left, y + pad, strip.Right, y + pad, rule);
        canvas.Restore();

        // One line, made to fit its space.
        void Put(string text, float at, float line, float size, bool bold, float space)
        {
            using var face = new SKFont(font ?? SKTypeface.Default, size) { Embolden = bold };
            var width = face.MeasureText(text);
            if (width > space && width > 0) face.Size = size * space / width;
            canvas.DrawText(text, at, line, SKTextAlign.Left, face, ink);
        }
    }
}
