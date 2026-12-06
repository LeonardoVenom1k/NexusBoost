using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NexusBoost.Services;
using NexusBoost.Models;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using MessageBox = System.Windows.MessageBox;

namespace NexusBoost.Views;

public partial class MainWindow : Window
{
    private readonly SystemMonitorService _monitor = new();
    private readonly BoostService _boost = new();
    private readonly CleanupService _cleanup = new();
    private readonly ProcessAdvisorService _advisor = new();
    private readonly SettingsService _settingsService = new();
    private readonly UpdateService _updateService = new();
    private readonly NetworkDiagnosticService _network = new();
    private readonly SystemDiagnosticService _diagnostics = new();
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _cleanupTimer;
    private readonly Forms.NotifyIcon _trayIcon;
    private UserSettings _settings = new();
    private CleanupScan? _scan;
    private CleanupTarget? _cleanupTarget;
    private IReadOnlyList<ProcessSuggestion> _backgroundApps = [];
    private readonly List<ClosedApplication> _closedApps = [];
    private bool _allowClose;
    private bool _loadingSettings = true;
    private bool _autoBoostManaged;
    private bool _thermalRestoring;
    private bool _thermalBlockedGame;
    private readonly Queue<SystemMetrics> _metricHistory = new();

    public MainWindow()
    {
        InitializeComponent();
        CleanButton.Style = (Style)FindResource("Ghost");
        CleanButton.Content = "LIMPAR SELEÇÃO";
        _settings = _settingsService.Load();
        LoadSettingsIntoControls();
        OsText.Text = Environment.OSVersion.Version.Build >= 22000 ? "Windows 11" : "Windows 10";
        var pc = _monitor.ReadPcInformation();
        PcInformationText.Text = $"Nome do computador: {pc.ComputerName}\nWindows: {pc.Windows}\nProcessador: {pc.Processor}\nPlaca de vídeo: {pc.GraphicsCard}\nMemória instalada: {pc.InstalledMemoryGb:0.#} GB";
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _timer.Tick += async (_, _) => { UpdateMetrics(); await MonitorAutoGameAsync(); };
        _timer.Start();
        _cleanupTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _cleanupTimer.Tick += async (_, _) => await RunScheduledCleanupIfDueAsync();
        _cleanupTimer.Start();
        _trayIcon = CreateTrayIcon();
        RefreshGames();
        UpdateMetrics();
        Loaded += async (_, _) =>
        {
            if (_settings.ReactivateBoostOnLaunch && !_boost.IsActive)
            {
                await CloseProfileAppsAsync();
                var result = await _boost.ActivateAsync(CreateBoostOptions());
                if (result.Success) RefreshBoostState();
                else { ReopenClosedApps(); SettingsStatusText.Text = result.Message; }
            }
            await RunScheduledCleanupIfDueAsync();
            await CheckForUpdatesAsync();
        };
    }

