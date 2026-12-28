using Arto.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Arto.Sheets;

/// <summary>The menu bar, the tabs of open sheets and the panels at either side.</summary>
internal sealed partial class MainWindow
{
    // The tab of the title block designer; sheets are tabbed by their number.
    private const string DesignerTab = "";

    private readonly TabView tabs = new()
    {
        IsAddTabButtonVisible = false, TabWidthMode = TabViewWidthMode.SizeToContent, CanReorderTabs = false, CanDragTabs = false,
        CloseButtonOverlayMode = TabViewCloseButtonOverlayMode.Always, VerticalAlignment = VerticalAlignment.Bottom
    };
    private readonly List<string> opened = [];
    private readonly List<(MenuFlyoutItem Item, Func<bool> When)> menus = [];
    private readonly Grid drawing = new();
    private AutoPane? leftHost, rightHost;
    private PaneSection? treeSection, offerSection, sheetSection;
    private FrameworkElement? designer;
    private bool designing, tabbing;

    private MenuBar BuildMenu()
    {
        var bar = new MenuBar();
        MenuBarItem Add(string title)
        {
            var item = new MenuBarItem { Title = title };
            bar.Items.Add(item);
            return item;
        }
        void Item(MenuBarItem menu, string text, Action run, Func<bool>? when = null, string keys = "", string icon = "")
        {
            var item = new MenuFlyoutItem { Text = text, KeyboardAcceleratorTextOverride = keys };
            if (icon.Length > 0) item.Icon = Icons.Get(icon);
            item.Click += (_, _) => run();
            if (when is not null) menus.Add((item, when));
            menu.Items.Add(item);
        }
        void Rule(MenuBarItem menu) => menu.Items.Add(new MenuFlyoutSeparator());
        bool Project() => project is not null;
        bool Open() => sheet is not null && !designing;
        bool Some() => Open() && Chosen is not null;

        var file = Add("File");
        Item(file, Launcher.Path is null ? "Open project…" : "Projects (ARTO Launcher)", Choose, keys: "Ctrl+O", icon: "folder--open");
        Rule(file);
        Item(file, "New sheet", NewSheet, Project, "Ctrl+N", "document--add");
        Item(file, "Make sheet set", MakeSet, Project, icon: "document--add");
        Item(file, "Duplicate sheet", DuplicateSheet, Open);
        Item(file, "Delete sheet…", Delete, Open);
        Rule(file);
        Item(file, "Issue PDF set…", Issue, Project, icon: "document--pdf");
        Item(file, "Share", Share, Project, icon: "upload");
        Rule(file);
        Item(file, "Close tab", () => CloseTab(CurrentTab), () => opened.Count > 0, "Ctrl+W", "close");
        Item(file, "Exit", Close);

        var edit = Add("Edit");
        Item(edit, "Undo", () => { if (designing) designerBack?.Invoke(false); else TakeBack(false); }, () => designing || done.Count > 0, "Ctrl+Z");
        Item(edit, "Redo", () => { if (designing) designerBack?.Invoke(true); else TakeBack(true); }, () => designing || undone.Count > 0, "Ctrl+Y");
        Rule(edit);
        Item(edit, "Cut", Cut, Some, "Ctrl+X");
        Item(edit, "Copy", Copy, Some, "Ctrl+C");
        Item(edit, "Paste", () => Paste(null), () => Open() && copied is not null, "Ctrl+V");
        Item(edit, "Duplicate", Duplicate, Some, "Ctrl+D");
        Item(edit, "Delete", Remove, Some, "Del");
        Rule(edit);
        Item(edit, "Bring to front", () => Reorder(true), Some);
        Item(edit, "Send to back", () => Reorder(false), Some);

        var show = Add("View");
        Item(show, "Zoom in", () => Magnify(1.25, null), Open, "Ctrl++");
        Item(show, "Zoom out", () => Magnify(1 / 1.25, null), Open, "Ctrl+-");
        Item(show, "Fit the sheet", Fit, Open, "Ctrl+0");

        var insert = Add("Insert");
        Item(insert, "Drawing", () => PlaceKind(SheetItem.Plan), Open, icon: "floorplan");
        Item(insert, "Schedule", () => AddTable(SheetItem.Schedule), Open, icon: "list");
        Item(insert, "Specifications", () => AddTable(SheetItem.Specifications), Open, icon: "category");
        Item(insert, "Note", () => PlaceKind(SheetItem.Note), Open, icon: "document--add");

        var layout = Add("Sheet");
        Item(layout, "Landscape", () => Turn(sheet! with { Portrait = false }), Open);
        Item(layout, "Portrait", () => Turn(sheet! with { Portrait = true }), Open);
        Rule(layout);
        Item(layout, "Title blocks…", DesignPlates, () => Project() && sheet is not null, icon: "edit");
        return bar;
    }

