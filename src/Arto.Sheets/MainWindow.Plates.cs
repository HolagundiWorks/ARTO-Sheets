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
    // Takes back the designer's last change, or makes it again.
    private Action<bool>? designerBack;
    private PlateAnchor alignTo;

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
            Grid.SetRow(designer, 1);
            drawing.Children.Add(designer);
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
        if (designer is not null) drawing.Children.Remove(designer);
        (designer, designing, previewAgain, unsaved, designerBack) = (null, false, null, null, null);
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
        var list = Named(new ListView { Height = 180, SelectionMode = ListViewSelectionMode.Single }, "Rows");
        var palette = Named(new ListView { Height = 160, SelectionMode = ListViewSelectionMode.Single, CanDragItems = true, Header = "Drag onto the block" }, "Items to drag");
        foreach (var title in PlateShape.Kinds) palette.Items.Add(new ListViewItem { Content = title, Tag = "shape:" + title });
        foreach (var (key, title) in PlateTemplate.Fields) palette.Items.Add(new ListViewItem { Content = title, Tag = "field:" + key });
        palette.DragItemsStarting += (_, args) =>
        {
            var tag = (args.Items[0] as ListViewItem ?? palette.Items.OfType<ListViewItem>().FirstOrDefault(i => Equals(i.Content, args.Items[0])))?.Tag as string;
            if (tag is null) return;
            args.Data.SetText(tag);
            args.Data.RequestedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
        };
        var field = Named(new ComboBox { Header = "Shows", HorizontalAlignment = HorizontalAlignment.Stretch }, "Shows");
        foreach (var (_, title) in PlateTemplate.Fields) field.Items.Add(title);
        var label = Named(new TextBox { Header = "Label", MaxLength = PlateTemplate.NameLength, IsSpellCheckEnabled = false }, "Label");
        var words = Named(new TextBox { Header = "Your own words", Height = 72, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = PlateTemplate.TextLength }, "Your own words");
        var size = Number("Lettering (points)", 5, 24);
        var bold = new CheckBox { Content = "Bold" };
        var foot = new CheckBox { Content = "In the ruled table" };
        var fromRight = Number("From right (mm)", -100, 1300);
        var fromFoot = Number("From foot (mm)", -100, 1000);
        var wide = Number("Width (mm)", 0, 1200);
        var tall = Number("Height (mm)", 0, 900);
        var kind = Named(new ComboBox { Header = "Shape", HorizontalAlignment = HorizontalAlignment.Stretch }, "Shape");
        foreach (var title in PlateShape.Kinds) kind.Items.Add(title);
        ComboBox Colour(string header)
        {
            var box = Named(new ComboBox { Header = header, HorizontalAlignment = HorizontalAlignment.Stretch }, header);
            box.Items.Add(new ComboBoxItem { Content = "None", Tag = "" });
            foreach (var (title, argb) in PlateShape.Colours)
            {
                var swatch = new Border
                {
                    Width = 16, Height = 16, CornerRadius = new(2), BorderThickness = new(1),
                    BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Gray),
                    Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb))
                };
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                line.Children.Add(swatch);
                line.Children.Add(new TextBlock { Text = title });
                var item = new ComboBoxItem { Content = line, Tag = title };
                AutomationProperties.SetName(item, title);
                box.Items.Add(item);
            }
            return box;
        }
        var fill = Colour("Fill");
        var stroke = Colour("Line colour");
        var weight = Number("Line weight (points)", 0, 12);
        weight.SmallChange = 0.25;
        var front = new CheckBox { Content = "Over the words" };
        var host = new PlateSurface(font);
        var said = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

        var rows = new List<PlateRow>();
        var shapes = new List<PlateShape>();
        var guides = new List<PlateGuide>();
        var filling = false;
        var all = PlateTemplates();
        var kept = "";

        double Or(NumberBox box, double otherwise) => double.IsNaN(box.Value) ? otherwise : box.Value;
        PlateTemplate Now() => new(name.Text, Or(width, 0), rows.ToList())
        {
            Layout = PlateTemplate.Layouts[Math.Max(0, layout.SelectedIndex)], Height = Or(height, 0), Guides = guides.ToList(), Shapes = shapes.ToList()
        };
        void Set(PlateTemplate t) => (rows, shapes, guides) = (t.Rows.ToList(), (t.Shapes ?? []).ToList(), (t.Guides ?? []).ToList());
        bool Free() => layout.SelectedIndex == 2;
        string State(PlateTemplate template) => JsonSerializer.Serialize(template);
        unsaved = () => State(Now()) != kept;

        // The sheet the block is tried on: the one last looked at, or a sample.
        Sheet Target() => sheet ?? new Sheet("A-101", "Sheet title", "A3");

        string Line(PlateRow row) => (row.Foot && !Free() ? "Table: " : "") + PlateTemplate.Fields.First(f => f.Key == row.Field).Name
            + (row.Field == "text" && row.Text.Length > 0 ? $" \"{row.Text.Split('\r', '\n')[0]}\"" : "");

        // What Undo goes back through: the block after each change, and those taken back.
        var past = new List<PlateTemplate>();
        var ahead = new List<PlateTemplate>();
        // Set while one change is made in several steps.
        var holding = false;
        void Note()
        {
            if (holding || host.Dragging) return;
            var now = Now() with { Name = "" };
            if (past.Count > 0 && State(past[^1]) == State(now)) return;
            past.Add(now);
            if (past.Count > 100) past.RemoveAt(0);
            ahead.Clear();
        }

        void Show()
        {
            Note();
            if (composer is null) return;
            // Drawn through the composer as the folder's sheets are, without saving anything.
            try
            {
                host.Show(composer, Target(), (Now() with { Name = "Preview" }).Checked());
                said.Text = "";
            }
            catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or IOException or ArgumentException)
            {
                said.Text = exception.Message;
            }
        }
        previewAgain = Show;

        // The controls are those of the leading item: a shape's, or a row's with its box.
        void Properties()
        {
            PlateItem? lead = host.Selection.Count > 0 ? host.Selection[^1] : null;
            var shape = lead is { Shape: true } s && s.Index < shapes.Count ? shapes[s.Index] : null;
            var row = lead is { Shape: false } r && r.Index < rows.Count ? rows[r.Index] : null;
            var was = filling;
            filling = true;
            width.Header = layout.SelectedIndex == 1 ? "Table width (mm)" : "Strip width (mm)";
            width.Visibility = Free() ? Visibility.Collapsed : Visibility.Visible;
            height.Header = "Strip height (mm)";
            height.Visibility = layout.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var control in new FrameworkElement[] { field, label, words, size, bold, foot })
                control.Visibility = shape is null ? Visibility.Visible : Visibility.Collapsed;
            foot.Visibility = shape is null && !Free() ? Visibility.Visible : Visibility.Collapsed;
            foreach (var control in new FrameworkElement[] { kind, fill, stroke, weight, front })
                control.Visibility = shape is null ? Visibility.Collapsed : Visibility.Visible;
            foreach (var control in new FrameworkElement[] { fromRight, fromFoot, wide, tall })
                control.Visibility = shape is not null || Free() ? Visibility.Visible : Visibility.Collapsed;
            foreach (var control in new Control[] { field, label, words, size, bold, foot }) control.IsEnabled = row is not null;
            field.SelectedIndex = row is null ? -1 : PlateTemplate.Fields.ToList().FindIndex(f => f.Key == row.Field);
            label.Text = row?.Label ?? "";
            words.Text = row?.Text ?? "";
            words.IsEnabled = row?.Field == "text";
            size.Value = row?.Size ?? 8;
            bold.IsChecked = row?.Bold == true;
            foot.IsChecked = row?.Foot == true;
            if (shape is not null)
            {
                int Index(string colour) => string.IsNullOrEmpty(colour) ? 0 : PlateShape.Colours.ToList().FindIndex(c => c.Name == colour) + 1;
                kind.SelectedItem = shape.Kind;
                (fill.SelectedIndex, stroke.SelectedIndex, weight.Value, front.IsChecked) = (Index(shape.Fill), Index(shape.Stroke), shape.Weight, shape.Front);
                fill.IsEnabled = shape.Kind != "Line";
                (fromRight.Value, fromFoot.Value, wide.Value, tall.Value) = (shape.X, shape.Y, shape.W, shape.H);
            }
            else (fromRight.Value, fromFoot.Value, wide.Value, tall.Value) = (row?.X ?? double.NaN, row?.Y ?? double.NaN, row?.W ?? double.NaN, row?.H ?? double.NaN);
            list.SelectedIndex = row is null ? -1 : lead!.Value.Index;
            filling = was;
        }

        void Fill()
        {
            var was = filling;
            filling = true;
            list.Items.Clear();
            foreach (var row in rows) list.Items.Add(Line(row));
            filling = was;
        }

        // Shows a changed block with these items chosen.
        void Become(PlateTemplate template, IEnumerable<PlateItem> chosen)
        {
            var items = chosen.ToList();
            Set(template);
            Fill();
            Show();
            host.Select(items);
        }

        void Load(PlateTemplate template)
        {
            filling = true;
            (name.Text, width.Value, height.Value) = (template.Name, template.Width, template.Height);
            layout.SelectedIndex = Math.Max(0, PlateTemplate.Layouts.ToList().IndexOf(template.Layout));
            Set(template);
            filling = false;
            past.Clear();
            ahead.Clear();
            Fill();
            Show();
            host.Select(rows.Count > 0 ? [new PlateItem(false, 0)] : []);
            kept = State(Now());
            host.Fit();
        }

        // What is typed or picked goes to the leading item.
        void Take()
        {
            if (filling || host.Selection.Count == 0) return;
            var lead = host.Selection[^1];
            static string Tagged(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            if (lead.Shape)
            {
                if (lead.Index >= shapes.Count || kind.SelectedItem is not string now) return;
                var old = shapes[lead.Index];
                var made = new PlateShape(now, Or(fromRight, old.X), Or(fromFoot, old.Y), Or(wide, old.W), Or(tall, old.H))
                { Fill = Tagged(fill), Stroke = Tagged(stroke), Weight = Or(weight, old.Weight), Front = front.IsChecked == true };
                if (made == old || made.W + made.H <= 0) return;
                shapes[lead.Index] = made;
                fill.IsEnabled = now != "Line";
            }
            else
            {
                if (lead.Index >= rows.Count || field.SelectedIndex < 0) return;
                var old = rows[lead.Index];
                var made = new PlateRow(PlateTemplate.Fields[field.SelectedIndex].Key, label.Text, words.Text.Replace("\r\n", "\n").Replace('\r', '\n'),
                    Or(size, 8), bold.IsChecked == true, foot.IsChecked == true)
                { X = Or(fromRight, old.X), Y = Or(fromFoot, old.Y), W = Or(wide, old.W), H = Or(tall, old.H) };
                if (made == old) return;
                rows[lead.Index] = made;
                words.IsEnabled = made.Field == "text";
                filling = true;
                list.Items[lead.Index] = Line(made);
                list.SelectedIndex = lead.Index;
                filling = false;
            }
            Show();
        }

        list.SelectionChanged += (_, _) => { if (!filling && list.SelectedIndex >= 0) host.Select([new(false, list.SelectedIndex)]); };
        foreach (var box in new[] { field, kind, fill, stroke }) box.SelectionChanged += (_, _) => Take();
        label.TextChanged += (_, _) => Take();
        words.TextChanged += (_, _) => Take();
        foreach (var box in new[] { size, weight, fromRight, fromFoot, wide, tall }) box.ValueChanged += (_, _) => Take();
        foreach (var box in new[] { bold, foot, front }) box.Click += (_, _) => Take();
        width.ValueChanged += (_, _) => { if (!filling) Show(); };
        height.ValueChanged += (_, _) => { if (!filling) Show(); };

        // The rows of a strip become free boxes where they were drawn; one that was not drawn is stacked by itself.
        void Loose(IReadOnlyList<(PlateRow Row, SKRect Box)> places)
        {
            var frame = Composer.Frame(Target().Paper, Target().Portrait);
            var standing = rows.Select(row =>
            {
                var box = places.FirstOrDefault(p => p.Row == row);
                if (box.Row is null) return row with { W = 0, H = 0 };
                var (w, h) = (Math.Clamp(Math.Round(box.Box.Width / Composer.Mm, 1), 10, 400), Math.Clamp(Math.Round(box.Box.Height / Composer.Mm, 1), 4, 200));
                return row with { X = Math.Max(w, Math.Round((frame.Right - box.Box.Left) / Composer.Mm, 1)), Y = Math.Max(h, Math.Round((frame.Bottom - box.Box.Top) / Composer.Mm, 1)), W = w, H = h };
            }).ToList();
            rows = (Now() with { Rows = standing }).Freed().Rows.ToList();
            filling = true;
            layout.SelectedIndex = 2;
            filling = false;
            Fill();
            Show();
            Properties();
            said.Text = "The rows are now free boxes, so that each can be moved.";
        }
        layout.SelectionChanged += (_, _) =>
        {
            if (filling) return;
            // Rows without a place are given one, ready to be dragged.
            if (Free()) rows = Now().Freed().Rows.ToList();
            Fill();
            Show();
            Properties();
            host.Fit();
        };

        // Undo and redo go through the blocks kept, leaving the name as it is.
        void Back(bool again)
        {
            if (again ? ahead.Count == 0 : past.Count < 2) { said.Text = again ? "Nothing to redo." : "Nothing to undo."; return; }
            var chosen = host.Selection.ToList();
            if (again) { past.Add(ahead[^1]); ahead.RemoveAt(ahead.Count - 1); }
            else { ahead.Add(past[^1]); past.RemoveAt(past.Count - 1); }
            var template = past[^1];
            holding = true;
            filling = true;
            (width.Value, height.Value) = (template.Width, template.Height);
            layout.SelectedIndex = Math.Max(0, PlateTemplate.Layouts.ToList().IndexOf(template.Layout));
            Set(template);
            filling = false;
            Fill();
            Show();
            host.Select(chosen.Where(i => PlateArrange.Has(template, i)));
            holding = false;
            said.Text = again ? "Redone." : "Undone.";
        }
        designerBack = Back;

        // What the items are lined up with when there is only one: the block, or for free boxes the whole frame.
        (double, double, double, double) Within()
        {
            var frame = Composer.Frame(Target().Paper, Target().Portrait);
            var area = Free() ? frame : Composer.PlateArea(Now(), frame);
            return (Math.Round((frame.Right - area.Left) / Composer.Mm, 1), Math.Round((frame.Bottom - area.Top) / Composer.Mm, 1),
                Math.Round((frame.Right - area.Right) / Composer.Mm, 1), Math.Round((frame.Bottom - area.Bottom) / Composer.Mm, 1));
        }

        // Moving and ordering rows needs them free.
        bool Ready()
        {
            if (host.Selection.Count == 0) { said.Text = "Choose something first."; return false; }
            if (!Free() && host.Selection.Any(i => !i.Shape)) Loose(host.Places);
            return true;
        }
        // Making rows free on the way is part of the one change.
        void Once(Action change)
        {
            holding = true;
            try { change(); }
            finally { holding = false; }
            Note();
        }
        void Aligned(PlateAlign how) => Once(() => { if (Ready()) Become(PlateArrange.Align(Now(), host.Selection, how, Within(), alignTo), host.Selection); });
        void Nudge(double x, double y) => Once(() => { if (Ready()) Become(PlateArrange.Move(Now(), host.Selection, x, y), host.Selection); });
        void Spread(bool across)
        {
            if (host.Selection.Count < 3) { said.Text = "Choose three or more to distribute."; return; }
            Once(() => { if (Ready()) Become(PlateArrange.Distribute(Now(), host.Selection, across), host.Selection); });
        }
        void Ordered(bool over)
        {
            Once(() =>
            {
                if (!Ready()) return;
                var (made, chosen) = PlateArrange.Order(Now(), host.Selection, over);
                Become(made, chosen);
            });
        }
        void Discard()
        {
            if (host.Selection.Count == 0) { said.Text = "Choose something first."; return; }
            var lastRow = !rows.Where((_, n) => !host.Selection.Contains(new(false, n))).Any();
            Become(PlateArrange.Remove(Now(), host.Selection), []);
            if (lastRow) said.Text = "A title block keeps at least one row.";
        }
        void Copy()
        {
            if (host.Selection.Count == 0) { said.Text = "Choose something first."; return; }
            var (made, copies) = PlateArrange.Duplicate(Now(), host.Selection);
            Become(made, copies);
        }
        void Everything() => host.Select([.. Enumerable.Range(0, rows.Count).Select(n => new PlateItem(false, n)),
            .. Enumerable.Range(0, shapes.Count).Select(n => new PlateItem(true, n))]);

        // The same list under the Arrange button and on the right button.
        IEnumerable<MenuFlyoutItemBase> Arranging()
        {
            MenuFlyoutItem Entry(string text, Action run, string keys = "")
            {
                var item = new MenuFlyoutItem { Text = text, KeyboardAcceleratorTextOverride = keys };
                item.Click += (_, _) => run();
                return item;
            }
            yield return Entry("Bring to front", () => Ordered(true));
            yield return Entry("Send to back", () => Ordered(false));
            yield return new MenuFlyoutSeparator();
            yield return Entry("Align left", () => Aligned(PlateAlign.Left));
            yield return Entry("Align centre", () => Aligned(PlateAlign.Centre));
            yield return Entry("Align right", () => Aligned(PlateAlign.Right));
            yield return Entry("Align top", () => Aligned(PlateAlign.Top));
            yield return Entry("Align middle", () => Aligned(PlateAlign.Middle));
            yield return Entry("Align bottom", () => Aligned(PlateAlign.Bottom));
            yield return Entry("Distribute horizontally", () => Spread(true));
            yield return Entry("Distribute vertically", () => Spread(false));
            yield return new MenuFlyoutSeparator();
            yield return Entry("Select all", Everything, "Ctrl+A");
            yield return Entry("Duplicate", Copy, "Ctrl+D");
            yield return Entry("Delete", Discard, "Del");
        }

        // A new item is placed with its middle where asked.
        void AddShape(string shapeKind, double x, double y)
        {
            if (!PlateShape.Kinds.Contains(shapeKind) || shapes.Count >= PlateTemplate.MostShapes) return;
            var (w, h) = shapeKind == "Line" ? (40.0, 0.0) : (30.0, 15.0);
            shapes.Add(new(shapeKind, x + w / 2, y + h / 2, w, h));
            Become(Now(), [new(true, shapes.Count - 1)]);
        }
        host.Selected = Properties;
        host.Edited = made =>
        {
            Set(made);
            Show();
            Properties();
        };
        host.Loosen = Loose;
        host.Settled = Note;
        host.Nudged = Nudge;
        host.Sized = mm => (layout.SelectedIndex == 0 ? width : height).Value = mm;
        host.Offers = Arranging;
        host.Asked = asked =>
        {
            if (asked == "delete") Discard();
            else if (asked == "duplicate") Copy();
            else Everything();
        };
        host.Dropped = (tag, x, y) =>
        {
            if (tag.StartsWith("shape:", StringComparison.Ordinal)) AddShape(tag[6..], x, y);
            else if (tag.StartsWith("field:", StringComparison.Ordinal))
            {
                var key = tag[6..];
                if (!PlateTemplate.Fields.Any(f => f.Key == key) || rows.Count >= PlateTemplate.MostRows) return;
                Once(() =>
                {
                    // Something placed by hand is a free box.
                    if (!Free()) Loose(host.Places);
                    var high = key is "logo" or "north" or "revisions" ? 20.0 : 7;
                    rows.Add(new(key, Text: key == "text" ? "Words" : "") { X = Math.Max(60, x + 30), Y = Math.Max(high, y + high / 2), W = 60, H = high });
                    Become(Now(), [new(false, rows.Count - 1)]);
                });
            }
        };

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
            Become(Now(), [new(false, at + by)]);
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
            Become(Now(), [new(false, at)]);
        }));
        order.Children.Add(Action("Up", () => Move(-1)));
        order.Children.Add(Action("Down", () => Move(1)));

        StackPanel Column(params FrameworkElement[] parts)
        {
            var column = new StackPanel { Spacing = 8, Padding = new(12, 8, 12, 8) };
            foreach (var part in parts) column.Children.Add(part);
            return column;
        }
        var addShape = Named(new DropDownButton { Content = "Add shape" }, "Add shape");
        var kinds = new MenuFlyout();
        foreach (var title in PlateShape.Kinds)
        {
            var item = new MenuFlyoutItem { Text = title };
            item.Click += (_, _) =>
            {
                // In the middle of the block.
                var frame = Composer.Frame(Target().Paper, Target().Portrait);
                var area = Composer.PlateArea(Now(), frame);
                AddShape(title, Math.Round((frame.Right - area.MidX) / Composer.Mm), Math.Round((frame.Bottom - area.MidY) / Composer.Mm));
            };
            kinds.Items.Add(item);
        }
        addShape.Flyout = kinds;
        var arrange = Named(new DropDownButton { Content = "Arrange" }, "Arrange");
        var arrangeMenu = new MenuFlyout();
        foreach (var item in Arranging()) arrangeMenu.Items.Add(item);
        arrange.Flyout = arrangeMenu;

        var actions = new StackPanel { Spacing = 4, Padding = new(8) };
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
        actions.Children.Add(addShape);
        actions.Children.Add(arrange);
        var anchor = Named(new ComboBox(), "Align to");
        foreach (var title in new[] { "Align to selection", "Align to first chosen", "Align to block" }) anchor.Items.Add(title);
        anchor.SelectedIndex = (int)alignTo;
        anchor.SelectionChanged += (_, _) => alignTo = (PlateAnchor)Math.Max(0, anchor.SelectedIndex);
        actions.Children.Add(anchor);
        actions.Children.Add(Action("Delete item", Discard));
        actions.Children.Add(Action("Fit view", host.Fit));
        actions.Children.Add(Action("Clear reference lines", () => { guides = []; Show(); }));
        foreach (var item in actions.Children.OfType<Control>()) item.HorizontalAlignment = HorizontalAlignment.Stretch;
        // They stand in a pane on the right of the canvas, which opens under the pointer as the sheet's does.
        var section = new PaneSection("settings", "Title block", Pane.Section("settings", "Title block", actions, true));
        var pane = new AutoPane(Pane.Edge(new ScrollViewer { Content = section.Body }), [section], false);
        said.Padding = new(12, 4, 12, 4);

        var body = new Grid();
        body.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        // The canvas has the whole width; what is set and picked stands in a pane on the left, one part at a time.
        PaneSection Part(string icon, string title, FrameworkElement content, bool open) => new(icon, title, Pane.Section(icon, title, content, open));
        var template = Part("settings", "Template", Column(names, name, layout, width, height), true);
        var things = Part("floorplan", "Items", Column(palette, list, order), false);
        var chosenItem = Part("list", "Selected item", Column(field, kind, label, words, size, bold, foot, fill, stroke, weight, front, fromRight, fromFoot, wide, tall), false);
        var parts = new StackPanel();
        foreach (var part in new[] { template, things, chosenItem }) parts.Children.Add(part.Body);
        var leftSurface = Pane.Edge(new ScrollViewer { Content = parts });
        leftSurface.Width = 288;
        var left = new AutoPane(leftSurface, [template, things, chosenItem], true);
        // Clear of the ruler down the side.
        left.Margin = new(20, 0, 0, 0);
        // Choosing on the canvas makes the pane ready at the item's own part; it still opens only under the pointer.
        host.Selected += () => { if (host.Selection.Count > 0) chosenItem.Body.IsExpanded = true; };
        // The pane stays while something is carried out of it.
        palette.DragItemsStarting += (_, _) => left.Hold(things);
        palette.DragItemsCompleted += (_, _) => left.Hold(null);
        Grid.SetRow(said, 1);
        foreach (var part in new FrameworkElement[] { host, left, pane, said }) body.Children.Add(part);
        // A box being typed in keeps these keys for its own words.
        body.KeyDown += (_, args) =>
        {
            if (!Held(Windows.System.VirtualKey.Control) || args.Key is not (Windows.System.VirtualKey.Z or Windows.System.VirtualKey.Y)) return;
            Back(args.Key == Windows.System.VirtualKey.Y);
            args.Handled = true;
        };

        var current = all.FirstOrDefault(t => t.Name == sheet?.Plate);
        Names(current?.Name ?? "");
        Load(current ?? PlateTemplate.Standard($"Title block {all.Count + 1}"));
        return body;
    }
}
