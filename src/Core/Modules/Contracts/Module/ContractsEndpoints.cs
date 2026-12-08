using System.Security.Cryptography;
using System.Security.Claims;
using System.Text;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Storage;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Team.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Contracts;

/// <summary>Контракт у відповіді API; для ролі Executive суми приховано (лише агрегати).</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="PartyType">Тип сторони.</param>
/// <param name="PartyId">Сторона.</param>
/// <param name="PartyName">Ім'я гравця (для працівників — <c>null</c>).</param>
/// <param name="ContractType">Тип.</param>
/// <param name="StartDate">Початок.</param>
/// <param name="EndDate">Закінчення.</param>
/// <param name="Salary">Зарплата (<c>null</c>, якщо роль не бачить сум).</param>
/// <param name="Currency">Валюта.</param>
/// <param name="BonusTerms">Бонуси (<c>null</c>, якщо роль не бачить сум).</param>
/// <param name="ExtensionOptionUntil">Опція продовження.</param>
/// <param name="ReleaseClause">Сума розірвання (<c>null</c>, якщо приховано).</param>
/// <param name="Status">Статус.</param>
/// <param name="DaysLeft">Днів до закінчення.</param>
/// <param name="Version">Версія.</param>
public sealed record ContractDto(Guid Id, PartyType PartyType, Guid PartyId, string? PartyName, ContractType ContractType, DateOnly StartDate, DateOnly EndDate,
    decimal? Salary, string Currency, string? BonusTerms, DateOnly? ExtensionOptionUntil, decimal? ReleaseClause, ContractStatus Status, int DaysLeft, uint Version);

/// <summary>Тіло створення/зміни контракту.</summary>
/// <param name="PartyType">Тип сторони.</param>
/// <param name="PartyId">Сторона.</param>
/// <param name="ContractType">Тип.</param>
/// <param name="StartDate">Початок.</param>
/// <param name="EndDate">Закінчення.</param>
/// <param name="Salary">Зарплата.</param>
/// <param name="Currency">Валюта.</param>
/// <param name="BonusTerms">Бонуси.</param>
/// <param name="ExtensionOptionUntil">Опція продовження.</param>
/// <param name="ReleaseClause">Сума розірвання.</param>
/// <param name="Version">Версія (для зміни).</param>
public sealed record ContractRequest(PartyType PartyType, Guid PartyId, ContractType ContractType, DateOnly StartDate, DateOnly EndDate, decimal Salary, string? Currency,
    string? BonusTerms, DateOnly? ExtensionOptionUntil, decimal? ReleaseClause, uint? Version);

/// <summary>Версія документа у відповіді API.</summary>
/// <param name="Version">Номер версії.</param>
/// <param name="FileName">Файл.</param>
/// <param name="ContentType">Тип вмісту.</param>
/// <param name="SizeBytes">Розмір.</param>
/// <param name="Sha256">Контрольна сума.</param>
/// <param name="UploadedBy">Хто завантажив.</param>
/// <param name="UploadedAt">Коли.</param>
/// <param name="Note">Примітка.</param>
public sealed record ContractDocumentDto(int Version, string FileName, string ContentType, long SizeBytes, string Sha256, Guid UploadedBy, DateTimeOffset UploadedAt, string? Note);

/// <summary>Підписане посилання на завантаження версії.</summary>
/// <param name="Version">Версія.</param>
/// <param name="FileName">Файл.</param>
/// <param name="Url">Адреса.</param>
/// <param name="ExpiresAt">Строк дії.</param>
public sealed record DownloadDto(int Version, string FileName, string Url, DateTimeOffset ExpiresAt);

/// <summary>Порівняння двох версій документа.</summary>
/// <param name="From">Перша версія.</param>
/// <param name="To">Друга версія.</param>
/// <param name="Identical">Чи збігається вміст (SHA-256).</param>
/// <param name="SizeDelta">Різниця розмірів, байт.</param>
/// <param name="FromDownload">Посилання на першу версію.</param>
/// <param name="ToDownload">Посилання на другу версію.</param>
/// <param name="TextDiff">Побудовчний diff (рядки з префіксами <c>+ </c>/<c>- </c>) для текстових файлів до 256 КБ; інакше <c>null</c>.</param>
public sealed record DocumentCompareDto(ContractDocumentDto From, ContractDocumentDto To, bool Identical, long SizeDelta, DownloadDto FromDownload, DownloadDto ToDownload, IReadOnlyList<string>? TextDiff);

