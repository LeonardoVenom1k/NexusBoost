using System.Diagnostics;
using System.Reflection;

namespace NexusBoost.Services;

public sealed class FpsMonitorService : IDisposable
{
    private readonly object _sync = new();
    private Process? _capture;
    private int? _processId;
    private double? _fps;

    public double? CurrentFps { get { lock (_sync) return _fps; } }

    public void Monitor(int? processId)
    {
        if (processId == _processId && _capture is { HasExited: false }) return;
        Stop();
        if (processId is null) return;
        _processId = processId;
        try
        {
            var executable = ExtractPresentMon();
            _capture = Process.Start(new ProcessStartInfo(executable,
                $"--process_id {processId.Value} --output_stdout --no_console_stats --terminate_on_proc_exit --v1_metrics --session_name NexusBoost-{Environment.ProcessId}")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (_capture is null) return;
            _ = ReadOutputAsync(_capture);
            _ = _capture.StandardError.ReadToEndAsync();
        }
        catch { Stop(); }
    }

    private async Task ReadOutputAsync(Process capture)
    {
        var headerSeen = false;
        var frameCount = 0;
        var interval = Stopwatch.StartNew();
        try
        {
            while (!capture.HasExited)
            {
                var line = await capture.StandardOutput.ReadLineAsync();
                if (line is null) break;
                if (!headerSeen)
                {
                    headerSeen = line.Contains("Application", StringComparison.OrdinalIgnoreCase) && line.Contains("ProcessID", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (line.Count(character => character == ',') < 5) continue;
                frameCount++;
                if (interval.Elapsed.TotalSeconds < 1) continue;
                var fps = Math.Clamp(frameCount / interval.Elapsed.TotalSeconds, 1, 1000);
                lock (_sync) _fps = fps;
                frameCount = 0;
                interval.Restart();
            }
        }
        catch { }
        finally { if (ReferenceEquals(_capture, capture)) lock (_sync) _fps = null; }
    }

    private static string ExtractPresentMon()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusBoost", "Runtime");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "PresentMon-2.6.1-x64.exe");
        if (File.Exists(path) && new FileInfo(path).Length == 980320) return path;
        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("NexusBoost.ThirdParty.PresentMon.exe")
            ?? throw new InvalidOperationException("Capturador de FPS não encontrado.");
        using var file = File.Create(path);
        resource.CopyTo(file);
        return path;
    }

    private void Stop()
    {
        var capture = _capture;
        _capture = null;
        _processId = null;
        lock (_sync) _fps = null;
        try { if (capture is { HasExited: false }) capture.Kill(true); } catch { }
        capture?.Dispose();
    }

    public void Dispose() => Stop();
}
