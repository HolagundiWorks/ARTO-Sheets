using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Arto.Sheets;

/// <summary>
/// The canvas of the title block designer, as in a vector drawing program: the block alone between two millimetre
/// rulers. Items are chosen by a click, with Ctrl or Shift for several, or by a box drawn round them; they are dragged
/// together and snap to the reference lines pulled out of the rulers. The wheel looks closer and the middle button
/// carries the view. The rulers count from the frame's lower right corner, as the block's own places do.
/// </summary>
internal sealed partial class PlateSurface : Grid
{
    // Widths on screen: of a ruler, of a corner that resizes, and within which something is taken hold of or snaps.
    private const float Ruler = 20, Corner = 8, Near = 5, Snap = 7;

    private enum Grip { None, Pan, Guide, Items, Size, Edge, Around }

    private readonly SKTypeface? font;
    private readonly Image image = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly List<PlateItem> selection = [];
    private Composer? composer;
    private Sheet? sheet;
    private PlateTemplate? template;
    // Where the rows stood when last drawn, in points of paper.
    private IReadOnlyList<(PlateRow Row, SKRect Box)> places = [];
    // Screen units to a point of paper, and where the paper's corner stands.
    private float zoom = 1, left, top;
    private bool fit = true, moved;
    private Grip grip;
    private Windows.Foundation.Point from, to;
    private (float Left, float Top) held;
    // The block as it was when the drag began, so that each step is measured from there.
    private PlateTemplate? before;
    private int guideAt = -1;

    /// <summary>The chosen items changed.</summary>
    public Action? Selected;
    /// <summary>Items or reference lines were moved, resized, added or removed.</summary>
    public Action<PlateTemplate>? Edited;
    /// <summary>A row of a strip is to be moved, so the rows are to become free boxes where they stand.</summary>
    public Action<IReadOnlyList<(PlateRow Row, SKRect Box)>>? Loosen;
    /// <summary>The strip's inner edge was pulled to this many millimetres.</summary>
    public Action<double>? Sized;
    /// <summary>Something carried from the list was let go here, in from the frame's right and up from its foot.</summary>
    public Action<string, double, double>? Dropped;
    /// <summary>A drag has ended.</summary>
    public Action? Settled;
    /// <summary>Whether something is being dragged, so that the block is not yet as it will be.</summary>
    public bool Dragging => grip != Grip.None;
    /// <summary>The selection is to move this many millimetres to the left and up.</summary>
    public Action<double, double>? Nudged;
    /// <summary>A key asked for something: delete, duplicate or all.</summary>
    public Action<string>? Asked;
    /// <summary>What the right button offers.</summary>
    public Func<IEnumerable<MenuFlyoutItemBase>>? Offers;

    /// <summary>The chosen items; the last is the one whose properties are shown.</summary>
    public IReadOnlyList<PlateItem> Selection => selection;
    public IReadOnlyList<(PlateRow Row, SKRect Box)> Places => places;

    public void Select(IEnumerable<PlateItem> items)
    {
        var chosen = items.ToList();
        selection.Clear();
        selection.AddRange(chosen);
        Selected?.Invoke();
        Paint();
    }

