namespace FootballClub.Core.Modules.Contracts.Contracts;

/// <summary>Контракт, за яким нараховується витрата за місяць. Містить лише ідентифікатори й суму, без імен.</summary>
/// <param name="ContractId">Контракт.</param>
/// <param name="PartyType">Сторона: <c>Player</c> або <c>Staff</c>.</param>
/// <param name="PartyId">Ідентифікатор гравця або працівника.</param>
/// <param name="Amount">Нарахована сума за місяць (пропорційно кількості днів дії контракту в місяці).</param>
/// <param name="Currency">Валюта (ISO 4217).</param>
public sealed record AccruableContract(Guid ContractId, string PartyType, Guid PartyId, decimal Amount, string Currency);

/// <summary>Джерело даних для місячних нарахувань; реалізує модуль Contracts (зарплата зберігається зашифрованою і недоступна Finance напряму).</summary>
public interface IContractAccrualSource
{
    /// <summary>Повертає контракти, чинні (Active/Expired) хоча б один день у місяці; зарплата вважається місячною.</summary>
    /// <param name="monthStart">Перший день місяця.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<IReadOnlyList<AccruableContract>> GetAccruableAsync(DateOnly monthStart, CancellationToken ct);
}