    private void UpdateMetrics()
    {
        var value = _monitor.Read();
        CpuText.Text = $"{value.Cpu:0}%"; CpuBar.Value = value.Cpu;
        MemoryText.Text = $"{value.Memory:0}%"; MemoryBar.Value = value.Memory;
        DiskText.Text = $"{value.Disk:0}%"; DiskBar.Value = value.Disk;
        var cpuTemp = value.CpuTemperature is double cpu ? $"{cpu:0}°" : "--°";
        var gpuTemp = value.GpuTemperature is double gpu ? $"{gpu:0}°" : "--°";
        TemperatureText.Text = $"CPU {cpuTemp}  •  GPU {gpuTemp}";
        var hottest = Math.Max(value.CpuTemperature ?? 0, value.GpuTemperature ?? 0);
        TemperatureText.Foreground = hottest >= 90 ? (Brush)FindResource("Red") : hottest >= 80 ? System.Windows.Media.Brushes.Orange : (Brush)FindResource("Text");
        BottleneckText.Text = BuildBottleneckText(value);
        _metricHistory.Enqueue(value);
        while (_metricHistory.Count > 200) _metricHistory.Dequeue();
        if (_metricHistory.Count > 1)
        {
            var averageCpu = _metricHistory.Average(m => m.Cpu);
            var averageMemory = _metricHistory.Average(m => m.Memory);
            var temperatures = _metricHistory.SelectMany(m => new[] { m.CpuTemperature, m.GpuTemperature }).Where(t => t.HasValue).Select(t => t!.Value).ToList();
            var peakTemperature = temperatures.Count == 0 ? "indisponível" : $"{temperatures.Max():0} °C";
            PerformanceHistoryText.Text = $"Últimos 5 min: CPU média {averageCpu:0}%  •  RAM média {averageMemory:0}%  •  pico térmico {peakTemperature}";
        }
        if (_settings.ThermalProtection && _boost.IsActive && hottest >= _settings.MaximumTemperatureC && !_thermalRestoring)
            _ = RestoreForTemperatureAsync(hottest);
        UptimeText.Text = TimeSpan.FromMilliseconds(Environment.TickCount64).ToString(@"d\.hh\:mm\:ss");
    }

    private async void BoostButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_boost.IsActive && _settings.ExtremeMode && MessageBox.Show(
            "O Modo Extremo solicitará permissão de administrador para aplicar energia máxima, desligar Power Throttling, priorizar jogos e pausar SysMain e indexação. Tudo será restaurado ao desligar o Boost. Deseja continuar?",
            "Ativar Modo Extremo", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        BoostButton.IsEnabled = false;
        OptimizationResult result;
        if (_boost.IsActive)
        {
            result = await _boost.RestoreAsync();
            if (result.Success) ReopenClosedApps();
        }
        else
        {
            await CloseProfileAppsAsync();
            result = await _boost.ActivateAsync(CreateBoostOptions());
            if (!result.Success) ReopenClosedApps();
        }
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
        BoostButton.Content = active ? "RESTAURAR\nPADRÃO" : "OTIMIZAR\nAGORA";
        PlanText.Text = active ? "Alto desempenho" : "Padrão do Windows";
        HealthText.Text = active ? "Otimizado" : "Normal";
        HealthText.Foreground = active ? (Brush)FindResource("Green") : (Brush)FindResource("Text");
        GameProcessCombo.IsEnabled = !active;
        if (active) BeginStoryboard((System.Windows.Media.Animation.Storyboard)FindResource("Pulse"));
        else PulseRing.Opacity = 0.22;
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        ScanButton.IsEnabled = false;
        CleanButton.IsEnabled = false;
        _scan = null;
        _cleanupTarget = null;
        CleanupText.Text = "Analisando arquivos temporários antigos…";
        _scan = await _cleanup.ScanAsync();
        _cleanupTarget = CleanupTarget.TemporaryFiles;
        CleanupText.Text = $"Temporários antigos selecionados: {FormatBytes(_scan.Bytes)} em {_scan.Files.Count:N0} arquivo(s).";
        CleanButton.IsEnabled = _scan.Files.Count > 0;
        ScanButton.IsEnabled = true;
    }

