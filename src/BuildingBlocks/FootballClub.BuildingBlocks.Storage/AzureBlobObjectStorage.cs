using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;

namespace FootballClub.BuildingBlocks.Storage;

/// <summary>
/// Реалізація <see cref="IObjectStorage"/> для Azure Blob Storage (продакшн, ADR-0012). Вмикається <c>Storage:Provider=AzureBlob</c>;
/// <c>Storage:ConnectionString</c> містить ключ облікового запису (потрібен для підписаних посилань), <c>Storage:Bucket</c> — назву контейнера.
/// </summary>
public sealed class AzureBlobObjectStorage : IObjectStorage
{
    private readonly BlobContainerClient _container;
    private int _containerChecked;

    /// <summary>Створює клієнт контейнера.</summary>
    /// <param name="o">Налаштування.</param>
    public AzureBlobObjectStorage(StorageOptions o) => _container = new BlobContainerClient(o.ConnectionString, o.Bucket);

    private async Task EnsureContainerAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _containerChecked, 1) == 1) return;
        try { await _container.CreateIfNotExistsAsync(cancellationToken: ct); }
        catch { Interlocked.Exchange(ref _containerChecked, 0); throw; }
    }

    /// <inheritdoc />
    public async Task<StoredObject> PutAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        await EnsureContainerAsync(ct);
        using var ms = new MemoryStream();
        await content.CopyToAsync(ms, ct);
        ms.Position = 0;
        await _container.GetBlobClient(key).UploadAsync(ms, new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } }, ct);
        return new StoredObject(key, ms.Length, contentType);
    }

    /// <inheritdoc />
    public async Task<Stream?> OpenReadAsync(string key, CancellationToken ct)
    {
        try
        {
            var ms = new MemoryStream();
            await _container.GetBlobClient(key).DownloadToAsync(ms, ct);
            ms.Position = 0;
            return ms;
        }
        catch (RequestFailedException e) when (e.Status == 404) { return null; }
    }

    /// <inheritdoc />
    public SignedUrl CreateDownloadUrl(string key, TimeSpan lifetime, string? fileName)
    {
        var expires = DateTimeOffset.UtcNow.Add(lifetime);
        var sas = new BlobSasBuilder(BlobSasPermissions.Read, expires) { BlobContainerName = _container.Name, BlobName = key, Resource = "b" };
        if (fileName is not null) sas.ContentDisposition = $"attachment; filename=\"{Uri.EscapeDataString(fileName)}\"";
        return new SignedUrl(_container.GetBlobClient(key).GenerateSasUri(sas).ToString(), expires);
    }
}
