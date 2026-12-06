using Microsoft.Win32;
using System.Text.RegularExpressions;

namespace NexusBoost.Services;

public sealed class GameLibraryService
{
    private static readonly string[] IgnoredNames = ["unins", "uninstall", "crash", "report", "launcher", "setup", "install", "benchmark", "redistributable", "unitycrashhandler"];

    public Task<IReadOnlyList<GameExecutable>> ScanAsync() => Task.Run<IReadOnlyList<GameExecutable>>(() =>
    {
        var roots = FindLibraryRoots().Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var games = new Dictionary<string, GameExecutable>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            foreach (var path in EnumerateExecutables(root))
            {
                try
                {
                    var name = Path.GetFileNameWithoutExtension(path);
                    if (IgnoredNames.Any(item => name.Contains(item, StringComparison.OrdinalIgnoreCase))) continue;
                    if (new FileInfo(path).Length < 1024 * 1024) continue;
                    games[path] = new(name, path);
                    if (games.Count >= 600) break;
                }
                catch { }
            }
        }
        return games.Values.OrderBy(game => game.Name).ToArray();
    });

    private static IEnumerable<string> FindLibraryRoots()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        yield return Path.Combine(programFilesX86, "Steam", "steamapps", "common");
        yield return Path.Combine(programFiles, "Steam", "steamapps", "common");
        yield return Path.Combine(programFiles, "Epic Games");
        yield return Path.Combine(programFiles, "Riot Games");
        yield return Path.Combine(programFiles, "GOG Galaxy", "Games");
        foreach (var drive in DriveInfo.GetDrives().Where(drive => drive.IsReady))
        {
            yield return Path.Combine(drive.RootDirectory.FullName, "XboxGames");
            yield return Path.Combine(drive.RootDirectory.FullName, "Games");
        }
        var steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath")?.ToString();
        if (!string.IsNullOrWhiteSpace(steam))
        {
            yield return Path.Combine(steam, "steamapps", "common");
            var libraries = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(libraries))
                foreach (Match match in Regex.Matches(File.ReadAllText(libraries), "\\\"path\\\"\\s+\\\"(?<path>[^\\\"]+)\\\""))
                    yield return Path.Combine(match.Groups["path"].Value.Replace("\\\\", "\\"), "steamapps", "common");
        }
    }

    private static IEnumerable<string> EnumerateExecutables(string root)
    {
        var pending = new Stack<(string Path, int Depth)>();
        pending.Push((root, 0));
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            string[] files;
            try { files = Directory.GetFiles(current.Path, "*.exe"); } catch { continue; }
            foreach (var file in files) yield return file;
            if (current.Depth >= 5) continue;
            string[] directories;
            try { directories = Directory.GetDirectories(current.Path); } catch { continue; }
            foreach (var directory in directories) pending.Push((directory, current.Depth + 1));
        }
    }
}

public sealed record GameExecutable(string Name, string Path);
