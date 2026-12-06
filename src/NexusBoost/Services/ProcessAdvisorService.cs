using System.Diagnostics;

namespace NexusBoost.Services;

public sealed class ProcessAdvisorService
{
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "winlogon", "csrss", "services", "lsass", "svchost", "system", "registry", "NexusBoost"
    };
    private static readonly string[] GamePathMarkers = [@"\steamapps\common\", @"\Epic Games\", @"\Riot Games\", @"\XboxGames\", @"\GOG Games\", @"\WindowsApps\"];
    private static readonly HashSet<string> KnownGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "cs2", "valorant-win64-shipping", "league of legends", "wotblitz", "worldoftanks", "fortniteclient-win64-shipping", "gta5", "rdr2", "overwatch", "cod", "eldenring", "cyberpunk2077", "minecraft"
    };

    public IReadOnlyList<ProcessSuggestion> FindSuggestions()
    {
        return Process.GetProcesses()
            .Where(p => !IsProtected(p.ProcessName))
            .Select(p => TryMap(p))
            .Where(p => p is not null)
            .Cast<ProcessSuggestion>()
            .OrderByDescending(p => p.MemoryMb)
            .Take(8)
            .ToList();
    }

    public async Task<IReadOnlyList<ClosedApplication>> CloseSelectedAsync(IEnumerable<ProcessSuggestion> selected, IEnumerable<string> protectedNames)
    {
        var protectedSet = new HashSet<string>(Protected.Concat(protectedNames), StringComparer.OrdinalIgnoreCase);
        var closed = new List<ClosedApplication>();
        foreach (var item in selected.Where(p => !protectedSet.Contains(p.Name)))
        {
            try
            {
                using var process = Process.GetProcessById(item.Id);
                var executable = process.MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(executable) || process.MainWindowHandle == IntPtr.Zero || !process.CloseMainWindow()) continue;
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                try { await process.WaitForExitAsync(timeout.Token); } catch (OperationCanceledException) { continue; }
                closed.Add(new(item.Name, executable));
            }
            catch { }
        }
        return closed;
    }

    public void Reopen(IEnumerable<ClosedApplication> applications)
    {
        foreach (var app in applications)
            try { if (File.Exists(app.ExecutablePath)) Process.Start(new ProcessStartInfo(app.ExecutablePath) { UseShellExecute = true }); } catch { }
    }

    public IReadOnlyList<ProcessSuggestion> FindRunningGames(IReadOnlyCollection<string>? selectedExecutables = null)
    {
        return Process.GetProcesses()
            .Where(p => !IsProtected(p.ProcessName))
            .Select(p => TryMapGame(p, selectedExecutables))
            .Where(p => p is not null)
            .Cast<ProcessSuggestion>()
            .OrderBy(p => p.Name)
            .Take(40)
            .ToList();
    }

    private static ProcessSuggestion? TryMapGame(Process process, IReadOnlyCollection<string>? selectedExecutables)
    {
        try
        {
            if (process.MainWindowHandle == IntPtr.Zero || process.WorkingSet64 < 120 * 1024 * 1024) return null;
            var path = process.MainModule?.FileName ?? string.Empty;
            var selected = selectedExecutables is { Count: > 0 } && selectedExecutables.Contains(path, StringComparer.OrdinalIgnoreCase);
            if (!selected && !KnownGames.Contains(process.ProcessName) && !GamePathMarkers.Any(marker => path.Contains(marker, StringComparison.OrdinalIgnoreCase))) return null;
            return new ProcessSuggestion(process.Id, process.ProcessName, process.WorkingSet64 / 1024d / 1024d, false, path);
        }
        catch { return null; }
        finally { process.Dispose(); }
    }

    private static ProcessSuggestion? TryMap(Process process, long minimumBytes = 80 * 1024 * 1024)
    {
        try
        {
            if (process.MainWindowHandle == IntPtr.Zero || process.WorkingSet64 < minimumBytes) return null;
            return new ProcessSuggestion(process.Id, process.ProcessName, process.WorkingSet64 / 1024d / 1024d, false);
        }
        catch { return null; }
        finally { process.Dispose(); }
    }

    private static bool IsProtected(string name) => Protected.Contains(name) || name.StartsWith("NexusBoost", StringComparison.OrdinalIgnoreCase);
}

public sealed record ProcessSuggestion(int Id, string Name, double MemoryMb, bool Selected, string ExecutablePath = "")
{
    public string DisplayName => $"{Name}  •  {MemoryMb:0} MB";
}

public sealed record ClosedApplication(string Name, string ExecutablePath);

