namespace NexoLaboral.Platform.Api.Security;

public static class PlatformTokenTypes
{
    public const string Service = "service";
    public const string Operator = "operator";
}

public static class PlatformScopes
{
    public const string Admin = "platform.admin";
    public const string AuditRead = "platform.audit.read";
}

public static class PlatformPolicies
{
    public const string Service = "PlatformService";
    public const string Admin = "PlatformAdmin";
    public const string AuditRead = "PlatformAuditRead";
}
