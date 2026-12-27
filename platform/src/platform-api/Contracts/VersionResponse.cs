namespace NexoLaboral.Platform.Api.Contracts;

public sealed record VersionResponse(
    string Service,
    string Version,
    string Commit,
    string Environment);
