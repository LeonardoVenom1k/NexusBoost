using System.Net.NetworkInformation;

namespace NexusBoost.Services;

public sealed class NetworkDiagnosticService
{
    public async Task<NetworkDiagnostic> TestAsync(string host = "1.1.1.1", int attempts = 6)
    {
        var times = new List<long>();
        using var ping = new Ping();
        for (var i = 0; i < attempts; i++)
        {
            try
            {
                var reply = await ping.SendPingAsync(host, 1500);
                if (reply.Status == IPStatus.Success) times.Add(reply.RoundtripTime);
            }
            catch { }
        }
        var loss = (attempts - times.Count) * 100d / attempts;
        var average = times.Count == 0 ? 0 : times.Average();
        var jitter = times.Count < 2 ? 0 : times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average();
        return new(host, average, jitter, loss, times.Count);
    }
}

public sealed record NetworkDiagnostic(string Host, double AverageMs, double JitterMs, double PacketLossPercent, int SuccessfulSamples);
