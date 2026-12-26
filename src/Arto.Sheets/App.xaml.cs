using Microsoft.UI.Xaml;

namespace Arto.Sheets;

public sealed partial class App : Microsoft.UI.Xaml.Application
{
    private Window? window;
    public App() => InitializeComponent();
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        window = new MainWindow(Environment.GetCommandLineArgs().Skip(1).FirstOrDefault());
        window.Activate();
    }
}
