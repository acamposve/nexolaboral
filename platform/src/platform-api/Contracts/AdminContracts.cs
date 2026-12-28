using System.Text.Json;

namespace NexoLaboral.Platform.Api.Contracts;

public sealed record AdminAppDto(
    Guid Id,
    string Key,
    string Name,
    string Status);

public sealed record AdminTenantAppDto(
    Guid AppId,
    string AppKey,
    string AppName,
    string ExternalTenantRef,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record AdminTenantDto(
    Guid Id,
    string Name,
    string Status,
    string? PlanCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<AdminTenantAppDto> Apps);

public sealed record AdminPlanDto(
    string Code,
    string Name,
    string Status);

public sealed record AdminFeatureDefinitionDto(
    string Key,
    string AppKey,
    string Name,
    string? Description,
    bool DefaultEnabled);

public sealed record AdminTenantEntitlementDto(
    Guid TenantId,
    string CapabilityKey,
    string Status,
    DateTimeOffset EffectiveFrom,
    DateTimeOffset? ExpiresAt,
    string? Source,
    string? Reason);

public sealed record AdminTenantFeatureFlagDto(
    Guid TenantId,
    string FeatureKey,
    bool Enabled,
    DateTimeOffset EffectiveFrom,
    DateTimeOffset? ExpiresAt,
    string? Reason);

public sealed record AdminPlanEntitlementDto(
    string PlanCode,
    string CapabilityKey,
    bool Granted);

public sealed record AdminKillSwitchDto(
    string Key,
    bool Enabled,
    string? Reason,
    DateTimeOffset UpdatedAt);

public sealed record AdminTenantFeatureDto(
    string FeatureKey,
    string FeatureName,
    string AppKey,
    string AppName,
    bool DefaultEnabled,
    bool PlanEntitled,
    string? TenantEntitlementStatus,
    DateTimeOffset? TenantEntitlementEffectiveFrom,
    DateTimeOffset? TenantEntitlementExpiresAt,
    bool? TenantFlagEnabled,
    DateTimeOffset? TenantFlagEffectiveFrom,
    DateTimeOffset? TenantFlagExpiresAt,
    IReadOnlyList<string> KillSwitchKeys,
    bool KillSwitchActive,
    bool Allowed,
    string Reason,
    string Source);

public sealed record AdminTenantFeaturesResponse(
    Guid TenantId,
    string TenantName,
    string TenantStatus,
    string? PlanCode,
    IReadOnlyList<AdminTenantFeatureDto> Features);

public sealed record AdminAuditChangeDto(
    Guid Id,
    Guid? TenantId,
    string? TenantName,
    Guid? AppId,
    string? AppKey,
    string? CapabilityKey,
    string ChangeType,
    string? ActorSubject,
    Guid? ActorUserId,
    JsonElement? BeforeState,
    JsonElement? AfterState,
    string? Reason,
    string? CorrelationId,
    DateTimeOffset OccurredAt);

public sealed record CreateTenantRequest(
    string? Name,
    string? PlanCode,
    string? Status);

public sealed record UpdateTenantRequest(
    string? Name,
    string? PlanCode,
    string? Status);

public sealed record UpsertTenantAppRequest(
    string? ExternalTenantRef,
    string? Status);

public sealed record UpsertPlanRequest(
    string? Code,
    string? Name,
    string? Status);

public sealed record UpsertFeatureRequest(
    string? Key,
    string? AppKey,
    string? Name,
    string? Description,
    bool? DefaultEnabled);

public sealed record SetPlanEntitlementRequest(bool? Granted, string? Reason);

public sealed record UpsertTenantEntitlementRequest(
    string? Status,
    string? Source,
    string? Reason,
    DateTimeOffset? EffectiveFrom,
    DateTimeOffset? ExpiresAt);

public sealed record UpsertTenantFeatureFlagRequest(
    bool? Enabled,
    DateTimeOffset? EffectiveFrom,
    DateTimeOffset? ExpiresAt,
    string? Reason);

public sealed record UpsertKillSwitchRequest(
    bool? Enabled,
    string? Reason);