/// <summary>Агрегати контрактів для Executive.</summary>
/// <param name="Active">Чинних.</param>
/// <param name="Draft">Чернеток.</param>
/// <param name="ExpiringIn180Days">Закінчуються протягом 180 днів.</param>
/// <param name="PayrollByCurrency">Сукупна зарплата чинних контрактів за валютами.</param>
public sealed record ContractsSummaryDto(int Active, int Draft, int ExpiringIn180Days, IReadOnlyDictionary<string, decimal> PayrollByCurrency);

/// <summary>Ендпоїнти контрактів.</summary>
public static class ContractsEndpoints
{
    private const long MaxDocBytes = 20 * 1024 * 1024;
    private const int TextDiffLimit = 256 * 1024;
    private static readonly TimeSpan LinkTtl = TimeSpan.FromMinutes(5);

    private static bool SeesAmounts(ClaimsPrincipal u) => u.RolesOf().Any(r => r is Roles.Legal or Roles.Finance or Roles.HR or Roles.SportingDirector or Roles.Admin);

    private static ContractDto ToDto(Contract c, bool amounts, string? name) =>
        new(c.Id, c.PartyType, c.PartyId, name, c.ContractType, c.StartDate, c.EndDate, amounts ? c.Salary : null, c.Currency, amounts ? c.BonusTerms : null,
            c.ExtensionOptionUntil, amounts ? c.ReleaseClause : null, c.Status, c.EndDate.DayNumber - DateOnly.FromDateTime(DateTime.UtcNow).DayNumber, c.Version);

    private static ContractDocumentDto ToDto(ContractDocument d) => new(d.Version, d.FileName, d.ContentType, d.SizeBytes, d.Sha256, d.UploadedBy, d.UploadedAt, d.Note);

    private static async Task<Dictionary<Guid, string>> Names(IEnumerable<Contract> rows, IPlayerDirectory dir, CancellationToken ct) =>
        (await dir.GetManyAsync(rows.Where(r => r.PartyType == PartyType.Player).Select(r => r.PartyId).Distinct().ToList(), ct)).ToDictionary(p => p.Id, p => p.FullName);

    private static async Task<Error?> Validate(ContractRequest r, IPlayerDirectory dir, CancellationToken ct)
    {
        if (r.EndDate <= r.StartDate) return Error.Validation("contracts.dates_invalid", "Дата закінчення має бути пізнішою за початок");
        if (r.Salary < 0) return Error.Validation("contracts.salary_invalid", "Зарплата не може бути від'ємною");
        if (r.Currency is { Length: > 0 } cur && cur.Length != 3) return Error.Validation("contracts.currency_invalid", "Валюта — код ISO 4217 з трьох літер");
        if (r.PartyType == PartyType.Player && await dir.GetAsync(r.PartyId, ct) is null) return Error.NotFound("contracts.party_not_found", "Гравця не знайдено");
        return null;
    }

    private static IResult Concurrency() => ApiResults.Problem(Error.Conflict("common.concurrency_conflict", "Запис змінено іншим користувачем; оновіть дані й повторіть"));

