using System.Diagnostics;
using System.Text.RegularExpressions;
using NexusBoost.Models;

namespace NexusBoost.Services;

public sealed partial class BoostService
{
    private const string HighPerformanceScheme = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    private SystemSnapshot? _snapshot;

    public bool IsActive => _snapshot is not null;
    public DateTime? ActivatedAt => _snapshot?.ActivatedAt;

    public async Task<OptimizationResult> ActivateAsync(bool useHighPerformance)
    {
        if (IsActive) return new(true, "O modo Boost já está ativo.");

        try
        {
            var scheme = useHighPerformance ? await GetActivePowerSchemeAsync() : null;
            if (useHighPerformance)
                await RunPowerCfgAsync($"/setactive {HighPerformanceScheme}");

            _snapshot = new SystemSnapshot(scheme, DateTime.Now, []);
            return new(true, "Boost ativado. Seu estado anterior foi salvo.");
        }
        catch (Exception ex)
        {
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

            _snapshot = null;
            return new(true, "Configurações originais restauradas.");
        }
        catch (Exception ex)
        {
            return new(false, $"A restauração falhou: {ex.Message}");
        }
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
}

