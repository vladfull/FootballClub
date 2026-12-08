using System.Diagnostics.Metrics;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Team.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FootballClub.Core.Modules.Training;

/// <summary>Метрики модуля Training: <c>import_rows_failed_total</c>.</summary>
public static class TrainingMetrics
{
    /// <summary>Назва метра для підключення до OpenTelemetry.</summary>
    public const string MeterName = "FootballClub.Training";

    private static readonly Meter Meter = new(MeterName);

    /// <summary>Лічильник рядків імпорту навантаження з помилками.</summary>
    public static readonly Counter<long> ImportRowsFailed = Meter.CreateCounter<long>("import_rows_failed_total");
}

/// <summary>Один запис навантаження гравця від джерела (CSV чи API) до зіставлення з гравцем.</summary>
/// <param name="Row">Номер рядка у файлі (для API — порядковий номер).</param>
/// <param name="ExternalId">Ідентифікатор гравця у системі провайдера.</param>
/// <param name="Date">Дата сесії.</param>
/// <param name="SessionType">Тип сесії.</param>
/// <param name="DurationMin">Тривалість, хв.</param>
/// <param name="TotalDistanceM">Загальна дистанція, м.</param>
/// <param name="HsrDistanceM">Дистанція високої швидкості, м.</param>
/// <param name="SprintCount">Кількість спринтів.</param>
/// <param name="Accelerations">Прискорення.</param>
/// <param name="PlayerLoad">Player load.</param>
/// <param name="Rpe">RPE (1–10), необов'язковий.</param>
public sealed record TrackingRecord(int Row, string ExternalId, DateOnly Date, string SessionType, int DurationMin, int TotalDistanceM,
    int HsrDistanceM, int SprintCount, int Accelerations, decimal PlayerLoad, decimal? Rpe);

/// <summary>Провайдер даних трекінгу (GPS) через API; реальна інтеграція підключається замість <see cref="FakeTrackingProvider"/>.</summary>
public interface ITrackingProvider
{
    /// <summary>Назва провайдера (збігається з <c>provider</c> у <c>team.player_external_ids</c>).</summary>
    string Name { get; }

    /// <summary>Повертає записи навантаження за період.</summary>
    /// <param name="from">Початок періоду (включно).</param>
    /// <param name="to">Кінець періоду (включно).</param>
    /// <param name="ct">Токен скасування.</param>
    Task<IReadOnlyList<TrackingRecord>> FetchAsync(DateOnly from, DateOnly to, CancellationToken ct);
}

/// <summary>Детермінований імітатор GPS-провайдера для демонстрації та тестів: генерує дані для демо-ідентифікаторів без мережі.</summary>
public sealed class FakeTrackingProvider : ITrackingProvider
{
    /// <summary>Ідентифікатори демо-гравців у системі провайдера (див. сид модуля Team).</summary>
    public static readonly string[] DemoExternalIds = ["FT-01", "FT-04", "FT-08", "FT-09", "U19-11", "U19-06"];

    /// <inheritdoc />
    public string Name => "GPS";

    /// <inheritdoc />
    public Task<IReadOnlyList<TrackingRecord>> FetchAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var list = new List<TrackingRecord>();
        var row = 1;
        for (var d = from; d <= to; d = d.AddDays(1))
            foreach (var id in DemoExternalIds)
            {
                var h = Hash(id, d);
                if (h % 7 == 0) continue;
                var minutes = 60 + (int)(h % 36);
                var rpe = 3 + (int)(h / 7 % 6);
                list.Add(new TrackingRecord(row++, id, d, "Training", minutes, 5000 + (int)(h % 4000), 300 + (int)(h % 500), (int)(h % 12), 20 + (int)(h % 40),
                    300 + h % 400, rpe));
            }
        return Task.FromResult<IReadOnlyList<TrackingRecord>>(list);
    }

    private static uint Hash(string id, DateOnly d)
    {
        uint h = 2166136261;
        foreach (var c in id) h = (h ^ c) * 16777619;
        return (h ^ (uint)d.DayNumber) * 16777619 % 1000003;
    }
}

/// <summary>Помилка рядка імпорту.</summary>
/// <param name="Row">Номер рядка (для CSV — рядок файлу, заголовок = 1).</param>
/// <param name="Code">Машинний код помилки.</param>
/// <param name="Message">Опис.</param>
public sealed record ImportRowError(int Row, string Code, string Message);

