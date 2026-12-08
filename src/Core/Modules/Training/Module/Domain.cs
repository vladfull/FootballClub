using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Persistence;

namespace FootballClub.Core.Modules.Training;

/// <summary>Статус тренування.</summary>
public enum SessionStatus
{
    /// <summary>Заплановано.</summary>
    Planned,
    /// <summary>Проведено (не видаляється).</summary>
    Done,
    /// <summary>Скасовано до початку.</summary>
    Cancelled
}

/// <summary>Участь гравця в тренуванні.</summary>
public enum Participation
{
    /// <summary>Повна.</summary>
    Full,
    /// <summary>Змінена (з обмеженнями).</summary>
    Modified,
    /// <summary>Індивідуальна.</summary>
    Individual,
    /// <summary>Відсутній.</summary>
    Absent
}

/// <summary>Джерело даних про навантаження.</summary>
public enum LoadSource
{
    /// <summary>GPS-провайдер через API.</summary>
    Api,
    /// <summary>Імпорт CSV.</summary>
    Csv,
    /// <summary>Ручне введення.</summary>
    Manual
}

/// <summary>Прапорець ACWR.</summary>
public enum LoadFlagKind
{
    /// <summary>ACWR нижче нижнього порогу.</summary>
    Low,
    /// <summary>У межах норми.</summary>
    Normal,
    /// <summary>ACWR вище верхнього порогу.</summary>
    High
}

/// <summary>Мікроцикл — тижневий (чи довільний) план команди (<c>training.microcycles</c>).</summary>
[Audited]
public sealed class Microcycle : Entity<Guid>
{
    /// <summary>Команда.</summary>
    public Guid TeamId { get; set; }
    /// <summary>Перший день.</summary>
    public DateOnly StartDate { get; set; }
    /// <summary>Останній день.</summary>
    public DateOnly EndDate { get; set; }
    /// <summary>Мета мікроциклу.</summary>
    public string? Goal { get; set; }
    /// <summary>Мікроцикл-шаблон, з якого створено копію.</summary>
    public Guid? TemplateOf { get; set; }
    /// <summary>Версія рядка (<c>xmin</c>).</summary>
    public uint Version { get; set; }

    /// <summary>Створює мікроцикл.</summary>
    /// <param name="teamId">Команда.</param>
    /// <param name="start">Перший день.</param>
    /// <param name="end">Останній день.</param>
    /// <param name="goal">Мета.</param>
    /// <param name="templateOf">Шаблон.</param>
    public Microcycle(Guid teamId, DateOnly start, DateOnly end, string? goal, Guid? templateOf = null)
    {
        Id = Guid.CreateVersion7(); TeamId = teamId; StartDate = start; EndDate = end; Goal = goal; TemplateOf = templateOf;
    }

    private Microcycle() { }
}

/// <summary>Тренування (<c>training.sessions</c>).</summary>
[Audited]
public sealed class TrainingSession : Entity<Guid>
{
    /// <summary>Мікроцикл.</summary>
    public Guid? MicrocycleId { get; set; }
    /// <summary>Команда.</summary>
    public Guid TeamId { get; set; }
    /// <summary>Початок.</summary>
    public DateTimeOffset StartsAt { get; set; }
    /// <summary>Тривалість, хв.</summary>
    public int DurationMin { get; set; }
    /// <summary>Тип (Tactical, Physical, Recovery…).</summary>
    public string Type { get; set; } = "";
    /// <summary>Планове навантаження (сума вправ, якщо вони є).</summary>
    public int PlannedLoad { get; set; }
    /// <summary>Статус.</summary>
    public SessionStatus Status { get; set; } = SessionStatus.Planned;
    /// <summary>Причина скасування.</summary>
    public string? CancelReason { get; set; }
    /// <summary>Версія рядка (<c>xmin</c>).</summary>
    public uint Version { get; set; }
    /// <summary>Вправи.</summary>
    public List<Exercise> Exercises { get; set; } = [];
    /// <summary>Учасники.</summary>
    public List<SessionParticipant> Participants { get; set; } = [];

    /// <summary>Створює тренування зі статусом <see cref="SessionStatus.Planned"/>.</summary>
    public TrainingSession(Guid teamId, Guid? microcycleId, DateTimeOffset startsAt, int durationMin, string type, int plannedLoad)
    {
        Id = Guid.CreateVersion7(); TeamId = teamId; MicrocycleId = microcycleId; StartsAt = startsAt; DurationMin = durationMin; Type = type; PlannedLoad = plannedLoad;
    }

    private TrainingSession() { }

    /// <summary>Чи тренування вже почалося на момент <paramref name="now"/>.</summary>
    /// <param name="now">Поточний час.</param>
    public bool Started(DateTimeOffset now) => StartsAt <= now;

    /// <summary>Скасовує тренування: лише <c>Planned</c> і до початку.</summary>
    /// <param name="reason">Причина.</param>
    /// <param name="now">Поточний час.</param>
    public Result Cancel(string reason, DateTimeOffset now)
    {
        if (Status != SessionStatus.Planned || Started(now))
            return Result.Failure(Error.Unprocessable("training.session.cannot_cancel", "Скасувати можна лише заплановане тренування до його початку"));
        Status = SessionStatus.Cancelled; CancelReason = reason;
        return Result.Success();
    }

