using System.Security.Claims;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Storage;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Scouting.Contracts;
using FootballClub.Core.Modules.Team.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Contracts;

/// <summary>Трансферне вікно у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Name">Назва.</param>
/// <param name="OpensAt">Відкриття.</param>
/// <param name="ClosesAt">Закриття.</param>
/// <param name="RegistrationDeadline">Кінцевий строк реєстрації.</param>
public sealed record TransferWindowDto(Guid Id, string Name, DateOnly OpensAt, DateOnly ClosesAt, DateOnly RegistrationDeadline);

/// <summary>Тіло створення/зміни вікна.</summary>
/// <param name="Name">Назва.</param>
/// <param name="OpensAt">Відкриття.</param>
/// <param name="ClosesAt">Закриття.</param>
/// <param name="RegistrationDeadline">Кінцевий строк реєстрації.</param>
public sealed record TransferWindowRequest(string Name, DateOnly OpensAt, DateOnly ClosesAt, DateOnly RegistrationDeadline);

/// <summary>Обов'язковий документ етапу.</summary>
/// <param name="Stage">Етап.</param>
/// <param name="DocType">Тип.</param>
/// <param name="Mandatory">Обов'язковий.</param>
public sealed record RequiredDocumentDto(TransferStatus Stage, string DocType, bool Mandatory);

/// <summary>Документ трансферу у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="DocType">Тип.</param>
/// <param name="FileName">Файл.</param>
/// <param name="SizeBytes">Розмір.</param>
/// <param name="UploadedAt">Коли.</param>
/// <param name="UploadedBy">Хто.</param>
public sealed record TransferDocumentDto(Guid Id, string DocType, string FileName, long SizeBytes, DateTimeOffset UploadedAt, Guid UploadedBy);

/// <summary>Трансфер у відповіді API (для Executive <c>Fee</c> = <c>null</c>).</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Direction">Напрям.</param>
/// <param name="Kind">Вид.</param>
/// <param name="PlayerId">Гравець.</param>
/// <param name="CandidateId">Кандидат.</param>
/// <param name="SubjectName">Ім'я гравця/кандидата.</param>
/// <param name="CounterpartyClub">Інший клуб.</param>
/// <param name="Fee">Сума.</param>
/// <param name="Status">Етап.</param>
/// <param name="WindowId">Вікно.</param>
/// <param name="ResponsibleId">Відповідальний.</param>
/// <param name="CancelReason">Причина скасування.</param>
/// <param name="NextStage">Наступний етап.</param>
/// <param name="MissingForNext">Бракує документів для наступного етапу.</param>
/// <param name="Version">Версія.</param>
public sealed record TransferDto(Guid Id, TransferDirection Direction, TransferKind Kind, Guid? PlayerId, Guid? CandidateId, string? SubjectName, string CounterpartyClub, decimal? Fee,
    TransferStatus Status, Guid WindowId, Guid? ResponsibleId, string? CancelReason, TransferStatus? NextStage, IReadOnlyList<string> MissingForNext, uint Version);

/// <summary>Картка трансферу з документами та вимогами по етапах.</summary>
/// <param name="Transfer">Трансфер.</param>
/// <param name="Documents">Документи.</param>
/// <param name="Requirements">Довідник вимог.</param>
public sealed record TransferDetailDto(TransferDto Transfer, IReadOnlyList<TransferDocumentDto> Documents, IReadOnlyList<RequiredDocumentDto> Requirements);

/// <summary>Тіло створення трансферу.</summary>
/// <param name="Direction">Напрям.</param>
/// <param name="Kind">Вид.</param>
/// <param name="PlayerId">Гравець.</param>
/// <param name="CandidateId">Кандидат.</param>
/// <param name="CounterpartyClub">Інший клуб.</param>
/// <param name="Fee">Сума.</param>
/// <param name="WindowId">Вікно.</param>
/// <param name="ResponsibleId">Відповідальний (за замовчуванням — автор).</param>
public sealed record CreateTransferRequest(TransferDirection Direction, TransferKind Kind, Guid? PlayerId, Guid? CandidateId, string CounterpartyClub, decimal? Fee, Guid WindowId, Guid? ResponsibleId);

