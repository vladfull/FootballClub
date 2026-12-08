namespace FootballClub.BuildingBlocks.Domain;

/// <summary>Базовий клас сутності предметної області з ідентифікатором, технічними полями та доменними подіями.</summary>
/// <typeparam name="TId">Тип ідентифікатора (у системі — <see cref="Guid"/> версії 7).</typeparam>
public abstract class Entity<TId> where TId : notnull
{
    private readonly List<IDomainEvent> _events = [];

    /// <summary>Унікальний ідентифікатор сутності.</summary>
    public TId Id { get; protected set; } = default!;

    /// <summary>Момент створення сутності (UTC).</summary>
    public DateTimeOffset CreatedAt { get; protected set; } = DateTimeOffset.UtcNow;

    /// <summary>Момент останньої зміни сутності (UTC); <c>null</c>, якщо змін не було.</summary>
    public DateTimeOffset? UpdatedAt { get; protected set; }

    /// <summary>Доменні події, накопичені сутністю й ще не опубліковані.</summary>
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _events;

    /// <summary>Додає доменну подію до списку необроблених.</summary>
    /// <param name="e">Подія, що сталася із сутністю.</param>
    protected void Raise(IDomainEvent e) => _events.Add(e);

    /// <summary>Очищає список доменних подій після їх публікації.</summary>
    public void ClearDomainEvents() => _events.Clear();
}

/// <summary>Маркерний інтерфейс внутрішньої (in-process) доменної події.</summary>
public interface IDomainEvent { }
