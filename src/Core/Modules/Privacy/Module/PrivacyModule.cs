using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Storage;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Privacy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FootballClub.Core.Modules.Privacy;

/// <summary>Доступ до персональних даних інших сервісів (Ticketing, Identity) через їхні внутрішні API з обліковими даними сервісу (не до чужих БД).</summary>
public interface IRemotePersonalData
{
    /// <summary>Експорт даних вболівальника з Ticketing; <c>null</c>, якщо його там немає.</summary>
    /// <param name="fanId">Ідентифікатор вболівальника (= користувача Identity).</param>
    /// <param name="ct">Токен скасування.</param>
    Task<JsonObject?> ExportTicketingAsync(Guid fanId, CancellationToken ct);

    /// <summary>Експорт даних облікового запису з Identity; <c>null</c>, якщо запису немає.</summary>
    /// <param name="userId">Користувач.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<JsonObject?> ExportIdentityAsync(Guid userId, CancellationToken ct);

    /// <summary>Анонімізує вболівальника в Ticketing; повертає кількість змінених записів.</summary>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="pseudonym">Псевдонім.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<int> AnonymizeTicketingAsync(Guid fanId, string pseudonym, CancellationToken ct);

    /// <summary>Анонімізує обліковий запис в Identity; повертає кількість змінених записів.</summary>
    /// <param name="userId">Користувач.</param>
    /// <param name="pseudonym">Псевдонім.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<int> AnonymizeIdentityAsync(Guid userId, string pseudonym, CancellationToken ct);

    /// <summary>Вболівальники Ticketing без активності з указаної дати (строк зберігання).</summary>
    /// <param name="before">Межа неактивності.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<IReadOnlyList<Guid>> InactiveFansAsync(DateTimeOffset before, CancellationToken ct);
}

/// <summary>Параметри доступу Core до внутрішніх API інших сервісів.</summary>
public sealed class PrivacyRemoteOptions
{
    /// <summary>Адреса Identity для отримання токена (<c>/connect/token</c>) і внутрішніх ендпоїнтів.</summary>
    public string IdentityUrl { get; set; } = "http://identity:8080";
    /// <summary>Адреса Ticketing.</summary>
    public string TicketingUrl { get; set; } = "http://ticketing:8080";
    /// <summary>Ідентифікатор клієнта сервісу.</summary>
    public string ClientId { get; set; } = "core-svc";
    /// <summary>Секрет клієнта сервісу.</summary>
    public string ClientSecret { get; set; } = "dev-secret-change-me";
}

