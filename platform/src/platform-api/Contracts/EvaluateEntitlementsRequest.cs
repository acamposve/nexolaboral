namespace NexoLaboral.Platform.Api.Contracts;

public sealed record EvaluateEntitlementsRequest(IReadOnlyList<string>? Capabilities);
