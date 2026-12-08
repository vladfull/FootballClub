using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Persistence;

namespace FootballClub.Core.Modules.Team;

/// <summary>Категорія команди.</summary>
public enum TeamCategory
{
    /// <summary>Перша команда.</summary>
    FirstTeam,
    /// <summary>Команда U-19.</summary>
    U19,
    /// <summary>Академія.</summary>
    Academy
}

/// <summary>Статус гравця в системі.</summary>
public enum PlayerStatus
{
    /// <summary>Створений, очікує реєстрації й первинного огляду.</summary>
    PendingRegistration,
    /// <summary>Активний гравець.</summary>
    Active,
    /// <summary>В оренді.</summary>
    OnLoan,
    /// <summary>Архівований (фізичне видалення неможливе).</summary>
    Archived,
    /// <summary>Знеособлений.</summary>
    Anonymized
}

/// <summary>Статус матчу.</summary>
public enum MatchStatus
{
    /// <summary>Заплановано.</summary>
    Scheduled,
    /// <summary>Призупинено.</summary>
    Suspended,
    /// <summary>Перенесено.</summary>
    Postponed,
    /// <summary>Зіграно.</summary>
    Played,
    /// <summary>Скасовано.</summary>
    Cancelled
}

/// <summary>Місце проведення матчу.</summary>
public enum MatchVenue
{
    /// <summary>Вдома.</summary>
    Home,
    /// <summary>На виїзді.</summary>
    Away,
    /// <summary>Нейтральне поле.</summary>
    Neutral
}

/// <summary>Команда клубу (<c>team.teams</c>).</summary>
[Audited]
public sealed class Team : Entity<Guid>
{
    private Team() { }

    /// <summary>Створює команду.</summary>
    /// <param name="name">Назва.</param>
    /// <param name="category">Категорія.</param>
    /// <param name="ageGroup">Вікова група.</param>
    /// <param name="id">Ідентифікатор (за замовчуванням новий UUID v7).</param>
    public Team(string name, TeamCategory category, string? ageGroup, Guid? id = null)
    {
        Id = id ?? Guid.CreateVersion7();
        Name = name; Category = category; AgeGroup = ageGroup;
    }

    /// <summary>Назва команди.</summary>
    public string Name { get; set; } = "";
    /// <summary>Категорія.</summary>
    public TeamCategory Category { get; set; }
    /// <summary>Вікова група (для юнацьких команд).</summary>
    public string? AgeGroup { get; set; }
    /// <summary>Версія рядка (<c>xmin</c>) для оптимістичного блокування.</summary>
    public uint Version { get; set; }
}

/// <summary>Гравець (<c>team.players</c>).</summary>
[Audited]
public sealed class Player : Entity<Guid>
{
    private Player() { }

    /// <summary>Створює гравця зі статусом <see cref="PlayerStatus.PendingRegistration"/>.</summary>
    public Player(string firstName, string lastName, string firstNameEn, string lastNameEn, DateOnly birthDate,
        string[] nationalities, string? passportNo, string[] positions, string? preferredFoot, int? heightCm, int? weightKg,
        int? shirtNumber, Guid teamId, string? guardianContact)
    {
        Id = Guid.CreateVersion7();
        FirstName = firstName; LastName = lastName; FirstNameEn = firstNameEn; LastNameEn = lastNameEn;
        BirthDate = birthDate; Nationalities = nationalities; PassportNo = passportNo; Positions = positions;
        PreferredFoot = preferredFoot; HeightCm = heightCm; WeightKg = weightKg; ShirtNumber = shirtNumber;
        TeamId = teamId; GuardianContact = guardianContact; Status = PlayerStatus.PendingRegistration;
    }

