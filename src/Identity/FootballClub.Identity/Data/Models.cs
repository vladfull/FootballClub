using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Identity.Data;

/// <summary>Обліковий запис користувача системи.</summary>
public class ApplicationUser : IdentityUser<Guid>
{
    /// <summary>Мова інтерфейсу користувача (<c>uk</c> або <c>en</c>).</summary>
    public string Locale { get; set; } = "uk";
    /// <summary>Чи активний обліковий запис.</summary>
    public bool IsActive { get; set; } = true;
}

/// <summary>Призначення користувача до команди (обмеження доступу за командою).</summary>
public class UserTeamAssignment
{
    /// <summary>Ідентифікатор користувача.</summary>
    public Guid UserId { get; set; }
    /// <summary>Ідентифікатор команди (з модуля Team сервісу Core).</summary>
    public Guid TeamId { get; set; }
}

/// <summary>Запис журналу спроб входу.</summary>
public class LoginAudit
{
    /// <summary>Ідентифікатор запису.</summary>
    public long Id { get; set; }
    /// <summary>Користувач; <c>null</c>, якщо логін невідомий.</summary>
    public Guid? UserId { get; set; }
    /// <summary>Введений логін.</summary>
    public string LoginName { get; set; } = "";
    /// <summary>Чи успішна спроба.</summary>
    public bool Success { get; set; }
    /// <summary>IP-адреса клієнта.</summary>
    public string? Ip { get; set; }
    /// <summary>Заголовок User-Agent.</summary>
    public string? UserAgent { get; set; }
    /// <summary>Час спроби (UTC).</summary>
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Причина невдачі або службова позначка кроку входу.</summary>
    public string? Reason { get; set; }
}

/// <summary>Запис журналу змін облікових записів, ролей і команд; лише додається.</summary>
public class IdentityChangeLog
{
    /// <summary>Ідентифікатор запису.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Тип сутності (<c>User</c>).</summary>
    public string EntityType { get; set; } = "User";
    /// <summary>Ідентифікатор сутності.</summary>
    public string EntityId { get; set; } = "";
    /// <summary>Дія: <c>Created</c>, <c>RolesChanged</c>, <c>TeamsChanged</c>, <c>Deactivated</c>, <c>Activated</c>, <c>Unlocked</c>.</summary>
    public string Action { get; set; } = "";
    /// <summary>Адміністратор, що виконав зміну.</summary>
    public Guid? ChangedBy { get; set; }
    /// <summary>Момент зміни (UTC).</summary>
    public DateTimeOffset ChangedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>JSON-масив змін <c>[{field, old, new}]</c>.</summary>
    public string Changes { get; set; } = "[]";
    /// <summary>Причина зміни.</summary>
    public string? Reason { get; set; }
}

/// <summary>Контекст бази <c>identity</c>: Identity, OpenIddict, призначення команд і журнал входів.</summary>
/// <param name="options">Параметри контексту.</param>
public class IdentityDb(DbContextOptions<IdentityDb> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    /// <summary>Таблиця <c>user_team_assignments</c>.</summary>
    public DbSet<UserTeamAssignment> UserTeamAssignments => Set<UserTeamAssignment>();
    /// <summary>Таблиця <c>login_audit</c>.</summary>
    public DbSet<LoginAudit> LoginAudits => Set<LoginAudit>();
    /// <summary>Таблиця <c>identity_change_log</c>.</summary>
    public DbSet<IdentityChangeLog> ChangeLog => Set<IdentityChangeLog>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.UseOpenIddict<Guid>();
        b.Entity<UserTeamAssignment>(e => { e.ToTable("user_team_assignments"); e.HasKey(x => new { x.UserId, x.TeamId }); });
        b.Entity<LoginAudit>(e => { e.ToTable("login_audit"); e.HasKey(x => x.Id); });
        b.Entity<IdentityChangeLog>(e =>
        {
            e.ToTable("identity_change_log"); e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Changes).HasColumnType("jsonb");
            e.HasIndex(x => new { x.EntityId, x.ChangedAt });
        });
    }
}
