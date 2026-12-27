using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using Arto.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.Storage.Pickers;

namespace Arto.Sheets;

/// <summary>The drawing tree on the left, the sheet in the middle, what is chosen on the right.</summary>
internal sealed partial class MainWindow : Window
{
    // The branches offered in the drawing tree.
    private static readonly string[] Groups = ["Architectural", "Structural", "Electrical", "Plumbing", "Site"];
    private const double Handle = 8;

    private readonly SKTypeface? font;
    private readonly Grid root = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.White) };
    private readonly TreeView tree = new() { SelectionMode = TreeViewSelectionMode.None };
    private readonly ListView notes = new() { SelectionMode = ListViewSelectionMode.Single, CanDragItems = true };
    private IReadOnlyList<(string Drawing, string Title)> offered = [];
    private readonly Dictionary<TreeViewNode, Action> nodes = [];
    private readonly Image page = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly Grid table = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Gainsboro), Padding = new(12) };
    private readonly StackPanel properties = new() { Spacing = 4, Padding = new(12) };
    private readonly TextBlock status = new() { Padding = new(12, 2, 12, 2), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly List<Button> needsProject = [];
    private readonly List<Button> needsSheet = [];

    private ProjectFolder? project;
    private Composer? composer;
    private Sheet? sheet;
    private int chosen = -1;
    private long version = -1;
    private DateTime written;
    // Pixels of the window to a point of paper.
    private double zoom = 1;
    private (Windows.Foundation.Point From, SheetItem Item, bool Resize)? drag;
    private bool dialog;

    public MainWindow(string? open)
    {
        var fontFile = Path.Combine(AppContext.BaseDirectory, "Assets", "NotoSans-Regular.ttf");
        font = File.Exists(fontFile) ? SKTypeface.FromFile(fontFile) : null;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "arto.ico"));
        Build();
        Content = root;
        Title = "ARTO Sheets";
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(2);
        timer.Tick += (_, _) => Watch();
        timer.Start();
        if (open is not null) Open(Directory.Exists(open) ? open : Path.GetDirectoryName(Path.GetFullPath(open)) ?? open);
        else
        {
            Refresh();
            Say("Open a project folder: the one that holds its drawings.");
        }
    }

    private void Build()
    {
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.ColumnDefinitions.Add(new() { Width = new(240) });
        root.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new() { Width = new(264) });

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Padding = new(8, 4, 8, 4) };
        void Command(string icon, string text, Action run, List<Button>? group)
        {
            var button = new Button { Content = Icons.Label(icon, text) };
            AutomationProperties.SetName(button, text);
            button.Click += (_, _) => run();
            group?.Add(button);
            bar.Children.Add(button);
        }
        Command("folder--open", "Open project", Choose, null);
        Command("document--add", "New sheet", NewSheet, needsProject);
        Command("document--add", "Make sheet set", MakeSet, needsProject);
        Command("floorplan", "Add drawing", () => Add(SheetItem.Plan), needsSheet);
        Command("list", "Add schedule", () => Add(SheetItem.Schedule), needsSheet);
        Command("category", "Add specifications", () => Add(SheetItem.Specifications), needsSheet);
        Command("document--add", "Add note", () => PlaceNote(Math.Max(0, notes.SelectedIndex), null), needsSheet);
        Command("document--pdf", "Issue PDF set", Issue, needsProject);
        Command("upload", "Share", Share, needsProject);
        Grid.SetColumnSpan(bar, 3);
        root.Children.Add(bar);

        AutomationProperties.SetName(tree, "Drawing tree");
        tree.ItemInvoked += (_, args) =>
        {
            if (args.InvokedItem is TreeViewNode node && nodes.TryGetValue(node, out var act)) act();
        };
        var left = new Grid();
        left.RowDefinitions.Add(new() { Height = new(2, GridUnitType.Star) });
        left.RowDefinitions.Add(new() { Height = GridLength.Auto });
        left.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        var heading = TextSizes.SectionText("Notes - drag onto the sheet");
        heading.Margin = new(12, 4, 12, 4);
        AutomationProperties.SetName(notes, "Notes");
        // Dragged onto the sheet, or added by a double click, Enter or Add note.
        notes.DragItemsStarting += (_, args) =>
        {
            args.Data.SetText(notes.Items.IndexOf(args.Items[0]).ToString(CultureInfo.InvariantCulture));
            args.Data.RequestedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
        };
        notes.DoubleTapped += (_, _) => PlaceNote(notes.SelectedIndex, null);
        notes.KeyDown += (_, args) => { if (args.Key == Windows.System.VirtualKey.Enter) PlaceNote(notes.SelectedIndex, null); };
        Grid.SetRow(heading, 1);
        Grid.SetRow(notes, 2);
        left.Children.Add(tree);
        left.Children.Add(heading);
        left.Children.Add(notes);
        Grid.SetRow(left, 1);
        root.Children.Add(left);
        table.AllowDrop = true;
        table.DragOver += (_, args) =>
        {
            if (sheet is not null) args.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
        };
        table.Drop += async (_, args) =>
        {
            var at = args.GetPosition(page);
            if (args.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)
                && int.TryParse(await args.DataView.GetTextAsync(), out var index)) PlaceNote(index, at);
        };

        AutomationProperties.SetName(page, "Sheet");
        table.Children.Add(page);
        table.SizeChanged += (_, _) => Redraw();
        page.PointerPressed += Press;
        page.PointerMoved += Move;
        page.PointerReleased += Release;
        Grid.SetRow(table, 1);
        Grid.SetColumn(table, 1);
        root.Children.Add(table);

        var scroll = new ScrollViewer { Content = properties };
        Grid.SetRow(scroll, 1);
        Grid.SetColumn(scroll, 2);
        root.Children.Add(scroll);

        AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        Grid.SetRow(status, 2);
        Grid.SetColumnSpan(status, 3);
        root.Children.Add(status);
    }

    private void Say(string text) => status.Text = text;

    /// <summary>Runs something that may be refused, and says why.</summary>
    private void Try(Action work)
    {
        try { work(); }
        catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or IOException
            or UnauthorizedAccessException or ArgumentException or Microsoft.Data.Sqlite.SqliteException
            or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            Say(exception.Message);
        }
    }

    private T Owned<T>(T picker)
    {
        WinRT.Interop.InitializeWithWindow.Initialize(picker!, WinRT.Interop.WindowNative.GetWindowHandle(this));
        return picker;
    }

    private async void Choose()
    {
        var picker = Owned(new FolderPicker());
        picker.FileTypeFilter.Add("*");
        if (await picker.PickSingleFolderAsync() is { } folder) Open(folder.Path);
    }

    private void Open(string folder) => Try(() =>
    {
        var opened = ProjectFolder.Open(folder);
        // The firm's logo is the one chosen in ARTO Draft.
        var logo = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Arto Draft", "logo.png");
        (project, composer) = (opened, new(opened, font, File.Exists(logo) ? File.ReadAllBytes(logo) : null));
        (sheet, chosen) = (opened.Sheets().FirstOrDefault(), -1);
        version = opened.Version;
        Title = $"{new DirectoryInfo(opened.Folder).Name} - ARTO Sheets";
        Say(sheet is null ? "No sheets yet: New sheet starts the drawing tree." : "");
        Refresh();
    });

    /// <summary>Another ARTO app, or a saved drawing, may have changed what is shown.</summary>
    private void Watch()
    {
        if (project is null || dialog || drag is not null || root.XamlRoot is null) return;
        // Not while something is being typed, which would be lost.
        if (Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root.XamlRoot) is TextBox) return;
        Try(() =>
        {
            var now = project.Version;
            var saved = project.Drawings().Select(d => File.GetLastWriteTimeUtc(Path.Combine(project.Folder, d))).DefaultIfEmpty().Max();
            if (now == version && saved == written) return;
            (version, written) = (now, saved);
            sheet = project.Sheets().FirstOrDefault(s => s.Number == sheet?.Number);
            Refresh();
        });
    }

    private void Refresh()
    {
        if (sheet is null || chosen >= sheet.Items.Count) chosen = -1;
        foreach (var button in needsProject) button.IsEnabled = project is not null;
        foreach (var button in needsSheet) button.IsEnabled = sheet is not null;
        Try(Tree);
        Try(NotesList);
        Try(Properties);
        Redraw();
    }

    /// <summary>Group, sheet, revision; a revision opens its PDF.</summary>
    private void Tree()
    {
        tree.RootNodes.Clear();
        nodes.Clear();
        if (project is null) return;
        var issues = project.Issues();
        foreach (var group in project.Sheets().GroupBy(s => s.Group).OrderBy(g => Array.IndexOf(Groups, g.Key)))
        {
            var branch = new TreeViewNode { Content = group.Key, IsExpanded = true };
            foreach (var one in group)
            {
                var node = new TreeViewNode { Content = $"{one.Number}  {one.Title}  {one.Current}".TrimEnd(), IsExpanded = one.Number == sheet?.Number };
                nodes[node] = () =>
                {
                    (sheet, chosen) = (one, -1);
                    // After the tree has finished with the click.
                    DispatcherQueue.TryEnqueue(Refresh);
                };
                foreach (var issue in issues.Reverse())
                {
                    var index = issue.Sheets.ToList().IndexOf(one.Number);
                    if (index < 0) continue;
                    var leaf = new TreeViewNode { Content = $"{issue.Revision}  {issue.Date}  {issue.Note}".TrimEnd() };
                    nodes[leaf] = () => Start(project.IssuedFile(issue, index), "That PDF is no longer in the project folder.");
                    node.Children.Add(leaf);
                }
                branch.Children.Add(node);
            }
            tree.RootNodes.Add(branch);
        }
    }

    /// <summary>The notes and legends of every drawing in the folder.</summary>
    private void NotesList()
    {
        var found = new List<(string Drawing, string Title)>();
        if (project is not null)
            foreach (var drawing in project.Drawings())
                Try(() => found.AddRange(Arto.Cad.Notes.All(project.Drawing(drawing)).Select(n => (drawing, n.Title))));
        if (found.SequenceEqual(offered) && notes.Items.Count == found.Count) return;
        offered = found;
        notes.Items.Clear();
        foreach (var (drawing, title) in found)
            notes.Items.Add(found.Select(f => f.Drawing).Distinct().Count() > 1 ? $"{title}  ({Path.GetFileNameWithoutExtension(drawing)})" : title);
    }

    /// <summary>Puts a note on the sheet, where it was dropped or left of the name plate.</summary>
    private void PlaceNote(int index, Windows.Foundation.Point? at) => Try(() =>
    {
        if (sheet is null) { Say("Make or choose a sheet first."); return; }
        if (index < 0 || index >= offered.Count) { Say("Write a note in ARTO Draft first, with NOTES."); return; }
        var (drawing, title) = offered[index];
        var rows = Arto.Cad.Notes.Find(project!.Drawing(drawing), title)?.Body.Split('\n') ?? [];
        double width = 90, tall = Math.Clamp(12 + rows.Sum(r => Arto.Cad.Notes.Row(r).Block.Length > 0 ? 6.5 : 4 * (1 + r.Length / 60)), 20, 200);
        var (paperWidth, paperHeight) = Composer.Page(sheet.Paper);
        var (x, y) = at is { } point ? Paper(point) : (15, 15);
        (x, y) = (Math.Clamp(Math.Round(x), 0, Math.Max(0, paperWidth / Composer.Mm - width)), Math.Clamp(Math.Round(y), 0, Math.Max(0, paperHeight / Composer.Mm - tall)));
        chosen = sheet.Items.Count;
        Change(sheet with { Items = [.. sheet.Items, new SheetItem(SheetItem.Note, drawing, x, y, width, Math.Round(tall)) { Table = title }] });
    });

    private void Start(string? path, string missing) => Try(() =>
    {
        if (path is null) { Say(missing); return; }
        using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })) { }
    });

    /// <summary>Shows the latest issue's set in its folder. A logged transmittal is made in ARTO.</summary>
    private void Share() => Try(() =>
    {
        var latest = project!.Issues().LastOrDefault() ?? throw new InvalidOperationException("Issue a PDF set first.");
        var set = project.IssuedFile(latest, latest.Files.Count - 1) ?? throw new InvalidOperationException("The issued PDFs are no longer in the folder.");
        using (Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{set}\""))) { }
        Say($"Revision {latest.Revision} is in {latest.Folder}. To send it with a logged transmittal, use Transmittals in ARTO.");
    });

    private void NewSheet() => Try(() =>
    {
        var numbers = project!.Sheets().Select(s => s.Number).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var next = Enumerable.Range(101, 899).Select(n => $"A-{n}").First(n => !numbers.Contains(n));
        var made = new Sheet(next, "Sheet " + next, sheet?.Paper ?? "A3") { Group = sheet?.Group ?? Groups[0] };
        project.Save(made);
        (sheet, chosen, version) = (made, -1, project.Version);
        Refresh();
    });

    private void MakeSet() => Try(() =>
    {
        var drawings = project!.Drawings();
        if (drawings.Count == 0) throw new InvalidOperationException("The folder has no drawing yet. Save one from ARTO Draft into it.");
        var made = drawings.SelectMany(d => SheetSet.Make(project, d)).ToList();
        (sheet, chosen, version) = (made.FirstOrDefault() ?? sheet, -1, project.Version);
        Refresh();
        Say(made.Count == 0 ? "Every floor, layout and schedule has its sheet already." : $"{made.Count} sheets made.");
    });

    private void Change(Sheet to) => Try(() =>
    {
        if (project is null || sheet is null) return;
        project.Save(to, sheet.Number);
        (sheet, version) = (to, project.Version);
        Refresh();
    });

    private void ChangeItem(SheetItem to) => Change(sheet! with { Items = sheet.Items.Select((i, n) => n == chosen ? to : i).ToList() });

    private void Add(string kind) => Try(() =>
    {
        var drawing = project!.Drawings().FirstOrDefault() ?? "";
        if (drawing.Length == 0 && kind != SheetItem.Specifications)
            throw new InvalidOperationException("The folder has no drawing yet. Save one from ARTO Draft into it.");
        var (width, height) = Composer.Page(sheet!.Paper);
        // The room left of the name plate.
        var room = Math.Round((width - TitleBlock.Width(Plot.Papers[sheet.Paper].Short)) / Composer.Mm - 30);
        var tall = Math.Round(height / Composer.Mm - 30);
        var item = kind == SheetItem.Plan
            ? new SheetItem(kind, drawing, 15, 15, room, tall) { Scale = 100 }
            : new SheetItem(kind, kind == SheetItem.Specifications ? "" : drawing, 15, 15, room, Math.Round(tall / 3))
            { Table = kind == SheetItem.Schedule ? "Openings" : "" };
        chosen = sheet.Items.Count;
        Change(sheet with { Items = [.. sheet.Items, item] });
    });

    private void Properties()
    {
        properties.Children.Clear();
        if (sheet is null) return;
        properties.Children.Add(TextSizes.SectionText("Sheet"));
        Box("Number", sheet.Number, v => Change(sheet! with { Number = v }));
        Box("Title", sheet.Title, v => Change(sheet! with { Title = v }));
        Pick("Group", Groups, sheet.Group, v => Change(sheet! with { Group = v }));
        Pick("Paper", [.. Plot.Papers.Keys], sheet.Paper, v => Change(sheet! with { Paper = v }));
        Box("Stage", sheet.Stage, v => Change(sheet! with { Stage = v }));
        Box("Drawn by", sheet.Drawn, v => Change(sheet! with { Drawn = v }));
        Box("Checked by", sheet.Checked, v => Change(sheet! with { Checked = v }));
        Box("Approved by", sheet.Approved, v => Change(sheet! with { Approved = v }));
        Press("close", "Delete sheet", Delete);
        if (chosen < 0) return;

        var item = sheet.Items[chosen];
        properties.Children.Add(TextSizes.SectionText(item.Kind == SheetItem.Plan ? "Drawing on the sheet" : item.Kind));
        if (item.Kind is not (SheetItem.Specifications or SheetItem.Note))
            Pick("Drawing", [.. project!.Drawings()], item.Drawing, v => ChangeItem(item with { Drawing = v, Level = "" }));
        if (item.Kind == SheetItem.Note)
            properties.Children.Add(new TextBlock { Text = $"{item.Table}, from {item.Drawing}", TextWrapping = TextWrapping.Wrap });
        if (item.Kind == SheetItem.Schedule)
            Pick("Schedule", [.. Schedules.Names.Where(n => n != "Specifications")], item.Table, v => ChangeItem(item with { Table = v }));
        if (item.Kind == SheetItem.Plan)
        {
            Pick("Scale", ["Fit", "1:20", "1:25", "1:50", "1:75", "1:100", "1:150", "1:200", "1:500"],
                item.Scale > 0 ? $"1:{item.Scale:0.##}" : "Fit",
                v => ChangeItem(item with { Scale = v == "Fit" ? 0 : double.Parse(v[2..], CultureInfo.InvariantCulture) }));
            Try(() =>
            {
                var levels = project!.Drawing(item.Drawing).Levels.Select(l => l.Name).ToList();
                if (levels.Count > 0) Pick("Level", levels, item.Level, v => ChangeItem(item with { Level = v }));
            });
            Pick("Discipline", [.. Disciplines.Tabs.Select(t => t.Name)], item.Tab, v => ChangeItem(item with { Tab = v }));
            Box("Caption", item.Caption, v => ChangeItem(item with { Caption = v }));
            var tints = new CheckBox { Content = "Room colours", IsChecked = item.RoomColours };
            tints.Click += (_, _) => DispatcherQueue.TryEnqueue(() => ChangeItem(item with { RoomColours = tints.IsChecked == true }));
            properties.Children.Add(tints);
            Press("edit", "Open in ARTO Draft", () => Try(() =>
            {
                var draft = Sibling.Find(AppContext.BaseDirectory, "ArtoDraft.exe", "Arto.Cad")
                    ?? throw new InvalidOperationException("ARTO Draft was not found beside ARTO Sheets.");
                using (Process.Start(new ProcessStartInfo(draft, $"\"{Path.Combine(project!.Folder, item.Drawing)}\""))) { }
            }));
        }
        Number("From left (mm)", item.X, v => ChangeItem(item with { X = v }));
        Number("From top (mm)", item.Y, v => ChangeItem(item with { Y = v }));
        Number("Width (mm)", item.Width, v => ChangeItem(item with { Width = Math.Max(20, v) }));
        Number("Height (mm)", item.Height, v => ChangeItem(item with { Height = Math.Max(20, v) }));
        Press("close", "Remove from sheet", () =>
        {
            var at = chosen;
            chosen = -1;
            Change(sheet! with { Items = sheet.Items.Where((_, n) => n != at).ToList() });
        });

        void Number(string label, double value, Action<double> set) => Box(label, value.ToString("0.#", CultureInfo.InvariantCulture), text =>
        {
            if (double.TryParse(text, CultureInfo.InvariantCulture, out var number) && number is >= 0 and <= 2000) set(number);
            else Say($"{label} is a number of millimetres.");
        });
    }

    private void Row(string label, FrameworkElement value)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new() { Width = new(96) });
        row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(value, 1);
        AutomationProperties.SetName(value, label);
        row.Children.Add(value);
        properties.Children.Add(row);
    }

    private void Box(string label, string value, Action<string> set)
    {
        var box = new TextBox { Text = value, IsSpellCheckEnabled = false, MaxLength = 100, MinWidth = 0 };
        // Kept when Enter is pressed or the box is left; the panel may be rebuilt by it, so after the event.
        void Keep()
        {
            var text = box.Text.Trim();
            if (text == value || box.XamlRoot is null) return;
            value = text;
            DispatcherQueue.TryEnqueue(() => set(text));
        }
        box.LostFocus += (_, _) => Keep();
        box.KeyDown += (_, args) => { if (args.Key == Windows.System.VirtualKey.Enter) Keep(); };
        Row(label, box);
    }

    private void Pick(string label, IReadOnlyList<string> options, string value, Action<string> set)
    {
        var pick = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var option in options) pick.Items.Add(option);
        if (!options.Contains(value) && value.Length > 0) pick.Items.Add(value);
        pick.SelectedItem = value;
        pick.SelectionChanged += (_, _) =>
        {
            if (pick.SelectedItem is string now && now != value) DispatcherQueue.TryEnqueue(() => set(now));
        };
        Row(label, pick);
    }

    private void Press(string icon, string text, Action run)
    {
        var button = new Button { Content = Icons.Label(icon, text), HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => run();
        properties.Children.Add(button);
    }

    private async Task<bool> Ask(string title, UIElement content, string yes)
    {
        if (dialog) return false;
        dialog = true;
        try
        {
            var window = new ContentDialog
            {
                Title = TextSizes.TitleText(title), Content = content, PrimaryButtonText = yes, CloseButtonText = "Cancel",
                XamlRoot = root.XamlRoot, RequestedTheme = ElementTheme.Light
            };
            return await window.ShowAsync() == ContentDialogResult.Primary;
        }
        finally { dialog = false; }
    }

    private async void Delete()
    {
        if (sheet is not { } gone) return;
        var words = new TextBlock { Text = $"Delete sheet {gone.Number} {gone.Title}? PDFs already issued stay in the folder.", TextWrapping = TextWrapping.Wrap };
        if (!await Ask("Delete sheet", words, "Delete")) return;
        Try(() =>
        {
            project!.Delete(gone.Number);
            (sheet, chosen, version) = (project.Sheets().FirstOrDefault(), -1, project.Version);
            Refresh();
        });
    }

    private async void Issue()
    {
        if (project is null) return;
        IReadOnlyList<Sheet> all = [];
        Try(() => all = project.Sheets());
        if (all.Count == 0) { Say("Make a sheet first."); return; }
        var revision = new TextBox { Header = "Revision", Text = Publisher.Next(all), MaxLength = 10 };
        var note = new TextBox { Header = "What changed", PlaceholderText = "For approval", MaxLength = 100 };
        var panel = new StackPanel { Spacing = 8, Width = 360 };
        panel.Children.Add(revision);
        panel.Children.Add(note);
        var boxes = all.Select(s => (Sheet: s, Box: new CheckBox { Content = $"{s.Number}  {s.Title}", IsChecked = true })).ToList();
        foreach (var (_, box) in boxes) panel.Children.Add(box);
        if (!await Ask("Issue PDF set", new ScrollViewer { Content = panel, MaxHeight = 440 }, "Issue")) return;
        Try(() =>
        {
            var (issue, warnings) = Publisher.Issue(project, composer!, boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Sheet).ToList(),
                revision.Text, note.Text, DateTime.Now);
            sheet = project.Sheets().FirstOrDefault(s => s.Number == sheet?.Number);
            version = project.Version;
            Refresh();
            Say(warnings.Count == 0 ? $"{issue.Files.Count} PDFs written to {issue.Folder}."
                : $"Written to {issue.Folder}. {string.Join(" ", warnings)}");
        });
    }

    private void Redraw()
    {
        page.Source = null;
        if (sheet is null || composer is null || table.ActualWidth < 80 || table.ActualHeight < 80) return;
        var (width, height) = Composer.Page(sheet.Paper);
        zoom = Math.Min((table.ActualWidth - 24) / width, (table.ActualHeight - 24) / height);
        var scale = zoom * (root.XamlRoot?.RasterizationScale ?? 1);
        var (w, h) = (Math.Max(1, (int)(width * scale)), Math.Max(1, (int)(height * scale)));
        using var surface = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(surface))
        {
            canvas.Scale((float)scale);
            Try(() =>
            {
                var warnings = composer.Draw(canvas, sheet);
                if (warnings.Count > 0) Say(string.Join(" ", warnings));
            });
            if (chosen >= 0)
            {
                var item = sheet.Items[chosen];
                using var edge = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = (float)(1 / zoom), Color = new SKColor(0x0F, 0x62, 0xFE) };
                var box = SKRect.Create((float)item.X * Composer.Mm, (float)item.Y * Composer.Mm, (float)item.Width * Composer.Mm, (float)item.Height * Composer.Mm);
                canvas.DrawRect(box, edge);
                edge.Style = SKPaintStyle.Fill;
                var corner = (float)(Handle / zoom);
                canvas.DrawRect(new SKRect(box.Right - corner, box.Bottom - corner, box.Right, box.Bottom), edge);
            }
        }
        var bitmap = new WriteableBitmap(w, h);
        using (var pixels = bitmap.PixelBuffer.AsStream()) pixels.Write(surface.GetPixelSpan());
        bitmap.Invalidate();
        (page.Source, page.Width, page.Height) = (bitmap, width * zoom, height * zoom);
    }

    private (double X, double Y) Paper(Windows.Foundation.Point at) => (at.X / zoom / Composer.Mm, at.Y / zoom / Composer.Mm);

    private void Press(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args)
    {
        if (sheet is null) return;
        var at = args.GetCurrentPoint(page).Position;
        var (x, y) = Paper(at);
        // The one on top is the one added last.
        var hit = sheet.Items.Select((item, n) => (item, n)).LastOrDefault(p =>
            x >= p.item.X && x <= p.item.X + p.item.Width && y >= p.item.Y && y <= p.item.Y + p.item.Height);
        chosen = hit.item is null ? -1 : hit.n;
        if (hit.item is { } found)
        {
            var near = Handle * 1.5 / zoom / Composer.Mm;
            drag = (at, found, x >= found.X + found.Width - near && y >= found.Y + found.Height - near);
            page.CapturePointer(args.Pointer);
        }
        Try(Properties);
        Redraw();
    }

    private SheetItem Dragged(Windows.Foundation.Point at)
    {
        var (from, item, resize) = drag!.Value;
        var (dx, dy) = ((at.X - from.X) / zoom / Composer.Mm, (at.Y - from.Y) / zoom / Composer.Mm);
        // Whole millimetres.
        return resize
            ? item with { Width = Math.Max(20, Math.Round(item.Width + dx)), Height = Math.Max(20, Math.Round(item.Height + dy)) }
            : item with { X = Math.Max(0, Math.Round(item.X + dx)), Y = Math.Max(0, Math.Round(item.Y + dy)) };
    }

    private void Move(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args)
    {
        if (drag is null || sheet is null || chosen < 0) return;
        var moved = Dragged(args.GetCurrentPoint(page).Position);
        if (moved == sheet.Items[chosen]) return;
        // Shown as it goes; kept when the button comes up.
        var held = sheet;
        sheet = sheet with { Items = sheet.Items.Select((i, n) => n == chosen ? moved : i).ToList() };
        Redraw();
        sheet = held;
    }

    private void Release(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args)
    {
        if (drag is null) return;
        var moved = Dragged(args.GetCurrentPoint(page).Position);
        drag = null;
        page.ReleasePointerCaptures();
        if (sheet is not null && chosen >= 0 && moved != sheet.Items[chosen]) ChangeItem(moved);
    }
}