    /// <summary>Рядковий diff за LCS (для невеликих текстових документів).</summary>
    /// <param name="a">Старий текст.</param>
    /// <param name="b">Новий текст.</param>
    internal static IReadOnlyList<string> LineDiff(string a, string b)
    {
        var x = a.Replace("\r\n", "\n").Split('\n'); var y = b.Replace("\r\n", "\n").Split('\n');
        var lcs = new int[x.Length + 1, y.Length + 1];
        for (var i = x.Length - 1; i >= 0; i--)
            for (var j = y.Length - 1; j >= 0; j--)
                lcs[i, j] = x[i] == y[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        var res = new List<string>(); int p = 0, q = 0;
        while (p < x.Length && q < y.Length)
        {
            if (x[p] == y[q]) { res.Add("  " + x[p]); p++; q++; }
            else if (lcs[p + 1, q] >= lcs[p, q + 1]) res.Add("- " + x[p++]);
            else res.Add("+ " + y[q++]);
        }
        while (p < x.Length) res.Add("- " + x[p++]);
        while (q < y.Length) res.Add("+ " + y[q++]);
        return res;
    }

    /// <summary>Підключає ендпоїнти <c>/api/v1/contracts</c> (читання — <c>ContractsRead</c>, запис — <c>ContractsWrite</c>; обидві вимагають MFA).</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapContractsEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/contracts");

        g.MapGet("", async (ClaimsPrincipal u, ContractsDbContext db, IPlayerDirectory dir, ICurrentUser me, Guid? partyId, ContractStatus? status, int? page, int? pageSize, CancellationToken ct) =>
        {
            var q = db.Contracts.AsNoTracking().AsQueryable();
            if (partyId is not null) q = q.Where(c => c.PartyId == partyId);
            if (status is not null) q = q.Where(c => c.Status == status);
            var (p, ps) = ApiResults.Normalize(page, pageSize);
            var total = await q.CountAsync(ct);
            var rows = await q.OrderBy(c => c.EndDate).Skip((p - 1) * ps).Take(ps).ToListAsync(ct);
            var names = await Names(rows, dir, ct); var amounts = SeesAmounts(u);
            foreach (var c in rows) db.LogAccess(me, "Contract", c.Id.ToString(), "List");
            await db.SaveChangesAsync(ct);
            return Results.Ok(new PagedResult<ContractDto>(rows.Select(c => ToDto(c, amounts, names.GetValueOrDefault(c.PartyId))).ToList(), p, ps, total));
        }).RequireAuthorization(Policies.ContractsRead);

        g.MapGet("expiring", async (ClaimsPrincipal u, ContractsDbContext db, IPlayerDirectory dir, ICurrentUser me, int? withinDays, CancellationToken ct) =>
        {
            var days = withinDays ?? 180;
            if (days is < 1 or > 3650) return ApiResults.Problem(Error.Validation("contracts.within_days_invalid", "withinDays має бути від 1 до 3650"));
            var today = DateOnly.FromDateTime(DateTime.UtcNow); var limit = today.AddDays(days);
            var rows = await db.Contracts.AsNoTracking().Where(c => c.Status == ContractStatus.Active && c.EndDate >= today && c.EndDate <= limit).OrderBy(c => c.EndDate).ToListAsync(ct);
            var names = await Names(rows, dir, ct); var amounts = SeesAmounts(u);
            foreach (var c in rows) db.LogAccess(me, "Contract", c.Id.ToString(), "List");
            await db.SaveChangesAsync(ct);
            return Results.Ok(rows.Select(c => ToDto(c, amounts, names.GetValueOrDefault(c.PartyId))).ToList());
        }).RequireAuthorization(Policies.ContractsRead);

        g.MapGet("summary", async (ContractsDbContext db, CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow); var limit = today.AddDays(180);
            var all = await db.Contracts.AsNoTracking().Where(c => c.Status == ContractStatus.Active || c.Status == ContractStatus.Draft).ToListAsync(ct);
            var active = all.Where(c => c.Status == ContractStatus.Active).ToList();
            return Results.Ok(new ContractsSummaryDto(active.Count, all.Count - active.Count, active.Count(c => c.EndDate >= today && c.EndDate <= limit),
                active.GroupBy(c => c.Currency).ToDictionary(x => x.Key, x => x.Sum(c => c.Salary))));
        }).RequireAuthorization(Policies.ContractsRead);