    /// <summary>Позначає тренування проведеним: <c>Planned → Done</c> після початку.</summary>
    /// <param name="now">Поточний час.</param>
    public Result Complete(DateTimeOffset now)
    {
        if (Status != SessionStatus.Planned || !Started(now))
            return Result.Failure(Error.Unprocessable("training.session.cannot_complete", "Позначити проведеним можна лише заплановане тренування, що вже почалося"));
        Status = SessionStatus.Done;
        return Result.Success();
    }

    /// <summary>Пересуває планове навантаження за сумою вправ.</summary>
    public void RecalculateLoad() { if (Exercises.Count > 0) PlannedLoad = Exercises.Sum(e => e.PlannedLoad); }
}

/// <summary>Вправа тренування (<c>training.exercises</c>).</summary>
public sealed class Exercise
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Тренування.</summary>
    public Guid SessionId { get; set; }
    /// <summary>Порядковий номер.</summary>
    public int Order { get; set; }
    /// <summary>Назва.</summary>
    public string Name { get; set; } = "";
    /// <summary>Тривалість, хв.</summary>
    public int DurationMin { get; set; }
    /// <summary>Інтенсивність 1–10.</summary>
    public int Intensity { get; set; }
    /// <summary>Планове навантаження (тривалість × інтенсивність).</summary>
    public int PlannedLoad { get; set; }
}

/// <summary>Учасник тренування (<c>training.session_participants</c>).</summary>
public sealed class SessionParticipant
{
    /// <summary>Тренування.</summary>
    public Guid SessionId { get; set; }
    /// <summary>Гравець.</summary>
    public Guid PlayerId { get; set; }
    /// <summary>Характер участі.</summary>
    public Participation Participation { get; set; }
}

/// <summary>Показник навантаження гравця (<c>training.load_metrics</c>).</summary>
public sealed class LoadMetric
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Гравець.</summary>
    public Guid PlayerId { get; set; }
    /// <summary>Тренування, до якого віднесено рядок.</summary>
    public Guid? SessionId { get; set; }
    /// <summary>Матч (не використовується, поки немає даних із матчів).</summary>
    public Guid? MatchId { get; set; }
    /// <summary>Дата.</summary>
    public DateOnly Date { get; set; }
    /// <summary>Тип сесії з джерела.</summary>
    public string SessionType { get; set; } = "";
    /// <summary>Тривалість, хв.</summary>
    public int DurationMin { get; set; }
    /// <summary>Загальна дистанція, м.</summary>
    public int TotalDistanceM { get; set; }
    /// <summary>Дистанція високої швидкості, м.</summary>
    public int HsrDistanceM { get; set; }
    /// <summary>Кількість спринтів.</summary>
    public int SprintCount { get; set; }
    /// <summary>Прискорення.</summary>
    public int Accelerations { get; set; }
    /// <summary>Player load.</summary>
    public decimal PlayerLoad { get; set; }
    /// <summary>RPE (1–10).</summary>
    public decimal? Rpe { get; set; }
    /// <summary>Навантаження сесії: RPE × хвилини (якщо RPE немає — 0).</summary>
    public decimal SessionLoad { get; set; }
    /// <summary>Джерело.</summary>
    public LoadSource Source { get; set; }
    /// <summary>Пакет імпорту.</summary>
    public Guid? ImportBatchId { get; set; }
}

/// <summary>Пакет імпорту навантаження (<c>training.import_batches</c>).</summary>
public sealed class ImportBatch
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Джерело.</summary>
    public LoadSource Source { get; set; }
    /// <summary>Ключ файлу в сховищі (зараз не використовується).</summary>
    public string? FileObjectKey { get; set; }
    /// <summary>Хто імпортував.</summary>
    public Guid ImportedBy { get; set; }
    /// <summary>Коли.</summary>
    public DateTimeOffset ImportedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Усього рядків.</summary>
    public int RowsTotal { get; set; }
    /// <summary>Успішних.</summary>
    public int RowsOk { get; set; }
    /// <summary>Помилкових.</summary>
    public int RowsFailed { get; set; }
    /// <summary>Помилки (JSON-масив <c>{row, code, message}</c>).</summary>
    public string Errors { get; set; } = "[]";
    /// <summary>Хеш вмісту файлу (виявлення повторного імпорту).</summary>
    public string? ContentHash { get; set; }
}

/// <summary>Прапорець навантаження гравця на дату (<c>training.load_flags</c>).</summary>
public sealed class LoadFlag
{
    /// <summary>Гравець.</summary>
    public Guid PlayerId { get; set; }
    /// <summary>Дата.</summary>
    public DateOnly Date { get; set; }
    /// <summary>Гостре навантаження.</summary>
    public decimal AcuteLoad { get; set; }
    /// <summary>Хронічне навантаження.</summary>
    public decimal ChronicLoad { get; set; }
    /// <summary>ACWR (<c>null</c>, якщо хронічне = 0).</summary>
    public decimal? Acwr { get; set; }
    /// <summary>Прапорець.</summary>
    public LoadFlagKind Flag { get; set; }
}

/// <summary>Налаштування модуля (<c>training.settings</c>): бізнес-параметри не живуть у коді.</summary>
[Audited]
public sealed class TrainingSetting
{
    /// <summary>Ключ.</summary>
    public string Key { get; set; } = "";
    /// <summary>Значення.</summary>
    public string Value { get; set; } = "";
    /// <summary>Версія рядка (<c>xmin</c>).</summary>
    public uint Version { get; set; }
}
