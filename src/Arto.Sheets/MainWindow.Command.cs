using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Arto.Sheets;

/// <summary>The command bar at the foot: everything in the menus, and the sheets and views by name.</summary>
internal sealed partial class MainWindow
{
    private sealed record TypedCommand(string Label, Action Run, Func<bool>? Enabled);

    // The menu commands, noted as the menu bar is built.
    private readonly List<TypedCommand> typed = [];
    private readonly AutoSuggestBox command = new() { PlaceholderText = "Type a command or sheet (Ctrl+K)", MaxWidth = 640, Margin = new(12, 4, 12, 4) };

    private AutoSuggestBox BuildCommandBar()
    {
        AutomationProperties.SetName(command, "Command");
        command.TextChanged += (_, args) =>
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
                command.ItemsSource = Matching(command.Text).Select(c => c.Label).ToList();
        };
        command.QuerySubmitted += (_, args) =>
        {
            if (dialog) return;
            var text = args.ChosenSuggestion as string ?? args.QueryText;
            var matches = Matching(text).ToList();
            if ((matches.FirstOrDefault(c => c.Label == text) ?? matches.FirstOrDefault()) is not { } found)
            {
                if (text.Trim().Length > 0) Say($"No command matches \"{text}\".");
                return;
            }
            command.Text = "";
            command.ItemsSource = null;
            found.Run();
        };
        return command;
    }

    private IEnumerable<TypedCommand> Matching(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        var all = typed.ToList();
        Try(() =>
        {
            foreach (var one in project?.Sheets() ?? [])
            {
                var number = one.Number;
                all.Add(new($"Open: {number}  {one.Title}", () => Show(number), null));
            }
        });
        for (var i = 0; i < offered.Count; i++)
        {
            var at = i;
            all.Add(new($"Add: {offered[i].Label}", () => Place(at, null), () => sheet is not null && !designing));
        }
        if (sheet is not null && !designing)
            all.AddRange(Arto.Cad.Plot.Papers.Keys.Select(paper => new TypedCommand($"Sheet: paper {paper}", () => Turn(sheet! with { Paper = paper }), null)));
        return all.Where(c => c.Enabled?.Invoke() != false && words.All(w => c.Label.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
    }
}
