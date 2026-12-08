using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FootballClub.BuildingBlocks.Persistence;

/// <summary>
/// Шифрування полів на рівні застосунку: AES-256-GCM, у шифротексті зберігається ідентифікатор ключа,
/// тому ключі можна ротувати (нові записи шифруються активним ключем, старі читаються за своїм).
/// Формат значення: <c>enc:v1:{keyId}:{base64(nonce[12] ‖ tag[16] ‖ ciphertext)}</c>.
/// </summary>
public sealed class FieldCipher
{
    private const string Prefix = "enc:v1:";
    private readonly Dictionary<string, byte[]> _keys;

    /// <summary>Створює шифратор з ключів конфігурації: <c>Encryption:ActiveKeyId</c> і <c>Encryption:Keys:{id}</c> (base64, 32 байти).</summary>
    /// <param name="cfg">Конфігурація (локально — <c>dotnet user-secrets</c> або змінні середовища, у продакшні — Key Vault).</param>
    public FieldCipher(IConfiguration cfg)
    {
        _keys = [];
        foreach (var k in cfg.GetSection("Encryption:Keys").GetChildren())
        {
            var bytes = Convert.FromBase64String(k.Value ?? "");
            if (bytes.Length != 32) throw new InvalidOperationException($"Ключ шифрування '{k.Key}' має бути 32 байти (AES-256), а не {bytes.Length}.");
            _keys[k.Key] = bytes;
        }
        ActiveKeyId = cfg["Encryption:ActiveKeyId"] ?? "";
        if (!_keys.ContainsKey(ActiveKeyId))
            throw new InvalidOperationException("Не налаштовано ключ шифрування полів: задайте Encryption:ActiveKeyId і Encryption:Keys:<id> (base64, 32 байти). " +
                                                "Локально: dotnet user-secrets set \"Encryption:Keys:k1\" \"<base64>\"; у compose — змінні Encryption__*.");
    }

    /// <summary>Ідентифікатор активного ключа, яким шифруються нові значення.</summary>
    public string ActiveKeyId { get; }

    /// <summary>Чи значення вже зашифроване (має префікс формату).</summary>
    /// <param name="value">Значення з БД.</param>
    public static bool IsEncrypted(string value) => value.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Чи значення зашифроване саме активним ключем (інакше його варто перешифрувати).</summary>
    /// <param name="value">Значення з БД.</param>
    public bool UsesActiveKey(string value) => value.StartsWith($"{Prefix}{ActiveKeyId}:", StringComparison.Ordinal);

    /// <summary>Шифрує відкритий текст активним ключем (випадковий nonce на кожне значення).</summary>
    /// <param name="plain">Відкритий текст.</param>
    public string Encrypt(string plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var data = Encoding.UTF8.GetBytes(plain);
        var cipher = new byte[data.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(_keys[ActiveKeyId], 16)) aes.Encrypt(nonce, data, cipher, tag, Encoding.UTF8.GetBytes(ActiveKeyId));
        return $"{Prefix}{ActiveKeyId}:{Convert.ToBase64String([.. nonce, .. tag, .. cipher])}";
    }

    /// <summary>Розшифровує значення; відкритий текст без префікса (дані до ввімкнення шифрування) повертається як є.</summary>
    /// <param name="stored">Значення з БД.</param>
    public string Decrypt(string stored)
    {
        if (!IsEncrypted(stored)) return stored;
        var rest = stored[Prefix.Length..];
        var sep = rest.IndexOf(':');
        var keyId = rest[..sep];
        if (!_keys.TryGetValue(keyId, out var key)) throw new CryptographicException($"Невідомий ключ шифрування '{keyId}'.");
        var raw = Convert.FromBase64String(rest[(sep + 1)..]);
        var plain = new byte[raw.Length - 28];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(raw.AsSpan(0, 12), raw.AsSpan(28), raw.AsSpan(12, 16), plain, Encoding.UTF8.GetBytes(keyId));
        return Encoding.UTF8.GetString(plain);
    }
}

/// <summary>Глобальна точка доступу до шифратора для конвертерів EF (модель EF будується без DI) і службові операції.</summary>
public static class FieldEncryption
{
    private static FieldCipher? _current;

    /// <summary>Поточний шифратор; задається при старті застосунку (<see cref="AddFieldEncryption"/>).</summary>
    public static FieldCipher Current => _current ?? throw new InvalidOperationException("Шифрування полів не ініціалізовано (AddFieldEncryption).");

    /// <summary>Читає ключі з конфігурації й реєструє шифратор.</summary>
    /// <param name="services">Колекція сервісів.</param>
    /// <param name="cfg">Конфігурація.</param>
    public static IServiceCollection AddFieldEncryption(this IServiceCollection services, IConfiguration cfg)
    {
        _current = new FieldCipher(cfg);
        return services.AddSingleton(_current);
    }

    /// <summary>Підключає шифрування до властивості: у БД зберігається шифротекст, у моделі — відкритий текст. Такі поля не можна шукати чи сортувати.</summary>
    /// <param name="p">Побудовник властивості.</param>
    public static PropertyBuilder<string?> HasEncryptedConversion(this PropertyBuilder<string?> p) =>
        p.HasConversion(new ValueConverter<string?, string?>(v => v == null ? null : Current.Encrypt(v), v => v == null ? null : Current.Decrypt(v)));

    /// <summary>
    /// Перешифровує значення колонок, що ще не зашифровані активним ключем (дані, створені до ввімкнення шифрування, або після ротації ключа).
    /// Виконується від імені власника схем; ідемпотентна.
    /// </summary>
    /// <param name="cfg">Конфігурація.</param>
    /// <param name="columns">Пари «схема.таблиця» і колонка; таблиця має мати первинний ключ <c>id</c>.</param>
    /// <returns>Кількість оновлених значень.</returns>
    public static async Task<int> BackfillAsync(IConfiguration cfg, IEnumerable<(string Table, string Column)> columns)
    {
        var cipher = Current;
        var updated = 0;
        await using var conn = new NpgsqlConnection(CoreDatabase.OwnerConnection(cfg));
        await conn.OpenAsync();
        foreach (var (table, column) in columns)
        {
            var rows = new List<(Guid Id, string Value)>();
            await using (var q = new NpgsqlCommand($"SELECT id, {column} FROM {table} WHERE {column} IS NOT NULL AND {column} NOT LIKE @p", conn))
            {
                q.Parameters.AddWithValue("p", $"enc:v1:{cipher.ActiveKeyId}:%");
                await using var r = await q.ExecuteReaderAsync();
                while (await r.ReadAsync()) rows.Add((r.GetGuid(0), r.GetString(1)));
            }
            foreach (var (id, value) in rows)
            {
                await using var u = new NpgsqlCommand($"UPDATE {table} SET {column} = @v WHERE id = @id", conn);
                u.Parameters.AddWithValue("v", cipher.Encrypt(cipher.Decrypt(value)));
                u.Parameters.AddWithValue("id", id);
                updated += await u.ExecuteNonQueryAsync();
            }
        }
        return updated;
    }
}
