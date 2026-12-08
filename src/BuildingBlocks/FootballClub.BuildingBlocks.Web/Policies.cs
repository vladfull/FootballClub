using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace FootballClub.BuildingBlocks.Web;

/// <summary>Іменовані політики авторизації.</summary>
public static class Policies
{
    /// <summary>Політика: читання медичних даних (потрібен MFA).</summary>
    public const string MedicalRead = nameof(MedicalRead);

    /// <summary>Політика: запис медичних даних (потрібен MFA).</summary>
    public const string MedicalWrite = nameof(MedicalWrite);

    /// <summary>Політика: читання статусу допуску без медичних подробиць.</summary>
    public const string ClearanceRead = nameof(ClearanceRead);

    /// <summary>Політика: читання контрактів (потрібен MFA).</summary>
    public const string ContractsRead = nameof(ContractsRead);

    /// <summary>Політика: читання документів контрактів (без Executive; потрібен MFA).</summary>
    public const string ContractDocumentsRead = nameof(ContractDocumentsRead);

    /// <summary>Політика: читання трансферів (SD, Legal, Finance; Executive — без сум; MFA).</summary>
    public const string TransfersRead = nameof(TransfersRead);

    /// <summary>Політика: читання документів трансферів (SD, Legal, Finance; MFA).</summary>
    public const string TransferDocumentsRead = nameof(TransferDocumentsRead);

    /// <summary>Політика: запис трансферів (SD, Legal; MFA).</summary>
    public const string TransfersWrite = nameof(TransfersWrite);

    /// <summary>Політика: запис контрактів (потрібен MFA).</summary>
    public const string ContractsWrite = nameof(ContractsWrite);

    /// <summary>Політика: читання фінансових даних (потрібен MFA).</summary>
    public const string FinanceRead = nameof(FinanceRead);

    /// <summary>Політика: адміністрування продажу квитків.</summary>
    public const string TicketingAdmin = nameof(TicketingAdmin);

    /// <summary>Політика: вболівальник (продаж квитків, кабінет).</summary>
    public const string FanOnly = nameof(FanOnly);

    /// <summary>Політика: клієнт турнікетів (client credentials, scope <c>ticketing.entry</c>).</summary>
    public const string Gates = nameof(Gates);

    /// <summary>Політика: перегляд запитів суб'єктів даних (Admin або Medical з MFA; Medical бачить лише запити, що чекають його підтвердження).</summary>
    public const string DataSubjectRead = nameof(DataSubjectRead);

    /// <summary>Політика: підтвердження медичної частини експорту (Medical з MFA).</summary>
    public const string MedicalConfirm = nameof(MedicalConfirm);

    /// <summary>Політика: внутрішні API персональних даних для сервісів (client credentials, scope <c>privacy.internal</c>).</summary>
    public const string PrivacyInternal = nameof(PrivacyInternal);

    /// <summary>Політика: панель готовності складу (Admin, Coach, Medical, SportsScience, SportingDirector; Executive — лише агрегати).</summary>
    public const string AnalyticsSquad = nameof(AnalyticsSquad);

    /// <summary>Політика: панель днів травм (ті самі ролі, що й готовність складу).</summary>
    public const string AnalyticsInjuries = nameof(AnalyticsInjuries);

    /// <summary>Політика: панель витрат на контракти (SportingDirector, Legal, Finance, Admin; Executive — агрегати; потрібен MFA).</summary>
    public const string AnalyticsContractCosts = nameof(AnalyticsContractCosts);

    /// <summary>Політика: панелі продажу квитків (Admin, TicketManager, Marketing, Finance, Executive).</summary>
    public const string AnalyticsTickets = nameof(AnalyticsTickets);

    /// <summary>Політика: панель відвідуваності (Admin, TicketManager, Marketing, Executive).</summary>
    public const string AnalyticsAttendance = nameof(AnalyticsAttendance);

    /// <summary>Політика: панель членства (Admin, TicketManager, Marketing, Finance, Executive).</summary>
    public const string AnalyticsMembership = nameof(AnalyticsMembership);

    /// <summary>Політика: агреговані панелі керівництва.</summary>
    public const string ExecutiveDashboards = nameof(ExecutiveDashboards);

    /// <summary>Політика: читання журналу змін (матриця доступу); обсяг сутностей додатково обмежується за роллю.</summary>
    public const string AuditRead = nameof(AuditRead);

    /// <summary>Політика: адміністрування (потрібен MFA).</summary>
    public const string AdminOnly = nameof(AdminOnly);

