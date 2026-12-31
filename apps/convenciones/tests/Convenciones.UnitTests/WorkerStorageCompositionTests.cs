using Convenciones.Documents;
using Convenciones.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace Convenciones.UnitTests;

public sealed class WorkerStorageCompositionTests
{
    [Theory]
    [InlineData("Documents:LocalRoot")]
    [InlineData("Documents:StorageRoot")]
    public async Task Storage_uses_the_configured_root(string configurationKey)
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
                    [configurationKey] = root,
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

    [Fact]
    public void Storage_fails_fast_when_no_root_is_configured()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();

        var exception = Should.Throw<InvalidOperationException>(() =>
            WorkerComposition.AddProcessingStage(
                services,
                configuration,
                "Host=localhost;Database=test;Username=test;Password=test"));

        exception.Message.ShouldContain("Documents:LocalRoot");
        exception.Message.ShouldContain("Documents:StorageRoot");
    }
}
