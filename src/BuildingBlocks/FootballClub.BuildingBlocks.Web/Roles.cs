namespace FootballClub.BuildingBlocks.Web;

/// <summary>Коди ролей системи.</summary>
public static class Roles
{
    /// <summary>Роль: Адміністратор системи (ІТ).</summary>
    public const string Admin = "Admin";

    /// <summary>Роль: Тренерський штаб.</summary>
    public const string Coach = "Coach";

    /// <summary>Роль: Лікар, фізіотерапевт.</summary>
    public const string Medical = "Medical";

    /// <summary>Роль: Аналітик спортивної науки.</summary>
    public const string SportsScience = "SportsScience";

    /// <summary>Роль: Скаут.</summary>
    public const string Scout = "Scout";

    /// <summary>Роль: Спортивний директор.</summary>
    public const string SportingDirector = "SportingDirector";

    /// <summary>Роль: Юрист / трансферний менеджер.</summary>
    public const string Legal = "Legal";

    /// <summary>Роль: Служба персоналу.</summary>
    public const string HR = "HR";

    /// <summary>Роль: Відділ квитків і членства.</summary>
    public const string TicketManager = "TicketManager";

    /// <summary>Роль: Маркетинг і спонсорство.</summary>
    public const string Marketing = "Marketing";

    /// <summary>Роль: Фінансовий відділ.</summary>
    public const string Finance = "Finance";

    /// <summary>Роль: Керівництво (лише агреговані панелі).</summary>
    public const string Executive = "Executive";

    /// <summary>Роль: Гравець.</summary>
    public const string Player = "Player";

    /// <summary>Роль: Вболівальник.</summary>
    public const string Fan = "Fan";

    /// <summary>Перелік усіх ролей.</summary>
    public static readonly string[] All =
        [Admin, Coach, Medical, SportsScience, Scout, SportingDirector, Legal, HR, TicketManager, Marketing, Finance, Executive, Player, Fan];

    /// <summary>Ролі, для яких TOTP обов'язковий.</summary>
    public static readonly string[] MfaRequired = [Medical, Legal, Finance, SportingDirector, Admin];
}
