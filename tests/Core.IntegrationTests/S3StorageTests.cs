using FootballClub.BuildingBlocks.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Реальне S3-сховище (MinIO з docker compose). Запускається лише за змінної <c>STORAGE_ENDPOINT</c> (напр. <c>http://localhost:9000</c>).</summary>
public class S3StorageTests
{
    /// <summary>Запис, читання та підписане посилання працюють проти MinIO.</summary>
    [Fact]
    public async Task Put_read_and_signed_url_roundtrip()
    {
        var endpoint = Environment.GetEnvironmentVariable("STORAGE_ENDPOINT");
        if (string.IsNullOrEmpty(endpoint)) return;
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:Endpoint"] = endpoint, ["Storage:PublicEndpoint"] = endpoint, ["Storage:AccessKey"] = "minio", ["Storage:SecretKey"] = "minio12345", ["Storage:Bucket"] = "football-club",
        }).Build();
        var storage = new ServiceCollection().AddObjectStorage(cfg).BuildServiceProvider().GetRequiredService<IObjectStorage>();
        Assert.IsType<S3ObjectStorage>(storage);
        var key = $"tests/{Guid.NewGuid():N}.txt";
        await storage.PutAsync(key, new MemoryStream("привіт S3"u8.ToArray()), "text/plain", default);
        using var s = await storage.OpenReadAsync(key, default);
        Assert.Equal("привіт S3", await new StreamReader(s!).ReadToEndAsync());
        var url = storage.CreateDownloadUrl(key, TimeSpan.FromMinutes(1), "a.txt");
        using var http = new HttpClient();
        Assert.Equal("привіт S3", await http.GetStringAsync(url.Url));
    }
}