    /// <summary>Вимагає в токені твердження <c>amr=mfa</c>.</summary>
    private static void Mfa(AuthorizationPolicyBuilder b) =>
        b.RequireAssertion(c => c.User.HasClaim("amr", "mfa"));

    /// <summary>Реєструє політики авторизації; політики для медичних, контрактних і фінансових даних вимагають <c>amr=mfa</c>.</summary>
    /// <param name="s">Колекція сервісів.</param>
    public static IServiceCollection AddFootballClubPolicies(this IServiceCollection s) =>
        s.AddAuthorizationBuilder()
            .AddPolicy(MedicalRead, b => { b.RequireRole(Roles.Medical); Mfa(b); })
            .AddPolicy(MedicalWrite, b => { b.RequireRole(Roles.Medical); Mfa(b); })
            .AddPolicy(ClearanceRead, b => b.RequireRole(Roles.Admin, Roles.Coach, Roles.Medical, Roles.SportsScience, Roles.SportingDirector, Roles.Executive))
            .AddPolicy(ContractsRead, b => { b.RequireRole(Roles.SportingDirector, Roles.Legal, Roles.HR, Roles.Finance, Roles.Executive); Mfa(b); })
            .AddPolicy(ContractDocumentsRead, b => { b.RequireRole(Roles.SportingDirector, Roles.Legal, Roles.HR, Roles.Finance); Mfa(b); })
            .AddPolicy(TransfersRead, b => { b.RequireRole(Roles.SportingDirector, Roles.Legal, Roles.Finance, Roles.Executive); Mfa(b); })
            .AddPolicy(TransferDocumentsRead, b => { b.RequireRole(Roles.SportingDirector, Roles.Legal, Roles.Finance); Mfa(b); })
            .AddPolicy(TransfersWrite, b => { b.RequireRole(Roles.SportingDirector, Roles.Legal); Mfa(b); })
            .AddPolicy(ContractsWrite, b => { b.RequireRole(Roles.Legal); Mfa(b); })
            .AddPolicy(FinanceRead, b => { b.RequireRole(Roles.Finance); Mfa(b); })
            .AddPolicy(TicketingAdmin, b => b.RequireRole(Roles.TicketManager))
            .AddPolicy(FanOnly, b => b.RequireRole(Roles.Fan))
            .AddPolicy(Gates, b => b.RequireAssertion(c => c.User.HasClaim("scope", "ticketing.entry") || c.User.FindAll("scope").Any(x => x.Value.Split(' ').Contains("ticketing.entry"))))
            .AddPolicy(DataSubjectRead, b => { b.RequireRole(Roles.Admin, Roles.Medical); Mfa(b); })
            .AddPolicy(MedicalConfirm, b => { b.RequireRole(Roles.Medical); Mfa(b); })
            .AddPolicy(PrivacyInternal, b => b.RequireAssertion(c => c.User.FindAll("scope").Any(x => x.Value.Split(' ').Contains("privacy.internal"))))
            .AddPolicy(AnalyticsSquad, b => b.RequireRole(Roles.Admin, Roles.Coach, Roles.Medical, Roles.SportsScience, Roles.SportingDirector, Roles.Executive))
            .AddPolicy(AnalyticsInjuries, b => b.RequireRole(Roles.Admin, Roles.Coach, Roles.Medical, Roles.SportsScience, Roles.SportingDirector, Roles.Executive))
            .AddPolicy(AnalyticsContractCosts, b => { b.RequireRole(Roles.Admin, Roles.SportingDirector, Roles.Legal, Roles.Finance, Roles.Executive); Mfa(b); })
            .AddPolicy(AnalyticsTickets, b => b.RequireRole(Roles.Admin, Roles.TicketManager, Roles.Marketing, Roles.Finance, Roles.Executive))
            .AddPolicy(AnalyticsAttendance, b => b.RequireRole(Roles.Admin, Roles.TicketManager, Roles.Marketing, Roles.Executive))
            .AddPolicy(AnalyticsMembership, b => b.RequireRole(Roles.Admin, Roles.TicketManager, Roles.Marketing, Roles.Finance, Roles.Executive))
            .AddPolicy(ExecutiveDashboards, b => b.RequireRole(Roles.Executive))
            .AddPolicy(AuditRead, b => b.RequireRole(Roles.Admin, Roles.Coach, Roles.Medical, Roles.SportingDirector, Roles.Legal, Roles.TicketManager))
            .AddPolicy(AdminOnly, b => { b.RequireRole(Roles.Admin); Mfa(b); })
            .Services;
}