    private async void CleanButton_Click(object sender, RoutedEventArgs e)
    {
        if (_scan is null || _cleanupTarget is null) return;
        var description = _cleanupTarget == CleanupTarget.TemporaryFiles
            ? "arquivos temporários sem uso há mais de 7 dias"
            : "arquivos de cache gráfico do DirectX, NVIDIA e AMD";
        if (MessageBox.Show($"Remover {_scan.Files.Count:N0} {description} e liberar até {FormatBytes(_scan.Bytes)}?", "Confirmar limpeza", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        CleanButton.IsEnabled = false;
        var result = await _cleanup.CleanAsync(_scan);
        CleanupText.Text = $"{FormatBytes(result.BytesFreed)} liberados em {result.FilesDeleted:N0} arquivos.";
        _scan = null;
        _cleanupTarget = null;
    }

    private void SuggestionsButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshBackgroundApps();
    }

    private void RefreshBackgroundApps()
    {
        _backgroundApps = _advisor.FindSuggestions();
        BackgroundAppsList.ItemsSource = _backgroundApps;
        AppsText.Text = _backgroundApps.Count == 0 ? "Nenhum aplicativo pesado com janela aberta foi encontrado." : "Selecione os aplicativos que podem ser fechados com segurança.";
    }

    private async void CloseSelectedApps_Click(object sender, RoutedEventArgs e)
    {
        var selected = BackgroundAppsList.SelectedItems.Cast<ProcessSuggestion>().ToList();
        var closed = await _advisor.CloseSelectedAsync(selected, _settings.ProtectedProcesses);
        _closedApps.AddRange(closed);
        AppsText.Text = closed.Count == 0 ? "Nenhum aplicativo foi fechado. Janelas que não responderam foram preservadas." : $"{closed.Count} aplicativo(s) fechado(s) e prontos para restauração.";
        RefreshBackgroundApps();
    }

    private void SaveProfileApps_Click(object sender, RoutedEventArgs e)
    {
        var selected = BackgroundAppsList.SelectedItems.Cast<ProcessSuggestion>().Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var gameName = CurrentGameName();
        if (string.IsNullOrWhiteSpace(gameName))
        {
            AppsText.Text = "Selecione um jogo no Dashboard antes de salvar o perfil.";
            return;
        }
        _settings.GameProfiles[gameName] = selected;
        _settings.AutoCloseProcesses = selected;
        _settingsService.Save(_settings);
        AppsText.Text = $"Perfil de {gameName} salvo com {selected.Count} aplicativo(s).";
    }

    private void ReopenApps_Click(object sender, RoutedEventArgs e) => ReopenClosedApps();

    private async void NetworkTest_Click(object sender, RoutedEventArgs e)
    {
        NetworkText.Text = "Testando conexão…";
        var result = await _network.TestAsync();
        NetworkText.Text = result.SuccessfulSamples == 0 ? "Sem resposta do servidor de teste." : $"Ping {result.AverageMs:0} ms  •  Jitter {result.JitterMs:0.0} ms  •  Perda {result.PacketLossPercent:0}%";
    }

    private async void SystemDiagnostic_Click(object sender, RoutedEventArgs e)
    {
        DiagnosticText.Text = "Analisando energia, armazenamento e inicialização…";
        var report = await _diagnostics.AnalyzeAsync(_monitor.ReadPcInformation());
        DiagnosticText.Text = $"{report.Summary}\n{report.Details}";
    }

    private void OpenStartupApps_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });

    private void OpenGraphicsSettings_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo("ms-settings:display-advancedgraphics") { UseShellExecute = true });

    private async void ScanGamingCaches_Click(object sender, RoutedEventArgs e)
    {
        CleanButton.IsEnabled = false;
        _scan = null;
        _cleanupTarget = null;
        CleanupText.Text = "Analisando caches gráficos…";
        _scan = await _cleanup.ScanGamingCachesAsync();
        _cleanupTarget = CleanupTarget.GraphicsCaches;
        CleanupText.Text = $"Caches gráficos selecionados: {FormatBytes(_scan.Bytes)} em {_scan.Files.Count:N0} arquivo(s).";
        CleanButton.IsEnabled = _scan.Files.Count > 0;
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        NavDashboard.Tag = NavTools.Tag = NavSettings.Tag = null;
        if (sender is not Button button) return;
        button.Tag = "active";
        MainTabs.SelectedIndex = button.Name switch { "NavTools" => 1, "NavSettings" => 2, _ => 0 };
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => HideToTray();
    private void Close_Click(object sender, RoutedEventArgs e) => HideToTray();

    private Forms.NotifyIcon CreateTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip
        {
            BackColor = Drawing.Color.FromArgb(24, 27, 33),
            ForeColor = Drawing.Color.White,
            Renderer = new DarkTrayRenderer()
        };
        var open = menu.Items.Add("Abrir NexusBoost");
        var boost = menu.Items.Add("Ativar Boost");
        menu.Items.Add(new Forms.ToolStripSeparator());
        var exit = menu.Items.Add("Sair do NexusBoost");
        open.Click += (_, _) => Dispatcher.Invoke(ShowFromTray);
        boost.Click += (_, _) => Dispatcher.Invoke(() => BoostButton_Click(boost, new RoutedEventArgs()));
        exit.Click += async (_, _) => await Dispatcher.InvokeAsync(ExitFromTrayAsync).Task.Unwrap();
        menu.Opening += (_, _) => boost.Text = _boost.IsActive ? "Restaurar modo padrão" : "Ativar Boost";

        var icon = Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? string.Empty) ?? System.Drawing.SystemIcons.Application;
        var tray = new Forms.NotifyIcon
        {
            Icon = icon,
            Text = "NexusBoost - Central de desempenho",
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.DoubleClick += (_, _) => Dispatcher.Invoke(ShowFromTray);
        return tray;
    }

    private void HideToTray()
    {
        ShowInTaskbar = false;
        Hide();
        _trayIcon.BalloonTipTitle = "NexusBoost continua ativo";
        _trayIcon.BalloonTipText = _boost.IsActive ? "O Boost permanece ligado. Use o ícone da bandeja para reabrir ou sair." : "Use o ícone da bandeja para reabrir ou sair.";
        _trayIcon.ShowBalloonTip(2200);
    }

    private void ShowFromTray()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private async Task ExitFromTrayAsync()
    {
        if (_boost.IsActive)
        {
            var result = await _boost.RestoreAsync();
            if (!result.Success)
            {
                MessageBox.Show(result.Message, "NexusBoost", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        ReopenClosedApps();
        _allowClose = true;
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        Close();
        System.Windows.Application.Current.Shutdown();
    }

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
        if (string.IsNullOrWhiteSpace(_settings.GitHubRepository))
            _settings.GitHubRepository = UpdateService.OfficialRepository;
        StartWithWindowsCheck.IsChecked = _settings.StartWithWindows;
        ReactivateBoostCheck.IsChecked = _settings.ReactivateBoostOnLaunch;
        AutomaticCleanupCheck.IsChecked = _settings.AutomaticCleanup;
        AnimationCheck.IsChecked = _settings.UseAnimations;
        PowerPlanSettingsCheck.IsChecked = _settings.UseHighPerformancePlan;
        GameModeCheck.IsChecked = _settings.EnableGameMode;
        DisableCaptureCheck.IsChecked = _settings.DisableGameCapture;
        ExtremeModeCheck.IsChecked = _settings.ExtremeMode;
        AutoDetectGameCheck.IsChecked = _settings.AutoDetectSelectedGame;
        ThermalProtectionCheck.IsChecked = _settings.ThermalProtection;
        TemperatureLimitCombo.SelectedIndex = _settings.MaximumTemperatureC switch { 85 => 0, 88 => 1, 90 => 2, 95 => 4, _ => 3 };
        ProtectedProcessesText.Text = string.Join(", ", _settings.ProtectedProcesses);
        AutomaticUpdatesCheck.IsChecked = _settings.AutomaticUpdates;
        GitHubRepositoryText.Text = _settings.GitHubRepository;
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
        _settings.EnableGameMode = GameModeCheck.IsChecked == true;
        _settings.DisableGameCapture = DisableCaptureCheck.IsChecked == true;
        _settings.ExtremeMode = ExtremeModeCheck.IsChecked == true;
        _settings.AutoDetectSelectedGame = AutoDetectGameCheck.IsChecked == true;
        _settings.ThermalProtection = ThermalProtectionCheck.IsChecked == true;
        _settings.MaximumTemperatureC = TemperatureLimitCombo.SelectedItem is ComboBoxItem temperature && int.TryParse(temperature.Tag?.ToString(), out var maximum) ? maximum : 92;
        _settings.ProtectedProcesses = ProtectedProcessesText.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _settings.AutomaticUpdates = AutomaticUpdatesCheck.IsChecked == true;
        _settings.GitHubRepository = GitHubRepositoryText.Text.Trim();
        _settings.CleanupIntervalHours = CleanupIntervalCombo.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out var hours) ? hours : 24;
        if (!previousCleanup && _settings.AutomaticCleanup) _settings.LastCleanupUtc = DateTime.UtcNow;
        _settingsService.Save(_settings);
        SettingsStatusText.Text = "Preferências salvas.";
        AnimationCheck_Changed(sender, e);
    }

    private BoostOptions CreateBoostOptions(int? detectedGameProcessId = null)
    {
        var gameId = detectedGameProcessId ?? (GameProcessCombo.SelectedItem is GameProcessItem game ? game.ProcessId : (int?)null);
        return new(_settings.UseHighPerformancePlan, _settings.EnableGameMode, _settings.DisableGameCapture, _settings.ExtremeMode, gameId);
    }

    private void RefreshGames_Click(object sender, RoutedEventArgs e) => RefreshGames();

    private void RefreshGames()
    {
        var selectedId = GameProcessCombo.SelectedItem is GameProcessItem selected ? selected.ProcessId : (int?)null;
        var games = _advisor.FindRunningGames().Select(p => new GameProcessItem(p.Id, $"{p.Name}  •  {p.MemoryMb:0} MB")).ToList();
        GameProcessCombo.ItemsSource = games;
        GameProcessCombo.SelectedItem = games.FirstOrDefault(g => g.ProcessId == selectedId);
        if (GameProcessCombo.SelectedItem is null && !string.IsNullOrWhiteSpace(_settings.SelectedGameName))
            GameProcessCombo.SelectedItem = games.FirstOrDefault(g => g.DisplayName.StartsWith(_settings.SelectedGameName + "  •", StringComparison.OrdinalIgnoreCase));
    }

    private void GameProcessCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || GameProcessCombo.SelectedItem is not GameProcessItem game) return;
        _settings.SelectedGameName = game.DisplayName.Split("  •")[0];
        _settingsService.Save(_settings);
        var count = ProfileProcesses(_settings.SelectedGameName).Count;
        AppsText.Text = count == 0 ? $"Nenhum app configurado para {_settings.SelectedGameName}." : $"Perfil de {_settings.SelectedGameName}: {count} aplicativo(s).";
    }

    private async Task MonitorAutoGameAsync()
    {
        if (!_settings.AutoDetectSelectedGame || string.IsNullOrWhiteSpace(_settings.SelectedGameName)) return;
        var processes = Process.GetProcessesByName(_settings.SelectedGameName);
        var running = processes.Length > 0;
        var detectedProcessId = processes.FirstOrDefault()?.Id;
        foreach (var process in processes) process.Dispose();
        if (!running) _thermalBlockedGame = false;
        if (_thermalBlockedGame) return;
        if (running && !_boost.IsActive)
        {
            await CloseProfileAppsAsync();
            var result = await _boost.ActivateAsync(CreateBoostOptions(detectedProcessId));
            if (result.Success) { _autoBoostManaged = true; RefreshBoostState(); }
            else ReopenClosedApps();
        }
        else if (!running && _boost.IsActive && _autoBoostManaged)
        {
            var result = await _boost.RestoreAsync();
            if (result.Success) { _autoBoostManaged = false; ReopenClosedApps(); RefreshBoostState(); }
        }
    }

    private async Task CloseProfileAppsAsync()
    {
        var profile = ProfileProcesses(CurrentGameName());
        if (profile.Count == 0) return;
        var matches = _advisor.FindSuggestions().Where(p => profile.Contains(p.Name, StringComparer.OrdinalIgnoreCase));
        _closedApps.AddRange(await _advisor.CloseSelectedAsync(matches, _settings.ProtectedProcesses));
    }

    private string CurrentGameName() => GameProcessCombo.SelectedItem is GameProcessItem game
        ? game.DisplayName.Split("  •")[0]
        : _settings.SelectedGameName;

    private IReadOnlyList<string> ProfileProcesses(string? gameName)
    {
        if (!string.IsNullOrWhiteSpace(gameName))
        {
            var match = _settings.GameProfiles.FirstOrDefault(p => p.Key.Equals(gameName, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(match.Key)) return match.Value;
        }
        return _settings.AutoCloseProcesses;
    }

    private void ReopenClosedApps()
    {
        _advisor.Reopen(_closedApps);
        _closedApps.Clear();
    }

    private async Task RestoreForTemperatureAsync(double temperature)
    {
        _thermalRestoring = true;
        var result = await _boost.RestoreAsync();
        if (result.Success)
        {
            ReopenClosedApps();
            RefreshBoostState();
            _autoBoostManaged = false;
            _thermalBlockedGame = true;
            MessageBox.Show($"O Boost foi restaurado porque a temperatura atingiu {temperature:0} °C.", "Proteção térmica", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        _thermalRestoring = false;
    }

    private static string BuildBottleneckText(SystemMetrics value)
    {
        if (Math.Max(value.CpuTemperature ?? 0, value.GpuTemperature ?? 0) >= 90) return "Limite provável: temperatura";
        if (value.Memory >= 92) return "Limite provável: memória RAM";
        if (value.GpuLoad >= 93) return "Limite provável: placa de vídeo";
        if (value.Cpu >= 93 && (value.GpuLoad ?? 0) < 85) return "Limite provável: processador";
        return "Sistema sem gargalo evidente";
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

    private async Task CheckForUpdatesAsync()
    {
        if (!_settings.AutomaticUpdates || string.IsNullOrWhiteSpace(_settings.GitHubRepository)) return;
        try
        {
            SettingsStatusText.Text = "Verificando atualizações no GitHub…";
            var package = await _updateService.CheckAndDownloadAsync(_settings.GitHubRepository);
            if (package is null) { SettingsStatusText.Text = "NexusBoost está atualizado."; return; }
            SettingsStatusText.Text = $"Versão {package.Version} baixada. Instalando…";
            _updateService.BeginInstall(package);
            _allowClose = true;
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            System.Windows.Application.Current.Shutdown();
        }
        catch (System.Net.Http.HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            SettingsStatusText.Text = "Canal oficial configurado; nenhum Release público foi encontrado.";
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = $"Atualização não concluída: {ex.Message}";
        }
    }

    private void OpenReleases_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo(UpdateService.ReleasesUrl) { UseShellExecute = true });
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        HideToTray();
    }

    protected override void OnClosed(EventArgs e)
    {
        _monitor.Dispose();
        base.OnClosed(e);
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double size = bytes; var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return $"{size:0.##} {units[unit]}";
    }
}

public sealed record GameProcessItem(int ProcessId, string DisplayName);

internal enum CleanupTarget { TemporaryFiles, GraphicsCaches }

internal sealed class DarkTrayRenderer : Forms.ToolStripProfessionalRenderer
{
    public DarkTrayRenderer() : base(new DarkTrayColors()) { }
}

internal sealed class DarkTrayColors : Forms.ProfessionalColorTable
{
    public override Drawing.Color MenuItemSelected => Drawing.Color.FromArgb(56, 32, 42);
    public override Drawing.Color MenuItemBorder => Drawing.Color.FromArgb(232, 39, 70);
    public override Drawing.Color ToolStripDropDownBackground => Drawing.Color.FromArgb(24, 27, 33);
    public override Drawing.Color ImageMarginGradientBegin => Drawing.Color.FromArgb(24, 27, 33);
    public override Drawing.Color ImageMarginGradientMiddle => Drawing.Color.FromArgb(24, 27, 33);
    public override Drawing.Color ImageMarginGradientEnd => Drawing.Color.FromArgb(24, 27, 33);
}
