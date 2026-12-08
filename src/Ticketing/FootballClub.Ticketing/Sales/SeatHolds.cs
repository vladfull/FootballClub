using System.Text.Json;
using StackExchange.Redis;

namespace FootballClub.Ticketing.Sales;

/// <summary>Місце в утриманні разом із сектором (потрібен для індексів по секторах).</summary>
/// <param name="SeatId">Місце.</param>
/// <param name="SectorId">Сектор.</param>
public sealed record HeldSeat(Guid SeatId, Guid SectorId);

/// <summary>Метадані утримання, що зберігаються в Redis на час його життя.</summary>
/// <param name="HoldId">Ідентифікатор утримання.</param>
/// <param name="FanId">Вболівальник.</param>
/// <param name="SaleEventId">Подія продажу.</param>
/// <param name="Seats">Утримані місця.</param>
/// <param name="ExpiresAt">Коли утримання спливе.</param>
public sealed record HoldInfo(Guid HoldId, Guid FanId, Guid SaleEventId, IReadOnlyList<HeldSeat> Seats, DateTimeOffset ExpiresAt);

/// <summary>Результат спроби утримання.</summary>
public enum HoldOutcome
{
    /// <summary>Усі місця утримано.</summary>
    Acquired,
    /// <summary>Принаймні одне місце вже утримане кимось іншим.</summary>
    Conflict,
    /// <summary>Перевищено ліміт продажу події.</summary>
    LimitReached
}

/// <summary>Результат <see cref="ISeatHoldStore.AcquireAsync"/>.</summary>
/// <param name="Outcome">Результат.</param>
/// <param name="ConflictSeatId">Перше місце, що конфліктує.</param>
public sealed record HoldResult(HoldOutcome Outcome, Guid? ConflictSeatId = null);

/// <summary>
/// Сховище тимчасових утримань місць: стан у Redis, тож будь-який екземпляр Ticketing бачить те саме.
/// </summary>
public interface ISeatHoldStore
{
    /// <summary>
    /// Атомарно утримує всі місця (усе або нічого): для кожного <c>SET NX EX</c> + індекси за секторами; перевіряє ліміт продажу.
    /// </summary>
    /// <param name="saleEventId">Подія продажу.</param>
    /// <param name="holdId">Ідентифікатор нового утримання.</param>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="seats">Місця.</param>
    /// <param name="ttl">Час життя.</param>
    /// <param name="capacityLeft">Скільки місць ще можна утримати за лімітом (ліміт мінус продані).</param>
    Task<HoldResult> AcquireAsync(Guid saleEventId, Guid holdId, Guid fanId, IReadOnlyList<HeldSeat> seats, TimeSpan ttl, int capacityLeft);

    /// <summary>Повертає метадані утримання (<c>null</c>, якщо спливло чи не існує).</summary>
    /// <param name="holdId">Утримання.</param>
    Task<HoldInfo?> GetAsync(Guid holdId);

    /// <summary>Перевіряє, що всі місця досі утримуються саме цим утриманням.</summary>
    /// <param name="hold">Утримання.</param>
    Task<bool> IsIntactAsync(HoldInfo hold);

    /// <summary>Подовжує утримання (напр. до кінця строку оплати); <c>false</c>, якщо місця вже втрачено.</summary>
    /// <param name="hold">Утримання.</param>
    /// <param name="ttl">Новий час життя.</param>
    Task<bool> ExtendAsync(HoldInfo hold, TimeSpan ttl);

    /// <summary>Звільняє місця утримання (лише власні).</summary>
    /// <param name="hold">Утримання.</param>
    Task ReleaseAsync(HoldInfo hold);

    /// <summary>Поточне утримання вболівальника на подію (<c>null</c>, якщо немає).</summary>
    /// <param name="saleEventId">Подія.</param>
    /// <param name="fanId">Вболівальник.</param>
    Task<HoldInfo?> GetFanHoldAsync(Guid saleEventId, Guid fanId);

    /// <summary>Скільки місць утримано в подій за секторами.</summary>
    /// <param name="saleEventId">Подія.</param>
    /// <param name="sectorIds">Сектори.</param>
    Task<Dictionary<Guid, int>> HeldCountsAsync(Guid saleEventId, IEnumerable<Guid> sectorIds);

    /// <summary>Місця сектора, що зараз утримуються.</summary>
    /// <param name="saleEventId">Подія.</param>
    /// <param name="sectorId">Сектор.</param>
    Task<HashSet<Guid>> HeldSeatsAsync(Guid saleEventId, Guid sectorId);

