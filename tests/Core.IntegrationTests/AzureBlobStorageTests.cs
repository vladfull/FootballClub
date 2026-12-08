using System.Text;
using DotNet.Testcontainers.Builders;
using FootballClub.BuildingBlocks.Storage;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Azure Blob як реалізація <see cref="IObjectStorage"/> (ADR-0012): перевіряється на емуляторі Azurite.</summary>
public sealed class AzureBlobStorageTests
{
    private static readonly string Key = Convert.ToBase64String(Enumerable.Range(0, 64).Select(i => (byte)i).ToArray());

    /// <summary>Збереження, читання, відсутній об'єкт і підписане посилання.</summary>
    [Fact]
    public async Task Put_read_and_signed_url_work()
    {
        await using var azurite = new ContainerBuilder().WithImage("mcr.microsoft.com/azure-storage/azurite:3.35.0")
            .WithCommand("azurite-blob", "--blobHost", "0.0.0.0", "--skipApiVersionCheck").WithPortBinding(10000, true).WithEnvironment("AZURITE_ACCOUNTS", $"fctest:{Key}")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("successfully listens")).Build();
        await azurite.StartAsync();
        var endpoint = $"http://{azurite.Hostname}:{azurite.GetMappedPublicPort(10000)}/fctest";
        var storage = new AzureBlobObjectStorage(new StorageOptions
        {
            ConnectionString = $"DefaultEndpointsProtocol=http;AccountName=fctest;AccountKey={Key};BlobEndpoint={endpoint};",
            Bucket = "football-club",
        });

        await storage.PutAsync("a/b.txt", new MemoryStream(Encoding.UTF8.GetBytes("привіт")), "text/plain", default);
        using var read = await storage.OpenReadAsync("a/b.txt", default);
        Assert.Equal("привіт", await new StreamReader(read!).ReadToEndAsync());
        Assert.Null(await storage.OpenReadAsync("немає", default));
        using var http = new HttpClient();
        Assert.Equal("привіт", await http.GetStringAsync(storage.CreateDownloadUrl("a/b.txt", TimeSpan.FromMinutes(5), "звіт.txt").Url));
    }
}
