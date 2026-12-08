using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Persistence;

namespace FootballClub.Core.Modules.Contracts;

/// <summary>Напрям трансферу.</summary>
public enum TransferDirection
{
    /// <summary>Вхідний (придбання).</summary>
    In,
    /// <summary>Вихідний (продаж).</summary>
    Out
}

/// <summary>Вид трансферу.</summary>
public enum TransferKind
{
    /// <summary>Постійний.</summary>
    Permanent,
    /// <summary>Оренда до клубу.</summary>
    LoanIn,
    /// <summary>Оренда з клубу.</summary>
    LoanOut
}

/// <summary>Етап трансферу.</summary>
public enum TransferStatus
{
    /// <summary>Переговори.</summary>
    Negotiation,
    /// <summary>Умови погоджено.</summary>
    TermsAgreed,
    /// <summary>Підписано.</summary>
    Signed,
    /// <summary>Подано на реєстрацію.</summary>
    SubmittedForRegistration,
    /// <summary>Зареєстровано (термінальний).</summary>
    Registered,
    /// <summary>Скасовано (термінальний).</summary>
    Cancelled
}

/// <summary>Трансферне вікно (<c>contracts.transfer_windows</c>).</summary>
public sealed class TransferWindow
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Назва.</summary>
    public string Name { get; set; } = "";
    /// <summary>Відкриття.</summary>
    public DateOnly OpensAt { get; set; }
    /// <summary>Закриття.</summary>
    public DateOnly ClosesAt { get; set; }
    /// <summary>Кінцевий строк реєстрації.</summary>
    public DateOnly RegistrationDeadline { get; set; }
}

/// <summary>Довідник обов'язкових документів етапу (<c>contracts.required_documents</c>).</summary>
public sealed class RequiredDocument
{
    /// <summary>Етап, на який переходить трансфер.</summary>
    public TransferStatus Stage { get; set; }
    /// <summary>Тип документа.</summary>
    public string DocType { get; set; } = "";
    /// <summary>Чи обов'язковий.</summary>
    public bool Mandatory { get; set; }
}

/// <summary>Документ трансферу (<c>contracts.transfer_documents</c>).</summary>
public sealed class TransferDocument
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Трансфер.</summary>
    public Guid TransferId { get; set; }
    /// <summary>Тип документа.</summary>
    public string DocType { get; set; } = "";
    /// <summary>Ім'я файлу.</summary>
    public string FileName { get; set; } = "";
    /// <summary>Тип вмісту.</summary>
    public string ContentType { get; set; } = "";
    /// <summary>Розмір, байт.</summary>
    public long SizeBytes { get; set; }
    /// <summary>Ключ у сховищі.</summary>
    public string ObjectKey { get; set; } = "";
    /// <summary>Завантажено.</summary>
    public DateTimeOffset UploadedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Хто завантажив.</summary>
    public Guid UploadedBy { get; set; }
}

/// <summary>Довідкові дані етапів і конвеєр переходів.</summary>
public static class TransferFlow
{
    /// <summary>Порядок етапів без скасування.</summary>
    public static readonly TransferStatus[] Order =
        [TransferStatus.Negotiation, TransferStatus.TermsAgreed, TransferStatus.Signed, TransferStatus.SubmittedForRegistration, TransferStatus.Registered];

    /// <summary>Наступний етап або <c>null</c> для термінальних статусів.</summary>
    /// <param name="s">Поточний етап.</param>
    public static TransferStatus? Next(TransferStatus s) => s switch
    {
        TransferStatus.Registered or TransferStatus.Cancelled => null,
        _ => Order[Array.IndexOf(Order, s) + 1],
    };

    /// <summary>Початковий довідник: обов'язкові документи етапів (припущення 48).</summary>
    public static readonly RequiredDocument[] Seed =
    [
        new() { Stage = TransferStatus.TermsAgreed, DocType = "TermSheet", Mandatory = true },
        new() { Stage = TransferStatus.TermsAgreed, DocType = "AgentAgreement", Mandatory = false },
        new() { Stage = TransferStatus.Signed, DocType = "SignedContract", Mandatory = true },
        new() { Stage = TransferStatus.Signed, DocType = "TransferAgreement", Mandatory = true },
        new() { Stage = TransferStatus.Signed, DocType = "MedicalCertificate", Mandatory = true },
        new() { Stage = TransferStatus.SubmittedForRegistration, DocType = "RegistrationForm", Mandatory = true },
        new() { Stage = TransferStatus.SubmittedForRegistration, DocType = "PassportCopy", Mandatory = true },
        new() { Stage = TransferStatus.Registered, DocType = "FederationConfirmation", Mandatory = true },
    ];

