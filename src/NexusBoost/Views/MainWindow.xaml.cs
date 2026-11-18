using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NexusBoost.Services;

namespace NexusBoost.Views;

public partial class MainWindow : Window
{
    private readonly SystemMonitorService _monitor = new();
    private readonly BoostService _boost = new();
    private readonly CleanupService _cleanup = new();
    private readonly ProcessAdvisorService _advisor = new();
    private readonly SettingsService _settingsService = new();
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _cleanupTimer;
    private UserSettings _settings = new();
    private CleanupScan? _scan;
    private bool _allowClose;
    private bool _loadingSettings = true;

    public MainWindow()
    {
        InitializeComponent();
        _settings = _settingsService.Load();
        LoadSettingsIntoControls();
        OsText.Text = Environment.OSVersion.Version.Build >= 22000 ? "Windows 11" : "Windows 10";
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _timer.Tick += (_, _) => UpdateMetrics();
        _timer.Start();
        _cleanupTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _cleanupTimer.Tick += async (_, _) => await RunScheduledCleanupIfDueAsync();
        _cleanupTimer.Start();
        UpdateMetrics();
        Loaded += async (_, _) =>
        {
            if (_settings.ReactivateBoostOnLaunch && !_boost.IsActive)
            {
                var result = await _boost.ActivateAsync(_settings.UseHighPerformancePlan);
                if (result.Success) RefreshBoostState();
                else SettingsStatusText.Text = result.Message;
            }
            await RunScheduledCleanupIfDueAsync();
        };
    }

    private void UpdateMetrics()
    {
        var value = _monitor.Read();
        CpuText.Text = $"{value.Cpu:0}%"; CpuBar.Value = value.Cpu;
        MemoryText.Text = $"{value.Memory:0}%"; MemoryBar.Value = value.Memory;
        DiskText.Text = $"{value.Disk:0}%"; DiskBar.Value = value.Disk;
        UptimeText.Text = TimeSpan.FromMilliseconds(Environment.TickCount64).ToString(@"d\.hh\:mm\:ss");
    }