/// <summary>Звіт про імпорт.</summary>
/// <param name="Id">Ідентифікатор пакета.</param>
/// <param name="Source">Джерело.</param>
/// <param name="ImportedAt">Коли імпортовано.</param>
/// <param name="RowsTotal">Усього рядків.</param>
/// <param name="RowsOk">Успішних.</param>
/// <param name="RowsFailed">З помилками.</param>
/// <param name="Errors">Помилки рядків.</param>
public sealed record ImportReportDto(Guid Id, LoadSource Source, DateTimeOffset ImportedAt, int RowsTotal, int RowsOk, int RowsFailed, IReadOnlyList<ImportRowError> Errors);

/// <summary>Тіло запиту імпорту з API провайдера.</summary>
/// <param name="Source">Джерело (<c>Api</c>).</param>
/// <param name="From">Початок періоду.</param>
/// <param name="To">Кінець періоду.</param>
public sealed record ApiImportRequest(string? Source, DateOnly From, DateOnly To);

/// <summary>Рядок навантаження у відповіді API.</summary>
/// <param name="Date">Дата.</param>
/// <param name="SessionType">Тип сесії.</param>
/// <param name="SessionId">Тренування, до якого віднесено рядок.</param>
/// <param name="DurationMin">Тривалість, хв.</param>
/// <param name="TotalDistanceM">Дистанція, м.</param>
/// <param name="HsrDistanceM">Дистанція високої швидкості, м.</param>
/// <param name="SprintCount">Спринти.</param>
/// <param name="Accelerations">Прискорення.</param>
/// <param name="PlayerLoad">Player load.</param>
/// <param name="Rpe">RPE.</param>
/// <param name="SessionLoad">Навантаження сесії (RPE × хв).</param>
/// <param name="Source">Джерело.</param>
public sealed record LoadRowDto(DateOnly Date, string SessionType, Guid? SessionId, int DurationMin, int TotalDistanceM, int HsrDistanceM, int SprintCount,
    int Accelerations, decimal PlayerLoad, decimal? Rpe, decimal SessionLoad, LoadSource Source);

/// <summary>Сумарне навантаження гравця за день.</summary>
/// <param name="Date">Дата.</param>
/// <param name="SessionLoad">Сума навантаження сесій.</param>
/// <param name="Minutes">Сума хвилин.</param>
public sealed record DailyLoadDto(DateOnly Date, decimal SessionLoad, int Minutes);

/// <summary>Навантаження гравця за період.</summary>
/// <param name="PlayerId">Гравець.</param>
/// <param name="From">Початок.</param>
/// <param name="To">Кінець.</param>
/// <param name="Items">Рядки навантаження.</param>
/// <param name="Daily">Підсумки за днями.</param>
public sealed record PlayerLoadDto(Guid PlayerId, DateOnly From, DateOnly To, IReadOnlyList<LoadRowDto> Items, IReadOnlyList<DailyLoadDto> Daily);

/// <summary>Розбір CSV, валідація рядків і запис навантаження.</summary>
public static class LoadImportCsv
{
    /// <summary>Обов'язкові колонки заголовка.</summary>
    public static readonly string[] Columns =
        ["player_external_id", "date", "session_type", "duration_min", "total_distance_m", "hsr_distance_m", "sprint_count", "accelerations", "player_load", "rpe"];

    /// <summary>Максимальний розмір файлу, байт.</summary>
    public const int MaxBytes = 5 * 1024 * 1024;

    /// <summary>Максимальна кількість рядків даних.</summary>
    public const int MaxRows = 50_000;

