using System.Globalization;
using System.Text;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Contracts.Contracts;
using FootballClub.Core.Modules.Finance.Contracts;
using FootballClub.IntegrationEvents;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FootballClub.Core.Modules.Finance;

/// <summary>Контекст EF Core модуля Finance; працює лише зі своєю схемою.</summary>
/// <param name="options">Параметри контексту.</param>
internal sealed class FinanceDbContext(DbContextOptions<FinanceDbContext> options) : DbContext(options)
{
    /// <summary>Надходження й повернення.</summary>
    public DbSet<RevenueEntry> Revenue => Set<RevenueEntry>();
    /// <summary>Місячні нарахування.</summary>
    public DbSet<Accrual> Accruals => Set<Accrual>();
    /// <summary>Пакети експорту.</summary>
    public DbSet<ExportBatch> Batches => Set<ExportBatch>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(FinanceModuleInfo.Schema).ApplyAuditLogs(excludeFromMigrations: true)
            .ApplyMessaging(CoreDatabase.MessagingSchema, inbox: false, excludeFromMigrations: true);
        b.Entity<RevenueEntry>(e =>
        {
            e.ToTable("revenue_entries"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20); e.Property(x => x.Amount).HasPrecision(14, 2);
            e.HasIndex(x => x.SourceEventId).IsUnique(); e.HasIndex(x => new { x.PostedOn, x.ExportBatchId });
        });
        b.Entity<Accrual>(e =>
        {
            e.ToTable("accruals"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.PartyType).HasMaxLength(10); e.Property(x => x.Currency).HasMaxLength(3); e.Property(x => x.Amount).HasPrecision(14, 2);
            e.HasIndex(x => new { x.ContractId, x.Period }).IsUnique(); e.HasIndex(x => new { x.Period, x.ExportBatchId });
        });
        b.Entity<ExportBatch>(e => { e.ToTable("export_batches"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Property(x => x.Period).HasMaxLength(7); e.HasIndex(x => x.Period); });
        b.UseSnakeCaseColumns(typeof(AuditChangeLogEntry), typeof(AuditAccessLogEntry), typeof(OutboxMessage));
    }
}

/// <summary>Обробка подій Ticketing у надходження; повторна доставка не створює дублів (унікальний <c>source_event_id</c>).</summary>
/// <param name="db">Контекст Finance.</param>
internal sealed class TicketSoldFinanceHandler(FinanceDbContext db) : IIntegrationEventHandler<TicketSold>, IIntegrationEventHandler<TicketRefunded>, IIntegrationEventHandler<SeasonTicketSold>
{
    /// <inheritdoc />
    public Task HandleAsync(TicketSold e, CancellationToken ct) => AddAsync(e.EventId, EntryType.TicketSale, e.OrderId, e.MatchId, e.Amount, e.OccurredAt, ct);

    /// <inheritdoc />
    public Task HandleAsync(TicketRefunded e, CancellationToken ct) => AddAsync(e.EventId, EntryType.TicketRefund, e.OrderId, null, e.Amount, e.OccurredAt, ct);

    /// <inheritdoc />
    public Task HandleAsync(SeasonTicketSold e, CancellationToken ct) => AddAsync(e.EventId, EntryType.SeasonTicket, e.SeasonTicketId, null, e.Amount, e.OccurredAt, ct);

    private async Task AddAsync(Guid eventId, EntryType type, Guid reference, Guid? matchId, decimal amount, DateTimeOffset at, CancellationToken ct)
    {
        if (await db.Revenue.AnyAsync(r => r.SourceEventId == eventId, ct)) return;
        db.Revenue.Add(new RevenueEntry { SourceEventId = eventId, Type = type, Reference = reference, MatchId = matchId, Amount = Math.Abs(amount), PostedOn = DateOnly.FromDateTime(at.UtcDateTime) });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); }
    }
}

/// <summary>Місячні нарахування за контрактами: ідемпотентні за (контракт, місяць); публікує <c>core.contract.accrued</c>.</summary>
/// <param name="db">Контекст Finance.</param>
/// <param name="source">Джерело контрактів (модуль Contracts).</param>
internal sealed class AccrualService(FinanceDbContext db, IContractAccrualSource source)
{
    /// <summary>Нараховує за місяць, пропускаючи вже нараховані контракти; повертає кількість нових нарахувань.</summary>
    /// <param name="month">Будь-яка дата місяця.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<int> RunAsync(DateOnly month, CancellationToken ct)
    {
        var start = new DateOnly(month.Year, month.Month, 1);
        var have = (await db.Accruals.Where(a => a.Period == start).Select(a => a.ContractId).ToListAsync(ct)).ToHashSet();
        var added = 0;
        foreach (var c in await source.GetAccruableAsync(start, ct))
        {
            if (have.Contains(c.ContractId)) continue;
            db.Accruals.Add(new Accrual { ContractId = c.ContractId, PartyType = c.PartyType, PartyId = c.PartyId, Period = start, Amount = c.Amount, Currency = c.Currency });
            db.AddOutboxEvent(new ContractAccrued(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Guid.NewGuid(), c.ContractId, c.PartyType, c.PartyId, start, c.Amount, c.Currency));
            added++;
        }
        if (added == 0) return 0;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); return 0; }
        return added;
    }
}

