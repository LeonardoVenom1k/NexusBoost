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
    public IReadOnlyList<string> VerifiedChanges { get; private set; } = [];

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
            var scheme = (options.UseHighPerformancePlan || options.ExtremeMode) ? await GetActivePowerSchemeAsync() : null;
            string? createdScheme = null;
            var registryValues = new List<RegistryValueSnapshot>();
            var processPriorities = new List<ProcessPrioritySnapshot>();
            var verified = new List<string>();
            _snapshot = new SystemSnapshot(scheme, null, DateTime.Now, registryValues, processPriorities, null, false);
            if (options.UseHighPerformancePlan && !options.ExtremeMode)
            {
                createdScheme = await ActivatePowerSchemeAsync(HighPerformanceScheme);
                _snapshot = _snapshot with { CreatedPowerScheme = createdScheme };
                verified.Add("Plano de alto desempenho");
            }

            if (options.EnableGameMode) verified.AddRange(ApplyRegistryValues(GameModeValues, registryValues, "Modo de Jogo"));
            if (options.DisableGameCapture) verified.AddRange(ApplyRegistryValues(CaptureValues, registryValues, "Captura em segundo plano"));
            if (options.ReduceInputLag) verified.AddRange(ApplyRegistryValues(LowLatencyValues, registryValues, "Aceleração do mouse"));
            if (options.ExtremeMode) verified.AddRange(ApplyRegistryValues(ExtremeValues, registryValues, "Efeitos visuais"));
            var adminSnapshotPath = options.ExtremeMode ? await _adminOptimization.ApplyElevatedAsync() : null;
            _snapshot = _snapshot with { AdminSnapshotPath = adminSnapshotPath };
            if (adminSnapshotPath is not null) verified.AddRange(await _adminOptimization.VerifyAppliedAsync(adminSnapshotPath));
            var timerResolutionRaised = (options.ExtremeMode || options.ReduceInputLag) && timeBeginPeriod(1) == 0;
            _snapshot = _snapshot with { TimerResolutionRaised = timerResolutionRaised };
            if (timerResolutionRaised) verified.Add("Temporizador de 1 ms");
            _snapshot = new SystemSnapshot(scheme, createdScheme, DateTime.Now, registryValues, processPriorities, adminSnapshotPath, timerResolutionRaised);
            UpdateGamePriorities(options.GameProcessIds);
            if (processPriorities.Count > 0) verified.Add($"Prioridade alta em {processPriorities.Count} jogo(s)");

            VerifiedChanges = verified.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var count = VerifiedChanges.Count;
            if (count == 0) throw new InvalidOperationException("nenhuma otimização pôde ser confirmada pelo Windows.");
            return new(true, $"Boost ativo: {count} ajuste(s) confirmado(s) pelo Windows.", count, VerifiedChanges);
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
        var current = _snapshot;
        var failures = new List<string>();
        var powerRestored = string.IsNullOrWhiteSpace(current.OriginalPowerScheme);
        var createdRemoved = string.IsNullOrWhiteSpace(current.CreatedPowerScheme);
        var adminRestored = string.IsNullOrWhiteSpace(current.AdminSnapshotPath);
        var remainingRegistry = new List<RegistryValueSnapshot>();

        if (!powerRestored)
        {
            try { await RunPowerCfgAsync($"/setactive {current.OriginalPowerScheme}"); powerRestored = true; }
            catch (Exception ex) { failures.Add($"plano de energia: {ex.Message}"); }
        }
        if (powerRestored && !createdRemoved)
        {
            try { await RunPowerCfgAsync($"/delete {current.CreatedPowerScheme}"); createdRemoved = true; }
            catch (Exception ex) { failures.Add($"plano temporário: {ex.Message}"); }
        }
        if (!adminRestored)
        {
            try { await _adminOptimization.RestoreElevatedAsync(current.AdminSnapshotPath!); adminRestored = true; }
            catch (Exception ex) { failures.Add($"ajustes administrativos: {ex.Message}"); }
        }
        foreach (var value in current.RegistryValues.AsEnumerable().Reverse())
        {
            try { RestoreRegistryValue(value); }
            catch (Exception ex) { remainingRegistry.Add(value); failures.Add($"{value.ValueName}: {ex.Message}"); }
        }
        foreach (var priority in current.ProcessPriorities) RestoreProcessPriority(priority);
        if (current.TimerResolutionRaised) timeEndPeriod(1);

        if (failures.Count == 0)
        {
            _snapshot = null;
            VerifiedChanges = [];
            return new(true, "Configurações originais restauradas e confirmadas.");
        }

        _snapshot = current with
        {
            OriginalPowerScheme = powerRestored ? null : current.OriginalPowerScheme,
            CreatedPowerScheme = createdRemoved ? null : current.CreatedPowerScheme,
            AdminSnapshotPath = adminRestored ? null : current.AdminSnapshotPath,
            RegistryValues = remainingRegistry,
            ProcessPriorities = [],
            TimerResolutionRaised = false
        };
        return new(false, "Restauração parcial. Tente novamente: " + string.Join(" | ", failures));
    }

    private static IReadOnlyList<string> ApplyRegistryValues(IEnumerable<RegistryChange> values, List<RegistryValueSnapshot> snapshots, string label)
    {
        var applied = new List<string>();
        foreach (var change in values)
        {
            using var key = Registry.CurrentUser.CreateSubKey(change.KeyPath, true) ?? throw new InvalidOperationException($"Não foi possível acessar {change.KeyPath}.");
            var names = key.GetValueNames();
            var existed = names.Contains(change.ValueName, StringComparer.OrdinalIgnoreCase);
            var previous = existed ? key.GetValue(change.ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) : null;
            var kind = existed ? key.GetValueKind(change.ValueName) : change.ValueKind;
            snapshots.Add(new(change.KeyPath, change.ValueName, existed, previous, kind));
            key.SetValue(change.ValueName, change.Value, change.ValueKind);
            key.Flush();
            var current = key.GetValue(change.ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (!ValuesEqual(current, change.Value)) throw new InvalidOperationException($"O Windows não confirmou {change.ValueName}.");
            applied.Add($"{label}: {change.ValueName}");
        }
        return applied;
    }

    private static bool ValuesEqual(object? current, object expected)
        => current is not null && string.Equals(Convert.ToString(current), Convert.ToString(expected), StringComparison.OrdinalIgnoreCase);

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
        process.Refresh();
        if (process.PriorityClass != ProcessPriorityClass.High) throw new InvalidOperationException($"Prioridade de {process.ProcessName} não foi confirmada.");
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

    private static async Task<string?> ActivatePowerSchemeAsync(string scheme)
    {
        try
        {
            await RunPowerCfgAsync($"/setactive {scheme}");
            await EnsurePowerSchemeActiveAsync(scheme);
            return null;
        }
        catch
        {
            var output = await RunPowerCfgAsync($"/duplicatescheme {scheme}");
            var created = PowerGuidRegex().Match(output) is { Success: true } match ? match.Value : null;
            if (string.IsNullOrWhiteSpace(created)) throw new InvalidOperationException("Não foi possível criar o plano de alto desempenho.");
            await RunPowerCfgAsync($"/setactive {created}");
            await EnsurePowerSchemeActiveAsync(created);
            return created;
        }
    }

    private static async Task EnsurePowerSchemeActiveAsync(string expected)
    {
        var active = await GetActivePowerSchemeAsync();
        if (!string.Equals(active, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("O Windows não confirmou o plano de energia solicitado.");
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