    /// <summary>Розбиває текст CSV на рядки полів (роздільник <c>;</c> чи <c>,</c> за заголовком; лапки <c>"</c> підтримуються).</summary>
    /// <param name="text">Вміст файлу.</param>
    public static List<(int Line, string[] Fields)> Parse(string text)
    {
        text = text.TrimStart('﻿');
        var firstLine = text.Split('\n', 2)[0];
        var delimiter = firstLine.Count(c => c == ';') >= firstLine.Count(c => c == ',') ? ';' : ',';
        var rows = new List<(int, string[])>();
        var fields = new List<string>(); var sb = new StringBuilder(); var quoted = false; var line = 1; var rowLine = 1; var any = false;
        void EndField() { fields.Add(sb.ToString().Trim()); sb.Clear(); }
        void EndRow() { EndField(); if (any || fields.Count > 1) rows.Add((rowLine, fields.ToArray())); fields.Clear(); any = false; }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else { sb.Append(c); if (c == '\n') line++; }
            }
            else if (c == '"') { quoted = true; any = true; }
            else if (c == delimiter) { EndField(); any = true; }
            else if (c == '\r') { }
            else if (c == '\n') { EndRow(); line++; rowLine = line; }
            else { sb.Append(c); if (!char.IsWhiteSpace(c)) any = true; }
        }
        if (sb.Length > 0 || fields.Count > 0 || any) EndRow();
        return rows;
    }

    private static bool Int(string s, int min, int max, out int v) =>
        int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v >= min && v <= max;

    /// <summary>Перетворює поля рядка на запис або повертає помилку валідації.</summary>
    /// <param name="line">Номер рядка файлу.</param>
    /// <param name="f">Поля у порядку <see cref="Columns"/> (за заголовком).</param>
    /// <param name="today">Поточна дата (майбутні дати відхиляються).</param>
    public static (TrackingRecord? Record, ImportRowError? Error) ToRecord(int line, IReadOnlyDictionary<string, string> f, DateOnly today)
    {
        ImportRowError E(string code, string msg) => new(line, code, msg);
        var id = f["player_external_id"];
        if (string.IsNullOrWhiteSpace(id)) return (null, E("import.player_external_id_required", "Порожній player_external_id"));
        if (!DateOnly.TryParseExact(f["date"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return (null, E("import.date_invalid", "Дата має бути у форматі yyyy-MM-dd"));
        if (date > today) return (null, E("import.date_in_future", "Дата не може бути в майбутньому"));
        var type = f["session_type"];
        if (string.IsNullOrWhiteSpace(type) || type.Length > 40) return (null, E("import.session_type_invalid", "session_type обов'язковий (до 40 символів)"));
        if (!Int(f["duration_min"], 1, 300, out var dur)) return (null, E("import.duration_invalid", "duration_min має бути цілим 1–300"));
        if (!Int(f["total_distance_m"], 0, 100_000, out var dist)) return (null, E("import.distance_invalid", "total_distance_m має бути цілим 0–100000"));
        if (!Int(f["hsr_distance_m"], 0, 100_000, out var hsr)) return (null, E("import.hsr_invalid", "hsr_distance_m має бути цілим 0–100000"));
        if (!Int(f["sprint_count"], 0, 1000, out var sprints)) return (null, E("import.sprints_invalid", "sprint_count має бути цілим 0–1000"));
        if (!Int(f["accelerations"], 0, 5000, out var acc)) return (null, E("import.accelerations_invalid", "accelerations має бути цілим 0–5000"));
        if (!decimal.TryParse(f["player_load"], NumberStyles.Number, CultureInfo.InvariantCulture, out var load) || load < 0 || load > 100_000)
            return (null, E("import.player_load_invalid", "player_load має бути числом ≥ 0 (десяткова крапка)"));
        decimal? rpe = null;
        if (!string.IsNullOrWhiteSpace(f["rpe"]))
        {
            if (!decimal.TryParse(f["rpe"], NumberStyles.Number, CultureInfo.InvariantCulture, out var r) || r < 1 || r > 10)
                return (null, E("import.rpe_invalid", "rpe має бути числом 1–10"));
            rpe = r;
        }
        return (new TrackingRecord(line, id, date, type.Trim(), dur, dist, hsr, sprints, acc, load, rpe), null);
    }
}

/// <summary>Сервіс запису навантаження: зіставлення гравців, дедуплікація, звіт пакета.</summary>
internal static class LoadImporter
{
    /// <summary>Ключ дедуплікації: гравець + дата + тип сесії + джерело (unique-індекс <c>load_metrics</c>); повторний імпорт оновлює рядок.</summary>
    public static async Task<ImportBatch> RunAsync(TrainingDbContext db, IPlayerDirectory dir, ClaimsPrincipal user, LoadSource source, string provider,
        IReadOnlyList<TrackingRecord> records, List<ImportRowError> preErrors, int rowsTotal, string? hash, CancellationToken ct)
    {
        var errors = new List<ImportRowError>(preErrors);
        var resolved = await dir.ResolveExternalAsync(provider, records.Select(r => r.ExternalId).Distinct().ToList(), ct);
        var scope = TrainingAccess.ScopeOf(user);
        var batch = new ImportBatch { Source = source, ImportedBy = user.UserIdOf() ?? Guid.Empty, RowsTotal = rowsTotal, ContentHash = hash };
        var seen = new HashSet<(Guid, DateOnly, string)>();
        var ok = new List<(PlayerBrief P, TrackingRecord R)>();
        foreach (var r in records)
        {
            if (!resolved.TryGetValue(r.ExternalId, out var p)) { errors.Add(new(r.Row, "import.player_unknown", $"Невідомий гравець: {r.ExternalId}")); continue; }
            if (scope is not null && !scope.Contains(p.TeamId)) { errors.Add(new(r.Row, "import.player_out_of_scope", $"Гравець {r.ExternalId} не з ваших команд")); continue; }
            if (!seen.Add((p.Id, r.Date, r.SessionType.ToLowerInvariant()))) { errors.Add(new(r.Row, "import.duplicate_in_file", "Дублікат (гравець, дата, тип сесії) у файлі")); continue; }
            ok.Add((p, r));
        }

        var playerIds = ok.Select(x => x.P.Id).Distinct().ToList();
        var dates = ok.Select(x => x.R.Date).Distinct().ToList();
        var existing = playerIds.Count == 0 ? [] : await db.LoadMetrics.Where(m => m.Source == source && playerIds.Contains(m.PlayerId) && dates.Contains(m.Date)).ToListAsync(ct);
        var byKey = existing.ToDictionary(m => (m.PlayerId, m.Date, m.SessionType.ToLowerInvariant()));
        var teams = ok.Select(x => x.P.TeamId).Distinct().ToList();
        var minDate = dates.Count == 0 ? default : dates.Min(); var maxDate = dates.Count == 0 ? default : dates.Max();
        var from = new DateTimeOffset(minDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(-1);
        var to = new DateTimeOffset(maxDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(2);
        var sessions = teams.Count == 0 ? [] : await db.Sessions.AsNoTracking().Where(s => teams.Contains(s.TeamId) && s.Status != SessionStatus.Cancelled && s.StartsAt >= from && s.StartsAt < to)
            .OrderBy(s => s.StartsAt).ToListAsync(ct);

        foreach (var (p, r) in ok)
        {
            var key = (p.Id, r.Date, r.SessionType.ToLowerInvariant());
            var sessionId = sessions.FirstOrDefault(s => s.TeamId == p.TeamId && DateOnly.FromDateTime(s.StartsAt.UtcDateTime) == r.Date
                && string.Equals(s.Type, r.SessionType, StringComparison.OrdinalIgnoreCase))?.Id;
            if (!byKey.TryGetValue(key, out var m)) { m = new LoadMetric { PlayerId = p.Id, Date = r.Date, SessionType = r.SessionType, Source = source }; db.LoadMetrics.Add(m); }
            m.SessionId = sessionId; m.DurationMin = r.DurationMin; m.TotalDistanceM = r.TotalDistanceM; m.HsrDistanceM = r.HsrDistanceM; m.SprintCount = r.SprintCount;
            m.Accelerations = r.Accelerations; m.PlayerLoad = r.PlayerLoad; m.Rpe = r.Rpe; m.SessionLoad = r.Rpe is { } rpe ? rpe * r.DurationMin : 0; m.ImportBatchId = batch.Id;
        }
        batch.RowsOk = ok.Count; batch.RowsFailed = errors.Count;
        errors.Sort((a, b) => a.Row.CompareTo(b.Row));
        batch.Errors = JsonSerializer.Serialize(errors.Take(1000));
        db.ImportBatches.Add(batch);
        await db.SaveChangesAsync(ct);
        await LoadFlags.RecalculateAsync(db, ok.Select(x => (x.P.Id, x.R.Date)).ToList(), DateOnly.FromDateTime(DateTime.UtcNow), ct);
        if (errors.Count > 0) TrainingMetrics.ImportRowsFailed.Add(errors.Count, new KeyValuePair<string, object?>("source", source.ToString()));
        return batch;
    }

}

/// <summary>Ендпоїнти імпорту й читання навантаження.</summary>
public static class LoadImportEndpoints
{
    private static ImportReportDto ToDto(ImportBatch b) => new(b.Id, b.Source, b.ImportedAt, b.RowsTotal, b.RowsOk, b.RowsFailed,
        JsonSerializer.Deserialize<List<ImportRowError>>(b.Errors) ?? []);

    /// <summary>Підключає <c>/api/v1/load-imports</c> і <c>/api/v1/players/{id}/load</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapLoadImportEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/load-imports", Import).RequireAuthorization(p => p.RequireRole(TrainingAccess.Write));

        app.MapGet("/api/v1/load-imports/{id:guid}", async (Guid id, ClaimsPrincipal u, TrainingDbContext db, CancellationToken ct) =>
        {
            var b = await db.ImportBatches.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (b is null) return ApiResults.Problem(Error.NotFound("training.import.not_found", "Пакет імпорту не знайдено"));
            if (b.ImportedBy != u.UserIdOf() && !u.RolesOf().Contains(Roles.Admin)) return ApiResults.Problem(Error.Forbidden("training.import.not_yours", "Звіт доступний лише автору імпорту"));
            return Results.Ok(ToDto(b));
        }).RequireAuthorization(p => p.RequireRole(TrainingAccess.Write.Append(Roles.Admin).ToArray()));

        app.MapGet("/api/v1/load-imports", async (ClaimsPrincipal u, TrainingDbContext db, CancellationToken ct) =>
        {
            var me = u.UserIdOf();
            var admin = u.RolesOf().Contains(Roles.Admin);
            var list = await db.ImportBatches.AsNoTracking().Where(b => admin || b.ImportedBy == me).OrderByDescending(b => b.ImportedAt).Take(20).ToListAsync(ct);
            return Results.Ok(list.Select(ToDto).ToList());
        }).RequireAuthorization(p => p.RequireRole(TrainingAccess.Write.Append(Roles.Admin).ToArray()));

        app.MapGet("/api/v1/players/{id:guid}/load", async (Guid id, ClaimsPrincipal u, TrainingDbContext db, IPlayerDirectory dir, DateOnly from, DateOnly to, CancellationToken ct) =>
        {
            if (to < from || to.DayNumber - from.DayNumber > 366) return ApiResults.Problem(Error.Validation("training.load.period_invalid", "Період: від 1 до 366 днів, from ≤ to"));
            var p = await dir.GetAsync(id, ct);
            if (p is null) return ApiResults.Problem(Error.NotFound("training.player.not_found", "Гравця не знайдено"));
            if (!TrainingAccess.CanAccess(u, p.TeamId)) return ApiResults.Problem(Error.Forbidden("training.team_out_of_scope", "Гравець не належить до ваших команд"));
            var rows = await db.LoadMetrics.AsNoTracking().Where(m => m.PlayerId == id && m.Date >= from && m.Date <= to).OrderBy(m => m.Date).ThenBy(m => m.SessionType).ToListAsync(ct);
            var daily = rows.GroupBy(r => r.Date).Select(g => new DailyLoadDto(g.Key, g.Sum(x => x.SessionLoad), g.Sum(x => x.DurationMin))).ToList();
            return Results.Ok(new PlayerLoadDto(id, from, to, rows.Select(m => new LoadRowDto(m.Date, m.SessionType, m.SessionId, m.DurationMin, m.TotalDistanceM,
                m.HsrDistanceM, m.SprintCount, m.Accelerations, m.PlayerLoad, m.Rpe, m.SessionLoad, m.Source)).ToList(), daily));
        }).RequireAuthorization(p => p.RequireRole(TrainingAccess.Read));
        return app;
    }

    private static async Task<IResult> Import(HttpRequest req, ClaimsPrincipal user, TrainingDbContext db, IPlayerDirectory dir, ITrackingProvider tracking,
        IStaffRealtime realtime, CancellationToken ct)
    {
        ImportBatch batch;
        if (req.HasFormContentType)
        {
            var form = await req.ReadFormAsync(ct);
            var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
            if (file is null || file.Length == 0) return ApiResults.Problem(Error.Validation("import.file_required", "Додайте непорожній CSV-файл (поле file)"));
            if (file.Length > LoadImportCsv.MaxBytes) return ApiResults.Problem(Error.Validation("import.file_too_large", "Файл більший за 5 МБ"));
            byte[] bytes;
            await using (var s = file.OpenReadStream()) { using var ms = new MemoryStream(); await s.CopyToAsync(ms, ct); bytes = ms.ToArray(); }
            string text;
            try { text = new UTF8Encoding(false, true).GetString(bytes); }
            catch (ArgumentException) { return ApiResults.Problem(Error.Validation("import.encoding_invalid", "Файл має бути в кодуванні UTF-8")); }
            var rows = LoadImportCsv.Parse(text);
            if (rows.Count == 0) return ApiResults.Problem(Error.Validation("import.file_empty", "Файл порожній"));
            var header = rows[0].Fields.Select(h => h.Trim().ToLowerInvariant()).ToArray();
            var missing = LoadImportCsv.Columns.Where(c => !header.Contains(c)).ToList();
            if (missing.Count > 0) return ApiResults.Problem(Error.Validation("import.header_invalid", "Відсутні колонки: " + string.Join(", ", missing)));
            if (rows.Count - 1 > LoadImportCsv.MaxRows) return ApiResults.Problem(Error.Validation("import.too_many_rows", $"Максимум {LoadImportCsv.MaxRows} рядків"));
            var provider = form.TryGetValue("provider", out var pv) && !string.IsNullOrWhiteSpace(pv) ? pv.ToString() : "GPS";
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var records = new List<TrackingRecord>(); var errors = new List<ImportRowError>();
            foreach (var (line, fields) in rows.Skip(1))
            {
                if (fields.Length != header.Length) { errors.Add(new(line, "import.columns_mismatch", $"Очікувано {header.Length} полів, отримано {fields.Length}")); continue; }
                var map = header.Zip(fields).ToDictionary(x => x.First, x => x.Second);
                var (rec, err) = LoadImportCsv.ToRecord(line, map, today);
                if (err is not null) errors.Add(err); else records.Add(rec!);
            }
            batch = await LoadImporter.RunAsync(db, dir, user, LoadSource.Csv, provider, records, errors, rows.Count - 1, Convert.ToHexString(SHA256.HashData(bytes)), ct);
        }
        else
        {
            ApiImportRequest? body;
            try { body = await req.ReadFromJsonAsync<ApiImportRequest>(ct); }
            catch (JsonException) { return ApiResults.Problem(Error.Validation("import.body_invalid", "Некоректне тіло запиту")); }
            if (body is null || !string.Equals(body.Source, "Api", StringComparison.OrdinalIgnoreCase))
                return ApiResults.Problem(Error.Validation("import.source_invalid", "Для JSON-запиту вкажіть source = \"Api\", from, to; для CSV — multipart/form-data"));
            if (body.To < body.From || body.To.DayNumber - body.From.DayNumber > 92)
                return ApiResults.Problem(Error.Validation("import.period_invalid", "Період: from ≤ to, не більше 93 днів"));
            var fetched = await tracking.FetchAsync(body.From, body.To, ct);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var errors = new List<ImportRowError>(); var records = new List<TrackingRecord>();
            foreach (var r in fetched)
            {
                var map = new Dictionary<string, string>
                {
                    ["player_external_id"] = r.ExternalId, ["date"] = r.Date.ToString("yyyy-MM-dd"), ["session_type"] = r.SessionType,
                    ["duration_min"] = r.DurationMin.ToString(CultureInfo.InvariantCulture), ["total_distance_m"] = r.TotalDistanceM.ToString(CultureInfo.InvariantCulture),
                    ["hsr_distance_m"] = r.HsrDistanceM.ToString(CultureInfo.InvariantCulture), ["sprint_count"] = r.SprintCount.ToString(CultureInfo.InvariantCulture),
                    ["accelerations"] = r.Accelerations.ToString(CultureInfo.InvariantCulture), ["player_load"] = r.PlayerLoad.ToString(CultureInfo.InvariantCulture),
                    ["rpe"] = r.Rpe?.ToString(CultureInfo.InvariantCulture) ?? "",
                };
                var (rec, err) = LoadImportCsv.ToRecord(r.Row, map, today);
                if (err is not null) errors.Add(err); else records.Add(rec!);
            }
            batch = await LoadImporter.RunAsync(db, dir, user, LoadSource.Api, tracking.Name, records, errors, fetched.Count, null, ct);
        }
        await realtime.ImportCompletedAsync(batch.ImportedBy, batch.Id, ct);
        return Results.Created($"/api/v1/load-imports/{batch.Id}", ToDto(batch));
    }
}