/// <summary>Щогодинна перевірка: нараховує за попередній місяць, якщо ще не нараховано.</summary>
/// <param name="scopes">Фабрика областей DI.</param>
/// <param name="cfg">Конфігурація (<c>Finance:WorkerEnabled</c>).</param>
/// <param name="log">Журнал.</param>
internal sealed class AccrualWorker(IServiceScopeFactory scopes, IConfiguration cfg, ILogger<AccrualWorker> log) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!cfg.GetValue("Finance:WorkerEnabled", true)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var today = DateOnly.FromDateTime(DateTime.UtcNow);
                var n = await scope.ServiceProvider.GetRequiredService<AccrualService>().RunAsync(today.AddMonths(-1), stoppingToken);
                if (n > 0) log.LogInformation("Нараховано витрати за контрактами: {Count}", n);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { log.LogWarning(ex, "Нарахування за контрактами не виконано, повтор через годину"); }
            try { await Task.Delay(TimeSpan.FromHours(1), stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}

/// <summary>Формат CSV для бухгалтерської програми (docs/integrations/accounting-export.md).</summary>
public static class AccountingCsv
{
    /// <summary>Заголовок CSV.</summary>
    public const string Header = "row_id;posted_on;entry_type;direction;amount;currency;reference;description";

    /// <summary>Формує один рядок CSV (роздільник <c>;</c>, десятковий роздільник <c>.</c>, дата ISO 8601).</summary>
    /// <param name="id">Ідентифікатор рядка.</param>
    /// <param name="date">Дата проведення.</param>
    /// <param name="type">Вид.</param>
    /// <param name="amount">Сума (додатна).</param>
    /// <param name="currency">Валюта.</param>
    /// <param name="reference">Посилання на джерело.</param>
    public static string Row(Guid id, DateOnly date, EntryType type, decimal amount, string currency, Guid reference)
    {
        var income = type is EntryType.TicketSale or EntryType.SeasonTicket;
        var desc = type switch
        {
            EntryType.TicketSale => "Квитки на матч", EntryType.SeasonTicket => "Абонемент",
            EntryType.TicketRefund => "Повернення за квитки", _ => "Місячне нарахування за контрактом",
        };
        return string.Join(';', id, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), type, income ? "Income" : "Expense",
            amount.ToString("0.00", CultureInfo.InvariantCulture), currency, reference, desc);
    }
}