    /// <summary>Скільки місць утримано всього на подію.</summary>
    /// <param name="saleEventId">Подія.</param>
    Task<long> HeldTotalAsync(Guid saleEventId);
}

/// <summary>Реалізація <see cref="ISeatHoldStore"/> на Redis зі Lua-скриптами (атомарність без розподілених блокувань).</summary>
/// <param name="redis">З'єднання з Redis.</param>
public sealed class RedisSeatHoldStore(IConnectionMultiplexer redis) : ISeatHoldStore
{
    private static string SeatKey(Guid ev, Guid seat) => $"t:hold:{ev:N}:{seat:N}";
    private static string EventIdx(Guid ev) => $"t:hidx:{ev:N}";
    private static string SectorIdx(Guid ev, Guid sector) => $"t:hidx:{ev:N}:{sector:N}";
    private static string Meta(Guid hold) => $"t:holdmeta:{hold:N}";
    private static string FanKey(Guid ev, Guid fan) => $"t:fanhold:{ev:N}:{fan:N}";
    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private const string AcquireLua = """
        local n=(#KEYS-1)/2
        redis.call('ZREMRANGEBYSCORE',KEYS[1],'-inf',ARGV[3])
        for i=1,n do if redis.call('EXISTS',KEYS[2*i])==1 then return {1,i} end end
        if redis.call('ZCARD',KEYS[1])+n>tonumber(ARGV[4]) then return {2,0} end
        local exp=tonumber(ARGV[3])+tonumber(ARGV[2])*1000
        for i=1,n do
          redis.call('SET',KEYS[2*i],ARGV[1],'EX',ARGV[2])
          redis.call('ZADD',KEYS[1],exp,ARGV[4+i])
          redis.call('ZREMRANGEBYSCORE',KEYS[2*i+1],'-inf',ARGV[3])
          redis.call('ZADD',KEYS[2*i+1],exp,ARGV[4+i])
        end
        return {0,0}
        """;

    private const string ReleaseLua = """
        local n=(#KEYS-1)/2
        for i=1,n do
          if redis.call('GET',KEYS[2*i])==ARGV[1] then
            redis.call('DEL',KEYS[2*i]); redis.call('ZREM',KEYS[1],ARGV[1+i]); redis.call('ZREM',KEYS[2*i+1],ARGV[1+i])
          end
        end
        return 1
        """;

    private const string VerifyLua = """
        local n=#KEYS
        for i=1,n do if redis.call('GET',KEYS[i])~=ARGV[1] then return 0 end end
        return 1
        """;

    private const string ExtendLua = """
        local n=(#KEYS-1)/2
        for i=1,n do if redis.call('GET',KEYS[2*i])~=ARGV[1] then return 0 end end
        local exp=tonumber(ARGV[3])+tonumber(ARGV[2])*1000
        for i=1,n do
          redis.call('EXPIRE',KEYS[2*i],ARGV[2])
          redis.call('ZADD',KEYS[1],exp,ARGV[3+i]); redis.call('ZADD',KEYS[2*i+1],exp,ARGV[3+i])
        end
        return 1
        """;

    private static (RedisKey[] Keys, RedisValue[] Seats) Layout(Guid ev, IReadOnlyList<HeldSeat> seats)
    {
        var keys = new List<RedisKey> { EventIdx(ev) };
        foreach (var s in seats) { keys.Add(SeatKey(ev, s.SeatId)); keys.Add(SectorIdx(ev, s.SectorId)); }
        return ([.. keys], seats.Select(s => (RedisValue)s.SeatId.ToString("N")).ToArray());
    }

    /// <inheritdoc />
    public async Task<HoldResult> AcquireAsync(Guid saleEventId, Guid holdId, Guid fanId, IReadOnlyList<HeldSeat> seats, TimeSpan ttl, int capacityLeft)
    {
        var db = redis.GetDatabase();
        var (keys, ids) = Layout(saleEventId, seats);
        var args = new List<RedisValue> { holdId.ToString("N"), (long)ttl.TotalSeconds, Now(), Math.Max(0, capacityLeft) };
        args.AddRange(ids);
        var r = (RedisValue[])(await db.ScriptEvaluateAsync(AcquireLua, keys, [.. args]))!;
        switch ((int)r[0])
        {
            case 1: return new HoldResult(HoldOutcome.Conflict, seats[(int)r[1] - 1].SeatId);
            case 2: return new HoldResult(HoldOutcome.LimitReached);
        }
        var info = new HoldInfo(holdId, fanId, saleEventId, seats, DateTimeOffset.UtcNow.Add(ttl));
        await db.StringSetAsync(Meta(holdId), JsonSerializer.Serialize(info), ttl);
        await db.StringSetAsync(FanKey(saleEventId, fanId), holdId.ToString("N"), ttl);
        return new HoldResult(HoldOutcome.Acquired);
    }

