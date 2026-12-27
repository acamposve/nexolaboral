namespace NexoLaboral.Platform.Api.Security;

public sealed class OperatorTokenOptions
{
    public string? Secret { get; set; }

    public int ClockSkewSeconds { get; set; } = 60;

    public int MaxLifetimeSeconds { get; set; } = 900;
}