    /// <summary>Ім'я.</summary>
    public string FirstName { get; set; } = "";
    /// <summary>Прізвище.</summary>
    public string LastName { get; set; } = "";
    /// <summary>Ім'я латиницею.</summary>
    public string FirstNameEn { get; set; } = "";
    /// <summary>Прізвище латиницею.</summary>
    public string LastNameEn { get; set; } = "";
    /// <summary>Дата народження.</summary>
    public DateOnly BirthDate { get; set; }
    /// <summary>Громадянства.</summary>
    public string[] Nationalities { get; set; } = [];
    /// <summary>Номер паспорта (чутливе поле; шифрування на рівні застосунку — етап M2).</summary>
    [AuditMasked] public string? PassportNo { get; set; }
    /// <summary>Ігрові позиції.</summary>
    public string[] Positions { get; set; } = [];
    /// <summary>Провідна нога.</summary>
    public string? PreferredFoot { get; set; }
    /// <summary>Зріст, см.</summary>
    public int? HeightCm { get; set; }
    /// <summary>Вага, кг.</summary>
    public int? WeightKg { get; set; }
    /// <summary>Ігровий номер.</summary>
    public int? ShirtNumber { get; set; }
    /// <summary>Команда.</summary>
    public Guid TeamId { get; set; }
    /// <summary>Статус.</summary>
    public PlayerStatus Status { get; set; }
    /// <summary>Ключ фото в об'єктному сховищі.</summary>
    public string? PhotoObjectKey { get; set; }
    /// <summary>Контакт опікуна (для неповнолітніх; чутливе поле).</summary>
    [AuditMasked] public string? GuardianContact { get; set; }
    /// <summary>Версія рядка (<c>xmin</c>).</summary>
    public uint Version { get; set; }

    /// <summary>Чи гравець неповнолітній на вказану дату.</summary>
    /// <param name="today">Дата, на яку обчислюється вік.</param>
    public bool IsMinor(DateOnly today) => BirthDate.AddYears(18) > today;

    /// <summary>Змінює статус за дозволеними переходами: <c>PendingRegistration → Active</c>, <c>Active ⇄ OnLoan</c>.</summary>
    /// <param name="to">Цільовий статус.</param>
    public Result ChangeStatus(PlayerStatus to)
    {
        var ok = (Status, to) is (PlayerStatus.PendingRegistration, PlayerStatus.Active)
            or (PlayerStatus.Active, PlayerStatus.OnLoan) or (PlayerStatus.OnLoan, PlayerStatus.Active);
        if (!ok) return Result.Failure(Error.Unprocessable("team.player.invalid_transition", $"Перехід {Status} → {to} неможливий"));
        Status = to;
        return Result.Success();
    }

    /// <summary>Архівує гравця (фізичне видалення неможливе).</summary>
    public Result Archive()
    {
        if (Status is PlayerStatus.Archived or PlayerStatus.Anonymized)
            return Result.Failure(Error.Unprocessable("team.player.invalid_transition", "Гравець уже архівований"));
        Status = PlayerStatus.Archived;
        return Result.Success();
    }
}

/// <summary>Працівник клубу (<c>team.staff_members</c>).</summary>
[Audited]
public sealed class StaffMember : Entity<Guid>
{
    private StaffMember() { }

    /// <summary>Створює запис працівника.</summary>
    public StaffMember(Guid? userId, string firstName, string lastName, string position, string department, Guid[] teamIds, Guid? id = null)
    {
        Id = id ?? Guid.CreateVersion7();
        UserId = userId; FirstName = firstName; LastName = lastName; Position = position; Department = department; TeamIds = teamIds;
    }

    /// <summary>Обліковий запис Identity (якщо є).</summary>
    public Guid? UserId { get; set; }
    /// <summary>Ім'я.</summary>
    public string FirstName { get; set; } = "";
    /// <summary>Прізвище.</summary>
    public string LastName { get; set; } = "";
    /// <summary>Посада.</summary>
    public string Position { get; set; } = "";
    /// <summary>Відділ (<c>Coaching</c>, <c>Medical</c>, <c>Scouting</c>, <c>Management</c>, <c>Administration</c>).</summary>
    public string Department { get; set; } = "";
    /// <summary>Команди, у яких працює.</summary>
    public Guid[] TeamIds { get; set; } = [];
    /// <summary>Версія рядка (<c>xmin</c>).</summary>
    public uint Version { get; set; }
}

