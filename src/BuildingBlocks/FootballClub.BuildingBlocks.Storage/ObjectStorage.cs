using System.Collections.Concurrent;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FootballClub.BuildingBlocks.Storage;

/// <summary>Відомості про збережений об'єкт.</summary>
/// <param name="Key">Ключ об'єкта.</param>
/// <param name="Size">Розмір, байт.</param>
/// <param name="ContentType">Тип вмісту.</param>
public sealed record StoredObject(string Key, long Size, string ContentType);

/// <summary>Підписане посилання на завантаження.</summary>
/// <param name="Url">Адреса.</param>
/// <param name="ExpiresAt">Коли посилання перестає діяти.</param>
public sealed record SignedUrl(string Url, DateTimeOffset ExpiresAt);

/// <summary>Об'єктне сховище (S3-сумісне): скани документів, відео, фото.</summary>
public interface IObjectStorage
{
    /// <summary>Зберігає об'єкт.</summary>
    /// <param name="key">Ключ.</param>
    /// <param name="content">Вміст.</param>
    /// <param name="contentType">Тип вмісту.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<StoredObject> PutAsync(string key, Stream content, string contentType, CancellationToken ct);

    /// <summary>Відкриває об'єкт для читання; <c>null</c>, якщо його немає.</summary>
    /// <param name="key">Ключ.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<Stream?> OpenReadAsync(string key, CancellationToken ct);

    /// <summary>Створює короткоживуче підписане посилання на завантаження.</summary>
    /// <param name="key">Ключ.</param>
    /// <param name="lifetime">Термін дії.</param>
    /// <param name="fileName">Ім'я файлу для заголовка завантаження.</param>
    SignedUrl CreateDownloadUrl(string key, TimeSpan lifetime, string? fileName);
}

/// <summary>Налаштування сховища (<c>Storage:*</c>).</summary>
public sealed class StorageOptions
{
    /// <summary>Постачальник: <c>AzureBlob</c> або (за замовчуванням) S3-сумісний.</summary>
    public string? Provider { get; set; }
    /// <summary>Рядок підключення Azure Storage (лише для <c>AzureBlob</c>).</summary>
    public string? ConnectionString { get; set; }
    /// <summary>Службова адреса S3 (з боку Core), напр. <c>http://minio:9000</c>; порожньо — сховище в пам'яті.</summary>
    public string? Endpoint { get; set; }
    /// <summary>Адреса, яку бачить браузер (для підписаних посилань), напр. <c>http://localhost:9000</c>; за замовчуванням — <see cref="Endpoint"/>.</summary>
    public string? PublicEndpoint { get; set; }
    /// <summary>Ключ доступу.</summary>
    public string AccessKey { get; set; } = "";
    /// <summary>Секретний ключ.</summary>
    public string SecretKey { get; set; } = "";
    /// <summary>Назва бакета.</summary>
    public string Bucket { get; set; } = "football-club";
}

/// <summary>Сховище в пам'яті: для тестів і запуску без S3 (дані втрачаються при перезапуску).</summary>
public sealed class InMemoryObjectStorage : IObjectStorage
{
    private readonly ConcurrentDictionary<string, (byte[] Data, string Type)> _items = new();

    /// <inheritdoc />
    public async Task<StoredObject> PutAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await content.CopyToAsync(ms, ct);
        _items[key] = (ms.ToArray(), contentType);
        return new StoredObject(key, ms.Length, contentType);
    }

    /// <inheritdoc />
    public Task<Stream?> OpenReadAsync(string key, CancellationToken ct) =>
        Task.FromResult<Stream?>(_items.TryGetValue(key, out var v) ? new MemoryStream(v.Data, writable: false) : null);

    /// <inheritdoc />
    public SignedUrl CreateDownloadUrl(string key, TimeSpan lifetime, string? fileName)
    {
        var exp = DateTimeOffset.UtcNow.Add(lifetime);
        return new SignedUrl($"memory://{key}?expires={exp.ToUnixTimeSeconds()}", exp);
    }
}