/// <summary>Тіло зміни трансферу.</summary>
/// <param name="CounterpartyClub">Інший клуб.</param>
/// <param name="Fee">Сума.</param>
/// <param name="WindowId">Вікно.</param>
/// <param name="ResponsibleId">Відповідальний.</param>
/// <param name="Version">Версія.</param>
public sealed record UpdateTransferRequest(string CounterpartyClub, decimal? Fee, Guid WindowId, Guid? ResponsibleId, uint? Version);

/// <summary>Параметри просування; потрібні, якщо при реєстрації вхідного трансферу створюється новий гравець.</summary>
/// <param name="TeamId">Команда нового гравця.</param>
/// <param name="FirstNameEn">Ім'я латиницею.</param>
/// <param name="LastNameEn">Прізвище латиницею.</param>
public sealed record AdvanceTransferRequest(Guid? TeamId, string? FirstNameEn, string? LastNameEn);

/// <summary>Тіло скасування.</summary>
/// <param name="Reason">Причина.</param>
public sealed record CancelTransferRequest(string? Reason);

/// <summary>Агрегати трансферів для Executive.</summary>
/// <param name="ByStatus">Кількість за етапами.</param>
/// <param name="OpenIn">Відкритих вхідних.</param>
/// <param name="OpenOut">Відкритих вихідних.</param>
public sealed record TransfersSummaryDto(IReadOnlyDictionary<string, int> ByStatus, int OpenIn, int OpenOut);

/// <summary>Ендпоїнти трансферів і трансферних вікон.</summary>
public static class TransferEndpoints
{
    private const long MaxDocBytes = 20 * 1024 * 1024;

    private static bool SeesFee(ClaimsPrincipal u) => u.RolesOf().Any(r => r is Roles.SportingDirector or Roles.Legal or Roles.Finance or Roles.Admin);

    private static TransferDto ToDto(Transfer t, bool fee, string? name, IReadOnlyCollection<RequiredDocument> req, IReadOnlyCollection<string> present)
    {
        var next = TransferFlow.Next(t.Status);
        return new(t.Id, t.Direction, t.Kind, t.PlayerId, t.CandidateId, name, t.CounterpartyClub, fee ? t.Fee : null, t.Status, t.WindowId, t.ResponsibleId, t.CancelReason, next,
            next is null ? [] : TransferFlow.Missing(next.Value, req, present), t.Version);
    }

    private static Error? ValidateWindow(TransferWindowRequest r) =>
        string.IsNullOrWhiteSpace(r.Name) ? Error.Validation("transfers.window.name_required", "Назва вікна обов'язкова")
        : r.ClosesAt <= r.OpensAt ? Error.Validation("transfers.window.dates_invalid", "Закриття має бути пізнішим за відкриття")
        : r.RegistrationDeadline < r.ClosesAt ? Error.Validation("transfers.window.deadline_invalid", "Строк реєстрації не може бути раніше закриття вікна")
        : null;

    private static async Task<(string? Name, Error? Err)> Subject(Guid? playerId, Guid? candidateId, IPlayerDirectory players, ICandidateDirectory candidates, CancellationToken ct)
    {
        if (playerId is { } p) return await players.GetAsync(p, ct) is { } pb ? (pb.FullName, null) : (null, Error.NotFound("transfers.player_not_found", "Гравця не знайдено"));
        if (candidateId is { } c) return await candidates.GetAsync(c, ct) is { } cb ? ($"{cb.LastName} {cb.FirstName}", null) : (null, Error.NotFound("scouting.candidate_not_found", "Кандидата не знайдено"));
        return (null, null);
    }

    private static IResult Concurrency() => ApiResults.Problem(Error.Conflict("common.concurrency_conflict", "Запис змінено іншим користувачем; оновіть дані й повторіть"));