/// <summary>Матч (<c>team.matches</c>, без полів продажу квитків).</summary>
[Audited]
public sealed class Match : Entity<Guid>
{
    private Match() { }

    /// <summary>Створює матч зі статусом <see cref="MatchStatus.Scheduled"/>.</summary>
    public Match(string competition, string opponent, DateTimeOffset kickoffAt, MatchVenue venue, Guid? id = null)
    {
        Id = id ?? Guid.CreateVersion7();
        Competition = competition; Opponent = opponent; KickoffAt = kickoffAt; Venue = venue; Status = MatchStatus.Scheduled;
    }

    /// <summary>Змагання.</summary>
    public string Competition { get; set; } = "";
    /// <summary>Суперник.</summary>
    public string Opponent { get; set; } = "";
    /// <summary>Час початку.</summary>
    public DateTimeOffset KickoffAt { get; set; }
    /// <summary>Місце проведення.</summary>
    public MatchVenue Venue { get; set; }
    /// <summary>Стадіон (довідник Ticketing; заповнюється пізніше).</summary>
    public Guid? StadiumId { get; set; }
    /// <summary>Статус.</summary>
    public MatchStatus Status { get; set; }
    /// <summary>Нова дата після перенесення.</summary>
    public DateTimeOffset? PostponedTo { get; set; }
    /// <summary>Результат (напр. <c>2:1</c>).</summary>
    public string? Score { get; set; }
    /// <summary>Версія рядка (<c>xmin</c>).</summary>
    public uint Version { get; set; }

    private Result Fail(string action) =>
        Result.Failure(Error.Unprocessable("team.match.invalid_transition", $"Дія «{action}» неможлива зі статусу {Status}"));

    /// <summary>Переносить матч: <c>Scheduled | Suspended → Postponed</c>.</summary>
    /// <param name="newKickoffAt">Нова дата, якщо відома.</param>
    public Result Postpone(DateTimeOffset? newKickoffAt)
    {
        if (Status is not (MatchStatus.Scheduled or MatchStatus.Suspended)) return Fail("postpone");
        Status = MatchStatus.Postponed; PostponedTo = newKickoffAt;
        return Result.Success();
    }

    /// <summary>Призупиняє матч: <c>Scheduled → Suspended</c>.</summary>
    public Result Suspend()
    {
        if (Status != MatchStatus.Scheduled) return Fail("suspend");
        Status = MatchStatus.Suspended;
        return Result.Success();
    }

    /// <summary>Відновлює матч: <c>Suspended → Scheduled</c>.</summary>
    public Result Resume()
    {
        if (Status != MatchStatus.Suspended) return Fail("resume");
        Status = MatchStatus.Scheduled;
        return Result.Success();
    }

    /// <summary>Скасовує матч: <c>Scheduled → Cancelled</c>.</summary>
    public Result Cancel()
    {
        if (Status != MatchStatus.Scheduled) return Fail("cancel");
        Status = MatchStatus.Cancelled;
        return Result.Success();
    }

    /// <summary>Фіксує результат: <c>Scheduled | Suspended → Played</c>.</summary>
    /// <param name="result">Результат матчу.</param>
    public Result Play(string result)
    {
        if (Status is not (MatchStatus.Scheduled or MatchStatus.Suspended)) return Fail("result");
        Status = MatchStatus.Played; Score = result;
        return Result.Success();
    }

    /// <summary>Змінює час початку для матчу в статусі <c>Scheduled</c> або <c>Postponed</c> (останній повертається в <c>Scheduled</c>).</summary>
    /// <param name="newKickoffAt">Новий час початку.</param>
    public Result Reschedule(DateTimeOffset newKickoffAt)
    {
        if (Status is not (MatchStatus.Scheduled or MatchStatus.Postponed)) return Fail("reschedule");
        KickoffAt = newKickoffAt; PostponedTo = null; Status = MatchStatus.Scheduled;
        return Result.Success();
    }
}