/// <summary>HTTP-клієнт внутрішніх API з токеном client credentials (scope <c>privacy.internal</c>).</summary>
/// <param name="http">HTTP-клієнт.</param>
/// <param name="o">Параметри.</param>
internal sealed class HttpRemotePersonalData(HttpClient http, PrivacyRemoteOptions o) : IRemotePersonalData
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static string? _token;
    private static DateTimeOffset _expires;

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        if (_token is not null && _expires > DateTimeOffset.UtcNow.AddMinutes(1)) return _token;
        await Gate.WaitAsync(ct);
        try
        {
            if (_token is not null && _expires > DateTimeOffset.UtcNow.AddMinutes(1)) return _token;
            var r = await http.PostAsync($"{o.IdentityUrl.TrimEnd('/')}/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["grant_type"] = "client_credentials", ["client_id"] = o.ClientId, ["client_secret"] = o.ClientSecret, ["scope"] = "privacy.internal" }), ct);
            r.EnsureSuccessStatusCode();
            var j = await r.Content.ReadFromJsonAsync<JsonObject>(ct) ?? throw new InvalidOperationException("Порожня відповідь токена");
            _token = j["access_token"]!.GetValue<string>();
            _expires = DateTimeOffset.UtcNow.AddSeconds(j["expires_in"]?.GetValue<int>() ?? 300);
            return _token;
        }
        finally { Gate.Release(); }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod m, string url, object? body, CancellationToken ct)
    {
        var req = new HttpRequestMessage(m, url) { Content = body is null ? null : JsonContent.Create(body) };
        req.Headers.Authorization = new("Bearer", await TokenAsync(ct));
        return await http.SendAsync(req, ct);
    }

    private async Task<JsonObject?> ExportAsync(string baseUrl, Guid id, CancellationToken ct)
    {
        var r = await SendAsync(HttpMethod.Get, $"{baseUrl.TrimEnd('/')}/internal/v1/privacy/subjects/{id}/export", null, ct);
        if (r.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadFromJsonAsync<JsonObject>(ct);
    }

    private async Task<int> AnonymizeAsync(string baseUrl, Guid id, string pseudonym, CancellationToken ct)
    {
        var r = await SendAsync(HttpMethod.Post, $"{baseUrl.TrimEnd('/')}/internal/v1/privacy/subjects/{id}/anonymize", new { pseudonym }, ct);
        if (r.StatusCode == System.Net.HttpStatusCode.NotFound) return 0;
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonObject>(ct))?["changed"]?.GetValue<int>() ?? 0;
    }

    /// <inheritdoc />
    public Task<JsonObject?> ExportTicketingAsync(Guid fanId, CancellationToken ct) => ExportAsync(o.TicketingUrl, fanId, ct);

    /// <inheritdoc />
    public Task<JsonObject?> ExportIdentityAsync(Guid userId, CancellationToken ct) => ExportAsync(o.IdentityUrl, userId, ct);

    /// <inheritdoc />
    public Task<int> AnonymizeTicketingAsync(Guid fanId, string pseudonym, CancellationToken ct) => AnonymizeAsync(o.TicketingUrl, fanId, pseudonym, ct);

    /// <inheritdoc />
    public Task<int> AnonymizeIdentityAsync(Guid userId, string pseudonym, CancellationToken ct) => AnonymizeAsync(o.IdentityUrl, userId, pseudonym, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> InactiveFansAsync(DateTimeOffset before, CancellationToken ct)
    {
        var r = await SendAsync(HttpMethod.Get, $"{o.TicketingUrl.TrimEnd('/')}/internal/v1/privacy/inactive-fans?before={Uri.EscapeDataString(before.ToString("O"))}", null, ct);
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadFromJsonAsync<List<Guid>>(ct) ?? [];
    }
}

/// <summary>Тіло створення запиту суб'єкта даних.</summary>
/// <param name="SubjectType">Player, Staff або Fan.</param>
/// <param name="SubjectId">Ідентифікатор суб'єкта.</param>
/// <param name="Kind">Export або Anonymize.</param>
/// <param name="Reason">Підстава запиту (необов'язково).</param>
public sealed record CreateDataSubjectRequest(SubjectType SubjectType, Guid SubjectId, RequestKind Kind, string? Reason);

/// <summary>Запит суб'єкта даних у відповідях API.</summary>
/// <param name="Id">Запит.</param>
/// <param name="SubjectType">Тип суб'єкта.</param>
/// <param name="SubjectId">Суб'єкт.</param>
/// <param name="Kind">Вид.</param>
/// <param name="Status">Стан.</param>
/// <param name="Source">Джерело.</param>
/// <param name="RequestedBy">Ініціатор.</param>
/// <param name="RequestedAt">Створено.</param>
/// <param name="CompletedAt">Виконано.</param>
/// <param name="MedicalConfirmedBy">Хто підтвердив медичну частину.</param>
/// <param name="Summary">Підсумок без персональних даних.</param>
/// <param name="Error">Помилка.</param>
/// <param name="DownloadUrl">Підписане посилання на архів (лише для виконаного експорту; Admin).</param>
/// <param name="DownloadExpiresAt">Коли посилання спливає.</param>
public sealed record DataSubjectRequestDto(Guid Id, SubjectType SubjectType, Guid SubjectId, RequestKind Kind, RequestStatus Status, string Source,
    Guid? RequestedBy, DateTimeOffset RequestedAt, DateTimeOffset? CompletedAt, Guid? MedicalConfirmedBy, JsonNode? Summary, string? Error,
    string? DownloadUrl, DateTimeOffset? DownloadExpiresAt);