/// <summary>Підключення модуля Finance до DI хоста Core.</summary>
public static class FinanceModuleExtensions
{
    /// <summary>Підключає БД модуля (роль, міграції), нарахування й обробники подій.</summary>
    /// <param name="services">Колекція сервісів.</param>
    /// <param name="configuration">Конфігурація.</param>
    public static IServiceCollection AddFinanceModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<AccrualService>();
        services.AddScoped<TicketSoldFinanceHandler>();
        services.AddScoped<IIntegrationEventHandler<TicketSold>>(sp => sp.GetRequiredService<TicketSoldFinanceHandler>());
        services.AddScoped<IIntegrationEventHandler<TicketRefunded>>(sp => sp.GetRequiredService<TicketSoldFinanceHandler>());
        services.AddScoped<IIntegrationEventHandler<SeasonTicketSold>>(sp => sp.GetRequiredService<TicketSoldFinanceHandler>());
        services.AddHostedService<AccrualWorker>();
        return services.AddModuleDatabase<FinanceDbContext>(configuration, FinanceModuleInfo.Schema, o => new FinanceDbContext(o));
    }

    /// <summary>Реєструє обробники подій Finance у споживачі Core (виклик із хоста).</summary>
    /// <param name="r">Реєстр обробників.</param>
    public static EventHandlerRegistry AddFinanceHandlers(this EventHandlerRegistry r) => r
        .Add<TicketSold, TicketSoldFinanceHandler>("ticketing.ticket.sold")
        .Add<TicketRefunded, TicketSoldFinanceHandler>("ticketing.ticket.refunded")
        .Add<SeasonTicketSold, TicketSoldFinanceHandler>("ticketing.seasonticket.sold");

    /// <summary>Мапить <c>/api/v1/finance</c> (політика FinanceRead: роль Finance + MFA; кожен доступ — у <c>audit.access_log</c>).</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static void MapFinanceEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/finance").RequireAuthorization(Policies.FinanceRead);

        g.MapGet("revenue", async (DateOnly? from, DateOnly? to, int? page, int? pageSize, FinanceDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var (p, ps) = ApiResults.Normalize(page, pageSize);
            var q = db.Revenue.AsNoTracking().AsQueryable();
            if (from is { } f) q = q.Where(r => r.PostedOn >= f);
            if (to is { } t) q = q.Where(r => r.PostedOn <= t);
            db.LogAccess(me, "FinanceRevenue", null, "List"); await db.SaveChangesAsync(ct);
            var total = await q.CountAsync(ct);
            var items = await q.OrderByDescending(r => r.PostedOn).ThenBy(r => r.Id).Skip((p - 1) * ps).Take(ps).ToListAsync(ct);
            return Results.Ok(new PagedResult<RevenueEntry>(items, p, ps, total));
        });

        g.MapGet("accruals", async (string? period, FinanceDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var q = db.Accruals.AsNoTracking().AsQueryable();
            if (period is not null)
            {
                if (!TryPeriod(period, out var start)) return ApiResults.Problem(Error.Validation("finance.period.invalid", "Період має формат yyyy-MM"));
                q = q.Where(a => a.Period == start);
            }
            db.LogAccess(me, "FinanceAccrual", period, "List"); await db.SaveChangesAsync(ct);
            return Results.Ok(await q.OrderByDescending(a => a.Period).ThenBy(a => a.ContractId).Take(1000).ToListAsync(ct));
        });

        g.MapPost("accruals/run", async (string period, AccrualService svc, FinanceDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            if (!TryPeriod(period, out var start)) return ApiResults.Problem(Error.Validation("finance.period.invalid", "Період має формат yyyy-MM"));
            if (start > DateOnly.FromDateTime(DateTime.UtcNow)) return ApiResults.Problem(Error.Unprocessable("finance.period.future", "Не можна нараховувати за майбутній місяць"));
            var n = await svc.RunAsync(start, ct);
            db.LogAccess(me, "FinanceAccrual", period, "Run"); await db.SaveChangesAsync(ct);
            return Results.Ok(new { period, accrued = n });
        });

        g.MapGet("exports", async (FinanceDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            db.LogAccess(me, "FinanceExport", null, "List"); await db.SaveChangesAsync(ct);
            return Results.Ok(await db.Batches.AsNoTracking().OrderByDescending(b => b.CreatedAt).Take(200).ToListAsync(ct));
        });

        g.MapPost("exports", async (string period, FinanceDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            if (!TryPeriod(period, out var start)) return ApiResults.Problem(Error.Validation("finance.period.invalid", "Період має формат yyyy-MM"));
            var end = start.AddMonths(1);
            var batch = new ExportBatch { Period = period, CreatedBy = me.UserId };
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.Batches.Add(batch);
            await db.SaveChangesAsync(ct);
            await db.Revenue.Where(r => r.PostedOn >= start && r.PostedOn < end && r.ExportBatchId == null).ExecuteUpdateAsync(u => u.SetProperty(r => r.ExportBatchId, batch.Id), ct);
            await db.Accruals.Where(a => a.Period == start && a.ExportBatchId == null).ExecuteUpdateAsync(u => u.SetProperty(a => a.ExportBatchId, batch.Id), ct);
            var rev = await db.Revenue.AsNoTracking().Where(r => r.ExportBatchId == batch.Id).OrderBy(r => r.PostedOn).ThenBy(r => r.Id).ToListAsync(ct);
            var acc = await db.Accruals.AsNoTracking().Where(a => a.ExportBatchId == batch.Id).OrderBy(a => a.ContractId).ToListAsync(ct);
            batch.RowCount = rev.Count + acc.Count;
            db.LogAccess(me, "FinanceExport", batch.Id.ToString(), "Export");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            var sb = new StringBuilder(AccountingCsv.Header).Append('\n');
            foreach (var r in rev) sb.Append(AccountingCsv.Row(r.Id, r.PostedOn, r.Type, r.Amount, "UAH", r.Reference)).Append('\n');
            foreach (var a in acc) sb.Append(AccountingCsv.Row(a.Id, a.Period, EntryType.ContractAccrual, a.Amount, a.Currency, a.ContractId)).Append('\n');
            return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", $"accounting-{period}-{batch.Id:N}.csv");
        });
    }

    private static bool TryPeriod(string s, out DateOnly start) =>
        DateOnly.TryParseExact(s + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start);
}
