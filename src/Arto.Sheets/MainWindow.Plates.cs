using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using Arto.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

namespace Arto.Sheets;

/// <summary>The title block designer: rows of what the block shows, with the sheet drawn beside as it will look.</summary>
internal sealed partial class MainWindow
{
    private const string Usual = "Usual";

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

    private async void DesignPlates()
    {
        if (dialog || project is null || composer is null || sheet is null) return;
        var names = new ComboBox { Header = "Template", Width = 220 };
        AutomationProperties.SetName(names, "Template");
        var name = new TextBox { Header = "Name", Width = 220, MaxLength = PlateTemplate.NameLength, IsSpellCheckEnabled = false };
        AutomationProperties.SetName(name, "Name");
        var width = new NumberBox { Header = "Width (mm)", Width = 120, Minimum = PlateTemplate.Narrowest, Maximum = PlateTemplate.Widest };
        AutomationProperties.SetName(width, "Width in millimetres");
        var list = new ListView { Width = 260, Height = 300, SelectionMode = ListViewSelectionMode.Single };
        AutomationProperties.SetName(list, "Rows");
        var field = new ComboBox { Header = "Shows", Width = 200 };
        foreach (var (_, title) in PlateTemplate.Fields) field.Items.Add(title);
        AutomationProperties.SetName(field, "Shows");
        var label = new TextBox { Header = "Label", Width = 200, MaxLength = PlateTemplate.NameLength, IsSpellCheckEnabled = false };
        AutomationProperties.SetName(label, "Label");
        var words = new TextBox { Header = "Your own words", Width = 200, Height = 72, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = PlateTemplate.TextLength };
        AutomationProperties.SetName(words, "Your own words");
        var size = new NumberBox { Header = "Lettering (points)", Width = 200, Minimum = 5, Maximum = 24 };
        AutomationProperties.SetName(size, "Lettering in points");
        var bold = new CheckBox { Content = "Bold" };
        var foot = new CheckBox { Content = "In the table at the foot" };
        var preview = new Image { Width = 420, MaxHeight = 400, VerticalAlignment = VerticalAlignment.Top, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };
        AutomationProperties.SetName(preview, "Preview of the sheet");
        var said = new TextBlock { TextWrapping = TextWrapping.Wrap };

        var rows = new List<PlateRow>();
        var filling = false;
        var all = PlateTemplates();

        string Line(PlateRow row) => (row.Foot ? "Foot: " : "") + PlateTemplate.Fields.First(f => f.Key == row.Field).Name
            + (row.Field == "text" && row.Text.Length > 0 ? $" \"{row.Text.Split('\r', '\n')[0]}\"" : "");
        PlateTemplate Now() => new(name.Text, double.IsNaN(width.Value) ? 0 : width.Value, rows.ToList());

        void Show()
        {
            // Drawn through the composer, on a copy of the folder's own sheet, without saving anything.
            try
            {
                var template = Now() with { Name = "Preview" };
                var (w, h) = Composer.Page(sheet!.Paper, sheet.Portrait);
                var scale = 840 / w;
                using var surface = new SKBitmap(new SKImageInfo(840, Math.Max(1, (int)(h * scale)), SKColorType.Bgra8888, SKAlphaType.Premul));
                using (var canvas = new SKCanvas(surface))
                {
                    canvas.Scale(scale);
                    composer!.Draw(canvas, sheet, template.Checked());
                }
                var bitmap = new WriteableBitmap(surface.Width, surface.Height);
                using (var pixels = bitmap.PixelBuffer.AsStream()) pixels.Write(surface.GetPixelSpan());
                bitmap.Invalidate();
                preview.Source = bitmap;
                said.Text = "";
            }
            catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or IOException or ArgumentException)
            {
                said.Text = exception.Message;
            }
        }

        void Edit(int at)
        {
            filling = true;
            var row = at >= 0 && at < rows.Count ? rows[at] : null;
            foreach (var control in new Control[] { field, label, words, size, bold, foot }) control.IsEnabled = row is not null;
            field.SelectedIndex = row is null ? -1 : PlateTemplate.Fields.ToList().FindIndex(f => f.Key == row.Field);
            label.Text = row?.Label ?? "";
            words.Text = row?.Text ?? "";
            words.IsEnabled = row?.Field == "text";
            size.Value = row?.Size ?? 8;
            bold.IsChecked = row?.Bold == true;
            foot.IsChecked = row?.Foot == true;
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
            (name.Text, width.Value) = (template.Name, template.Width);
            rows = template.Rows.ToList();
            filling = false;
            Fill(0);
            Show();
        }