    /// <summary>Підключає ендпоїнти <c>/api/v1/transfers</c>, <c>/transfer-windows</c>, <c>/required-documents</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapTransferEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/transfer-windows", async (ContractsDbContext db, CancellationToken ct) =>
            Results.Ok((await db.Windows.AsNoTracking().OrderByDescending(w => w.OpensAt).ToListAsync(ct)).Select(w => new TransferWindowDto(w.Id, w.Name, w.OpensAt, w.ClosesAt, w.RegistrationDeadline)).ToList()))
            .RequireAuthorization(Policies.TransfersRead);

        app.MapPost("/api/v1/transfer-windows", async (TransferWindowRequest r, ContractsDbContext db, CancellationToken ct) =>
        {
            if (ValidateWindow(r) is { } err) return ApiResults.Problem(err);
            var w = new TransferWindow { Name = r.Name.Trim(), OpensAt = r.OpensAt, ClosesAt = r.ClosesAt, RegistrationDeadline = r.RegistrationDeadline };
            db.Windows.Add(w); await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/transfer-windows/{w.Id}", new TransferWindowDto(w.Id, w.Name, w.OpensAt, w.ClosesAt, w.RegistrationDeadline));
        }).RequireAuthorization(Policies.TransfersWrite);

        app.MapPut("/api/v1/transfer-windows/{id:guid}", async (Guid id, TransferWindowRequest r, ContractsDbContext db, CancellationToken ct) =>
        {
            var w = await db.Windows.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (w is null) return ApiResults.Problem(Error.NotFound("transfers.window.not_found", "Вікно не знайдено"));
            if (ValidateWindow(r) is { } err) return ApiResults.Problem(err);
            w.Name = r.Name.Trim(); w.OpensAt = r.OpensAt; w.ClosesAt = r.ClosesAt; w.RegistrationDeadline = r.RegistrationDeadline;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new TransferWindowDto(w.Id, w.Name, w.OpensAt, w.ClosesAt, w.RegistrationDeadline));
        }).RequireAuthorization(Policies.TransfersWrite);

        app.MapGet("/api/v1/required-documents", async (ContractsDbContext db, CancellationToken ct) =>
            Results.Ok((await db.RequiredDocuments.AsNoTracking().ToListAsync(ct)).OrderBy(r => Array.IndexOf(TransferFlow.Order, r.Stage)).ThenBy(r => r.DocType)
                .Select(r => new RequiredDocumentDto(r.Stage, r.DocType, r.Mandatory)).ToList())).RequireAuthorization(Policies.TransfersRead);

        var g = app.MapGroup("/api/v1/transfers");

        g.MapGet("", async (ClaimsPrincipal u, ContractsDbContext db, IPlayerDirectory players, ICandidateDirectory candidates, TransferStatus? status, TransferDirection? direction, Guid? windowId, int? page, int? pageSize, CancellationToken ct) =>
        {
            var q = db.Transfers.AsNoTracking().AsQueryable();
            if (status is not null) q = q.Where(t => t.Status == status);
            if (direction is not null) q = q.Where(t => t.Direction == direction);
            if (windowId is not null) q = q.Where(t => t.WindowId == windowId);
            var (p, ps) = ApiResults.Normalize(page, pageSize);
            var total = await q.CountAsync(ct);
            var rows = await q.OrderByDescending(t => t.CreatedAt).Skip((p - 1) * ps).Take(ps).ToListAsync(ct);
            var ids = rows.Select(t => t.Id).ToList();
            var docs = (await db.TransferDocuments.AsNoTracking().Where(d => ids.Contains(d.TransferId)).Select(d => new { d.TransferId, d.DocType }).ToListAsync(ct)).ToLookup(d => d.TransferId, d => d.DocType);
            var req = await db.RequiredDocuments.AsNoTracking().ToListAsync(ct); var fee = SeesFee(u);
            var items = new List<TransferDto>();
            foreach (var t in rows) items.Add(ToDto(t, fee, (await Subject(t.PlayerId, t.CandidateId, players, candidates, ct)).Name, req, docs[t.Id].ToList()));
            return Results.Ok(new PagedResult<TransferDto>(items, p, ps, total));
        }).RequireAuthorization(Policies.TransfersRead);

        g.MapGet("summary", async (ContractsDbContext db, CancellationToken ct) =>
        {
            var rows = await db.Transfers.AsNoTracking().Select(t => new { t.Status, t.Direction }).ToListAsync(ct);
            var open = rows.Where(r => r.Status is not (TransferStatus.Registered or TransferStatus.Cancelled)).ToList();
            return Results.Ok(new TransfersSummaryDto(rows.GroupBy(r => r.Status.ToString()).ToDictionary(x => x.Key, x => x.Count()),
                open.Count(r => r.Direction == TransferDirection.In), open.Count(r => r.Direction == TransferDirection.Out)));
        }).RequireAuthorization(Policies.TransfersRead);

        g.MapGet("{id:guid}", async (Guid id, ClaimsPrincipal u, ContractsDbContext db, IPlayerDirectory players, ICandidateDirectory candidates, CancellationToken ct) =>
        {
            var t = await db.Transfers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (t is null) return ApiResults.Problem(Error.NotFound("transfers.not_found", "Трансфер не знайдено"));
            var docs = await db.TransferDocuments.AsNoTracking().Where(d => d.TransferId == id).OrderBy(d => d.UploadedAt).ToListAsync(ct);
            var req = await db.RequiredDocuments.AsNoTracking().ToListAsync(ct);
            var canDocs = u.RolesOf().Any(r => r is Roles.SportingDirector or Roles.Legal or Roles.Finance or Roles.Admin);
            return Results.Ok(new TransferDetailDto(ToDto(t, SeesFee(u), (await Subject(t.PlayerId, t.CandidateId, players, candidates, ct)).Name, req, docs.Select(d => d.DocType).ToList()),
                canDocs ? docs.Select(ToDto).ToList() : [], req.OrderBy(r => Array.IndexOf(TransferFlow.Order, r.Stage)).Select(r => new RequiredDocumentDto(r.Stage, r.DocType, r.Mandatory)).ToList()));
        }).RequireAuthorization(Policies.TransfersRead);

        g.MapPost("", async (CreateTransferRequest r, ContractsDbContext db, IPlayerDirectory players, ICandidateDirectory candidates, ICurrentUser me, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.CounterpartyClub)) return ApiResults.Problem(Error.Validation("transfers.counterparty_required", "Вкажіть інший клуб"));
            if (r.Fee is < 0) return ApiResults.Problem(Error.Validation("transfers.fee_invalid", "Сума не може бути від'ємною"));
            var kindOk = r.Direction == TransferDirection.In ? r.Kind is TransferKind.Permanent or TransferKind.LoanIn : r.Kind is TransferKind.Permanent or TransferKind.LoanOut;
            if (!kindOk) return ApiResults.Problem(Error.Validation("transfers.kind_invalid", "Вид трансферу не відповідає напряму"));
            if (r.Direction == TransferDirection.Out && r.PlayerId is null) return ApiResults.Problem(Error.Validation("transfers.player_required", "Вихідний трансфер потребує гравця"));
            if (r.PlayerId is null && r.CandidateId is null) return ApiResults.Problem(Error.Validation("transfers.subject_required", "Вкажіть гравця або кандидата"));
            if (r.PlayerId is not null && r.CandidateId is not null) return ApiResults.Problem(Error.Validation("transfers.subject_ambiguous", "Вкажіть лише гравця або лише кандидата"));
            if (!await db.Windows.AnyAsync(w => w.Id == r.WindowId, ct)) return ApiResults.Problem(Error.NotFound("transfers.window.not_found", "Вікно не знайдено"));
            var (name, err) = await Subject(r.PlayerId, r.CandidateId, players, candidates, ct);
            if (err is not null) return ApiResults.Problem(err);
            var t = new Transfer(r.Direction, r.Kind, r.CounterpartyClub.Trim(), r.WindowId)
            { PlayerId = r.PlayerId, CandidateId = r.CandidateId, Fee = r.Fee, ResponsibleId = r.ResponsibleId ?? me.UserId };
            db.Transfers.Add(t); await db.SaveChangesAsync(ct); await db.Entry(t).ReloadAsync(ct);
            var req = await db.RequiredDocuments.AsNoTracking().ToListAsync(ct);
            return Results.Created($"/api/v1/transfers/{t.Id}", ToDto(t, true, name, req, []));
        }).RequireAuthorization(Policies.TransfersWrite);

        g.MapPut("{id:guid}", async (Guid id, UpdateTransferRequest r, ContractsDbContext db, CancellationToken ct) =>
        {
            var t = await db.Transfers.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (t is null) return ApiResults.Problem(Error.NotFound("transfers.not_found", "Трансфер не знайдено"));
            if (t.IsTerminal) return ApiResults.Problem(Error.Unprocessable("transfers.terminal", "Трансфер завершено: змінювати неможливо"));
            if (r.Version is null) return ApiResults.Problem(Error.Validation("common.version_required", "Потрібна версія запису"));
            if (string.IsNullOrWhiteSpace(r.CounterpartyClub)) return ApiResults.Problem(Error.Validation("transfers.counterparty_required", "Вкажіть інший клуб"));
            if (r.Fee is < 0) return ApiResults.Problem(Error.Validation("transfers.fee_invalid", "Сума не може бути від'ємною"));
            if (!await db.Windows.AnyAsync(w => w.Id == r.WindowId, ct)) return ApiResults.Problem(Error.NotFound("transfers.window.not_found", "Вікно не знайдено"));
            db.Entry(t).Property(p => p.Version).OriginalValue = r.Version.Value;
            t.CounterpartyClub = r.CounterpartyClub.Trim(); t.Fee = r.Fee; t.WindowId = r.WindowId; t.ResponsibleId = r.ResponsibleId ?? t.ResponsibleId;
            try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { return Concurrency(); }
            await db.Entry(t).ReloadAsync(ct);
            return Results.Ok(ToDto(t, true, null, await db.RequiredDocuments.AsNoTracking().ToListAsync(ct), await db.TransferDocuments.Where(d => d.TransferId == id).Select(d => d.DocType).ToListAsync(ct)));
        }).RequireAuthorization(Policies.TransfersWrite);

        g.MapPost("{id:guid}/advance", async (Guid id, AdvanceTransferRequest? r, ContractsDbContext db, IPlayerRegistrar registrar, CancellationToken ct) =>
        {
            var t = await db.Transfers.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (t is null) return ApiResults.Problem(Error.NotFound("transfers.not_found", "Трансфер не знайдено"));
            var req = await db.RequiredDocuments.AsNoTracking().ToListAsync(ct);
            var present = await db.TransferDocuments.Where(d => d.TransferId == id).Select(d => d.DocType).Distinct().ToListAsync(ct);
            var before = t.Status;
            var res = t.Advance(req, present);
            if (!res.IsSuccess) return ApiResults.Problem(res.Error!);
            if (t.Status == TransferStatus.Registered && t.Direction == TransferDirection.In)
            {
                RegistrationResult reg = t.PlayerId is { } pid
                    ? await registrar.ActivatePlayerAsync(pid, ct)
                    : await registrar.RegisterFromCandidateAsync(t.CandidateId!.Value, r?.TeamId, r?.FirstNameEn, r?.LastNameEn, ct);
                if (!reg.Success) return ApiResults.Problem(Error.Unprocessable(reg.Code ?? "transfers.registration_failed", reg.Message ?? "Не вдалося зареєструвати гравця"));
                t.PlayerId = reg.PlayerId;
            }
            try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { return Concurrency(); }
            await db.Entry(t).ReloadAsync(ct);
            return Results.Ok(ToDto(t, true, null, req, present));
        }).RequireAuthorization(Policies.TransfersWrite);

        g.MapPost("{id:guid}/cancel", async (Guid id, CancelTransferRequest? r, ContractsDbContext db, CancellationToken ct) =>
        {
            var t = await db.Transfers.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (t is null) return ApiResults.Problem(Error.NotFound("transfers.not_found", "Трансфер не знайдено"));
            var res = t.Cancel(r?.Reason);
            if (!res.IsSuccess) return ApiResults.Problem(res.Error!);
            try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { return Concurrency(); }
            await db.Entry(t).ReloadAsync(ct);
            return Results.Ok(ToDto(t, true, null, [], []));
        }).RequireAuthorization(Policies.TransfersWrite);

        g.MapPost("{id:guid}/documents", async (Guid id, HttpRequest req, ContractsDbContext db, IObjectStorage storage, ICurrentUser me, CancellationToken ct) =>
        {
            var t = await db.Transfers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (t is null) return ApiResults.Problem(Error.NotFound("transfers.not_found", "Трансфер не знайдено"));
            if (t.IsTerminal) return ApiResults.Problem(Error.Unprocessable("transfers.terminal", "Трансфер завершено: документи не додаються"));
            if (!req.HasFormContentType) return ApiResults.Problem(Error.Validation("transfers.document.multipart_required", "Очікується multipart/form-data з полями docType і file"));
            IFormCollection form;
            try { form = await req.ReadFormAsync(ct); }
            catch (Exception e) when (e is InvalidDataException or BadHttpRequestException or IOException) { return ApiResults.Problem(Error.Validation("transfers.document.file_required", "Файл обов'язковий")); }
            var file = form.Files.GetFile("file"); var docType = form["docType"].ToString().Trim();
            if (docType.Length is 0 or > 60) return ApiResults.Problem(Error.Validation("transfers.document.type_required", "Вкажіть тип документа (docType)"));
            if (file is null || file.Length == 0) return ApiResults.Problem(Error.Validation("transfers.document.file_required", "Файл обов'язковий"));
            if (file.Length > MaxDocBytes) return ApiResults.Problem(Error.Validation("transfers.document.too_large", "Файл більший за 20 МБ"));
            if (me.UserId is not { } uid) return ApiResults.Problem(Error.Forbidden("transfers.document.no_user", "Невідомий користувач"));
            var doc = new TransferDocument { TransferId = id, DocType = docType, FileName = Path.GetFileName(file.FileName), ContentType = file.ContentType ?? "application/octet-stream", SizeBytes = file.Length, UploadedBy = uid };
            doc.ObjectKey = $"transfers/{id}/{doc.Id:N}";
            await using (var s = file.OpenReadStream()) await storage.PutAsync(doc.ObjectKey, s, doc.ContentType, ct);
            db.TransferDocuments.Add(doc); await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/transfers/{id}/documents/{doc.Id}", ToDto(doc));
        }).RequireAuthorization(Policies.TransfersWrite).DisableAntiforgery();

        g.MapGet("{id:guid}/documents", async (Guid id, ContractsDbContext db, CancellationToken ct) =>
        {
            if (!await db.Transfers.AnyAsync(t => t.Id == id, ct)) return ApiResults.Problem(Error.NotFound("transfers.not_found", "Трансфер не знайдено"));
            return Results.Ok((await db.TransferDocuments.AsNoTracking().Where(d => d.TransferId == id).OrderBy(d => d.UploadedAt).ToListAsync(ct)).Select(ToDto).ToList());
        }).RequireAuthorization(Policies.TransferDocumentsRead);

        g.MapGet("{id:guid}/documents/{docId:guid}/download", async (Guid id, Guid docId, ContractsDbContext db, IObjectStorage storage, ICurrentUser me, CancellationToken ct) =>
        {
            var d = await db.TransferDocuments.AsNoTracking().FirstOrDefaultAsync(x => x.TransferId == id && x.Id == docId, ct);
            if (d is null) return ApiResults.Problem(Error.NotFound("transfers.document.not_found", "Документ не знайдено"));
            var url = storage.CreateDownloadUrl(d.ObjectKey, TimeSpan.FromMinutes(5), d.FileName);
            db.LogAccess(me, "TransferDocument", docId.ToString(), "Download"); await db.SaveChangesAsync(ct);
            return Results.Ok(new DownloadDto(0, d.FileName, url.Url, url.ExpiresAt));
        }).RequireAuthorization(Policies.TransferDocumentsRead);

        return app;
    }

    private static TransferDocumentDto ToDto(TransferDocument d) => new(d.Id, d.DocType, d.FileName, d.SizeBytes, d.UploadedAt, d.UploadedBy);
}
