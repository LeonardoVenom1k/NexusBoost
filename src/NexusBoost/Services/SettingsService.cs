using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;

namespace NexusBoost.Services;

public sealed class SettingsService
{
    private const string StartupName = "NexusBoost";
    private readonly string _folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusBoost");
    private string SettingsPath => Path.Combine(_folder, "settings.json");

    public UserSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new();
            return JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(SettingsPath)) ?? new();
        }
        catch { return new(); }
    }

    public void Save(UserSettings settings)
    {
        Directory.CreateDirectory(_folder);
        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(SettingsPath, json);
    }

    public bool SetStartWithWindows(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (enabled) key.SetValue(StartupName, BuildStartupCommand());
            else key.DeleteValue(StartupName, false);
            return true;
        }
        catch { return false; }
    }

    private static string BuildStartupCommand()
    {
        var processPath = Environment.ProcessPath ?? throw new InvalidOperationException("Executável não localizado.");
        var assemblyPath = Environment.GetCommandLineArgs().FirstOrDefault();
        return Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase) && assemblyPath?.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) == true
            ? $"\"{processPath}\" \"{Path.GetFullPath(assemblyPath)}\""
            : $"\"{processPath}\"";
    }
}

public sealed class UserSettings
{
    public const string OfficialGitHubRepository = "LeonardoVenom1k/NexusBoost";
    public bool StartWithWindows { get; set; }
    public bool ReactivateBoostOnLaunch { get; set; }
    public bool AutomaticCleanup { get; set; }
    public int CleanupIntervalHours { get; set; } = 24;
    public bool UseAnimations { get; set; } = true;
    public bool UseHighPerformancePlan { get; set; } = true;
    public bool EnableGameMode { get; set; } = true;
    public bool DisableGameCapture { get; set; } = true;
    public bool ReduceInputLag { get; set; } = true;
    public bool NotificationSound { get; set; } = true;
    public bool GameOverlay { get; set; } = true;
    public bool ExtremeMode { get; set; }
    public bool AutomaticUpdates { get; set; } = true;
    public string GitHubRepository { get; set; } = OfficialGitHubRepository;
    public bool AutoDetectSelectedGame { get; set; }
    public bool ThermalProtection { get; set; } = true;
    public int MaximumTemperatureC { get; set; } = 92;
    public string OverlayHotkey { get; set; } = "F1";
    public string SelectedGameName { get; set; } = string.Empty;
    public List<string> SelectedGameExecutables { get; set; } = [];
    public List<string> ManuallyAddedGameExecutables { get; set; } = [];
    public bool GameExecutableSelectionInitialized { get; set; }
    public bool ManualOnlyGameSelectionMigrated { get; set; }
    public List<string> ProtectedProcesses { get; set; } = ["discord", "steam", "explorer"];
    public List<string> AutoCloseProcesses { get; set; } = [];
    public Dictionary<string, List<string>> GameProfiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTime? LastCleanupUtc { get; set; }
}
