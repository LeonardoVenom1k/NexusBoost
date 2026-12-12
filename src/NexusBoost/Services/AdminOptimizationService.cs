using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace NexusBoost.Services;

public sealed class AdminOptimizationService
{
    private const string UltimatePerformanceScheme = "e9a42b02-d5df-448d-aa00-03f14749eb61";
    private static readonly AdminRegistryChange[] Changes =
    [
        new(@"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", "1", RegistryValueKind.DWord),
        new(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", "4294967295", RegistryValueKind.DWord),
        new(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", "0", RegistryValueKind.DWord),
        new(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "GPU Priority", "8", RegistryValueKind.DWord),
        new(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Priority", "6", RegistryValueKind.DWord),
        new(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Scheduling Category", "High", RegistryValueKind.String),
        new(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "SFIO Priority", "High", RegistryValueKind.String)
    ];
    private static readonly string[] ServicesToPause = ["SysMain", "WSearch"];

    public async Task<string> ApplyElevatedAsync()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusBoost", "Snapshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"extreme-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
        await RunElevatedAsync("--admin-apply", path);
        if (!File.Exists(path)) throw new InvalidOperationException("O Windows não confirmou a aplicação do Modo Extremo.");
        return path;
    }

    public async Task RestoreElevatedAsync(string snapshotPath)
    {
        await RunElevatedAsync("--admin-restore", snapshotPath);
        if (File.Exists(snapshotPath)) throw new InvalidOperationException("A restauração administrativa não foi concluída.");
    }

    public async Task<IReadOnlyList<string>> VerifyAppliedAsync(string snapshotPath)
    {
        var snapshot = JsonSerializer.Deserialize<AdminSnapshot>(await File.ReadAllTextAsync(snapshotPath))
            ?? throw new InvalidOperationException("Snapshot administrativo inválido.");
        var verified = new List<string>();
        foreach (var change in Changes)
        {
            using var key = Registry.LocalMachine.OpenSubKey(change.KeyPath, false);
            var current = key?.GetValue(change.ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            var expected = DeserializeValue(change.Value, change.ValueKind);
            if (!string.Equals(Convert.ToString(current), Convert.ToString(expected), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"O Windows não confirmou o ajuste administrativo {change.ValueName}.");
            verified.Add($"Sistema: {change.ValueName}");
        }

        foreach (var service in snapshot.Services.Where(item => item.WasRunning))
        {
            if (await IsServiceRunningAsync(service.Name))
                throw new InvalidOperationException($"O serviço {service.Name} continuou ativo.");
            verified.Add($"Serviço pausado: {service.Name}");
        }

        var activeScheme = await GetActivePowerSchemeAsync();
        var expectedScheme = snapshot.CreatedPowerScheme ?? UltimatePerformanceScheme;
        if (!string.Equals(activeScheme, expectedScheme, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("O plano Desempenho Máximo não permaneceu ativo.");
        verified.Add("Plano Desempenho Máximo");
        return verified;
    }

    public async Task ApplyAsAdministratorAsync(string snapshotPath)
    {
        EnsureAdministrator();
        var originalScheme = await GetActivePowerSchemeAsync();
        var snapshots = new List<AdminRegistrySnapshot>();
        var services = new List<ServiceSnapshot>();
        string? createdScheme = null;
        try
        {
            foreach (var change in Changes) ApplyRegistryChange(change, snapshots);
            foreach (var service in ServicesToPause)
            {
                var wasRunning = await IsServiceRunningAsync(service);
                services.Add(new(service, wasRunning));
                if (wasRunning) await RunAsync("sc.exe", $"stop {service}", allowFailure: true);
            }

            if (!await TryRunAsync("powercfg", $"/setactive {UltimatePerformanceScheme}"))
            {
                var output = await RunAsync("powercfg", $"/duplicatescheme {UltimatePerformanceScheme}");
                createdScheme = ExtractGuid(output) ?? throw new InvalidOperationException("Não foi possível criar o plano Desempenho Máximo.");
                await RunAsync("powercfg", $"/setactive {createdScheme}");
            }
            var snapshot = new AdminSnapshot(originalScheme, createdScheme, snapshots, services);
            await File.WriteAllTextAsync(snapshotPath, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            await RestoreCoreAsync(new(originalScheme, createdScheme, snapshots, services));
            throw;
        }
    }

    public async Task RestoreAsAdministratorAsync(string snapshotPath)
    {
        EnsureAdministrator();
        var snapshot = JsonSerializer.Deserialize<AdminSnapshot>(await File.ReadAllTextAsync(snapshotPath))
            ?? throw new InvalidOperationException("Snapshot administrativo inválido.");
        await RestoreCoreAsync(snapshot);
        File.Delete(snapshotPath);
    }

    private static async Task RestoreCoreAsync(AdminSnapshot snapshot)
    {
        if (!string.IsNullOrWhiteSpace(snapshot.OriginalPowerScheme))
            await RunAsync("powercfg", $"/setactive {snapshot.OriginalPowerScheme}", allowFailure: true);
        if (!string.IsNullOrWhiteSpace(snapshot.CreatedPowerScheme))
            await RunAsync("powercfg", $"/delete {snapshot.CreatedPowerScheme}", allowFailure: true);
        foreach (var value in snapshot.RegistryValues.AsEnumerable().Reverse()) RestoreRegistryValue(value);
        foreach (var service in snapshot.Services.Where(s => s.WasRunning))
            await RunAsync("sc.exe", $"start {service.Name}", allowFailure: true);
    }

    private static async Task RunElevatedAsync(string command, string snapshotPath)
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Executável não localizado.");
        try
        {
            using var process = Process.Start(new ProcessStartInfo(executable, $"{command} \"{snapshotPath}\"")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            }) ?? throw new InvalidOperationException("O Windows não iniciou a etapa administrativa.");
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new InvalidOperationException("A etapa administrativa falhou e foi cancelada com segurança.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException("A permissão de administrador foi cancelada.");
        }
    }

    private static void EnsureAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new UnauthorizedAccessException("Esta operação exige permissão de administrador.");
    }

    private static void ApplyRegistryChange(AdminRegistryChange change, List<AdminRegistrySnapshot> snapshots)
    {
        using var key = Registry.LocalMachine.CreateSubKey(change.KeyPath, true) ?? throw new InvalidOperationException($"Não foi possível acessar {change.KeyPath}.");
        var existed = key.GetValueNames().Contains(change.ValueName, StringComparer.OrdinalIgnoreCase);
        var previousKind = existed ? key.GetValueKind(change.ValueName) : change.ValueKind;
        var previous = existed ? SerializeValue(key.GetValue(change.ValueName), previousKind) : null;
        snapshots.Add(new(change.KeyPath, change.ValueName, existed, previous, previousKind));
        key.SetValue(change.ValueName, DeserializeValue(change.Value, change.ValueKind), change.ValueKind);
        key.Flush();
    }

    private static void RestoreRegistryValue(AdminRegistrySnapshot snapshot)
    {
        using var key = Registry.LocalMachine.CreateSubKey(snapshot.KeyPath, true);
        if (key is null) return;
        if (snapshot.Existed && snapshot.Value is not null)
            key.SetValue(snapshot.ValueName, DeserializeValue(snapshot.Value, snapshot.ValueKind), snapshot.ValueKind);
        else key.DeleteValue(snapshot.ValueName, false);
    }

    private static string? SerializeValue(object? value, RegistryValueKind kind) => value is null ? null : kind switch
    {
        RegistryValueKind.DWord => Convert.ToUInt32(value).ToString(),
        RegistryValueKind.QWord => Convert.ToUInt64(value).ToString(),
        _ => value.ToString()
    };

    private static object DeserializeValue(string value, RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.DWord => unchecked((int)uint.Parse(value)),
        RegistryValueKind.QWord => long.Parse(value),
        _ => value
    };

    private static async Task<bool> IsServiceRunningAsync(string name)
        => (await RunAsync("sc.exe", $"query {name}", allowFailure: true)).Contains("RUNNING", StringComparison.OrdinalIgnoreCase);

    private static async Task<string?> GetActivePowerSchemeAsync() => ExtractGuid(await RunAsync("powercfg", "/getactivescheme"));
    private static string? ExtractGuid(string text) => Regex.Match(text, "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}") is { Success: true } match ? match.Value : null;
    private static async Task<bool> TryRunAsync(string file, string args) { try { await RunAsync(file, args); return true; } catch { return false; } }

    private static async Task<string> RunAsync(string file, string args, bool allowFailure = false)
    {
        using var process = Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true })
            ?? throw new InvalidOperationException($"{file} não respondeu.");
        var output = await process.StandardOutput.ReadToEndAsync();
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (!allowFailure && process.ExitCode != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? $"{file} retornou erro {process.ExitCode}." : error.Trim());
        return output;
    }

    public sealed record AdminSnapshot(string? OriginalPowerScheme, string? CreatedPowerScheme, IReadOnlyList<AdminRegistrySnapshot> RegistryValues, IReadOnlyList<ServiceSnapshot> Services);
    public sealed record AdminRegistrySnapshot(string KeyPath, string ValueName, bool Existed, string? Value, RegistryValueKind ValueKind);
    public sealed record ServiceSnapshot(string Name, bool WasRunning);
    private sealed record AdminRegistryChange(string KeyPath, string ValueName, string Value, RegistryValueKind ValueKind);
}