/// <summary>Виконання запитів суб'єктів даних: збирає експорт з усіх сервісів і розділів, анонімізує каскадом.</summary>
/// <param name="db">Контекст Privacy.</param>
/// <param name="contributors">Учасники — модулі Core з персональними даними.</param>
/// <param name="remote">Доступ до Ticketing і Identity.</param>
/// <param name="storage">Об'єктне сховище архівів.</param>
/// <param name="cfg">Конфігурація.</param>
/// <param name="log">Журнал.</param>
internal sealed class PrivacyService(PrivacyDbContext db, IEnumerable<IPersonalDataContributor> contributors, IRemotePersonalData remote,
    IObjectStorage storage, IConfiguration cfg, ILogger<PrivacyService> log)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Стабільний псевдонім суб'єкта (хеш із сіллю; без прив'язки до імені).</summary>
    /// <param name="id">Ідентифікатор суб'єкта.</param>
    public string Pseudonym(Guid id)
    {
        var salt = cfg["Privacy:PseudonymSalt"] ?? "football-club-dev-salt";
        return "anon-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{salt}:{id}")))[..10].ToLowerInvariant();
    }

    /// <summary>Створює запит і, якщо немає потреби в медичному підтвердженні, виконує його одразу.</summary>
    /// <param name="type">Тип суб'єкта.</param>
    /// <param name="id">Суб'єкт.</param>
    /// <param name="kind">Вид запиту.</param>
    /// <param name="by">Ініціатор (<c>null</c> — система).</param>
    /// <param name="source">Джерело.</param>
    /// <param name="reason">Підстава.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<Result<DataSubjectRequest>> CreateAsync(SubjectType type, Guid id, RequestKind kind, Guid? by, string source, string? reason, CancellationToken ct)
    {
        if (id == Guid.Empty) return Result<DataSubjectRequest>.Failure(Error.Validation("privacy.subject.invalid", "Не вказано суб'єкта"));
        if (!await ExistsAsync(type, id, ct)) return Result<DataSubjectRequest>.Failure(Error.NotFound("privacy.subject.not_found", "Суб'єкта не знайдено"));
        var r = new DataSubjectRequest { SubjectType = type, SubjectId = id, Kind = kind, RequestedBy = by, Source = source, Reason = reason };
        var medicalPart = kind == RequestKind.Export && type == SubjectType.Player && contributors.Any(c => c.IsMedical);
        r.Status = medicalPart ? RequestStatus.AwaitingMedicalConfirmation : RequestStatus.Pending;
        db.Requests.Add(r);
        await db.SaveChangesAsync(ct);
        if (!medicalPart) await RunAsync(r, ct);
        return Result<DataSubjectRequest>.Success(r);
    }

    private async Task<bool> ExistsAsync(SubjectType type, Guid id, CancellationToken ct)
    {
        if (type != SubjectType.Fan)
        {
            foreach (var c in contributors.Where(c => !c.IsMedical))
                if (await c.ExportAsync(type, id, ct) is not null) return true;
            return false;
        }
        return await remote.ExportTicketingAsync(id, ct) is not null || await remote.ExportIdentityAsync(id, ct) is not null;
    }

    /// <summary>Підтверджує медичну частину експорту користувачем ролі Medical і виконує запит.</summary>
    /// <param name="id">Запит.</param>
    /// <param name="by">Користувач Medical.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<Result<DataSubjectRequest>> ConfirmMedicalAsync(Guid id, Guid? by, CancellationToken ct)
    {
        var r = await db.Requests.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return Result<DataSubjectRequest>.Failure(Error.NotFound("privacy.request.not_found", "Запит не знайдено"));
        if (r.Status != RequestStatus.AwaitingMedicalConfirmation) return Result<DataSubjectRequest>.Failure(Error.Unprocessable("privacy.request.not_awaiting", "Запит не чекає медичного підтвердження"));
        r.MedicalConfirmedBy = by; r.MedicalConfirmedAt = DateTimeOffset.UtcNow; r.Status = RequestStatus.Pending;
        await db.SaveChangesAsync(ct);
        await RunAsync(r, ct);
        return Result<DataSubjectRequest>.Success(r);
    }

    /// <summary>Виконує запит; помилка переводить його у стан Failed без втрати інших даних.</summary>
    /// <param name="r">Запит.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task RunAsync(DataSubjectRequest r, CancellationToken ct)
    {
        try
        {
            var summary = r.Kind == RequestKind.Export ? await ExportAsync(r, ct) : await AnonymizeAsync(r, ct);
            r.Summary = summary.ToJsonString(); r.Status = RequestStatus.Completed; r.CompletedAt = DateTimeOffset.UtcNow; r.Error = null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Запит суб'єкта даних {Request} не виконано", r.Id);
            r.Status = RequestStatus.Failed; r.Error = ex.GetType().Name;
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task<JsonObject> ExportAsync(DataSubjectRequest r, CancellationToken ct)
    {
        var sections = new JsonObject();
        var included = new JsonArray();
        foreach (var c in contributors)
        {
            if (c.IsMedical && r.MedicalConfirmedBy is null) continue;
            if (await c.ExportAsync(r.SubjectType, r.SubjectId, ct) is { } part) { sections[c.Section] = part; included.Add(c.Section); }
        }
        var userId = r.SubjectType == SubjectType.Fan ? r.SubjectId : await LinkedUserAsync(r, ct);
        if (r.SubjectType == SubjectType.Fan && await remote.ExportTicketingAsync(r.SubjectId, ct) is { } t) { sections["ticketing"] = t; included.Add("ticketing"); }
        if (userId is { } u && await remote.ExportIdentityAsync(u, ct) is { } i) { sections["identity"] = i; included.Add("identity"); }
        var archive = new JsonObject
        {
            ["subject"] = new JsonObject { ["type"] = r.SubjectType.ToString(), ["id"] = r.SubjectId },
            ["requestId"] = r.Id, ["generatedAt"] = DateTimeOffset.UtcNow, ["medicalIncluded"] = r.MedicalConfirmedBy is not null, ["sections"] = sections,
        };
        r.ArchiveKey = $"privacy/{r.Id}.json";
        await using var ms = new MemoryStream(Encoding.UTF8.GetBytes(archive.ToJsonString(Json)));
        await storage.PutAsync(r.ArchiveKey, ms, "application/json", ct);
        return new JsonObject { ["sections"] = included, ["medicalIncluded"] = r.MedicalConfirmedBy is not null };
    }

    private async Task<Guid?> LinkedUserAsync(DataSubjectRequest r, CancellationToken ct)
    {
        foreach (var c in contributors)
            if (await c.LinkedUserIdAsync(r.SubjectType, r.SubjectId, ct) is { } u) return u;
        return null;
    }

    private async Task<JsonObject> AnonymizeAsync(DataSubjectRequest r, CancellationToken ct)
    {
        var pseudonym = Pseudonym(r.SubjectId);
        var userId = r.SubjectType == SubjectType.Fan ? r.SubjectId : await LinkedUserAsync(r, ct);
        var changed = new JsonObject();
        foreach (var c in contributors)
        {
            var n = await c.AnonymizeAsync(r.SubjectType, r.SubjectId, pseudonym, ct);
            if (n > 0) changed[c.Section] = n;
        }
        if (r.SubjectType == SubjectType.Fan) changed["ticketing"] = await remote.AnonymizeTicketingAsync(r.SubjectId, pseudonym, ct);
        if (userId is { } u) changed["identity"] = await remote.AnonymizeIdentityAsync(u, pseudonym, ct);
        return new JsonObject { ["changed"] = changed, ["medicalRetained"] = r.SubjectType == SubjectType.Player };
    }

    /// <summary>Щоденне завдання строків зберігання: створює й виконує запити Anonymize для суб'єктів, чий строк минув. Медичні дані не чіпаються.</summary>
    /// <param name="today">Поточна дата.</param>
    /// <param name="retention">Джерела кандидатів серед модулів Core.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<int> RunRetentionAsync(DateOnly today, IEnumerable<IRetentionSource> retention, CancellationToken ct)
    {
        var staffYears = cfg.GetValue("Privacy:StaffRetentionYears", 5);
        var fanYears = cfg.GetValue("Privacy:FanInactiveYears", 3);
        var candidates = new List<RetentionCandidate>();
        foreach (var s in retention) candidates.AddRange(await s.ExpiredAsync(today.AddYears(-staffYears), ct));
        var before = new DateTimeOffset(today.AddYears(-fanYears).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        candidates.AddRange((await remote.InactiveFansAsync(before, ct)).Select(f => new RetentionCandidate(SubjectType.Fan, f)));
        var done = 0;
        foreach (var c in candidates.Distinct())
        {
            if (await db.Requests.AnyAsync(x => x.SubjectType == c.Type && x.SubjectId == c.SubjectId && x.Kind == RequestKind.Anonymize && x.Status != RequestStatus.Failed, ct)) continue;
            var res = await CreateAsync(c.Type, c.SubjectId, RequestKind.Anonymize, null, "Retention", "Строк зберігання минув", ct);
            if (res.IsSuccess && res.Value!.Status == RequestStatus.Completed) done++;
        }
        return done;
    }

    /// <summary>Підписане посилання на архів експорту.</summary>
    /// <param name="r">Виконаний запит експорту.</param>
    public SignedUrl? DownloadUrl(DataSubjectRequest r) =>
        r is { Kind: RequestKind.Export, Status: RequestStatus.Completed, ArchiveKey: { } k } ? storage.CreateDownloadUrl(k, TimeSpan.FromMinutes(15), $"personal-data-{r.Id}.json") : null;
}

/// <summary>Щоденне завдання строків зберігання персональних даних: 3 роки неактивності вболівальників, 5 років після завершення відносин із працівниками й гравцями.</summary>
/// <param name="scopes">Фабрика областей DI.</param>
/// <param name="cfg">Конфігурація (<c>Privacy:WorkerEnabled</c>).</param>
/// <param name="log">Журнал.</param>
internal sealed class RetentionWorker(IServiceScopeFactory scopes, IConfiguration cfg, ILogger<RetentionWorker> log) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!cfg.GetValue("Privacy:WorkerEnabled", true)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var n = await scope.ServiceProvider.GetRequiredService<PrivacyService>()
                    .RunRetentionAsync(DateOnly.FromDateTime(DateTime.UtcNow), scope.ServiceProvider.GetServices<IRetentionSource>(), stoppingToken);
                if (n > 0) log.LogInformation("Анонімізовано за строками зберігання: {Count}", n);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { log.LogWarning(ex, "Завдання строків зберігання не виконано, повтор через добу"); }
            try { await Task.Delay(TimeSpan.FromHours(24), stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}

/// <summary>Підключення модуля Privacy до хоста Core.</summary>
public static class PrivacyModuleExtensions
{
    /// <summary>Підключає БД модуля, сервіс запитів, клієнт інших сервісів і щоденне завдання.</summary>
    /// <param name="services">Колекція сервісів.</param>
    /// <param name="configuration">Конфігурація (секція <c>Privacy</c>).</param>
    public static IServiceCollection AddPrivacyModule(this IServiceCollection services, IConfiguration configuration)
    {
        var opts = new PrivacyRemoteOptions();
        configuration.GetSection("Privacy:Remote").Bind(opts);
        if (configuration["Privacy:Remote:IdentityUrl"] is null && configuration["Auth:Authority"] is { Length: > 0 } a) opts.IdentityUrl = a;
        services.AddSingleton(opts);
        services.AddHttpClient<IRemotePersonalData, HttpRemotePersonalData>();
        services.AddScoped<PrivacyService>();
        services.AddHostedService<RetentionWorker>();
        return services.AddModuleDatabase<PrivacyDbContext>(configuration, PrivacyModuleInfo.Schema, o => new PrivacyDbContext(o));
    }

    private static DataSubjectRequestDto ToDto(DataSubjectRequest r, SignedUrl? url) => new(r.Id, r.SubjectType, r.SubjectId, r.Kind, r.Status, r.Source,
        r.RequestedBy, r.RequestedAt, r.CompletedAt, r.MedicalConfirmedBy, r.Summary is null ? null : JsonNode.Parse(r.Summary), r.Error, url?.Url, url?.ExpiresAt);

    /// <summary>Мапить <c>/api/v1/admin/data-subject-requests</c> (створення — Admin+MFA; медичне підтвердження — Medical+MFA).</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static void MapPrivacyEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/admin/data-subject-requests");

        g.MapPost("", async (CreateDataSubjectRequest body, PrivacyService svc, PrivacyDbContext db, ICurrentUser me, HttpContext http, CancellationToken ct) =>
        {
            var res = await svc.CreateAsync(body.SubjectType, body.SubjectId, body.Kind, me.UserId, "Manual", body.Reason, ct);
            if (!res.IsSuccess) return ApiResults.Problem(res.Error!);
            db.LogAccess(me, "DataSubjectRequest", res.Value!.Id.ToString(), body.Kind.ToString()); await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/admin/data-subject-requests/{res.Value.Id}", ToDto(res.Value, null));
        }).RequireAuthorization(Policies.AdminOnly);

        g.MapPost("retention/run", async (PrivacyService svc, IEnumerable<IRetentionSource> sources, CancellationToken ct) =>
            Results.Ok(new { anonymized = await svc.RunRetentionAsync(DateOnly.FromDateTime(DateTime.UtcNow), sources, ct) })).RequireAuthorization(Policies.AdminOnly);

        g.MapGet("", async (RequestStatus? status, HttpContext http, PrivacyDbContext db, CancellationToken ct) =>
        {
            var medicalOnly = !http.User.RolesOf().Contains(Roles.Admin);
            var q = db.Requests.AsNoTracking().AsQueryable();
            if (medicalOnly) q = q.Where(r => r.Status == RequestStatus.AwaitingMedicalConfirmation);
            else if (status is { } s) q = q.Where(r => r.Status == s);
            var rows = await q.OrderByDescending(r => r.RequestedAt).Take(200).ToListAsync(ct);
            return Results.Ok(rows.Select(r => ToDto(r, null)));
        }).RequireAuthorization(Policies.DataSubjectRead);

        g.MapGet("{id:guid}", async (Guid id, HttpContext http, PrivacyDbContext db, PrivacyService svc, ICurrentUser me, CancellationToken ct) =>
        {
            var r = await db.Requests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (r is null) return ApiResults.Problem(Error.NotFound("privacy.request.not_found", "Запит не знайдено"));
            var admin = http.User.RolesOf().Contains(Roles.Admin);
            if (!admin && r.Status != RequestStatus.AwaitingMedicalConfirmation) return ApiResults.Problem(Error.Forbidden("privacy.request.forbidden", "Запит недоступний"));
            var url = admin ? svc.DownloadUrl(r) : null;
            if (url is not null) { db.LogAccess(me, "DataSubjectArchive", id.ToString(), "Download"); await db.SaveChangesAsync(ct); }
            return Results.Ok(ToDto(r, url));
        }).RequireAuthorization(Policies.DataSubjectRead);

        g.MapPost("{id:guid}/confirm-medical", async (Guid id, PrivacyService svc, PrivacyDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var res = await svc.ConfirmMedicalAsync(id, me.UserId, ct);
            if (!res.IsSuccess) return ApiResults.Problem(res.Error!);
            db.LogAccess(me, "DataSubjectRequest", id.ToString(), "ConfirmMedical"); await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(res.Value!, null));
        }).RequireAuthorization(Policies.MedicalConfirm);
    }
}
