using System.Globalization;
using Arto.Cad;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace Arto.Sheets;

/// <summary>What can be done to a sheet by hand: looking closer, placing, copying, deleting and taking back.</summary>
internal sealed partial class MainWindow
{
    private const double Closest = 8, Farthest = 0.5;

    private readonly ScrollViewer view = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        ZoomMode = ZoomMode.Disabled, IsTabStop = true
    };
    private readonly Grid desk = new() { Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Gainsboro), Padding = new(12) };
    private readonly ListView offers = new() { SelectionMode = ListViewSelectionMode.Single, CanDragItems = true };
    private readonly TextBlock zoomed = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 40 };
    private IReadOnlyList<(string Label, SheetItem Item)> offered = [];
    private double magnify = 1;
    private (Point From, double X, double Y)? pan;
    private SheetItem? copied;

    // Each step: the sheets it changed, as they were and as they became. Null for one that was not there.
    private readonly List<IReadOnlyList<(Sheet? Before, Sheet? After)>> done = [], undone = [];

    private void BuildSheetView()
    {
        AutomationProperties.SetName(page, "Sheet");
        page.HorizontalAlignment = HorizontalAlignment.Center;
        page.VerticalAlignment = VerticalAlignment.Center;
        desk.Children.Add(page);
        view.Content = desk;
        AutomationProperties.SetName(view, "Sheet view");
        view.SizeChanged += (_, _) => Redraw();
        desk.PointerPressed += Press;
        desk.PointerMoved += Move;
        desk.PointerReleased += Release;
        desk.PointerWheelChanged += (_, args) =>
        {
            var turn = args.GetCurrentPoint(view).Properties.MouseWheelDelta;
            Magnify(turn > 0 ? 1.2 : 1 / 1.2, args.GetCurrentPoint(view).Position);
            args.Handled = true;
        };
        desk.RightTapped += (_, args) => Menu(args.GetPosition(page), args.GetPosition(desk));
        desk.AllowDrop = true;
        desk.DragOver += (_, args) =>
        {
            if (sheet is not null) args.AcceptedOperation = DataPackageOperation.Copy;
        };
        desk.Drop += async (_, args) =>
        {
            var at = args.GetPosition(page);
            if (args.DataView.Contains(StandardDataFormats.Text) && int.TryParse(await args.DataView.GetTextAsync(), out var index)) Place(index, at);
        };
        root.PreviewKeyDown += Keys;
    }

    private Grid BuildLeft()
    {
        var left = new Grid();
        left.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        left.RowDefinitions.Add(new() { Height = GridLength.Auto });
        left.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        var heading = TextSizes.SectionText("Drag onto the sheet");
        heading.Margin = new(12, 4, 12, 4);
        AutomationProperties.SetName(offers, "Views and notes");
        // Dragged onto the sheet, or added by a double click, Enter or Add drawing.
        offers.DragItemsStarting += (_, args) =>
        {
            args.Data.SetText(offers.Items.IndexOf(args.Items[0]).ToString(CultureInfo.InvariantCulture));
            args.Data.RequestedOperation = DataPackageOperation.Copy;
        };
        offers.DoubleTapped += (_, _) => Place(offers.SelectedIndex, null);
        offers.KeyDown += (_, args) => { if (args.Key == VirtualKey.Enter) Place(offers.SelectedIndex, null); };
        Grid.SetRow(heading, 1);
        Grid.SetRow(offers, 2);
        left.Children.Add(tree);
        left.Children.Add(heading);
        left.Children.Add(offers);
        return left;
    }

    private StackPanel BuildZoom()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Padding = new(8, 2, 8, 2) };
        void Step(string text, string name, Action run)
        {
            var button = new Button { Content = text };
            AutomationProperties.SetName(button, name);
            ToolTipService.SetToolTip(button, name);
            button.Click += (_, _) => run();
            bar.Children.Add(button);
        }
        Step("−", "Zoom out", () => Magnify(1 / 1.25, null));
        bar.Children.Add(zoomed);
        Step("+", "Zoom in", () => Magnify(1.25, null));
        Step("Fit", "Fit the sheet", Fit);
        return bar;
    }

    private void Fit()
    {
        magnify = 1;
        Redraw();
        view.ChangeView(0, 0, null, true);
    }

    /// <summary>Looks closer or farther, keeping what is under <paramref name="about"/> (or the middle) where it is.</summary>
    private void Magnify(double by, Point? about)
    {
        var next = Math.Clamp(magnify * by, Farthest, Closest);
        if (next == magnify) return;
        var at = about ?? new Point(view.ActualWidth / 2, view.ActualHeight / 2);
        var ratio = next / magnify;
        var (x, y) = ((view.HorizontalOffset + at.X) * ratio - at.X, (view.VerticalOffset + at.Y) * ratio - at.Y);
        magnify = next;
        Redraw();
        view.UpdateLayout();
        view.ChangeView(Math.Max(0, x), Math.Max(0, y), null, true);
    }

    /// <summary>The views and notes of every drawing in the folder.</summary>
    private void Offers()
    {
        var found = new List<(string Label, SheetItem Item)>();
        if (project is not null)
        {
            var drawings = project.Drawings();
            var notes = new List<(string Label, SheetItem Item)>();
            foreach (var name in drawings)
                Try(() =>
                {
                    var drawing = project.Drawing(name);
                    var from = drawings.Count > 1 ? $"  ({Path.GetFileNameWithoutExtension(name)})" : "";
                    found.AddRange(SheetViews.Of(name, drawing).Select(v => (v.Label + from, v.Item)));
                    notes.AddRange(Notes.All(drawing).Select(n =>
                        ($"Note: {n.Title}{from}", new SheetItem(SheetItem.Note, name, 0, 0, 0, 0) { Table = n.Title })));
                });
            found.AddRange(notes);
        }
        var same = found.SequenceEqual(offered) && offers.Items.Count == found.Count;
        offered = found;
        if (same) return;
        var chosenBefore = offers.SelectedIndex;
        offers.Items.Clear();
        foreach (var (label, _) in found) offers.Items.Add(label);
        offers.SelectedIndex = chosenBefore < found.Count ? chosenBefore : -1;
    }

    /// <summary>The button's way to place: what is chosen in the list, or else the first of its kind.</summary>
    private void PlaceKind(string kind)
    {
        var at = offers.SelectedIndex;
        if (at < 0 || at >= offered.Count || offered[at].Item.Kind != kind)
            at = offered.ToList().FindIndex(o => o.Item.Kind == kind);
        if (at < 0) Say(kind == SheetItem.Note ? "Write a note in ARTO Draft first, with NOTES." : "The folder has no drawing yet. Save one from ARTO Draft into it.");
        else Place(at, null);
    }

    /// <summary>Puts a view or a note on the sheet, where it was dropped or at the top left.</summary>
    private void Place(int index, Point? at) => Try(() =>
    {
        if (sheet is null) { Say("Make or choose a sheet first."); return; }
        if (index < 0 || index >= offered.Count) return;
        var item = offered[index].Item;
        var drawing = project!.Drawing(item.Drawing);
        if (item.Kind == SheetItem.Note)
        {
            var rows = Notes.Find(drawing, item.Table)?.Body.Split('\n') ?? [];
            item = item with { Width = 90, Height = Math.Round(Math.Clamp(12 + rows.Sum(r => Notes.Row(r).Block.Length > 0 ? 6.5 : 4 * (1 + r.Length / 60)), 20, 200)) };
        }
        else item = SheetViews.Sized(drawing, item, sheet.Paper, sheet.Portrait, composer!.PlateRoom(sheet));
        var (x, y) = at is { } point ? Paper(point) : (15, 15);
        Put(item with { X = x, Y = y });
    });

    // Adds an item, kept within the paper and chosen.
    private void Put(SheetItem item)
    {
        item = Within(item);
        chosen = sheet!.Items.Count;
        Change(sheet with { Items = [.. sheet.Items, item] });
    }

    // Another paper or way up: what no longer fits left of the name plate is brought in, and made smaller if it must be.
    private void Turn(Sheet to)
    {
        var (width, height) = Composer.Page(to.Paper, to.Portrait);
        var (right, foot) = composer!.PlateRoom(to);
        var room = Math.Floor(width / Composer.Mm - right - 12);
        var tall = Math.Floor(height / Composer.Mm - foot - 12);
        Change(to with
        {
            Items = [.. to.Items.Select(i =>
            {
                var (w, h) = (Math.Min(i.Width, room - 12), Math.Min(i.Height, tall - 12));
                return i with { Width = w, Height = h, X = Math.Clamp(i.X, 0, room - w), Y = Math.Clamp(i.Y, 0, tall - h) };
            })]
        });
    }

    private SheetItem Within(SheetItem item)
    {
        var (width, height) = Composer.Page(sheet!.Paper, sheet.Portrait);
        return item with
        {
            X = Math.Clamp(Math.Round(item.X), 0, Math.Max(0, Math.Floor(width / Composer.Mm - item.Width))),
            Y = Math.Clamp(Math.Round(item.Y), 0, Math.Max(0, Math.Floor(height / Composer.Mm - item.Height)))
        };
    }

    private SheetItem? Chosen => sheet is not null && chosen >= 0 && chosen < sheet.Items.Count ? sheet.Items[chosen] : null;

    private void Copy()
    {
        if (Chosen is not { } item) { Say("Choose something on the sheet first."); return; }
        copied = item;
        Say("Copied. Ctrl+V pastes it, on this sheet or another.");
    }

    private void Cut()
    {
        if (Chosen is null) { Say("Choose something on the sheet first."); return; }
        Copy();
        Remove();
    }

    private void Paste(Point? at) => Try(() =>
    {
        if (sheet is null) return;
        if (copied is not { } item) { Say("Nothing has been copied."); return; }
        if (at is { } point) item = item with { X = Paper(point).X, Y = Paper(point).Y };
        // Beside the one it was copied from, so that it is seen.
        else while (sheet.Items.Any(i => i.X == item.X && i.Y == item.Y) && Within(item with { X = item.X + 5, Y = item.Y + 5 }) is var next && next != item)
                item = next;
        Put(item);
    });

    private void Duplicate()
    {
        if (Chosen is not { } item) return;
        var held = copied;
        copied = item;
        Paste(null);
        copied = held;
    }

    private void Remove()
    {
        if (Chosen is null) return;
        var at = chosen;
        chosen = -1;
        Change(sheet! with { Items = sheet.Items.Where((_, n) => n != at).ToList() });
    }

    /// <summary>Items are drawn in their order, so the last is on top.</summary>
    private void Reorder(bool front)
    {
        if (Chosen is not { } item) return;
        var rest = sheet!.Items.Where((_, n) => n != chosen).ToList();
        rest.Insert(front ? rest.Count : 0, item);
        chosen = front ? rest.Count - 1 : 0;
        Change(sheet with { Items = rest });
    }

    private void DuplicateSheet() => Try(() =>
    {
        if (project is null || sheet is null) return;
        var numbers = project.Sheets().Select(s => s.Number).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var series = sheet.Number.Split('-')[0];
        var next = Enumerable.Range(101, 899).Select(n => $"{series}-{n}").First(n => !numbers.Contains(n));
        // A copy has not been issued, so it carries no revisions.
        var made = sheet with { Number = next, Revisions = [] };
        project.Save(made);
        Remember((null, made));
        (sheet, chosen, version) = (made, -1, project.Version);
        Refresh();
    });

    private void Remember(params (Sheet? Before, Sheet? After)[] step)
    {
        done.Add(step);
        if (done.Count > 100) done.RemoveAt(0);
        undone.Clear();
    }

    // After an issue, or a change made elsewhere, earlier steps would put old sheets over new ones.
    private void Forget()
    {
        done.Clear();
        undone.Clear();
    }

    private void TakeBack(bool again) => Try(() =>
    {
        var (from, to) = again ? (undone, done) : (done, undone);
        if (project is null || from.Count == 0) { Say(again ? "Nothing to redo." : "Nothing to undo."); return; }
        var step = from[^1];
        Sheet? show = null;
        foreach (var (before, after) in again ? step : step.Reverse())
        {
            var (now, then) = again ? (before, after) : (after, before);
            if (then is null) project.Delete(now!.Number);
            else
            {
                project.Save(then, now?.Number);
                show = then;
            }
        }
        from.RemoveAt(from.Count - 1);
        to.Add(step);
        version = project.Version;
        sheet = project.Sheets().FirstOrDefault(s => s.Number == (show?.Number ?? sheet?.Number)) ?? project.Sheets().FirstOrDefault();
        chosen = -1;
        Refresh();
        Say(again ? "Redone." : "Undone.");
    });

    private static bool Held(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private void Keys(object sender, KeyRoutedEventArgs args)
    {
        if (dialog || root.XamlRoot is null) return;
        // The panels, the project and the tabs answer from anywhere.
        Action? whole = (Held(VirtualKey.Control), args.Key) switch
        {
            (true, VirtualKey.B) when !Held(VirtualKey.Menu) => () => Flip(leftShown!),
            (true, VirtualKey.B) => () => Flip(rightShown!),
            (true, VirtualKey.K) => () => command.Focus(FocusState.Keyboard),
            (true, VirtualKey.O) => Choose,
            (true, VirtualKey.N) when project is not null => NewSheet,
            (true, VirtualKey.W) when opened.Count > 0 => () => CloseTab(CurrentTab),
            _ => null
        };
        if (whole is not null) { args.Handled = true; whole(); return; }
        if (designing) return;
        // Typing keeps its own keys.
        var focused = FocusManager.GetFocusedElement(root.XamlRoot);
        if (focused is TextBox or ComboBox or ComboBoxItem) return;
        var control = Held(VirtualKey.Control);
        var step = Held(VirtualKey.Shift) ? 10 : 1;
        var onSheet = ReferenceEquals(focused, view) && Chosen is not null;
        Action? run = (control, args.Key) switch
        {
            (true, VirtualKey.Z) => () => TakeBack(false),
            (true, VirtualKey.Y) => () => TakeBack(true),
            (true, VirtualKey.C) => Copy,
            (true, VirtualKey.X) => Cut,
            (true, VirtualKey.V) => () => Paste(null),
            (true, VirtualKey.D) => Duplicate,
            (true, VirtualKey.Add or (VirtualKey)187) => () => Magnify(1.25, null),
            (true, VirtualKey.Subtract or (VirtualKey)189) => () => Magnify(1 / 1.25, null),
            (true, VirtualKey.Number0 or VirtualKey.NumberPad0) => Fit,
            (false, VirtualKey.Delete or VirtualKey.Back) when Chosen is not null => Remove,
            (false, VirtualKey.Escape) when Chosen is not null => () => { chosen = -1; Try(Properties); Redraw(); },
            (false, VirtualKey.Left) when onSheet => () => Nudge(-step, 0),
            (false, VirtualKey.Right) when onSheet => () => Nudge(step, 0),
            (false, VirtualKey.Up) when onSheet => () => Nudge(0, -step),
            (false, VirtualKey.Down) when onSheet => () => Nudge(0, step),
            _ => null
        };
        if (run is null) return;
        args.Handled = true;
        run();
    }

    private void Nudge(double x, double y)
    {
        if (Chosen is not { } item) return;
        var moved = Within(item with { X = item.X + x, Y = item.Y + y });
        if (moved != item) ChangeItem(moved);
    }

    private void Menu(Point onPage, Point onDesk)
    {
        if (sheet is null) return;
        var hit = Hit(onPage);
        if (hit != chosen)
        {
            chosen = hit;
            Try(Properties);
            Redraw();
        }
        var menu = new MenuFlyout();
        void Item(string text, string keys, bool enabled, Action run)
        {
            var entry = new MenuFlyoutItem { Text = text, KeyboardAcceleratorTextOverride = keys, IsEnabled = enabled, MinHeight = 24 };
            entry.Click += (_, _) => run();
            menu.Items.Add(entry);
        }
        var some = Chosen is not null;
        Item("Cut", "Ctrl+X", some, Cut);
        Item("Copy", "Ctrl+C", some, Copy);
        Item("Paste", "Ctrl+V", copied is not null, () => Paste(onPage));
        Item("Duplicate", "Ctrl+D", some, Duplicate);
        Item("Delete", "Del", some, Remove);
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Bring to front", "", some, () => Reorder(true));
        Item("Send to back", "", some, () => Reorder(false));
        menu.ShowAt(desk, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = onDesk });
    }
}
