namespace NexusBoost.Models;

public sealed record SystemSnapshot(
    string? OriginalPowerScheme,
    DateTime ActivatedAt,
    IReadOnlyList<SuspendedProcess> SuspendedProcesses);

public sealed record SuspendedProcess(int ProcessId, string Name);

public sealed record OptimizationResult(bool Success, string Message, int AffectedItems = 0);

