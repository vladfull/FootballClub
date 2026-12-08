using System.Globalization;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Persistence;

namespace FootballClub.Core.Modules.Contracts;

/// <summary>Сторона контракту.</summary>
public enum PartyType
{
    /// <summary>Гравець.</summary>
    Player,
    /// <summary>Працівник.</summary>
    Staff
}

/// <summary>Тип контракту.</summary>
public enum ContractType
{
    /// <summary>Професійний.</summary>
    Professional,
    /// <summary>Юнацький.</summary>
    Youth,
    /// <summary>Оренда.</summary>
    Loan,
    /// <summary>Контракт працівника.</summary>
    Staff
}

/// <summary>Статус контракту.</summary>
public enum ContractStatus
{
    /// <summary>Чернетка.</summary>
    Draft,
    /// <summary>Чинний.</summary>
    Active,
    /// <summary>Строк минув.</summary>
    Expired,
    /// <summary>Розірваний.</summary>
    Terminated
}

/// <summary>Контракт (<c>contracts.contracts</c>); зарплата й бонуси зберігаються зашифрованими.</summary>
[Audited]
public sealed class Contract : Entity<Guid>
{
    /// <summary>Тип сторони.</summary>
    public PartyType PartyType { get; set; }
    /// <summary>Ідентифікатор сторони (гравець чи працівник).</summary>
    public Guid PartyId { get; set; }
    /// <summary>Тип контракту.</summary>
    public ContractType ContractType { get; set; }
    /// <summary>Початок.</summary>
    public DateOnly StartDate { get; set; }
    /// <summary>Закінчення.</summary>
    public DateOnly EndDate { get; set; }
    /// <summary>Зарплата в текстовому вигляді (шифрується в БД; число в інваріантній культурі).</summary>
    [AuditMasked] public string SalaryText { get; set; } = "0";
    /// <summary>Валюта (ISO 4217).</summary>
    public string Currency { get; set; } = "EUR";
    /// <summary>Умови бонусів (шифруються).</summary>
    [AuditMasked] public string? BonusTerms { get; set; }
    /// <summary>Опція продовження до дати.</summary>
    public DateOnly? ExtensionOptionUntil { get; set; }
    /// <summary>Сума розірвання (release clause).</summary>
    public decimal? ReleaseClause { get; set; }
    /// <summary>Статус.</summary>
    public ContractStatus Status { get; set; } = ContractStatus.Draft;
    /// <summary>Версія рядка (<c>xmin</c>).</summary>
    public uint Version { get; set; }

    /// <summary>Зарплата як число.</summary>
    public decimal Salary
    {
        get => decimal.Parse(SalaryText, NumberStyles.Number, CultureInfo.InvariantCulture);
        set => SalaryText = value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Створює контракт у статусі <see cref="ContractStatus.Draft"/>.</summary>
    /// <param name="partyType">Тип сторони.</param>
    /// <param name="partyId">Сторона.</param>
    /// <param name="type">Тип контракту.</param>
    /// <param name="start">Початок.</param>
    /// <param name="end">Закінчення.</param>
    /// <param name="salary">Зарплата.</param>
    /// <param name="currency">Валюта.</param>
    public Contract(PartyType partyType, Guid partyId, ContractType type, DateOnly start, DateOnly end, decimal salary, string currency)
    {
        Id = Guid.CreateVersion7(); PartyType = partyType; PartyId = partyId; ContractType = type; StartDate = start; EndDate = end; Salary = salary; Currency = currency;
    }

    private Contract() { }

    /// <summary>Активує контракт (<c>Draft → Active</c>).</summary>
    public Result Activate() => Status != ContractStatus.Draft
        ? Result.Failure(Error.Unprocessable("contracts.invalid_transition", "Активувати можна лише чернетку"))
        : Do(() => Status = ContractStatus.Active);

    /// <summary>Розриває контракт (<c>Draft/Active → Terminated</c>).</summary>
    public Result Terminate() => Status is ContractStatus.Expired or ContractStatus.Terminated
        ? Result.Failure(Error.Unprocessable("contracts.invalid_transition", "Контракт уже завершено"))
        : Do(() => Status = ContractStatus.Terminated);

    private static Result Do(Action a) { a(); return Result.Success(); }
}

/// <summary>Версія документа контракту (<c>contracts.contract_documents</c>); лише додається.</summary>
public sealed class ContractDocument
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Контракт.</summary>
    public Guid ContractId { get; set; }
    /// <summary>Номер версії (з 1).</summary>
    public int Version { get; set; }
    /// <summary>Ключ об'єкта у сховищі.</summary>
    public string ObjectKey { get; set; } = "";
    /// <summary>Ім'я файлу.</summary>
    public string FileName { get; set; } = "";
    /// <summary>Тип вмісту.</summary>
    public string ContentType { get; set; } = "";
    /// <summary>Розмір, байт.</summary>
    public long SizeBytes { get; set; }
    /// <summary>SHA-256 вмісту (hex).</summary>
    public string Sha256 { get; set; } = "";
    /// <summary>Хто завантажив.</summary>
    public Guid UploadedBy { get; set; }
    /// <summary>Коли завантажено.</summary>
    public DateTimeOffset UploadedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Примітка.</summary>
    public string? Note { get; set; }
}
