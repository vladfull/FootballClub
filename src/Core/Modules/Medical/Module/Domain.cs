using FootballClub.BuildingBlocks.Persistence;
using FootballClub.Core.Modules.Medical.Contracts;

namespace FootballClub.Core.Modules.Medical;

/// <summary>Тип медичного випадку.</summary>
public enum CaseType
{
    /// <summary>Травма.</summary>
    Injury,
    /// <summary>Хвороба.</summary>
    Illness,
    /// <summary>Інше.</summary>
    Other
}

/// <summary>Тяжкість випадку; від неї залежить перехід <c>NotCleared → Cleared</c>.</summary>
public enum Severity
{
    /// <summary>Легка.</summary>
    Mild,
    /// <summary>Середня.</summary>
    Moderate,
    /// <summary>Тяжка.</summary>
    Severe
}

/// <summary>Статус медичного випадку.</summary>
public enum CaseStatus
{
    /// <summary>Відкритий.</summary>
    Open,
    /// <summary>Закритий.</summary>
    Closed
}

/// <summary>Тип медичного запису.</summary>
public enum RecordType
{
    /// <summary>Огляд.</summary>
    Examination,
    /// <summary>Візуалізація (МРТ, УЗД тощо).</summary>
    Imaging,
    /// <summary>Лікування.</summary>
    Treatment,
    /// <summary>Реабілітація.</summary>
    Rehab,
    /// <summary>Нотатка.</summary>
    Note
}

/// <summary>Медична картка гравця (<c>medical.medical_cards</c>); чутливі поля шифруються.</summary>
[Audited]
public sealed class MedicalCard
{
    /// <summary>Ідентифікатор картки.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Гравець (унікальний).</summary>
    public Guid PlayerId { get; set; }
    /// <summary>Група крові.</summary>
    [AuditMasked] public string? BloodType { get; set; }
    /// <summary>Алергії.</summary>
    [AuditMasked] public string? Allergies { get; set; }
    /// <summary>Хронічні стани.</summary>
    [AuditMasked] public string? ChronicConditions { get; set; }
    /// <summary>Момент створення.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Момент останньої зміни.</summary>
    public DateTimeOffset? UpdatedAt { get; set; }
    /// <summary>Версія рядка (<c>xmin</c>).</summary>
    public uint Version { get; set; }
}

/// <summary>Медичний випадок (травма, хвороба) гравця (<c>medical.medical_cases</c>).</summary>
[Audited]
public sealed class MedicalCase
{
    /// <summary>Ідентифікатор випадку.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Гравець.</summary>
    public Guid PlayerId { get; set; }
    /// <summary>Момент відкриття.</summary>
    public DateTimeOffset OpenedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Момент закриття.</summary>
    public DateTimeOffset? ClosedAt { get; set; }
    /// <summary>Тип випадку.</summary>
    public CaseType CaseType { get; set; }
    /// <summary>Ділянка тіла.</summary>
    public string? BodyArea { get; set; }
    /// <summary>Тяжкість.</summary>
    public Severity Severity { get; set; }
    /// <summary>Діагноз (шифрується, не потрапляє в аудит і події).</summary>
    [AuditMasked] public string Diagnosis { get; set; } = "";
    /// <summary>Механізм травми.</summary>
    [AuditMasked] public string? Mechanism { get; set; }
    /// <summary>Очікувана дата повернення до тренувань.</summary>
    public DateOnly? ExpectedReturnDate { get; set; }
    /// <summary>Статус випадку.</summary>
    public CaseStatus Status { get; set; } = CaseStatus.Open;
    /// <summary>Версія рядка (<c>xmin</c>).</summary>
    public uint Version { get; set; }
}

/// <summary>
/// Медичний запис (<c>medical.medical_records</c>). Записи не редагуються й не видаляються; виправлення — новий запис
/// або анулювання з поясненням (<c>voided_*</c>). Роль БД має <c>UPDATE</c> лише на колонки анулювання.
/// </summary>
[Audited]
public sealed class MedicalRecord
{
    /// <summary>Ідентифікатор запису.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Гравець.</summary>
    public Guid PlayerId { get; set; }
    /// <summary>Випадок, до якого належить запис.</summary>
    public Guid? CaseId { get; set; }
    /// <summary>Тип запису.</summary>
    public RecordType RecordType { get; set; }
    /// <summary>Момент події, яку описує запис.</summary>
    public DateTimeOffset RecordedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Автор (користувач Identity).</summary>
    public Guid AuthorId { get; set; }
    /// <summary>Клінічні нотатки (шифруються).</summary>
    [AuditMasked] public string ClinicalNotes { get; set; } = "";
    /// <summary>Ключі вкладень в об'єктному сховищі.</summary>
    public string[] AttachmentKeys { get; set; } = [];
    /// <summary>Момент анулювання.</summary>
    public DateTimeOffset? VoidedAt { get; set; }
    /// <summary>Хто анулював.</summary>
    public Guid? VoidedBy { get; set; }
    /// <summary>Пояснення анулювання (обов'язкове).</summary>
    public string? VoidReason { get; set; }
}

/// <summary>Поточний статус допуску гравця (<c>medical.clearance_statuses</c>); відсутній рядок означає <see cref="ClearanceState.Cleared"/>.</summary>
public sealed class ClearanceStatus
{
    /// <summary>Гравець (первинний ключ).</summary>
    public Guid PlayerId { get; set; }
    /// <summary>Статус.</summary>
    public ClearanceState Status { get; set; } = ClearanceState.Cleared;
    /// <summary>Причина без діагнозу (напр. «травма стегна»).</summary>
    public string? ReasonPublic { get; set; }
    /// <summary>Обмеження для <see cref="ClearanceState.LimitedClearance"/>.</summary>
    public string? Restrictions { get; set; }
    /// <summary>Очікувана дата повернення.</summary>
    public DateOnly? ExpectedReturnDate { get; set; }
    /// <summary>Погодив перехід <c>IndividualTraining → LimitedClearance</c> (тренер із фізпідготовки).</summary>
    public Guid? ApprovedBy { get; set; }
    /// <summary>Хто змінив.</summary>
    public Guid ChangedBy { get; set; }
    /// <summary>Коли змінено.</summary>
    public DateTimeOffset ChangedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Випадок, пов'язаний зі статусом.</summary>
    public Guid? CaseId { get; set; }
    /// <summary>Версія рядка (<c>xmin</c>) — захист від одночасної зміни статусу.</summary>
    public uint Version { get; set; }
}

/// <summary>Запланований медичний огляд (<c>medical.scheduled_checkups</c>).</summary>
public sealed class ScheduledCheckup
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Гравець.</summary>
    public Guid PlayerId { get; set; }
    /// <summary>Пов'язаний випадок.</summary>
    public Guid? CaseId { get; set; }
    /// <summary>Коли призначено огляд.</summary>
    public DateTimeOffset DueAt { get; set; }
    /// <summary>Вид огляду (напр. <c>Initial</c>, <c>FollowUp</c>).</summary>
    public string Kind { get; set; } = "";
    /// <summary>Коли виконано.</summary>
    public DateTimeOffset? DoneAt { get; set; }
}