    public PlateSurface(SKTypeface? font)
    {
        this.font = font;
        Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Gainsboro);
        AutomationProperties.SetName(image, "Title block canvas");
        Children.Add(image);
        SizeChanged += (_, _) => Paint();
        PointerPressed += Press;
        PointerMoved += Move;
        PointerReleased += Release;
        PointerCaptureLost += (_, _) =>
        {
            if (grip == Grip.None) return;
            grip = Grip.None;
            Settled?.Invoke();
        };
        PointerWheelChanged += (_, args) =>
        {
            var point = args.GetCurrentPoint(this);
            var next = Math.Clamp(zoom * (point.Properties.MouseWheelDelta > 0 ? 1.2f : 1 / 1.2f), 0.2f, 20);
            var (x, y) = ((float)point.Position.X, (float)point.Position.Y);
            (left, top) = (x - (x - left) * next / zoom, y - (y - top) * next / zoom);
            zoom = next;
            args.Handled = true;
            Paint();
        };
        IsTabStop = true;
        AllowDrop = true;
        DragOver += (_, args) => args.AcceptedOperation = DataPackageOperation.Copy;
        Drop += async (_, args) =>
        {
            var at = args.GetPosition(this);
            if (template is not null && args.DataView.Contains(StandardDataFormats.Text))
                Dropped?.Invoke(await args.DataView.GetTextAsync(), Math.Round(FromRight(at.X)), Math.Round(FromFoot(at.Y)));
        };
        KeyDown += (_, args) =>
        {
            var control = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            var step = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down) ? 10 : 1;
            (double X, double Y)? by = args.Key switch
            {
                VirtualKey.Left => (step, 0),
                VirtualKey.Right => (-step, 0),
                VirtualKey.Up => (0, step),
                VirtualKey.Down => (0, -step),
                _ => null
            };
            if (by is { } move && !control && selection.Count > 0)
            {
                Nudged?.Invoke(move.X, move.Y);
                args.Handled = true;
                return;
            }
            if (args.Key == VirtualKey.Escape)
            {
                // A drag is given up, leaving things as they were; otherwise nothing stays chosen.
                if (grip == Grip.None) Select([]);
                else
                {
                    if (grip is not (Grip.Around or Grip.Pan) && before is not null) Edited?.Invoke(before);
                    grip = Grip.None;
                    ReleasePointerCaptures();
                    Settled?.Invoke();
                    Paint();
                }
                args.Handled = true;
                return;
            }
            var asked = (control, args.Key) switch
            {
                (false, VirtualKey.Delete) => "delete",
                (true, VirtualKey.D) => "duplicate",
                (true, VirtualKey.A) => "all",
                _ => null
            };
            if (asked is null) return;
            Asked?.Invoke(asked);
            args.Handled = true;
        };
        RightTapped += (_, args) =>
        {
            if (Offers is null) return;
            var menu = new MenuFlyout();
            foreach (var item in Offers()) menu.Items.Add(item);
            menu.ShowAt(this, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = args.GetPosition(this) });
        };
    }

    public void Show(Composer with, Sheet on, PlateTemplate block)
    {
        (composer, sheet, template) = (with, on, block);
        selection.RemoveAll(i => !PlateArrange.Has(block, i));
        Paint();
    }

    /// <summary>Brings the whole block into view.</summary>
    public void Fit()
    {
        fit = true;
        Paint();
    }

    private SKRect Frame => Composer.Frame(sheet!.Paper, sheet.Portrait);

    // Millimetres in from the frame's right, or up from its foot, and the screen places of them.
    private float Across(double mm) => left + (Frame.Right - (float)mm * Composer.Mm) * zoom;
    private float Down(double mm) => top + (Frame.Bottom - (float)mm * Composer.Mm) * zoom;
    private double FromRight(double x) => (Frame.Right - (x - left) / zoom) / Composer.Mm;
    private double FromFoot(double y) => (Frame.Bottom - (y - top) / zoom) / Composer.Mm;

    private SKRect Screen(SKRect paper) =>
        new(left + paper.Left * zoom, top + paper.Top * zoom, left + paper.Right * zoom, top + paper.Bottom * zoom);

    // Where an item shows on screen; empty for a row that was not drawn.
    private SKRect Screen(PlateItem item)
    {
        if (!PlateArrange.Has(template!, item)) return SKRect.Empty;
        if (item.Shape)
        {
            var (x, y, w, h) = PlateArrange.Box(template!, item);
            return new(Across(x), Down(y), Across(x - w), Down(y - h));
        }
        var found = places.FirstOrDefault(p => ReferenceEquals(p.Row, template!.Rows[item.Index]));
        return found.Row is null ? SKRect.Empty : Screen(found.Box);
    }

    // Everything on the block, the lowest first: shapes under the words, the words, shapes over them.
    private IEnumerable<PlateItem> Items() =>
    [
        .. Enumerable.Range(0, template!.Shapes.Count).Where(n => !template.Shapes[n].Front).Select(n => new PlateItem(true, n)),
        .. Enumerable.Range(0, template.Rows.Count).Select(n => new PlateItem(false, n)),
        .. Enumerable.Range(0, template.Shapes.Count).Where(n => template.Shapes[n].Front).Select(n => new PlateItem(true, n))
    ];

    // The topmost item under a point; a thin line has some width to take hold of.
    private PlateItem? At(float x, float y)
    {
        foreach (var item in Items().Reverse())
        {
            var box = Screen(item);
            if (box.IsEmpty && !item.Shape) continue;
            if (item.Shape) box.Inflate(Near, Near);
            if (box.Contains(x, y)) return item;
        }
        return null;
    }

    private void Paint()
    {
        if (composer is null || sheet is null || template is null || ActualWidth < 80 || ActualHeight < 80) return;
        var (wide, high) = ((float)ActualWidth, (float)ActualHeight);
        if (fit)
        {
            var area = Composer.PlateArea(template, Frame);
            zoom = Math.Clamp(Math.Min((wide - Ruler - 120) / area.Width, (high - Ruler - 40) / area.Height), 0.2f, 20);
            (left, top) = (Ruler + (wide - Ruler) / 2 - area.MidX * zoom, Ruler + (high - Ruler) / 2 - area.MidY * zoom);
            fit = false;
        }
        var scale = (float)(XamlRoot?.RasterizationScale ?? 1);
        using var surface = new SKBitmap(new SKImageInfo((int)(wide * scale), (int)(high * scale), SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(surface))
        {
            canvas.Scale(scale);
            canvas.Clear(new SKColor(0xE0, 0xE0, 0xE0));
            using var ink = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
            // Only the block is paper; the rest of the sheet is bare.
            using (var paper = new SKPaint { Color = SKColors.White })
                canvas.DrawRect(Screen(template.Layout == PlateTemplate.Free ? Frame : Composer.PlateArea(template, Frame)), paper);
            canvas.Save();
            canvas.Translate(left, top);
            canvas.Scale(zoom);
            places = composer.DrawPlate(canvas, sheet, template);
            canvas.Restore();

            ink.Color = new SKColor(0xEE, 0x53, 0x96);
            foreach (var line in template.Guides)
            {
                if (line.Across) canvas.DrawLine(Ruler, Down(line.At), wide, Down(line.At), ink);
                else canvas.DrawLine(Across(line.At), Ruler, Across(line.At), high, ink);
            }
            ink.Color = new SKColor(0x0F, 0x62, 0xFE);
            foreach (var item in selection)
                if (Screen(item) is { } box && box != SKRect.Empty) canvas.DrawRect(box, ink);
            if (Handled() is { } handle)
            {
                ink.Style = SKPaintStyle.Fill;
                canvas.DrawRect(handle, ink);
                ink.Style = SKPaintStyle.Stroke;
            }
            if (grip == Grip.Around) canvas.DrawRect(Around(), ink);
            Rulers(canvas, wide, high);
        }
        var bitmap = new WriteableBitmap(surface.Width, surface.Height);
        using (var pixels = bitmap.PixelBuffer.AsStream()) pixels.Write(surface.GetPixelSpan());
        bitmap.Invalidate();
        (image.Source, image.Width, image.Height) = (bitmap, wide, high);
    }

    // The corner that resizes: of the one chosen item, unless it is a row of a strip.
    private SKRect? Handled()
    {
        if (selection.Count != 1 || !selection[0].Shape && template!.Layout != PlateTemplate.Free) return null;
        var box = Screen(selection[0]);
        return box == SKRect.Empty ? null : new SKRect(box.Right - Corner / 2, box.Bottom - Corner / 2, box.Right + Corner / 2, box.Bottom + Corner / 2);
    }

    private SKRect Around() => new((float)Math.Min(from.X, to.X), (float)Math.Min(from.Y, to.Y), (float)Math.Max(from.X, to.X), (float)Math.Max(from.Y, to.Y));

    private void Rulers(SKCanvas canvas, float wide, float high)
    {
        using var ground = new SKPaint { Color = new SKColor(0xF4, 0xF4, 0xF4) };
        using var mark = new SKPaint { Color = new SKColor(0x52, 0x52, 0x52), StrokeWidth = 1 };
        using var face = new SKFont(font ?? SKTypeface.Default, 9);
        canvas.DrawRect(0, 0, wide, Ruler, ground);
        canvas.DrawRect(0, 0, Ruler, high, ground);
        var millimetre = zoom * Composer.Mm;
        // Numbers far enough apart to be read, with smaller marks between them.
        var step = new[] { 5, 10, 20, 50, 100, 200, 500 }.FirstOrDefault(n => n * millimetre >= 32, 1000);
        var small = millimetre >= 4 ? 1 : step / 5.0;

        for (var mm = Math.Ceiling(FromRight(wide) / small) * small; mm <= FromRight(Ruler); mm += small)
        {
            var x = Across(mm);
            var numbered = Math.Abs(mm / step - Math.Round(mm / step)) < 1e-6;
            canvas.DrawLine(x, Ruler - (numbered ? 8 : 4), x, Ruler, mark);
            if (numbered) canvas.DrawText(mm.ToString("0", CultureInfo.InvariantCulture), x + 2, 9, SKTextAlign.Left, face, mark);
        }
        for (var mm = Math.Ceiling(FromFoot(high) / small) * small; mm <= FromFoot(Ruler); mm += small)
        {
            var y = Down(mm);
            var numbered = Math.Abs(mm / step - Math.Round(mm / step)) < 1e-6;
            canvas.DrawLine(Ruler - (numbered ? 8 : 4), y, Ruler, y, mark);
            if (!numbered) continue;
            canvas.Save();
            canvas.RotateDegrees(-90, 9, y - 2);
            canvas.DrawText(mm.ToString("0", CultureInfo.InvariantCulture), 9, y - 2, SKTextAlign.Left, face, mark);
            canvas.Restore();
        }
        canvas.DrawRect(0, 0, Ruler, Ruler, ground);
        canvas.DrawLine(0, Ruler, wide, Ruler, mark);
        canvas.DrawLine(Ruler, 0, Ruler, high, mark);
    }

    private void Press(object sender, PointerRoutedEventArgs args)
    {
        if (template is null || sheet is null) return;
        var point = args.GetCurrentPoint(this);
        var at = point.Position;
        var (x, y) = ((float)at.X, (float)at.Y);
        (from, to, grip, before, guideAt, moved) = (at, at, Grip.None, template, -1, false);
        Focus(FocusState.Programmatic);
        var several = args.KeyModifiers.HasFlag(VirtualKeyModifiers.Control) || args.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift);
        // The right button is for the menu, about the item under it.
        if (point.Properties.IsRightButtonPressed)
        {
            if (At(x, y) is { } under && !selection.Contains(under)) Select([under]);
            return;
        }
        var line = template.Guides.ToList().FindIndex(g => Math.Abs(g.Across ? y - Down(g.At) : x - Across(g.At)) <= Near);
        var free = template.Layout == PlateTemplate.Free;
        var area = Screen(Composer.PlateArea(template, Frame));
        if (point.Properties.IsMiddleButtonPressed) (grip, held) = (Grip.Pan, (left, top));
        // A new line comes out of the ruler pressed: across from the top one, down from the side one.
        else if (y < Ruler && x >= Ruler || x < Ruler && y >= Ruler)
        {
            var lines = template.Guides.ToList();
            if (lines.Count >= PlateTemplate.MostGuides) return;
            lines.Add(new(y < Ruler, Math.Round(y < Ruler ? FromFoot(y) : FromRight(x))));
            (grip, guideAt) = (Grip.Guide, lines.Count - 1);
            template = template with { Guides = lines };
        }
        else if (Handled() is { } handle && handle.Contains(x, y)) grip = Grip.Size;
        else if (At(x, y) is { } item)
        {
            if (several)
            {
                Select(selection.Contains(item) ? selection.Where(i => i != item) : selection.Append(item));
                return;
            }
            // The one pressed leads; with it the others already chosen.
            Select(selection.Contains(item) ? selection.Where(i => i != item).Append(item) : [item]);
            grip = Grip.Items;
        }
        else if (line >= 0) (grip, guideAt) = (Grip.Guide, line);
        else if (!free && Math.Abs(template.Layout == PlateTemplate.Right ? x - area.Left : y - area.Top) <= Near) grip = Grip.Edge;
        else
        {
            if (!several) Select([]);
            grip = Grip.Around;
        }
        CapturePointer(args.Pointer);
        args.Handled = true;
    }

    private void Move(object sender, PointerRoutedEventArgs args)
    {
        if (grip == Grip.None || template is null) return;
        var at = args.GetCurrentPoint(this).Position;
        to = at;
        // A click only chooses.
        if (!moved && Math.Abs(at.X - from.X) + Math.Abs(at.Y - from.Y) < 4) return;
        if (!moved && grip == Grip.Items && template.Layout != PlateTemplate.Free && selection.Any(i => !i.Shape))
        {
            Loosen?.Invoke(places);
            before = template;
        }
        moved = true;
        var (dx, dy) = ((at.X - from.X) / zoom / Composer.Mm, (at.Y - from.Y) / zoom / Composer.Mm);
        var reach = Snap / zoom / Composer.Mm;
        var (across, high) = (Math.Floor(Frame.Width / Composer.Mm), Math.Floor(Frame.Height / Composer.Mm));
        var was = before!;
        // What is snapped to: the reference lines, the frame and the edges of what is not being carried.
        List<double> Lines(bool flat) =>
        [
            .. was.Guides.Where(g => g.Across == flat).Select(g => g.At), 0, flat ? high : across,
            .. Items().Where(i => !selection.Contains(i) && (i.Shape || was.Layout == PlateTemplate.Free))
                .Select(i => PlateArrange.Box(was, i)).SelectMany(b => flat ? new[] { b.Y, b.Y - b.H } : [b.X, b.X - b.W])
        ];
        switch (grip)
        {
            case Grip.Pan:
                (left, top) = (held.Left + (float)(at.X - from.X), held.Top + (float)(at.Y - from.Y));
                Paint();
                break;
            case Grip.Around:
                Paint();
                break;
            case Grip.Guide:
                var lines = template.Guides.ToList();
                lines[guideAt] = lines[guideAt] with { At = Math.Round(lines[guideAt].Across ? FromFoot(at.Y) : FromRight(at.X)) };
                Edited?.Invoke(template with { Guides = lines });
                break;
            case Grip.Items when selection.Count > 0:
                var (x, y, w, h) = PlateArrange.Box(was, selection[^1]);
                var led = PlateSnap.Move(new PlateRow("text") { X = x, Y = y, W = w, H = h }, x - dx, y - dy, Lines(false), Lines(true), reach);
                // Ctrl holds the drag to across or to up and down, whichever it has gone farther in.
                if (args.KeyModifiers.HasFlag(VirtualKeyModifiers.Control))
                    led = Math.Abs(dx) >= Math.Abs(dy) ? led with { Y = y } : led with { X = x };
                Edited?.Invoke(PlateArrange.Move(was, selection, led.X - x, led.Y - y));
                break;
            case Grip.Size when selection.Count == 1:
                Resize(was, selection[0], dx, dy, Lines(false), Lines(true), reach);
                break;
            case Grip.Edge:
                var strip = was.Layout == PlateTemplate.Right;
                var edge = PlateSnap.To(strip ? FromRight(at.X) : FromFoot(at.Y), was.Guides.Where(g => g.Across != strip).Select(g => g.At), reach);
                Sized?.Invoke(strip ? Math.Clamp(edge, PlateTemplate.Narrowest, PlateTemplate.Widest) : Math.Clamp(edge, PlateTemplate.Lowest, PlateTemplate.Tallest));
                break;
        }
    }

    private void Resize(PlateTemplate was, PlateItem item, double dx, double dy, List<double> down, List<double> flat, double reach)
    {
        var (x, y, w, h) = PlateArrange.Box(was, item);
        var right = x - PlateSnap.To(x - Math.Round(w + dx), down, reach);
        var foot = y - PlateSnap.To(y - Math.Round(h + dy), flat, reach);
        if (item.Shape)
        {
            // A line may be laid flat or upright, so a side may come to nothing.
            var least = was.Shapes[item.Index].Kind == "Line" ? 0 : 2;
            var pulled = was.Shapes[item.Index] with { W = Math.Max(least, right), H = Math.Max(least, foot) };
            if (pulled.W + pulled.H > 0) Edited?.Invoke(was with { Shapes = was.Shapes.Select((s, n) => n == item.Index ? pulled : s).ToList() });
            return;
        }
        var box = was.Rows[item.Index] with
        {
            W = Math.Clamp(right, 10, Math.Max(10, Math.Min(400, x))), H = Math.Clamp(foot, 4, Math.Max(4, Math.Min(200, y)))
        };
        Edited?.Invoke(was with { Rows = was.Rows.Select((r, n) => n == item.Index ? box : r).ToList() });
    }

    private void Release(object sender, PointerRoutedEventArgs args)
    {
        var at = args.GetCurrentPoint(this).Position;
        var done = grip;
        grip = Grip.None;
        ReleasePointerCaptures();
        if (template is null) return;
        if (done == Grip.Around)
        {
            var area = new SKRect((float)Math.Min(from.X, at.X), (float)Math.Min(from.Y, at.Y), (float)Math.Max(from.X, at.X), (float)Math.Max(from.Y, at.Y));
            var inside = Items().Where(i => Screen(i) is { } box && box != SKRect.Empty && box.Left <= area.Right && box.Right >= area.Left
                && box.Top <= area.Bottom && box.Bottom >= area.Top).ToList();
            Select(area.Width + area.Height < 4 ? selection.ToList() : selection.Union(inside));
        }
        // A line let go on its ruler is put away.
        else if (done == Grip.Guide && guideAt >= 0 && guideAt < template.Guides.Count && (template.Guides[guideAt].Across ? at.Y < Ruler : at.X < Ruler))
            Edited?.Invoke(template with { Guides = template.Guides.Where((_, n) => n != guideAt).ToList() });
        else if (done == Grip.Guide) Edited?.Invoke(template);
        if (done != Grip.None) Settled?.Invoke();
    }
}
