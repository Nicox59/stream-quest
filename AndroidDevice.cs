namespace StreamQuest;

internal sealed record AndroidDevice(string Serial, string State, string? Model, string RawLine)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Model)
        ? $"{Serial} ({State})"
        : $"{Model.Replace('_', ' ')} · {Serial} ({State})";

    public bool IsReady => string.Equals(State, "device", StringComparison.OrdinalIgnoreCase);
}
