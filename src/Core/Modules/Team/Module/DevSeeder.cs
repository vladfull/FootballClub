using FootballClub.BuildingBlocks.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FootballClub.Core.Modules.Team;

/// <summary>Демонстраційні дані модуля Team для локальної розробки; вимикається в усіх інших середовищах.</summary>
public static class TeamDevSeeder
{
    /// <summary>Додає 3 команди, гравців, працівників і 10 матчів, якщо таблиця команд порожня (повторний запуск нічого не змінює).</summary>
    /// <param name="sp">Кореневий провайдер сервісів.</param>
    public static async Task SeedAsync(IServiceProvider sp)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TeamDbContext>();
        if (await db.Teams.AnyAsync()) { await EnsureExternalIdsAsync(db); return; }

        db.Teams.AddRange(
            new Team("Перша команда", TeamCategory.FirstTeam, null, DemoSeed.FirstTeam),
            new Team("U-19", TeamCategory.U19, "U19", DemoSeed.U19),
            new Team("Академія", TeamCategory.Academy, "U15", DemoSeed.Academy));

        Player P(string fn, string ln, string fnEn, string lnEn, string birth, string pos, int num, Guid team, string? guardian = null)
        {
            var p = new Player(fn, ln, fnEn, lnEn, DateOnly.Parse(birth), ["UA"], null, [pos], "Right", 180, 75, num, team, guardian);
            if (guardian is null) p.ChangeStatus(PlayerStatus.Active);
            return p;
        }
        db.Players.AddRange(
            P("Олександр", "Коваленко", "Oleksandr", "Kovalenko", "1997-03-14", "GK", 1, DemoSeed.FirstTeam),
            P("Андрій", "Шевченко", "Andriy", "Shevchenko", "1995-07-02", "CB", 4, DemoSeed.FirstTeam),
            P("Максим", "Бондаренко", "Maksym", "Bondarenko", "1999-11-23", "CM", 8, DemoSeed.FirstTeam),
            P("Денис", "Ткаченко", "Denys", "Tkachenko", "2001-01-30", "ST", 9, DemoSeed.FirstTeam),
            P("Іван", "Мельник", "Ivan", "Melnyk", "2007-05-19", "LW", 11, DemoSeed.U19, "+380501112233"),
            P("Роман", "Кравчук", "Roman", "Kravchuk", "2006-09-08", "CM", 6, DemoSeed.U19, "+380502223344"),
            P("Тарас", "Олійник", "Taras", "Oliinyk", "2010-02-11", "RB", 2, DemoSeed.Academy, "+380503334455"));

        var coach = Guid.Parse("0196b0a0-0000-7000-8000-0000000000a1");
        db.Staff.AddRange(
            new StaffMember(null, "Сергій", "Литвин", "Головний тренер", "Coaching", [DemoSeed.FirstTeam], coach),
            new StaffMember(null, "Наталія", "Гончар", "Лікар команди", "Medical", [DemoSeed.FirstTeam, DemoSeed.U19]),
            new StaffMember(null, "Віктор", "Руденко", "Тренер U-19", "Coaching", [DemoSeed.U19]),
            new StaffMember(null, "Ольга", "Савченко", "Спортивний директор", "Management", []));

        var now = DateTimeOffset.UtcNow;
        Match M(string comp, string opp, int days, MatchVenue v) => new(comp, opp, now.AddDays(days).Date.AddHours(17), v);
        var played1 = M("Прем'єр-ліга", "Динамо Київ", -21, MatchVenue.Home); played1.Play("2:1");
        var played2 = M("Прем'єр-ліга", "Шахтар", -14, MatchVenue.Away); played2.Play("0:0");
        var played3 = M("Кубок", "Карпати", -7, MatchVenue.Home); played3.Play("3:0");
        var cancelled = M("Товариський", "Верес", -3, MatchVenue.Neutral); cancelled.Cancel();
        var postponed = M("Прем'єр-ліга", "Зоря", 5, MatchVenue.Away); postponed.Postpone(now.AddDays(19));
        db.Matches.AddRange(played1, played2, played3, cancelled, postponed,
            M("Прем'єр-ліга", "Ворскла", 3, MatchVenue.Home), M("Прем'єр-ліга", "Дніпро-1", 10, MatchVenue.Away),
            M("Кубок", "Металіст 1925", 17, MatchVenue.Home), M("Прем'єр-ліга", "Колос", 24, MatchVenue.Home),
            M("Прем'єр-ліга", "Рух", 31, MatchVenue.Away));
        foreach (var m in db.Matches.Local.Where(m => m.Status == MatchStatus.Scheduled && m.Venue == MatchVenue.Home && m.KickoffAt > now).ToList())
            FootballClub.BuildingBlocks.Messaging.OutboxExtensions.AddOutboxEvent(db, new FootballClub.IntegrationEvents.MatchScheduled(
                Guid.CreateVersion7(), now, Guid.NewGuid(), m.Id, m.Competition, m.Opponent, m.KickoffAt, m.Venue.ToString()));
        await db.SaveChangesAsync();
        await EnsureExternalIdsAsync(db);
    }

    /// <summary>Прив'язує демо-ідентифікатори GPS-провайдера (<c>FT-01…</c>, <c>U19-…</c>) до демо-гравців; для вже існуючих БД додає лише відсутні.</summary>
    private static async Task EnsureExternalIdsAsync(TeamDbContext db)
    {
        var gps = new (Guid Team, string Last, string Ext)[]
        {
            (DemoSeed.FirstTeam, "Коваленко", "FT-01"), (DemoSeed.FirstTeam, "Шевченко", "FT-04"), (DemoSeed.FirstTeam, "Бондаренко", "FT-08"),
            (DemoSeed.FirstTeam, "Ткаченко", "FT-09"), (DemoSeed.U19, "Мельник", "U19-11"), (DemoSeed.U19, "Кравчук", "U19-06"),
        };
        foreach (var (team, last, ext) in gps)
        {
            if (await db.ExternalIds.AnyAsync(x => x.Provider == "GPS" && x.ExternalId == ext)) continue;
            var player = await db.Players.Where(p => p.TeamId == team && p.LastName == last).OrderBy(p => p.CreatedAt).FirstOrDefaultAsync();
            if (player is null || await db.ExternalIds.AnyAsync(x => x.PlayerId == player.Id && x.Provider == "GPS")) continue;
            db.ExternalIds.Add(new PlayerExternalId { PlayerId = player.Id, Provider = "GPS", ExternalId = ext });
        }
        await db.SaveChangesAsync();
    }
}
