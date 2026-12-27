using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Arto.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

namespace Arto.Sheets;

/// <summary>The title block designer, in a tab of its own: the block's rows or boxes, with the sheet drawn beside.</summary>
internal sealed partial class MainWindow
{
    private const string Usual = "Usual";
    private static readonly string[] LayoutNames = ["Strip at the right", "Strip along the foot", "Free boxes"];
    // Set while the designer is open: draws its preview again, and says whether it holds unsaved work.
    private Action? previewAgain;
    private Func<bool>? unsaved;

    // Those of this project and of the user's library; the project's own stand where both have one by a name.
    private IReadOnlyList<PlateTemplate> PlateTemplates()
    {
        var found = new Dictionary<string, PlateTemplate>(StringComparer.OrdinalIgnoreCase);
        Try(() => { foreach (var t in PlateLibrary.Mine.All()) found[t.Name] = t; });
        Try(() => { foreach (var t in project?.Plates() ?? []) found[t.Name] = t; });
        return found.Values.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void PickPlate(string name) => Try(() =>
    {
        if (project is null || sheet is null) return;
        var template = PlateTemplates().FirstOrDefault(t => t.Name == name);
        // The project keeps its own copy, so that its sheets look the same on another computer.
        if (template is not null) project.Save(template);
        Turn(sheet with { Plate = template?.Name ?? "" });
    });

    private void DesignPlates()
    {
        if (project is null || composer is null) return;
        if (designer is null)
        {
            designer = BuildDesigner();
            Grid.SetRow(designer, 3);
            Grid.SetColumnSpan(designer, 3);
            root.Children.Add(designer);
        }
        designing = true;
        Refresh();
        previewAgain?.Invoke();
    }

    private async Task<bool> LeaveDesigner() => unsaved?.Invoke() != true || await Ask("Close title blocks",
        new TextBlock { Text = "The title block has changes that are not saved.", TextWrapping = TextWrapping.Wrap }, "Discard changes");

    // Another project: its tabs and designer go.
    private void CloseProject()
    {
        opened.Clear();
        if (designer is not null) root.Children.Remove(designer);
        (designer, designing, previewAgain, unsaved) = (null, false, null, null);
    }

    private FrameworkElement BuildDesigner()
    {
        T Named<T>(T control, string name) where T : DependencyObject
        {
            AutomationProperties.SetName(control, name);
            return control;
        }
        NumberBox Number(string header, double least, double most) => Named(new NumberBox { Header = header, Minimum = least, Maximum = most, HorizontalAlignment = HorizontalAlignment.Stretch }, header);
        var names = Named(new ComboBox { Header = "Template", HorizontalAlignment = HorizontalAlignment.Stretch }, "Template");
        var name = Named(new TextBox { Header = "Name", MaxLength = PlateTemplate.NameLength, IsSpellCheckEnabled = false }, "Name");
        var layout = Named(new ComboBox { Header = "Layout", HorizontalAlignment = HorizontalAlignment.Stretch }, "Layout");
        foreach (var title in LayoutNames) layout.Items.Add(title);
        var width = Number("Width (mm)", PlateTemplate.Narrowest, PlateTemplate.Widest);
        var height = Number("Height (mm)", PlateTemplate.Lowest, PlateTemplate.Tallest);
        var list = Named(new ListView { Height = 260, SelectionMode = ListViewSelectionMode.Single }, "Rows");
        var field = Named(new ComboBox { Header = "Shows", HorizontalAlignment = HorizontalAlignment.Stretch }, "Shows");
        foreach (var (_, title) in PlateTemplate.Fields) field.Items.Add(title);
        var label = Named(new TextBox { Header = "Label", MaxLength = PlateTemplate.NameLength, IsSpellCheckEnabled = false }, "Label");
        var words = Named(new TextBox { Header = "Your own words", Height = 72, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = PlateTemplate.TextLength }, "Your own words");
        var size = Number("Lettering (points)", 5, 24);
        var bold = new CheckBox { Content = "Bold" };
        var foot = new CheckBox { Content = "In the ruled table" };
        var fromRight = Number("From right (mm)", 10, 1200);
        var fromFoot = Number("From foot (mm)", 4, 900);
        var wide = Number("Box width (mm)", 10, 400);
        var tall = Number("Box height (mm)", 4, 200);
        var preview = Named(new Image { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, "Preview of the sheet");
        var host = new Grid { Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Gainsboro), Padding = new(12) };
        host.Children.Add(preview);
        var said = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

        var rows = new List<PlateRow>();
        var filling = false;
        var all = PlateTemplates();
        var kept = "";
        double shownAt = 1;
        (Windows.Foundation.Point From, PlateRow Row, bool Resize)? held = null;

        double Or(NumberBox box, double otherwise) => double.IsNaN(box.Value) ? otherwise : box.Value;
        PlateTemplate Now() => new(name.Text, Or(width, 0), rows.ToList())
        {
            Layout = PlateTemplate.Layouts[Math.Max(0, layout.SelectedIndex)], Height = Or(height, 0)
        };
        bool Free() => layout.SelectedIndex == 2;
        string State(PlateTemplate template) => JsonSerializer.Serialize(template);
        unsaved = () => State(Now()) != kept;

        // The sheet the block is tried on: the one last looked at, or a sample.
        Sheet Target() => sheet ?? new Sheet("A-101", "Sheet title", "A3");

        string Line(PlateRow row) => (row.Foot && !Free() ? "Table: " : "") + PlateTemplate.Fields.First(f => f.Key == row.Field).Name
            + (row.Field == "text" && row.Text.Length > 0 ? $" \"{row.Text.Split('\r', '\n')[0]}\"" : "");

        void Show()
        {
            if (composer is null || host.ActualWidth < 80 || host.ActualHeight < 80) return;
            // Drawn through the composer on the folder's own sheet, without saving anything.
            try
            {
                var target = Target();
                var (w, h) = Composer.Page(target.Paper, target.Portrait);
                shownAt = Math.Min((host.ActualWidth - 24) / w, (host.ActualHeight - 24) / h);
                var scale = shownAt * (root.XamlRoot?.RasterizationScale ?? 1);
                using var surface = new SKBitmap(new SKImageInfo(Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)), SKColorType.Bgra8888, SKAlphaType.Premul));
                using (var canvas = new SKCanvas(surface))
                {
                    canvas.Scale((float)scale);
                    composer.Draw(canvas, target, (Now() with { Name = "Preview" }).Checked());
                    var at = list.SelectedIndex;
                    if (Free() && at >= 0 && at < rows.Count)
                    {
                        using var edge = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = (float)(1.5 / shownAt), Color = new SKColor(0x0F, 0x62, 0xFE) };
                        var box = Composer.Placed(rows[at], Composer.Frame(target.Paper, target.Portrait));
                        canvas.DrawRect(box, edge);
                        edge.Style = SKPaintStyle.Fill;
                        var corner = (float)(Handle / shownAt);
                        canvas.DrawRect(new SKRect(box.Right - corner, box.Bottom - corner, box.Right, box.Bottom), edge);
                    }
                }
                var bitmap = new WriteableBitmap(surface.Width, surface.Height);
                using (var pixels = bitmap.PixelBuffer.AsStream()) pixels.Write(surface.GetPixelSpan());
                bitmap.Invalidate();
                (preview.Source, preview.Width, preview.Height) = (bitmap, w * shownAt, h * shownAt);
                said.Text = "";
            }
            catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or IOException or ArgumentException)
            {
                said.Text = exception.Message;
            }
        }
        previewAgain = Show;

        void Shape()
        {
            width.Header = layout.SelectedIndex == 1 ? "Table width (mm)" : "Width (mm)";
            width.Visibility = Free() ? Visibility.Collapsed : Visibility.Visible;
            height.Visibility = layout.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            foot.Visibility = Free() ? Visibility.Collapsed : Visibility.Visible;
            foreach (var box in new[] { fromRight, fromFoot, wide, tall }) box.Visibility = Free() ? Visibility.Visible : Visibility.Collapsed;
        }

        void Edit(int at)
        {
            filling = true;
            var row = at >= 0 && at < rows.Count ? rows[at] : null;
            foreach (var control in new Control[] { field, label, words, size, bold, foot, fromRight, fromFoot, wide, tall }) control.IsEnabled = row is not null;
            field.SelectedIndex = row is null ? -1 : PlateTemplate.Fields.ToList().FindIndex(f => f.Key == row.Field);
            label.Text = row?.Label ?? "";
            words.Text = row?.Text ?? "";
            words.IsEnabled = row?.Field == "text";
            size.Value = row?.Size ?? 8;
            bold.IsChecked = row?.Bold == true;
            foot.IsChecked = row?.Foot == true;
            (fromRight.Value, fromFoot.Value, wide.Value, tall.Value) = (row?.X ?? double.NaN, row?.Y ?? double.NaN, row?.W ?? double.NaN, row?.H ?? double.NaN);
            filling = false;
        }

        void Fill(int choose)
        {
            filling = true;
            list.Items.Clear();
            foreach (var row in rows) list.Items.Add(Line(row));
            list.SelectedIndex = Math.Min(choose, rows.Count - 1);
            filling = false;
            Edit(list.SelectedIndex);
        }

        void Load(PlateTemplate template)
        {
            filling = true;
            (name.Text, width.Value, height.Value) = (template.Name, template.Width, template.Height);
            layout.SelectedIndex = Math.Max(0, PlateTemplate.Layouts.ToList().IndexOf(template.Layout));
            rows = template.Rows.ToList();
            filling = false;
            Shape();
            Fill(0);
            kept = State(Now());
            Show();
        }

        void Take()
        {
            var at = list.SelectedIndex;
            if (filling || at < 0 || at >= rows.Count || field.SelectedIndex < 0) return;
            var old = rows[at];
            var made = new PlateRow(PlateTemplate.Fields[field.SelectedIndex].Key, label.Text, words.Text.Replace("\r\n", "\n").Replace('\r', '\n'),
                Or(size, 8), bold.IsChecked == true, foot.IsChecked == true)
            { X = Or(fromRight, old.X), Y = Or(fromFoot, old.Y), W = Or(wide, old.W), H = Or(tall, old.H) };
            if (made == old) return;
            rows[at] = made;
            filling = true;
            list.Items[at] = Line(made);
            list.SelectedIndex = at;
            words.IsEnabled = made.Field == "text";
            filling = false;
            Show();
        }

        list.SelectionChanged += (_, _) => { if (!filling) { Edit(list.SelectedIndex); Show(); } };
        field.SelectionChanged += (_, _) => Take();
        label.TextChanged += (_, _) => Take();
        words.TextChanged += (_, _) => Take();
        foreach (var box in new[] { size, fromRight, fromFoot, wide, tall }) box.ValueChanged += (_, _) => Take();
        bold.Click += (_, _) => Take();
        foot.Click += (_, _) => Take();
        width.ValueChanged += (_, _) => { if (!filling) Show(); };
        height.ValueChanged += (_, _) => { if (!filling) Show(); };
        layout.SelectionChanged += (_, _) =>
        {
            if (filling) return;
            // Rows without a place are given one, ready to be dragged.
            if (Free()) rows = Now().Freed().Rows.ToList();
            Shape();
            Fill(Math.Max(0, list.SelectedIndex));
            Show();
        };
        host.SizeChanged += (_, _) => Show();

        // Free boxes are dragged on the preview; the corner resizes.
        preview.PointerPressed += (_, args) =>
        {
            if (!Free()) return;
            var target = Target();
            var frame = Composer.Frame(target.Paper, target.Portrait);
            var at = args.GetCurrentPoint(preview).Position;
            var point = new SKPoint((float)(at.X / shownAt), (float)(at.Y / shownAt));
            var hit = rows.FindLastIndex(r => Composer.Placed(r, frame).Contains(point));
            if (hit < 0) return;
            list.SelectedIndex = hit;
            var box = Composer.Placed(rows[hit], frame);
            var near = (float)(Handle * 1.5 / shownAt);
            held = (at, rows[hit], point.X >= box.Right - near && point.Y >= box.Bottom - near);
            preview.CapturePointer(args.Pointer);
        };
        preview.PointerMoved += (_, args) =>
        {
            var at = list.SelectedIndex;
            if (held is not { } drag || at < 0 || at >= rows.Count) return;
            var now = args.GetCurrentPoint(preview).Position;
            var (dx, dy) = (Math.Round((now.X - drag.From.X) / shownAt / Composer.Mm), Math.Round((now.Y - drag.From.Y) / shownAt / Composer.Mm));
            var target = Target();
            var frame = Composer.Frame(target.Paper, target.Portrait);
            var (across, down) = (Math.Floor(frame.Width / Composer.Mm), Math.Floor(frame.Height / Composer.Mm));
            var row = drag.Row;
            PlateRow made;
            if (drag.Resize)
                made = row with { W = Math.Clamp(row.W + dx, 10, Math.Max(10, Math.Min(400, row.X))), H = Math.Clamp(row.H + dy, 4, Math.Max(4, Math.Min(200, row.Y))) };
            else made = row with { X = Math.Clamp(row.X - dx, row.W, Math.Max(row.W, across)), Y = Math.Clamp(row.Y - dy, row.H, Math.Max(row.H, down)) };
            if (made == rows[at]) return;
            rows[at] = made;
            Edit(at);
            Show();
        };
        preview.PointerReleased += (_, _) => { held = null; preview.ReleasePointerCaptures(); };
        preview.PointerCaptureLost += (_, _) => held = null;

        void Names(string choose)
        {
            filling = true;
            names.Items.Clear();
            names.Items.Add("New from the usual layout");
            foreach (var t in all) names.Items.Add(t.Name);
            names.SelectedIndex = Math.Max(0, all.ToList().FindIndex(t => t.Name == choose) + 1);
            filling = false;
        }
        names.SelectionChanged += async (_, _) =>
        {
            if (filling || names.SelectedIndex < 0) return;
            var index = names.SelectedIndex;
            if (!await LeaveDesigner()) { Names(name.Text); return; }
            Load(index == 0 ? PlateTemplate.Standard($"Title block {all.Count + 1}") : all[index - 1]);
        };

        Button Action(string text, Action run)
        {
            var button = Named(new Button { Content = text }, text);
            button.Click += (_, _) => run();
            return button;
        }
        void Move(int by)
        {
            var at = list.SelectedIndex;
            if (at < 0 || at + by < 0 || at + by >= rows.Count) return;
            (rows[at], rows[at + by]) = (rows[at + by], rows[at]);
            Fill(at + by);
            Show();
        }
        bool Keep()
        {
            try
            {
                var template = Now().Checked();
                project!.Save(template);
                PlateLibrary.Mine.Save(template);
                version = project.Version;
                name.Text = template.Name;
                kept = State(Now());
                all = PlateTemplates();
                Names(template.Name);
                Show();
                said.Text = $"{template.Name} saved for this project and your library.";
                return true;
            }
            catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or IOException
                or UnauthorizedAccessException or JsonException or Microsoft.Data.Sqlite.SqliteException)
            {
                said.Text = exception.Message;
                return false;
            }
        }

        var order = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        order.Children.Add(Action("Add row", () =>
        {
            if (rows.Count >= PlateTemplate.MostRows) return;
            var at = list.SelectedIndex < 0 ? rows.Count : list.SelectedIndex + 1;
            rows.Insert(at, new("text", Text: "Words", Foot: at > 0 && rows[at - 1].Foot) { X = 130, Y = 30, W = 60, H = 10 });
            Fill(at);
            Show();
        }));
        order.Children.Add(Action("Remove row", () =>
        {
            var at = list.SelectedIndex;
            if (at < 0 || rows.Count == 1) return;
            rows.RemoveAt(at);
            Fill(at);
            Show();
        }));
        order.Children.Add(Action("Up", () => Move(-1)));
        order.Children.Add(Action("Down", () => Move(1)));

        StackPanel Column(params FrameworkElement[] parts)
        {
            var column = new StackPanel { Spacing = 8, Padding = new(12, 8, 12, 8) };
            foreach (var part in parts) column.Children.Add(part);
            return column;
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Padding = new(12, 4, 12, 4) };
        actions.Children.Add(Action("Save template", () => Keep()));
        actions.Children.Add(Action("Use on this sheet", () =>
        {
            if (sheet is null) { said.Text = "Make or choose a sheet first."; return; }
            if (!Keep()) return;
            var number = sheet.Number;
            PickPlate(name.Text);
            this.Show(sheet?.Number ?? number);
        }));
        actions.Children.Add(Action("Delete template", () =>
        {
            var gone = name.Text.Trim();
            if (!all.Any(t => t.Name.Equals(gone, StringComparison.OrdinalIgnoreCase))) return;
            Try(() => { project!.DeletePlate(gone); PlateLibrary.Mine.Delete(gone); version = project.Version; });
            all = PlateTemplates();
            Names("");
            Load(PlateTemplate.Standard($"Title block {all.Count + 1}"));
            said.Text = $"{gone} deleted. Sheets that used it show the usual one.";
        }));
        actions.Children.Add(said);

        var body = new Grid { Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White) };
        body.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        foreach (var columnWidth in new[] { new GridLength(300), new GridLength(240), new GridLength(1, GridUnitType.Star) })
            body.ColumnDefinitions.Add(new() { Width = columnWidth });
        var first = new ScrollViewer { Content = Column(names, name, layout, width, height, list, order) };
        var second = new ScrollViewer { Content = Column(field, label, words, size, bold, foot, fromRight, fromFoot, wide, tall) };
        Grid.SetColumn(second, 1);
        Grid.SetColumn(host, 2);
        Grid.SetRow(actions, 1);
        Grid.SetColumnSpan(actions, 3);
        foreach (var part in new FrameworkElement[] { first, second, host, actions }) body.Children.Add(part);

        var current = all.FirstOrDefault(t => t.Name == sheet?.Plate);
        Names(current?.Name ?? "");
        Load(current ?? PlateTemplate.Standard($"Title block {all.Count + 1}"));
        return body;
    }
}
