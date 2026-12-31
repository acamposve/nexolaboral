using Convenciones.Documents;
using Convenciones.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace Convenciones.UnitTests;

public sealed class WorkerStorageCompositionTests
{
    [Fact]
    public async Task Storage_uses_the_configured_local_root()
    {
        var root = Path.Combine(Path.GetTempPath(), $"convenciones-storage-{Guid.NewGuid():N}");

        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["AzureAi:Endpoint"] = "https://example.cognitiveservices.azure.com/",
                    ["AzureAi:Deployment"] = "clauses-mistral",
                    ["AzureAi:ApiKey"] = string.Join("-", "test", "value"),
                    ["DocumentIntelligence:Endpoint"] = "https://example.cognitiveservices.azure.com/",
                    ["DocumentIntelligence:ApiKey"] = string.Join("-", "test", "value"),
                    ["Documents:LocalRoot"] = root,
                })
                .Build();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IConfiguration>(configuration);
            WorkerComposition.AddProcessingStage(
                services,
                configuration,
                "Host=localhost;Database=test;Username=test;Password=test");

            using var provider = services.BuildServiceProvider();
            var storage = provider.GetRequiredService<IDocumentStorage>().ShouldBeOfType<LocalDocumentStorage>();

            await storage.SaveAsync("company/document.pdf", new MemoryStream([1, 2, 3]), CancellationToken.None);

            File.Exists(Path.Combine(root, "company", "document.pdf")).ShouldBeTrue();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
