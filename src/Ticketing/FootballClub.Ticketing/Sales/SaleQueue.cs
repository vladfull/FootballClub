using StackExchange.Redis;

namespace FootballClub.Ticketing.Sales;

/// <summary>Стан вболівальника в черзі.</summary>
/// <param name="Position">Позиція (з 1).</param>
/// <param name="Admitted">Чи допущений до вибору місць.</param>
/// <param name="AdmissionToken">Токен допуску (для <c>X-Admission-Token</c>), якщо допущений.</param>
public sealed record QueueStatus(int Position, bool Admitted, string? AdmissionToken);

/// <summary>Вхід у чергу.</summary>
/// <param name="QueueToken">Токен для опитування стану.</param>
/// <param name="Position">Початкова позиція.</param>
public sealed record QueueTicket(string QueueToken, int Position);

/// <summary>
/// Віртуальна черга продажу: у Redis, без стану в процесі. Члени клубу отримують пріоритет у порядку черги.
/// </summary>
public interface ISaleQueue
{
    /// <summary>Ставить у чергу (повторний виклик для того самого вболівальника повертає той самий токен).</summary>
    /// <param name="saleEventId">Подія.</param>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="isMember">Чи є членом клубу (проходить першим).</param>
    Task<QueueTicket> JoinAsync(Guid saleEventId, Guid fanId, bool isMember);

    /// <summary>Повертає стан за токеном; <c>null</c>, якщо токен невідомий або допуск спливув.</summary>
    /// <param name="queueToken">Токен черги.</param>
    /// <param name="admitSlots">Скільки одночасно допущених до вибору місць.</param>
    /// <param name="admissionTtl">Тривалість допуску.</param>
    Task<(Guid SaleEventId, Guid FanId, QueueStatus Status)?> PollAsync(string queueToken, int admitSlots, TimeSpan admissionTtl);

    /// <summary>Перевіряє токен допуску.</summary>
    /// <param name="admissionToken">Токен допуску.</param>
    /// <param name="saleEventId">Подія.</param>
    /// <param name="fanId">Вболівальник.</param>
    Task<bool> ValidateAdmissionAsync(string admissionToken, Guid saleEventId, Guid fanId);

    /// <summary>Виводить з черги (після купівлі).</summary>
    /// <param name="saleEventId">Подія.</param>
    /// <param name="fanId">Вболівальник.</param>
    Task LeaveAsync(Guid saleEventId, Guid fanId);

    /// <summary>Довжина черги події.</summary>
    /// <param name="saleEventId">Подія.</param>
    Task<long> LengthAsync(Guid saleEventId);
}

/// <summary>Реалізація <see cref="ISaleQueue"/> на Redis (sorted set + Lua).</summary>
/// <param name="redis">З'єднання з Redis.</param>
public sealed class RedisSaleQueue(IConnectionMultiplexer redis) : ISaleQueue
{
    private static string Q(Guid ev) => $"t:q:{ev:N}";
    private static string Adm(Guid ev) => $"t:qadm:{ev:N}";
    private static string FanTok(Guid ev, Guid fan) => $"t:qfan:{ev:N}:{fan:N}";
    private static string AdmFan(Guid ev, Guid fan) => $"t:admfan:{ev:N}:{fan:N}";
    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static readonly TimeSpan TokenLife = TimeSpan.FromHours(6);

    /// <summary>Зсув пріоритету членів: їхній «час входу» вважається значно раннім.</summary>
    private const long MemberBoostMs = 10_000_000_000_000;

    private const string PollLua = """
        local exp=redis.call('ZRANGEBYSCORE',KEYS[2],'-inf',ARGV[2])
        for _,f in ipairs(exp) do redis.call('ZREM',KEYS[1],f); redis.call('ZREM',KEYS[2],f) end
        local rank=redis.call('ZRANK',KEYS[1],ARGV[1])
        if not rank then return {-1,0,''} end
        local existing=redis.call('GET',KEYS[3])
        if existing then return {rank,1,existing} end
        if rank < tonumber(ARGV[3]) then
          redis.call('ZADD',KEYS[2],tonumber(ARGV[2])+tonumber(ARGV[4])*1000,ARGV[1])
          redis.call('SET',KEYS[3],ARGV[5],'EX',ARGV[4])
          redis.call('SET','t:adm:'..ARGV[5],ARGV[6]..'|'..ARGV[1],'EX',ARGV[4])
          return {rank,1,ARGV[5]}
        end
        return {rank,0,''}
        """;

