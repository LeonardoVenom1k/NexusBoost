namespace NexusBoost.Models;

public sealed record SystemSnapshot(
    string? OriginalPowerScheme,
    DateTime ActivatedAt,
    IReadOnlyList<RegistryValueSnapshot> RegistryValues,
    ProcessPrioritySnapshot? ProcessPriority,
    string? AdminSnapshotPath,
    bool TimerResolutionRaised);

public sealed record RegistryValueSnapshot(string KeyPath, string ValueName, bool Existed, object? Value, Microsoft.Win32.RegistryValueKind ValueKind);

public sealed record ProcessPrioritySnapshot(int ProcessId, string Name, System.Diagnostics.ProcessPriorityClass PriorityClass);

public sealed record BoostOptions(bool UseHighPerformancePlan, bool EnableGameMode, bool DisableGameCapture, bool ExtremeMode, int? GameProcessId);

public sealed record OptimizationResult(bool Success, string Message, int AffectedItems = 0);

