using System.Diagnostics;
using Microsoft.Win32;

namespace NexusBoost.Services;

public sealed class SystemDiagnosticService
{
    public async Task<SystemDiagnosticReport> AnalyzeAsync(PcInformation pc, SystemMetrics metrics)
    {
        var findings = new List<DiagnosticFinding>();
        var powerPlan = await ReadPowerPlanAsync();
        findings.Add(new("Plano de energia", powerPlan, powerPlan.Contains("alto", StringComparison.OrdinalIgnoreCase) || powerPlan.Contains("máximo", StringComparison.OrdinalIgnoreCase) ? DiagnosticLevel.Good : DiagnosticLevel.Info));

        var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
        var freePercent = drive.TotalSize == 0 ? 0 : drive.AvailableFreeSpace * 100d / drive.TotalSize;
        findings.Add(new("Espaço livre", $"{freePercent:0}% no disco do sistema", freePercent < 10 ? DiagnosticLevel.Warning : DiagnosticLevel.Good));
        findings.Add(new("Memória instalada", $"{pc.InstalledMemoryGb:0.#} GB", pc.InstalledMemoryGb < 16 ? DiagnosticLevel.Info : DiagnosticLevel.Good));
        var thermalAvailable = metrics.CpuTemperature.HasValue || metrics.GpuTemperature.HasValue;
        findings.Add(new("Sensores térmicos", thermalAvailable ? "Leitura disponível" : "Não expostos pelo hardware/driver", thermalAvailable ? DiagnosticLevel.Good : DiagnosticLevel.Info));

        var startupCount = CountStartupEntries();
        findings.Add(new("Inicialização", $"{startupCount} item(ns) configurado(s)", startupCount > 12 ? DiagnosticLevel.Warning : DiagnosticLevel.Good));

        using var graphics = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers");
        var hags = graphics?.GetValue("HwSchMode") as int?;
        findings.Add(new("HAGS", hags == 2 ? "Ativado" : hags == 1 ? "Desativado" : "Controlado pelo Windows/driver", DiagnosticLevel.Info));

        var warnings = findings.Count(f => f.Level == DiagnosticLevel.Warning);
        var summary = warnings == 0 ? "Sistema sem alertas críticos para jogos." : $"{warnings} ponto(s) merecem atenção antes de jogar.";
        return new(summary, findings);
    }

    private static int CountStartupEntries()
    {
        var total = 0;
        foreach (var (hive, path) in new[]
        {
            (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run"),
            (Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run"),
            (Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run")
        })
        {
            try { using var key = hive.OpenSubKey(path); total += key?.ValueCount ?? 0; } catch { }
        }
        return total;
    }

    private static async Task<string> ReadPowerPlanAsync()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("powercfg", "/getactivescheme")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            });
            if (process is null) return "Não identificado";
            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            var open = output.LastIndexOf('(');
            var close = output.LastIndexOf(')');
            return open >= 0 && close > open ? output[(open + 1)..close] : "Plano ativo identificado";
        }
        catch { return "Não identificado"; }
    }
}

public sealed record SystemDiagnosticReport(string Summary, IReadOnlyList<DiagnosticFinding> Findings)
{
    public string Details => string.Join("\n", Findings.Select(f => $"{(f.Level == DiagnosticLevel.Warning ? "Atenção" : "OK")} — {f.Name}: {f.Value}"));
}

public sealed record DiagnosticFinding(string Name, string Value, DiagnosticLevel Level);
public enum DiagnosticLevel { Good, Info, Warning }