    private async void BoostButton_Click(object sender, RoutedEventArgs e)
    {
        BoostButton.IsEnabled = false;
        var result = _boost.IsActive
            ? await _boost.RestoreAsync()
            : await _boost.ActivateAsync(PowerPlanCheck.IsChecked == true);
        BoostButton.IsEnabled = true;
        if (!result.Success)
        {
            MessageBox.Show(result.Message, "NexusBoost", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        RefreshBoostState();
    }

    private void RefreshBoostState()
    {
        var active = _boost.IsActive;
        StatusText.Text = active ? "Boost ativo" : "Modo padrão";
        StatusDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(active ? "#35D07F" : "#727782"));
        BoostTitle.Text = active ? "Desempenho priorizado" : "Pronto para acelerar";
        BoostSubtitle.Text = active ? "O estado anterior está protegido. Desative para restaurá-lo." : "O NexusBoost salva seu plano atual e restaura tudo ao final da partida.";
        BoostButton.Content = active ? "RESTAURAR\nPADRÃO" : "OTIMIZAR\nAGORA";
        PlanText.Text = active ? "Alto desempenho" : "Padrão do Windows";
        HealthText.Text = active ? "Otimizado" : "Normal";
        HealthText.Foreground = active ? (Brush)FindResource("Green") : (Brush)FindResource("Text");
        PowerPlanCheck.IsEnabled = !active;
        if (active) BeginStoryboard((System.Windows.Media.Animation.Storyboard)FindResource("Pulse"));
        else PulseRing.Opacity = 0.22;
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        ScanButton.IsEnabled = false;
        CleanupText.Text = "Analisando arquivos temporários antigos…";
        _scan = await _cleanup.ScanAsync();
        CleanupText.Text = $"{FormatBytes(_scan.Bytes)} em {_scan.Files.Count:N0} arquivos podem ser removidos.";
        CleanButton.IsEnabled = _scan.Files.Count > 0;
        ScanButton.IsEnabled = true;
    }

    private async void CleanButton_Click(object sender, RoutedEventArgs e)
    {
        if (_scan is null) return;
        if (MessageBox.Show($"Remover {_scan.Files.Count:N0} arquivos temporários com mais de 7 dias?", "Confirmar limpeza", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        CleanButton.IsEnabled = false;
        var result = await _cleanup.CleanAsync(_scan);
        CleanupText.Text = $"{FormatBytes(result.BytesFreed)} liberados em {result.FilesDeleted:N0} arquivos.";
        _scan = null;
    }

    private void SuggestionsButton_Click(object sender, RoutedEventArgs e)
    {
        var apps = _advisor.FindSuggestions();
        AppsText.Text = apps.Count == 0 ? "Nenhum aplicativo pesado com janela aberta foi encontrado."
            : string.Join("  •  ", apps.Take(5).Select(p => $"{p.Name} ({p.MemoryMb:0} MB)"));
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        NavDashboard.Tag = NavPerformance.Tag = NavTools.Tag = NavSettings.Tag = null;
        if (sender is not Button button) return;
        button.Tag = "active";
        MainTabs.SelectedIndex = button.Name switch { "NavPerformance" => 1, "NavTools" => 2, "NavSettings" => 3, _ => 0 };
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void AnimationCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!_boost.IsActive) return;
        if (AnimationCheck.IsChecked == true)
            BeginStoryboard((System.Windows.Media.Animation.Storyboard)FindResource("Pulse"));
        else
        {
            PulseRing.BeginAnimation(OpacityProperty, null);
            PulseRing.Opacity = 0.35;
        }
    }

    private void LoadSettingsIntoControls()
    {
        StartWithWindowsCheck.IsChecked = _settings.StartWithWindows;
        ReactivateBoostCheck.IsChecked = _settings.ReactivateBoostOnLaunch;
        AutomaticCleanupCheck.IsChecked = _settings.AutomaticCleanup;
        AnimationCheck.IsChecked = _settings.UseAnimations;
        PowerPlanSettingsCheck.IsChecked = _settings.UseHighPerformancePlan;
        PowerPlanCheck.IsChecked = _settings.UseHighPerformancePlan;
        CleanupIntervalCombo.SelectedIndex = _settings.CleanupIntervalHours switch { 6 => 0, 12 => 1, 72 => 3, 168 => 4, _ => 2 };
        _loadingSettings = false;
    }

    private void Settings_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings || StartWithWindowsCheck is null) return;
        var previousStartup = _settings.StartWithWindows;
        var previousCleanup = _settings.AutomaticCleanup;
        var startup = StartWithWindowsCheck.IsChecked == true;
        if (startup != previousStartup && !_settingsService.SetStartWithWindows(startup))
        {
            _loadingSettings = true;
            StartWithWindowsCheck.IsChecked = previousStartup;
            _loadingSettings = false;
            SettingsStatusText.Text = "O Windows não permitiu alterar a inicialização automática.";
            return;
        }

        _settings.StartWithWindows = startup;
        _settings.ReactivateBoostOnLaunch = ReactivateBoostCheck.IsChecked == true;
        _settings.AutomaticCleanup = AutomaticCleanupCheck.IsChecked == true;
        _settings.UseAnimations = AnimationCheck.IsChecked == true;
        _settings.UseHighPerformancePlan = PowerPlanSettingsCheck.IsChecked == true;
        _settings.CleanupIntervalHours = CleanupIntervalCombo.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out var hours) ? hours : 24;
        if (!previousCleanup && _settings.AutomaticCleanup) _settings.LastCleanupUtc = DateTime.UtcNow;
        PowerPlanCheck.IsChecked = _settings.UseHighPerformancePlan;
        _settingsService.Save(_settings);
        SettingsStatusText.Text = "Preferências salvas.";
        AnimationCheck_Changed(sender, e);
    }

    private async Task RunScheduledCleanupIfDueAsync()
    {
        if (!_settings.AutomaticCleanup) return;
        var last = _settings.LastCleanupUtc ?? DateTime.UtcNow;
        if (DateTime.UtcNow - last < TimeSpan.FromHours(_settings.CleanupIntervalHours)) return;
        var scan = await _cleanup.ScanAsync();
        var result = await _cleanup.CleanAsync(scan);
        _settings.LastCleanupUtc = DateTime.UtcNow;
        _settingsService.Save(_settings);
        SettingsStatusText.Text = $"Limpeza automática concluída: {FormatBytes(result.BytesFreed)} liberados.";
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose || !_boost.IsActive) return;
        e.Cancel = true;
        var result = await _boost.RestoreAsync();
        if (!result.Success && MessageBox.Show("Não foi possível restaurar automaticamente. Deseja sair mesmo assim?", "NexusBoost", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        _allowClose = true;
        Close();
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double size = bytes; var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return $"{size:0.##} {units[unit]}";
    }
}