/// <summary>Реалізація <see cref="IObjectStorage"/> для S3-сумісного сховища (MinIO у розробці, ADR-0010).</summary>
public sealed class S3ObjectStorage : IObjectStorage
{
    private readonly IAmazonS3 _internal, _public;
    private readonly string _bucket;
    private int _bucketChecked;

    /// <summary>Створює клієнт за налаштуваннями.</summary>
    /// <param name="o">Налаштування.</param>
    public S3ObjectStorage(StorageOptions o)
    {
        _bucket = o.Bucket;
        AmazonS3Config Cfg(string url) => new() { ServiceURL = url, ForcePathStyle = true, AuthenticationRegion = "us-east-1" };
        _internal = new AmazonS3Client(o.AccessKey, o.SecretKey, Cfg(o.Endpoint!));
        _public = new AmazonS3Client(o.AccessKey, o.SecretKey, Cfg(o.PublicEndpoint ?? o.Endpoint!));
    }

    private async Task EnsureBucketAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _bucketChecked, 1) == 1) return;
        try { await _internal.PutBucketAsync(new PutBucketRequest { BucketName = _bucket }, ct); }
        catch (AmazonS3Exception e) when (e.ErrorCode is "BucketAlreadyOwnedByYou" or "BucketAlreadyExists") { }
        catch { Interlocked.Exchange(ref _bucketChecked, 0); throw; }
    }

    /// <inheritdoc />
    public async Task<StoredObject> PutAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        using var ms = new MemoryStream();
        await content.CopyToAsync(ms, ct); ms.Position = 0;
        await _internal.PutObjectAsync(new PutObjectRequest { BucketName = _bucket, Key = key, InputStream = ms, ContentType = contentType, AutoCloseStream = false }, ct);
        return new StoredObject(key, ms.Length, contentType);
    }

    /// <inheritdoc />
    public async Task<Stream?> OpenReadAsync(string key, CancellationToken ct)
    {
        try
        {
            var r = await _internal.GetObjectAsync(_bucket, key, ct);
            var ms = new MemoryStream(); await r.ResponseStream.CopyToAsync(ms, ct); ms.Position = 0; r.Dispose();
            return ms;
        }
        catch (AmazonS3Exception e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { return null; }
    }

    /// <inheritdoc />
    public SignedUrl CreateDownloadUrl(string key, TimeSpan lifetime, string? fileName)
    {
        var exp = DateTime.UtcNow.Add(lifetime);
        var req = new GetPreSignedUrlRequest { BucketName = _bucket, Key = key, Expires = exp, Verb = HttpVerb.GET, Protocol = Protocol.HTTP };
        if (fileName is not null) req.ResponseHeaderOverrides.ContentDisposition = $"attachment; filename=\"{Uri.EscapeDataString(fileName)}\"";
        return new SignedUrl(_public.GetPreSignedURL(req), new DateTimeOffset(exp, TimeSpan.Zero));
    }
}

/// <summary>Підключення сховища до DI.</summary>
public static class StorageExtensions
{
    /// <summary>Реєструє <see cref="IObjectStorage"/>: S3 за наявності <c>Storage:Endpoint</c>, інакше — у пам'яті.</summary>
    /// <param name="services">Колекція сервісів.</param>
    /// <param name="configuration">Конфігурація.</param>
    public static IServiceCollection AddObjectStorage(this IServiceCollection services, IConfiguration configuration)
    {
        var o = new StorageOptions();
        configuration.GetSection("Storage").Bind(o);
        if (string.Equals(o.Provider, "AzureBlob", StringComparison.OrdinalIgnoreCase)) services.AddSingleton<IObjectStorage>(new AzureBlobObjectStorage(o));
        else if (string.IsNullOrWhiteSpace(o.Endpoint)) services.AddSingleton<IObjectStorage, InMemoryObjectStorage>();
        else services.AddSingleton<IObjectStorage>(new S3ObjectStorage(o));
        return services;
    }
}
