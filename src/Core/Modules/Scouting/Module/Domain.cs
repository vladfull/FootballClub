using System.Text.Json;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Persistence;

namespace FootballClub.Core.Modules.Scouting;

/// <summary>Рекомендація скаута за кандидатом.</summary>
public enum Recommendation
{
    /// <summary>Підписувати.</summary>
    Sign,
    /// <summary>Спостерігати далі.</summary>
    Monitor,
    /// <summary>Відхилити.</summary>
    Reject
}

/// <summary>Кандидат — потенційний гравець (<c>scouting.candidates</c>).</summary>
[Audited]
public sealed class Candidate : Entity<Guid>
{
    /// <summary>Ім'я.</summary>
    public string FirstName { get; set; } = "";
    /// <summary>Прізвище.</summary>
    public string LastName { get; set; } = "";
    /// <summary>Дата народження.</summary>
    public DateOnly BirthDate { get; set; }
    /// <summary>Громадянства (коди країн).</summary>
    public string[] Nationalities { get; set; } = [];
    /// <summary>Поточний клуб.</summary>
    public string? CurrentClub { get; set; }
    /// <summary>Позиції.</summary>
    public string[] Positions { get; set; } = [];
    /// <summary>Контакт агента.</summary>
    public string? AgentContact { get; set; }
    /// <summary>Орієнтовна ринкова вартість.</summary>
    public decimal? MarketValueEstimate { get; set; }
    /// <summary>Гравець, на якого перетворено кандидата.</summary>
    public Guid? ConvertedPlayerId { get; set; }
    /// <summary>Хто створив запис (власник для ролі Scout).</summary>
    public Guid CreatedBy { get; set; }
    /// <summary>Версія рядка (<c>xmin</c>).</summary>
    public uint Version { get; set; }

    /// <summary>Створює кандидата.</summary>
    /// <param name="firstName">Ім'я.</param>
    /// <param name="lastName">Прізвище.</param>
    /// <param name="birthDate">Дата народження.</param>
    /// <param name="nationalities">Громадянства.</param>
    /// <param name="positions">Позиції.</param>
    /// <param name="createdBy">Автор запису.</param>
    public Candidate(string firstName, string lastName, DateOnly birthDate, string[] nationalities, string[] positions, Guid createdBy)
    {
        Id = Guid.CreateVersion7(); FirstName = firstName; LastName = lastName; BirthDate = birthDate; Nationalities = nationalities; Positions = positions; CreatedBy = createdBy;
    }

    private Candidate() { }
}

/// <summary>Скаутський звіт (<c>scouting.scout_reports</c>); <c>ClientGeneratedId</c> забезпечує ідемпотентну офлайн-синхронізацію.</summary>
[Audited]
public sealed class ScoutReport : Entity<Guid>
{
    /// <summary>Кандидат.</summary>
    public Guid CandidateId { get; set; }
    /// <summary>Скаут-автор.</summary>
    public Guid ScoutId { get; set; }
    /// <summary>Матч, що спостерігався.</summary>
    public string MatchObserved { get; set; } = "";
    /// <summary>Коли спостерігали.</summary>
    public DateTimeOffset ObservedAt { get; set; }
    /// <summary>Оцінки за критеріями (JSON-об'єкт «ключ → 1–10»).</summary>
    public string RatingsJson { get; set; } = "{}";
    /// <summary>Загальна оцінка 1–10.</summary>
    public int OverallRating { get; set; }
    /// <summary>Оцінка потенціалу 1–10.</summary>
    public int PotentialRating { get; set; }
    /// <summary>Рекомендація.</summary>
    public Recommendation Recommendation { get; set; }
    /// <summary>Коментар.</summary>
    public string? Comment { get; set; }
    /// <summary>Посилання на відео.</summary>
    public string[] VideoLinks { get; set; } = [];
    /// <summary>Ідентифікатор, згенерований клієнтом (унікальний).</summary>
    public Guid ClientGeneratedId { get; set; }
    /// <summary>Чи створено звіт у режимі офлайн.</summary>
    public bool CreatedOffline { get; set; }
    /// <summary>Версія рядка (<c>xmin</c>).</summary>
    public uint Version { get; set; }

    /// <summary>Оцінки за критеріями.</summary>
    public Dictionary<string, int> Ratings => JsonSerializer.Deserialize<Dictionary<string, int>>(RatingsJson) ?? [];

    /// <summary>Створює звіт.</summary>
    /// <param name="candidateId">Кандидат.</param>
    /// <param name="scoutId">Скаут.</param>
    /// <param name="clientGeneratedId">Ідентифікатор клієнта.</param>
    public ScoutReport(Guid candidateId, Guid scoutId, Guid clientGeneratedId)
    {
        Id = Guid.CreateVersion7(); CandidateId = candidateId; ScoutId = scoutId; ClientGeneratedId = clientGeneratedId;
    }

    private ScoutReport() { }
}

/// <summary>Критерій оцінювання (<c>scouting.rating_criteria</c>).</summary>
public sealed class RatingCriterion
{
    /// <summary>Ключ критерію.</summary>
    public string Key { get; set; } = "";
    /// <summary>Назва українською.</summary>
    public string NameUk { get; set; } = "";
    /// <summary>Назва англійською.</summary>
    public string NameEn { get; set; } = "";
    /// <summary>Група позицій (<c>GK</c>, <c>DEF</c>, <c>MID</c>, <c>FWD</c>) або <c>null</c> для всіх.</summary>
    public string? PositionGroup { get; set; }
    /// <summary>Чи активний критерій.</summary>
    public bool Active { get; set; } = true;
}

/// <summary>Шорт-лист кандидатів за позицією (<c>scouting.shortlists</c>).</summary>
[Audited]
public sealed class Shortlist : Entity<Guid>
{
    /// <summary>Назва.</summary>
    public string Title { get; set; } = "";
    /// <summary>Позиція.</summary>
    public string Position { get; set; } = "";
    /// <summary>Сезон.</summary>
    public string Season { get; set; } = "";
    /// <summary>Власник.</summary>
    public Guid OwnerId { get; set; }
    /// <summary>Версія рядка (<c>xmin</c>).</summary>
    public uint Version { get; set; }
    /// <summary>Кандидати.</summary>
    public List<ShortlistItem> Items { get; set; } = [];

    /// <summary>Створює шорт-лист.</summary>
    /// <param name="title">Назва.</param>
    /// <param name="position">Позиція.</param>
    /// <param name="season">Сезон.</param>
    /// <param name="ownerId">Власник.</param>
    public Shortlist(string title, string position, string season, Guid ownerId)
    {
        Id = Guid.CreateVersion7(); Title = title; Position = position; Season = season; OwnerId = ownerId;
    }

    private Shortlist() { }
}

/// <summary>Кандидат у шорт-листі (<c>scouting.shortlist_items</c>).</summary>
public sealed class ShortlistItem
{
    /// <summary>Шорт-лист.</summary>
    public Guid ShortlistId { get; set; }
    /// <summary>Кандидат.</summary>
    public Guid CandidateId { get; set; }
    /// <summary>Місце в рейтингу.</summary>
    public int Rank { get; set; }
    /// <summary>Нотатка.</summary>
    public string? Note { get; set; }
}