    /// <inheritdoc />
    public async Task<QueueTicket> JoinAsync(Guid saleEventId, Guid fanId, bool isMember)
    {
        var db = redis.GetDatabase();
        var tok = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var key = FanTok(saleEventId, fanId);
        if (!await db.StringSetAsync(key, tok, TokenLife, When.NotExists)) tok = (await db.StringGetAsync(key))!;
        await db.StringSetAsync($"t:qtok:{tok}", $"{saleEventId:N}|{fanId:N}", TokenLife);
        var member = fanId.ToString("N");
        if (await db.SortedSetScoreAsync(Adm(saleEventId), member) is { } until && until <= Now())
        {
            await db.SortedSetRemoveAsync(Adm(saleEventId), member);
            await db.SortedSetRemoveAsync(Q(saleEventId), member);
        }
        var score = Now() - (isMember ? MemberBoostMs : 0);
        await db.SortedSetAddAsync(Q(saleEventId), fanId.ToString("N"), score, When.NotExists);
        var rank = await db.SortedSetRankAsync(Q(saleEventId), fanId.ToString("N"));
        return new QueueTicket(tok, (int)(rank ?? 0) + 1);
    }

    /// <inheritdoc />
    public async Task<(Guid SaleEventId, Guid FanId, QueueStatus Status)?> PollAsync(string queueToken, int admitSlots, TimeSpan admissionTtl)
    {
        var db = redis.GetDatabase();
        var v = await db.StringGetAsync($"t:qtok:{queueToken}");
        if (v.IsNullOrEmpty) return null;
        var parts = ((string)v!).Split('|');
        var ev = Guid.ParseExact(parts[0], "N"); var fan = Guid.ParseExact(parts[1], "N");
        var newAdm = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var r = (RedisValue[])(await db.ScriptEvaluateAsync(PollLua, [Q(ev), Adm(ev), AdmFan(ev, fan)],
            [fan.ToString("N"), Now(), admitSlots, (long)admissionTtl.TotalSeconds, newAdm, ev.ToString("N")]))!;
        var rank = (int)r[0];
        if (rank < 0) return null;
        var admitted = (int)r[1] == 1;
        return (ev, fan, new QueueStatus(rank + 1, admitted, admitted ? (string?)r[2] : null));
    }

    /// <inheritdoc />
    public async Task<bool> ValidateAdmissionAsync(string admissionToken, Guid saleEventId, Guid fanId)
    {
        var v = await redis.GetDatabase().StringGetAsync($"t:adm:{admissionToken}");
        return !v.IsNullOrEmpty && (string)v! == $"{saleEventId:N}|{fanId:N}";
    }

    /// <inheritdoc />
    public async Task LeaveAsync(Guid saleEventId, Guid fanId)
    {
        var db = redis.GetDatabase();
        var tok = await db.StringGetAsync(AdmFan(saleEventId, fanId));
        if (!tok.IsNullOrEmpty) await db.KeyDeleteAsync($"t:adm:{tok}");
        await db.KeyDeleteAsync(AdmFan(saleEventId, fanId));
        await db.SortedSetRemoveAsync(Q(saleEventId), fanId.ToString("N"));
        await db.SortedSetRemoveAsync(Adm(saleEventId), fanId.ToString("N"));
        var ft = await db.StringGetAsync(FanTok(saleEventId, fanId));
        if (!ft.IsNullOrEmpty) await db.KeyDeleteAsync([$"t:qtok:{ft}", FanTok(saleEventId, fanId)]);
    }

    /// <inheritdoc />
    public Task<long> LengthAsync(Guid saleEventId) => redis.GetDatabase().SortedSetLengthAsync(Q(saleEventId));
}
