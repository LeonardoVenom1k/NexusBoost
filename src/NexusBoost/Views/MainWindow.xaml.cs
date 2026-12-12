using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows.Controls.Primitives;
using NexusBoost.Services;
using NexusBoost.Models;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using Panel = System.Windows.Controls.Panel;
using Clipboard = System.Windows.Clipboard;
using CheckBox = System.Windows.Controls.CheckBox;
using IOPath = System.IO.Path;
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
    private readonly FpsMonitorService _fpsMonitor = new();
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _cleanupTimer;
    private readonly Forms.NotifyIcon _trayIcon;
    private readonly GameOverlayWindow _gameOverlay;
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
    private string? _overlayNotificationGame;
    private DateTime _overlayNoticeUntilUtc;
    private bool _telemetryOverlayVisible;
    private HwndSource? _windowSource;
    private ComboBox _overlayHotkeyCombo = null!;
    private CheckBox _reduceInputLagCheck = null!;
    private CheckBox _notificationSoundCheck = null!;
    private CheckBox _gameOverlayCheck = null!;
    private Button _navAbout = null!;
    private TextBlock _detectedGamesText = null!;
    private StackPanel _gameExecutableList = null!;
    private const int OverlayHotkeyId = 0x4E42;
    private const int WmHotkey = 0x0312;
    private readonly Queue<SystemMetrics> _metricHistory = new();

    public MainWindow()
    {
        InitializeComponent();
        RemoveDashboardGameSelector();
        AutoDetectGameCheck.Content = "Ativar Boost automaticamente ao detectar qualquer jogo";
        CreateOverlayHotkeyControl();
        CreateAboutTab();
        _gameOverlay = new GameOverlayWindow();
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
            await LoadGameExecutablesAsync();
        };
        SourceInitialized += (_, _) => RegisterOverlayHotkey();
    }

    private void UpdateMetrics()
    {
        var value = _monitor.Read();
        CpuText.Text = $"{value.Cpu:0}%"; CpuBar.Value = value.Cpu;
        MemoryText.Text = $"{value.Memory:0}%"; MemoryBar.Value = value.Memory;
        DiskText.Text = $"{value.Disk:0}%"; DiskBar.Value = value.Disk;
        var cpuTemp = value.CpuTemperature is double cpu ? $"{cpu:0}°" : "--°";
        var gpuTemp = value.GpuTemperature is double gpu ? $"{gpu:0}°" : "--°";
        TemperatureText.Text = value.CpuTemperature.HasValue || value.GpuTemperature.HasValue ? $"CPU {cpuTemp}  •  GPU {gpuTemp}" : "Sensores indisponíveis";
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
        UpdatePerformanceCharts();
        UpdateGameOverlay(value);
        if (_settings.ThermalProtection && _boost.IsActive && hottest >= _settings.MaximumTemperatureC && !_thermalRestoring)
            _ = RestoreForTemperatureAsync(hottest);
        UptimeText.Text = TimeSpan.FromMilliseconds(Environment.TickCount64).ToString(@"d\.hh\:mm\:ss");
    }

    private async void BoostButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_boost.IsActive && _settings.ExtremeMode && NotificationService.Show(
            "O Modo Extremo solicitará permissão de administrador para aplicar energia máxima, desligar Power Throttling, priorizar jogos e pausar SysMain e indexação. Tudo será restaurado ao desligar o Boost. Deseja continuar?",
            "Ativar Modo Extremo", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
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
            NotificationService.Show(result.Message, "NexusBoost");
            return;
        }
        RefreshBoostState();
        NotificationService.ShowToast("Boost confirmado", result.Message);
    }

    private void RefreshBoostState()
    {
        var active = _boost.IsActive;
        StatusText.Text = active ? $"Boost ativo • {_boost.VerifiedChanges.Count} confirmados" : "Modo padrão";
        StatusText.ToolTip = active ? string.Join("\n", _boost.VerifiedChanges.Select(item => "✓ " + item)) : "Nenhuma alteração ativa.";
        StatusDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(active ? "#35D07F" : "#727782"));
        BoostButton.Content = active ? "RESTAURAR\nPADRÃO" : "OTIMIZAR\nAGORA";
        PlanText.Text = active && _boost.VerifiedChanges.Any(item => item.Contains("Plano", StringComparison.OrdinalIgnoreCase)) ? "Desempenho elevado" : "Padrão do Windows";
        HealthText.Text = active ? "Verificado" : "Normal";
        HealthText.Foreground = active ? (Brush)FindResource("Green") : (Brush)FindResource("Text");
        GameProcessCombo.IsEnabled = !active;
        if (active) BeginStoryboard((System.Windows.Media.Animation.Storyboard)FindResource("Pulse"));
        else { PulseRing.Opacity = 0.22; _gameOverlay.Hide(); }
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
        if (NotificationService.Show($"Remover {_scan.Files.Count:N0} {description} e liberar até {FormatBytes(_scan.Bytes)}?", "Confirmar limpeza", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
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
        var report = await _diagnostics.AnalyzeAsync(_monitor.ReadPcInformation(), _monitor.Read());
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
        NavDashboard.Tag = NavPerformance.Tag = NavTools.Tag = NavSettings.Tag = null;
        if (_navAbout is not null) _navAbout.Tag = null;
        if (sender is not Button button) return;
        button.Tag = "active";
        MainTabs.SelectedIndex = button.Name switch { "NavTools" => 1, "NavPerformance" => 2, "NavSettings" => 3, _ => 0 };
        if (button.Name == "NavPerformance") Dispatcher.BeginInvoke(UpdatePerformanceCharts, DispatcherPriority.Loaded);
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
        NotificationService.ShowToast("NexusBoost continua ativo", _boost.IsActive ? "O Boost permanece ligado. Use o ícone da bandeja para reabrir ou sair." : "Use o ícone da bandeja para reabrir ou sair.");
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
                NotificationService.Show(result.Message, "NexusBoost");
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
        _reduceInputLagCheck.IsChecked = _settings.ReduceInputLag;
        _notificationSoundCheck.IsChecked = _settings.NotificationSound;
        _gameOverlayCheck.IsChecked = _settings.GameOverlay;
        NotificationService.SoundEnabled = _settings.NotificationSound;
        ExtremeModeCheck.IsChecked = _settings.ExtremeMode;
        AutoDetectGameCheck.IsChecked = _settings.AutoDetectSelectedGame;
        ThermalProtectionCheck.IsChecked = _settings.ThermalProtection;
        TemperatureLimitCombo.SelectedIndex = _settings.MaximumTemperatureC switch { 85 => 0, 88 => 1, 90 => 2, 95 => 4, _ => 3 };
        _overlayHotkeyCombo.SelectedIndex = Math.Clamp(ParseFunctionKey(_settings.OverlayHotkey) - 1, 0, 11);
        ProtectedProcessesText.Text = string.Join(", ", _settings.ProtectedProcesses);
        AutomaticUpdatesCheck.IsChecked = _settings.AutomaticUpdates;
        GitHubRepositoryText.Text = _settings.GitHubRepository;
        CleanupIntervalCombo.SelectedIndex = _settings.CleanupIntervalHours switch { 6 => 0, 12 => 1, 72 => 3, 168 => 4, _ => 2 };
        _loadingSettings = false;
    }

    private void CreateOverlayHotkeyControl()
    {
        if (AnimationCheck.Parent is not Panel panel) return;
        _reduceInputLagCheck = new CheckBox { Content = "Reduzir input lag durante o Boost", Margin = new Thickness(0, 18, 0, 0) };
        _reduceInputLagCheck.Checked += Settings_Changed;
        _reduceInputLagCheck.Unchecked += Settings_Changed;
        panel.Children.Add(_reduceInputLagCheck);
        panel.Children.Add(new TextBlock { Text = "Ativa temporizador de 1 ms e desliga a aceleração do mouse; tudo é restaurado ao desligar o Boost.", Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(24, 6, 0, 0) });
        _notificationSoundCheck = new CheckBox { Content = "Som das notificações", Margin = new Thickness(0, 18, 0, 0) };
        _notificationSoundCheck.Checked += Settings_Changed; _notificationSoundCheck.Unchecked += Settings_Changed;
        panel.Children.Add(_notificationSoundCheck);
        _gameOverlayCheck = new CheckBox { Content = "Exibir card durante o jogo", Margin = new Thickness(0, 12, 0, 0) };
        _gameOverlayCheck.Checked += Settings_Changed; _gameOverlayCheck.Unchecked += Settings_Changed;
        panel.Children.Add(_gameOverlayCheck);
        panel.Children.Add(new TextBlock { Text = "EXECUTÁVEIS DE JOGOS", Foreground = (Brush)FindResource("Red"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 18, 0, 7) });
        var gameButtons = new WrapPanel();
        var selectAll = new Button { Content = "SELECIONAR TODOS", Style = (Style)FindResource("Ghost"), Padding = new Thickness(9, 5, 9, 5) };
        selectAll.Click += (_, _) => SelectAllGameExecutables();
        var add = new Button { Content = "ADICIONAR EXECUTÁVEL", Style = (Style)FindResource("Ghost"), Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(7, 0, 0, 0) };
        add.Click += (_, _) => AddGameExecutable();
        var remove = new Button { Content = "REMOVER DESMARCADOS", Style = (Style)FindResource("Ghost"), Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(7, 0, 0, 0) };
        remove.Click += (_, _) => RemoveUncheckedGameExecutables();
        gameButtons.Children.Add(selectAll); gameButtons.Children.Add(add); gameButtons.Children.Add(remove);
        panel.Children.Add(gameButtons);
        _gameExecutableList = new StackPanel();
        panel.Children.Add(new ScrollViewer { Height = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _gameExecutableList, Margin = new Thickness(0, 8, 0, 0) });
        _detectedGamesText = new TextBlock { Text = "Nenhum jogo em execução.", Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
        panel.Children.Add(new TextBlock { Text = "EM EXECUÇÃO AGORA", Foreground = (Brush)FindResource("Muted"), FontSize = 10, Margin = new Thickness(0, 10, 0, 4) });
        panel.Children.Add(_detectedGamesText);
        panel.Children.Add(new TextBlock { Text = "Tecla do monitor durante o jogo", Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 18, 0, 7) });
        _overlayHotkeyCombo = new ComboBox { Style = (Style)FindResource("DarkCombo") };
        for (var key = 1; key <= 12; key++) _overlayHotkeyCombo.Items.Add($"F{key}");
        _overlayHotkeyCombo.SelectionChanged += Settings_Changed;
        panel.Children.Add(_overlayHotkeyCombo);
        panel.Children.Add(new TextBlock { Text = "F1 por padrão. Mostra ou oculta CPU, GPU, RAM e temperatura. FPS é exibido apenas quando houver uma fonte compatível.", Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 7, 0, 0) });
    }

    private void RemoveDashboardGameSelector()
    {
        if (GameProcessCombo.Parent is not FrameworkElement content || content.Parent is not Border card) return;
        card.Visibility = Visibility.Collapsed;
        if (card.Parent is UniformGrid grid) grid.Columns = 3;
    }

    private Task LoadGameExecutablesAsync()
    {
        if (_gameExecutableList is null) return Task.CompletedTask;
        _gameExecutableList.Children.Clear();
        if (!_settings.ManualOnlyGameSelectionMigrated)
        {
            _settings.SelectedGameExecutables = _settings.ManuallyAddedGameExecutables.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _settings.ManualOnlyGameSelectionMigrated = true;
        }
        _settings.ManuallyAddedGameExecutables = _settings.ManuallyAddedGameExecutables.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var paths = _settings.ManuallyAddedGameExecutables.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        _settings.SelectedGameExecutables = _settings.SelectedGameExecutables.Where(path => paths.Contains(path, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _gameExecutableList.Children.Clear();
        foreach (var path in paths.OrderBy(IOPath.GetFileNameWithoutExtension))
        {
            var folder = Directory.GetParent(path)?.Parent?.Name ?? Directory.GetParent(path)?.Name ?? "Jogo";
            var check = new CheckBox { Content = $"{IOPath.GetFileNameWithoutExtension(path)}  —  {folder}", Tag = path, ToolTip = path, IsChecked = _settings.SelectedGameExecutables.Contains(path, StringComparer.OrdinalIgnoreCase), Margin = new Thickness(0, 4, 0, 4) };
            check.Checked += GameExecutableSelectionChanged;
            check.Unchecked += GameExecutableSelectionChanged;
            _gameExecutableList.Children.Add(check);
        }
        if (paths.Length == 0) _gameExecutableList.Children.Add(new TextBlock { Text = "Nenhum executável adicionado. Use Adicionar executável.", Foreground = (Brush)FindResource("Muted") });
        _settingsService.Save(_settings);
        return Task.CompletedTask;
    }

    private void GameExecutableSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings || _gameExecutableList is null) return;
        _settings.SelectedGameExecutables = _gameExecutableList.Children.OfType<CheckBox>().Where(check => check.IsChecked == true).Select(check => check.Tag?.ToString()).Where(path => !string.IsNullOrWhiteSpace(path)).Cast<string>().ToList();
        _settingsService.Save(_settings);
        SettingsStatusText.Text = $"{_settings.SelectedGameExecutables.Count} executável(is) selecionado(s).";
    }

    private void SelectAllGameExecutables()
    {
        foreach (var check in _gameExecutableList.Children.OfType<CheckBox>()) check.IsChecked = true;
    }

    private void RemoveUncheckedGameExecutables()
    {
        var kept = _gameExecutableList.Children.OfType<CheckBox>().Where(check => check.IsChecked == true).Select(check => check.Tag?.ToString()).Where(path => !string.IsNullOrWhiteSpace(path)).Cast<string>().ToList();
        _settings.ManuallyAddedGameExecutables = kept.ToList();
        _settings.SelectedGameExecutables = kept.ToList();
        _settingsService.Save(_settings);
        _ = LoadGameExecutablesAsync();
    }

    private void AddGameExecutable()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Executáveis (*.exe)|*.exe", Title = "Selecione o executável do jogo", Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        foreach (var path in dialog.FileNames)
        {
            if (!_settings.ManuallyAddedGameExecutables.Contains(path, StringComparer.OrdinalIgnoreCase)) _settings.ManuallyAddedGameExecutables.Add(path);
            if (!_settings.SelectedGameExecutables.Contains(path, StringComparer.OrdinalIgnoreCase)) _settings.SelectedGameExecutables.Add(path);
        }
        _settingsService.Save(_settings);
        _ = LoadGameExecutablesAsync();
    }

    private void CreateAboutTab()
    {
        var content = new StackPanel { Margin = new Thickness(28) };
        content.Children.Add(new TextBlock { Text = "SOBRE E SEGURANÇA", Foreground = (Brush)FindResource("Red"), FontWeight = FontWeights.Bold });
        content.Children.Add(new TextBlock { Text = "Como o NexusBoost funciona", FontSize = 28, FontWeight = FontWeights.SemiBold });
        content.Children.Add(AboutCard("FUNCIONAMENTO", "O Boost prioriza o jogo, reduz tarefas do Windows, ativa energia de alto desempenho, diminui latência e restaura cada configuração ao ser desligado. O monitor usa PresentMon para FPS real e LibreHardwareMonitor para sensores."));
        content.Children.Add(AboutCard("SEGURANÇA E PRIVACIDADE", "Não coletamos telemetria nem enviamos informações do computador. O NexusBoost não desativa antivírus, firewall ou Windows Update. As otimizações são locais e reversíveis. A permissão administrativa é solicitada uma vez ao abrir para acessar sensores e ajustes protegidos."));
        content.Children.Add(AboutCard("LIMITES IMPORTANTES", "O ganho depende do hardware, temperatura e gargalo do jogo. Alguns jogos protegidos por anti-cheat podem impedir captura externa de FPS. Alguns notebooks não expõem sensores térmicos nem mesmo com administrador."));
        var donation = AboutCard("APOIE O PROJETO", "Se o NexusBoost ajudou no seu PC, você pode contribuir com os próximos projetos. Chave PIX: 35 984250721");
        var copy = new Button { Content = "COPIAR CHAVE PIX", Style = (Style)FindResource("Ghost"), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        copy.Click += (_, _) => { Clipboard.SetText("35 984250721"); NotificationService.ShowToast("NexusBoost", "Chave PIX copiada."); };
        ((StackPanel)donation.Child).Children.Add(copy);
        content.Children.Add(donation);
        var tab = new TabItem { Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content } };
        MainTabs.Items.Add(tab);
        if (NavSettings.Parent is not Panel navigation) return;
        _navAbout = new Button { Name = "NavAbout", Content = "ⓘ    Sobre e Segurança", Style = (Style)FindResource("Nav") };
        _navAbout.Click += (_, _) =>
        {
            NavDashboard.Tag = NavPerformance.Tag = NavTools.Tag = NavSettings.Tag = null;
            _navAbout.Tag = "active";
            MainTabs.SelectedIndex = MainTabs.Items.Count - 1;
        };
        navigation.Children.Add(_navAbout);
    }

    private Border AboutCard(string title, string description)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = description, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), LineHeight = 20 });
        return new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 16, 0, 0), Child = panel };
    }

    private void Settings_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings || StartWithWindowsCheck is null) return;
        var previousStartup = _settings.StartWithWindows;
        var previousCleanup = _settings.AutomaticCleanup;
        var previousHotkey = _settings.OverlayHotkey;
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
        _settings.ReduceInputLag = _reduceInputLagCheck.IsChecked == true;
        _settings.NotificationSound = _notificationSoundCheck.IsChecked == true;
        _settings.GameOverlay = _gameOverlayCheck.IsChecked == true;
        NotificationService.SoundEnabled = _settings.NotificationSound;
        _settings.ExtremeMode = ExtremeModeCheck.IsChecked == true;
        _settings.AutoDetectSelectedGame = AutoDetectGameCheck.IsChecked == true;
        _settings.ThermalProtection = ThermalProtectionCheck.IsChecked == true;
        _settings.MaximumTemperatureC = TemperatureLimitCombo.SelectedItem is ComboBoxItem temperature && int.TryParse(temperature.Tag?.ToString(), out var maximum) ? maximum : 92;
        _settings.OverlayHotkey = _overlayHotkeyCombo.SelectedItem?.ToString() ?? "F1";
        _settings.ProtectedProcesses = ProtectedProcessesText.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _settings.AutomaticUpdates = AutomaticUpdatesCheck.IsChecked == true;
        _settings.GitHubRepository = GitHubRepositoryText.Text.Trim();
        _settings.CleanupIntervalHours = CleanupIntervalCombo.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out var hours) ? hours : 24;
        if (!previousCleanup && _settings.AutomaticCleanup) _settings.LastCleanupUtc = DateTime.UtcNow;
        _settingsService.Save(_settings);
        if (!string.Equals(previousHotkey, _settings.OverlayHotkey, StringComparison.OrdinalIgnoreCase)) RegisterOverlayHotkey();
        SettingsStatusText.Text = "Preferências salvas.";
        AnimationCheck_Changed(sender, e);
    }

    private BoostOptions CreateBoostOptions()
    {
        var gameIds = _advisor.FindRunningGames(_settings.SelectedGameExecutables).Select(game => game.Id).ToArray();
        return new(_settings.UseHighPerformancePlan, _settings.EnableGameMode, _settings.DisableGameCapture, _settings.ReduceInputLag, _settings.ExtremeMode, gameIds);
    }

    private void RefreshGames_Click(object sender, RoutedEventArgs e) => RefreshGames();

    private void RefreshGames()
    {
        var detected = _advisor.FindRunningGames(_settings.SelectedGameExecutables);
        var games = detected.Select(p => new GameProcessItem(p.Id, $"{p.Name}  •  {p.MemoryMb:0} MB")).ToList();
        GameProcessCombo.ItemsSource = games;
        GameProcessCombo.SelectedItem = games.FirstOrDefault();
        GameProcessCombo.IsEnabled = false;
        if (_detectedGamesText is not null)
            _detectedGamesText.Text = games.Count == 0 ? "Nenhum jogo em execução." : string.Join("\n", games.Select(game => "• " + game.DisplayName));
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
        var games = _advisor.FindRunningGames(_settings.SelectedGameExecutables);
        var running = games.Count > 0;
        if (_boost.IsActive) _boost.UpdateGamePriorities(games.Select(game => game.Id));
        RefreshGames();
        if (!running) _thermalBlockedGame = false;
        if (_thermalBlockedGame) return;
        if (_settings.AutoDetectSelectedGame && running && !_boost.IsActive)
        {
            await CloseProfileAppsAsync();
            var result = await _boost.ActivateAsync(CreateBoostOptions());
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

    private string CurrentGameName() => _advisor.FindRunningGames(_settings.SelectedGameExecutables).OrderByDescending(game => game.MemoryMb).FirstOrDefault()?.Name ?? string.Empty;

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
            NotificationService.Show($"O Boost foi restaurado porque a temperatura atingiu {temperature:0} °C.", "Proteção térmica");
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

    private void UpdatePerformanceCharts()
    {
        if (_metricHistory.Count == 0 || CpuChartCanvas is null) return;
        var samples = _metricHistory.ToArray();
        SetChartPoints(CpuChartLine, CpuChartCanvas, samples.Select(m => m.Cpu), 0, 100);
        SetChartPoints(MemoryChartLine, MemoryChartCanvas, samples.Select(m => m.Memory), 0, 100);
        SetChartPoints(GpuChartLine, GpuChartCanvas, samples.Where(m => m.GpuLoad.HasValue).Select(m => m.GpuLoad!.Value), 0, 100);
        var temperatures = samples.SelectMany(m => new[] { m.CpuTemperature, m.GpuTemperature }).Where(v => v.HasValue).Select(v => v!.Value).ToArray();
        SetChartPoints(TemperatureChartLine, TemperatureChartCanvas, temperatures, 30, 100);

        ChartCpuAverageText.Text = $"{samples.Average(m => m.Cpu):0}%";
        var gpuSamples = samples.Where(m => m.GpuLoad.HasValue).Select(m => m.GpuLoad!.Value).ToArray();
        ChartGpuAverageText.Text = gpuSamples.Length == 0 ? "--%" : $"{gpuSamples.Average():0}%";
        ChartTemperaturePeakText.Text = temperatures.Length == 0 ? "--°" : $"{temperatures.Max():0}°";
        var gameName = CurrentGameName();
        ChartGameStatusText.Text = _boost.IsActive && IsProcessRunning(gameName) ? $"{gameName} priorizado" : "Aguardando jogo";
    }

    private static void SetChartPoints(Polyline line, Canvas canvas, IEnumerable<double> source, double minimum, double maximum)
    {
        var values = source.TakeLast(200).ToArray();
        if (values.Length < 2 || canvas.ActualWidth <= 1 || canvas.ActualHeight <= 1) { line.Points.Clear(); return; }
        var points = new PointCollection(values.Length);
        for (var i = 0; i < values.Length; i++)
        {
            var x = i * canvas.ActualWidth / (values.Length - 1);
            var normalized = (Math.Clamp(values[i], minimum, maximum) - minimum) / (maximum - minimum);
            points.Add(new System.Windows.Point(x, canvas.ActualHeight * (1 - normalized)));
        }
        line.Points = points;
    }

    private void UpdateGameOverlay(SystemMetrics metrics)
    {
        if (!_settings.GameOverlay) { _fpsMonitor.Monitor(null); _gameOverlay.Hide(); return; }
        var gameName = CurrentGameName();
        var gameProcessId = FindProcessId(gameName);
        if (!_boost.IsActive || gameProcessId is null) { _fpsMonitor.Monitor(null); _gameOverlay.Hide(); _overlayNotificationGame = null; _telemetryOverlayVisible = false; return; }
        _fpsMonitor.Monitor(gameProcessId);
        if (!gameName.Equals(_overlayNotificationGame, StringComparison.OrdinalIgnoreCase))
        {
            NotificationService.Play();
            _overlayNotificationGame = gameName;
            _overlayNoticeUntilUtc = DateTime.UtcNow.AddSeconds(4);
        }
        _gameOverlay.Update(gameName, metrics, _fpsMonitor.CurrentFps);
        if (_telemetryOverlayVisible || DateTime.UtcNow < _overlayNoticeUntilUtc) _gameOverlay.ShowWithoutActivation();
        else _gameOverlay.Hide();
    }

    private void RegisterOverlayHotkey()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        UnregisterHotKey(handle, OverlayHotkeyId);
        _windowSource ??= HwndSource.FromHwnd(handle);
        _windowSource.RemoveHook(WindowMessageHook);
        _windowSource.AddHook(WindowMessageHook);
        var key = ParseFunctionKey(_settings.OverlayHotkey);
        if (!RegisterHotKey(handle, OverlayHotkeyId, 0, (uint)(0x6F + key)))
            SettingsStatusText.Text = $"A tecla F{key} já está sendo usada por outro aplicativo.";
    }

    private IntPtr WindowMessageHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmHotkey || wParam.ToInt32() != OverlayHotkeyId) return IntPtr.Zero;
        handled = true;
        if (!_settings.GameOverlay) return IntPtr.Zero;
        var gameName = CurrentGameName();
        if (!_boost.IsActive || !IsProcessRunning(gameName))
        {
            NotificationService.ShowToast("NexusBoost", "Ative o Boost e abra o jogo selecionado para usar o monitor.");
            return IntPtr.Zero;
        }
        _telemetryOverlayVisible = !_telemetryOverlayVisible;
        if (_telemetryOverlayVisible) _gameOverlay.ShowWithoutActivation();
        else _gameOverlay.Hide();
        return IntPtr.Zero;
    }

    private static int ParseFunctionKey(string? value) => int.TryParse(value?.TrimStart('F', 'f'), out var key) && key is >= 1 and <= 12 ? key : 1;

    private static bool IsProcessRunning(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        try
        {
            var processes = Process.GetProcessesByName(processName);
            var running = processes.Length > 0;
            foreach (var process in processes) process.Dispose();
            return running;
        }
        catch { return false; }
    }

    private static int? FindProcessId(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return null;
        try
        {
            var processes = Process.GetProcessesByName(processName);
            var processId = processes.OrderByDescending(process => process.WorkingSet64).Select(process => (int?)process.Id).FirstOrDefault();
            foreach (var process in processes) process.Dispose();
            return processId;
        }
        catch { return null; }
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

    private async Task CheckForUpdatesAsync(bool manual = false)
    {
        if ((!manual && !_settings.AutomaticUpdates) || string.IsNullOrWhiteSpace(_settings.GitHubRepository)) return;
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
        catch (System.Net.Http.HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests)
        {
            SettingsStatusText.Text = "O GitHub limitou as consultas temporariamente. Use Abrir versões ou tente novamente mais tarde.";
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = $"Atualização não concluída: {ex.Message}";
        }
    }

    private async void CheckUpdatesButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button) button.IsEnabled = false;
        await CheckForUpdatesAsync(manual: true);
        if (sender is Button finishedButton) finishedButton.IsEnabled = true;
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
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero) UnregisterHotKey(handle, OverlayHotkeyId);
        _windowSource?.RemoveHook(WindowMessageHook);
        _fpsMonitor.Dispose();
        _gameOverlay.Close();
        _monitor.Dispose();
        base.OnClosed(e);
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double size = bytes; var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return $"{size:0.##} {units[unit]}";
    }
}

public sealed record GameProcessItem(int ProcessId, string DisplayName)
{
    public override string ToString() => DisplayName;
}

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
