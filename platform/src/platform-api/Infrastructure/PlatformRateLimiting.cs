using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;

using NexoLaboral.Platform.Api.Security;

namespace NexoLaboral.Platform.Api.Infrastructure;

/// <summary>
/// Partitioned rate limiting for the sensitive endpoint groups. Partitions combine the
/// authenticated actor with the remote IP, so two different operators behind the same NAT do not
/// exhaust each other and one leaked token cannot consume the whole budget. Rejections return
/// 429 with a problem+json body carrying the request correlation id.
/// </summary>
public static class PlatformRateLimiting
{
    public const string AdminPolicy = "admin";
    public const string EvaluatePolicy = "evaluate";

    public static IServiceCollection AddPlatformRateLimiting(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<RateLimitingOptions>(
            configuration.GetSection(RateLimitingOptions.SectionName));

        services.AddRateLimiter(options =>
        {
            RateLimitingOptions limits = new();
            configuration.GetSection(RateLimitingOptions.SectionName).Bind(limits);

            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.Headers.CacheControl = "no-store";
                // RetryAfterSeconds is populated by the built-in limiter when available.
                if (context.Lease is { } lease
                    && lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)retryAfter.TotalSeconds).ToString();
                }

                context.HttpContext.Response.ContentType = "application/problem+json; charset=utf-8";
                Microsoft.AspNetCore.Mvc.ProblemDetails problem = new()
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Too many requests",
                    Detail = "The rate limit for this actor and origin was exceeded.",
                    Type = "urn:nexolaboral:problem:rate_limited",
                };
                problem.Extensions["code"] = "rate_limited";
                await context.HttpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
            };

            options.AddPolicy(PlatformRateLimiting.AdminPolicy, context =>
            {
                if (!limits.Enabled)
                {
                    return RateLimitPartition.GetNoLimiter("disabled");
                }

                string actor = context.User.FindFirst(PlatformClaimTypes.Subject)?.Value ?? "anonymous";
                string origin = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(
                    $"admin:{actor}:{origin}",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, limits.AdminPermitLimit),
                        Window = TimeSpan.FromSeconds(Math.Max(1, limits.AdminWindowSeconds)),
                        QueueLimit = 0,
                    });
            });

            options.AddPolicy(PlatformRateLimiting.EvaluatePolicy, context =>
            {
                if (!limits.Enabled)
                {
                    return RateLimitPartition.GetNoLimiter("disabled");
                }

                string app = context.User.FindFirst(PlatformClaimTypes.AppKey)?.Value ?? "anonymous";
                string tenant = context.User.FindFirst(PlatformClaimTypes.TenantId)?.Value ?? "anonymous";
                string origin = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(
                    $"evaluate:{app}:{tenant}:{origin}",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, limits.EvaluatePermitLimit),
                        Window = TimeSpan.FromSeconds(Math.Max(1, limits.EvaluateWindowSeconds)),
                        QueueLimit = Math.Max(0, limits.EvaluateQueueLimit),
                    });
            });

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                if (!limits.Enabled)
                {
                    return RateLimitPartition.GetNoLimiter("disabled");
                }

                // Health, version and other explicitly anonymous endpoints are never limited.
                if (context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
                {
                    return RateLimitPartition.GetNoLimiter("anonymous");
                }

                // Authenticated traffic not covered by an endpoint policy is unpartitioned today.
                if (context.User.Identity?.IsAuthenticated == true)
                {
                    return RateLimitPartition.GetNoLimiter("unpartitioned");
                }

                // A missing/invalid token would answer 401. Partition those attempts by remote IP
                // so an unauthenticated caller cannot hammer authentication without a budget. The
                // rate limiter runs before authorization, so this applies to the 401 path.
                string origin = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(
                    $"unauthenticated:{origin}",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, limits.UnauthenticatedPermitLimit),
                        Window = TimeSpan.FromSeconds(Math.Max(1, limits.UnauthenticatedWindowSeconds)),
                        QueueLimit = 0,
                    });
            });
        });

        return services;
    }
}
