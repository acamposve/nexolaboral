namespace NexoLaboral.Platform.Api.Contracts;

public sealed record CountryDto(
    Guid Id,
    string Code,
    string Name,
    bool IsActive);

public sealed record StateDto(
    Guid Id,
    Guid CountryId,
    string? Code,
    string Name,
    bool IsActive);

public sealed record MunicipalityDto(
    Guid Id,
    Guid StateId,
    string Name,
    bool IsActive);

public sealed record CurrencyDto(
    string Code,
    string? NumericCode,
    string Name,
    int MinorUnits,
    bool IsActive);
