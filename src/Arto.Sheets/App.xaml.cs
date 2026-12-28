using Microsoft.UI.Xaml;

namespace Arto.Sheets;

public sealed partial class App : Microsoft.UI.Xaml.Application
{
    private Window? window;
    public App() => InitializeComponent();
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var open = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault();
        // With the launcher installed, ARTO Sheets is only ever opened on a project.
        if (open is null && Launcher.Path is not null)
        {
            Launcher.Start();
            Exit();
            return;
        }
        window = new MainWindow(open);
        window.Activate();
    }
}
