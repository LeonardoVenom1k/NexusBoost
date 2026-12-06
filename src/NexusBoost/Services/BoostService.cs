using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using NexusBoost.Models;

namespace NexusBoost.Services;

public sealed partial class BoostService
{
    private const string HighPerformanceScheme = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    private readonly AdminOptimizationService _adminOptimization = new();
    private SystemSnapshot? _snapshot;

    public bool IsActive => _snapshot is not null;
    public DateTime? ActivatedAt => _snapshot?.ActivatedAt;

    private static readonly RegistryChange[] GameModeValues =
    [
        new(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, RegistryValueKind.DWord),
        new(@"Software\Microsoft\GameBar", "AllowAutoGameMode", 1, RegistryValueKind.DWord)
    ];
    private static readonly RegistryChange[] CaptureValues =
    [
        new(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, RegistryValueKind.DWord),
        new(@"System\GameConfigStore", "GameDVR_Enabled", 0, RegistryValueKind.DWord)
    ];
    private static readonly RegistryChange[] LowLatencyValues =
    [
        new(@"Control Panel\Mouse", "MouseSpeed", "0", RegistryValueKind.String),
        new(@"Control Panel\Mouse", "MouseThreshold1", "0", RegistryValueKind.String),
        new(@"Control Panel\Mouse", "MouseThreshold2", "0", RegistryValueKind.String)
    ];
    private static readonly RegistryChange[] ExtremeValues =
    [
        new(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0, RegistryValueKind.DWord),
        new(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 2, RegistryValueKind.DWord),
        new(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0, RegistryValueKind.DWord),
        new(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", RegistryValueKind.String),
        new(@"Control Panel\Desktop", "MenuShowDelay", "0", RegistryValueKind.String),
        new(@"Control Panel\Desktop", "DragFullWindows", "0", RegistryValueKind.String)
    ];

    public async Task<OptimizationResult> ActivateAsync(BoostOptions options)
    {
        if (IsActive) return new(true, "O modo Boost já está ativo.");

        try
        {
            var scheme = options.UseHighPerformancePlan && !options.ExtremeMode ? await GetActivePowerSchemeAsync() : null;
            var registryValues = new List<RegistryValueSnapshot>();
            var processPriorities = new List<ProcessPrioritySnapshot>();
            _snapshot = new SystemSnapshot(scheme, DateTime.Now, registryValues, processPriorities, null, false);
            if (options.UseHighPerformancePlan && !options.ExtremeMode)
                await RunPowerCfgAsync($"/setactive {HighPerformanceScheme}");

            if (options.EnableGameMode) ApplyRegistryValues(GameModeValues, registryValues);
            if (options.DisableGameCapture) ApplyRegistryValues(CaptureValues, registryValues);
            if (options.ReduceInputLag) ApplyRegistryValues(LowLatencyValues, registryValues);
            if (options.ExtremeMode) ApplyRegistryValues(ExtremeValues, registryValues);
            var adminSnapshotPath = options.ExtremeMode ? await _adminOptimization.ApplyElevatedAsync() : null;
            var timerResolutionRaised = (options.ExtremeMode || options.ReduceInputLag) && timeBeginPeriod(1) == 0;
            _snapshot = new SystemSnapshot(scheme, DateTime.Now, registryValues, processPriorities, adminSnapshotPath, timerResolutionRaised);
            UpdateGamePriorities(options.GameProcessIds);

            var count = (scheme is null ? 0 : 1) + registryValues.Count + processPriorities.Count + (adminSnapshotPath is null ? 0 : 9) + (timerResolutionRaised ? 1 : 0);
            return new(true, $"Boost ativado com {count} otimizações reversíveis.", count);
        }
        catch (Exception ex)
        {
            if (_snapshot is not null) await RestoreAsync();
            return new(false, $"Não foi possível ativar: {ex.Message}");
        }
    }

    public async Task<OptimizationResult> RestoreAsync()
    {
        if (_snapshot is null) return new(true, "O computador já está no modo padrão.");

        try
        {
            if (!string.IsNullOrWhiteSpace(_snapshot.OriginalPowerScheme))
                await RunPowerCfgAsync($"/setactive {_snapshot.OriginalPowerScheme}");

            if (!string.IsNullOrWhiteSpace(_snapshot.AdminSnapshotPath))
                await _adminOptimization.RestoreElevatedAsync(_snapshot.AdminSnapshotPath);

            foreach (var value in _snapshot.RegistryValues.AsEnumerable().Reverse())
                RestoreRegistryValue(value);
            foreach (var priority in _snapshot.ProcessPriorities) RestoreProcessPriority(priority);
            if (_snapshot.TimerResolutionRaised) timeEndPeriod(1);

            _snapshot = null;
            return new(true, "Configurações originais restauradas.");
        }
        catch (Exception ex)
        {
            return new(false, $"A restauração falhou: {ex.Message}");
        }
    }

    private static void ApplyRegistryValues(IEnumerable<RegistryChange> values, List<RegistryValueSnapshot> snapshots)
    {
        foreach (var change in values)
        {
            using var key = Registry.CurrentUser.CreateSubKey(change.KeyPath, true) ?? throw new InvalidOperationException($"Não foi possível acessar {change.KeyPath}.");
            var names = key.GetValueNames();
            var existed = names.Contains(change.ValueName, StringComparer.OrdinalIgnoreCase);
            var previous = existed ? key.GetValue(change.ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) : null;
            var kind = existed ? key.GetValueKind(change.ValueName) : change.ValueKind;
            snapshots.Add(new(change.KeyPath, change.ValueName, existed, previous, kind));
            key.SetValue(change.ValueName, change.Value, change.ValueKind);
        }
    }

    private static void RestoreRegistryValue(RegistryValueSnapshot snapshot)
    {
        using var key = Registry.CurrentUser.CreateSubKey(snapshot.KeyPath, true);
        if (key is null) return;
        if (snapshot.Existed && snapshot.Value is not null) key.SetValue(snapshot.ValueName, snapshot.Value, snapshot.ValueKind);
        else key.DeleteValue(snapshot.ValueName, false);
    }

    private static ProcessPrioritySnapshot ApplyProcessPriority(int processId)
    {
        using var process = Process.GetProcessById(processId);
        var previous = process.PriorityClass;
        process.PriorityClass = ProcessPriorityClass.High;
        return new(process.Id, process.ProcessName, previous);
    }

    public void UpdateGamePriorities(IEnumerable<int> processIds)
    {
        if (_snapshot is null) return;
        var known = _snapshot.ProcessPriorities.Select(item => item.ProcessId).ToHashSet();
        foreach (var processId in processIds.Where(id => !known.Contains(id)))
        {
            try
            {
                var priority = ApplyProcessPriority(processId);
                if (_snapshot.ProcessPriorities is List<ProcessPrioritySnapshot> list) list.Add(priority);
            }
            catch { }
        }
    }

    private static void RestoreProcessPriority(ProcessPrioritySnapshot? snapshot)
    {
        if (snapshot is null) return;
        try
        {
            using var process = Process.GetProcessById(snapshot.ProcessId);
            if (process.ProcessName.Equals(snapshot.Name, StringComparison.OrdinalIgnoreCase))
                process.PriorityClass = snapshot.PriorityClass;
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
    }

    private static async Task<string?> GetActivePowerSchemeAsync()
    {
        var output = await RunPowerCfgAsync("/getactivescheme");
        return PowerGuidRegex().Match(output) is { Success: true } match ? match.Value : null;
    }

    private static async Task<string> RunPowerCfgAsync(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("powercfg", arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        }) ?? throw new InvalidOperationException("O utilitário de energia do Windows não respondeu.");

        var output = await process.StandardOutput.ReadToEndAsync();
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? "Acesso negado ao plano de energia." : error.Trim());
        return output;
    }

    [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex PowerGuidRegex();

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint period);

    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint period);

    private sealed record RegistryChange(string KeyPath, string ValueName, object Value, RegistryValueKind ValueKind);
}

