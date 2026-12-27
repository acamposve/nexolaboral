namespace NexoLaboral.Platform.Api.Contracts;

public sealed record HealthResponse(string Status, string Service);

public sealed record ReadinessResponse(
    string Status,
    bool DatabaseAvailable,
    bool SchemaReady,
    string Service);
