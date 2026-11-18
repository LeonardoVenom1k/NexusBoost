using System.ComponentModel;
using System.Windows;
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
    private readonly DispatcherTimer _timer;
    private CleanupScan? _scan;
    private bool _allowClose;

    public MainWindow()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _timer.Tick += (_, _) => UpdateMetrics();
        _timer.Start();
        UpdateMetrics();
    }

    private void UpdateMetrics()
    {
        var value = _monitor.Read();
        CpuText.Text = $"{value.Cpu:0}%"; CpuBar.Value = value.Cpu;
        MemoryText.Text = $"{value.Memory:0}%"; MemoryBar.Value = value.Memory;
        DiskText.Text = $"{value.Disk:0}%"; DiskBar.Value = value.Disk;
    }

    private async void BoostButton_Click(object sender, RoutedEventArgs e)
    {
        BoostButton.IsEnabled = false;
        var result = _boost.IsActive
            ? await _boost.RestoreAsync()
            : await _boost.ActivateAsync(PowerPlanCheck.IsChecked == true);
        BoostButton.IsEnabled = true;
        FooterStatus.Text = result.Message;
        if (!result.Success) { MessageBox.Show(result.Message, "NexusBoost", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        RefreshBoostState();
    }

    private void RefreshBoostState()
    {
        var active = _boost.IsActive;
        StatusText.Text = active ? "Boost ativo" : "Modo padrão";
        StatusDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(active ? "#F04444" : "#777780"));
        BoostTitle.Text = active ? "Desempenho priorizado" : "Pronto para acelerar";
        BoostSubtitle.Text = active ? "O estado original está protegido. Desative para restaurá-lo." : "Ative ajustes seguros e reversíveis para jogar.";
        BoostButton.Content = active ? "DESATIVAR E RESTAURAR" : "ATIVAR BOOST";
        PowerPlanCheck.IsEnabled = !active;
        if (active) BeginStoryboard((System.Windows.Media.Animation.Storyboard)FindResource("PulseStoryboard"));
        else BoostGlow.Opacity = 0.18;
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        ScanButton.IsEnabled = false; CleanupText.Text = "Analisando arquivos temporários antigos…";
        _scan = await _cleanup.ScanAsync();
        CleanupText.Text = $"{FormatBytes(_scan.Bytes)} em {_scan.Files.Count:N0} arquivos podem ser removidos.";
        CleanButton.IsEnabled = _scan.Files.Count > 0; ScanButton.IsEnabled = true;
    }

    private async void CleanButton_Click(object sender, RoutedEventArgs e)
    {
        if (_scan is null) return;
        if (MessageBox.Show($"Remover {_scan.Files.Count:N0} arquivos temporários com mais de 7 dias?", "Confirmar limpeza", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        CleanButton.IsEnabled = false;
        var result = await _cleanup.CleanAsync(_scan);
        CleanupText.Text = $"{FormatBytes(result.BytesFreed)} liberados em {result.FilesDeleted:N0} arquivos.";
        FooterStatus.Text = "Limpeza segura concluída."; _scan = null;
    }

    private void SuggestionsButton_Click(object sender, RoutedEventArgs e)
    {
        var apps = _advisor.FindSuggestions();
        AppsText.Text = apps.Count == 0
            ? "Nenhum aplicativo pesado com janela aberta foi encontrado."
            : string.Join("  •  ", apps.Take(4).Select(p => $"{p.Name} ({p.MemoryMb:0} MB)"));
        FooterStatus.Text = "Revisão concluída. Feche somente apps com trabalho salvo.";
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose || !_boost.IsActive) return;
        e.Cancel = true;
        FooterStatus.Text = "Restaurando configurações antes de sair…";
        var result = await _boost.RestoreAsync();
        if (!result.Success && MessageBox.Show("Não foi possível restaurar automaticamente. Deseja sair mesmo assim?", "NexusBoost", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        _allowClose = true; Close();
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double size = bytes; var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return $"{size:0.##} {units[unit]}";
    }
}