        void Take()
        {
            var at = list.SelectedIndex;
            if (filling || at < 0 || at >= rows.Count || field.SelectedIndex < 0) return;
            var made = new PlateRow(PlateTemplate.Fields[field.SelectedIndex].Key, label.Text, words.Text.Replace("\r\n", "\n").Replace('\r', '\n'),
                double.IsNaN(size.Value) ? 8 : size.Value, bold.IsChecked == true, foot.IsChecked == true);
            if (made == rows[at]) return;
            rows[at] = made;
            filling = true;
            list.Items[at] = Line(made);
            list.SelectedIndex = at;
            words.IsEnabled = made.Field == "text";
            filling = false;
            Show();
        }

        list.SelectionChanged += (_, _) => { if (!filling) Edit(list.SelectedIndex); };
        field.SelectionChanged += (_, _) => Take();
        label.TextChanged += (_, _) => Take();
        words.TextChanged += (_, _) => Take();
        size.ValueChanged += (_, _) => Take();
        bold.Click += (_, _) => Take();
        foot.Click += (_, _) => Take();
        width.ValueChanged += (_, _) => { if (!filling) Show(); };

        void Names(string choose)
        {
            filling = true;
            names.Items.Clear();
            names.Items.Add("New from the usual layout");
            foreach (var t in all) names.Items.Add(t.Name);
            names.SelectedIndex = Math.Max(0, all.ToList().FindIndex(t => t.Name == choose) + 1);
            filling = false;
        }
        names.SelectionChanged += (_, _) =>
        {
            if (filling || names.SelectedIndex < 0) return;
            Load(names.SelectedIndex == 0 ? PlateTemplate.Standard($"Title block {all.Count + 1}") : all[names.SelectedIndex - 1]);
        };

        Button Action(string text, Action run)
        {
            var button = new Button { Content = text };
            AutomationProperties.SetName(button, text);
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
                all = PlateTemplates();
                Names(template.Name);
                said.Text = $"{template.Name} saved for this project and your library.";
                return true;
            }
            catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or IOException
                or UnauthorizedAccessException or System.Text.Json.JsonException or Microsoft.Data.Sqlite.SqliteException)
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
            rows.Insert(at, new("text", Text: "Words", Foot: at > 0 && rows[at - 1].Foot));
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

        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var control in new FrameworkElement[] { names, name, width }) top.Children.Add(control);
        var left = new StackPanel { Spacing = 8 };
        left.Children.Add(list);
        left.Children.Add(order);
        var line = new StackPanel { Spacing = 8 };
        foreach (var control in new FrameworkElement[] { field, label, words, size, bold, foot }) line.Children.Add(control);
        var columns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var part in new FrameworkElement[] { left, line, preview }) columns.Children.Add(part);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        actions.Children.Add(Action("Save template", () => Keep()));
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
        var body = new StackPanel { Spacing = 8 };
        foreach (var part in new FrameworkElement[] { top, columns, actions, said }) body.Children.Add(part);
        var window = new ContentDialog
        {
            Title = TextSizes.TitleText("Title blocks"), Content = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto },
            PrimaryButtonText = "Save and use on this sheet", CloseButtonText = "Close", XamlRoot = root.XamlRoot, RequestedTheme = ElementTheme.Light
        };
        window.Resources["ContentDialogMaxWidth"] = 1000.0;
        window.Resources["ContentDialogMaxHeight"] = 720.0;
        window.PrimaryButtonClick += (_, args) => { if (!Keep()) args.Cancel = true; };

        var current = all.FirstOrDefault(t => t.Name == sheet.Plate);
        Names(current?.Name ?? "");
        Load(current ?? PlateTemplate.Standard($"Title block {all.Count + 1}"));
        dialog = true;
        ContentDialogResult answer;
        try { answer = await window.ShowAsync(); }
        finally { dialog = false; }
        if (answer == ContentDialogResult.Primary) PickPlate(name.Text.Trim());
        else Refresh();
    }
}
