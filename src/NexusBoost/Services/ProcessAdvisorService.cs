using System.Diagnostics;

namespace NexusBoost.Services;

public sealed class ProcessAdvisorService
{
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "winlogon", "csrss", "services", "lsass", "svchost", "system", "registry", "NexusBoost"
    };

    public IReadOnlyList<ProcessSuggestion> FindSuggestions()
    {
        return Process.GetProcesses()
            .Where(p => !Protected.Contains(p.ProcessName))
            .Select(TryMap)
            .Where(p => p is not null)
            .Cast<ProcessSuggestion>()
            .OrderByDescending(p => p.MemoryMb)
            .Take(8)
            .ToList();
    }

    private static ProcessSuggestion? TryMap(Process process)
    {
        try
        {
            if (process.MainWindowHandle == IntPtr.Zero || process.WorkingSet64 < 80 * 1024 * 1024) return null;
            return new ProcessSuggestion(process.Id, process.ProcessName, process.WorkingSet64 / 1024d / 1024d, false);
        }
        catch { return null; }
        finally { process.Dispose(); }
    }
}

public sealed record ProcessSuggestion(int Id, string Name, double MemoryMb, bool Selected);