    private void Menus()
    {
        foreach (var (item, when) in menus) item.IsEnabled = when();
    }

    private TabView BuildTabs()
    {
        AutomationProperties.SetName(tabs, "Open sheets");
        tabs.SelectionChanged += (_, _) =>
        {
            if (tabbing || tabs.SelectedItem is not TabViewItem { Tag: string key }) return;
            // After the tabs have finished with the click.
            DispatcherQueue.TryEnqueue(() => Show(key));
        };
        tabs.TabCloseRequested += (_, args) => { if (args.Tab.Tag is string key) DispatcherQueue.TryEnqueue(() => CloseTab(key)); };
        return tabs;
    }

    private void Panels()
    {
        zoomBar.Visibility = designing ? Visibility.Collapsed : Visibility.Visible;
        // The designer takes the whole width.
        if (leftHost is not null) leftHost.Visibility = !designing ? Visibility.Visible : Visibility.Collapsed;
        if (rightHost is not null) rightHost.Visibility = !designing ? Visibility.Visible : Visibility.Collapsed;
    }

    // The same floating panes as ARTO Draft: a strip of icons at each side, which open while the pointer is on them.
    private void BuildPanes()
    {
        PaneSection Section(string icon, string title, UIElement content, bool open) => new(icon, title, Pane.Section(icon, title, content, open));
        Border Surface(params PaneSection[] sections)
        {
            var stack = new StackPanel();
            foreach (var section in sections) stack.Children.Add(section.Body);
            return Pane.Edge(new ScrollViewer { Content = stack });
        }
        Offered();
        treeSection = Section("list", "Drawing tree", tree, true);
        offerSection = Section("floorplan", "Drag onto the sheet", offers, false);
        sheetSection = Section("settings", "Sheet properties", properties, true);
        leftHost = new(Surface(treeSection, offerSection), [treeSection, offerSection], true);
        // Wider than the tree: each value stands beside its label.
        var sheetSurface = Surface(sheetSection);
        sheetSurface.Width = 288;
        rightHost = new(sheetSurface, [sheetSection], false);
    }

    private string CurrentTab => designing ? DesignerTab : sheet?.Number ?? DesignerTab;

    private void Show(string key)
    {
        if (key == DesignerTab) designing = designer is not null;
        else
        {
            designing = false;
            Try(() => sheet = project?.Sheets().FirstOrDefault(s => s.Number == key) ?? sheet);
            chosen = -1;
        }
        Refresh();
    }

    private async void CloseTab(string key)
    {
        if (key == DesignerTab)
        {
            if (designer is null || !await LeaveDesigner()) return;
            drawing.Children.Remove(designer);
            designer = null;
            designing = false;
        }
        var at = opened.IndexOf(key);
        if (at < 0) return;
        opened.RemoveAt(at);
        if (key != DesignerTab && sheet?.Number == key)
        {
            // Its neighbour takes its place.
            var next = opened.Where(k => k != DesignerTab).ElementAtOrDefault(Math.Max(0, at - 1)) ?? opened.FirstOrDefault(k => k != DesignerTab);
            (sheet, chosen) = (null, -1);
            if (next is not null) Try(() => sheet = project?.Sheets().FirstOrDefault(s => s.Number == next));
        }
        Refresh();
    }

    // The strip shows a tab for each open sheet that still exists, and the chosen one in front.
    private void Tabs()
    {
        var sheets = project?.Sheets() ?? [];
        opened.RemoveAll(k => k != DesignerTab && !sheets.Any(s => s.Number == k));
        if (sheet is not null && !opened.Contains(sheet.Number)) opened.Add(sheet.Number);
        if (designer is not null && !opened.Contains(DesignerTab)) opened.Add(DesignerTab);
        tabbing = true;
        try
        {
            var headers = opened.Select(k => (Key: k, Text: k == DesignerTab ? "Title blocks"
                : $"{k}  {sheets.First(s => s.Number == k).Title}")).ToList();
            if (!tabs.TabItems.Cast<TabViewItem>().Select(t => ((string)t.Tag, (string)t.Header)).SequenceEqual(headers))
            {
                tabs.TabItems.Clear();
                foreach (var (key, text) in headers) tabs.TabItems.Add(new TabViewItem { Tag = key, Header = text });
            }
            tabs.SelectedIndex = opened.IndexOf(CurrentTab);
        }
        finally { tabbing = false; }
    }
}