    /// <summary>Обов'язкові типи документів, яких бракує для переходу на етап <paramref name="target"/>.</summary>
    /// <param name="target">Цільовий етап.</param>
    /// <param name="required">Довідник.</param>
    /// <param name="present">Типи наявних документів.</param>
    public static IReadOnlyList<string> Missing(TransferStatus target, IEnumerable<RequiredDocument> required, IReadOnlyCollection<string> present) =>
        required.Where(r => r.Stage == target && r.Mandatory && !present.Contains(r.DocType, StringComparer.OrdinalIgnoreCase)).Select(r => r.DocType).OrderBy(x => x).ToList();
}

/// <summary>Трансфер (<c>contracts.transfers</c>).</summary>
[Audited]
public sealed class Transfer : Entity<Guid>
{
    /// <summary>Напрям.</summary>
    public TransferDirection Direction { get; set; }
    /// <summary>Вид.</summary>
    public TransferKind Kind { get; set; }
    /// <summary>Гравець (якщо вже є).</summary>
    public Guid? PlayerId { get; set; }
    /// <summary>Кандидат (для вхідного).</summary>
    public Guid? CandidateId { get; set; }
    /// <summary>Інший клуб.</summary>
    public string CounterpartyClub { get; set; } = "";
    /// <summary>Сума трансферу.</summary>
    public decimal? Fee { get; set; }
    /// <summary>Етап.</summary>
    public TransferStatus Status { get; set; } = TransferStatus.Negotiation;
    /// <summary>Трансферне вікно.</summary>
    public Guid WindowId { get; set; }
    /// <summary>Відповідальний.</summary>
    public Guid? ResponsibleId { get; set; }
    /// <summary>Причина скасування.</summary>
    public string? CancelReason { get; set; }
    /// <summary>Версія рядка (<c>xmin</c>).</summary>
    public uint Version { get; set; }

    /// <summary>Створює трансфер на етапі <see cref="TransferStatus.Negotiation"/>.</summary>
    /// <param name="direction">Напрям.</param>
    /// <param name="kind">Вид.</param>
    /// <param name="counterparty">Інший клуб.</param>
    /// <param name="windowId">Вікно.</param>
    public Transfer(TransferDirection direction, TransferKind kind, string counterparty, Guid windowId)
    {
        Id = Guid.CreateVersion7(); Direction = direction; Kind = kind; CounterpartyClub = counterparty; WindowId = windowId;
    }

    private Transfer() { }

    /// <summary>Чи завершено життєвий цикл (<c>Registered</c>/<c>Cancelled</c>).</summary>
    public bool IsTerminal => Status is TransferStatus.Registered or TransferStatus.Cancelled;

    /// <summary>
    /// Переводить на наступний етап, якщо є всі обов'язкові документи цього етапу; інакше <c>422 transfers.missing_documents</c> зі списком відсутніх.
    /// </summary>
    /// <param name="required">Довідник обов'язкових документів.</param>
    /// <param name="present">Типи завантажених документів.</param>
    public Result Advance(IEnumerable<RequiredDocument> required, IReadOnlyCollection<string> present)
    {
        if (TransferFlow.Next(Status) is not { } next)
            return Result.Failure(Error.Unprocessable("transfers.terminal", "Трансфер завершено: далі просувати неможливо"));
        var missing = TransferFlow.Missing(next, required, present);
        if (missing.Count > 0)
            return Result.Failure(new Error("transfers.missing_documents", $"Бракує обов'язкових документів для етапу {next}: {string.Join(", ", missing)}", ErrorType.Unprocessable,
                new Dictionary<string, object?> { ["stage"] = next.ToString(), ["missing"] = missing }));
        Status = next;
        return Result.Success();
    }

    /// <summary>Скасовує нетермінальний трансфер.</summary>
    /// <param name="reason">Причина.</param>
    public Result Cancel(string? reason)
    {
        if (IsTerminal) return Result.Failure(Error.Unprocessable("transfers.terminal", "Трансфер завершено: скасувати неможливо"));
        Status = TransferStatus.Cancelled; CancelReason = reason;
        return Result.Success();
    }
}
