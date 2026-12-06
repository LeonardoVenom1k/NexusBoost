using System.Windows;
using System.Windows.Threading;
using MessageBox = System.Windows.MessageBox;
using NexusBoost.Services;
using NexusBoost.Views;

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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 2 && e.Args[0] is "--admin-apply" or "--admin-restore")
        {
            try
            {
                var helper = new AdminOptimizationService();
                if (e.Args[0] == "--admin-apply") await helper.ApplyAsAdministratorAsync(e.Args[1]);
                else await helper.RestoreAsAdministratorAsync(e.Args[1]);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                WriteCrashLog(ex);
                Shutdown(1);
            }
            return;
        }

        if (e.Args.Length == 4 && e.Args[0] == "--install-update" && int.TryParse(e.Args[3], out var processId))
        {
            try { await UpdateService.InstallAsHelperAsync(e.Args[1], e.Args[2], processId); Shutdown(0); }
            catch (Exception ex) { WriteCrashLog(ex); Shutdown(1); }
            return;
        }

        if (e.Args.Length == 3 && e.Args[0] == "--cleanup-updater" && int.TryParse(e.Args[2], out var helperPid))
            await UpdateService.CleanupHelperAsync(e.Args[1], helperPid);

        new MainWindow().Show();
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