        g.MapGet("{id:guid}", async (Guid id, ClaimsPrincipal u, ContractsDbContext db, IPlayerDirectory dir, ICurrentUser me, CancellationToken ct) =>
        {
            var c = await db.Contracts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return ApiResults.Problem(Error.NotFound("contracts.not_found", "Контракт не знайдено"));
            var names = await Names([c], dir, ct);
            db.LogAccess(me, "Contract", id.ToString());
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(c, SeesAmounts(u), names.GetValueOrDefault(c.PartyId)));
        }).RequireAuthorization(Policies.ContractsRead);

        g.MapPost("", async (ContractRequest r, ContractsDbContext db, IPlayerDirectory dir, CancellationToken ct) =>
        {
            if (await Validate(r, dir, ct) is { } err) return ApiResults.Problem(err);
            var c = new Contract(r.PartyType, r.PartyId, r.ContractType, r.StartDate, r.EndDate, r.Salary, (r.Currency ?? "EUR").ToUpperInvariant())
            { BonusTerms = r.BonusTerms, ExtensionOptionUntil = r.ExtensionOptionUntil, ReleaseClause = r.ReleaseClause };
            db.Contracts.Add(c);
            await db.SaveChangesAsync(ct);
            await db.Entry(c).ReloadAsync(ct);
            return Results.Created($"/api/v1/contracts/{c.Id}", ToDto(c, true, null));
        }).RequireAuthorization(Policies.ContractsWrite);

        g.MapPut("{id:guid}", async (Guid id, ContractRequest r, ContractsDbContext db, IPlayerDirectory dir, CancellationToken ct) =>
        {
            var c = await db.Contracts.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return ApiResults.Problem(Error.NotFound("contracts.not_found", "Контракт не знайдено"));
            if (c.Status is ContractStatus.Terminated or ContractStatus.Expired) return ApiResults.Problem(Error.Unprocessable("contracts.immutable", "Завершений контракт не змінюється"));
            if (r.Version is null) return ApiResults.Problem(Error.Validation("common.version_required", "Потрібна версія запису"));
            if (await Validate(r, dir, ct) is { } err) return ApiResults.Problem(err);
            db.Entry(c).Property(p => p.Version).OriginalValue = r.Version.Value;
            c.PartyType = r.PartyType; c.PartyId = r.PartyId; c.ContractType = r.ContractType; c.StartDate = r.StartDate; c.EndDate = r.EndDate; c.Salary = r.Salary;
            c.Currency = (r.Currency ?? c.Currency).ToUpperInvariant(); c.BonusTerms = r.BonusTerms; c.ExtensionOptionUntil = r.ExtensionOptionUntil; c.ReleaseClause = r.ReleaseClause;
            try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { return Concurrency(); }
            await db.Entry(c).ReloadAsync(ct);
            return Results.Ok(ToDto(c, true, null));
        }).RequireAuthorization(Policies.ContractsWrite);

        g.MapPost("{id:guid}/activate", (Guid id, ContractsDbContext db, CancellationToken ct) => Transition(id, db, c => c.Activate(), ct)).RequireAuthorization(Policies.ContractsWrite);
        g.MapPost("{id:guid}/terminate", (Guid id, ContractsDbContext db, CancellationToken ct) => Transition(id, db, c => c.Terminate(), ct)).RequireAuthorization(Policies.ContractsWrite);

        g.MapGet("{id:guid}/documents", async (Guid id, ContractsDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            if (!await db.Contracts.AnyAsync(c => c.Id == id, ct)) return ApiResults.Problem(Error.NotFound("contracts.not_found", "Контракт не знайдено"));
            var rows = await db.Documents.AsNoTracking().Where(d => d.ContractId == id).OrderByDescending(d => d.Version).ToListAsync(ct);
            db.LogAccess(me, "ContractDocuments", id.ToString());
            await db.SaveChangesAsync(ct);
            return Results.Ok(rows.Select(ToDto).ToList());
        }).RequireAuthorization(Policies.ContractDocumentsRead);

        g.MapPost("{id:guid}/documents", async (Guid id, HttpRequest req, ContractsDbContext db, IObjectStorage storage, ICurrentUser me, CancellationToken ct) =>
        {
            if (!await db.Contracts.AnyAsync(c => c.Id == id, ct)) return ApiResults.Problem(Error.NotFound("contracts.not_found", "Контракт не знайдено"));
            if (!req.HasFormContentType) return ApiResults.Problem(Error.Validation("contracts.document.multipart_required", "Очікується multipart/form-data з полем file"));
            IFormCollection form;
            try { form = await req.ReadFormAsync(ct); }
            catch (Exception e) when (e is InvalidDataException or BadHttpRequestException or IOException) { return ApiResults.Problem(Error.Validation("contracts.document.file_required", "Файл обов'язковий")); }
            var file = form.Files.GetFile("file");
            if (file is null || file.Length == 0) return ApiResults.Problem(Error.Validation("contracts.document.file_required", "Файл обов'язковий"));
            if (file.Length > MaxDocBytes) return ApiResults.Problem(Error.Validation("contracts.document.too_large", "Файл більший за 20 МБ"));
            if (me.UserId is not { } uid) return ApiResults.Problem(Error.Forbidden("contracts.document.no_user", "Невідомий користувач"));
            await using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct); ms.Position = 0;
            var sha = Convert.ToHexString(SHA256.HashData(ms.ToArray())).ToLowerInvariant();
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var next = (await db.Documents.Where(d => d.ContractId == id).MaxAsync(d => (int?)d.Version, ct) ?? 0) + 1;
                var name = Path.GetFileName(file.FileName);
                var doc = new ContractDocument
                {
                    ContractId = id, Version = next, FileName = name, ContentType = file.ContentType ?? "application/octet-stream", SizeBytes = ms.Length, Sha256 = sha,
                    UploadedBy = uid, Note = form["note"].ToString() is { Length: > 0 } n ? n : null, ObjectKey = $"contracts/{id}/v{next}-{Guid.CreateVersion7():N}"
                };
                ms.Position = 0;
                await storage.PutAsync(doc.ObjectKey, ms, doc.ContentType, ct);
                db.Documents.Add(doc);
                try { await db.SaveChangesAsync(ct); return Results.Created($"/api/v1/contracts/{id}/documents/{next}", ToDto(doc)); }
                catch (DbUpdateException) { db.Entry(doc).State = EntityState.Detached; }
            }
            return Concurrency();
        }).RequireAuthorization(Policies.ContractsWrite).DisableAntiforgery();

        g.MapGet("{id:guid}/documents/{version:int}/download", async (Guid id, int version, ContractsDbContext db, IObjectStorage storage, ICurrentUser me, CancellationToken ct) =>
        {
            var d = await db.Documents.AsNoTracking().FirstOrDefaultAsync(x => x.ContractId == id && x.Version == version, ct);
            if (d is null) return ApiResults.Problem(Error.NotFound("contracts.document.not_found", "Версію документа не знайдено"));
            var url = storage.CreateDownloadUrl(d.ObjectKey, LinkTtl, d.FileName);
            db.LogAccess(me, "ContractDocument", $"{id}/v{version}", "Download");
            await db.SaveChangesAsync(ct);
            return Results.Ok(new DownloadDto(d.Version, d.FileName, url.Url, url.ExpiresAt));
        }).RequireAuthorization(Policies.ContractDocumentsRead);

        g.MapGet("{id:guid}/documents/compare", async (Guid id, int from, int to, ContractsDbContext db, IObjectStorage storage, ICurrentUser me, CancellationToken ct) =>
        {
            var docs = await db.Documents.AsNoTracking().Where(x => x.ContractId == id && (x.Version == from || x.Version == to)).ToListAsync(ct);
            var a = docs.FirstOrDefault(x => x.Version == from); var b = docs.FirstOrDefault(x => x.Version == to);
            if (a is null || b is null) return ApiResults.Problem(Error.NotFound("contracts.document.not_found", "Версію документа не знайдено"));
            IReadOnlyList<string>? diff = null;
            if (a.Sha256 != b.Sha256 && IsText(a) && IsText(b))
            {
                var ta = await ReadText(storage, a, ct); var tb = await ReadText(storage, b, ct);
                if (ta is not null && tb is not null) diff = LineDiff(ta, tb);
            }
            DownloadDto Link(ContractDocument d) { var u = storage.CreateDownloadUrl(d.ObjectKey, LinkTtl, d.FileName); return new DownloadDto(d.Version, d.FileName, u.Url, u.ExpiresAt); }
            db.LogAccess(me, "ContractDocument", $"{id}/v{from}..v{to}", "Compare");
            await db.SaveChangesAsync(ct);
            return Results.Ok(new DocumentCompareDto(ToDto(a), ToDto(b), a.Sha256 == b.Sha256, b.SizeBytes - a.SizeBytes, Link(a), Link(b), diff));
        }).RequireAuthorization(Policies.ContractDocumentsRead);

        return app;
    }

    private static bool IsText(ContractDocument d) => d.ContentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) && d.SizeBytes <= TextDiffLimit;

    private static async Task<string?> ReadText(IObjectStorage storage, ContractDocument d, CancellationToken ct)
    {
        await using var s = await storage.OpenReadAsync(d.ObjectKey, ct);
        if (s is null) return null;
        using var r = new StreamReader(s, new UTF8Encoding(false, false));
        return await r.ReadToEndAsync(ct);
    }

    private static async Task<IResult> Transition(Guid id, ContractsDbContext db, Func<Contract, Result> act, CancellationToken ct)
    {
        var c = await db.Contracts.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return ApiResults.Problem(Error.NotFound("contracts.not_found", "Контракт не знайдено"));
        var res = act(c);
        if (!res.IsSuccess) return ApiResults.Problem(res.Error!);
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { return Concurrency(); }
        await db.Entry(c).ReloadAsync(ct);
        return Results.Ok(ToDto(c, true, null));
    }

    /// <summary>Підключає ендпоїнти модуля до хоста.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapContractsModuleEndpoints(this IEndpointRouteBuilder app) => app.MapContractsEndpoints().MapTransferEndpoints();
}