    /// <inheritdoc />
    public async Task<HoldInfo?> GetAsync(Guid holdId)
    {
        var v = await redis.GetDatabase().StringGetAsync(Meta(holdId));
        return v.IsNullOrEmpty ? null : JsonSerializer.Deserialize<HoldInfo>((string)v!);
    }

    /// <inheritdoc />
    public async Task<bool> IsIntactAsync(HoldInfo hold)
    {
        var keys = hold.Seats.Select(s => (RedisKey)SeatKey(hold.SaleEventId, s.SeatId)).ToArray();
        return (int)await redis.GetDatabase().ScriptEvaluateAsync(VerifyLua, keys, [hold.HoldId.ToString("N")]) == 1;
    }

    /// <inheritdoc />
    public async Task<bool> ExtendAsync(HoldInfo hold, TimeSpan ttl)
    {
        var db = redis.GetDatabase();
        var (keys, ids) = Layout(hold.SaleEventId, hold.Seats);
        var args = new List<RedisValue> { hold.HoldId.ToString("N"), (long)ttl.TotalSeconds, Now() };
        args.AddRange(ids);
        if ((int)await db.ScriptEvaluateAsync(ExtendLua, keys, [.. args]) != 1) return false;
        var info = hold with { ExpiresAt = DateTimeOffset.UtcNow.Add(ttl) };
        await db.StringSetAsync(Meta(hold.HoldId), JsonSerializer.Serialize(info), ttl);
        await db.StringSetAsync(FanKey(hold.SaleEventId, hold.FanId), hold.HoldId.ToString("N"), ttl);
        return true;
    }

    /// <inheritdoc />
    public async Task ReleaseAsync(HoldInfo hold)
    {
        var db = redis.GetDatabase();
        var (keys, ids) = Layout(hold.SaleEventId, hold.Seats);
        await db.ScriptEvaluateAsync(ReleaseLua, keys, [hold.HoldId.ToString("N"), .. ids]);
        await db.KeyDeleteAsync(Meta(hold.HoldId));
        var fk = FanKey(hold.SaleEventId, hold.FanId);
        if ((await db.StringGetAsync(fk)) == hold.HoldId.ToString("N")) await db.KeyDeleteAsync(fk);
    }

    /// <inheritdoc />
    public async Task<HoldInfo?> GetFanHoldAsync(Guid saleEventId, Guid fanId)
    {
        var v = await redis.GetDatabase().StringGetAsync(FanKey(saleEventId, fanId));
        return !v.IsNullOrEmpty && Guid.TryParse((string?)v, out var id) ? await GetAsync(id) : null;
    }

    /// <inheritdoc />
    public async Task<Dictionary<Guid, int>> HeldCountsAsync(Guid saleEventId, IEnumerable<Guid> sectorIds)
    {
        var db = redis.GetDatabase(); var now = Now();
        var list = sectorIds.ToList();
        var counts = await Task.WhenAll(list.Select(s => db.SortedSetLengthAsync(SectorIdx(saleEventId, s), now, double.PositiveInfinity, Exclude.Start)));
        return list.Zip(counts, (s, c) => (s, c)).Where(x => x.c > 0).ToDictionary(x => x.s, x => (int)x.c);
    }

    /// <inheritdoc />
    public async Task<HashSet<Guid>> HeldSeatsAsync(Guid saleEventId, Guid sectorId)
    {
        var v = await redis.GetDatabase().SortedSetRangeByScoreAsync(SectorIdx(saleEventId, sectorId), Now(), double.PositiveInfinity, Exclude.Start);
        return v.Select(x => Guid.ParseExact((string)x!, "N")).ToHashSet();
    }

    /// <inheritdoc />
    public Task<long> HeldTotalAsync(Guid saleEventId) =>
        redis.GetDatabase().SortedSetLengthAsync(EventIdx(saleEventId), Now(), double.PositiveInfinity, Exclude.Start);
}
