using System.IO;
using System.Windows;

namespace BluntDSX;

public partial class App : Application
{
    Mutex? _single;

    /// <summary>Appends an unexpected error to %AppData%\BluntDSX\error.log.</summary>
    public static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(ProfileStore.Dir);
            File.AppendAllText(Path.Combine(ProfileStore.Dir, "error.log"), $"{DateTime.Now:u}\n{ex}\n\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nowhere left to report to.
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Diagnostics: "BluntDSX.exe --probe out.txt" lists the controllers it can see, then exits.
        int probe = Array.IndexOf(e.Args, "--probe");
        if (probe >= 0 && probe + 1 < e.Args.Length)
        {
            using var engine = new Engine();
            engine.Start();
            Thread.Sleep(2500);
            var lines = new List<string>
            {
                $"status: {engine.Status}",
                $"vigem: {(engine.ViGEmAvailable ? "available" : "unavailable - " + engine.ViGEmError)}",
            };
            foreach (var d in engine.Devices)
                lines.Add($"device: {d.Name} | {d.Kind} | battery {d.Battery} | buttons {d.State.Buttons:X} | LX {d.State.LX:F2} LY {d.State.LY:F2}");
            File.WriteAllLines(e.Args[probe + 1], lines);
            Shutdown();
            return;
        }

        // Two copies would both send keyboard/mouse input and fight over the controllers.
        _single = new Mutex(true, "BluntDSX.SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show("Blunt DSX is already running.", "Blunt DSX", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log(args.Exception);
            MessageBox.Show("Something went wrong:\n\n" + args.Exception.Message + "\n\nDetails were written to " +
                Path.Combine(ProfileStore.Dir, "error.log"), "Blunt DSX", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        new MainWindow().Show();
    }
}
