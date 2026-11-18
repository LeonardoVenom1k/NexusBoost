using System.Windows;
using System.Windows.Threading;
using MessageBox = System.Windows.MessageBox;

namespace NexusBoost;

public partial class App : System.Windows.Application
{
    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) => WriteCrashLog(args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WriteCrashLog(args.Exception);
            args.SetObserved();
        };
    }

    private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var log = WriteCrashLog(e.Exception);
        MessageBox.Show($"O NexusBoost encontrou um problema e registrou os detalhes em:\n{log}", "NexusBoost", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
        Shutdown(-1);
    }

    private static string WriteCrashLog(Exception? exception)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusBoost", "Logs");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"crash-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        try { File.WriteAllText(path, exception?.ToString() ?? "Falha desconhecida."); } catch { }
        return path;
    }
}

