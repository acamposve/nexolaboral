namespace NexoLaboral.Platform.Api.Contracts;

public sealed record EntitlementDecision(
    string CapabilityKey,
    bool Allowed,
    string Reason,
    string Source);

public sealed record EvaluateEntitlementsResponse(
    Guid TenantId,
    string AppKey,
    DateTimeOffset EvaluatedAt,
    IReadOnlyList<EntitlementDecision> Decisions);
