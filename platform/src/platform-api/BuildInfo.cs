using System.Reflection;

namespace NexoLaboral.Platform.Api;

public sealed class BuildInfo
{
    private readonly IHostEnvironment environment;
    private readonly IConfiguration configuration;

    public BuildInfo(IHostEnvironment environment, IConfiguration configuration)
    {
        this.environment = environment;
        this.configuration = configuration;
    }

    public string Service => "nexolaboral-platform-api";

    public string Version
    {
        get
        {
            Version? version = Assembly.GetExecutingAssembly().GetName().Version;
            return version is null ? "0.0.0" : version.ToString(3);
        }
    }

    public string Commit =>
        this.configuration["PLATFORM_COMMIT"]
        ?? this.configuration["GIT_COMMIT_SHA"]
        ?? "unknown";

    public string Environment => this.environment.EnvironmentName;
}
