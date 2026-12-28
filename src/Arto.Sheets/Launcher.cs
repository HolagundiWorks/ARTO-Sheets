using Microsoft.Win32;

namespace Arto.Sheets;

/// <summary>ARTO Launcher, where projects are created and chosen. Null when it is not installed.</summary>
internal static class Launcher
{
    private const string Program = "ArtoLauncher.exe";

    public static string? Path { get; } = Find();

    public static void Start()
    {
        using var started = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path!)
        { WorkingDirectory = System.IO.Path.GetDirectoryName(Path)! });
    }

    private static string? Find()
    {
        if (Environment.GetEnvironmentVariable("ARTO_LAUNCHER") is { Length: > 0 } named && File.Exists(named)) return named;
        var beside = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "Arto.Launcher", "app", Program));
        if (File.Exists(beside)) return beside;
        using var installed = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Uninstall\HolagundiWorks.ArtoLauncher");
        return installed?.GetValue("InstallLocation") is string folder && File.Exists(System.IO.Path.Combine(folder, Program))
            ? System.IO.Path.Combine(folder, Program) : null;
    }
}
